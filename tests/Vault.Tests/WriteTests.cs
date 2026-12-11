using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

public class WriteTests
{
    private static string FireRedFile(string dir, string name, params PK3[] box)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, TestSaves.FireRed([], box));
        return path;
    }

    [Fact]
    public void RetailMonGoesIntoAnotherSaveUnchanged()
    {
        var dir = TestSaves.TempDir();
        var from = SaveOpener.Open(FireRedFile(dir, "a.sav", TestSaves.Mon(25, 135, [84, 45], pid: 0xCAFEBABE)));
        var mon = from.Boxes[0].Slots[0]!;
        var toPath = FireRedFile(dir, "b.sav", TestSaves.Mon(1, 135, [33]));
        var to = SaveOpener.Open(toPath);
        var backups = new BackupStore(Path.Combine(dir, "vault"));

        Assert.Empty(SaveWriter.Check(to, mon, 0, 4).Amber);
        Assert.Contains("isn't empty", SaveWriter.Check(to, mon, 0, 0).Red.Single());

        var backup = SaveWriter.Put(to, mon, 0, 4, backups, acceptAmber: false);
        Assert.True(File.Exists(backup));
        var again = SaveOpener.Open(toPath);
        var put = again.Boxes[0].Slots[4]!;
        Assert.Equal((Species.Pikachu, 0xCAFEBABEu), ((Species)put.Species, put.Pid));
        Assert.Equal(["Thunder Shock", "Growl"], put.Moves.Select(m => m.Name));
        Assert.Equal((ushort)Species.Bulbasaur, again.Boxes[0].Slots[0]!.Species);
        Assert.True(again.ChecksumsOk);
    }

    private static MonRecord HackIllumise() => new()
    {
        Origin = GameId.Cfru, Format = "cfru100", Species = (ushort)Species.Illumise, SpeciesName = "Illumise",
        Nickname = "Illumise", Level = 5, Exp = 65, Pid = 0x3E6F1E21, Tid = 26617, Sid = 11930, OtName = "Nyx",
        Gender = "F", AbilitySlot = 2, Friendship = 70, Ball = 4, MetLevel = 5, MetLocation = 95, Version = 4,
        Language = 2, ChecksumOk = true, Ivs = [31, 31, 31, 31, 31, 31],
        Moves = [new MoveSlot(204, 204, "Charm", 20, 0), new MoveSlot(390, 0, "Spring Tango", 15, 0)],
    };

    [Fact]
    public void HackMonIsRebuiltWithAmberChanges()
    {
        var dir = TestSaves.TempDir();
        var path = FireRedFile(dir, "fr.sav", TestSaves.Mon(1, 135, [33]));
        var to = SaveOpener.Open(path);
        var backups = new BackupStore(Path.Combine(dir, "vault"));
        var mon = HackIllumise();

        var check = SaveWriter.Check(to, mon, 0, 1);
        Assert.True(check.CanPut);
        Assert.Equal(3, check.Amber.Count);   // Spring Tango, hidden ability, flagged by the legality check
        Assert.Contains(check.Amber, a => a.Contains("legality check"));
        Assert.Throws<InvalidOperationException>(() => SaveWriter.Put(to, mon, 0, 1, backups, acceptAmber: false));
        Assert.Equal(TestSaves.FireRed([], [TestSaves.Mon(1, 135, [33])]), File.ReadAllBytes(path));

        SaveWriter.Put(to, mon, 0, 1, backups, acceptAmber: true);
        var put = SaveOpener.Open(path).Boxes[0].Slots[1]!;
        Assert.Equal((Species.Illumise, 0x3E6F1E21u, "Nyx", 26617), ((Species)put.Species, put.Pid, put.OtName, (int)put.Tid));
        Assert.Equal(["Charm"], put.Moves.Select(m => m.Name));
        Assert.Equal(5, put.Level);
        Assert.Equal([31, 31, 31, 31, 31, 31], put.Ivs);
        Assert.Empty(put.Warnings);
    }

    [Fact]
    public void LaterGenerationSpeciesAreRed()
    {
        var dir = TestSaves.TempDir();
        var to = SaveOpener.Open(FireRedFile(dir, "fr.sav"));
        var mon = HackIllumise();
        mon.Species = (ushort)Species.Sylveon;
        mon.SpeciesName = "Sylveon";
        Assert.Contains("doesn't exist in Generation 3", SaveWriter.Check(to, mon, 0, 0).Red.Single());
    }

    [Fact]
    public void CartridgeShapeIsKept()
    {
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, "Pokemon - FireRed.sav");
        var rtc = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
        File.WriteAllBytes(path, [.. TestSaves.FireRed([], []), .. rtc]);
        var to = SaveOpener.Open(path);
        SaveWriter.Put(to, HackIllumise(), 0, 0, new BackupStore(Path.Combine(dir, "vault")), acceptAmber: true);
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(0x20000 + 16, bytes.Length);
        Assert.Equal(rtc, bytes[^16..]);
        Assert.Equal((ushort)Species.Illumise, SaveOpener.Open(path).Boxes[0].Slots[0]!.Species);
    }

    [Fact]
    public void HackSavesAreWritableExceptThePksmCopy()
    {
        foreach (var g in new[] { GameId.Cfru, GameId.Unbound3ds, GameId.HnS3ds, "emerald-expansion" })
            Assert.True(SaveWriter.Writable(new OpenedSave { Path = "x.sav", Game = g, GameName = g, ChecksumsOk = true }, out _));
        Assert.False(SaveWriter.Writable(new OpenedSave { Path = "/sd/hns3ds-pksm.sav", Game = GameId.HnS3ds, GameName = "HnS", ChecksumsOk = true }, out var why));
        Assert.Contains("hns3ds.sav", why);
    }
    [Fact]
    public void SessionStagesUndoesAndWritesOnlyOnCommit()
    {
        var dir = TestSaves.TempDir();
        var path = FireRedFile(dir, "fr.sav", TestSaves.Mon(1, 135, [33]));
        var before = File.ReadAllBytes(path);
        var backups = new BackupStore(Path.Combine(dir, "vault"));
        var session = SaveSession.Open(path);

        var a = HackIllumise();
        var b = HackIllumise();
        b.Pid = 0x11112222;
        session.Stage(a, 0, 1, acceptAmber: true);
        session.Stage(b, 0, 2, acceptAmber: true);
        Assert.Contains("isn't empty", session.Check(HackIllumise(), 0, 1).Red.Single());
        Assert.Equal(["Charm"], session.View.Boxes[0].Slots[1]!.Moves.Select(m => m.Name));   // preview = what gets written
        Assert.Equal(before, File.ReadAllBytes(path));

        Assert.Equal(0x11112222u, session.Undo()!.Mon.Pid);
        Assert.Null(session.View.Boxes[0].Slots[2]);
        Assert.Equal(before, File.ReadAllBytes(path));

        session.Commit(backups);
        Assert.False(session.Dirty);
        var again = SaveOpener.Open(path);
        Assert.Equal((ushort)Species.Illumise, again.Boxes[0].Slots[1]!.Species);
        Assert.Null(again.Boxes[0].Slots[2]);
        Assert.Equal(before, File.ReadAllBytes(backups.List(again.Game, "fr").Single()));
    }

    [Fact]
    public void SessionRefusesWhenTheFileChangedUnderIt()
    {
        var dir = TestSaves.TempDir();
        var path = FireRedFile(dir, "fr.sav");
        var session = SaveSession.Open(path);
        session.Stage(HackIllumise(), 0, 0, acceptAmber: true);
        File.WriteAllBytes(path, TestSaves.FireRed([], [TestSaves.Mon(4, 135, [10])]));
        Assert.Throws<IOException>(() => session.Commit(new BackupStore(Path.Combine(dir, "vault"))));
        Assert.Equal((ushort)Species.Charmander, SaveOpener.Open(path).Boxes[0].Slots[0]!.Species);
        session.Discard();
        Assert.False(session.Dirty);
    }
}
