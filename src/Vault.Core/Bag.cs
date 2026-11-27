using PKHeX.Core;

namespace Vault.Core;

/// <summary>One item stack in a bag pocket or the PC: Gen 3 item index and how many.</summary>
public sealed record BagSlot(ushort Item, string Name, int Count);

/// <summary>A pocket (or the PC's item storage) as the bag editor shows it.</summary>
public sealed class BagPouch
{
    public required InventoryType Type { get; init; }
    public required string Name { get; init; }
    public required int Capacity { get; init; }
    public required List<BagSlot> Slots { get; init; }
    /// <summary>Items this pocket can hold in this game, by name.</summary>
    public required IReadOnlyList<(ushort Item, string Name)> Allowed { get; init; }
    internal Func<ushort, int> MaxCount { get; init; } = _ => 999;
    /// <summary>What the file had, so odd stacks already there (cheats, events) aren't flagged unless changed.</summary>
    internal IReadOnlyList<BagSlot> Original { get; init; } = [];
    public int Max(ushort item) => MaxCount(item);
}

/// <summary>
/// Bag and PC items for saves PKHeX writes itself (retail FRLG/RSE and FireRed 3DS, whose bag sits where
/// retail's does), and FireRed-based hacks (Odyssey...) with the item names and pockets their ROM has.
/// </summary>
public static class Bag
{
    public static bool Supported(SaveSession s, out string why)
    {
        why = "";
        if (!s.CanWrite(out why))
            return false;
        if (s.WriteTarget is DsTarget)
            return true;
        if (s.RetailSav == null && MovedPockets(s) != null)
            return true;
        if (s.View.Game == GameId.SwSh3ds || s.RetailSav == null)
        {
            why = "Bag editing works for FireRed/LeafGreen, Ruby/Sapphire/Emerald, FireRed 3DS and hacks whose bag the vault can find "
                  + "through the game's ROM (Odyssey, Unbound, Lazarus). This one keeps its bag somewhere the vault can't find yet"
                  + (s.Table == null ? " (or its ROM isn't next to the save)." : ".");
            return false;
        }
        if (!s.IsRetailMap && HackItems(s) == null)
        {
            why = "This hack's item list couldn't be read from its ROM, so its bag can't be edited safely. Pick the game's ROM for this save first.";
            return false;
        }
        return true;
    }

    private static readonly InventoryType[] PocketOrder =
        [InventoryType.Items, InventoryType.KeyItems, InventoryType.Balls, InventoryType.TMHMs, InventoryType.Berries];

    /// <summary>
    /// A hack that moved and enlarged its bag (Odyssey, Unbound, Lazarus): each pocket's slots in the save, found through
    /// the ROM, when every pocket is in the save and reads as items this ROM has, and the quantity key. Null otherwise.
    /// </summary>
    private static (List<(InventoryType Type, int Capacity, Memory<byte>[] Slots)> Pockets, ushort Key)? MovedPockets(SaveSession s, SaveTarget? target = null)
    {
        target ??= s.WriteTarget;
        if (s.Table is not { } t || t.RomItems.Count < 300)
            return null;
        if (target is Hns3dsTarget h && t.SaveBlockBag is { } sbb)
            return SaveBlockPockets(h, t, sbb);
        if (target is not CfruTarget c || t.BagPockets is not { } bp)
            return null;
        // Two ways hacks keep the bag in the save (CFRU's, Odyssey's): use the one where every pocket reads as this
        // ROM's items, and that actually holds some (a real bag always has key items).
        List<(InventoryType, int, Memory<byte>[])>? best = null;
        int bestCount = 0;
        foreach (bool odyssey in new[] { false, true })
        {
            var list = new List<(InventoryType, int, Memory<byte>[])>();
            int count = 0;
            for (int i = 0; i < bp.Count && list != null; i++)
            {
                var slots = new Memory<byte>[bp[i].Capacity];
                for (int k = 0; k < slots.Length; k++)
                {
                    if (c.BagSlot(bp[i].Ram + (uint)k * 4, odyssey) is not { } slot)
                    {
                        list = null;
                        break;
                    }
                    slots[k] = slot;
                    var sp = slot.Span;
                    int item = BitConverter.ToUInt16(sp), n = BitConverter.ToUInt16(sp[2..]) ^ c.BagKey;
                    if (item == 0)
                        continue;
                    if (!t.RomItems.ContainsKey(item) || n > 999)
                    {
                        list = null;   // not a bag: the vault would be guessing
                        break;
                    }
                    count++;
                }
                list?.Add((PocketOrder[i], bp[i].Capacity, slots));
            }
            if (list != null && count > bestCount)
                (best, bestCount) = (list, count);
        }
        return best == null ? null : (best, c.BagKey);
    }

