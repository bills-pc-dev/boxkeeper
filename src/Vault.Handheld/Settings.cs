using System.Text.Json;
using SkiaSharp;

namespace Vault.Handheld;

/// <summary>The handheld's settings (Start on the saves list), kept next to the vault so updates don't reset them.</summary>
internal sealed class Settings
{
    /// <summary>0 Normal, 1 Large, 2 Extra large: the screen is drawn at a smaller size and scaled up to fill it.</summary>
    public int Size { get; set; }
    /// <summary>0 Grid (box slots and a details panel), 1 List (one row per Pokémon, more at a glance).</summary>
    public int Layout { get; set; }
    /// <summary>0 Modern (dark), 1 Classic PC (light, like the old storage-system screens).</summary>
    public int Look { get; set; }

    public static readonly string[] Sizes = ["Normal", "Large", "Extra large"];
    public static readonly string[] Layouts = ["Grid", "List"];
    public static readonly string[] Looks = ["Modern", "Classic PC"];

    /// <summary>Canvas height for each size; the width follows the screen's shape.</summary>
    public int CanvasHeight => Size switch { 1 => 400, 2 => 340, _ => 480 };

    private string? _path;

    public static Settings Load(string dir)
    {
        var path = Path.Combine(dir, "handheld-settings.json");
        Settings s;
        try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new(); }
        catch (Exception) { s = new(); }
        s._path = path;
        s.Size = Math.Clamp(s.Size, 0, 2);
        s.Layout = Math.Clamp(s.Layout, 0, 1);
        s.Look = Math.Clamp(s.Look, 0, 1);
        return s;
    }

    public void Save()
    {
        if (_path == null)
            return;
        try { File.WriteAllText(_path, JsonSerializer.Serialize(this)); } catch (Exception) { }
    }
}

/// <summary>Colours for a look.</summary>
internal sealed record Palette(SKColor Bg, SKColor Panel, SKColor PanelHi, SKColor Text, SKColor Dim, SKColor Accent, SKColor Green, SKColor Gold, SKColor VaultBlue, SKColor OnAccent)
{
    public static readonly Palette Modern = new(new(0x10, 0x13, 0x28), new(0x1B, 0x20, 0x40), new(0x26, 0x2D, 0x58), SKColors.White,
        new(0x9A, 0xA3, 0xC7), new(0xEF, 0x53, 0x50), new(0x3C, 0xB3, 0x71), new(0xF2, 0xC1, 0x4E), new(0x5C, 0x7C, 0xFA), SKColors.White);

    // Light cream panels on a sky-blue wallpaper, dark text: the feel of the handheld-era storage PC, drawn fresh.
    public static readonly Palette Classic = new(new(0x6E, 0x9E, 0xD8), new(0xF6, 0xF0, 0xD6), new(0xFF, 0xFA, 0xE8), new(0x2C, 0x2C, 0x3A),
        new(0x46, 0x4C, 0x6C), new(0xD8, 0x48, 0x40), new(0x2E, 0x8A, 0x46), new(0xB8, 0x7A, 0x10), new(0x30, 0x58, 0xC0), SKColors.White);
}
