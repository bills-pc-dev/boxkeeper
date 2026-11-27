using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

/// <summary>The editor's held-item list is the game's own: Gen 3 holdables for retail, the ROM's items for hacks.</summary>
public class HeldItemTests
{
    [Fact]
    public void RetailListIsGen3HoldablesWithoutKeyItems()
    {
        var items = IdMap.Retail.HeldItems();
        Assert.Equal(244, items.Count);
        Assert.Contains(items, i => i.Name == "Leftovers");
        Assert.DoesNotContain(items, i => i.Name == "Bicycle" || i.Name == "Mach Bike");
    }

    [Fact]
    public void HnS3dsListHasItsOwnItems()
    {
        var map = new IdMap(PortTable.Embedded("hns3ds"));
        var items = map.HeldItems();
        Assert.True(items.Count > 244, $"{items.Count}");
        Assert.Contains(items, i => i.Name.Equals("Leftovers", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(items, i => i.Pk >= IdMap.Foreign); // items only this game has
    }

    [Fact]
    public void RawItemEditSticks()
    {
        var pk = TestSaves.Mon(1, 135, [33, 45]);
        var leftovers = IdMap.Retail.HeldItems().First(i => i.Name == "Leftovers").Pk;
        new MonEdit { HeldItemPk = leftovers }.Apply(pk, isParty: false);
        Assert.Equal(leftovers, BitConverter.ToUInt16(pk.Data[0x22..]));
        new MonEdit { HeldItemPk = IdMap.Foreign + 600 }.Apply(pk, isParty: false);
        Assert.Equal(IdMap.Foreign + 600, BitConverter.ToUInt16(pk.Data[0x22..]));
    }

    [Fact]
    public void MovesAreTheGamesOwnWithLearnsetsFirst()
    {
        Assert.Equal(354, IdMap.Retail.Moves().Count);
        Assert.Contains((ushort)Move.VineWhip, IdMap.Retail.LevelMoves((ushort)Species.Bulbasaur));
        var hns = new IdMap(PortTable.Embedded("hns3ds"));
        var moves = hns.Moves();
        Assert.True(moves.Count > 354, $"{moves.Count}");
        Assert.Contains(moves, m => m.Pk >= IdMap.Foreign);
        var lucario = hns.LevelMoves((ushort)Species.Lucario);
        Assert.NotEmpty(lucario);
        Assert.All(lucario, v => Assert.Contains(moves, m => m.Pk == v));
    }
}
