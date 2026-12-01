using System.Reflection;
using PKHeX.Core;

namespace Vault.Core;

/// <summary>One real event distribution (PKHeX's lists: Gen 3, and the DS games' Mystery Gift cards), made exactly as it was given out.</summary>
public sealed class EventGift
{
    internal IEncounterConvertible Encounter { get; init; } = null!;
    public ushort Species { get; init; }
    public int Level { get; init; }
    public string Ot { get; init; } = "";
    public ushort Tid { get; init; }
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";

    /// <summary>
    /// The Pokémon as the save's own format: a retail PK3 (also valid PK space for every GBA save target) received by
    /// <paramref name="tr"/>'s game, or with <paramref name="ds"/> a PK4/PK5 received by that DS save.
    /// </summary>
    public PKM Make(TrainerInfo tr, SaveFile? ds = null)
    {
        ITrainerInfo who = ds ?? (ITrainerInfo)new SimpleTrainerInfo(tr.Version is GameVersion.Any or 0 ? GameVersion.E : tr.Version)
        {
            OT = tr.Ot, TID16 = tr.Tid, SID16 = tr.Sid, Gender = tr.Gender,
            Language = tr.Language is > 0 and <= 7 ? tr.Language : (int)LanguageID.English,
        };
        var pk = Encounter.ConvertToPKM(who);
        pk.RefreshChecksum();
        return pk;
    }
}

public static class Events
{
    private static readonly Lazy<IReadOnlyList<EventGift>> _all = new(Load);

    /// <summary>Every Gen 3 event PKHeX knows (empty if a PKHeX update moves the list).</summary>
    public static IReadOnlyList<EventGift> All => _all.Value;

    private static IReadOnlyList<EventGift> Load()
    {
        var list = new List<EventGift>();
        var t = typeof(PK3).Assembly.GetType("PKHeX.Core.EncountersWC3");
        if (t == null)
            return list;
        foreach (var field in new[] { "Common", "International", "Japan" })
        {
            if (t.GetField(field, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null) is not EncounterGift3[] gifts)
                continue;
            foreach (var e in gifts)
            {
                if (e.IsEgg)
                    continue;
                list.Add(new EventGift { Encounter = e, Species = e.Species, Level = e.Level, Ot = e.OriginalTrainerName, Tid = e.TID16, Title = Title(e), Detail = Detail(e) });
            }
        }
        return list;
    }

    /// <summary>The events this save can take: Gen 3 for GBA games, the Mystery Gift cards for its own DS game.</summary>
    public static IReadOnlyList<EventGift> For(SaveSession s) => s.DsSav is { } ds ? Ds(ds) : All;

    private static readonly Lazy<IReadOnlyList<(MysteryGift Gift, EventGift Event)>> _g4 = new(() => LoadDs(EncounterEvent.MGDB_G4));
    private static readonly Lazy<IReadOnlyList<(MysteryGift Gift, EventGift Event)>> _g5 = new(() => LoadDs(EncounterEvent.MGDB_G5));

    private static IReadOnlyList<EventGift> Ds(SaveFile ds) =>
        (ds.Generation == 4 ? _g4 : _g5).Value.Where(x => x.Gift.Species <= ds.MaxSpeciesID && CanReceive(x.Gift, ds.Version)).Select(x => x.Event).ToList();

    private static bool CanReceive(MysteryGift g, GameVersion v)
    {
        var mine = (v.IsValidSavedVersion() ? [v] : LivingDex.Gen4Versions.Concat(LivingDex.Gen5Versions).Where(x => v.Contains(x))).ToArray();
        try { return g is not IRestrictVersion r || mine.Any(r.CanBeReceivedByVersion); }
        catch (Exception) { return true; }
    }

    private static IReadOnlyList<(MysteryGift, EventGift)> LoadDs(IEnumerable<MysteryGift> gifts)
    {
        var list = new List<(MysteryGift, EventGift)>();
        var seen = new HashSet<string>();
        foreach (var g in gifts)
        {
            if (!g.IsEntity || g.IsEgg || g.Species == 0 || g is not IEncounterConvertible conv)
                continue;
            var sp = Names.SpeciesName(g.Species);
            var card = g.CardTitle.Trim();
            var title = card.Length == 0 ? $"{sp} (event)" : Japanese(card) ? $"{sp}: Japanese event" : $"{sp}: {card}";
            var ot = g.OriginalTrainerName.Trim();
            var detail = $"Lv {g.Level}" + (ot.Length > 0 ? $" · OT {(Japanese(ot) ? "in Japanese" : ot)} · ID {g.TID16:00000}" : " · your OT and ID") + (LangOf(g) is > 0 and var lg ? $" · {Lang(lg)}" : "") + (g.IsShiny ? " · shiny" : "");
            // The same card given out with a different ID at each Pokémon Center: once is enough.
            if (!seen.Add(title + System.Text.RegularExpressions.Regex.Replace(detail, @"ID \d+", "")))
                continue;
            list.Add((g, new EventGift { Encounter = conv, Species = g.Species, Level = g.Level, Ot = ot, Tid = g.TID16, Title = title, Detail = detail }));
        }
        return list.OrderBy(x => x.Item1.Species).ThenBy(x => x.Item2.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Kana or kanji, which the handheld's font can't show.</summary>
    private static bool Japanese(string t) => t.Any(c => c is >= '\u3000' and <= '\u9FFF' or >= '\uFF00' and <= '\uFFEF');

    private static int LangOf(MysteryGift g)
    {
        try { return g switch { PGF f => f.Language, PCD c => c.Gift.PK.Language, _ => 0 }; }
        catch (Exception) { return 0; }
    }

    private static string Lang(int l) => l switch
    {
        1 => "Japan", 2 => "English", 8 => "Korea", 3 => "France", 4 => "Italy", 5 => "Germany", 7 => "Spain", _ => "any language",
    };

    private static string Title(EncounterGift3 e)
    {
        var sp = Names.SpeciesName(e.Species);
        string? what = e.OriginalTrainerName switch
        {
            "WISHMKR" => "WISHMKR Jirachi (Colosseum bonus disc)",
            "CHANNEL" => "Pokémon Channel Jirachi",
            "MYSTRY" => "Pokémon Box Mew",
            "RUBY" or "SAPHIRE" or "ルビー" or "サファイア" => "Pokémon Box shiny Zigzagoon",
            "Aura" or "ハドウ" when e.Species == (ushort)PKHeX.Core.Species.Mew => "Aura Mew",
            "ROCKS" or "フェスタ" => "Metang (ROCKS)",
            "DOEL" => "Deoxys (DOEL, Pokémon Center)",
            "SPACE C" => "Deoxys (SPACE C, Houston)",
            "10ANNIV" or "10JAHRE" or "10ANNI" or "10ANIV" => $"10th Anniversary {sp} (Europe)",
            "10 ANIV" => $"10th Anniversary {sp} (US)",
            _ => null,
        };
        return what ?? (Japanese(e.OriginalTrainerName) ? $"{sp} (Japanese event)" : $"{sp} ({e.OriginalTrainerName})");
    }

    private static string Detail(EncounterGift3 e) =>
        $"Lv {e.Level} · OT {(Japanese(e.OriginalTrainerName) ? "in Japanese" : e.OriginalTrainerName)} · ID {e.TID16:00000} · {Lang(e.Language)}" + (e.Shiny == Shiny.Always ? " · shiny" : "");
}