    /// <summary>
    /// Expansion hacks (Lazarus): pockets at the SaveBlock1 offsets the ROM gives. The quantity key sits somewhere in
    /// SaveBlock2 that differs between builds, so it's the one that makes every stack in the bag 1 to 999.
    /// </summary>
    private static (List<(InventoryType, int, Memory<byte>[])>, ushort)? SaveBlockPockets(Hns3dsTarget h, PortTable t,
        IReadOnlyList<(int Sb1Offset, int Capacity)> sbb)
    {
        var list = new List<(InventoryType, int, Memory<byte>[])>();
        var raw = new List<int>();
        for (int i = 0; i < sbb.Count; i++)
        {
            var slots = new Memory<byte>[sbb[i].Capacity];
            for (int k = 0; k < slots.Length; k++)
            {
                if (h.BagSlot(sbb[i].Sb1Offset + k * 4) is not { } slot)
                    return null;
                slots[k] = slot;
                int item = BitConverter.ToUInt16(slot.Span);
                if (item == 0)
                    continue;
                if (!t.RomItems.ContainsKey(item))
                    return null;
                raw.Add(BitConverter.ToUInt16(slot.Span[2..]));
            }
            list.Add((PocketOrder[i], sbb[i].Capacity, slots));
        }
        if (raw.Count < 3)
            return null;   // too few stacks to be sure of the key
        // A wrong key that happens to fit too leaves some stacks bigger: take the one with the smallest stacks.
        var keys = Enumerable.Range(0, 0x80).Select(i => (ushort)h.Sb2U32(i * 4))
            .Where(k => raw.All(q => (q ^ k) is >= 1 and <= 999)).Distinct()
            .Select(k => (Key: k, Sum: raw.Sum(q => q ^ k))).OrderBy(x => x.Sum).ToList();
        return keys.Count == 0 || keys.Count > 1 && keys[1].Sum == keys[0].Sum ? null : (list, keys[0].Key);
    }

    /// <summary>A FireRed-based hack's own items (names and pockets from its ROM), or null for retail saves.</summary>
    private static IReadOnlyDictionary<int, (string Name, int Pocket)>? HackItems(SaveSession s) =>
        s.IsRetailMap || s.Table is not { RomItems.Count: > 300 } t ? null : t.RomItems;

    /// <summary>Which of the game's own pocket numbers an editor pocket takes.</summary>
    private static bool InPocket(InventoryType t, int pocket) => t switch
    {
        InventoryType.Items => pocket == 1,
        InventoryType.KeyItems => pocket == 2,
        InventoryType.Balls => pocket == 3,
        InventoryType.TMHMs => pocket == 4,
        InventoryType.Berries => pocket == 5,
        InventoryType.PCItems => pocket is 1 or 3 or 4 or 5,
        _ => false,
    };

    private static string Label(InventoryType t) => t switch
    {
        InventoryType.Items => "Items",
        InventoryType.KeyItems => "Key Items",
        InventoryType.Balls => "Poké Balls",
        InventoryType.TMHMs => "TMs & HMs",
        InventoryType.Berries => "Berries",
        InventoryType.PCItems => "PC",
        _ => t.ToString(),
    };

    /// <summary>The bag as it is in the file.</summary>
    public static IReadOnlyList<BagPouch> Read(SaveSession s)
    {
        if (s.RetailSav == null && MovedPockets(s) is { } moved)
            return ReadMoved(s, moved.Pockets, moved.Key);
        SaveFile sav = s.RetailSav ?? (s.WriteTarget as DsTarget)?.Sav ?? throw new InvalidOperationException("This save's bag can't be edited.");
        var names = GameInfo.Strings.GetItemStrings(sav.Context, sav.Version);
        var bag = (PlayerBag)sav.Inventory;
        var hack = HackItems(s);
        // Hacks: the game's own names (their ids can mean other items than retail's).
        string N(int i) => hack != null ? hack.TryGetValue(i, out var h) && h.Name.Length > 0 ? h.Name : $"item #{i}"
            : i < names.Length ? names[i] : $"item #{i}";
        IEnumerable<ushort> AllowedIn(InventoryPouch p) => hack != null
            ? hack.Where(x => x.Key > 0 && x.Value.Name.Length > 0 && x.Value.Name != "????????" && InPocket(p.Type, x.Value.Pocket)).Select(x => (ushort)x.Key)
            : p.GetAllItems().ToArray().Where(i => i != 0);
        return bag.Pouches.Select(p => new BagPouch
        {
            Type = p.Type,
            Name = Label(p.Type),
            Capacity = p.Items.Length,
            Slots = p.Items.Where(i => i.Index != 0 && i.Count > 0).Select(i => new BagSlot((ushort)i.Index, N(i.Index), i.Count)).ToList(),
            Original = p.Items.Where(i => i.Index != 0 && i.Count > 0).Select(i => new BagSlot((ushort)i.Index, N(i.Index), i.Count)).ToList(),
            Allowed = AllowedIn(p).Select(i => (i, N(i))).OrderBy(x => x.Item2, StringComparer.OrdinalIgnoreCase).ToList(),
            MaxCount = item => hack != null ? (p.Type is InventoryType.KeyItems ? 1 : 999) : bag.GetMaxCount(p.Type, item),
        }).ToList();
    }

