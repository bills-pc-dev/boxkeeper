using PKHeX.Core;
using Vault.Core;
using Xunit.Abstractions;

namespace Vault.Tests;

/// <summary>
/// Moves Pokémon from every kind of save Boxkeeper writes into every other kind, through the vault, and checks each
/// result the way a player would: the save still opens with good checksums, the Pokémon is the same one (species, PID,
/// trainer, IVs, moves), a legal Pokémon stays legal in a retail game, nothing else in the save moved, and a move that
/// isn't allowed is refused with a reason instead of failing half way. Set BOXKEEPER_MATRIX_OUT to a file path to get
/// the whole table as Markdown.
/// </summary>
public class TransferMatrixTests(ITestOutputHelper output)
{
    /// <summary>The kinds of save in the matrix: name, generation (0 = a hack, any generation), and a blank-save maker.</summary>
    public static readonly (string Name, int Gen, Func<byte[]> Blank)[] Games =
    [
        ("FireRed", 3, () => TestSaves.FireRed([], [])),
        ("Emerald", 3, () => TestSaves.Hoenn(emerald: true)),
        ("Ruby", 3, () => TestSaves.Hoenn(emerald: false)),
        ("Diamond", 4, () => Ds(GameVersion.D)),
        ("Platinum", 4, () => Ds(GameVersion.Pt)),
        ("HeartGold", 4, () => Ds(GameVersion.HG)),
        ("Black", 5, () => Gen5(new SAV5BW())),
        ("Black 2", 5, () => Gen5(new SAV5B2W2())),
        ("Unbound (CFRU)", 0, () => CfruTests.Save("BEN", [], [])),
        ("Heart & Soul (expansion)", 0, () => TestSaves.Hns("LYRA", [], [])),
    ];

    /// <summary>What goes in from each game: retail games make a legal Pokémon of their own generation and an old one.</summary>
    private static readonly Dictionary<int, ushort[]> Species = new()
    {
        [3] = [(ushort)PKHeX.Core.Species.Pikachu, (ushort)PKHeX.Core.Species.Treecko],
        [4] = [(ushort)PKHeX.Core.Species.Pikachu, (ushort)PKHeX.Core.Species.Bidoof],
        [5] = [(ushort)PKHeX.Core.Species.Pikachu, (ushort)PKHeX.Core.Species.Snivy],
    };

    private static byte[] Gen5(SAV5 sav)
    {
        sav.OT = "BEN";
        sav.TID16 = 12345;
        return sav.Write().ToArray();
    }

    private static byte[] Ds(GameVersion g) => DsTests.BlankGen4(g);

    private static string Write(string dir, string name, byte[] data)
    {
        var path = Path.Combine(dir, name.Replace(' ', '_').Replace("&", "and").Replace("(", "").Replace(")", "") + ".sav");
        File.WriteAllBytes(path, data);
        return path;
    }

    /// <summary>The Pokémon each game sends: made legally in that game (retail), or a CFRU hack's own (one Gen 8).</summary>
    private static List<MonRecord> Sources(string dir, (string Name, int Gen, Func<byte[]> Blank) g)
    {
        var list = new List<MonRecord>();
        if (g.Gen == 0)
        {
            if (g.Name.StartsWith("Unbound"))
            {
                var path = Write(dir, "src-" + g.Name, CfruTests.Save("BEN", [],
                [
                    (0, 0, CfruTests.Compressed(25, 1000, [84, 98, 86, 85], "SPARKY")),
                    (0, 1, CfruTests.Compressed(819, 1000, [33, 39], "SKWOVET")),
                ]));
                var s = SaveOpener.Open(path);
                list.AddRange(s.Boxes[0].Slots.Take(2)!);
            }
            return list;
        }
        var src = Write(dir, "src-" + g.Name, g.Blank());
        var session = SaveSession.Open(src);
        int slot = 0;
        foreach (var sp in Species[g.Gen])
            session.StageNew(sp, 10, 0, slot++);
        session.Commit(new BackupStore(Path.Combine(dir, "vault")));
        var opened = SaveOpener.Open(src);
        list.AddRange(opened.Boxes[0].Slots.Take(slot)!);
        return list;
    }

