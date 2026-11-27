using System.Globalization;
using System.Text;
using PKHeX.Core;

namespace Vault.Core;

/// <summary>
/// Matches constant-style names (SPECIES_MR_MIME, MOVE_PLAY_ROUGH, ITEM_POKE_BALL)
/// to PKHeX's national ids. Names are compared after <see cref="Key"/>, which drops
/// case, accents, spaces and punctuation, so "Mr. Mime" and "MR_MIME" meet.
/// </summary>
public static class Names
{
    private static readonly Lazy<GameStrings> En = new(() => GameInfo.GetStrings("en"));
    private static readonly Lazy<Dictionary<string, ushort>> SpeciesIndex = new(() => Index(En.Value.specieslist));
    private static readonly Lazy<Dictionary<string, ushort>> MoveIndex = new(() => Index(En.Value.movelist));
    private static readonly Lazy<Dictionary<string, ushort>> ItemIndex = new(() => Index(En.Value.itemlist));

    public static GameStrings Strings => En.Value;

    public static string Key(string name)
    {
        var s = name.Replace("♀", "F").Replace("♂", "M");
        var norm = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(norm.Length);
        foreach (var c in norm)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsLetterOrDigit(c))
                sb.Append(char.ToUpperInvariant(c));
        }
        return sb.ToString();
    }

    private static Dictionary<string, ushort> Index(IReadOnlyList<string> list)
    {
        var d = new Dictionary<string, ushort>();
        for (int i = 1; i < list.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(list[i]))
                continue;
            d.TryAdd(Key(list[i]), (ushort)i);
        }
        return d;
    }

    public static string SpeciesName(ushort national) =>
        national < Strings.specieslist.Length ? Strings.specieslist[national] : $"#{national}";

    public static string MoveName(ushort national) =>
        national < Strings.movelist.Length ? Strings.movelist[national] : $"move #{national}";

    public static string ItemName(int national) =>
        national >= 0 && national < Strings.itemlist.Length ? Strings.itemlist[national] : $"item #{national}";

    private static readonly Lazy<string[]> Items3 = new(() => Strings.GetItemStrings(EntityContext.Gen3).ToArray());

    /// <summary>
    /// True if <paramref name="name"/> is the retail Gen 3 item at <paramref name="id"/>
    /// (or an unnamed placeholder like "03D"), so the retail mapping applies.
    /// </summary>
    public static bool IsRetailItem3(int id, string name)
    {
        if (System.Text.RegularExpressions.Regex.IsMatch(name, "^[0-9A-F]{3}$"))
            return true;
        if (id >= Items3.Value.Length)
            return false;
        var a = Key(name);
        var b = Key(Items3.Value[id]);
        return a == b || b.Length > 0 && (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal));
    }

    public static bool TryMove(string name, out ushort id) => MoveIndex.Value.TryGetValue(Key(name), out id);

    /// <summary>
    /// GBA name fields are short (species 10 letters, moves 12), so "CRABOMINAB" means
    /// Crabominable: a cut name matches when exactly one longer name starts with it.
    /// </summary>
    public static bool TrySpeciesPrefix(string name, out ushort id) => TryPrefix(SpeciesIndex.Value, name, 10, out id);

    public static bool TryMovePrefix(string name, out ushort id) => TryPrefix(MoveIndex.Value, name, 12, out id);

    private static bool TryPrefix(Dictionary<string, ushort> index, string name, int fieldLength, out ushort id)
    {
        id = 0;
        var k = Key(name);
        if (k.Length < 6)
            return false;
        // 1. Cut at the field's length: "CRABOMINAB".
        if (name.Length >= fieldLength - 1 && Unique(index.Where(e => e.Key.StartsWith(k, StringComparison.Ordinal)), out id))
            return true;
        // 2. Squeezed to fit: "Crabminble", "Fletchindr", "Dazzle Gleam" (letters in order,
        //    same first letter, most of the name kept, only one candidate).
        return Unique(index.Where(e => e.Key[0] == k[0] && e.Key.Length > k.Length && k.Length * 10 >= e.Key.Length * 7
                                       && IsSubsequence(k, e.Key)), out id);
    }

    private static bool Unique(IEnumerable<KeyValuePair<string, ushort>> hits, out ushort id)
    {
        var ids = hits.Select(e => e.Value).Distinct().Take(2).ToList();
        id = ids.Count == 1 ? ids[0] : (ushort)0;
        return ids.Count == 1;
    }

    private static bool IsSubsequence(string small, string big)
    {
        int j = 0;
        foreach (var c in big)
            if (j < small.Length && small[j] == c)
                j++;
        return j == small.Length;
    }

    public static bool TryItem(string name, out ushort id) => ItemIndex.Value.TryGetValue(Key(name), out id);

    /// <summary>
    /// Species and form from a constant name. "DEOXYS_ATTACK" is Deoxys form 1,
    /// "URSALUNA_BLOODMOON" Ursaluna form 1. Unknown forms give false.
    /// </summary>
    public static bool TrySpecies(string name, out ushort species, out byte form)
    {
        form = 0;
        if (SpeciesIndex.Value.TryGetValue(Key(name), out species))
            return true;
        var parts = name.Split('_', ' ');
        for (int cut = parts.Length - 1; cut >= 1; cut--)
        {
            var baseName = string.Join(' ', parts, 0, cut);
            if (!SpeciesIndex.Value.TryGetValue(Key(baseName), out species))
                continue;
            var formKey = Key(string.Join(' ', parts, cut, parts.Length - cut));
            var forms = FormConverter.GetFormList(species, Strings.types, Strings.forms, GameInfo.GenderSymbolASCII, EntityContext.Gen9);
            for (int f = 0; f < forms.Length; f++)
            {
                var k = Key(forms[f]);
                if (k == formKey || k.StartsWith(formKey, StringComparison.Ordinal) || formKey.StartsWith(k, StringComparison.Ordinal) && k.Length > 0)
                {
                    form = (byte)f;
                    return true;
                }
            }
            if (forms.Length > 0)
            {
                // Legends: Arceus forms are listed under the LA context.
                forms = FormConverter.GetFormList(species, Strings.types, Strings.forms, GameInfo.GenderSymbolASCII, EntityContext.Gen8a);
                for (int f = 0; f < forms.Length; f++)
                {
                    if (Key(forms[f]) == formKey)
                    {
                        form = (byte)f;
                        return true;
                    }
                }
            }
            species = 0;
            return false;
        }
        species = 0;
        return false;
    }
}
