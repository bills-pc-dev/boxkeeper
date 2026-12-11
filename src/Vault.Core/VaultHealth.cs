using System.IO.Compression;
using System.Text.Json;

namespace Vault.Core;

/// <summary>What a vault check found: counts, the newest whole-vault backup and anything wrong.</summary>
public sealed class VaultReport
{
    public int Pokemon { get; init; }
    public int Boxes { get; init; }
    public int Released { get; init; }
    public DateTime? LastArchive { get; init; }
    public List<string> Problems { get; } = new();
    public bool Healthy => Problems.Count == 0;

    public string Summary => Healthy
        ? $"All {Pokemon} Pokémon checked: every file reads and matches its checksum."
        : $"{Problems.Count} problem{(Problems.Count == 1 ? "" : "s")} found in {Pokemon} Pokémon.";
}

/// <summary>One line of the vault's history (log.txt): when, and what happened, in words.</summary>
public sealed record VaultEvent(DateTime When, string What);

/// <summary>
/// Keeping a vault safe: a check that every Pokémon's file is there, reads and passes its checksum; whole-vault
/// backups (a zip of the layout, every Pokémon and the history, kept in backups/vault-archives/, the newest
/// <see cref="KeepArchives"/>), made by itself once a day when the app starts; restoring one (after backing up the
/// vault as it is now, so a restore can be undone too); and the history of every change, read from log.txt.
/// </summary>
public static class VaultHealth
{
    public const int KeepArchives = 14;

    public static string ArchiveDir(VaultStore v) => Path.Combine(v.Backups.Root, "vault-archives");

    public static VaultReport Check(VaultStore v)
    {
        v.Refresh();
        var archives = Archives(v);
        var seen = new HashSet<string>();
        int count = 0;
        var problems = new List<string>();
        foreach (var (box, slot, uid) in v.Occupied())
        {
            string where = $"{v.Index.Boxes[box].Name} slot {slot + 1}";
            if (!seen.Add(uid))
            {
                problems.Add($"{where}: the same Pokémon is listed twice.");
                continue;
            }
            count++;
            MonRecord m;
            try { m = v.Get(uid); }
            catch (FileNotFoundException) { problems.Add($"{where}: its file is missing (mons/{uid}.json)."); continue; }
            catch (Exception e) { problems.Add($"{where}: its file can't be read ({e.Message})."); continue; }
            if (!m.ChecksumOk)
                problems.Add($"{where}: {m.SpeciesName}'s data failed its checksum.");
            else if (m.RawBase64.Length > 0)
            {
                try { Convert.FromBase64String(m.RawBase64); }
                catch (FormatException) { problems.Add($"{where}: {m.SpeciesName}'s game data is damaged."); }
            }
        }
        var released = Path.Combine(v.Root, "released");
        var report = new VaultReport
        {
            Pokemon = count,
            Boxes = v.Index.Boxes.Count,
            Released = Directory.Exists(released) ? Directory.GetFiles(released, "*.json").Length : 0,
            LastArchive = archives.Count > 0 ? File.GetLastWriteTime(archives[0]) : null,
        };
        report.Problems.AddRange(problems);
        return report;
    }

