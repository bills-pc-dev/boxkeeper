using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

/// <summary>CFRU hack saves (Unbound, Radical Red...): built by hand from CFRU's save.c layout.</summary>
public class CfruTests
{
    private const int Data = 0xFF0;

    /// <summary>A 58-byte CompressedPokemon.</summary>
    public static byte[] Compressed(ushort species, uint exp, int[] moves, string nick, uint pid = 0x0000ABCD, ushort item = 0, bool hidden = false)
    {
        var m = new byte[58];
        BitConverter.GetBytes(pid).CopyTo(m, 0);
        BitConverter.GetBytes(12345u | (54321u << 16)).CopyTo(m, 4);
        StringConverter3.SetString(m.AsSpan(8, 10), nick.AsSpan(), 10, false, StringConverterOption.ClearFF);
        m[0x12] = 2;
        StringConverter3.SetString(m.AsSpan(0x14, 7), "RED".AsSpan(), 7, false, StringConverterOption.ClearFF);
        BitConverter.GetBytes(species).CopyTo(m, 0x1C);
        BitConverter.GetBytes(item).CopyTo(m, 0x1E);
        BitConverter.GetBytes(exp).CopyTo(m, 0x20);
        m[0x25] = 70;
        m[0x26] = 4;
        ulong bits = 0;
        for (int i = 0; i < moves.Length; i++)
            bits |= (ulong)(moves[i] & 0x3FF) << (10 * i);
        for (int i = 0; i < 5; i++)
            m[0x27 + i] = (byte)(bits >> (8 * i));
        m[0x2C] = 4;                                    // HP EVs
        m[0x33] = 3;                                    // met location
        BitConverter.GetBytes((ushort)5).CopyTo(m, 0x34);   // met level 5
        uint iv = 31u | 30u << 5 | 29u << 10 | 28u << 15 | 27u << 20 | 26u << 25 | (hidden ? 1u << 31 : 0);
        BitConverter.GetBytes(iv).CopyTo(m, 0x36);
        return m;
    }

    /// <summary>A 100-byte CFRU party mon (unencrypted, retail order).</summary>
    public static byte[] PartyMon(ushort species, uint exp, int[] moves, string nick, byte level)
    {
        var m = new byte[100];
        BitConverter.GetBytes(0x00001234u).CopyTo(m, 0);
        BitConverter.GetBytes(12345u | (54321u << 16)).CopyTo(m, 4);
        StringConverter3.SetString(m.AsSpan(8, 10), nick.AsSpan(), 10, false, StringConverterOption.ClearFF);
        m[0x12] = 2;
        BitConverter.GetBytes(species).CopyTo(m, 0x1C);  // backupSpecies
        BitConverter.GetBytes(species).CopyTo(m, 0x20);
        BitConverter.GetBytes(exp).CopyTo(m, 0x24);
        m[0x2A] = 4;
        for (int i = 0; i < moves.Length; i++)
        {
            BitConverter.GetBytes((ushort)moves[i]).CopyTo(m, 0x2C + 2 * i);
            m[0x34 + i] = 20;
        }
        BitConverter.GetBytes(0x3FFFFFFFu).CopyTo(m, 0x48);
        m[0x54] = level;
        return m;
    }

    /// <summary>A CFRU flash image: one slot with CFRU sector sizes, the parasite tails, sectors 30/31.</summary>
    public static byte[] Save(string trainer, byte[][] party, (int Box, int Slot, byte[] Mon)[] mons)
    {
        var ram = new Dictionary<string, byte[]>
        {
            ["sb2"] = new byte[0xF24],
            ["sb1"] = new byte[3 * Data + 0xD98],
            ["ps"] = new byte[8 * Data + 0x450],
            ["parasite"] = Enumerable.Range(0, 0xEC4).Select(i => (byte)(i * 7 + 1)).ToArray(),   // real saves keep data here
            ["extra"] = new byte[2 * Data],
        };
        (string, int) Where(uint a) => a switch
        {
            >= 0x0203C038 => ("extra", (int)(a - 0x0203C038)),
            >= 0x0203B174 => ("parasite", (int)(a - 0x0203B174)),
            >= 0x02029314 => ("ps", (int)(a - 0x02029314)),
            >= 0x0202552C => ("sb1", (int)(a - 0x0202552C)),
            _ => ("sb2", (int)(a - 0x02024588)),
        };
        StringConverter3.SetString(ram["sb2"].AsSpan(0, 8), trainer.AsSpan(), 7, false, StringConverterOption.ClearFF);
        BitConverter.GetBytes((ushort)12345).CopyTo(ram["sb2"], 0x0A);
        ram["sb1"][0x34] = (byte)party.Length;
        for (int i = 0; i < party.Length; i++)
            party[i].CopyTo(ram["sb1"], 0x38 + i * 100);
        foreach (var (box, slot, mon) in mons)
        {
            var (blk, off) = Where(CfruSaveReader.BoxAddress(box) + (uint)(slot * 58));
            mon.CopyTo(ram[blk], off);
        }
        for (int b = 0; b < 25; b++)
        {
            var (blk, off) = Where(CfruSaveReader.BoxNameAddress(b));
            StringConverter3.SetString(ram[blk].AsSpan(off, 9), $"BOX{b + 1}".AsSpan(), 8, false, StringConverterOption.ClearFF);
        }

        var image = TestSaves.Image(Data, CfruSaveReader.ChunkSize, ram["sb2"], ram["sb1"], ram["ps"], 9);
        int[] tail = [Data - 0xF24, Data - 0xD98, Data - 0x450];
        int[] ids = [0, 4, 13];
        int at = 0;
        for (int p = 0; p < 3; p++)
        {
            var sec = image.AsSpan(ids[p] * 0x1000, 0x1000);
            ram["parasite"].AsSpan(at, tail[p]).CopyTo(sec[(Data - tail[p])..]);
            at += tail[p];
        }
        ram["extra"].AsSpan(0, Data).CopyTo(image.AsSpan(30 * 0x1000));
        ram["extra"].AsSpan(Data, Data).CopyTo(image.AsSpan(31 * 0x1000));
        return image;
    }

