using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

/// <summary>Builds small saves in memory so tests don't need anyone's real save.</summary>
public static class TestSaves
{
    public static string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "vault-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    /// <summary>A Gen 3 mon with a raw (internal) species id, so ports' ids past 411 can be made.</summary>
    public static PK3 Mon(ushort internalSpecies, uint exp, ushort[] moves, ushort item = 0, uint pid = 0x12345678, string nick = "TEST")
    {
        var pk = new PK3
        {
            PID = pid,
            TID16 = 12345,
            SID16 = 54321,
            OriginalTrainerName = "BEN",
            Nickname = nick,
            Language = 2,
            EXP = exp,
            OriginalTrainerFriendship = 70,
            Ball = 4,
            MetLevel = 5,
            IV_HP = 31, IV_ATK = 30, IV_DEF = 29, IV_SPE = 28, IV_SPA = 27, IV_SPD = 26,
            EV_HP = 4,
        };
        pk.SpeciesInternal = internalSpecies;
        pk.HeldItem = item;
        pk.Move1 = moves.Length > 0 ? moves[0] : (ushort)0;
        pk.Move2 = moves.Length > 1 ? moves[1] : (ushort)0;
        pk.Move3 = moves.Length > 2 ? moves[2] : (ushort)0;
        pk.Move4 = moves.Length > 3 ? moves[3] : (ushort)0;
        pk.RefreshChecksum();
        return pk;
    }

    public static byte[] Stored(PK3 pk)
    {
        var b = new byte[80];
        pk.WriteEncryptedDataStored(b);
        return b;
    }

    /// <summary>
    /// A retail FireRed/LeafGreen flash image (one slot, retail sector sizes) with the
    /// given mons in box 1 and the party. Built by hand: PKHeX can't write a blank Gen 3 save.
    /// </summary>
    public static byte[] FireRed(PK3[] party, PK3[] box1)
    {
        var sb2 = new byte[0xF24];
        var sb1 = new byte[3 * 0xF80 + 0xF08];
        var ps = new byte[8 * 0xF80 + 0x7D0];
        StringConverter3.SetString(sb2.AsSpan(0, 8), "BEN".AsSpan(), 7, false, StringConverterOption.ClearFF);
        BitConverter.GetBytes((ushort)12345).CopyTo(sb2, 0x0A);
        BitConverter.GetBytes((ushort)54321).CopyTo(sb2, 0x0C);
        BitConverter.GetBytes(1u).CopyTo(sb2, 0xAC);            // game code: FireRed/LeafGreen
        sb1[0x34] = (byte)party.Length;
        for (int i = 0; i < party.Length; i++)
            Party(party[i]).CopyTo(sb1, 0x38 + i * 100);
        for (int i = 0; i < box1.Length; i++)
            Stored(box1[i]).CopyTo(ps, 4 + i * 80);
        for (int b = 0; b < 14; b++)
            StringConverter3.SetString(ps.AsSpan(0x8344 + b * 9, 9), $"BOX{b + 1}".AsSpan(), 8, false, StringConverterOption.ClearFF);
        int[] sizes = [0xF24, 0xF80, 0xF80, 0xF80, 0xF08, 0xF80, 0xF80, 0xF80, 0xF80, 0xF80, 0xF80, 0xF80, 0xF80, 0x7D0];
        return Image(0xF80, id => sizes[id], sb2, sb1, ps, 7);
    }

