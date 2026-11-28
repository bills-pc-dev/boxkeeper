using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

/// <summary>Writers for saves PKHeX can't write (Heart &amp; Soul 3DS, CFRU, expansion), on real saves.</summary>
public class NativeWriteTests
{
    private const string Saves = "/mnt/project-files/vault-test-saves/";

    public static IEnumerable<object[]> HackSaves() =>
    [
        ["3ds/newxl/hns3ds.sav"], ["3ds/oldxl/hns3ds.sav"],
        ["pocket/Pokemon Unbound.sav"], ["pocket/Pokemon Odyssey.sav"], ["everdrive/Pokemon Unbound.fla"],
        ["pocket/Pokémon Heart and Soul (v2.0.4).sav"],
    ];

    /// <summary>Unchanged, and with every box mon taken out and put back, the file comes out byte for byte the same.</summary>
    [Theory]
    [MemberData(nameof(HackSaves))]
    public void EveryBoxMonRoundTripsByteForByte(string name)
    {
        var path = Saves + name;
        if (!File.Exists(path))
            return;
        var file = File.ReadAllBytes(path);
        var view = SaveOpener.Open(path);
        Assert.Equal(file, SaveTarget.Open(path, file, view.Game, null).Build());

        var t = SaveTarget.Open(path, file, view.Game, null);
        Assert.False(t.IsRetail);
        int n = 0;
        for (int b = 0; b < view.Boxes.Count; b++)
            for (int s = 0; s < view.Boxes[b].Slots.Length; s++)
            {
                if (view.Boxes[b].Slots[s] is not { } m || t.Get(b, s) is not { } pk)
                    continue;
                var again = t.Preview(pk, b, s);
                Assert.Equal((m.Species, m.Pid, m.Level, m.IsEgg), (again.Species, again.Pid, again.Level, again.IsEgg));
                Assert.Equal(m.Ivs, again.Ivs);
                Assert.Equal(m.Moves.Select(x => x.Native), again.Moves.Select(x => x.Native));
                t.Set(b, s, pk);
                n++;
            }
        Assert.Equal(file, t.Build());

        // The struct codecs on party mons too (early saves have empty boxes).
        var map = view.Game switch
        {
            GameId.HnS3ds => new IdMap(PortTable.Embedded("hns3ds")),
            "emerald-expansion" => new IdMap(Gen3Mon.Expansion.Value),
            _ => new IdMap(null),
        };
        foreach (var m in view.Party)
        {
            var raw = Convert.FromBase64String(m.RawBase64);
            byte[] back = view.Game switch
            {
                GameId.HnS3ds => NativeCodec.HnsFromPk(NativeCodec.HnsToPk(raw, map), raw, map, party: true),
                "emerald-expansion" => NativeCodec.ExpFromPk(NativeCodec.ExpToPk(raw, map), raw, map, party: true),
                _ => NativeCodec.CfruFromPk(NativeCodec.CfruToPk(raw, map), raw, map, raw.Length),
            };
            Assert.Equal(raw, back);
            n++;
        }
        Assert.True(n > 0);
    }
}

/// <summary>Put, edit and New Pokémon into copies of real hack saves, then read them back as the game would.</summary>
public class HackSessionTests
{
    private const string Saves = "/mnt/project-files/vault-test-saves/";
    private const string UnboundRom = "/tmp/claude-0/ubrom/unbound.gba";