    [Fact]
    public void ReadsAll25BoxesAndThePartyWithoutAnyRom()
    {
        var path = Path.Combine(TestSaves.TempDir(), "Pokemon Unbound.sav");
        File.WriteAllBytes(path, Save("BEN", [PartyMon(4, 1059, [10, 45], "CHARM", 12)],
        [
            (0, 0, Compressed(25, 1000, [84, 98, 86, 85], "SPARKY")),
            (18, 29, Compressed(1, 135, [33], "BULBA")),
            (19, 0, Compressed(7, 135, [33], "BOX20")),       // sector 30
            (21, 29, Compressed(150, 1_250_000, [94], "BOX22")), // sector 31
            (22, 5, Compressed(133, 135, [33], "BOX23")),     // inside SaveBlock1
            (24, 29, Compressed(151, 135, [1], "BOX25")),     // inside SaveBlock2
        ]));

        var s = SaveOpener.Open(path);
        Assert.Equal(GameId.Cfru, s.Game);
        Assert.Equal("BEN", s.Trainer);
        Assert.Equal(25, s.Boxes.Count);
        Assert.Equal("BOX25", s.Boxes[24].Name);

        var party = Assert.Single(s.Party);
        Assert.Equal(("CHARM", (ushort)Species.Charmander, 12), (party.Nickname, party.Species, party.Level));

        var pika = s.Boxes[0].Slots[0]!;
        Assert.Equal((ushort)Species.Pikachu, pika.Species);
        Assert.Equal("SPARKY", pika.Nickname);
        Assert.Equal(["Thunder Shock", "Quick Attack", "Thunder Wave", "Thunderbolt"], pika.Moves.Select(m => m.Name));
        Assert.Equal([31, 30, 29, 28, 27, 26], pika.Ivs);
        Assert.Equal(5, pika.MetLevel);

        Assert.Equal((ushort)Species.Bulbasaur, s.Boxes[18].Slots[29]!.Species);
        Assert.Equal((ushort)Species.Squirtle, s.Boxes[19].Slots[0]!.Species);
        Assert.Equal((ushort)Species.Mewtwo, s.Boxes[21].Slots[29]!.Species);
        Assert.Equal((ushort)Species.Eevee, s.Boxes[22].Slots[5]!.Species);
        Assert.Equal((ushort)Species.Mew, s.Boxes[24].Slots[29]!.Species);
        Assert.Equal(6, s.AllMons.Count() - 1);
        Assert.Contains(s.Notes, n => n.Contains("--rom", StringComparison.Ordinal));
    }

    [Fact]
    public void HackSpeciesAreNamedFromATableAndHiddenAbilityIsKept()
    {
        var path = Path.Combine(TestSaves.TempDir(), "unbound3ds.sav");
        File.WriteAllBytes(path, Save("BEN", [], [(0, 0, Compressed(1111, 500, [33, 600], "SKWOVET", hidden: true))]));
        var t = new PortTable("test") { OwnsAllSpecies = true, OwnsAllMoves = true };
        t.Add("species", 1111, "Skwovet");
        t.Add("move", 33, "Tackle");
        t.Add("move", 600, "Bad Tantrum");     // Unbound's short name for Stomping Tantrum: reported, not guessed
        var s = SaveOpener.Open(path, table: t);
        Assert.Equal(GameId.Unbound3ds, s.Game);
        var m = s.Boxes[0].Slots[0]!;
        Assert.Equal((ushort)Species.Skwovet, m.Species);
        Assert.Equal(2, m.AbilitySlot);
        Assert.Equal("Bad Tantrum", m.Moves[1].Name);
        Assert.Equal(0, m.Moves[1].Move);
        Assert.Contains(m.Warnings, w => w.Contains("Bad Tantrum", StringComparison.Ordinal));
    }

    [Fact]
    public void CfruIsNotMistakenForFireRedOrTheOtherWayRound()
    {
        Assert.True(CfruSaveReader.Looks(Save("BEN", [], [])));
        Assert.False(CfruSaveReader.Looks(TestSaves.FireRed([], [])));
        Assert.False(Hns3dsSaveReader.Looks(Save("BEN", [], [])));
    }

    [Fact]
    public void RomTablesFromRealRomsIfPresent()
    {
        // ROMs: never in the repo. FireRed from project files; Unbound only where a
        // patched copy is given by path (VAULT_UNBOUND_ROM).
        const string fr = "/mnt/project-files/roms/firered-usa-1.0.gba";
        if (File.Exists(fr))
        {
            var t = RomTable.FromRom(fr);
            Assert.Equal(386, t.SpeciesCount);
            Assert.True(t.TrySpecies(277, out var treecko, out _));
            Assert.Equal((ushort)Species.Treecko, treecko);
        }
        if (Environment.GetEnvironmentVariable("VAULT_UNBOUND_ROM") is { } ub && File.Exists(ub))
        {
            var t = RomTable.FromRom(ub);
            Assert.True(t.SpeciesCount > 1200);
            Assert.True(t.TrySpecies(1111, out var skwovet, out _));
            Assert.Equal((ushort)Species.Skwovet, skwovet);
            Assert.True(t.TrySpecies(500, out var riolu, out _));
            Assert.Equal((ushort)Species.Riolu, riolu);
        }
    }
}
