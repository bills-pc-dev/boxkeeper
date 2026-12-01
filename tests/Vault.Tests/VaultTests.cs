using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

public class VaultTests
{
    private static OpenedSave FireRedWith(string dir, params PK3[] box)
    {
        var path = Path.Combine(dir, "firered3ds.sav");
        File.WriteAllBytes(path, TestSaves.FireRed([], box));
        return SaveOpener.Open(path);
    }

    [Fact]
    public void CopyWritesJsonAndPk3AndRefusesDuplicates()
    {
        var dir = TestSaves.TempDir();
        var s = FireRedWith(dir, TestSaves.Mon(25, 135, [84]));
        var v = VaultStore.Open(Path.Combine(dir, "vault"));
        var (box, slot, uid) = v.Add(s.Boxes[0].Slots[0]!);
        Assert.Equal((0, 0), (box, slot));
        Assert.True(File.Exists(Path.Combine(v.Root, "mons", uid + ".json")));

        // The .pk3 is what PKHeX opens: same mon back.
        var pk3 = File.ReadAllBytes(Path.Combine(v.Root, "mons", uid + ".pk3"));
        var pk = new PK3(pk3);
        Assert.Equal((ushort)Species.Pikachu, pk.Species);
        Assert.True(pk.ChecksumValid);

        Assert.Throws<InvalidOperationException>(() => v.Add(s.Boxes[0].Slots[0]!));

        // Reopening reads the same index.
        var again = VaultStore.Open(v.Root);
        Assert.Equal(uid, again.Index.Boxes[0].Slots[0]);
        Assert.Equal("Pikachu", again.Get(uid).SpeciesName);
    }

    [Fact]
    public void OldVaultFolderIsRenamedOnceWithEverythingInIt()
    {
        var dir = TestSaves.TempDir();
        var old = Path.Combine(dir, "PokemonVault");
        VaultStore.Open(old);
        File.WriteAllText(Path.Combine(old, "handheld-settings.json"), "{}");
        var now = VaultStore.Renamed(old, Path.Combine(dir, "Boxkeeper"));
        Assert.Equal(Path.Combine(dir, "Boxkeeper"), now);
        Assert.False(Directory.Exists(old));
        Assert.True(File.Exists(Path.Combine(now, "vault.json")));
        Assert.True(File.Exists(Path.Combine(now, "handheld-settings.json")));
        // Both there (a new one was already made): nothing is moved or merged.
        Directory.CreateDirectory(old);
        Assert.Equal(now, VaultStore.Renamed(old, now));
        Assert.True(Directory.Exists(old));
    }

    [Fact]
    public void TwoMacsSharingOneCloudVaultKeepEachOthersPokemon()
    {
        var dir = TestSaves.TempDir();
        var s = FireRedWith(dir, TestSaves.Mon(25, 135, [84], pid: 1), TestSaves.Mon(1, 135, [33], pid: 2),
            TestSaves.Mon(4, 135, [33], pid: 3), TestSaves.Mon(7, 135, [33], pid: 4));
        var m = s.Boxes[0].Slots.OfType<MonRecord>().ToArray();
        var root = Path.Combine(dir, "iCloud", "Boxkeeper");
        var a = VaultStore.Open(root);
        var b = VaultStore.Open(root);

        // Each Mac adds one while the other's copy of the layout is out of date: both are kept, in different slots.
        var (ab, asl, au) = a.Add(m[0]);
        Thread.Sleep(20);
        var (bb, bsl, bu) = b.Add(m[1]);
        Assert.NotEqual((ab, asl), (bb, bsl));
        Assert.True(a.Refresh());
        Assert.Equal(new[] { au, bu }.Order(), a.Occupied().Select(o => o.Uid).Order());

        // The cloud kept an older vault.json (both wrote at once): the Pokémon whose file is there comes back.
        var old = File.ReadAllText(Path.Combine(root, "vault.json"));
        a.Add(m[2]);
        File.WriteAllText(Path.Combine(root, "vault.json"), old);
        File.SetLastWriteTimeUtc(Path.Combine(root, "vault.json"), DateTime.UtcNow.AddSeconds(5));
        var c = VaultStore.Open(root);
        Assert.Equal(3, c.Occupied().Count());

        // Removed on one Mac, then the other (still showing it) tries too: it says so instead of removing something else.
        Thread.Sleep(20);
        c.Remove(bb, bsl);
        var e = Assert.Throws<InvalidOperationException>(() => b.Remove(bb, bsl));
        Assert.Contains("already", e.Message);
        Assert.Equal(2, VaultStore.Open(root).Occupied().Count());
    }

