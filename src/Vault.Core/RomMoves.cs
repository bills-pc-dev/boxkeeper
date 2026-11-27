using PKHeX.Core;

namespace Vault.Core;

/// <summary>What a move does, as the game has it: shown next to the move so its type, kind and power are clear.</summary>
public sealed record MoveFacts(string Type, string Category, int Power, int Accuracy, int Pp, string? Description)
{
    /// <summary>"Fire · Special · 90 power · 100% · 15 PP".</summary>
    public string Line => string.Join(" · ", new[]
    {
        Type, Category.Length > 0 ? Category : null,
        Power > 1 ? $"{Power} power" : null,
        Accuracy is > 0 and <= 100 ? $"{Accuracy}%" : Accuracy == 0 && Category != "Status" ? "never misses" : null,
        Pp > 0 ? $"{Pp} PP" : null,
    }.Where(s => !string.IsNullOrEmpty(s)));
}

/// <summary>
/// Moves, level-up lists and TM lists read from a FireRed-based ROM the player owns. Hacks built by editing FireRed
/// (Odyssey and most binary hacks) move these tables but keep the game's own code, so each table is found through the
/// place FireRed 1.0's code points at it. Every table is checked; one that doesn't read cleanly is left out, and the
/// Vault falls back to what it knew before. Nothing read here is ever written into this repository.
/// </summary>
public sealed class RomMoves
{
    // Places in FireRed (U) 1.0's code that hold each table's address.
    private const int BattleMovesRef = 0x1CC, DescriptionsRef = 0xE5440, LearnsetsRef = 0x3EA7C, TmCompatRef = 0x43C68, TmMovesRef = 0x125A8C;
    private const int TmCount = 58; // 50 TMs + 8 HMs

    private readonly Dictionary<int, MoveFacts> _facts = new();
    private readonly Dictionary<int, List<(int Level, int Move)>> _learn = new();
    private readonly Dictionary<int, List<int>> _tm = new();

    /// <summary>True when each move has its own physical/special setting (the hack has the split); else its type decides.</summary>
    public bool PerMoveSplit { get; private set; }
    public bool HasLearnsets => _learn.Count > 0;
    public bool HasTms => _tm.Count > 0;

    public MoveFacts? Facts(int nativeMove) => _facts.GetValueOrDefault(nativeMove);

    /// <summary>Level-up moves of a species (native ids), or null when this ROM's lists couldn't be read.</summary>
    public IReadOnlyList<(int Level, int Move)>? Learnset(int nativeSpecies) => HasLearnsets ? _learn.GetValueOrDefault(nativeSpecies) ?? [] : null;

    /// <summary>TM and HM moves a species can learn (native ids), or null when this ROM's lists couldn't be read.</summary>
    public IReadOnlyList<int>? TmMoves(int nativeSpecies) => HasTms ? _tm.GetValueOrDefault(nativeSpecies) ?? [] : null;

    /// <summary>Reads what it can; null when the ROM isn't FireRed-based.</summary>
    public static RomMoves? Read(byte[] rom, int maxMove, IEnumerable<int> species, IReadOnlyList<string> typeNames)
    {
        if (rom.Length < 0x200000 || System.Text.Encoding.ASCII.GetString(rom, 0xAC, 3) != "BPR")
            return null;
        var m = new RomMoves();
        var speciesIds = species.ToList();
        try { m.ReadMoves(rom, maxMove, typeNames); } catch (Exception) { m._facts.Clear(); }
        try { m.ReadLearnsets(rom, maxMove, speciesIds); } catch (Exception) { m._learn.Clear(); }
        // Engines that expand moves past 511 (CFRU's Unbound) also replace FireRed's TM tables, leaving stale copies:
        // only trust the TM lists when the level-up lists read in FireRed's own format.
        if (m.HasLearnsets)
            try { m.ReadTms(rom, maxMove, speciesIds); } catch (Exception) { m._tm.Clear(); }
        return m;
    }

    private static int Ptr(byte[] rom, int at)
    {
        uint p = BitConverter.ToUInt32(rom, at);
        if (p < 0x08000000 || p >= 0x08000000 + (uint)rom.Length)
            throw new InvalidDataException("pointer outside the ROM");
        return (int)(p - 0x08000000);
    }

