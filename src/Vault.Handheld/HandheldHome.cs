using SkiaSharp;
using Vault.Core;

namespace Vault.Handheld;

/// <summary>
/// The home screen: a tile per save found on the card, then a greyed tile for each supported game with no save
/// found yet (like PKSM's game list), which explains where to put one.
/// </summary>
internal sealed partial class HandheldApp
{
    private sealed record HomeTile(string Title, string Sub, ushort Species, SKColor Color, FoundSave? Save, string Help);

    /// <summary>Supported games: ids as the save readers give them, the picture on the tile and its colour.</summary>
    private static readonly (string Title, string[] Ids, ushort Species, SKColor Color, string Folder)[] Supported =
    [
        ("FireRed", ["fr"], 6, new(0xE0, 0x4A, 0x3A), "gba"),
        ("LeafGreen", ["lg"], 3, new(0x4C, 0xA8, 0x4A), "gba"),
        ("Ruby", ["r", "rs"], 383, new(0xC8, 0x2E, 0x3C), "gba"),
        ("Sapphire", ["s", "rs"], 382, new(0x2E, 0x5C, 0xC8), "gba"),
        ("Emerald", ["e"], 384, new(0x2E, 0xA0, 0x6A), "gba"),
        ("Diamond", ["d", "dp"], 483, new(0x5A, 0x7C, 0xD8), "nds"),
        ("Pearl", ["p", "dp"], 484, new(0xD8, 0x7C, 0xB0), "nds"),
        ("Platinum", ["pt"], 487, new(0x8A, 0x8A, 0x9A), "nds"),
        ("HeartGold", ["hg", "hgss"], 250, new(0xD8, 0xA0, 0x2E), "nds"),
        ("SoulSilver", ["ss", "hgss"], 249, new(0x9A, 0xA8, 0xC0), "nds"),
        ("Black", ["b", "bw"], 643, new(0x3A, 0x3A, 0x44), "nds"),
        ("White", ["w", "bw"], 644, new(0xC8, 0xC8, 0xD0), "nds"),
        ("Black 2", ["b2", "b2w2"], 646, new(0x2E, 0x3A, 0x5A), "nds"),
        ("White 2", ["w2", "b2w2"], 646, new(0xE0, 0xD8, 0xE8), "nds"),
    ];

    private static readonly SKColor HackColor = new(0x7A, 0x4C, 0xC8);

    private List<HomeTile>? _home;

    private int HomeCols => Math.Max(3, (W - 20) / 170);

    private List<HomeTile> HomeTiles()
    {
        if (_home != null)
            return _home;
        var tiles = new List<HomeTile>();
        var found = new HashSet<string>();
        // Two saves of the same game look alike: show their file names on the tiles then.
        var gameCounts = (_saves ?? []).GroupBy(f => f.View.Game.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Count());
        foreach (var f in _saves ?? [])
        {
            var id = f.View.Game.ToLowerInvariant();
            var game = Supported.FirstOrDefault(g => g.Ids.Contains(id));
            bool retail = game.Title != null;
            if (retail)
                found.Add(game.Title!);
            ushort species = retail ? game.Species : f.View.Party.FirstOrDefault(m => !m.IsEgg)?.Species ?? f.View.AllMons.FirstOrDefault()?.Species ?? 0;
            string sub = gameCounts[id] > 1 ? $"{f.View.Trainer} · {Path.GetFileName(f.Path)}" : $"{f.View.Trainer} · {f.View.PlayTime} · {f.Where}";
            var known = retail ? null : Hacks.ForFile(Path.GetFileName(f.Path));
            tiles.Add(new HomeTile(retail ? game.Title! : known?.Title ?? f.Title, sub, species, retail ? game.Color : HackColor, f, ""));
        }
        foreach (var g in Supported.Where(g => !found.Contains(g.Title)))
            tiles.Add(new HomeTile(g.Title, "No save found", g.Species, g.Color, null,
                $"Boxkeeper looks in saves/{g.Folder} (RetroArch{(g.Folder == "nds" ? ", DraStic" : "")}), next to the game in roms/{g.Folder}, " +
                "and in PokeDaisy's saves folder. Play the game and save once in it, then choose Look again. " +
                "Y on this screen lists every save file found, by name. " +
                "To copy a save over from a computer (over Wi-Fi or with the SD card), see the README."));
        // The major hacks: a tile each, grey until a save of it is found (matched by file name).
        var hackSaves = (_saves ?? []).Where(f => Supported.All(g => !g.Ids.Contains(f.View.Game.ToLowerInvariant()))).ToList();
        foreach (var h in Hacks.All.Where(h => !hackSaves.Any(f => h.Matches(Path.GetFileName(f.Path)))))
            tiles.Add(new HomeTile(h.Title, "No save found", h.Mascot, HackColor, null,
                $"{h.Title} is a {h.Base} hack on {h.Engine}{(h.Tested ? "" : " (should work, not checked by hand yet)")}. " +
                "Boxkeeper finds its save in saves/gba or next to the game in roms/gba, and reads its own Pokémon, moves and items " +
                $"from the hack's ROM in roms/gba with the same name as the save, e.g. \"Pokemon {h.Title}.gba\" and \"Pokemon {h.Title}.srm\". " +
                "Other hacks on the same engines work too: their saves get a tile of their own when found."));
        return _home = tiles;
    }

