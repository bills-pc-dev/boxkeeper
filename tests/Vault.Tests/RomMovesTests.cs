using Vault.Core;

namespace Vault.Tests;

/// <summary>Move details, level-up and TM lists read from a hack's own ROM (skipped when the ROM isn't here).</summary>
public class RomMovesTests
{
    private static string? OdysseyRom()
    {
        var parts = "/mnt/project-files/roms/odyssey-parts";
        if (!Directory.Exists(parts))
            return null;
        var path = Path.Combine(Path.GetTempPath(), "vault-odyssey-test.gba");
        if (!File.Exists(path))
        {
            // Tests run in parallel: write to a private name, then move into place, so nobody reads a half-written ROM.
            var tmp = path + "." + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(tmp, Directory.GetFiles(parts, "*.part-*").Order().SelectMany(File.ReadAllBytes).ToArray());
            File.Move(tmp, path, overwrite: true);
        }
        return path;
    }

    [Fact]
    public void OdysseyMovesComeFromItsRom()
    {
        if (OdysseyRom() is not { } rom)
            return;
        var t = RomTable.FromRom(rom);
        var rm = t.RomMoves!;
        Assert.True(rm.PerMoveSplit);
        var map = new IdMap(t);
        var ember = map.Facts(52)!;
        Assert.Equal(("Fire", "Special", 40, 100, 25), (ember.Type, ember.Category, ember.Power, ember.Accuracy, ember.Pp));
        Assert.Equal("Status", map.Facts(45)!.Category); // Growl
        Assert.False(string.IsNullOrEmpty(ember.Description));
        // Odyssey's own Bulbasaur learns Absorb at level 1 (official games: never by level).
        Assert.True(map.OwnLearnsets);
        Assert.Contains((ushort)71, map.LevelMoves(1));
        Assert.Contains(map.OwnLearnset(1)!, x => x.Level == 1 && x.Move == 71);
        Assert.NotEmpty(map.TmMoves(1));
        // A move only Odyssey has gets its own details.
        Assert.True(t.TryMove(355, out _, out var name));
        Assert.Equal("Light Shot", name);
        Assert.Equal("Special", map.Facts((ushort)(IdMap.Foreign + 355))!.Category);
        // Types come from Odyssey's base stats: Charizard is Fire / Flying, Bulbasaur Grass / Poison.
        Assert.Equal("Fire / Flying", map.Types(new MonRecord { Species = 6, NativeSpecies = 6 }));
        Assert.Equal("Grass / Poison", map.Types(new MonRecord { Species = 1, NativeSpecies = 1 }));
        Assert.Equal("Electric", IdMap.Retail.Types(new MonRecord { Species = 25, NativeSpecies = 25 }));
        // Pictures come from the ROM too: every species has a 64×64 front picture with a see-through background.
        Assert.NotNull(t.Sprites);
        foreach (var sp in t.SpeciesIds.Where(i => i > 0 && i < 412 || i > 439).Take(500))
        {
            var px = t.Sprites!.Front(sp, false);
            Assert.True(px != null, $"no picture for {sp}");
            Assert.Equal(0u, px![0]);
            Assert.Contains(px, p => p != 0);
            if (Environment.GetEnvironmentVariable("VAULT_DUMP_SPRITES") is { } dir)
                File.WriteAllBytes(Path.Combine(dir, $"{sp}.bgra"), px.SelectMany(BitConverter.GetBytes).ToArray());
        }
    }

    [Fact]
    public void RetailMovesShowTypeAndPp()
    {
        var f = IdMap.Retail.Facts(52)!;
        Assert.Equal("Fire", f.Type);
        Assert.Equal(25, f.Pp);
        Assert.Contains((ushort)92, IdMap.Retail.TmMoves(1)); // Toxic, TM06
    }
}

/// <summary>Party Pokémon in CFRU hacks (Odyssey) can be edited; their stored stats are worked out again from the ROM's base stats.</summary>
public class CfruPartyTests
{
    private const string Save = "/mnt/project-files/vault-test-saves/pocket/Pokemon Odyssey.sav";

    private static PKHeX.Core.PK3 Lead(string path, PortTable t) =>
        SaveTarget.Open(path, File.ReadAllBytes(path), GameId.Cfru, t).Get(SaveTarget.Party, 0)! as PKHeX.Core.PK3 ?? throw new InvalidOperationException();