    [Fact]
    public void SortPacksTheVaultInDexOrder()
    {
        var dir = TestSaves.TempDir();
        var s = FireRedWith(dir, TestSaves.Mon(25, 135, [84], pid: 1), TestSaves.Mon(1, 135, [33], pid: 2), TestSaves.Mon(4, 135, [33], pid: 3));
        var v = VaultStore.Open(Path.Combine(dir, "vault"));
        foreach (var m in s.Boxes[0].Slots.OfType<MonRecord>())
            v.Add(m);
        v.Index.Boxes[1].Slots[5] = v.Index.Boxes[0].Slots[0];
        v.Index.Boxes[0].Slots[0] = null;
        v.Sort(VaultSort.Number);
        var names = VaultStore.Open(v.Root).Index.Boxes[0].Slots.Take(3).Select(u => v.Get(u!).SpeciesName).ToArray();
        Assert.Equal(["Bulbasaur", "Charmander", "Pikachu"], names);
        Assert.Null(v.Index.Boxes[1].Slots[5]);
        v.Sort(VaultSort.Name, 0);
        Assert.Equal("Bulbasaur", v.Get(v.Index.Boxes[0].Slots[0]!).SpeciesName);
    }

    [Fact]
    public void RemoveMovesFilesToReleased()
    {
        var dir = TestSaves.TempDir();
        var s = FireRedWith(dir, TestSaves.Mon(25, 135, [84]));
        var v = VaultStore.Open(Path.Combine(dir, "vault"));
        var (box, slot, uid) = v.Add(s.Boxes[0].Slots[0]!);
        v.Remove(box, slot);
        Assert.Null(VaultStore.Open(v.Root).Index.Boxes[box].Slots[slot]);
        Assert.False(File.Exists(Path.Combine(v.Root, "mons", uid + ".json")));
        Assert.True(File.Exists(Path.Combine(v.Root, "released", uid + ".json")));
        Assert.True(File.Exists(Path.Combine(v.Root, "released", uid + ".pk3")));
        Assert.Throws<InvalidOperationException>(() => v.Remove(box, slot));
    }

    [Fact]
    public void HackOnlyMonsKeepRawBytesButNoPk3()
    {
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, "hns3ds.sav");
        var sylveon = TestSaves.Stored(TestSaves.Mon(444, 8000, [366]));
        File.WriteAllBytes(path, TestSaves.Hns("LYRA", [], [(0, 0, sylveon)]));
        var v = VaultStore.Open(Path.Combine(dir, "vault"));
        var (_, _, uid) = v.Add(SaveOpener.Open(path).Boxes[0].Slots[0]!);
        Assert.False(File.Exists(Path.Combine(v.Root, "mons", uid + ".pk3")));
        Assert.Equal(sylveon, Convert.FromBase64String(v.Get(uid).RawBase64));
    }

    [Fact]
    public void BackupsAreKeptPrunedAndRestorable()
    {
        var dir = TestSaves.TempDir();
        var save = Path.Combine(dir, "firered3ds.sav");
        File.WriteAllBytes(save, [1, 2, 3]);
        var store = new BackupStore(Path.Combine(dir, "vault")) { Keep = 3 };
        var t = new DateTime(2026, 11, 16, 9, 0, 0);
        string first = store.Backup(save, "firered3ds", t);
        for (int i = 1; i <= 4; i++)
            store.Backup(save, "firered3ds", t.AddMinutes(i));
        Assert.Equal(3, store.List("firered3ds").Count);
        Assert.False(File.Exists(first));

        var keep = store.List("firered3ds")[0];
        File.WriteAllBytes(save, [9, 9]);
        var safety = store.Restore(keep, save, "firered3ds");
        Assert.Equal([1, 2, 3], File.ReadAllBytes(save));
        Assert.Equal([9, 9], File.ReadAllBytes(safety));
    }
}

