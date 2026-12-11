using PKHeX.Core;

namespace Vault.Core;

/// <summary>
/// Builds a <see cref="PortTable"/> from a GBA Pokémon ROM the player owns, through the
/// game's own "GF header" at 0x08000100: species names (+0x44, 11 bytes each), move
/// names (+0x48, 13 bytes) and the item table (+0xC8, 44-byte entries, name first).
/// FireRed-based hacks (CFRU/DPE: Unbound, Radical Red, Sword &amp; Shield GBA...) keep
/// these pointers current, so their own species, moves and items are named exactly
/// as the hack names them. Nothing read here is ever written into this repository.
/// </summary>
public static class RomTable
{
    private const int Header = 0x100, SpeciesPtr = 0x44, MovesPtr = 0x48, ItemsPtr = 0xC8;
    private const int SpeciesLen = 11, MoveLen = 13, ItemStride = 44, ItemNameLen = 14;

    public static PortTable FromRom(string path)
    {
        var rom = File.ReadAllBytes(path);
        var t = FromRom(rom, Path.GetFileNameWithoutExtension(path));
        if (ExpansionHeaderless(rom))
            return t;
        t.Sprites = RomSprites.TryCreate(path, rom, t.SpeciesIds.Max() + 1);
        return t;
    }

    public static PortTable FromRom(byte[] rom, string name)
    {
        if (rom.Length < 0x200 || rom[0xB2] != 0x96)
            throw new InvalidDataException("Not a GBA ROM (no valid cartridge header).");
        var code = System.Text.Encoding.ASCII.GetString(rom, 0xAC, 4);
        if (ExpansionHeaderless(rom) && ExpansionRom.TryRead(rom, name) is { } exp)
            return exp;
        var t = new PortTable($"{name} ({code})") { OwnsAllSpecies = true, OwnsAllMoves = true };
        int species = Ptr(rom, SpeciesPtr), moves = Ptr(rom, MovesPtr), items = Ptr(rom, ItemsPtr);
        foreach (var (id, n) in Names(rom, species, SpeciesLen, SpeciesLen, Cap(species, SpeciesLen, 4096, moves, items)))
            t.Add("species", id, n);
        foreach (var (id, n) in Names(rom, moves, MoveLen, MoveLen, Cap(moves, MoveLen, 2048, species, items)))
            t.Add("move", id, n);
        var itemNames = Names(rom, items, ItemStride, ItemNameLen, Cap(items, ItemStride, 2048, species, moves)).ToList();
        foreach (var (id, n) in itemNames)
            t.Add("item", id, n);
        // Every entry up to the last named one, for the bag (some names, like TMs', don't read as plain text).
        var named = itemNames.ToDictionary(x => x.Id, x => x.Name);
        for (int id = 1; itemNames.Count > 0 && id <= itemNames[^1].Id; id++)
            t.SetRomItem(id, named.GetValueOrDefault(id) ?? RawName(rom, items + id * ItemStride), rom[items + id * ItemStride + 0x1A]); // pocket byte of the 44-byte entry
        if (t.SpeciesCount < 300)
            throw new InvalidDataException($"Couldn't find the species names in this ROM ({t.SpeciesCount} read). Is it a Gen 3 Pokémon game?");
        try
        {
            int stats = Ptr(rom, 0xBC);
            foreach (var id in t.SpeciesIds)
                if (stats + id * 28 + 28 <= rom.Length)
                    t.SetBaseStats(id, rom.AsSpan(stats + id * 28, 28).ToArray());
        }
        catch (InvalidDataException) { }
        t.TypeNames = Pokedex.TypeNames(rom);
        try { t.BagPockets = BagPockets(rom); } catch (Exception) { t.BagPockets = null; }
        t.RomMoves = RomMoves.Read(rom, t.MaxMoveId, t.SpeciesIds, t.TypeNames);
        return t;
    }