    [Fact]
    public void OdysseyPartyEditKeepsStatsRight()
    {
        if (!File.Exists(Save) || RomMovesTestsRom.Path() is not { } rom)
            return;
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, "ody.sav");
        File.Copy(Save, path);
        var t = RomTable.FromRom(rom);
        var backups = new BackupStore(Path.Combine(dir, "vault"));
        var before = Lead(path, t);

        // An edit that doesn't touch stats must give back exactly the stats the game worked out.
        var s = SaveSession.Open(path, GameId.Cfru, t);
        Assert.True(s.CanChangeParty);
        s.StageEdit(SaveSession.Party, 0, new MonEdit { Friendship = 200 });
        s.Commit(backups);
        var same = Lead(path, t);
        Assert.Equal(200, same.OriginalTrainerFriendship);
        Assert.Equal((before.Stat_Level, before.Stat_HPMax, before.Stat_HPCurrent, before.Stat_ATK, before.Stat_DEF, before.Stat_SPE, before.Stat_SPA, before.Stat_SPD),
            (same.Stat_Level, same.Stat_HPMax, same.Stat_HPCurrent, same.Stat_ATK, same.Stat_DEF, same.Stat_SPE, same.Stat_SPA, same.Stat_SPD));

        // Levelling up raises the stored level and stats, and the save still reads cleanly.
        s = SaveSession.Open(path, GameId.Cfru, t);
        s.StageEdit(SaveSession.Party, 0, new MonEdit { Level = before.Stat_Level + 10 });
        s.Commit(backups);
        var up = Lead(path, t);
        Assert.Equal(before.Stat_Level + 10, up.Stat_Level);
        Assert.True(up.Stat_HPMax > before.Stat_HPMax && up.Stat_ATK > before.Stat_ATK);
        var back = SaveOpener.Open(path, GameId.Cfru, t);
        Assert.True(back.ChecksumsOk);
        Assert.Equal(before.Stat_Level + 10, back.Party[0].Level);
    }
}

internal static class RomMovesTestsRom
{
    public static string? Path()
    {
        var parts = "/mnt/project-files/roms/odyssey-parts";
        if (!Directory.Exists(parts))
            return null;
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vault-odyssey-test.gba");
        if (!File.Exists(path))
        {
            // Tests run in parallel: write to a private name, then move into place, so nobody reads a half-written ROM.
            var tmp = path + "." + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(tmp, Directory.GetFiles(parts, "*.part-*").Order().SelectMany(File.ReadAllBytes).ToArray());
            File.Move(tmp, path, overwrite: true);
        }
        return path;
    }
}

/// <summary>Gen 3 only renames on evolution when the name is exactly the game's own species name.</summary>
public class DefaultNameTests
{
    [Fact]
    public void SpeciesNameInAnotherSpellingBecomesTheGamesOwn()
    {
        const string save = "/mnt/project-files/vault-test-saves/pocket/Pokemon Odyssey.sav";
        if (!File.Exists(save) || RomMovesTestsRom.Path() is not { } rom)
            return;
        var t = RomTable.FromRom(rom);
        var target = SaveTarget.Open(save, File.ReadAllBytes(save), GameId.Cfru, t);
        var pk = (PKHeX.Core.PK3)target.Get(0, 0)!; // Odyssey calls it "Bulbasaur"
        pk.Nickname = "BULBASAUR"; // PKHeX's spelling, as a Pokémon from FireRed arrives
        target.DefaultName(pk);
        Assert.Equal("Bulbasaur", pk.Nickname);
        pk.Nickname = "Bulby"; // a real nickname stays
        target.DefaultName(pk);
        Assert.Equal("Bulby", pk.Nickname);

        // Retail FireRed: the other way round.
        var fr = TestSaves.FireRed([TestSaves.Mon(1, 1, [33])], []);
        var path = Path.Combine(TestSaves.TempDir(), "fr.sav");
        File.WriteAllBytes(path, fr);
        var retail = SaveTarget.Open(path, fr, "fr", null);
        pk.Nickname = "Bulbasaur";
        retail.DefaultName(pk);
        Assert.Equal("BULBASAUR", pk.Nickname);
    }
}