    /// <summary>12-byte battle move entries: effect, power, type, accuracy, PP, chance, target, priority, flags, (pad), split, (pad).</summary>
    private void ReadMoves(byte[] rom, int maxMove, IReadOnlyList<string> typeNames)
    {
        int bm = Ptr(rom, BattleMovesRef);
        // Pound: 40 power, Normal, 100%, 35 PP.
        if (rom[bm + 12 + 1] != 40 || rom[bm + 12 + 3] != 100 || rom[bm + 12 + 4] != 35)
            throw new InvalidDataException("battle move table not found");
        int splits = 0;
        for (int id = 1; id <= maxMove; id++)
            if (rom[bm + id * 12 + 10] is 1 or 2)
                splits++;
        PerMoveSplit = splits > 20;
        int desc = -1;
        try { desc = Ptr(rom, DescriptionsRef); } catch (Exception) { }
        for (int id = 1; id <= maxMove; id++)
        {
            int e = bm + id * 12;
            if (e + 12 > rom.Length)
                break;
            int power = rom[e + 1], type = rom[e + 2];
            string typeName = type < typeNames.Count ? typeNames[type] : type == 23 ? "Fairy" : $"type {type}";
            string cat = PerMoveSplit
                ? rom[e + 10] switch { 0 => "Physical", 1 => "Special", _ => "Status" }
                : power == 0 ? "Status" : type < 9 ? "Physical" : "Special";
            _facts[id] = new MoveFacts(typeName, cat, power, rom[e + 3], rom[e + 4], desc < 0 ? null : Description(rom, desc, id));
        }
    }

    private static string? Description(byte[] rom, int table, int move)
    {
        try
        {
            int at = Ptr(rom, table + (move - 1) * 4);
            int end = Array.IndexOf(rom, (byte)0xFF, at, Math.Min(256, rom.Length - at));
            if (end <= at)
                return null;
            // Lines are split by 0xFE, which the string reader stops at: read each line on its own.
            var lines = new List<string>();
            int from = at;
            for (int i = at; i <= end; i++)
            {
                if (rom[i] != 0xFE && i != end)
                    continue;
                var line = new byte[i - from + 1];
                rom.AsSpan(from, i - from).CopyTo(line);
                line[^1] = 0xFF;
                lines.Add(StringConverter3.GetString(line, false).Trim());
                from = i + 1;
            }
            var s = string.Join(" ", lines.Where(x => x.Length > 0));
            return s.Length == 0 ? null : s;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>One pointer per species to (move | level &lt;&lt; 9) halfwords ending in 0xFFFF.</summary>
    private void ReadLearnsets(byte[] rom, int maxMove, List<int> species)
    {
        int table = Ptr(rom, LearnsetsRef);
        int bad = 0;
        foreach (var sp in species)
        {
            List<(int, int)>? list = new();
            try
            {
                int at = Ptr(rom, table + sp * 4);
                for (int i = 0; i < 64; i++, at += 2)
                {
                    ushort v = BitConverter.ToUInt16(rom, at);
                    if (v == 0xFFFF)
                        break;
                    int move = v & 0x1FF, level = v >> 9;
                    if (move == 0 || move > maxMove || level > 100 || i == 63)
                    {
                        list = null;
                        break;
                    }
                    list.Add((level, move));
                }
            }
            catch (Exception)
            {
                list = null;
            }
            if (list == null || list.Count == 0)
                bad++;
            else
                _learn[sp] = list;
        }
        // Most species must read cleanly, or this isn't the format we think it is.
        if (bad > species.Count / 10)
            throw new InvalidDataException("learnsets don't read cleanly");
    }

    /// <summary>58 TM/HM move ids, and 8 bytes of bits per species saying which it can learn.</summary>
    private void ReadTms(byte[] rom, int maxMove, List<int> species)
    {
        int moves = Ptr(rom, TmMovesRef), compat = Ptr(rom, TmCompatRef);
        var tms = new int[TmCount];
        for (int i = 0; i < TmCount; i++)
        {
            tms[i] = BitConverter.ToUInt16(rom, moves + i * 2);
            if (tms[i] == 0 || tms[i] > maxMove)
                throw new InvalidDataException("TM move list not found");
        }
        foreach (var sp in species)
        {
            ulong bits = BitConverter.ToUInt64(rom, compat + sp * 8);
            var list = new List<int>();
            for (int i = 0; i < TmCount; i++)
                if ((bits >> i & 1) != 0)
                    list.Add(tms[i]);
            if (list.Count > 0)
                _tm[sp] = list;
        }
        if (_tm.Count < species.Count / 2)
            throw new InvalidDataException("TM lists don't read cleanly");
    }
}
