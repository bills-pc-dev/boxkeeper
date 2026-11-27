using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Vault.Core;

namespace Vault.App;

/// <summary>Box sprites, balls and items (PKHeX's artwork sprite set, GPLv3; see NOTICE.md).</summary>
public static class Sprites
{
    private static readonly Dictionary<string, Bitmap?> Cache = new();

    private static Bitmap? Load(string rel)
    {
        if (Cache.TryGetValue(rel, out var b))
            return b;
        try
        {
            var uri = new Uri($"avares://PokemonVault/Assets/sprites/{rel}");
            if (AssetLoader.Exists(uri))
            {
                using var s = AssetLoader.Open(uri);
                b = new Bitmap(s);
            }
        }
        catch (Exception)
        {
            b = null;
        }
        Cache[rel] = b;
        return b;
    }

    public static Bitmap? Mon(MonRecord m)
    {
        if (m.IsEgg)
            return Load("mon/a_egg.png");
        if (m.Species == 0)
            return FromRom(m);
        var f = m.Form > 0 ? $"-{m.Form}" : "";
        var normal = Load($"mon/a_{m.Species}{f}.png") ?? Load($"mon/a_{m.Species}.png");
        if (!m.IsShiny)
            return normal ?? FromRom(m);
        return Load($"shiny/a_{m.Species}{f}s.png") ?? Load($"shiny/a_{m.Species}s.png") ?? normal ?? FromRom(m);
    }

    /// <summary>A hack's own Pokémon: its picture from the player's ROM.</summary>
    private static Bitmap? FromRom(MonRecord m)
    {
        if (m.RomPicture() is not { } px)
            return null;
        var key = $"rom:{m.Rom!.Name}:{m.NativeSpecies}:{m.IsShiny}";
        if (Cache.TryGetValue(key, out var b))
            return b;
        var wb = new WriteableBitmap(new Avalonia.PixelSize(RomSprites.Size, RomSprites.Size), new Avalonia.Vector(96, 96),
            Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Unpremul);
        using (var fb = wb.Lock())
        {
            var bytes = new byte[px.Length * 4];
            Buffer.BlockCopy(px, 0, bytes, 0, bytes.Length);
            System.Runtime.InteropServices.Marshal.Copy(bytes, 0, fb.Address, bytes.Length);
        }
        Cache[key] = wb;
        return wb;
    }

    public static Bitmap? Ball(int ball) => ball > 0 ? Load($"ball/_ball{ball}.png") : Load("ball/_ball4.png");

    public static Bitmap? Item(ushort id) => id > 0 ? Load($"item/aitem_{id}.png") : null;
}
