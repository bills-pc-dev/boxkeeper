using System.IO.Compression;

namespace Vault.Core;

/// <summary>
/// A whole vault as one file ("Boxkeeper Vault.bkvault", a zip of its JSON files with their times), for devices that
/// can't keep a folder open, such as an iPhone browser. Each side merges the file into its own vault and writes the
/// merged vault back, so the file in iCloud Drive carries every device's Pokémon (and removals) to the others.
/// </summary>
public static class VaultFile
{
    public const string Name = "Boxkeeper Vault.bkvault";

    /// <summary>The vault's index, Pokémon and released (removed) Pokémon; not its save backups.</summary>
    public static byte[] Pack(VaultStore vault)
    {
        using var ms = new MemoryStream();
        var times = new SortedDictionary<string, long>(StringComparer.Ordinal);
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var f in Directory.EnumerateFiles(vault.Root, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(vault.Root, f).Replace('\\', '/');
                if (!(rel == "vault.json" || rel.StartsWith("mons/", StringComparison.Ordinal) || rel.StartsWith("released/", StringComparison.Ordinal)))
                    continue;
                var e = zip.CreateEntry(rel, CompressionLevel.Optimal);
                // Zip times are only to 2 seconds: the exact ones (which decide removals) go in times.txt.
                var t = File.GetLastWriteTimeUtc(f);
                times[rel] = t.Ticks;
                e.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var o = e.Open();
                using var i = File.OpenRead(f);
                i.CopyTo(o);
            }
            var te = zip.CreateEntry("times.txt", CompressionLevel.Optimal);
            te.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using var w = new StreamWriter(te.Open());
            foreach (var (rel, ticks) in times)
                w.WriteLine($"{ticks} {rel}");
        }
        return ms.ToArray();
    }

    /// <summary>Unpacks a vault file into an empty folder and opens it.</summary>
    public static VaultStore Unpack(byte[] data, string dir)
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
        Directory.CreateDirectory(dir);
        var root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
            var times = new Dictionary<string, long>(StringComparer.Ordinal);
            if (zip.GetEntry("times.txt") is { } te)
            {
                using var r = new StreamReader(te.Open());
                while (r.ReadLine() is { } line)
                    if (line.Split(' ', 2) is [var t, var rel] && long.TryParse(t, out var ticks))
                        times[rel] = ticks;
            }
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith('/'))
                    continue;
                var path = Path.GetFullPath(Path.Combine(dir, e.FullName));
                if (!path.StartsWith(root, StringComparison.Ordinal) || !path.EndsWith(".json", StringComparison.Ordinal))
                    continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using (var o = File.Create(path))
                using (var i = e.Open())
                    i.CopyTo(o);
                File.SetLastWriteTimeUtc(path, times.TryGetValue(e.FullName, out var tk) ? new DateTime(tk, DateTimeKind.Utc) : e.LastWriteTime.UtcDateTime);
            }
        }
        catch (InvalidDataException)
        {
            throw new InvalidDataException("That isn't a Boxkeeper vault file.");
        }
        return VaultStore.Open(dir);
    }

    /// <summary>
    /// Syncs this vault with the vault file at <paramref name="path"/> on disk: merges it in, and writes the merged vault
    /// back only if that changes the file (so cloud folders don't upload it for nothing). Returns null when nothing changed.
    /// </summary>
    public static VaultSyncResult? SyncFile(VaultStore here, string path)
    {
        var old = File.Exists(path) ? File.ReadAllBytes(path) : null;
        var (merged, r) = Sync(here, old, Path.Combine(Path.GetTempPath(), "bk-vaultfile-" + Guid.NewGuid().ToString("N")));
        bool same = old != null && old.AsSpan().SequenceEqual(merged);
        if (!same && (old != null || here.Occupied().Any()))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllBytes(path, merged);
        }
        return r.ToHere + r.ToThere + r.Removed > 0 || !same ? r : null;
    }

    /// <summary>
    /// Merges a vault file (if there is one) into this vault, then returns the merged vault packed again, to be
    /// written back over the file.
    /// </summary>
    public static (byte[] Merged, VaultSyncResult Result) Sync(VaultStore here, byte[]? file, string scratch)
    {
        VaultSyncResult r = new(0, 0);
        if (file is { Length: > 0 })
        {
            var there = Unpack(file, scratch);
            r = VaultSync.Merge(here, there);
            Directory.Delete(scratch, recursive: true);
        }
        return (Pack(here), r);
    }
}