    /// <summary>A table ends no later than the next table that starts after it (retail ROMs pack them together).</summary>
    /// <summary>A name as the game spells it, even with characters a plain-text check turns down ("TM01", "Infinity Pill").</summary>
    private static string RawName(byte[] rom, int at)
    {
        try
        {
            // Unbound keeps names too long for the 14-byte field elsewhere: the field starts with a pointer to them.
            int len = ItemNameLen;
            uint p = BitConverter.ToUInt32(rom, at);
            if (rom[at + 3] is 0x08 or 0x09 && p - 0x08000000 < (uint)rom.Length - 32)
            {
                at = (int)(p - 0x08000000);
                len = 32;
            }
            var span = rom.AsSpan(at, len);
            int end = span.IndexOf((byte)0xFF);
            if (end <= 0)
                return "";
            var buf = new byte[end + 1];
            span[..end].CopyTo(buf);
            buf[end] = 0xFF;
            var s = StringConverter3.GetString(buf, false).Trim();
            // Hacks with their own font glyphs (Unbound's "fi"-style pairs) don't read as text: leave those unnamed.
            return s.All(c => c is '?' or ' ' or '-') || s.Any(c => c > 'ÿ') ? "" : s;
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static int Cap(int start, int stride, int max, params int[] others)
    {
        foreach (var o in others)
            if (o > start)
                max = Math.Min(max, (o - start) / stride);
        return max;
    }

    /// <summary>pokeemerald-expansion builds have no GF header tables (the species-name pointer is 0).</summary>
    private static bool ExpansionHeaderless(byte[] rom) =>
        BitConverter.ToUInt32(rom, Header + SpeciesPtr) is var p && (p < 0x08000000 || p >= 0x08000000 + (uint)rom.Length);

    private static int Ptr(byte[] rom, int field)
    {
        uint p = BitConverter.ToUInt32(rom, Header + field);
        if (p < 0x08000000 || p >= 0x08000000 + (uint)rom.Length)
            throw new InvalidDataException($"ROM header pointer +0x{field:X2} is 0x{p:X8}, outside the ROM.");
        return (int)(p - 0x08000000);
    }

    /// <summary>
    /// Names from id 1 until the table clearly ends (a run of 16 entries that aren't
    /// names). Placeholder entries ("??????????", "-") are skipped but don't end it.
    /// </summary>
    private static IEnumerable<(int Id, string Name)> Names(byte[] rom, int start, int stride, int len, int max)
    {
        int bad = 0;
        for (int id = 1; id < max && bad < 16; id++)
        {
            int at = start + id * stride;
            if (at + len > rom.Length)
                yield break;
            var span = rom.AsSpan(at, len);
            if (!LooksLikeName(span))
            {
                bad++;
                continue;
            }
            bad = 0;
            var s = StringConverter3.GetString(span, false).Trim();
            if (s.Length == 0 || s.All(c => c is '?' or '-' or ' '))
                continue;
            yield return (id, s);
        }
    }

    /// <summary>A Gen 3 string: letters/digits/punctuation, ended by 0xFF, then padding.</summary>
    private static bool LooksLikeName(ReadOnlySpan<byte> s)
    {
        int end = s.IndexOf((byte)0xFF);
        if (end <= 0)
            return false;
        foreach (var b in s[..end])
        {
            bool ok = b == 0x00 || (b >= 0xA1 && b <= 0xEE) || b is 0x1B or 0x2D or 0xB0 or 0xB1 or 0xB2 or 0xB3 or 0xB4 or 0xB5 or 0xB6 or 0xB8 or 0xBA or 0xAD or 0xAE or 0xAC;
            if (!ok)
                return false;
        }
        return true;
    }

    /// <summary>
    /// FireRed sets up its five bag pockets in one small function (0x08099E44 in FireRed 1.0). Hacks that move or
    /// enlarge the bag (Odyssey) rewrite it as plain "load address, store; load count, store" steps, which are
    /// followed here instruction by instruction. FireRed's own version reads the pockets from SaveBlock1 instead,
    /// and gives null (the save's FireRed layout is used then).
    /// </summary>
    internal static IReadOnlyList<(uint Ram, int Capacity)>? BagPockets(byte[] rom)
    {
        const int Fn = 0x99E44;
        if (System.Text.Encoding.ASCII.GetString(rom, 0xAC, 3) != "BPR" || rom.Length < Fn + 0x60)
            return null;
        // CFRU hacks (Unbound) jump from there to their own code ("ldr r0, =fn; bx r0"), which copies the five
        // pockets from a table in the ROM ("ldr r3, =table; adds r3, #8; ldmia/stmia").
        if (BitConverter.ToUInt16(rom, Fn) >> 8 == 0x48 && BitConverter.ToUInt16(rom, Fn + 2) == 0x4700)
        {
            int to = (int)(BitConverter.ToUInt32(rom, ((Fn + 4) & ~3) + (rom[Fn] * 4)) & ~1u) - 0x08000000;
            for (int pc = to; pc < to + 16; pc += 2)
            {
                int h = BitConverter.ToUInt16(rom, pc);
                if (h >> 8 != 0x4B)                            // ldr r3, [pc, #imm]
                    continue;
                int table = (int)BitConverter.ToUInt32(rom, ((pc + 4) & ~3) + (h & 0xFF) * 4) - 0x08000000;
                int add = BitConverter.ToUInt16(rom, pc + 2) is var next && next >> 8 == 0x33 ? next & 0xFF : 0;
                var fromTable = new List<(uint, int)>();
                for (int i = 0; i < 5; i++)
                {
                    uint ram = BitConverter.ToUInt32(rom, table + add + i * 8);
                    int cap = BitConverter.ToUInt16(rom, table + add + i * 8 + 4);
                    if (ram is < 0x02000000 or >= 0x02040000 || cap is < 1 or > 999)
                        return null;
                    fromTable.Add((ram, cap));
                }
                return fromTable;
            }
            return null;
        }
        var reg = new uint[8];
        var slots = new Dictionary<int, uint>();
        var caps = new Dictionary<int, int>();
        int baseAdd = 0;
        for (int pc = Fn; pc < Fn + 0x60; pc += 2)
        {
            int h = BitConverter.ToUInt16(rom, pc);
            if (h == 0x4770)                                   // bx lr
                break;
            if (h >> 11 == 0b01001)                            // ldr rd, [pc, #imm]
            {
                int lit = ((pc + 4) & ~3) + (h & 0xFF) * 4;
                reg[(h >> 8) & 7] = BitConverter.ToUInt32(rom, lit);
            }
            else if (h >> 11 == 0b00100)                       // movs rd, #imm
                reg[(h >> 8) & 7] = (uint)(h & 0xFF);
            else if (h >> 11 == 0b00000 && (h >> 6) != 0)      // lsls rd, rm, #imm
                reg[h & 7] = reg[(h >> 3) & 7] << ((h >> 6) & 31);
            else if (h >> 11 == 0b00110)                       // adds rd, #imm (the pocket array pointer moving on)
            {
                if (((h >> 8) & 7) == 1)
                    baseAdd += h & 0xFF;
                else
                    reg[(h >> 8) & 7] += (uint)(h & 0xFF);
            }
            else if (h >> 11 == 0b01100 && ((h >> 3) & 7) == 1) // str rd, [r1, #imm]
                slots[baseAdd + ((h >> 6) & 31) * 4] = reg[h & 7];
            else if (h >> 11 == 0b10000 && ((h >> 3) & 7) == 1) // strh rd, [r1, #imm]
                caps[baseAdd + ((h >> 6) & 31) * 2] = (int)reg[h & 7];
            else if (h >> 11 == 0b01110 && ((h >> 3) & 7) == 1) // strb rd, [r1, #imm]
                caps[baseAdd + ((h >> 6) & 31)] = (int)reg[h & 7];
            else
                return null;                                   // FireRed's own code (or something else): not this form
        }
        var list = new List<(uint, int)>();
        for (int i = 0; i < 5; i++)
        {
            if (!slots.TryGetValue(i * 8, out var ram) || !caps.TryGetValue(i * 8 + 4, out var cap))
                return null;
            if (ram is < 0x02000000 or >= 0x02040000 || cap is < 1 or > 999)
                return null;
            list.Add((ram, cap));
        }
        return list;
    }
}