    private void DrawHome(SKCanvas c)
    {
        var tiles = HomeTiles();
        int cols = HomeCols, gap = 8, tw = (W - 20 - gap * (cols - 1)) / cols, th = Math.Clamp((H - 112) / 3 - gap, 64, 118);
        int haveSaves = tiles.Count(t => t.Save != null);
        Label(c, haveSaves == 0 ? "NO SAVES FOUND YET · SUPPORTED GAMES" : $"YOUR GAMES ({haveSaves})", 14, 62, 12, Dim, bold: true);
        int visibleRows = Math.Max(1, (H - 72 - 32) / (th + gap));
        int selRow = _saveIdx / cols, totalRows = (tiles.Count + cols - 1) / cols;
        int firstRow = Math.Clamp(selRow - visibleRows / 2, 0, Math.Max(0, totalRows - visibleRows));
        for (int i = firstRow * cols; i < Math.Min(tiles.Count, (firstRow + visibleRows) * cols); i++)
        {
            var t = tiles[i];
            int x = 10 + i % cols * (tw + gap), y = 72 + (i / cols - firstRow) * (th + gap);
            bool sel = i == _saveIdx, have = t.Save != null;
            var bg = have ? t.Color : Panel;
            Fill(c, x, y, tw, th, bg, 10);
            if (have)
                Fill(c, x, y + th - th * 3 / 10, tw, th * 3 / 10, new SKColor(0, 0, 0, 90), 10);
            if (sel)
                Stroke(c, x, y, tw, th, have ? Text : Accent, 10, 3);
            if (t.Species != 0)
            {
                int ps = Math.Min(th - 10, tw * 2 / 5);
                using var layer = new SKPaint { Color = SKColors.White.WithAlpha(have ? (byte)255 : (byte)70) };
                c.SaveLayer(layer);
                Sprite(c, new MonRecord { Species = t.Species }, x + tw - ps - 4, y + 4, ps, ps);
                c.Restore();
            }
            var ink = have ? SKColors.White : Dim;
            Label(c, t.Title, x + 10, y + 24, 15, have ? SKColors.White : Text, bold: true, maxW: tw - 20 - (t.Species != 0 ? Math.Min(th - 10, tw * 2 / 5) / 2 : 0));
            Label(c, t.Sub, x + 10, y + th - th * 3 / 20 + 4, 11, ink, maxW: tw - 20);
        }
        if (totalRows > visibleRows)
            Label(c, $"{selRow + 1}/{totalRows}", W - 14, 62, 11, Dim, right: true);
    }
}
