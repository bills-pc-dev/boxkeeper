namespace Vault.Core;

/// <summary>
/// Saves of FireRed hacks built on CFRU (Complete-Fire-Red-Upgrade): Unbound, Radical Red,
/// Sword &amp; Shield GBA and others, from a cartridge/FPGA/EverDrive or our Unbound 3DS port
/// (which runs CFRU's own save code, so the file is the same).
/// Layout from CFRU src/save.c and src/pokemon_storage_system.c (commit b637a27, pinned by UB3DS):
/// <list type="bullet">
/// <item>sectors hold 0xFF0 bytes (retail 0xF80); checksums cover SB2 0xF24, SB1 3×0xFF0+0xD98,
/// storage 8×0xFF0+0x450. The "parasite" block (0xEC4 bytes) fills the tails of sectors 0, 4 and 13;
/// sectors 30 and 31 hold another 2×0xFF0;</item>
/// <item>25 boxes of 30 "compressed" 58-byte mons: boxes 1-19 where retail keeps 14, 20-22 in
/// sectors 30/31, 23-24 inside SaveBlock1, 25 inside SaveBlock2 (fixed GBA RAM addresses);</item>
/// <item>party mons are 100 bytes, NOT encrypted, substructs in fixed order, checksum field = species.</item>
/// </list>
/// Species, moves and items are the hack's own ids: pass the hack's ROM (<see cref="RomTable"/>) to name them.
/// </summary>
public static class CfruSaveReader
{
    internal const int Data = 0xFF0;
    internal const uint Sb2Ram = 0x02024588, Sb1Ram = 0x0202552C, PsRam = 0x02029314, ParasiteRam = 0x0203B174;
    internal const int Sb2Size = 0xF24, Sb1Size = 3 * Data + 0xD98, PsSize = 8 * Data + 0x450;
    internal const int ParasiteSize = 0xEC4;
    internal static readonly int[] ParasiteParts = [Data - 0xF24, Data - 0xD98, Data - 0x450];  // tails of sectors 0, 4, 13
    internal const uint Extra30Ram = ParasiteRam + ParasiteSize;                                // sectors 30, 31
    public const int Boxes = 25, BoxMons = 30, MonSize = 58;

    public static int ChunkSize(int id) => id switch
    {
        0 => Sb2Size,
        4 => 0xD98,
        13 => 0x450,
        _ => Data,
    };

    /// <summary>True if a slot checks out with CFRU's sector sizes but not with retail FireRed's.</summary>
    public static bool Looks(byte[] flash) =>
        flash.Length >= CartSave.Flash64 && Gen3Flash.NewestSlot(flash, ChunkSize, out _, out _) >= 0
        && Gen3Flash.NewestSlot(flash, Gen3Flash.RetailFrlg, out _, out _) < 0;

    /// <summary>The GBA RAM the save fills, by address, so CFRU's fixed pointers can be followed.</summary>
    internal sealed class Ram
    {
        private readonly List<(uint Start, byte[] Bytes)> _blocks = new();

        public void Add(uint start, byte[] bytes) => _blocks.Add((start, bytes));

        public Span<byte> At(uint address, int length)
        {
            foreach (var (start, bytes) in _blocks)
                if (address >= start && address + length <= start + bytes.Length)
                    return bytes.AsSpan((int)(address - start), length);
            throw new InvalidDataException($"CFRU address 0x{address:X8} isn't in the save.");
        }
    }

