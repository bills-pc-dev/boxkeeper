using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

public class BagTests
{
    private const string Saves = "/mnt/project-files/vault-test-saves/";

    private static string Copy(string name)
    {
        var path = Path.Combine(TestSaves.TempDir(), Path.GetFileName(name));
        File.Copy(Saves + name, path);
        return path;
    }

    [Fact]
    public void FireRed3dsBagEditsAreWrittenAndReadBack()
    {
        if (!File.Exists(Saves + "3ds/oldxl/firered3ds.sav"))
            return;
        var path = Copy("3ds/oldxl/firered3ds.sav");
        var s = SaveSession.Open(path);
        Assert.True(Bag.Supported(s, out var why), why);
        var bag = Bag.Read(s);
        var items = bag.First(p => p.Type == InventoryType.Items);
        Assert.Contains(items.Slots, x => x.Name == "Rare Candy");
        var leftovers = items.Allowed.First(a => a.Name == "Leftovers");
        items.Slots.RemoveAll(x => x.Item == leftovers.Item);
        items.Slots.Add(new BagSlot(leftovers.Item, leftovers.Name, 3));
        var pc = bag.First(p => p.Type == InventoryType.PCItems);
        pc.Slots.Add(new BagSlot(leftovers.Item, leftovers.Name, 500));
        Assert.True(Bag.Problems(bag).Count == 0, string.Join(" | ", Bag.Problems(bag)));

        var backup = Bag.Commit(s, bag, new BackupStore(Path.Combine(Path.GetDirectoryName(path)!, "vault")));
        Assert.True(File.Exists(backup));
        var again = Bag.Read(SaveSession.Open(path));
        Assert.Contains(again.First(p => p.Type == InventoryType.Items).Slots, x => x.Name == "Leftovers" && x.Count == 3);
        Assert.Contains(again.First(p => p.Type == InventoryType.PCItems).Slots, x => x.Name == "Leftovers" && x.Count == 500);
        Assert.True(SaveOpener.Open(path).ChecksumsOk);
        Assert.Equal(SaveOpener.Open(backup).AllMons.Count(), SaveOpener.Open(path).AllMons.Count());
    }

    [Fact]
    public void OdysseyBagUsesItsOwnItemsAndIsWrittenBack()
    {
        var rom = RomMovesTestsRom.Path();
        if (rom == null || !File.Exists(Saves + "pocket/Pokemon Odyssey.sav"))
            return;
        var path = Copy("pocket/Pokemon Odyssey.sav");
        var table = RomTable.FromRom(rom);
        var s = SaveSession.Open(path, null, table);
        Assert.True(Bag.Supported(s, out var why), why);
        var bag = Bag.Read(s);
        var items = bag.First(p => p.Type == InventoryType.Items);
        // Odyssey moved and enlarged its bag (400 items, 60 key items, 28 balls, 128 TMs, 67 berries), found through its ROM.
        Assert.Equal(400, items.Capacity);
        Assert.Contains(items.Slots, x => x.Name == "Medica" && x.Count == 7);
        Assert.Contains(bag.First(p => p.Type == InventoryType.KeyItems).Slots, x => x.Name == "Town Map");
        Assert.Contains(bag.First(p => p.Type == InventoryType.Balls).Slots, x => x.Count == 10);
        Assert.Contains(bag.First(p => p.Type == InventoryType.Berries).Slots, x => x.Name == "Oran Berry");
        // Names come from Odyssey's own item table, and each pocket offers only its own kind of item.
        Assert.All(items.Slots, x => Assert.Equal(table.RomItems[x.Item].Name, x.Name));
        Assert.All(items.Allowed, a => Assert.Equal(1, table.RomItems[a.Item].Pocket));
        Assert.All(bag.First(p => p.Type == InventoryType.Balls).Allowed, a => Assert.Equal(3, table.RomItems[a.Item].Pocket));
        var candy = items.Allowed.First(a => a.Name.Equals("Rare Candy", StringComparison.OrdinalIgnoreCase));
        items.Slots.RemoveAll(x => x.Item == candy.Item);
        items.Slots.Add(new BagSlot(candy.Item, candy.Name, 42));
        var monsBefore = SaveOpener.Open(path, null, table).AllMons.Count();
        Bag.Commit(s, bag, new BackupStore(Path.Combine(Path.GetDirectoryName(path)!, "vault")));
        var again = Bag.Read(SaveSession.Open(path, null, table));
        Assert.Contains(again.First(p => p.Type == InventoryType.Items).Slots, x => x.Item == candy.Item && x.Count == 42);
        Assert.Equal(monsBefore, SaveOpener.Open(path, null, table).AllMons.Count());
    }