    /// <summary>An empty retail Emerald (or Ruby/Sapphire with <paramref name="emerald"/> false) flash image.</summary>
    public static byte[] Hoenn(bool emerald)
    {
        int sb2Size = emerald ? 0xF2C : 0x890, lastSb1 = emerald ? 0xF08 : 0xC40;
        var sb2 = new byte[0xF80];
        var sb1 = new byte[4 * 0xF80];
        var ps = new byte[9 * 0xF80];
        StringConverter3.SetString(sb2.AsSpan(0, 8), "BEN".AsSpan(), 7, false, StringConverterOption.ClearFF);
        BitConverter.GetBytes((ushort)12345).CopyTo(sb2, 0x0A);
        BitConverter.GetBytes((ushort)54321).CopyTo(sb2, 0x0C);
        if (emerald)
            BitConverter.GetBytes(0x1A2B3C4Du).CopyTo(sb2, 0xAC); // Emerald's security key; 0 means Ruby/Sapphire
        for (int b = 0; b < 14; b++)
            StringConverter3.SetString(ps.AsSpan(0x8344 + b * 9, 9), $"BOX{b + 1}".AsSpan(), 8, false, StringConverterOption.ClearFF);
        int[] sizes = [sb2Size, 0xF80, 0xF80, 0xF80, lastSb1, 0xF80, 0xF80, 0xF80, 0xF80, 0xF80, 0xF80, 0xF80, 0xF80, 0x7D0];
        return Image(0xF80, id => sizes[id], sb2, sb1, ps, 7);
    }

    /// <summary>Gen 3 flash: slot 1 of 14 sectors written in id order, slot 2 erased.</summary>
    public static byte[] Image(int sectorData, Func<int, int> chunk, byte[] sb2, byte[] sb1, byte[] ps, uint counter)
    {
        var image = new byte[0x20000];
        Array.Fill(image, (byte)0xFF);
        for (int id = 0; id < 14; id++)
        {
            int size = chunk(id);
            var sec = image.AsSpan(id * 0x1000, 0x1000);
            sec.Clear();
            ReadOnlySpan<byte> src = id == 0 ? sb2 : id <= 4 ? sb1.AsSpan((id - 1) * sectorData) : ps.AsSpan((id - 5) * sectorData);
            src[..size].CopyTo(sec);
            BitConverter.GetBytes((ushort)id).CopyTo(sec[0xFF4..]);
            BitConverter.GetBytes(Hns3dsSaveReader.Checksum(sec, size)).CopyTo(sec[0xFF6..]);
            BitConverter.GetBytes(Hns3dsSaveReader.Signature).CopyTo(sec[0xFF8..]);
            BitConverter.GetBytes(counter).CopyTo(sec[0xFFC..]);
        }
        return image;
    }

    /// <summary>
    /// A Heart &amp; Soul 3DS save image: slot 1 written with HnS's sector sizes, slot 2
    /// left erased (0xFF), as the game's bridge writes a fresh save.
    /// </summary>
    public static byte[] Hns(string trainer, byte[][] partyMons, (int Box, int Slot, byte[] Mon)[] boxMons, uint counter = 7)
    {
        var sb2 = new byte[Hns3dsSaveReader.Sb2Size];
        var sb1 = new byte[Hns3dsSaveReader.Sb1Size];
        var ps = new byte[Hns3dsSaveReader.PsSize];
        StringConverter3.SetString(sb2.AsSpan(0, 8), trainer.AsSpan(), 7, false, StringConverterOption.ClearFF);
        BitConverter.GetBytes((ushort)12345).CopyTo(sb2, 0x0A);
        BitConverter.GetBytes((ushort)54321).CopyTo(sb2, 0x0C);
        BitConverter.GetBytes((ushort)12).CopyTo(sb2, 0x0E);
        sb1[Hns3dsSaveReader.Sb1PartyCount] = (byte)partyMons.Length;
        for (int i = 0; i < partyMons.Length; i++)
            partyMons[i].CopyTo(sb1, Hns3dsSaveReader.Sb1Party + i * 100);
        foreach (var (box, slot, mon) in boxMons)
            mon.CopyTo(ps, Hns3dsSaveReader.PsBoxes + (box * 30 + slot) * 80);
        for (int b = 0; b < 15; b++)
            StringConverter3.SetString(ps.AsSpan(Hns3dsSaveReader.PsNames + b * 9, 9), $"BOX{b + 1}".AsSpan(), 8, false, StringConverterOption.ClearFF);

        return Image(Hns3dsSaveReader.SectorData, Hns3dsSaveReader.ChunkSize, sb2, sb1, ps, counter);
    }

    public static byte[] Party(PK3 pk)
    {
        pk.Stat_Level = pk.SpeciesInternal <= 411 ? pk.CurrentLevel : (byte)5;
        var b = new byte[100];
        pk.WriteEncryptedDataParty(b);
        return b;
    }
}