    public static OpenedSave Read(string path, byte[] flash, string game, string gameName, PortTable? table)
    {
        int slot = Gen3Flash.NewestSlot(flash, ChunkSize, out var sectorOf, out var counter);
        if (slot < 0)
            throw new InvalidDataException("No complete CFRU save slot (bad sector checksums, or not a CFRU hack's save).");

        var sb2 = new byte[Sb2Size];
        var sb1 = new byte[Sb1Size];
        var ps = new byte[PsSize];
        var parasite = new byte[ParasiteSize];
        for (int id = 0; id < Gen3Flash.SectorsPerSlot; id++)
        {
            var sec = Gen3Flash.Sector(flash, slot, sectorOf, id);
            int size = ChunkSize(id);
            if (id == 0)
                sec[..size].CopyTo(sb2);
            else if (id <= 4)
                sec[..size].CopyTo(sb1.AsSpan((id - 1) * Data));
            else
                sec[..size].CopyTo(ps.AsSpan((id - 5) * Data));
            int part = id switch { 0 => 0, 4 => 1, 13 => 2, _ => -1 };
            if (part >= 0)
            {
                int at = ParasiteParts.Take(part).Sum();
                sec.Slice(Data - ParasiteParts[part], ParasiteParts[part]).CopyTo(parasite.AsSpan(at));
            }
        }
        var extra = new byte[2 * Data];
        if (flash.Length >= 32 * Gen3Flash.SectorSize)
        {
            flash.AsSpan(30 * Gen3Flash.SectorSize, Data).CopyTo(extra);
            flash.AsSpan(31 * Gen3Flash.SectorSize, Data).CopyTo(extra.AsSpan(Data));
        }

        var ram = new Ram();
        ram.Add(Sb2Ram, sb2);
        ram.Add(Sb1Ram, sb1);
        ram.Add(PsRam, ps);
        ram.Add(ParasiteRam, parasite);
        ram.Add(Extra30Ram, extra);

        var s = new OpenedSave
        {
            Path = path,
            Game = game,
            GameName = gameName,
            Trainer = PKHeX.Core.StringConverter3.GetString(sb2.AsSpan(0, 8), false),
            Tid = BitConverter.ToUInt16(sb2, 0x0A),
            Sid = BitConverter.ToUInt16(sb2, 0x0C),
            PlayTime = $"{BitConverter.ToUInt16(sb2, 0x0E)}:{sb2[0x10]:00}",
            ChecksumsOk = true,
        };
        s.Notes.Add($"CFRU save, slot {slot + 1}, save counter {counter}");
        if (flash.Length < 32 * Gen3Flash.SectorSize)
            s.Notes.Add("64 KB file: boxes 20-22 (kept in the last flash sectors) aren't in it.");
        if (table == null)
            s.Notes.Add("No ROM given: species past Gen 3 show as unknown. Pass --rom with the hack's ROM to name them.");

        int party = Math.Min((int)sb1[0x34], 6);
        for (int i = 0; i < party; i++)
            s.Party.Add(ReadPartyMon(sb1.AsSpan(0x38 + i * 100, 100), game, table));

        // Most CFRU hacks keep 25 boxes of compressed mons (CFRU's default); some (Pokémon
        // Odyssey) keep retail's 14 boxes of plain 80-byte mons. Pick the one whose slots read cleanly.
        if (PlainBoxScore(ps) > CompressedScore(ram))
        {
            s.Notes.Add("14 boxes of plain (uncompressed) mons, as some CFRU hacks keep them.");
            for (int b = 0; b < 14; b++)
            {
                var slots = new MonRecord?[BoxMons];
                for (int i = 0; i < BoxMons; i++)
                {
                    var mon = ps.AsSpan(4 + (b * BoxMons + i) * 80, 80);
                    if (BitConverter.ToUInt16(mon.Slice(0x20, 2)) != 0)
                        slots[i] = ReadPartyMon(mon, game, table);
                }
                s.Boxes.Add(new BoxInfo { Name = BoxName(ram, b), Slots = slots });
            }
            return s;
        }

        for (int b = 0; b < Boxes; b++)
        {
            uint baseAddr = BoxAddress(b);
            var slots = new MonRecord?[BoxMons];
            bool inFile = flash.Length >= 32 * Gen3Flash.SectorSize || b is < 19 or > 21;
            for (int i = 0; i < BoxMons && inFile; i++)
            {
                var mon = ram.At(baseAddr + (uint)(i * MonSize), MonSize);
                if (BitConverter.ToUInt16(mon.Slice(0x1C, 2)) != 0)
                    slots[i] = ReadBoxMon(mon, game, table);
            }
            s.Boxes.Add(new BoxInfo { Name = BoxName(ram, b), Slots = slots });
        }
        return s;
    }

    internal static int PlainBoxScore(byte[] ps)
    {
        int score = 0;
        for (int i = 0; i < 60; i++)
        {
            var m = ps.AsSpan(4 + i * 80, 80);
            score += SlotScore(m, BitConverter.ToUInt16(m.Slice(0x20, 2)));
        }
        return score;
    }

    internal static int CompressedScore(Ram ram)
    {
        int score = 0;
        for (int i = 0; i < 60; i++)
        {
            var m = ram.At(BoxAddress(0) + (uint)(i * MonSize), MonSize);
            score += SlotScore(m, BitConverter.ToUInt16(m.Slice(0x1C, 2)));
        }
        return score;
    }

    /// <summary>+1 for a slot that reads as a real mon (sane species, OT name in letters), -2 for garbage.</summary>
    private static int SlotScore(ReadOnlySpan<byte> m, int species)
    {
        if (species == 0)
            return 0;
        var ot = m.Slice(0x14, 7);
        int end = ot.IndexOf((byte)0xFF);
        bool otOk = end > 0;
        for (int i = 0; i < (end < 0 ? 7 : end) && otOk; i++)
            otOk = ot[i] is >= 0xA1 and <= 0xEE or 0x00;
        return species < 2048 && otOk ? 1 : -2;
    }

