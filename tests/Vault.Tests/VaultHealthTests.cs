using Vault.Core;

namespace Vault.Tests;

public class VaultHealthTests
{
    private static (VaultStore Vault, string SavePath) VaultWithTwo()
    {
        var dir = TestSaves.TempDir();
        var save = Path.Combine(dir, "fr.sav");
        File.WriteAllBytes(save, TestSaves.FireRed([], [TestSaves.Mon(25, 135, [84, 45], pid: 0xCAFEBABE), TestSaves.Mon(1, 135, [33], pid: 0x11112222)]));
        var v = VaultStore.Open(Path.Combine(dir, "vault"));
        foreach (var m in SaveOpener.Open(save).Boxes[0].Slots.Where(m => m != null))
            v.Add(m!);
        return (v, save);
    }

    [Fact]
    public void CheckFindsMissingAndDamagedFiles()
    {
        var (v, _) = VaultWithTwo();
        Assert.True(VaultHealth.Check(v).Healthy, VaultHealth.Check(v).Summary);
        Assert.Equal(2, VaultHealth.Check(v).Pokemon);

        var uids = v.Occupied().Select(o => o.Uid).ToList();
        File.Delete(Path.Combine(v.Root, "mons", uids[0] + ".json"));
        File.WriteAllText(Path.Combine(v.Root, "mons", uids[1] + ".json"), "{ not json");
        var r = VaultHealth.Check(v);
        Assert.False(r.Healthy);
        Assert.Contains(r.Problems, p => p.Contains("missing"));
        Assert.Contains(r.Problems, p => p.Contains("can't be read"));
    }

    [Fact]
    public void BackupAndRestoreBringTheVaultBackAndCanBeUndone()
    {
        var (v, save) = VaultWithTwo();
        var archive = VaultHealth.Archive(v);
        Assert.Equal(2, System.IO.Compression.ZipFile.OpenRead(archive).Entries.Count(e => e.FullName.StartsWith("mons/") && e.FullName.EndsWith(".json")));

        // Lose one, and add a third after the backup.
        v.Remove(0, 0);
        File.WriteAllBytes(save, TestSaves.FireRed([], [TestSaves.Mon(4, 135, [10], pid: 0x33334444)]));
        v.Add(SaveOpener.Open(save).Boxes[0].Slots[0]!);
        Assert.Equal(2, v.Occupied().Count());

        var back = VaultHealth.Restore(v, archive);
        var species = back.Occupied().Select(o => back.Get(o.Uid).Species).Order().ToList();
        Assert.Equal([1, 25], species.Select(x => (int)x));
        // The Charmander added after the backup isn't lost: it's in released/, and the vault before the restore was zipped.
        Assert.Contains(Directory.GetFiles(Path.Combine(back.Root, "released"), "*.json"), f => File.ReadAllText(f).Contains("\"Species\": 4,"));
        Assert.Equal(2, VaultHealth.Archives(back).Count);
        Assert.True(VaultHealth.Check(back).Healthy);
    }

    [Fact]
    public void AutoBackupIsOncePerDay()
    {
        var (v, _) = VaultWithTwo();
        var now = new DateTime(2026, 12, 11, 9, 0, 0);
        Assert.NotNull(VaultHealth.AutoArchive(v, now));
        Assert.Null(VaultHealth.AutoArchive(v, now.AddHours(3)));
        File.SetLastWriteTime(VaultHealth.Archives(v)[0], now.AddDays(-2));
        Assert.NotNull(VaultHealth.AutoArchive(v, now.AddHours(4)));
    }

    [Fact]
    public void HistoryTellsWhatHappenedIncludingPutsIntoSaves()
    {
        var (v, _) = VaultWithTwo();
        var dir = Path.GetDirectoryName(v.Root)!;
        var other = Path.Combine(dir, "other.sav");
        File.WriteAllBytes(other, TestSaves.FireRed([], []));
        var s = SaveSession.Open(other);
        s.Stage(v.Get(v.Occupied().First().Uid), 0, 0, acceptAmber: true);
        s.Commit(v.Backups);
        var h = VaultHealth.History(v);
        Assert.StartsWith("Put Pikachu Lv", h[0].What);
        Assert.Contains("FireRed", h[0].What);
        Assert.Contains(h, e => e.What.StartsWith("Added Bulbasaur"));
    }
}
