using PKHeX.Core;

namespace Vault.Core;

/// <summary>
/// Evolutions that need a trade (Kadabra, Machoke, Onix with a Metal Coat…), done here as if the Pokémon had been
/// traded away and back. Real games only: a hack's own species and evolutions aren't known here.
/// </summary>
public static class TradeEvolution
{
    /// <param name="Item">National item id it must hold (consumed), 0 for none.</param>
    private sealed record Rule(ushort From, ushort To, ushort Item, string ItemName);

    private static readonly Rule[] Rules =
    [
        new(64, 65, 0, ""), new(67, 68, 0, ""), new(75, 76, 0, ""), new(93, 94, 0, ""),
        new(61, 186, 221, "King's Rock"), new(79, 199, 221, "King's Rock"),
        new(95, 208, 233, "Metal Coat"), new(123, 212, 233, "Metal Coat"),
        new(117, 230, 235, "Dragon Scale"), new(137, 233, 252, "Up-Grade"),
        new(366, 367, 226, "Deep Sea Tooth"), new(366, 368, 227, "Deep Sea Scale"),
        new(112, 464, 321, "Protector"), new(125, 466, 322, "Electirizer"), new(126, 467, 323, "Magmarizer"),
        new(233, 474, 324, "Dubious Disc"), new(356, 477, 325, "Reaper Cloth"),
        new(349, 350, 537, "Prism Scale"),
        new(525, 526, 0, ""), new(533, 534, 0, ""), new(588, 589, 0, ""), new(616, 617, 0, ""),
    ];

    private const ushort Everstone = 229;

    /// <summary>A trade evolution this Pokémon could take in its own game.</summary>
    /// <param name="Ready">False when it still needs to hold <see cref="ItemName"/>.</param>
    public readonly record struct Option(ushort To, string ToName, string ItemName, bool Ready);

    public static List<Option> Options(PKM pk)
    {
        var list = new List<Option>();
        if (pk.IsEgg || (pk is PK3 p3 && p3.SpeciesInternal >= IdMap.Foreign))
            return list;
        ushort held = NationalItem(pk);
        if (held == Everstone)
            return list;
        foreach (var r in Rules)
        {
            if (r.From != pk.Species || r.To > pk.MaxSpeciesID)
                continue;
            if (r.Item != 0 && r.Item > pk.MaxItemID)
                continue;   // the item isn't in this generation (e.g. Prism Scale before Gen 5)
            list.Add(new Option(r.To, Names.SpeciesName(r.To), r.ItemName, r.Item == 0 || held == r.Item));
        }
        return list;
    }

    /// <summary>Evolves it in place; throws when it can't evolve that way.</summary>
    public static void Evolve(PKM pk, ushort to)
    {
        var opt = Options(pk).FirstOrDefault(o => o.To == to);
        if (opt.To == 0)
            throw new InvalidOperationException($"{Names.SpeciesName(pk.Species)} can't evolve into {Names.SpeciesName(to)} by trading.");
        if (!opt.Ready)
            throw new InvalidOperationException($"It has to hold the {opt.ItemName} first.");
        bool nicknamed = pk.IsNicknamed;
        if (Rules.First(r => r.From == pk.Species && r.To == to).Item != 0)
            pk.HeldItem = 0;   // the item is used up, as in the games
        pk.Species = to;
        if (pk.Format >= 4)
            pk.RefreshAbility(pk.AbilityNumber switch { 4 => 2, 2 => 1, _ => 0 });
        if (!nicknamed)
            pk.Nickname = SpeciesName.GetSpeciesNameGeneration(to, pk.Language, pk.Format);
    }

    private static ushort NationalItem(PKM pk) =>
        pk is PK3 ? (ushort)ItemConverter.GetItemFuture3(BitConverter.ToUInt16(pk.Data[0x22..])) : (ushort)pk.HeldItem;
}
