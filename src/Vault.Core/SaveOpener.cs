using PKHeX.Core;
namespace Vault.Core;

/// <summary>
/// Opens a save and picks the reader. The file is first unwrapped from whatever shape
/// the device left it in (<see cref="CartSave"/>: Pocket, EverDrive, emulators, our ports),
/// then: our ports by file name (or an explicit game id), Heart &amp; Soul and CFRU hacks
/// (Unbound, Radical Red...) by their sector layout, everything else through PKHeX.
/// </summary>
public static class SaveOpener
{
    /// <summary>The Heart &amp; Soul port's Emerald-layout copy for PKSM: retail sectors, Heart &amp; Soul mons.</summary>
    private const string HnsPksm = "hns3ds-pksm";

    /// <param name="game">Force a reader: firered3ds, swsh3ds, hns3ds, unbound3ds, cfru; null to detect.</param>
    /// <param name="table">Names for ids past retail: a port table (Sword &amp; Shield 3DS) or a ROM table (<see cref="RomTable"/>).</param>
    public static OpenedSave Open(string path, string? game = null, PortTable? table = null)
    {
        var data = File.ReadAllBytes(path);
        // DS games (512 KB and up, with or without an emulator footer): PKHeX reads them as they are.
        if (data.Length >= 0x80000 && IsDs(data, path) && PkhexSaveReader.TryRead(path, data, null, null, null) is { } ds)
            return ds;
        var cart = CartSave.Normalize(data);
        var flash = cart?.Flash ?? data;
        var name = Path.GetFileName(path).ToLowerInvariant();
        game ??= name switch
        {
            "firered3ds.sav" => GameId.FireRed3ds,
            "swsh3ds.sav" => GameId.SwSh3ds,
            "hns3ds.sav" => GameId.HnS3ds,
            "unbound3ds.sav" => GameId.Unbound3ds,
            "hns3ds-pksm.sav" => HnsPksm,
            _ when cart != null && Hns3dsSaveReader.Looks(flash) => GameId.HnS3ds,
            _ when cart != null && CfruSaveReader.Looks(flash) => GameId.Cfru,
            _ => null,
        };
        if (cart is { IsBlank: true })
            throw new InvalidDataException("This save file is blank (erased flash): the game was never saved.");

        OpenedSave s = game switch
        {
            GameId.HnS3ds => Hns3dsSaveReader.Read(path, flash, table ?? PortTable.Embedded("hns3ds")),
            HnsPksm => PkhexSaveReader.TryRead(path, flash, GameId.HnS3ds, "Heart & Soul 3DS (PKSM copy)", table ?? PortTable.Embedded("hns3ds"))
                       ?? throw new InvalidDataException("Not a Heart & Soul PKSM copy (Emerald layout expected)."),
            GameId.Unbound3ds => CfruSaveReader.Read(path, flash, GameId.Unbound3ds, "Unbound 3DS", table),
            GameId.Cfru => CfruSaveReader.Read(path, flash, GameId.Cfru, CfruName(table), table),
            GameId.FireRed3ds => PkhexSaveReader.TryRead(path, flash, game, "FireRed 3DS", table)
                                 ?? throw new InvalidDataException("Not a FireRed save."),
            GameId.SwSh3ds => SwSh(path, flash, table),
            _ => PkhexSaveReader.TryRead(path, flash, null, null, table)
                 ?? throw new InvalidDataException($"Not a save the vault recognises: {Path.GetFileName(path)} ({data.Length} bytes)."),
        };
        if (table?.Sprites != null)
            foreach (var m in s.AllMons)
                m.Rom = table;
        if (cart != null)
        {
            s.Cart = cart;
            s.Notes.InsertRange(0, cart.Notes);
        }
        return s;
    }

    /// <summary>A Diamond-to-Black 2/White 2 save (Gen 4 or 5), as PKHeX sees it.</summary>
    public static bool IsDs(byte[] data, string? path = null) =>
        data.Length >= 0x80000 && SaveUtil.TryGetSaveFile(data, out var sav, path) && sav is SAV4 or SAV5;

    private static string CfruName(PortTable? rom) =>
        rom == null ? "CFRU hack (Unbound, Radical Red...)" : $"CFRU hack, ROM {rom.Name}";

    private static OpenedSave SwSh(string path, byte[] flash, PortTable? table)
    {
        var s = PkhexSaveReader.TryRead(path, flash, GameId.SwSh3ds, "Sword & Shield 3DS", table)
                ?? throw new InvalidDataException("Not a Sword & Shield 3DS save (FRLG layout expected).");
        if (table == null)
            s.Notes.Add("No species table given: Galar Pokémon show as unknown species. Pass --table swsh-table.tsv from the build.");
        return s;
    }
}