    [Fact]
    public void EveryGameToEveryGame()
    {
        var rows = new List<string>();
        var failures = new List<string>();
        foreach (var from in Games)
        {
            var dir = TestSaves.TempDir();
            List<MonRecord> mons;
            try { mons = Sources(dir, from); }
            catch (Exception e) { failures.Add($"{from.Name}: couldn't make Pokémon to send: {e.Message}"); continue; }
            if (from.Gen > 0)
                foreach (var m in mons)
                    if (Legality.Check(m) is { Legal: false } bad)
                        failures.Add($"{from.Name}: New Pokémon {m.SpeciesName} isn't legal at the start: {bad.Why}");

            foreach (var to in Games)
            {
                var path = Write(dir, "to-" + to.Name, to.Blank());
                var before = File.ReadAllBytes(path);
                foreach (var mon in mons)
                {
                    var cell = $"{from.Name} → {to.Name}: {mon.SpeciesName}";
                    try
                    {
                        var r = Move(dir, path, mon, from, to);
                        rows.Add($"| {from.Name} | {to.Name} | {mon.SpeciesName} | {r} |");
                        if (r.StartsWith("FAIL"))
                            failures.Add($"{cell}: {r}");
                    }
                    catch (Exception e)
                    {
                        rows.Add($"| {from.Name} | {to.Name} | {mon.SpeciesName} | FAIL crash |");
                        failures.Add($"{cell}: crashed: {e.GetType().Name}: {e.Message}");
                    }
                    File.WriteAllBytes(path, before);
                }
            }
        }
        var table = "| From | To | Pokémon | Result |\n|---|---|---|---|\n" + string.Join("\n", rows);
        output.WriteLine(table);
        if (Environment.GetEnvironmentVariable("BOXKEEPER_MATRIX_OUT") is { Length: > 0 } outPath)
            File.WriteAllText(outPath, table + "\n");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>One move through the vault. Returns "ok", "ok (amber: …)", "refused: …" or "FAIL …".</summary>
    private static string Move(string dir, string path, MonRecord mon, (string Name, int Gen, Func<byte[]>) from,
        (string Name, int Gen, Func<byte[]>) to)
    {
        // Through the vault, as the apps do it.
        var vault = VaultStore.Open(Path.Combine(dir, "vault"));
        var (vb, vs, uid) = vault.Add(mon, allowSame: true);
        var fromVault = vault.Get(uid);
        vault.Remove(vb, vs);

        var session = SaveSession.Open(path);
        var check = session.Check(fromVault, 0, 3);
        bool mustWork = from.Gen > 0 && to.Gen >= from.Gen
                        && (to.Gen > 0 && mon.Species <= MaxSpecies(to.Gen) || to.Gen == 0 && mon.Species <= 386);
        bool mustRefuse = from.Gen > 0 && to.Gen > 0 && to.Gen < from.Gen && !Gen3Pair(from.Gen, to.Gen)
                          || to.Gen > 0 && mon.Species > MaxSpecies(to.Gen);
        if (!check.CanPut)
        {
            if (mustWork)
                return "FAIL refused but should go in: " + string.Join("; ", check.Red);
            return "refused: " + check.Red.First();
        }
        if (mustRefuse)
            return $"FAIL let in but the game can't hold it ({mon.Format}, amber: {string.Join("; ", check.Amber)})";

        session.Stage(fromVault, 0, 3, acceptAmber: true);
        session.Commit(new BackupStore(Path.Combine(dir, "vault")));

        var again = SaveOpener.Open(path);
        if (!again.ChecksumsOk)
            return "FAIL bad checksums after writing";
        var got = again.Boxes[0].Slots[3];
        if (got == null)
            return "FAIL slot empty after writing";
        if (again.Boxes.SelectMany(b => b.Slots).Count(s => s != null) != 1)
            return "FAIL something else in the save changed";
        if (got.Species != mon.Species)
            return $"FAIL came out as {got.SpeciesName}";
        if (got.Pid != mon.Pid || got.Tid != mon.Tid || got.OtName != mon.OtName)
            return "FAIL PID or trainer changed";
        if (!got.Ivs.SequenceEqual(mon.Ivs))
            return "FAIL IVs changed";
        var movesBefore = mon.Moves.Where(m => m.Move != 0).Select(m => m.Move).ToArray();
        var movesAfter = got.Moves.Where(m => m.Move != 0).Select(m => m.Move).ToArray();
        if (movesBefore.Length > 0 && movesAfter.Length == 0)
            return "FAIL moves lost";
        if (from.Gen > 0 && to.Gen > 0 && !movesBefore.SequenceEqual(movesAfter) && !check.Amber.Any(a => a.Contains("can't come along")))
            return $"FAIL moves changed {string.Join(",", movesBefore)} -> {string.Join(",", movesAfter)}";
        if (from.Gen > 0 && to.Gen > 0 && Legality.Check(got) is { Legal: false } bad)
            return "FAIL not legal after the move: " + bad.Why;
        return check.Amber.Count == 0 ? "ok" : "ok (" + check.Amber.First() + ")";
    }

    /// <summary>
    /// A legal Pokémon taken from a retail game into a hack and back again (as a player visiting Unbound or Heart &amp; Soul
    /// would) must come back the same and still legal, through a vault that is closed and opened in between.
    /// </summary>
    [Theory]
    [InlineData("Unbound (CFRU)")]
    [InlineData("Heart & Soul (expansion)")]
    public void RetailToHackAndBackStaysLegal(string hack)
    {
        var dir = TestSaves.TempDir();
        var mons = Sources(dir, Games[0]);
        var hackGame = Games.Single(g => g.Name == hack);
        var hackPath = Write(dir, "hack", hackGame.Blank());
        var backups = new BackupStore(Path.Combine(dir, "vault"));
        var s = SaveSession.Open(hackPath);
        for (int i = 0; i < mons.Count; i++)
            s.Stage(mons[i], 0, i, acceptAmber: true);
        s.Commit(backups);

        var vault = VaultStore.Open(Path.Combine(dir, "vault"));
        foreach (var m in SaveOpener.Open(hackPath).Boxes[0].Slots.Where(x => x != null))
            vault.Add(m!, allowSame: true);
        vault = VaultStore.Open(Path.Combine(dir, "vault"));

        var homePath = Write(dir, "home", Games[0].Blank());
        var home = SaveSession.Open(homePath);
        var back = vault.Occupied().Select(o => vault.Get(o.Uid)).ToList();
        Assert.Equal(mons.Count, back.Count);
        for (int i = 0; i < back.Count; i++)
        {
            var check = home.Check(back[i], 0, i);
            Assert.True(check.CanPut, check.ToString());
            home.Stage(back[i], 0, i, acceptAmber: true);
        }
        home.Commit(backups);
        var got = SaveOpener.Open(homePath);
        Assert.True(got.ChecksumsOk);
        foreach (var m in mons)
        {
            var g = got.Boxes[0].Slots.Single(x => x?.Pid == m.Pid)!;
            Assert.Equal((m.Species, m.Nickname, m.OtName, m.Tid, m.Sid), (g.Species, g.Nickname, g.OtName, g.Tid, g.Sid));
            Assert.Equal(m.Ivs, g.Ivs);
            Assert.Equal(m.Moves.Select(x => x.Move), g.Moves.Select(x => x.Move));
            // Byte for byte the same Pokémon, except that CFRU hacks pick the ability from the PID (as later games
            // do), so the GBA ability bit follows what the player saw there; the checksum changes with it.
            var a = new PK3(Convert.FromBase64String(m.RawBase64)).Data.ToArray();
            var b = new PK3(Convert.FromBase64String(g.RawBase64)).Data.ToArray();
            if (hack.StartsWith("Unbound"))
            {
                a[0x4B] &= 0x7F; b[0x4B] &= 0x7F;
                a[0x1C] = b[0x1C] = a[0x1D] = b[0x1D] = 0;
            }
            var diffs = Enumerable.Range(0, a.Length).Where(i => a[i] != b[i]).Select(i => $"{i:X2}:{a[i]:X2}->{b[i]:X2}");
            Assert.True(!diffs.Any(), "bytes differ (decrypted): " + string.Join(" ", diffs));
            Assert.True(Legality.Check(g) is not { Legal: false }, Legality.Check(g)?.Why);
        }
    }

    private static bool Gen3Pair(int a, int b) => a == 3 && b == 3;

    private static int MaxSpecies(int gen) => gen switch { 3 => 386, 4 => 493, 5 => 649, _ => 1025 };
}