    private static List<BagPouch> ReadMoved(SaveSession s, List<(InventoryType Type, int Capacity, Memory<byte>[] Slots)> moved, ushort key)
    {
        var items = s.Table!.RomItems;
        string N(int i) => items.TryGetValue(i, out var h) && h.Name.Length > 0 ? h.Name : $"item #{i}";
        return moved.Select(p =>
        {
            var slots = new List<BagSlot>();
            for (int k = 0; k < p.Capacity; k++)
            {
                var sp = p.Slots[k].Span;
                ushort item = BitConverter.ToUInt16(sp);
                int count = BitConverter.ToUInt16(sp[2..]) ^ key;
                if (item != 0 && count > 0)
                    slots.Add(new BagSlot(item, N(item), count));
            }
            return new BagPouch
            {
                Type = p.Type,
                Name = Label(p.Type),
                Capacity = p.Capacity,
                Slots = slots,
                Original = slots.ToList(),
                Allowed = items.Where(x => x.Key > 0 && x.Value.Name != "????????" && InPocket(p.Type, x.Value.Pocket))
                    .Select(x => ((ushort)x.Key, N(x.Key))).OrderBy(x => x.Item2, StringComparer.OrdinalIgnoreCase).ToList(),
                MaxCount = _ => p.Type == InventoryType.KeyItems ? 1 : 999,
            };
        }).ToList();
    }

    /// <summary>Problems with an edited bag (empty when it can be written).</summary>
    public static List<string> Problems(IReadOnlyList<BagPouch> pouches)
    {
        var p = new List<string>();
        foreach (var pouch in pouches)
        {
            if (pouch.Slots.Count > pouch.Capacity)
                p.Add($"{pouch.Name} holds at most {pouch.Capacity} different items.");
            foreach (var s in pouch.Slots.Where(x => !pouch.Original.Any(o => o.Item == x.Item && o.Count == x.Count)))
            {
                if (!pouch.Allowed.Any(a => a.Item == s.Item))
                    p.Add($"{s.Name} can't go in {pouch.Name}.");
                if (s.Count < 1 || s.Count > pouch.Max(s.Item))
                    p.Add($"{s.Name}: {pouch.Name} takes 1 to {pouch.Max(s.Item)}.");
            }
            // Some hacks keep a second stack past 999 (Unbound): only a new doubling is a problem.
            if (pouch.Slots.GroupBy(s => s.Item).Any(g => g.Count() > Math.Max(1, pouch.Original.Count(o => o.Item == g.Key))))
                p.Add($"{pouch.Name} lists an item twice.");
        }
        return p;
    }

    /// <summary>
    /// Writes the bag: backs the file up, writes it, reads it back and puts the backup back if anything
    /// didn't land. Only when no Pokémon changes are waiting (Save or Discard them first).
    /// </summary>
    public static string Commit(SaveSession s, IReadOnlyList<BagPouch> pouches, BackupStore backups)
    {
        if (s.Dirty)
            throw new InvalidOperationException("Save or discard the Pokémon changes first, then edit the bag.");
        if (Problems(pouches) is { Count: > 0 } problems)
            throw new InvalidOperationException(string.Join(" ", problems));
        return s.CommitWith(backups, target =>
        {
            if (target is CfruTarget or Hns3dsTarget)
            {
                var (moved, key) = MovedPockets(s, target) ?? throw new InvalidOperationException("This save's bag can't be found any more.");
                foreach (var (type, cap, slots) in moved)
                {
                    var want = pouches.FirstOrDefault(x => x.Type == type);
                    if (want == null)
                        continue;
                    for (int i = 0; i < cap; i++)
                    {
                        var sp = slots[i].Span;
                        sp.Clear();
                        if (i < want.Slots.Count)
                        {
                            BitConverter.TryWriteBytes(sp, want.Slots[i].Item);
                            BitConverter.TryWriteBytes(sp[2..], (ushort)(want.Slots[i].Count ^ key));
                        }
                    }
                }
                return;
            }
            SaveFile sav = target is DsTarget d ? d.Sav : ((RetailTarget)target).Sav;
            var bag = (PlayerBag)sav.Inventory;
            foreach (var p in bag.Pouches)
            {
                var want = pouches.FirstOrDefault(x => x.Type == p.Type);
                if (want == null)
                    continue;
                foreach (var it in p.Items)
                    it.Clear();
                for (int i = 0; i < want.Slots.Count; i++)
                {
                    p.Items[i].Index = want.Slots[i].Item;
                    p.Items[i].Count = want.Slots[i].Count;
                }
            }
            bag.CopyTo(sav);
        }, check: again =>
        {
            var back = Read(again);
            return pouches.All(w => back.First(b => b.Type == w.Type).Slots.Select(x => (x.Item, x.Count))
                .SequenceEqual(w.Slots.Select(x => (x.Item, x.Count))));
        });
    }
}