    private static string Copy(string name)
    {
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, Path.GetFileName(name));
        File.Copy(Saves + name, path);
        return path;
    }

    private static (int Box, int Slot) Free(OpenedSave s)
    {
        for (int b = 0; b < s.Boxes.Count; b++)
            for (int i = 0; i < s.Boxes[b].Slots.Length; i++)
                if (s.Boxes[b].Slots[i] == null)
                    return (b, i);
        throw new InvalidOperationException("full");
    }

    public static IEnumerable<object[]> Targets() =>
    [
        ["3ds/newxl/hns3ds.sav", GameId.HnS3ds], ["pocket/Pokemon Unbound.sav", GameId.Cfru],
        ["pocket/Pokemon Odyssey.sav", GameId.Cfru], ["pocket/Pokémon Heart and Soul (v2.0.4).sav", "emerald-expansion"],
        ["everdrive/Pokemon Unbound.fla", GameId.Cfru],
    ];

    [Theory]
    [MemberData(nameof(Targets))]
    public void PutEditAndNewLandInTheGamesOwnFormat(string name, string game)
    {
        if (!File.Exists(Saves + name) || !File.Exists(Saves + "3ds/newxl/firered3ds.sav"))
            return;
        var path = Copy(name);
        var backups = new BackupStore(Path.Combine(Path.GetDirectoryName(path)!, "vault"));
        var pikachu = SaveOpener.Open(Saves + "3ds/newxl/firered3ds.sav").Party[0];
        var session = SaveSession.Open(path);
        Assert.Equal(game, session.View.Game);
        Assert.True(session.CanWrite(out var why), why);

        var (b1, s1) = Free(session.View);
        var check = session.Check(pikachu, b1, s1);
        Assert.True(check.CanPut, check.ToString());
        session.Stage(pikachu, b1, s1, acceptAmber: true);
        var (b2, s2) = Free(session.View);
        session.StageNew((ushort)Species.Mankey, 16, b2, s2);
        session.StageEdit(b2, s2, new MonEdit { Nickname = "MONKEY", Moves = [(ushort)Move.KarateChop, (ushort)Move.Thunderbolt], Ivs = [31, 31, 31, 31, 31, 31], Evs = [4, 252, 0, 252, 0, 0], Nature = Nature.Jolly });
        // Edit a mon that was already in the save, if any box has one.
        (int, int)? old = null;
        for (int b = 0; b < session.View.Boxes.Count && old == null; b++)
            for (int i = 0; i < 30 && old == null; i++)
                if (session.View.Boxes[b].Slots[i] is { Species: > 0 and <= 386, IsEgg: false } && !session.IsPending(b, i))
                    old = (b, i);
        if (old is var (ob, os))
            session.StageEdit(ob, os, new MonEdit { Friendship = 255, Evs = [0, 0, 0, 0, 0, 0] });
        var expected = session.Changes.GroupBy(c => (c.Box, c.Slot)).Select(g => g.Last()).ToList();
        session.Commit(backups);

        var back = SaveOpener.Open(path);
        Assert.True(back.ChecksumsOk);
        foreach (var c in expected)
        {
            var got = back.Boxes[c.Box].Slots[c.Slot]!;
            Assert.Equal((c.Preview.Species, c.Preview.Pid, c.Preview.Level, c.Preview.Nickname, false), (got.Species, got.Pid, got.Level, got.Nickname, got.IsEgg));
            Assert.Equal(c.Preview.Ivs, got.Ivs);
            Assert.Equal(c.Preview.Evs, got.Evs);
            Assert.True(got.ChecksumOk || got.Format.StartsWith("cfru"));
        }
        var mankey = back.Boxes[b2].Slots[s2]!;
        Assert.Equal((Species.Mankey, "MONKEY", "Jolly"), ((Species)mankey.Species, mankey.Nickname, mankey.Nature));
        Assert.Equal(["Karate Chop", "Thunderbolt"], mankey.Moves.Select(x => x.Name));
        Assert.Equal(Species.Pikachu, (Species)back.Boxes[b1].Slots[s1]!.Species);
        // Everything else is untouched.
        var before = SaveOpener.Open(Saves + name);
        for (int b = 0; b < before.Boxes.Count; b++)
            for (int i = 0; i < 30; i++)
                if (!expected.Any(c => c.Box == b && c.Slot == i))
                    Assert.Equal(before.Boxes[b].Slots[i]?.RawBase64, back.Boxes[b].Slots[i]?.RawBase64);
        Assert.Equal(before.Party.Select(m => m.RawBase64), back.Party.Select(m => m.RawBase64));
    }

    [Fact]
    public void GalarMonGoesIntoUnboundWithItsRom()
    {
        if (!File.Exists(UnboundRom) || !File.Exists(Saves + "pocket/Pokemon Unbound.sav") || !File.Exists(Saves + "3ds/oldxl/swsh3ds.sav"))
            return;
        var rom = RomTable.FromRom(UnboundRom);
        var scorbunny = SaveOpener.Open(Saves + "3ds/oldxl/swsh3ds.sav").Party[0];
        Assert.Equal(Species.Scorbunny, (Species)scorbunny.Species);
        var path = Copy("pocket/Pokemon Unbound.sav");
        var session = SaveSession.Open(path, GameId.Cfru, rom);
        var (b, s) = Free(session.View);
        var check = session.Check(scorbunny, b, s);
        Assert.True(check.CanPut, check.ToString());
        session.Stage(scorbunny, b, s, acceptAmber: true);
        session.Commit(new BackupStore(Path.Combine(Path.GetDirectoryName(path)!, "vault")));
        var got = SaveOpener.Open(path, GameId.Cfru, rom).Boxes[b].Slots[s]!;
        Assert.Equal((Species.Scorbunny, scorbunny.Pid, scorbunny.Level), ((Species)got.Species, got.Pid, got.Level));
        Assert.Equal(scorbunny.Ivs, got.Ivs);
        Assert.Empty(got.Warnings);
    }

    public static IEnumerable<object[]> NewerSpecies() =>
    [
        ["pocket/Pokemon Unbound.sav", "unbound", (int)Species.Lucario],
        ["pocket/Pokemon Odyssey.sav", "odyssey", (int)Species.Annihilape],
        ["3ds/newxl/hns3ds.sav", "", (int)Species.Togekiss],
        ["pocket/Pokémon Heart and Soul (v2.0.4).sav", "", (int)Species.Lucario],
    ];

    [Theory]
    [MemberData(nameof(NewerSpecies))]
    public void NewPokemonPast386InHacks(string name, string rom, int species)
    {
        string? romPath = rom switch { "unbound" => UnboundRom, "odyssey" => Environment.GetEnvironmentVariable("VAULT_ODYSSEY_ROM") ?? "/tmp/odyssey/Pokemon Odyssey.gba", _ => null };
        if (!File.Exists(Saves + name) || rom.Length > 0 && (romPath == null || !File.Exists(romPath)))
            return;
        var table = romPath != null ? RomTable.FromRom(romPath) : null;
        var path = Copy(name);
        var session = table != null ? SaveSession.Open(path, GameId.Cfru, table) : SaveSession.Open(path);
        Assert.Contains((ushort)species, session.NewSpecies());
        Assert.True(session.NewSpecies().Count > 386);
        var (b, s) = Free(session.View);
        var c = session.StageNew((ushort)species, 30, b, s);
        Assert.Equal(species, c.Preview.Species);
        session.Commit(new BackupStore(Path.Combine(Path.GetDirectoryName(path)!, "vault")));
        var back = table != null ? SaveOpener.Open(path, GameId.Cfru, table) : SaveOpener.Open(path);
        var got = back.Boxes[b].Slots[s]!;
        Assert.Equal((species, 30, false, 30), (got.Species, got.Level, got.IsEgg, got.MetLevel));
        Assert.NotEmpty(got.Moves);
        Assert.DoesNotContain(got.Moves, m => m.Name.Length == 0 || m.Name.StartsWith("move "));
        Assert.Empty(got.Warnings);
    }

    [Fact]
    public void EventListHasTheFamousOnes()
    {
        Assert.True(Events.All.Count > 100);
        Assert.Contains(Events.All, g => g.Title.StartsWith("WISHMKR"));
        Assert.Contains(Events.All, g => g.Title == "Aura Mew");
    }

    [Fact]
    public void EventJirachiIntoFireRedIsLegal()
    {
        if (!File.Exists(Saves + "3ds/newxl/firered3ds.sav"))
            return;
        var path = Copy("3ds/newxl/firered3ds.sav");
        var session = SaveSession.Open(path);
        var gift = Events.All.First(g => g.Ot == "WISHMKR");
        var (b, s) = Free(session.View);
        session.StageEvent(gift, b, s);
        session.Commit(new BackupStore(Path.Combine(Path.GetDirectoryName(path)!, "vault")));
        var got = SaveOpener.Open(path).Boxes[b].Slots[s]!;
        Assert.Equal(((ushort)Species.Jirachi, "WISHMKR", (ushort)20043, 5), (got.Species, got.OtName, got.Tid, got.Level));
        var pk = new PK3(Convert.FromBase64String(got.RawBase64));
        Assert.True(new LegalityAnalysis(pk).Valid, new LegalityAnalysis(pk).Report());
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public void EventsGoIntoHacksToo(string name, string game)
    {
        if (!File.Exists(Saves + name))
            return;
        _ = game;
        var path = Copy(name);
        var session = SaveSession.Open(path);
        var gift = Events.All.First(g => g.Title == "Aura Mew");
        var (b, s) = Free(session.View);
        session.StageEvent(gift, b, s);
        session.Commit(new BackupStore(Path.Combine(Path.GetDirectoryName(path)!, "vault")));
        var got = SaveOpener.Open(path).Boxes[b].Slots[s]!;
        Assert.Equal(((ushort)Species.Mew, "Aura", (ushort)20078, 10, false), (got.Species, got.OtName, got.Tid, got.Level, got.IsEgg));
        Assert.Contains(got.Moves, m => m.Name == "Pound");
    }

    [Fact]
    public void RetailGamesOnlyOffer386()
    {
        if (!File.Exists(Saves + "3ds/newxl/firered3ds.sav"))
            return;
        var session = SaveSession.Open(Copy("3ds/newxl/firered3ds.sav"));
        Assert.Equal(386, session.NewSpecies().Count);
    }

    [Fact]
    public void PartyOfAHackIsLeftAlone()
    {
        if (!File.Exists(Saves + "3ds/newxl/hns3ds.sav"))
            return;
        var session = SaveSession.Open(Copy("3ds/newxl/hns3ds.sav"));
        Assert.False(session.CanChangeParty);
        Assert.Throws<InvalidOperationException>(() => session.StageEdit(SaveSession.Party, 0, new MonEdit { Friendship = 1 }));
    }
}
