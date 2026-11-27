using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

/// <summary>
/// Real saves from an Analogue Pocket (project files, never in the repo).
/// Each test does nothing where the file isn't available.
/// </summary>
public class RealSaveTests
{
    private const string Pocket = "/mnt/project-files/vault-test-saves/pocket/";

    [Fact]
    public void PocketOdysseyIsCfruWithPlainBoxes()
    {
        var path = Pocket + "Pokemon Odyssey.sav";
        if (!File.Exists(path))
            return;
        var s = SaveOpener.Open(path);
        Assert.Equal(GameId.Cfru, s.Game);
        Assert.Equal("Nyx", s.Trainer);
        Assert.Equal(6, s.Party.Count);
        Assert.Equal((ushort)Species.Minun, s.Party[0].Species);
        Assert.Equal(14, s.Boxes.Count);
        Assert.Equal((ushort)Species.Bulbasaur, s.Boxes[0].Slots[0]!.Species);
        Assert.Equal((ushort)Species.Illumise, s.Boxes[0].Slots[1]!.Species);
        Assert.All(s.AllMons, m => Assert.True(m.IsKnown));
    }

    [Fact]
    public void PocketHeartAndSoul2IsEmeraldExpansion()
    {
        var path = Pocket + "Pokémon Heart and Soul (v2.0.4).sav";
        if (!File.Exists(path))
            return;
        var s = SaveOpener.Open(path);
        Assert.Equal("emerald-expansion", s.Game);
        Assert.Equal("Ben", s.Trainer);
        var starter = Assert.Single(s.Party);
        Assert.Equal(("Blaze", (ushort)Species.Cyndaquil), (starter.Nickname, starter.Species));
        Assert.Equal([Species.Sentret, Species.Rattata, Species.Geodude, Species.Pidgey],
            s.Boxes[0].Slots.Take(4).Select(m => (Species)m!.Species));
    }
    /// <summary>Odyssey's ROM (rebuilt from project files into /tmp/odyssey, or $VAULT_ODYSSEY_ROM).</summary>
    [Fact]
    public void PocketOdysseyWithRomNamesItsOwnMoves()
    {
        var save = Pocket + "Pokemon Odyssey.sav";
        var rom = Environment.GetEnvironmentVariable("VAULT_ODYSSEY_ROM") ?? "/tmp/odyssey/Pokemon Odyssey.gba";
        if (!File.Exists(save) || !File.Exists(rom))
            return;
        var s = SaveOpener.Open(save, table: RomTable.FromRom(rom));
        Assert.Equal((ushort)Species.Minun, s.Party[0].Species);
        Assert.Equal((ushort)Species.Plusle, s.Party[1].Species);
        Assert.DoesNotContain(s.Party.Take(2), m => m.Warnings.Any(w => w.Contains("form")));
        var illumise = s.Boxes[0].Slots[1]!;
        Assert.Contains(illumise.Moves, mv => mv.Name == "Spring Tango" && mv.Move == 0);
        Assert.Contains(illumise.Warnings, w => w.Contains("Spring Tango") && w.Contains("only in this game"));
        Assert.Contains(s.Party[5].Moves, mv => mv.Name == "Veil Order");
    }
    private const string Xl = "/mnt/project-files/vault-test-saves/3ds/";

    [Fact]
    public void HeartAndSoul3dsMonsAreNotEggs()
    {
        foreach (var name in new[] { "newxl/hns3ds.sav", "newxl/hns3ds-pksm.sav" })
        {
            if (!File.Exists(Xl + name))
                continue;
            var s = SaveOpener.Open(Xl + name);
            Assert.Equal(GameId.HnS3ds, s.Game);
            Assert.Equal([Species.Cyndaquil, Species.Geodude, Species.Ledyba, Species.Sentret], s.Party.Select(m => (Species)m.Species));
            Assert.DoesNotContain(s.Party, m => m.IsEgg);
            Assert.Equal(("F", 4), (s.Party[0].OtGender, s.Party[0].Ball));
        }
    }

    [Fact]
    public void HeartAndSoul3dsMonGoesIntoFireRed3dsAsItself()
    {
        foreach (var name in new[] { "newxl/hns3ds.sav", "newxl/hns3ds-pksm.sav" })
        {
            if (!File.Exists(Xl + name) || !File.Exists(Xl + "newxl/firered3ds.sav"))
                continue;
            var geodude = SaveOpener.Open(Xl + name).Party[1];
            Assert.Null(VaultStore.RetailPk3(geodude));
            var dir = Directory.CreateTempSubdirectory().FullName;
            var path = Path.Combine(dir, "firered3ds.sav");
            File.Copy(Xl + "newxl/firered3ds.sav", path);
            var target = SaveOpener.Open(path);
            var (box, slot) = Enumerable.Range(0, target.Boxes.Count)
                .SelectMany(b => Enumerable.Range(0, target.Boxes[b].Slots.Length).Select(s => (b, s)))
                .First(x => target.Boxes[x.b].Slots[x.s] == null);
            SaveWriter.Put(target, geodude, box, slot, new BackupStore(Path.Combine(dir, "vault")), acceptAmber: true);
            var back = SaveOpener.Open(path).Boxes[box].Slots[slot]!;
            Assert.False(back.IsEgg);
            Assert.Equal(Species.Geodude, (Species)back.Species);
            Assert.Equal(geodude.Ivs, back.Ivs);
            Assert.Equal(geodude.Pid, back.Pid);
            Assert.Equal(geodude.Moves.Select(x => x.Move), back.Moves.Select(x => x.Move));
        }
    }

    [Fact]
    public void SwordShield3dsGalarMonsNamedFromTheirNames()
    {
        var path = Xl + "oldxl/swsh3ds.sav";
        if (!File.Exists(path))
            return;
        var s = SaveOpener.Open(path);
        Assert.Equal([Species.Scorbunny, Species.Skwovet, Species.Wooloo, Species.Blipbug, Species.Zigzagoon], s.Party.Select(m => (Species)m.Species));
    }
    [Fact]
    public void UnboundCartSaveWithItsOwnSignature()
    {
        var path = Pocket + "Pokemon Unbound.sav";
        if (!File.Exists(path))
            return;
        var s = SaveOpener.Open(path);
        Assert.Equal(GameId.Cfru, s.Game);
        Assert.Equal(("Ben", 53882), (s.Trainer, (int)s.Tid));
        Assert.Equal(6, s.Party.Count);
        Assert.Equal((ushort)Species.Gengar, s.Party[0].Species);
        Assert.Equal(25, s.Boxes.Count);
        Assert.Equal(114, s.Boxes.Sum(b => b.Count));
        Assert.True(SaveWriter.Writable(s, out _));
    }

    [Fact]
    public void MisreadSavesAreNeverWritable()
    {
        var path = Pocket + "Pokemon Unbound.sav";
        if (!File.Exists(path))
            return;
        var s = SaveOpener.Open(path, "firered3ds");   // forced through PKHeX: sectors fail
        Assert.False(s.ChecksumsOk);
        Assert.False(SaveWriter.Writable(s, out var why));
        Assert.Contains("checksums", why);
    }
}
