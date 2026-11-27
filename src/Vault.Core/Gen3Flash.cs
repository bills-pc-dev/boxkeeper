namespace Vault.Core;

/// <summary>
/// The Gen 3 flash image every GBA Pokémon game (and our ports) uses: 32 sectors of
/// 4 KiB, two save slots of 14 sectors, each sector's data followed by a footer at
/// 0xFF4 (id, checksum, signature 0x08012025, save counter). Games differ only in
/// how much of each sector they fill, which <c>chunkSize</c> gives per sector id.
/// </summary>
public static class Gen3Flash
{
    public const int SectorSize = 0x1000, SectorsPerSlot = 14;
    public const int FooterId = 0xFF4, FooterChecksum = 0xFF6, FooterSignature = 0xFF8, FooterCounter = 0xFFC;
    public const uint Signature = 0x08012025;
    /// <summary>Pokémon Unbound's own footer signature (its saves aren't marked 0x08012025).</summary>
    public const uint UnboundSignature = 0x01121999;

    public static ushort Checksum(ReadOnlySpan<byte> data, int size)
    {
        uint sum = 0;
        for (int i = 0; i + 4 <= size; i += 4)
            sum += BitConverter.ToUInt32(data.Slice(i, 4));
        return (ushort)((sum >> 16) + sum);
    }

    /// <summary>
    /// The newest slot whose 14 sectors are all present with checksums that match
    /// <paramref name="chunkSize"/>; -1 if none. <paramref name="sectorOf"/> maps id → sector in the slot.
    /// </summary>
    public static int NewestSlot(byte[] data, Func<int, int> chunkSize, out int[] sectorOf, out uint counter)
    {
        int best = -1;
        sectorOf = new int[SectorsPerSlot];
        counter = 0;
        int slots = Math.Min(2, data.Length / (SectorsPerSlot * SectorSize));
        for (int slot = 0; slot < slots; slot++)
        {
            var map = new int[SectorsPerSlot];
            Array.Fill(map, -1);
            uint c = 0;
            bool ok = true;
            for (int i = 0; i < SectorsPerSlot && ok; i++)
            {
                var sec = data.AsSpan((slot * SectorsPerSlot + i) * SectorSize, SectorSize);
                int id = BitConverter.ToUInt16(sec.Slice(FooterId, 2));
                ok = id < SectorsPerSlot && map[id] < 0
                     && BitConverter.ToUInt32(sec.Slice(FooterSignature, 4)) is Signature or UnboundSignature
                     && Checksum(sec, chunkSize(id)) == BitConverter.ToUInt16(sec.Slice(FooterChecksum, 2));
                if (ok)
                {
                    map[id] = i;
                    c = BitConverter.ToUInt32(sec.Slice(FooterCounter, 4));
                }
            }
            if (!ok)
                continue;
            if (best < 0 || unchecked((int)(c - counter)) > 0)
            {
                best = slot;
                sectorOf = map;
                counter = c;
            }
        }
        return best;
    }

    /// <summary>Retail chunk sizes: FireRed/LeafGreen, and Emerald (bigger SaveBlock2).</summary>
    public static int RetailFrlg(int id) => id switch { 0 => 0xF24, 4 => 0xF08, 13 => 0x7D0, _ => 0xF80 };
    public static int RetailEmerald(int id) => id == 0 ? 0xF2C : RetailFrlg(id);

    /// <summary>
    /// True if any sector of the slot has data past <paramref name="smaller"/>'s size but within
    /// <paramref name="bigger"/>'s: the save really uses the bigger layout (unused tails are zero).
    /// </summary>
    public static bool UsesBeyond(byte[] data, int slot, int[] sectorOf, Func<int, int> bigger, Func<int, int> smaller)
    {
        for (int id = 0; id < SectorsPerSlot; id++)
        {
            int a = smaller(id), b = bigger(id);
            if (b > a && Sector(data, slot, sectorOf, id)[a..b].ContainsAnyExcept((byte)0))
                return true;
        }
        return false;
    }

    /// <summary>The data part of sector <paramref name="id"/> of a slot (the whole 0xFF4 bytes before the footer).</summary>
    public static ReadOnlySpan<byte> Sector(byte[] data, int slot, int[] sectorOf, int id) =>
        data.AsSpan((slot * SectorsPerSlot + sectorOf[id]) * SectorSize, FooterId);
}
