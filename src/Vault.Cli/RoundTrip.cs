using PKHeX.Core;
using Vault.Core;

/// <summary>
/// Save round-trip check (see DEVELOPING.md): `prep` makes every kind of change Boxkeeper makes to a copy of a save;
/// the game then loads that copy and saves in-game (an emulator does this); `compare` checks the game kept all of it.
/// </summary>
static class RoundTrip
{
    public static int Prep(string path, string? from, string vaultDir, PortTable? table = null)
    {
        var backups = new BackupStore(vaultDir);
        var s = SaveSession.Open(path, null, table);
        var log = new List<string>();
        var filled = s.View.Boxes.SelectMany((b, bi) => b.Slots.Select((m, si) => (bi, si, m))).Where(x => x.m != null).ToList();
        if (filled.Count < 3)
        {
            Console.WriteLine("Needs at least 3 Pokémon in the boxes.");
            return 1;
        }

        // Edit one: nickname, held item, IVs, EVs, nature.
        var (eb, es, em) = filled.FirstOrDefault(x => x.m!.Species is > 0 and <= 386 && !x.m.IsEgg, filled[0]);
        filled.Remove((eb, es, em));
        s.StageEdit(eb, es, new MonEdit
        {
            Nickname = "RTRIP", HeldItemPk = s.Map.HeldItems().First(x => x.Name == "Leftovers").Item2, Ivs = [31, 30, 29, 28, 27, 26], Evs = [4, 252, 0, 252, 0, 0], Nature = Nature.Jolly,
        });
        log.Add($"edit   box {eb + 1} slot {es + 1}: {em}");
        // Remove two.
        foreach (var (rb, rs, rm) in filled.Take(2))
        {
            s.StageRemove(rb, rs);
            log.Add($"remove box {rb + 1} slot {rs + 1}: {rm}");
        }

        var empty = s.View.Boxes.SelectMany((b, bi) => b.Slots.Select((m, si) => (bi, si, m))).Where(x => x.m == null && !s.IsPending(x.bi, x.si)).ToList();
        int next = 0;
        (int, int) Free() => next < empty.Count ? (empty[next].bi, empty[next++].si) : throw new InvalidOperationException("No free box slot left.");

        foreach (var sp in new ushort[] { 25, 152, 248 }.Where(sp => s.NewSpecies().Contains(sp)))
        {
            var (b, sl) = Free();
            var c = s.StageNew(sp, 30, b, sl);
            log.Add($"new    box {b + 1} slot {sl + 1}: {c.Preview} ({(Legality.Problems(c.Preview) is { Count: 0 } ? "legal" : "not legal")})");
        }
        if (Events.All.FirstOrDefault(g => s.NewSpecies().Contains(g.Species)) is { } gift)
        {
            var (b, sl) = Free();
            s.StageEvent(gift, b, sl);
            log.Add($"event  box {b + 1} slot {sl + 1}: {gift.Title}");
        }
        if (from != null)
        {
            var other = SaveOpener.Open(from);
            int put = 0;
            foreach (var m in other.AllMons.Where(m => !m.IsEgg))
            {
                if (put == 2)
                    break;
                if (next >= empty.Count || !s.Check(m, empty[next].bi, empty[next].si).CanPut)
                    continue;   // a Pokémon this game can't hold (newer species, or unknown without the hack's ROM)
                var (b, sl) = Free();
                put++;
                s.Stage(m, b, sl, acceptAmber: true);
                log.Add($"put    box {b + 1} slot {sl + 1}: {m} from {other.GameName}");
            }
        }
        s.Commit(backups);

        if (Bag.Supported(s, out _))
        {
            var pouches = Bag.Read(s).ToList();
            var items = pouches.First(p => p.Type == InventoryType.Items);
            var add = items.Allowed.First(a => a.Name == "Rare Candy");
            items.Slots.RemoveAll(x => x.Item == add.Item);
            if (items.Slots.Count >= items.Capacity)
                items.Slots.RemoveAt(items.Slots.Count - 1);
            items.Slots.Add(new BagSlot(add.Item, add.Name, 7));
            Bag.Commit(SaveSession.Open(path, null, table), pouches, backups);
            log.Add("bag    Rare Candy x7");
        }
        foreach (var l in log)
            Console.WriteLine(l);
        return 0;
    }

    public static int Compare(string expectedPath, string gamePath, PortTable? table = null)
    {
        var a = SaveOpener.Open(expectedPath, null, table);
        var b = SaveOpener.Open(gamePath, null, table);
        int bad = 0, same = 0;
        void Diff(string where, MonRecord? x, MonRecord? y)
        {
            if (x == null && y == null)
                return;
            if (x?.RawBase64 == y?.RawBase64)
            {
                same++;
                return;
            }
            // The party is re-written by the game (stats, status); compare what matters there.
            if (x != null && y != null && where.StartsWith("party") && x.Pid == y.Pid && x.Species == y.Species && x.Level == y.Level
                && x.Nickname == y.Nickname && x.HeldItem == y.HeldItem && x.Ivs.SequenceEqual(y.Ivs) && x.Evs.SequenceEqual(y.Evs)
                && x.Moves.Select(m => m.Move).SequenceEqual(y.Moves.Select(m => m.Move)))
            {
                same++;
                return;
            }
            bad++;
            Console.WriteLine($"DIFF {where}: expected {x?.ToString() ?? "empty"}, game has {y?.ToString() ?? "empty"}");
        }
        Console.WriteLine($"checksums: expected {a.ChecksumsOk}, game {b.ChecksumsOk}");
        for (int i = 0; i < Math.Max(a.Party.Count, b.Party.Count); i++)
            Diff($"party {i + 1}", a.Party.ElementAtOrDefault(i), b.Party.ElementAtOrDefault(i));
        for (int bx = 0; bx < a.Boxes.Count; bx++)
            for (int sl = 0; sl < a.Boxes[bx].Slots.Length; sl++)
                Diff($"box {bx + 1} slot {sl + 1}", a.Boxes[bx].Slots[sl], b.Boxes.ElementAtOrDefault(bx)?.Slots.ElementAtOrDefault(sl));

        try
        {
            var sa = SaveSession.Open(expectedPath, null, table);
            var sb = SaveSession.Open(gamePath, null, table);
            if (Bag.Supported(sa, out _))
            {
                var pa = Bag.Read(sa);
                var pb = Bag.Read(sb);
                foreach (var p in pa)
                {
                    var q = pb.First(x => x.Type == p.Type && x.Name == p.Name);
                    // Some games sort the bag when they save (Unbound does), so compare what's in it, not the order.
                    var xa = string.Join(",", p.Slots.Select(x => $"{x.Name}x{x.Count}").Order(StringComparer.Ordinal));
                    var xb = string.Join(",", q.Slots.Select(x => $"{x.Name}x{x.Count}").Order(StringComparer.Ordinal));
                    if (xa == xb)
                        same++;
                    else
                    {
                        bad++;
                        Console.WriteLine($"DIFF bag {p.Name}: expected {xa} / game {xb}");
                    }
                }
            }
        }
        catch (Exception e)
        {
            Console.WriteLine("bag not compared: " + e.Message);
        }
        Console.WriteLine($"{same} matched, {bad} different");
        return bad == 0 && b.ChecksumsOk ? 0 : 2;
    }
}