public class VaultSyncTests
{
    [Fact]
    public void TwoVaultsEndUpWithTheSamePokemon()
    {
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, "fr.sav");
        File.WriteAllBytes(path, TestSaves.FireRed([], [TestSaves.Mon(25, 135, [84], pid: 1), TestSaves.Mon(1, 135, [33], pid: 2), TestSaves.Mon(4, 135, [10], pid: 3)]));
        var save = SaveOpener.Open(path);
        var mac = VaultStore.Open(Path.Combine(dir, "mac"));
        var hand = VaultStore.Open(Path.Combine(dir, "anbernic"));
        mac.Add(save.Boxes[0].Slots[0]!);
        mac.Add(save.Boxes[0].Slots[1]!);
        hand.Add(save.Boxes[0].Slots[1]!);
        hand.Add(save.Boxes[0].Slots[2]!);
        var r = VaultSync.Merge(mac, hand);
        Assert.Equal((1, 1), (r.ToHere, r.ToThere));
        Assert.Equal(3, mac.Occupied().Count());
        Assert.Equal(3, hand.Occupied().Count());
        Assert.Equal((0, 0), (VaultSync.Merge(mac, hand).ToHere, VaultSync.Merge(mac, hand).ToThere));

        // Removed on the handheld: removed from the Mac's vault on the next sync, not copied back.
        var (b, sl, _) = hand.Occupied().First(x => hand.Get(x.Uid).Species == 25);
        hand.Remove(b, sl);
        var r2 = VaultSync.Merge(mac, hand);
        Assert.Equal((0, 0, 1), (r2.ToHere, r2.ToThere, r2.Removed));
        Assert.Equal(2, mac.Occupied().Count());
        Assert.Equal(2, hand.Occupied().Count());
        // Copied in again on purpose: it stays.
        mac.Add(save.Boxes[0].Slots[0]!);
        VaultSync.Merge(mac, hand);
        Assert.Equal(3, mac.Occupied().Count());
    }

    [Fact]
    public void MovingToACloudFolderKeepsEveryPokemonAndIsRemembered()
    {
        var dir = TestSaves.TempDir();
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(dir, "config"));
        try
        {
            var path = Path.Combine(dir, "fr.sav");
            File.WriteAllBytes(path, TestSaves.FireRed([], [TestSaves.Mon(25, 135, [84], pid: 1), TestSaves.Mon(1, 135, [33], pid: 2)]));
            var save = SaveOpener.Open(path);
            var local = VaultStore.Open(Path.Combine(dir, "local"));
            local.Add(save.Boxes[0].Slots[0]!);
            var cloud = VaultStore.Open(Path.Combine(dir, "cloud", "Boxkeeper"));
            cloud.Add(save.Boxes[0].Slots[1]!);
            var r = VaultStore.MoveTo(local, cloud.Root);
            Assert.Equal((1, 1), (r.ToHere, r.ToThere));
            Assert.Equal(cloud.Root, VaultStore.ChosenRoot());
            Assert.Equal(2, VaultStore.Open(cloud.Root).Occupied().Count());
            VaultStore.ChooseRoot(null);
            Assert.Null(VaultStore.ChosenRoot());
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", null);
        }
    }

    [Fact]
    public void AnbernicShareIsFoundWithItsSaves()
    {
        var vols = TestSaves.TempDir();
        var share = Path.Combine(vols, "share");
        foreach (var d in new[] { "roms/gba", "saves/gba", "saves/nds", "system" })
            Directory.CreateDirectory(Path.Combine(share, d));
        File.WriteAllBytes(Path.Combine(share, "saves/gba/Pokemon Odyssey.srm"), new byte[16]);
        File.WriteAllBytes(Path.Combine(share, "saves/nds/Pokemon HeartGold.dsv"), new byte[16]);
        Assert.Equal(share, Anbernic.Mounted(vols));
        Assert.Single(Anbernic.FindSave(share, "/Users/me/saves/Pokemon Odyssey.sav"));
        Assert.Single(Anbernic.FindSave(share, "pokemon heartgold.nds"));
    }
}
