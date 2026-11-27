namespace Vault.Core;

/// <summary>
/// Save backups, Checkpoint-style: a full copy of a save before anything writes
/// to it, kept as backups/&lt;game&gt;/&lt;name&gt;-&lt;time&gt;.sav (newest <see cref="Keep"/> per save).
/// Restoring backs up the current file first, so a restore can be undone too.
/// </summary>
public sealed class BackupStore(string root)
{
    public int Keep { get; init; } = 20;
    public string Root { get; } = Path.Combine(root, "backups");

    public string Backup(string savePath, string game, DateTime? now = null)
    {
        var dir = Path.Combine(Root, Safe(game));
        Directory.CreateDirectory(dir);
        var stem = Path.GetFileNameWithoutExtension(savePath);
        var stamp = (now ?? DateTime.Now).ToString("yyyyMMdd-HHmmss");
        var dest = Path.Combine(dir, $"{stem}-{stamp}{Path.GetExtension(savePath)}");
        for (int n = 2; File.Exists(dest); n++)
            dest = Path.Combine(dir, $"{stem}-{stamp}-{n}{Path.GetExtension(savePath)}");
        var tmp = dest + ".tmp";
        File.Copy(savePath, tmp);
        if (!File.ReadAllBytes(tmp).AsSpan().SequenceEqual(File.ReadAllBytes(savePath)))
        {
            File.Delete(tmp);
            throw new IOException($"Backup of {savePath} didn't read back the same; nothing was changed.");
        }
        File.Move(tmp, dest);
        Prune(dir, stem, dest);
        return dest;
    }

    public IReadOnlyList<string> List(string game, string? stem = null)
    {
        var dir = Path.Combine(Root, Safe(game));
        if (!Directory.Exists(dir))
            return [];
        return Directory.GetFiles(dir)
            .Where(f => !f.EndsWith(".tmp", StringComparison.Ordinal) && (stem == null || Path.GetFileName(f).StartsWith(stem + "-", StringComparison.Ordinal)))
            .OrderByDescending(f => f, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Puts a backup back over <paramref name="savePath"/>, backing the current file up first.</summary>
    public string Restore(string backupPath, string savePath, string game)
    {
        string kept = File.Exists(savePath) ? Backup(savePath, game) : "";
        AtomicFile.WriteAllBytes(savePath, File.ReadAllBytes(backupPath));
        return kept;
    }

    /// <summary>Drops the oldest copies past <see cref="Keep"/>; never the one just made.</summary>
    private void Prune(string dir, string stem, string justMade)
    {
        foreach (var old in List(Path.GetFileName(dir), stem).Where(f => f != justMade).Skip(Keep - 1))
            File.Delete(old);
    }

    private static string Safe(string s) => string.Concat(s.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
}

/// <summary>Write to a temporary file in the same folder, then rename over the target.</summary>
public static class AtomicFile
{
    public static void WriteAllBytes(string path, byte[] data)
    {
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(data);
            fs.Flush(true);
        }
        File.Move(tmp, path, overwrite: true);
    }

    public static void WriteAllText(string path, string text) =>
        WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(text));
}