    /// <summary>Whole-vault backups, newest first.</summary>
    public static IReadOnlyList<string> Archives(VaultStore v) =>
        Directory.Exists(ArchiveDir(v))
            ? Directory.GetFiles(ArchiveDir(v), "vault-*.zip").OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal).ToList()
            : [];

    /// <summary>Zips the vault (layout, Pokémon, released Pokémon, history, settings) and returns the file.</summary>
    public static string Archive(VaultStore v, DateTime? now = null)
    {
        var dir = ArchiveDir(v);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"vault-{(now ?? DateTime.Now):yyyyMMdd-HHmmss}.zip");
        for (int n = 2; File.Exists(path); n++)
            path = Path.Combine(dir, $"vault-{(now ?? DateTime.Now):yyyyMMdd-HHmmss}-{n}.zip");
        var tmp = path + ".tmp";
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            foreach (var f in new[] { "vault.json", "log.txt", "games.json" })
                if (File.Exists(Path.Combine(v.Root, f)))
                    zip.CreateEntryFromFile(Path.Combine(v.Root, f), f);
            foreach (var sub in new[] { "mons", "released" })
                if (Directory.Exists(Path.Combine(v.Root, sub)))
                    foreach (var f in Directory.GetFiles(Path.Combine(v.Root, sub)))
                        zip.CreateEntryFromFile(f, sub + "/" + Path.GetFileName(f));
        }
        // A backup that doesn't open again is no backup.
        using (var check = ZipFile.OpenRead(tmp))
            if (check.Entries.All(e => e.FullName != "vault.json") && File.Exists(Path.Combine(v.Root, "vault.json")))
                throw new IOException("The vault backup didn't read back; nothing was kept.");
        File.Move(tmp, path);
        foreach (var old in Archives(v).Skip(KeepArchives))
            File.Delete(old);
        AppendLog(v.Root, $"backup of the whole vault: {Path.GetFileName(path)}");
        return path;
    }

    /// <summary>Makes the day's backup if the newest is more than a day old (and the vault isn't empty). Never throws.</summary>
    public static string? AutoArchive(VaultStore v, DateTime? now = null)
    {
        try
        {
            var latest = Archives(v).FirstOrDefault();
            if (!v.Occupied().Any() || latest != null && (now ?? DateTime.Now) - File.GetLastWriteTime(latest) < TimeSpan.FromDays(1))
                return null;
            return Archive(v, now);
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// Puts the vault back as it was in <paramref name="archive"/>. The vault as it is now is backed up first, and
    /// Pokémon that are in the vault now but not in the backup move to released/, so nothing is ever deleted.
    /// </summary>
    public static VaultStore Restore(VaultStore v, string archive)
    {
        var undo = Archive(v);
        using var zip = ZipFile.OpenRead(archive);
        if (zip.GetEntry("vault.json") is not { } indexEntry)
            throw new InvalidDataException("That file isn't a Boxkeeper vault backup (no vault.json in it).");
        using (var s = indexEntry.Open())
            if (JsonSerializer.Deserialize<VaultIndex>(s) is not { Version: <= VaultStore.FormatVersion })
                throw new InvalidDataException("That vault backup is from a newer Boxkeeper; update first.");

        var keep = zip.Entries.Where(e => e.FullName.StartsWith("mons/")).Select(e => Path.GetFileName(e.FullName)).ToHashSet();
        var mons = Path.Combine(v.Root, "mons");
        var released = Path.Combine(v.Root, "released");
        Directory.CreateDirectory(released);
        foreach (var f in Directory.GetFiles(mons))
            if (!keep.Contains(Path.GetFileName(f)))
                File.Move(f, Path.Combine(released, Path.GetFileName(f)), overwrite: true);
        foreach (var e in zip.Entries)
        {
            if (e.FullName.EndsWith('/') || e.FullName == "log.txt")
                continue;
            var dest = Path.GetFullPath(Path.Combine(v.Root, e.FullName));
            if (!dest.StartsWith(Path.GetFullPath(v.Root) + Path.DirectorySeparatorChar))
                continue;   // never write outside the vault, whatever the zip says
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            var tmp = dest + ".tmp";
            e.ExtractToFile(tmp, overwrite: true);
            File.Move(tmp, dest, overwrite: true);
        }
        AppendLog(v.Root, $"restored the vault from {Path.GetFileName(archive)} (the vault before that: {Path.GetFileName(undo)})");
        return VaultStore.Open(v.Root);
    }

    /// <summary>The vault's history, newest first (adds, removals, sorts, puts into saves, backups, restores).</summary>
    public static IReadOnlyList<VaultEvent> History(VaultStore v, int max = 500)
    {
        var path = Path.Combine(v.Root, "log.txt");
        if (!File.Exists(path))
            return [];
        var list = new List<VaultEvent>();
        foreach (var line in File.ReadLines(path).Reverse())
        {
            if (line.Length > 20 && DateTime.TryParseExact(line[..19], "yyyy-MM-dd HH:mm:ss", null,
                    System.Globalization.DateTimeStyles.None, out var when))
                list.Add(new VaultEvent(when, Plain(line[20..])));
            if (list.Count >= max)
                break;
        }
        return list;
    }

    /// <summary>A log line in words a player reads (the file keeps ids, so it can be traced by hand).</summary>
    private static string Plain(string s)
    {
        var words = s.Split(' ');
        // "add <uid> Pikachu Lv5 from fr -> box 1 slot 2" / "remove <uid> ..." / "put <uid> ...": drop the uid.
        if (words.Length > 2 && words[0] is "add" or "remove" or "put" && words[1].Length == 32)
            s = words[0] switch { "add" => "Added", "remove" => "Removed", _ => "Put" } + " " + string.Join(' ', words[2..]);
        s = s.Replace("->", "→").Replace(" (files kept in released/)", "");
        // Lines from before 1.2 name the game by its id ("from fr → box 1 slot 2").
        s = System.Text.RegularExpressions.Regex.Replace(s, @" from ([a-z0-9]{1,3}) → ", m => $" from {GameId.Name(m.Groups[1].Value)} → ");
        return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;
    }

    internal static void AppendLog(string vaultRoot, string line)
    {
        try
        {
            File.AppendAllText(Path.Combine(vaultRoot, "log.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch (Exception) { }
    }
}
