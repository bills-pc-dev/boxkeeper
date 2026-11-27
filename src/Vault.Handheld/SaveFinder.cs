using Vault.Core;

namespace Vault.Handheld;

/// <summary>A GBA or DS save found on the card, with the ROM next to it when there is one (hacks need it for their own names).</summary>
internal sealed record FoundSave(string Path, string? Rom, string Where, OpenedSave View, PortTable? Table)
{
    public string Title => System.IO.Path.GetFileNameWithoutExtension(Path.EndsWith(".gba.sav") || Path.EndsWith(".nds.sav") ? Path[..^4] : Path);
}

internal static class SaveFinder
{
    /// <summary>Knulli's places: RetroArch saves, PokeDaisy saves, and saves kept beside ROMs.</summary>
    public static readonly string[] KnulliSaveDirs = ["/userdata/saves", "/userdata/roms/ports/pokedaisy/saves", "/userdata/roms/gba", "/userdata/roms/nds"];
    public static readonly string[] KnulliRomDirs = ["/userdata/roms/gba"];

    public static List<FoundSave> Find(IEnumerable<string> saveDirs, IEnumerable<string> romDirs, Action<string>? progress = null)
    {
        var roms = new Dictionary<string, string>();
        foreach (var dir in romDirs.Where(Directory.Exists))
            foreach (var rom in Files(dir, 4).Where(f => f.EndsWith(".gba", StringComparison.OrdinalIgnoreCase)))
                roms.TryAdd(Key(rom), rom);

        var tables = new Dictionary<string, PortTable?>();
        var found = new List<FoundSave>();
        var seen = new HashSet<string>();
        foreach (var dir in saveDirs.Where(Directory.Exists))
            foreach (var path in Files(dir, 4))
            {
                var lower = path.ToLowerInvariant();
                if (!(lower.EndsWith(".srm") || lower.EndsWith(".sav") || lower.EndsWith(".dsv")) || !seen.Add(Path.GetFullPath(path)))
                    continue;
                long size = new FileInfo(path).Length;
                // GBA saves (32-128 KB, some with a trailer) and DS saves (512 KB, DraStic/DeSmuME add a 122-byte footer).
                if (size is (< 0x8000 or > 0x20400) and not (>= 0x80000 and <= 0x80100))
                    continue;
                progress?.Invoke(Path.GetFileName(path));
                roms.TryGetValue(Key(path), out var rom);
                PortTable? table = null;
                if (rom != null && !tables.TryGetValue(rom, out table))
                {
                    try { table = RomTable.FromRom(rom); } catch (Exception) { table = null; }
                    tables[rom] = table;
                }
                try
                {
                    // Hacks are read with their ROM's names; a retail ROM's table isn't needed.
                    var bytes = File.ReadAllBytes(path);
                    var family = SaveTracker.Family(bytes);
                    var useTable = family is "cfru" or null || family == "hns3ds" && table?.SaveBlockBag != null ? table : null;
                    var view = SaveOpener.Open(path, null, useTable);
                    string where = lower.Contains("/pokedaisy/") ? "PokeDaisy" : lower.Contains("/saves/") ? "RetroArch" : "Card";
                    found.Add(new FoundSave(path, rom, where, view, useTable));
                }
                catch (Exception)
                {
                    // Not a save the vault reads (another system's, or blank).
                }
            }
        return found.OrderByDescending(f => File.GetLastWriteTimeUtc(f.Path)).ToList();
    }

    private static IEnumerable<string> Files(string dir, int depth)
    {
        IEnumerable<string> here;
        try { here = Directory.GetFiles(dir); } catch (Exception) { yield break; }
        foreach (var f in here)
            yield return f;
        if (depth <= 0)
            yield break;
        string[] subs;
        try { subs = Directory.GetDirectories(dir); } catch (Exception) { yield break; }
        foreach (var s in subs)
            foreach (var f in Files(s, depth - 1))
                yield return f;
    }

    /// <summary>"Pokemon Odyssey.srm", "Pokemon Odyssey.gba.sav" and "Pokemon Odyssey.gba" share a key.</summary>
    private static string Key(string path)
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        foreach (var ext in new[] { ".sav", ".srm", ".gba" })
            if (name.EndsWith(ext))
                name = name[..^ext.Length];
        if (name.EndsWith(".gba"))
            name = name[..^4];
        return name;
    }
}
