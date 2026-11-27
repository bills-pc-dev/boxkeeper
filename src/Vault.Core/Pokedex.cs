using PKHeX.Core;

namespace Vault.Core;

/// <summary>One Pokémon as a Pokédex shows it: in the national dex, or as a hack's ROM defines it.</summary>
public sealed class DexEntry
{
    public int Number { get; init; }              // national number (0 = a form or species PKHeX doesn't know)
    public int NativeId { get; init; }            // the game's own id (= Number for the national dex)
    public int Look { get; init; }                // national number whose picture fits (also set for forms)
    public string Name { get; init; } = "";
    public string[] Types { get; init; } = [];
    public int[] BaseStats { get; init; } = new int[6];   // HP, Atk, Def, SpA, SpD, Spe
    public string[] Abilities { get; init; } = [];
    public string? HiddenAbility { get; init; }
    public int Total => BaseStats.Sum();
}

/// <summary>A list of Pokémon with their types, stats and abilities: national (newest games' data) or one hack's.</summary>
public sealed class Pokedex
{
    public string Title { get; init; } = "";
    public string Source { get; init; } = "";
    public List<DexEntry> Entries { get; } = new();

    public const int NationalMax = 1025;

    /// <summary>All 1025 Pokémon with their data from the newest game each is in.</summary>
    public static Pokedex National()
    {
        var dex = new Pokedex { Title = "National Pokédex", Source = "Types, stats and abilities from the newest official game each Pokémon is in." };
        var types = Names.Strings.types;
        var abilities = Names.Strings.abilitylist;
        for (ushort sp = 1; sp <= NationalMax; sp++)
        {
            var pi = Latest(sp);
            if (pi == null)
                continue;
            string[] t = pi.Type1 == pi.Type2 ? [types[pi.Type1]] : [types[pi.Type1], types[pi.Type2]];
            var ab = new List<string>();
            string? hidden = null;
            if (pi is IPersonalAbility12 a12)
            {
                foreach (var id in new[] { a12.Ability1, a12.Ability2 })
                    if (id > 0 && !ab.Contains(abilities[id]))
                        ab.Add(abilities[id]);
            }
            if (pi is IPersonalAbility12H ah && ah.AbilityH > 0 && !ab.Contains(abilities[ah.AbilityH]))
                hidden = abilities[ah.AbilityH];
            dex.Entries.Add(new DexEntry
            {
                Number = sp,
                NativeId = sp,
                Look = sp,
                Name = Names.SpeciesName(sp),
                Types = t,
                BaseStats = [pi.HP, pi.ATK, pi.DEF, pi.SPA, pi.SPD, pi.SPE],
                Abilities = ab.ToArray(),
                HiddenAbility = hidden,
            });
        }
        return dex;
    }

    private static IPersonalInfo? Latest(ushort species)
    {
        foreach (IPersonalTable t in new IPersonalTable[] { PersonalTable.SV, PersonalTable.LA, PersonalTable.SWSH, PersonalTable.USUM, PersonalTable.BDSP })
            if (t.IsSpeciesInGame(species))
                return t[species];
        return species <= 386 ? PersonalTable.E[species] : null;
    }

    /// <summary>
    /// A FireRed-based hack's own Pokédex, read from the player's ROM: its species (named by
    /// <paramref name="names"/>), and from its base stats table (pointer at GF header +0xBC,
    /// 28 bytes each) the types, stats and abilities as the hack changed them. Type names come
    /// from the ROM's own type name table, so new types (Fairy) show as the hack calls them.
    /// </summary>
    public static Pokedex FromRom(byte[] rom, PortTable names, string title)
    {
        int stats = Ptr(rom, 0xBC), abil = Ptr(rom, 0xC0);
        // Retail ability names are 13 bytes each; CFRU hacks (Unbound) widen them to 17.
        int abilStride = new[] { 13, 17, 20 }.FirstOrDefault(n => StringConverter3.GetString(rom.AsSpan(abil + n, n), false).Trim()
            .Equals("Stench", StringComparison.OrdinalIgnoreCase), 13);
        var typeNames = TypeNames(rom);
        var dex = new Pokedex { Title = title, Source = $"Types, stats and abilities from your {title} ROM." };
        var seen = new HashSet<string>();
        for (int id = 1; id < 4096; id++)
        {
            var name = names.SpeciesNameOf(id);
            if (name == null)
                continue;
            int at = stats + id * 28;
            if (at + 28 > rom.Length)
                break;
            var e = rom.AsSpan(at, 28);
            if (e[..6].IndexOfAnyExcept((byte)0) < 0)
                continue;   // placeholder slot
            names.TrySpecies(id, out var national, out _);
            string Type(int t) => t < typeNames.Count ? typeNames[t] : t == 23 ? "Fairy" : $"type {t}";
            var ab = new List<string>();
            foreach (var a in new[] { e[22], e[23] })
                if (a > 0 && AbilityName(rom, abil, abilStride, a) is { } n && !ab.Contains(n))
                    ab.Add(n);
            string? hidden = e[26] > 0 ? AbilityName(rom, abil, abilStride, e[26]) : null;
            if (hidden != null && ab.Contains(hidden))
                hidden = null;
            // Hacks list forms (Megas, regional forms) under the base name: number those too.
            dex.Entries.Add(new DexEntry
            {
                Number = names.IsFormUnsure(id) ? 0 : national,
                NativeId = id,
                Look = national,
                Name = seen.Add(name) ? name : $"{name} (form)",
                Types = e[6] == e[7] ? [Type(e[6])] : [Type(e[6]), Type(e[7])],
                BaseStats = [e[0], e[1], e[2], e[4], e[5], e[3]],
                Abilities = ab.ToArray(),
                HiddenAbility = hidden,
            });
        }
        return dex;
    }

