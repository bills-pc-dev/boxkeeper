using PKHeX.Core;

namespace Vault.Core;

/// <summary>
/// Heart &amp; Soul 3DS saves (hns3ds.sav). Same flash image as Emerald (two slots of
/// 14 sectors of 4 KiB, footer at 0xFF4) but HnS fills 4084 bytes of each sector
/// (retail 3968), has 15 boxes, a bigger SaveBlock1 and Gen 4+ species at ids 412+,
/// so PKHeX and PKSM misread it. Offsets match H-S-3DS 3ds_port/include/3ds_pksm_bridge.h,
/// which the game's build static-asserts against its own structs.
/// </summary>
public static class Hns3dsSaveReader
{
    public const int Flash = 0x20000, SectorSize = 0x1000, SectorsPerSlot = 14;
    public const int SectorData = 0xFF4;               // HNS_SECTOR_DATA
    public const int FooterId = 0xFF4, FooterChecksum = 0xFF6, FooterSignature = 0xFF8, FooterCounter = 0xFFC;
    public const uint Signature = 0x08012025;
    public const int Sb2Size = 0xF50, Sb1Size = 0x3DB8, PsSize = 0x8D3C;
    public const int Sb1PartyCount = 0x234, Sb1Party = 0x238;
    public const int PsBoxes = 0x4, PsNames = 0x8CA4, BoxCount = 15, BoxMons = 30, BoxNameLen = 9;

    public static int ChunkSize(int id) => id switch
    {
        0 => Sb2Size,
        >= 1 and <= 4 => Math.Min(SectorData, Sb1Size - (id - 1) * SectorData),
        _ => Math.Min(SectorData, Math.Max(0, PsSize - (id - 5) * SectorData)),
    };

    public static ushort Checksum(ReadOnlySpan<byte> data, int size) => Gen3Flash.Checksum(data, size);

    /// <summary>True if the image has HnS's sector layout (valid HnS checksums in some slot).</summary>
    public static bool Looks(byte[] data)
    {
        // Retail saves pass HnS's checksums too (their tails are zero): only call it HnS
        // when the newest slot has data where retail has none.
        if (data.Length < CartSave.Flash64)
            return false;
        int slot = NewestSlot(data, out var map, out _);
        return slot >= 0 && Gen3Flash.UsesBeyond(data, slot, map, ChunkSize, Gen3Flash.RetailEmerald);
    }

    public static int NewestSlot(byte[] data, out int[] sectorOf, out uint counter) =>
        Gen3Flash.NewestSlot(data, ChunkSize, out sectorOf, out counter);

    /// <summary>Joins a slot's sectors back into SaveBlock2, SaveBlock1 and PokemonStorage.</summary>
    public static (byte[] Sb2, byte[] Sb1, byte[] Ps) Gather(byte[] data, int slot, int[] sectorOf)
    {
        var sb2 = new byte[Sb2Size];
        var sb1 = new byte[Sb1Size];
        var ps = new byte[PsSize];
        for (int id = 0; id < SectorsPerSlot; id++)
        {
            var sec = data.AsSpan((slot * SectorsPerSlot + sectorOf[id]) * SectorSize, ChunkSize(id));
            if (id == 0)
                sec.CopyTo(sb2);
            else if (id <= 4)
                sec.CopyTo(sb1.AsSpan((id - 1) * SectorData));
            else if (sec.Length > 0)
                sec.CopyTo(ps.AsSpan((id - 5) * SectorData));
        }
        return (sb2, sb1, ps);
    }

    public static OpenedSave Read(string path, byte[] data, PortTable table)
    {
        int slot = NewestSlot(data, out var sectorOf, out var counter);
        if (slot < 0)
            throw new InvalidDataException("No complete Heart & Soul save slot (bad sector checksums or not an HnS save).");
        var (sb2, sb1, ps) = Gather(data, slot, sectorOf);

        var s = new OpenedSave
        {
            Path = path,
            Game = GameId.HnS3ds,
            GameName = table.SaveBlockBag != null ? $"Expansion hack, ROM {table.Name}" : "Heart & Soul 3DS",
            Trainer = StringConverter3.GetString(sb2.AsSpan(0, 8), false),
            Tid = BitConverter.ToUInt16(sb2, 0x0A),
            Sid = BitConverter.ToUInt16(sb2, 0x0C),
            PlayTime = $"{BitConverter.ToUInt16(sb2, 0x0E)}:{sb2[0x10]:00}",
            ChecksumsOk = true,
        };
        s.Notes.Add($"slot {slot + 1}, save counter {counter}");

        int party = Math.Min((int)sb1[Sb1PartyCount], 6);
        for (int i = 0; i < party; i++)
            s.Party.Add(Gen3Mon.Read(sb1.AsSpan(Sb1Party + i * Gen3Mon.Party3, Gen3Mon.Party3), GameId.HnS3ds, table));

        for (int b = 0; b < BoxCount; b++)
        {
            var slots = new MonRecord?[BoxMons];
            for (int i = 0; i < BoxMons; i++)
            {
                var mon = ps.AsSpan(PsBoxes + (b * BoxMons + i) * Gen3Mon.Stored3, Gen3Mon.Stored3);
                slots[i] = Gen3Mon.IsEmpty(mon) ? null : Gen3Mon.Read(mon, GameId.HnS3ds, table);
            }
            var name = StringConverter3.GetString(ps.AsSpan(PsNames + b * BoxNameLen, BoxNameLen), false);
            s.Boxes.Add(new BoxInfo { Name = name.Length > 0 ? name : $"BOX{b + 1}", Slots = slots });
        }
        return s;
    }
}