    /// <summary>sPokemonBoxPtrs in CFRU's pokemon_storage_system.c.</summary>
    public static uint BoxAddress(int box) => box switch
    {
        < 19 => PsRam + 4 + (uint)(box * BoxMons * MonSize),
        < 22 => 0x0203CB44 + (uint)((box - 19) * BoxMons * MonSize),
        < 24 => 0x02027434 + (uint)((box - 22) * BoxMons * MonSize),
        _ => 0x02024638,
    };

    /// <summary>sPokemonBoxNamePtrs: 1-14 as retail, 15-25 stored before them.</summary>
    public static uint BoxNameAddress(int box) => box < 14 ? PsRam + 0x8344 + (uint)(box * 9) : PsRam + 0x8344 - (uint)((box - 13) * 9);

    private static string BoxName(Ram ram, int box)
    {
        var n = PKHeX.Core.StringConverter3.GetString(ram.At(BoxNameAddress(box), 9), false);
        return n.Length > 0 ? n : $"BOX {box + 1}";
    }

    /// <summary>CFRU's 58-byte CompressedPokemon (packed, no PP, ribbons or contest stats).</summary>
    public static MonRecord ReadBoxMon(ReadOnlySpan<byte> m, string game, PortTable? table)
    {
        var f = Header(m);
        f.Species = BitConverter.ToUInt16(m.Slice(0x1C, 2));
        f.Item = BitConverter.ToUInt16(m.Slice(0x1E, 2));
        f.Exp = BitConverter.ToUInt32(m.Slice(0x20, 4));
        f.PpUps = m[0x24];
        f.Friendship = m[0x25];
        f.Ball = m[0x26];
        // Four 10-bit moves packed back to back from 0x27 (40 bits).
        ulong bits = 0;
        for (int i = 0; i < 5; i++)
            bits |= (ulong)m[0x27 + i] << (8 * i);
        for (int i = 0; i < 4; i++)
            f.Moves[i] = (int)((bits >> (10 * i)) & 0x3FF);
        for (int i = 0; i < 6; i++)
            f.Evs[i] = m[0x2C + i];
        Misc(f, m.Slice(0x32, 8));
        return Gen3Mon.Build(f, m.ToArray(), "cfru58", game, table);
    }

    /// <summary>CFRU's 100-byte party Pokemon: retail field order, unencrypted.</summary>
    public static MonRecord ReadPartyMon(ReadOnlySpan<byte> m, string game, PortTable? table)
    {
        var f = Header(m);
        f.Species = BitConverter.ToUInt16(m.Slice(0x20, 2));
        f.Item = BitConverter.ToUInt16(m.Slice(0x22, 2));
        f.Exp = BitConverter.ToUInt32(m.Slice(0x24, 4));
        f.PpUps = m[0x28];
        f.Friendship = m[0x29];
        f.Ball = m[0x2A];
        for (int i = 0; i < 4; i++)
        {
            f.Moves[i] = BitConverter.ToUInt16(m.Slice(0x2C + 2 * i, 2));
            f.Pp[i] = m[0x34 + i];
        }
        for (int i = 0; i < 6; i++)
            f.Evs[i] = m[0x38 + i];
        Misc(f, m.Slice(0x44, 8));
        if (m.Length >= 100)
            f.PartyLevel = m[0x54];
        return Gen3Mon.Build(f, m.ToArray(), "cfru100", game, table);
    }

    private static Gen3Fields Header(ReadOnlySpan<byte> m)
    {
        var f = new Gen3Fields
        {
            Pid = BitConverter.ToUInt32(m[..4]),
            OtId = BitConverter.ToUInt32(m.Slice(4, 4)),
            Language = m[0x12],
        };
        m.Slice(0x08, 10).CopyTo(f.Nickname);
        m.Slice(0x14, 7).CopyTo(f.OtName);
        f.AbilityBit = (int)(f.Pid & 1);
        return f;
    }

    /// <summary>Pokérus, met location, met info (level 7 bits, game 4, gigantamax 1, -, OT gender), IV word.</summary>
    private static void Misc(Gen3Fields f, ReadOnlySpan<byte> x)
    {
        f.Pokerus = x[0];
        f.MetLocation = x[1];
        ushort met = BitConverter.ToUInt16(x.Slice(2, 2));
        f.MetLevel = met & 0x7F;
        f.Version = (met >> 7) & 0xF;
        f.OtFemale = (met >> 15) != 0;
        uint iv = BitConverter.ToUInt32(x.Slice(4, 4));
        for (int i = 0; i < 6; i++)
            f.Ivs[i] = (int)((iv >> (5 * i)) & 31);
        f.IsEgg = ((iv >> 30) & 1) != 0;
        f.HiddenAbility = (iv >> 31) != 0;
    }
}