    private static int Ptr(byte[] rom, int field)
    {
        uint p = BitConverter.ToUInt32(rom, 0x100 + field);
        if (p < 0x08000000 || p >= 0x08000000 + (uint)rom.Length)
            throw new InvalidDataException("This ROM's header doesn't point at a base stats table.");
        return (int)(p - 0x08000000);
    }

    private static string? AbilityName(byte[] rom, int table, int stride, int id)
    {
        int at = table + id * stride;
        if (at + stride > rom.Length)
            return null;
        var s = StringConverter3.GetString(rom.AsSpan(at, stride), false).Trim();
        return s.Length == 0 || s == "-------" ? null : TitleCase(s);
    }

    /// <summary>The 7-byte type name table ("NORMAL", "FIGHT", ...), found by its first two names.</summary>
    internal static List<string> TypeNames(byte[] rom)
    {
        foreach (var (a, b) in new[] { ("NORMAL", "FIGHT"), ("Normal", "Fight"), ("Normal", "Fighting") })
        {
            var first = Encode(a);
            var second = Encode(b);
            int from = 0;
            while (true)
            {
                int at = rom.AsSpan(from).IndexOf(first);
                if (at < 0)
                    break;
                at += from;
                if (at + 7 + second.Length <= rom.Length && rom.AsSpan(at + 7, second.Length).SequenceEqual(second))
                {
                    var list = new List<string>();
                    for (int i = 0; i < 32 && at + i * 7 + 7 <= rom.Length; i++)
                    {
                        var s = StringConverter3.GetString(rom.AsSpan(at + i * 7, 7), false).Trim();
                        if (s.Length == 0 || rom[at + i * 7] == 0xFF || !s.All(c => char.IsLetter(c) || c == '?'))
                            break;
                        list.Add(TitleCase(s) switch { "Fight" => "Fighting", "Electr" => "Electric", "Psychc" => "Psychic", var x => x });
                    }
                    return list;
                }
                from = at + 1;
            }
        }
        return Names.Strings.types.ToList();
    }

    private static byte[] Encode(string s)
    {
        var b = new byte[s.Length + 1];
        for (int i = 0; i < s.Length; i++)
            b[i] = s[i] is >= 'A' and <= 'Z' ? (byte)(0xBB + s[i] - 'A') : (byte)(0xD5 + s[i] - 'a');
        b[^1] = 0xFF;
        return b;
    }

    private static string TitleCase(string s) =>
        s.Length > 1 && s.All(c => !char.IsLower(c)) ? s[0] + s[1..].ToLowerInvariant() : s;
}

/// <summary>Where the player has each Pokémon: vault boxes and the saves in their Games list.</summary>
public sealed class DexOwnership
{
    public sealed record Place(string Where, MonRecord Mon);

    private readonly Dictionary<int, List<Place>> _byNumber = new();

    public IReadOnlyList<Place> Of(int national) => _byNumber.TryGetValue(national, out var l) ? l : [];
    public int OwnedCount => _byNumber.Count;

    public void Add(MonRecord m, string where)
    {
        if (m.Species == 0 || m.IsEgg)
            return;
        if (!_byNumber.TryGetValue(m.Species, out var l))
            _byNumber[m.Species] = l = new();
        l.Add(new Place(where, m));
    }

    public void AddSave(OpenedSave s, string title)
    {
        for (int i = 0; i < s.Party.Count; i++)
            Add(s.Party[i], $"{title}: party");
        for (int b = 0; b < s.Boxes.Count; b++)
            for (int i = 0; i < s.Boxes[b].Slots.Length; i++)
                if (s.Boxes[b].Slots[i] is { } m)
                    Add(m, $"{title}: {s.Boxes[b].Name}, slot {i + 1}");
    }

    public void AddVault(VaultStore v)
    {
        foreach (var (b, s, uid) in v.Occupied())
        {
            try
            {
                Add(v.Get(uid), $"Vault: {v.Index.Boxes[b].Name}, slot {s + 1}");
            }
            catch (Exception)
            {
                // A damaged vault entry shouldn't hide the rest.
            }
        }
    }
}
