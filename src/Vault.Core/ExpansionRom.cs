namespace Vault.Core;

/// <summary>
/// ROMs built from pokeemerald-expansion (Lazarus...): no GF header tables, items in one table of fixed-size
/// rows with the name inline, and the bag pockets set up by one small function that is followed here.
/// Pokémon use the Heart &amp; Soul table (also expansion-built, same species ids); items and bag come from the ROM.
/// </summary>
internal static class ExpansionRom
{
    private const int NameLen = 20, PocketByte = 0x2D;

    /// <summary>True when this looks like an expansion ROM: an Emerald cart whose item table can be found.</summary>
    public static PortTable? TryRead(byte[] rom, string name)
    {
        if (System.Text.Encoding.ASCII.GetString(rom, 0xAC, 3) != "BPE" || FindItems(rom) is not var (start, stride))
            return null;
        var t = PortTable.Embedded("hns3ds", $"{name} (BPEE)");
        int bad = 0;
        for (int id = 1; id < 4096 && bad < 32; id++)
        {
            int at = start + id * stride;
            if (at + stride > rom.Length)
                break;
            var n = Name(rom, at);
            if (n == null)
            {
                bad++;
                continue;
            }
            bad = 0;
            // Expansion pockets: 1 Items, 2 Poké Balls, 3 TMs & HMs, 4 Berries, 5 Key Items -> the editor's numbering.
            int pocket = rom[at + PocketByte] switch { 1 => 1, 2 => 3, 3 => 4, 4 => 5, 5 => 2, _ => 0 };
            t.SetRomItem(id, n == "????????" ? "" : n, pocket);
        }
        t.SaveBlockBag = Pockets(rom);
        return t;
    }

    private static string? Name(byte[] rom, int at)
    {
        var span = rom.AsSpan(at, NameLen);
        int end = span.IndexOf((byte)0xFF);
        if (end <= 0)
            return null;
        var buf = span[..(end + 1)].ToArray();
        var s = PKHeX.Core.StringConverter3.GetString(buf, false).Trim();
        return s.Length == 0 || s.Any(c => c > 'ÿ') ? null : s;
    }

    private static byte[] Encode(string s)
    {
        var b = new List<byte>();
        foreach (var c in s)
            b.Add(c switch
            {
                >= 'A' and <= 'Z' => (byte)(0xBB + c - 'A'),
                >= 'a' and <= 'z' => (byte)(0xD5 + c - 'a'),
                'é' => 0x1B,
                _ => 0x00,
            });
        b.Add(0xFF);
        return b.ToArray();
    }

    /// <summary>The item table: Poké Ball, Great Ball, Ultra Ball, Master Ball are ids 1-4, one row apart.</summary>
    private static (int Start, int Stride)? FindItems(byte[] rom)
    {
        var master = Encode("Master Ball");
        var ultra = Encode("Ultra Ball");
        var poke = Encode("Poké Ball");
        for (int at = rom.AsSpan().IndexOf(master); at >= 0;)
        {
            for (int stride = 0x20; stride <= 0x100; stride += 4)
            {
                int start = at - 4 * stride;
                if (start >= 0 && rom.AsSpan(at - stride).StartsWith(ultra) && rom.AsSpan(start + stride).StartsWith(poke)
                    && rom[start + stride + PocketByte] == 2)
                    return (start, stride);
            }
            int next = rom.AsSpan(at + 1).IndexOf(master);
            at = next < 0 ? -1 : at + 1 + next;
        }
        return null;
    }

    /// <summary>
    /// SetBagItemsPointers: "pocket[i].itemSlots = gSaveBlock1Ptr->bagPocket_X; pocket[i].capacity = N" five times.
    /// Found from its "movs rX, #imm; lsls rX, rX, #3" offset steps, then run instruction by instruction.
    /// </summary>
    internal static IReadOnlyList<(int Sb1Offset, int Capacity)>? Pockets(byte[] rom)
    {
        for (int pc = 0; pc + 4 <= rom.Length; pc += 2)
        {
            int h = BitConverter.ToUInt16(rom, pc), h2 = BitConverter.ToUInt16(rom, pc + 2);
            int rd = (h >> 8) & 7;
            if (h >> 11 != 0b00100 || h2 != (0x00C0 | rd << 3 | rd))
                continue;
            int strbs = 0;
            for (int q = pc; q < pc + 0x50 && q + 2 <= rom.Length; q += 2)
                if (BitConverter.ToUInt16(rom, q) >> 11 == 0b01110 || BitConverter.ToUInt16(rom, q) >> 9 == 0b0101010)
                    strbs++;
            if (strbs < 3)
                continue;
            for (int start = Math.Max(0, pc - 0x40); start <= pc; start += 2)
                if (Run(rom, start) is { } found)
                    return found;
        }
        return null;
    }

