using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

/// <summary>Save tracking: newest by play time, split playthroughs flagged, Continue on… backs up and fits the target's file shape.</summary>
public class SaveTrackerTests
{
    private static byte[] FireRedAt(int hours, int minutes, string ot = "BEN")
    {
        var raw = TestSaves.FireRed([TestSaves.Mon(1, 135, [33, 45])], []);
        var sav = (SAV3)SaveUtil.GetSaveFile(raw)!;
        sav.PlayedHours = hours;
        sav.PlayedMinutes = minutes;
        sav.OT = ot;
        return sav.Write().ToArray();
    }

    private static SavePlace Place(string dir, string name, byte[]? bytes, string file = "firered.sav")
    {
        var path = Path.Combine(dir, name, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (bytes != null)
            File.WriteAllBytes(path, bytes);
        return new SavePlace { Name = name, Kind = "card", Path = path };
    }

    [Fact]
    public void NewestIsTheOneWithMostPlayTime()
    {
        var dir = TestSaves.TempDir();
        var mac = Place(dir, "Mac", FireRedAt(10, 5));
        var anbernic = Place(dir, "Anbernic", FireRedAt(12, 40));
        var pocket = Place(dir, "Pocket", FireRedAt(10, 5));
        var gone = new SavePlace { Name = "Old XL", Kind = "3ds", Host = "127.0.0.1", Port = 1, Path = "/3ds/firered3ds/firered3ds.sav" };
        var other = Place(dir, "EverDrive", FireRedAt(3, 0, "ASH"));
        var copies = SaveTracker.Scan([mac, anbernic, pocket, gone, other], null, null);

        var by = copies.ToDictionary(c => c.Place.Name);
        Assert.Equal(CopyState.Newest, by["Anbernic"].State);
        Assert.Equal(CopyState.Older, by["Mac"].State);
        Assert.Contains("2:35", by["Mac"].Note);
        Assert.Equal(CopyState.Older, by["Pocket"].State);
        Assert.Equal(CopyState.Unreachable, by["Old XL"].State);
        // A different trainer is another playthrough, not "older".
        Assert.Equal(CopyState.OtherTrainer, by["EverDrive"].State);
    }

    [Fact]
    public void ContinueOnBacksUpThenCopiesAndRemembers()
    {
        var dir = TestSaves.TempDir();
        var anbernic = Place(dir, "Anbernic", FireRedAt(12, 40), "Pokemon - FireRed.srm");
        var pocket = Place(dir, "Pocket", FireRedAt(10, 5));
        var backups = new BackupStore(Path.Combine(dir, "vault"));
        var copies = SaveTracker.Scan([anbernic, pocket], "fr", null);
        var newest = copies.Single(c => c.State == CopyState.Newest);

        var r = SaveTracker.ContinueOn(newest, pocket, backups, "fr");
        Assert.NotNull(r.Backup);
        Assert.True(File.Exists(r.Backup));
        Assert.Equal(File.ReadAllBytes(anbernic.Path), File.ReadAllBytes(pocket.Path));
        Assert.Equal(pocket.LastSha, DeviceSync.Sha(File.ReadAllBytes(pocket.Path)));

        var again = SaveTracker.Scan([anbernic, pocket], "retail", null);
        Assert.Contains(again, c => c.State == CopyState.SameAsNewest);
        Assert.Contains("already has", SaveTracker.ContinueOn(again.First(c => c.State == CopyState.Newest), pocket, backups, "fr").Message);
    }

    [Fact]
    public void BothPlayedSinceLastMatchIsFlagged()
    {
        var dir = TestSaves.TempDir();
        var a = Place(dir, "Anbernic", FireRedAt(12, 40));
        var b = Place(dir, "New XL", FireRedAt(11, 0));
        a.LastSha = "old";
        b.LastSha = "old";
        var copies = SaveTracker.Scan([a, b], null, null);
        Assert.Equal(CopyState.BothPlayed, copies.Single(c => c.Place.Name == "New XL").State);
    }

    [Fact]
    public void ContinueOnFitsTheTargetsShape()
    {
        var dir = TestSaves.TempDir();
        var full = FireRedAt(5, 0);
        var withClock = full.Concat(new byte[16]).ToArray(); // mGBA-style 16-byte RTC block
        var mgba = Place(dir, "mGBA", withClock);
        var src = Place(dir, "Pocket", FireRedAt(6, 0));
        var copies = SaveTracker.Scan([mgba, src], null, null);
        SaveTracker.ContinueOn(copies.Single(c => c.State == CopyState.Newest), mgba, new BackupStore(Path.Combine(dir, "v")), "fr");
        var written = File.ReadAllBytes(mgba.Path);
        Assert.Equal(withClock.Length, written.Length);
        Assert.Equal(360, SaveTracker.Facts(written, null, null)!.PlayMinutes);
    }

    [Fact]
    public void AnotherGamesSaveCantTakePart()
    {
        var facts = SaveTracker.Facts(FireRedAt(1, 0), "hns3ds", null);
        Assert.Null(facts);
    }

    [Fact]
    public void PortSavesAndGbaSavesNeverStandInForEachOther()
    {
        var dir = TestSaves.TempDir();
        var port = Place(dir, "This Mac", FireRedAt(5, 0), "firered3ds.sav");
        port.Kind = "mac";
        var anbernic = Place(dir, "Anbernic", FireRedAt(9, 0), "Pokemon - Fire Red Version (U) (V1.1).srm");
        var copies = SaveTracker.Scan([port, anbernic], GameId.FireRed3ds, null);
        Assert.Equal(CopyState.Newest, copies[0].State);
        Assert.Equal(CopyState.OtherFormat, copies[1].State);
        var gba = SaveTracker.Scan([port, anbernic], "fr", null);
        Assert.Equal(CopyState.OtherFormat, gba[0].State);
        Assert.Equal(CopyState.Newest, gba[1].State);
        Assert.Throws<InvalidOperationException>(() => SaveTracker.ContinueOn(gba[1], port, new BackupStore(Path.Combine(dir, "v")), "fr"));
        Assert.Equal(DeviceSync.Sha(FireRedAt(5, 0)).Length, DeviceSync.Sha(File.ReadAllBytes(port.Path)).Length);
    }
}

public class SaveTrackerRealSaves
{
    [Theory]
    [InlineData("3ds/newxl/hns3ds.sav", "hns3ds")]
    [InlineData("3ds/newxl/firered3ds.sav", "gen3-frlg")]
    [InlineData("pocket/Pokémon Heart and Soul (v2.0.4).sav", "gen3-rse")]
    [InlineData("pocket/Pokemon Unbound.sav", "cfru")]
    public void FamiliesOfRealSaves(string name, string family)
    {
        var path = "/mnt/project-files/vault-test-saves/" + name;
        if (!File.Exists(path))
            return;
        Assert.Equal(family, SaveTracker.Family(File.ReadAllBytes(path)));
    }
}