    /// <summary>Unbound (personal use only: its ROM is never stored with the tests) is checked when VAULT_UNBOUND_ROM points at it.</summary>
    [Fact]
    public void UnboundBagIsFoundThroughItsRomAndWrittenBack()
    {
        var rom = Environment.GetEnvironmentVariable("VAULT_UNBOUND_ROM");
        if (rom == null || !File.Exists(rom) || !File.Exists(Saves + "pocket/Pokemon Unbound.sav"))
            return;
        var path = Copy("pocket/Pokemon Unbound.sav");
        var table = RomTable.FromRom(rom);
        Assert.NotNull(table.BagPockets);
        var s = SaveSession.Open(path, null, table);
        Assert.True(Bag.Supported(s, out var why), why);
        var bag = Bag.Read(s);
        foreach (var p in bag)
            Console.WriteLine($"{p.Name} {p.Capacity}: " + string.Join(", ", p.Slots.Take(8).Select(x => $"{x.Name} x{x.Count}")));
        Assert.Equal(450, bag.First(p => p.Type == InventoryType.Items).Capacity);
        Assert.NotEmpty(bag.First(p => p.Type == InventoryType.KeyItems).Slots);
        var items = bag.First(p => p.Type == InventoryType.Items);
        var first = items.Slots[0];
        items.Slots[0] = first with { Count = first.Count == 999 ? 998 : first.Count + 1 };
        var monsBefore = SaveOpener.Open(path, null, table).AllMons.Count();
        Bag.Commit(s, bag, new BackupStore(Path.Combine(Path.GetDirectoryName(path)!, "vault")));
        var again = Bag.Read(SaveSession.Open(path, null, table));
        Assert.Equal(items.Slots[0].Count, again.First(p => p.Type == InventoryType.Items).Slots[0].Count);
        Assert.Equal(monsBefore, SaveOpener.Open(path, null, table).AllMons.Count());
    }

    [Fact]
    public void WrongPocketAndTooManyAreRefused()
    {
        if (!File.Exists(Saves + "3ds/oldxl/firered3ds.sav"))
            return;
        var s = SaveSession.Open(Copy("3ds/oldxl/firered3ds.sav"));
        var bag = Bag.Read(s);
        var balls = bag.First(p => p.Type == InventoryType.Balls);
        var potion = bag.First(p => p.Type == InventoryType.Items).Allowed.First(a => a.Name == "Potion");
        balls.Slots.Add(new BagSlot(potion.Item, potion.Name, 1));
        balls.Slots.Add(new BagSlot(balls.Allowed[0].Item, balls.Allowed[0].Name, 5000));
        var problems = Bag.Problems(bag);
        Assert.Contains(problems, p => p.Contains("can't go in"));
        Assert.Contains(problems, p => p.Contains("takes 1 to"));
    }

    [Fact]
    public void HacksAreNotOffered()
    {
        if (!File.Exists(Saves + "3ds/newxl/hns3ds.sav"))
            return;
        Assert.False(Bag.Supported(SaveSession.Open(Copy("3ds/newxl/hns3ds.sav")), out var why));
        Assert.Contains("can't find", why);
    }
}
