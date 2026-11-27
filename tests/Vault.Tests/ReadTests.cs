using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

public class ReadTests
{
    [Fact]
    public void FireRedSaveReadsPartyAndBoxes()
    {
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, "firered3ds.sav");
        var charmander = TestSaves.Mon(4, 1059, [10, 45, 52], item: 0, nick: "BLAZE");
        var pikachu = TestSaves.Mon(25, 135, [84, 45]);
        File.WriteAllBytes(path, TestSaves.FireRed([charmander], [pikachu]));

        var s = SaveOpener.Open(path);
        Assert.Equal(GameId.FireRed3ds, s.Game);
        Assert.Equal("BEN", s.Trainer);
        Assert.Equal(12345, s.Tid);
        var p = Assert.Single(s.Party);
        Assert.Equal((ushort)Species.Charmander, p.Species);
        Assert.Equal("BLAZE", p.Nickname);
        Assert.Equal(["Scratch", "Growl", "Ember"], p.Moves.Select(m => m.Name));
        var boxed = s.Boxes[0].Slots[0]!;
        Assert.Equal((ushort)Species.Pikachu, boxed.Species);
        Assert.Equal(14, s.Boxes.Count);
        Assert.Empty(boxed.Warnings);
    }

    [Fact]
    public void HoennSpeciesUseInternalIds()
    {
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, "firered3ds.sav");
        // Treecko's internal Gen 3 id is 277, its national number 252.
        File.WriteAllBytes(path, TestSaves.FireRed([], [TestSaves.Mon(277, 135, [1])]));
        Assert.Equal((ushort)Species.Treecko, SaveOpener.Open(path).Boxes[0].Slots[0]!.Species);
    }

    [Fact]
    public void SwordShieldNamesGalarSpeciesFromATable()
    {
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, "swsh3ds.sav");
        File.WriteAllBytes(path, TestSaves.FireRed([], [TestSaves.Mon(412, 135, [33]), TestSaves.Mon(1, 135, [33])]));
        var table = Path.Combine(dir, "swsh.tsv");
        File.WriteAllText(table, "species\t412\tGROOKEY\n");

        var without = SaveOpener.Open(path);
        Assert.Equal(GameId.SwSh3ds, without.Game);
        Assert.False(without.Boxes[0].Slots[0]!.IsKnown);
        Assert.Contains(without.Notes, n => n.Contains("species table", StringComparison.Ordinal));

        var with = SaveOpener.Open(path, table: PortTable.Load(table));
        Assert.Equal((ushort)Species.Grookey, with.Boxes[0].Slots[0]!.Species);
        Assert.Equal((ushort)Species.Bulbasaur, with.Boxes[0].Slots[1]!.Species);
    }

    [Fact]
    public void HeartAndSoulSaveReadsGen4AndLaterSpeciesAndMoves()
    {
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, "hns3ds.sav");
        // HnS ids: SYLVEON 444, URSALUNA_BLOODMOON 454; moves PLAY_ROUGH 365, MOONBLAST 366.
        var sylveon = TestSaves.Mon(444, 8000, [366, 365, 33]);
        var bloodmoon = TestSaves.Mon(454, 125000, [33]);
        var cyndaquil = TestSaves.Mon(155, 135, [33, 43]);
        File.WriteAllBytes(path, TestSaves.Hns("LYRA", [TestSaves.Party(cyndaquil)],
            [(0, 0, TestSaves.Stored(sylveon)), (14, 29, TestSaves.Stored(bloodmoon))]));

        var s = SaveOpener.Open(path);
        Assert.Equal(GameId.HnS3ds, s.Game);
        Assert.Equal("LYRA", s.Trainer);
        Assert.Equal(15, s.Boxes.Count);
        Assert.Equal("BOX1", s.Boxes[0].Name);
        Assert.Equal((ushort)Species.Cyndaquil, Assert.Single(s.Party).Species);

        var sy = s.Boxes[0].Slots[0]!;
        Assert.Equal((ushort)Species.Sylveon, sy.Species);
        Assert.Equal(["Moonblast", "Play Rough", "Tackle"], sy.Moves.Select(m => m.Name));
        Assert.Empty(sy.Warnings);
        Assert.True(sy.Level > 1);

        var bm = s.Boxes[14].Slots[29]!;
        Assert.Equal((ushort)Species.Ursaluna, bm.Species);
        Assert.Equal(1, bm.Form);
    }

    [Fact]
    public void HeartAndSoulIsDetectedByLayoutWhateverTheFileName()
    {
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, "copy from the 3ds.sav");
        File.WriteAllBytes(path, TestSaves.Hns("LYRA", [], []));
        Assert.Equal(GameId.HnS3ds, SaveOpener.Open(path).Game);
    }

    [Fact]
    public void HeartAndSoulPicksTheNewerSlot()
    {
        var older = TestSaves.Hns("OLD", [], [], counter: 3);
        var newer = TestSaves.Hns("NEW", [], [], counter: 4);
        var image = new byte[Hns3dsSaveReader.Flash];
        newer.AsSpan(0, 14 * 0x1000).CopyTo(image);
        older.AsSpan(0, 14 * 0x1000).CopyTo(image.AsSpan(14 * 0x1000));
        var path = Path.Combine(TestSaves.TempDir(), "hns3ds.sav");
        File.WriteAllBytes(path, image);
        Assert.Equal("NEW", SaveOpener.Open(path).Trainer);
    }

    [Fact]
    public void EmeraldExpansionSpeciesWordIsMasked()
    {
        // pokeemerald-expansion keeps a tera type in the top 5 bits of the species word.
        var path = Path.Combine(TestSaves.TempDir(), "hack.sav");
        File.WriteAllBytes(path, TestSaves.FireRed([], [TestSaves.Mon(161 | (5 << 11), 100, [33, 355])]));
        var s = SaveOpener.Open(path);
        Assert.Equal("emerald-expansion", s.Game);
        var m = s.Boxes[0].Slots[0]!;
        Assert.Equal((ushort)Species.Sentret, m.Species);
        Assert.Equal(["Tackle", "Roost"], m.Moves.Select(x => x.Name));
    }

    [Fact]
    public void HeartAndSoulTableMatchesEveryName()
    {
        var t = PortTable.Embedded("hns3ds");
        Assert.Empty(t.Unmatched);                     // every species and move has a PKHeX id
        Assert.True(t.TryItem(20, out var gs, out var name));   // HnS's own GS Ball: named, no PKHeX id
        Assert.Equal((0, "GS_BALL"), (gs, name));
    }

    [Fact]
    public void RealFireRedSaveIfPresent()
    {
        // A real FireRed 3DS save from project files; skipped where it isn't available.
        const string path = "/mnt/project-files/firered/saves/firered3ds.sav";
        if (!File.Exists(path))
            return;
        var s = SaveOpener.Open(path);
        Assert.Equal(GameId.FireRed3ds, s.Game);
        Assert.NotEmpty(s.Party);
        Assert.All(s.AllMons, m => Assert.True(m.IsKnown));
    }
}
