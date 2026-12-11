using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

public class DsTests
{
    private static string Blank(string dir, GameVersion game, string name)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, game == GameVersion.B2 ? Gen5() : BlankGen4(game));
        return path;
    }

    private static byte[] Gen5()
    {
        var sav = new SAV5B2W2 { OT = "BEN", TID16 = 12345 };
        return sav.Write().ToArray();
    }

    /// <summary>
    /// An empty Gen 4 save PKHeX accepts (it can't write a blank one itself): both partitions' general and storage
    /// blocks get a footer (save count, size, magic; DP/Pt have 4 more bytes in front), then PKHeX fills the rest.
    /// </summary>
    public static byte[] BlankGen4(GameVersion game)
    {
        var (g, so, ss, foot) = game switch
        {
            GameVersion.Pt => (0xCF2C, 0xCF2C, 0x121E4, 0x14),
            GameVersion.HG => (0xF628, 0xF700, 0x12310, 0x10),
            _ => (0xC100, 0xC100, 0x121E0, 0x14),
        };
        var d = new byte[0x80000];
        foreach (var part in new[] { 0, 0x40000 })
            foreach (var (off, len) in new[] { (0, g), (so, ss) })
            {
                int f = part + off + len - foot + (foot == 0x14 ? 4 : 0);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(f), part == 0 ? 2u : 1u);
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(f + 4), len);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(f + 8), 0x20060623);
            }
        SAV4 sav = game switch { GameVersion.Pt => new SAV4Pt(d), GameVersion.HG => new SAV4HGSS(d), _ => new SAV4DP(d) };
        sav.OT = "BEN";
        sav.TID16 = 12345;
        return sav.Write().ToArray();
    }

    private static MonRecord FireRedPikachu(string dir)
    {
        var path = Path.Combine(dir, "fr.sav");
        File.WriteAllBytes(path, TestSaves.FireRed([], [TestSaves.Mon(25, 135, [84, 45], pid: 0xCAFEBABE)]));
        return SaveOpener.Open(path).Boxes[0].Slots[0]!;
    }

    [Theory]
    [InlineData(GameVersion.HG)]
    [InlineData(GameVersion.B2)]
    public void DsLivingDexIsLegalAndGoesIn(GameVersion game)
    {
        var dir = TestSaves.TempDir();
        var path = Blank(dir, game, $"{game}.sav");
        var s = SaveSession.Open(path);
        var plan = LivingDex.Plan(s, new LivingDexOptions());
        var ready = plan.Ready.ToList();
        var why = plan.Summary();
        Assert.True(ready.Count >= (game == GameVersion.HG ? 400 : 500), why);
        Assert.All(ready, e => Assert.True(new LegalityAnalysis(e.Pk!).Valid, $"{e.Name} L{e.Level}"));
        Assert.All(ready, e => Assert.Equal(s.DsSav!.PKMType, e.Pk!.GetType()));
        int n = s.StageLivingDex(plan);
        s.Commit(new BackupStore(Path.Combine(dir, "vault")));
        var again = SaveOpener.Open(path);
        Assert.True(again.ChecksumsOk);
        Assert.Equal(n, again.Boxes.Sum(b => b.Count));
        File.WriteAllText(Path.Combine(Path.GetTempPath(), $"bk-livingdex-{game}.txt"), why);
    }

    [Fact]
    public void DsMovePickerKnowsEachGamesTms()
    {
        var dir = TestSaves.TempDir();
        var hg = SaveSession.Open(Blank(dir, GameVersion.HG, "tm-hg.sav")).Map.TmMoves((ushort)Species.Pikachu);
        Assert.Contains((ushort)Move.Thunderbolt, hg);
        Assert.Contains((ushort)Move.Flash, hg);
        Assert.Contains((ushort)Move.Strength, hg);
        Assert.DoesNotContain((ushort)Move.VoltSwitch, hg);
        var b2 = SaveSession.Open(Blank(dir, GameVersion.B2, "tm-b2.sav")).Map.TmMoves((ushort)Species.Pikachu);
        Assert.Contains((ushort)Move.VoltSwitch, b2);
        Assert.DoesNotContain((ushort)Move.Flamethrower, b2);
    }

    [Fact]
    public void DsEventsAndNewPokemonAreLegal()
    {
        var dir = TestSaves.TempDir();
        foreach (var game in new[] { GameVersion.HG, GameVersion.B2 })
        {
            var path = Blank(dir, game, $"ev-{game}.sav");
            var s = SaveSession.Open(path);
            var gifts = Events.For(s);
            Assert.True(gifts.Count > 50, $"{game}: {gifts.Count}");
            File.WriteAllLines(Path.Combine(Path.GetTempPath(), $"bk-events-{game}.txt"), gifts.Select(g => g.Title + " | " + g.Detail));
            var gift = gifts.First(g => g.Title.Contains(game == GameVersion.HG ? "Arceus" : "Victini", StringComparison.OrdinalIgnoreCase));
            s.StageEvent(gift, 0, 0);
            s.StageNew((ushort)Species.Pikachu, 12, 0, 1);
            s.Commit(new BackupStore(Path.Combine(dir, "vault")));
            Assert.True(SaveUtil.TryGetSaveFile(File.ReadAllBytes(path), out var sav, path));
            var ev = sav!.GetBoxSlotAtIndex(0, 0);
            var pika = sav.GetBoxSlotAtIndex(0, 1);
            Assert.Equal(gift.Species, ev.Species);
            Assert.True(new LegalityAnalysis(ev).Valid, $"{game} {gift.Title}: " + new LegalityAnalysis(ev).Report());
            Assert.Equal((ushort)Species.Pikachu, pika.Species);
            Assert.True(new LegalityAnalysis(pika).Valid, $"{game} Pikachu: " + new LegalityAnalysis(pika).Report());
            Assert.True(pika.CurrentLevel >= 12);
        }
    }

    [Fact]
    public void PuttingAPokemonInMarksItCaughtInThatGamesPokedex()
    {
        var dir = TestSaves.TempDir();
        var pika = FireRedPikachu(dir);
        var fr = Path.Combine(dir, "fr2.sav");
        File.WriteAllBytes(fr, TestSaves.FireRed([], []));
        var hg = Blank(dir, GameVersion.HG, "hg.sav");
        foreach (var path in new[] { fr, hg })
        {
            var s = SaveSession.Open(path);
            s.Stage(pika, 0, 1, acceptAmber: true);
            if (!s.IsDs)
                s.StageNew((ushort)Species.Bulbasaur, 5, 0, 2);
            s.Commit(new BackupStore(Path.Combine(dir, "vault")));
            Assert.True(SaveUtil.TryGetSaveFile(File.ReadAllBytes(path), out var sav, path));
            Assert.True(sav!.GetCaught((ushort)Species.Pikachu), path);
            if (path == fr)
                Assert.True(sav.GetCaught((ushort)Species.Bulbasaur), path);
            Assert.False(sav.GetCaught((ushort)Species.Mew), path);
        }
    }

    [Fact]
    public void Gen3MonMovesUpToHeartGoldLikePalPark()
    {
        var dir = TestSaves.TempDir();
        var pika = FireRedPikachu(dir);
        var hg = Blank(dir, GameVersion.HG, "hg.sav");
        var s = SaveSession.Open(hg);
        Assert.True(s.CanWrite(out var why), why);
        Assert.True(s.IsDs);
        var check = s.Check(pika, 0, 0);
        Assert.True(check.CanPut, check.ToString());
        Assert.Contains(check.Amber, a => a.Contains("Pal Park"));
        s.Stage(pika, 0, 0, acceptAmber: true);
        s.Commit(new BackupStore(Path.Combine(dir, "vault")));

        var again = SaveOpener.Open(hg);
        var got = again.Boxes[0].Slots[0]!;
        Assert.Equal(("pk4", (ushort)Species.Pikachu, 0xCAFEBABEu), (got.Format, got.Species, got.Pid));
        Assert.Equal(["Thunder Shock", "Growl"], got.Moves.Select(m => m.Name));
        Assert.True(again.ChecksumsOk);
    }

    [Fact]
    public void Gen4MonMovesUpToBlack2ButGen5DoesNotGoDown()
    {
        var dir = TestSaves.TempDir();
        var pika = FireRedPikachu(dir);
        var hg = Blank(dir, GameVersion.HG, "hg.sav");
        var s = SaveSession.Open(hg);
        s.Stage(pika, 0, 0, acceptAmber: true);
        s.Commit(new BackupStore(Path.Combine(dir, "vault")));
        var gen4 = SaveOpener.Open(hg).Boxes[0].Slots[0]!;

        var b2 = Blank(dir, GameVersion.B2, "b2.sav");
        var t = SaveSession.Open(b2);
        Assert.Contains(t.Check(gen4, 0, 0).Amber, a => a.Contains("Poké Transfer"));
        t.Stage(gen4, 0, 0, acceptAmber: true);
        t.Commit(new BackupStore(Path.Combine(dir, "vault")));
        var gen5 = SaveOpener.Open(b2).Boxes[0].Slots[0]!;
        Assert.Equal(("pk5", (ushort)Species.Pikachu), (gen5.Format, gen5.Species));

        var back = SaveSession.Open(hg).Check(gen5, 0, 1);
        Assert.False(back.CanPut);
        Assert.Contains("never back down", back.Red.Single());
    }

    [Fact]
    public void DsMonCanBeEdited()
    {
        var dir = TestSaves.TempDir();
        var pika = FireRedPikachu(dir);
        var pt = Blank(dir, GameVersion.Pt, "pt.sav");
        var s = SaveSession.Open(pt);
        s.Stage(pika, 0, 0, acceptAmber: true);
        s.Commit(new BackupStore(Path.Combine(dir, "vault")));
        s = SaveSession.Open(pt);
        var ch = s.StageEdit(0, 0, new MonEdit { Level = 30, Nature = Nature.Timid, Moves = [(ushort)Move.Thunderbolt, (ushort)Move.QuickAttack], HeldItem = 236 });
        Assert.Equal("Timid", ch.Preview.Nature);
        Assert.Equal(Nature.Timid, s.GetPk(0, 0)!.Nature);
        s.Commit(new BackupStore(Path.Combine(dir, "vault")));
        var got = SaveOpener.Open(pt).Boxes[0].Slots[0]!;
        Assert.Equal((30, "Timid", "Light Ball"), (got.Level, got.Nature, got.HeldItemName));
        Assert.Equal(["Thunderbolt", "Quick Attack"], got.Moves.Select(m => m.Name));
    }

    [Fact]
    public void DsBagIsEditedAndReadBack()
    {
        var dir = TestSaves.TempDir();
        var pt = Blank(dir, GameVersion.Pt, "pt.sav");
        var s = SaveSession.Open(pt);
        Assert.True(Bag.Supported(s, out var why), why);
        var bag = Bag.Read(s);
        var items = bag.First(p => p.Type == InventoryType.Medicine);
        var potion = items.Allowed.First(a => a.Name == "Potion");
        items.Slots.Add(new BagSlot(potion.Item, potion.Name, 7));
        Bag.Commit(s, bag, new BackupStore(Path.Combine(dir, "vault")));
        var back = Bag.Read(SaveSession.Open(pt)).First(p => p.Type == InventoryType.Medicine);
        Assert.Equal(("Potion", 7), (back.Slots.Single().Name, back.Slots.Single().Count));
    }
}
