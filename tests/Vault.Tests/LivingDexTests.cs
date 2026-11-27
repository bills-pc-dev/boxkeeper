using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

/// <summary>Living dex: low legal levels by default, a summary first, empty slots only.</summary>
public class LivingDexTests
{
    private const string Saves = "/mnt/project-files/vault-test-saves/";

    private static string FreshFireRed()
    {
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, "firered.sav");
        File.WriteAllBytes(path, TestSaves.FireRed([TestSaves.Mon(1, 135, [33, 45])], []));
        return path;
    }

    [Fact]
    public void FireRedLivingDexIsLegalAndLowLevel()
    {
        var path = FreshFireRed();
        var session = SaveSession.Open(path);
        var plan = LivingDex.Plan(session, new LivingDexOptions());
        var ready = plan.Ready.ToList();

        Assert.True(plan.Checked);
        Assert.True(ready.Count >= 375, plan.Summary() + "\n" + string.Join(", ", plan.LeftOut.Select(e => e.Name + ":" + e.Reason)));
        Assert.DoesNotContain(ready, e => e.Species == 1); // already in the party
        Assert.All(ready, e => Assert.True(new LegalityAnalysis(e.Pk3!).Valid, $"{e.Name} L{e.Level}"));
        Assert.True(ready.Max(e => e.Level) <= 70, plan.Summary());
        Assert.True(ready.Average(e => e.Level) < 25, plan.Summary());
        Assert.Equal(5, ready.First(e => e.Species == (ushort)Species.Charmander).Level);
        Assert.Equal(16, ready.First(e => e.Species == (ushort)Species.Ivysaur).Level);
        Assert.DoesNotContain(ready, e => e.Shiny);
        Assert.Contains("lowest level", plan.Summary());

        Assert.Equal(ready.Count, session.StageLivingDex(plan));
        session.Commit(new BackupStore(Path.Combine(Path.GetDirectoryName(path)!, "vault")));
        var back = SaveOpener.Open(path);
        var got = back.Boxes.SelectMany(b => b.Slots).OfType<MonRecord>().ToList();
        Assert.Equal(ready.Count, got.Count);
        Assert.Equal(ready.Select(e => (int)e.Species), got.Select(m => (int)m.Species)); // National Dex order from Box 1
        var charmander = got.First(m => m.Species == (ushort)Species.Charmander);
        Assert.True(new LegalityAnalysis(new PK3(Convert.FromBase64String(charmander.RawBase64))).Valid);

        // Running it again finds nothing missing.
        Assert.Empty(LivingDex.Plan(SaveSession.Open(path), new LivingDexOptions()).Ready);
    }

    [Fact]
    public void ShinyAndFixedLevelOptions()
    {
        var session = SaveSession.Open(FreshFireRed());
        var plan = LivingDex.Plan(session, new LivingDexOptions { Shiny = true, Level = LivingDexLevel.Fixed, FixedLevel = 30 });
        var ready = plan.Ready.ToList();
        Assert.True(ready.Count(e => e.Shiny) > 300, plan.Summary());
        Assert.All(ready, e => Assert.True(e.Level >= 30));
        Assert.Equal(30, ready.First(e => e.Species == (ushort)Species.Pidgey).Level);
        Assert.Equal(36, ready.First(e => e.Species == (ushort)Species.Charizard).Level); // can't be lower than it evolves
        Assert.All(ready.Take(40), e => Assert.True(new LegalityAnalysis(e.Pk3!).Valid, e.Name));
    }

    [Fact]
    public void MinLevelFollowsEvolutions()
    {
        Assert.Equal(5, LivingDex.MinLevel((ushort)Species.Bulbasaur));
        Assert.Equal(32, LivingDex.MinLevel((ushort)Species.Venusaur));
        Assert.Equal(6, LivingDex.MinLevel((ushort)Species.Lucario)); // Riolu by friendship: one level past its own
        Assert.Equal(5, LivingDex.MinLevel((ushort)Species.Riolu));
    }

    [Fact]
    public void HeartAndSoulLivingDexUsesEvolutionLevels()
    {
        const string name = "3ds/newxl/hns3ds.sav";
        if (!File.Exists(Saves + name))
            return;
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, "hns3ds.sav");
        File.Copy(Saves + name, path);
        var session = SaveSession.Open(path);
        var plan = LivingDex.Plan(session, new LivingDexOptions());
        Assert.False(plan.Checked);
        var ready = plan.Ready.ToList();
        Assert.NotEmpty(ready);
        Assert.DoesNotContain(ready, e => e.Level == 100);
        if (ready.FirstOrDefault(e => e.Species == (ushort)Species.Lucario) is { } luc)
            Assert.Equal(6, luc.Level);
        int n = session.StageLivingDex(plan);
        session.Commit(new BackupStore(Path.Combine(dir, "vault")));
        var back = SaveOpener.Open(path).AllMons.ToList();
        Assert.True(back.Count >= n);
        Assert.Contains("can't legality check", plan.Summary());
    }
}
