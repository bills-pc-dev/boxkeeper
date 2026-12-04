using PKHeX.Core;
using Vault.Core;
using Xunit;

namespace Vault.Tests;

public class MonFileTests
{
    [Fact]
    public void AFireRedPokemonGoesOutAsAPk3AndComesBackTheSame()
    {
        var dir = TestSaves.TempDir();
        var path = Path.Combine(dir, "fr.sav");
        File.WriteAllBytes(path, TestSaves.FireRed([], [TestSaves.Mon(25, 135, [84, 45], pid: 0xCAFEBABE)]));
        var m = SaveOpener.Open(path).Boxes[0].Slots[0]!;
        Assert.True(MonFile.IsStandard(m));
        var file = MonFile.Write(m, dir);
        Assert.EndsWith(".pk3", file);
        // PKHeX reads it as the same Pokémon.
        var pk = EntityFormat.GetFromBytes(File.ReadAllBytes(file))!;
        Assert.Equal(25, pk.Species);
        Assert.Equal(0xCAFEBABEu, pk.PID);
        var back = MonFile.Read(file);
        Assert.Equal(m.RawBase64, back.RawBase64);
        Assert.Equal(m.Nickname, back.Nickname);

        var vault = VaultStore.Open(Path.Combine(dir, "vault"));
        var (_, _, uid) = vault.Add(back);
        Assert.Equal(25, vault.Get(uid).Species);
    }

    [Fact]
    public void AHackPokemonGoesOutAsBkmon()
    {
        var m = new MonRecord { Origin = GameId.Cfru, Format = "pk3", Species = 6, SpeciesName = "Charizard", Nickname = "CHARIZARD", Level = 50, Pid = 1, RawBase64 = "AA==", Uid = "abc" };
        var dir = TestSaves.TempDir();
        var file = MonFile.Write(m, dir);
        Assert.EndsWith(".bkmon", file);
        var back = MonFile.Read(file);
        Assert.Equal(6, back.Species);
        Assert.Equal("", back.Uid);
    }

    [Fact]
    public void ShowdownTextLooksLikeShowdowns()
    {
        var m = new MonRecord
        {
            Species = 25, SpeciesName = "Pikachu", Nickname = "Sparky", Gender = "M", Level = 50, Nature = "Jolly", IsShiny = true,
            HeldItem = 213, HeldItemName = "Light Ball",
            Ivs = [31, 31, 31, 31, 30, 31], Evs = [4, 252, 0, 252, 0, 0],
            Moves = [new MoveSlot(85, 85, "Thunderbolt", 15, 0), new MoveSlot(98, 98, "Quick Attack", 30, 0)],
        };
        var t = Showdown.Text(m, "Static");
        Assert.Equal("Sparky (Pikachu) (M) @ Light Ball\nAbility: Static\nLevel: 50\nShiny: Yes\nEVs: 4 HP / 252 Atk / 252 Spe\nJolly Nature\nIVs: 30 SpA\n- Thunderbolt\n- Quick Attack",
            t.Replace("\r\n", "\n"));
    }
}
