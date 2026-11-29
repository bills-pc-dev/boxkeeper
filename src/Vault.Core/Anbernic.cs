namespace Vault.Core;

/// <summary>
/// The Anbernic (Knulli) as the Mac sees it: its "share" folder mounted in Finder (/Volumes/share is Knulli's
/// /userdata). The Mac app can find a game's save there and keep the Mac's vault and the handheld's vault in step.
/// </summary>
public static class Anbernic
{
    /// <summary>Knulli's /userdata mounted on this Mac, or null. It has roms/ and saves/ (and system/) at the top.</summary>
    public static string? Mounted(string volumes = "/Volumes")
    {
        if (!Directory.Exists(volumes))
            return null;
        string[] dirs;
        try { dirs = Directory.GetDirectories(volumes); } catch (Exception) { return null; }
        foreach (var d in dirs.OrderBy(x => Path.GetFileName(x) == "share" ? 0 : 1))
            if (Directory.Exists(Path.Combine(d, "roms")) && Directory.Exists(Path.Combine(d, "saves")) && Directory.Exists(Path.Combine(d, "system")))
                return d;
        return null;
    }

    /// <summary>The handheld's vault folder: /userdata/Boxkeeper, or /userdata/PokemonVault on builds before 0.16.</summary>
    public static string VaultRoot(string share) =>
        Directory.Exists(Path.Combine(share, "Boxkeeper")) || !Directory.Exists(Path.Combine(share, "PokemonVault"))
            ? Path.Combine(share, "Boxkeeper") : Path.Combine(share, "PokemonVault");

    private static readonly string[] SaveDirs = ["saves/gba", "saves/nds", "roms/gba", "roms/nds", "roms/ports/pokedaisy/saves", "saves"];
    private static readonly string[] SaveExts = [".srm", ".sav", ".dsv", ".gba.sav", ".nds.sav"];

    /// <summary>
    /// The handheld's copies of a game's save, best first: same name (ignoring the extension and case) in the
    /// RetroArch, DraStic, PokeDaisy and next-to-the-ROM folders.
    /// </summary>
    public static IReadOnlyList<string> FindSave(string share, string saveOrRomName)
    {
        var stem = Stem(saveOrRomName);
        var found = new List<string>();
        foreach (var dir in SaveDirs.Select(d => Path.Combine(share, d)).Where(Directory.Exists))
        {
            string[] files;
            try { files = Directory.GetFiles(dir); } catch (Exception) { continue; }
            found.AddRange(files.Where(f => SaveExts.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase))
                                            && Stem(f).Equals(stem, StringComparison.OrdinalIgnoreCase)));
        }
        return found.Distinct().OrderByDescending(File.GetLastWriteTimeUtc).ToList();
    }

    private static string Stem(string path)
    {
        var n = Path.GetFileName(path);
        foreach (var e in new[] { ".gba.sav", ".nds.sav", ".srm", ".sav", ".dsv", ".gba", ".nds" })
            if (n.EndsWith(e, StringComparison.OrdinalIgnoreCase))
                return n[..^e.Length];
        return Path.GetFileNameWithoutExtension(n);
    }
}

/// <summary>What a vault sync did.</summary>
public sealed record VaultSyncResult(int ToHere, int ToThere)
{
    public string Message => (ToHere, ToThere) switch
    {
        (0, 0) => "Both vaults already have the same Pokémon.",
        _ => $"{Plural(ToHere)} copied to this vault, {Plural(ToThere)} copied to the other one.",
    };

    private static string Plural(int n) => n == 1 ? "1 Pokémon" : $"{n} Pokémon";
}

public static class VaultSync
{
    /// <summary>
    /// Makes two vaults hold the same Pokémon: each one missing from the other is copied over (same Pokémon = same
    /// PID, trainer and species). Nothing is removed or changed; vault.json is snapshotted first as with every add.
    /// </summary>
    public static VaultSyncResult Merge(VaultStore here, VaultStore there)
    {
        var a = here.Occupied().Select(x => here.Get(x.Uid)).ToList();
        var b = there.Occupied().Select(x => there.Get(x.Uid)).ToList();
        static (uint, ushort, ushort, ushort, int) Key(MonRecord m) => (m.Pid, m.Tid, m.Sid, m.Species, m.NativeSpecies);
        var inA = a.Select(Key).ToHashSet();
        var inB = b.Select(Key).ToHashSet();
        int toHere = 0, toThere = 0;
        foreach (var m in b.Where(m => !inA.Contains(Key(m))))
        {
            here.Add(m, allowSame: true);
            toHere++;
        }
        foreach (var m in a.Where(m => !inB.Contains(Key(m))))
        {
            there.Add(m, allowSame: true);
            toThere++;
        }
        return new VaultSyncResult(toHere, toThere);
    }
}
