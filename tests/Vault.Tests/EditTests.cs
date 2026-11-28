using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

public class EditTests
{
    private static (string Path, SaveSession S, BackupStore B) Fr(params PK3[] box)
    {
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, "fr.sav");
        File.WriteAllBytes(path, TestSaves.FireRed([TestSaves.Mon(25, 135, [84])], box));
        return (path, SaveSession.Open(path), new BackupStore(Path.Combine(dir, "vault")));
    }

    [Fact]
    public void EditsBoxMonAndWritesOnSave()
    {
        var (path, s, b) = Fr(TestSaves.Mon(1, 135, [33], pid: 0x01020304));
        var edit = new MonEdit
        {
            Nickname = "Bulby", Level = 30, Nature = Nature.Modest, Shiny = true, HeldItem = 234,
            Moves = [(ushort)Move.RazorLeaf, (ushort)Move.SleepPowder], Ivs = [31, 0, 31, 31, 31, 31], Evs = [252, 0, 4, 0, 252, 0], Friendship = 255,
        };
        s.StageEdit(0, 0, edit);
        var before = SaveOpener.Open(path).Boxes[0].Slots[0]!;
        Assert.Equal(5, before.Level);

        s.Commit(b);
        var m = SaveOpener.Open(path).Boxes[0].Slots[0]!;
        Assert.Equal(("Bulby", 30, "Modest", true), (m.Nickname, m.Level, m.Nature, m.IsShiny));
        Assert.Equal("Leftovers", m.HeldItemName);
        Assert.Equal(["Razor Leaf", "Sleep Powder"], m.Moves.Select(x => x.Name));
        Assert.Equal([31, 0, 31, 31, 31, 31], m.Ivs);
        Assert.Equal(255, m.Friendship);
        Assert.Equal(before.Gender, m.Gender);
        Assert.Empty(m.Warnings);
    }

    [Fact]
    public void EditsPartyMonWithStats()
    {
        var (path, s, b) = Fr();
        s.StageEdit(SaveSession.Party, 0, new MonEdit { Level = 50 });
        s.Commit(b);
        var m = SaveOpener.Open(path).Party[0];
        Assert.Equal(50, m.Level);
    }

    [Fact]
    public void RefusesBadEditsAndUndoes()
    {
        var (_, s, _) = Fr(TestSaves.Mon(1, 135, [33]));
        Assert.Throws<InvalidOperationException>(() => s.StageEdit(0, 0, new MonEdit { Evs = [255, 255, 255, 0, 0, 0] }));
        s.StageEdit(0, 0, new MonEdit { Level = 40 });
        Assert.Equal(40, s.View.Boxes[0].Slots[0]!.Level);
        s.Undo();
        Assert.Equal(5, s.View.Boxes[0].Slots[0]!.Level);
    }

    [Fact]
    public void InjectorMakesACaughtLookingMon()
    {
        var (path, s, b) = Fr();
        s.StageNew((ushort)Species.Mewtwo, 70, 0, 3);
        s.Commit(b);
        var save = SaveOpener.Open(path);
        var m = save.Boxes[0].Slots[3]!;
        Assert.Equal((Species.Mewtwo, 70, 70), ((Species)m.Species, m.Level, m.MetLevel));
        Assert.Equal((save.Trainer, save.Tid), (m.OtName, m.Tid));
        Assert.NotEmpty(m.Moves);
        Assert.True(m.ChecksumOk);
        Assert.Throws<InvalidOperationException>(() => s.StageNew((ushort)Species.Sylveon, 5, 0, 4));
    }

    [Fact]
    public void NewPokemonIsLegalAndCaughtInTheChosenGame()
    {
        var (path, s, b) = Fr();
        var c = s.StageNew((ushort)Species.Zigzagoon, 10, 0, 5, PKHeX.Core.GameVersion.E);
        var pk = s.GetPk(0, 5)!;
        Assert.True(new LegalityAnalysis(pk).Valid, string.Join(" ", Legality.AllProblems(new LegalityAnalysis(pk))));
        Assert.True(pk.MetLevel > 0, $"met {pk.MetLevel} ver {pk.Version} lv {pk.CurrentLevel} egg {pk.WasEgg} loc {pk.MetLocation}");
        Assert.Equal(PKHeX.Core.GameVersion.E, pk.Version);
        Assert.True(c.Preview.Level >= 10);
        Assert.Equal(PKHeX.Core.GameVersion.FR, s.LegalOrigins(1)[0].Version);
        s.Commit(b);
        Assert.Empty(Legality.Problems(SaveOpener.Open(path).Boxes[0].Slots[5]!)!);
    }

    [Fact]
    public void RemovesABoxMonAndUndoPutsItBack()
    {
        var (path, s, b) = Fr(TestSaves.Mon(1, 135, [33]), TestSaves.Mon(4, 135, [33]));
        Assert.Throws<InvalidOperationException>(() => s.StageRemove(SaveSession.Party, 0));
        s.StageRemove(0, 1);
        Assert.Null(s.View.Boxes[0].Slots[1]);
        s.Undo();
        Assert.NotNull(s.View.Boxes[0].Slots[1]);
        s.StageRemove(0, 1);
        s.Commit(b);
        var save = SaveOpener.Open(path);
        Assert.Null(save.Boxes[0].Slots[1]);
        Assert.NotNull(save.Boxes[0].Slots[0]);
    }

    [Fact]
    public void TradeEvolvesKadabraAndOnixWithMetalCoat()
    {
        var (path, s, b) = Fr(TestSaves.Mon(64, 135, [93]), TestSaves.Mon(95, 135, [33]));
        Assert.Equal(65, s.GetPk(0, 0)!.Species == 64 ? TradeEvolution.Options(s.GetPk(0, 0)!).Single().To : 0);
        s.StageEdit(0, 0, new MonEdit { EvolveTo = 65 });

        var onix = TradeEvolution.Options(s.GetPk(0, 1)!).Single();
        Assert.False(onix.Ready);
        Assert.Throws<InvalidOperationException>(() => s.StageEdit(0, 1, new MonEdit { EvolveTo = 208 }));
        s.StageEdit(0, 1, new MonEdit { HeldItem = 233 });
        s.StageEdit(0, 1, new MonEdit { EvolveTo = 208 });
        s.Commit(b);

        var save = SaveOpener.Open(path);
        var a = save.Boxes[0].Slots[0]!;
        var st = save.Boxes[0].Slots[1]!;
        Assert.Equal((65, "TEST"), (a.Species, a.Nickname));   // a nickname stays
        Assert.Equal((208, 0), (st.Species, (int)st.HeldItem));
    }
}