    private static IReadOnlyList<(int, int)>? Run(byte[] rom, int start)
    {
        var val = new long[16];
        var sb1 = new bool[16];     // register holds gSaveBlock1Ptr->... (an offset into SaveBlock1)
        var lit = new bool[16];     // register holds a literal RAM address (the pocket array)
        var ptr = new Dictionary<(long, int), int>();
        var cap = new Dictionary<(long, int), int>();
        for (int pc = start; pc < start + 0xC0 && pc + 2 <= rom.Length; pc += 2)
        {
            int h = BitConverter.ToUInt16(rom, pc);
            int d = h & 7, n = (h >> 3) & 7, m = (h >> 6) & 7, imm5 = (h >> 6) & 31;
            if (h == 0x4770)
                break;
            if (h >> 11 == 0b01001)                                   // ldr rd, [pc, #imm]
            {
                int r = (h >> 8) & 7, at = ((pc + 4) & ~3) + (h & 0xFF) * 4;
                if (at + 4 > rom.Length)
                    return null;
                val[r] = BitConverter.ToUInt32(rom, at);
                sb1[r] = false;
                lit[r] = val[r] is >= 0x02000000 and < 0x03008000;
            }
            else if (h >> 11 == 0b01101 && imm5 == 0 && lit[n])     // ldr rd, [rn]: gSaveBlock1Ptr read
                (val[d], sb1[d], lit[d]) = (0, true, false);
            else if (h >> 11 == 0b00100)                              // movs rd, #imm
            {
                int r = (h >> 8) & 7;
                (val[r], sb1[r], lit[r]) = (h & 0xFF, false, false);
            }
            else if (h >> 11 == 0 && imm5 != 0)                       // lsls rd, rm, #imm
                (val[d], sb1[d], lit[d]) = (val[n] << imm5, false, false);
            else if (h >> 9 == 0b0001100)                             // adds rd, rn, rm
                (val[d], sb1[d], lit[d]) = (val[n] + val[m], sb1[n] || sb1[m], false);
            else if (h >> 8 == 0x46)                                  // mov (high registers)
            {
                int dd = (h & 7) | ((h >> 4) & 8), s = (h >> 3) & 15;
                (val[dd], sb1[dd], lit[dd]) = (val[s], sb1[s], lit[s]);
            }
            else if (h >> 8 == 0x44)                                  // add (high registers)
            {
                int dd = (h & 7) | ((h >> 4) & 8), s = (h >> 3) & 15;
                (val[dd], sb1[dd], lit[dd]) = (val[dd] + val[s], sb1[dd] || sb1[s], false);
            }
            else if (h >> 11 == 0b01100 && lit[n] && sb1[d])          // str rd, [rn, #imm]: a pocket's slots
                ptr[(val[n], imm5 * 4)] = (int)val[d];
            else if (h >> 11 == 0b01110 && lit[n])                    // strb rd, [rn, #imm]: a pocket's capacity
                cap[(val[n], imm5)] = (int)val[d];
            else if (h >> 9 == 0b0101010 && lit[n])                   // strb rd, [rn, rm]
                cap[(val[n], (int)val[m])] = (int)val[d];
        }
        foreach (var b in ptr.Keys.Select(k => k.Item1).Distinct())
        {
            var list = new List<(int, int)>();
            for (int i = 0; i < 5; i++)
                if (ptr.TryGetValue((b, i * 8), out var off) && cap.TryGetValue((b, i * 8 + 4), out var c)
                    && off is >= 0x100 and < 0x3E00 && c is >= 1 and <= 255)
                    list.Add((off, c));
            if (list.Count == 5)
                return [list[0], list[4], list[1], list[2], list[3]];   // Items, Key Items, Poké Balls, TMs & HMs, Berries
        }
        return null;
    }
}
