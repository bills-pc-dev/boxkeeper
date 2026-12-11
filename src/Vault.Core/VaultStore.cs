using System.Text.Json;
using System.Text.Json.Serialization;
using PKHeX.Core;

namespace Vault.Core;

/// <summary>
/// The vault: a plain folder any tool can read.
/// <code>
/// vault.json          box names and which mon sits in each slot (by uid)
/// mons/&lt;uid&gt;.json     the neutral record, including the game's own bytes
/// mons/&lt;uid&gt;.pk3      a standard PKHeX file when the mon fits retail Gen 3
/// backups/            save backups and vault.json snapshots
/// log.txt             one line per change
/// </code>
/// </summary>
public sealed class VaultStore
{
    public const int FormatVersion = 1, SlotsPerBox = 30;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Root { get; }
    public VaultIndex Index { get; private set; }
    public BackupStore Backups { get; }

    private string IndexPath => Path.Combine(Root, "vault.json");
    private string MonDir => Path.Combine(Root, "mons");
    private bool _snapshotted;

    private VaultStore(string root, VaultIndex index)
    {
        Root = root;
        Index = index;
        Backups = new BackupStore(root);
    }

    public static string DefaultRoot =>
        (Environment.GetEnvironmentVariable("BOXKEEPER") ?? Environment.GetEnvironmentVariable("POKEVAULT")) is { Length: > 0 } env
            ? env
            : ChosenRoot() ?? LocalRoot;

    /// <summary>Where the vault lives when no other folder was chosen: ~/Boxkeeper on this computer.</summary>
    public static string LocalRoot =>
        Renamed(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "PokemonVault"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Boxkeeper"));

    /// <summary>The small file (outside any vault) that remembers a vault folder picked on this computer.</summary>
    public static string LocationFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Boxkeeper", "vault-folder.txt");

    /// <summary>The vault folder picked on this computer (e.g. one in iCloud Drive), or null for the local one.</summary>
    public static string? ChosenRoot()
    {
        try
        {
            return File.Exists(LocationFile) && File.ReadAllText(LocationFile).Trim() is { Length: > 0 } p ? p : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Remembers <paramref name="root"/> as this computer's vault folder (null = back to the local one).</summary>
    public static void ChooseRoot(string? root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LocationFile)!);
        if (root == null)
            File.Delete(LocationFile);
        else
            File.WriteAllText(LocationFile, root);
    }

    /// <summary>
    /// Moves to another vault folder: every Pokémon this vault has that the other lacks is copied in (and the other way
    /// round, via <see cref="VaultSync.Merge"/>), so nothing is lost whichever way round you switch. The old folder is kept.
    /// </summary>
    public static VaultSyncResult MoveTo(VaultStore from, string root)
    {
        var to = Open(root);
        foreach (var f in new[] { "games.json" })
            if (File.Exists(Path.Combine(from.Root, f)) && !File.Exists(Path.Combine(root, f)))
                File.Copy(Path.Combine(from.Root, f), Path.Combine(root, f));
        var r = VaultSync.Merge(from, to);
        ChooseRoot(Path.GetFullPath(root) == Path.GetFullPath(LocalRoot) ? null : root);
        return r;
    }

    /// <summary>
    /// Before 0.16 the vault folder was called PokemonVault: moves it to its new name once (same disk, so nothing is
    /// copied) and returns the new path. Leaves both alone if the new one already exists or the move fails.
    /// </summary>
    public static string Renamed(string oldPath, string newPath)
    {
        try
        {
            if (Directory.Exists(oldPath) && !Directory.Exists(newPath) && !File.Exists(newPath))
                Directory.Move(oldPath, newPath);
        }
        catch (Exception)
        {
            return Directory.Exists(newPath) ? newPath : oldPath;
        }
        return Directory.Exists(newPath) || !Directory.Exists(oldPath) ? newPath : oldPath;
    }

    /// <summary>Opens a vault folder, creating an empty one (8 boxes) if it isn't there.</summary>
    public static VaultStore Open(string root)
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, "mons"));
        var path = Path.Combine(root, "vault.json");
        VaultIndex index;
        if (File.Exists(path))
        {
            index = JsonSerializer.Deserialize<VaultIndex>(File.ReadAllText(path), Json)
                    ?? throw new InvalidDataException("vault.json is empty.");
            if (index.Version > FormatVersion)
                throw new InvalidDataException($"vault.json is format {index.Version}; this build reads up to {FormatVersion}.");
        }
        else
        {
            index = new VaultIndex();
            for (int i = 0; i < 8; i++)
                index.Boxes.Add(VaultBox.Empty($"VAULT {i + 1}"));
        }
        var v = new VaultStore(root, index);
        if (!File.Exists(path) || v.Adopt() > 0)
            v.SaveIndex();
        v._indexStamp = v.IndexStamp();
        return v;
    }

    public MonRecord Get(string uid) =>
        JsonSerializer.Deserialize<MonRecord>(File.ReadAllText(Path.Combine(MonDir, uid + ".json")), Json)!;

    public IEnumerable<(int Box, int Slot, string Uid)> Occupied()
    {
        for (int b = 0; b < Index.Boxes.Count; b++)
            for (int s = 0; s < Index.Boxes[b].Slots.Length; s++)
                if (Index.Boxes[b].Slots[s] is { } uid)
                    yield return (b, s, uid);
    }

    /// <summary>A vault mon that looks like the same Pokémon (same PID, trainer and species).</summary>
    public string? FindSame(MonRecord m)
    {
        foreach (var (_, _, uid) in Occupied())
        {
            var o = Get(uid);
            if (o.Pid == m.Pid && o.Tid == m.Tid && o.Sid == m.Sid && o.Species == m.Species && o.NativeSpecies == m.NativeSpecies)
                return uid;
        }
        return null;
    }

    /// <summary>
    /// Copies a mon into the first free vault slot (the save is not changed).
    /// Refuses a mon already in the vault unless <paramref name="allowSame"/>.
    /// </summary>
    public (int Box, int Slot, string Uid) Add(MonRecord mon, bool allowSame = false)
    {
        Refresh();
        if (!allowSame && FindSame(mon) is { } existing)
            throw new InvalidOperationException($"That Pokémon is already in the vault ({existing}).");
        Snapshot();
        Unrelease(mon);
        var (box, slot) = FirstFree();
        var copy = JsonSerializer.Deserialize<MonRecord>(JsonSerializer.Serialize(mon, Json), Json)!;
        copy.Uid = Guid.NewGuid().ToString("N");
        AtomicFile.WriteAllText(Path.Combine(MonDir, copy.Uid + ".json"), JsonSerializer.Serialize(copy, Json));
        if (RetailPk3(copy) is { } pk3)
            AtomicFile.WriteAllBytes(Path.Combine(MonDir, copy.Uid + ".pk3"), pk3);
        Index.Boxes[box].Slots[slot] = copy.Uid;
        SaveIndex();
        Log($"add {copy.Uid} {copy.SpeciesName} Lv{copy.Level} from {GameId.Name(copy.Origin)} -> {Index.Boxes[box].Name} slot {slot + 1}");
        return (box, slot, copy.Uid);
    }

    /// <summary>
    /// Takes a mon out of the vault. Its files move to released/ (not deleted), and the index is backed up first,
    /// so a mistake can be put right by hand.
    /// </summary>
    public MonRecord Remove(int box, int slot)
    {
        var uid = Index.Boxes[box].Slots[slot] ?? throw new InvalidOperationException("That vault slot is empty.");
        // Another Mac sharing the folder may have moved things since: find the same Pokémon again.
        if (Refresh())
            (box, slot) = Occupied().Where(o => o.Uid == uid).Select(o => (o.Box, o.Slot)).FirstOrDefault((-1, -1));
        if (box < 0)
            throw new InvalidOperationException("That Pokémon was already taken out of the vault (on another device).");
        var mon = Get(uid);
        Snapshot();
        var released = Path.Combine(Root, "released");
        Directory.CreateDirectory(released);
        foreach (var ext in new[] { ".json", ".pk3" })
        {
            var from = Path.Combine(MonDir, uid + ext);
            if (File.Exists(from))
            {
                var to = Path.Combine(released, uid + ext);
                File.Move(from, to, overwrite: true);
                File.SetLastWriteTimeUtc(to, DateTime.UtcNow); // when it was removed, for syncing
            }
        }
        Index.Boxes[box].Slots[slot] = null;
        SaveIndex();
        Log($"remove {uid} {mon.SpeciesName} Lv{mon.Level} from box {box + 1} slot {slot + 1} (files kept in released/)");
        return mon;
    }

    /// <summary>
    /// Sorts the vault's Pokémon (one box, or all of them across every box), packing them from the first slot.
    /// Only the order changes: the layout is backed up first and no Pokémon file is touched.
    /// </summary>
    public void Sort(VaultSort by, int? box = null)
    {
        Refresh();
        var boxes = box is { } b ? new[] { b } : Enumerable.Range(0, Index.Boxes.Count).ToArray();
        var mons = boxes.SelectMany(i => Index.Boxes[i].Slots).OfType<string>().Select(uid => (Uid: uid, Mon: Get(uid))).ToList();
        IOrderedEnumerable<(string Uid, MonRecord Mon)> sorted = by switch
        {
            VaultSort.Name => mons.OrderBy(m => m.Mon.SpeciesName, StringComparer.OrdinalIgnoreCase),
            VaultSort.Level => mons.OrderByDescending(m => m.Mon.Level),
            VaultSort.Game => mons.OrderBy(m => m.Mon.Origin, StringComparer.OrdinalIgnoreCase),
            _ => mons.OrderBy(m => m.Mon.Species == 0 ? int.MaxValue : m.Mon.Species),
        };
        var order = sorted.ThenBy(m => m.Mon.Species).ThenByDescending(m => m.Mon.Level).ThenBy(m => m.Uid, StringComparer.Ordinal)
            .Select(m => m.Uid).ToList();
        Snapshot();
        int at = 0;
        foreach (var i in boxes)
            for (int s = 0; s < Index.Boxes[i].Slots.Length; s++)
                Index.Boxes[i].Slots[s] = at < order.Count ? order[at++] : null;
        SaveIndex();
        Log($"sort {(box is { } one ? $"box {one + 1}" : "all boxes")} by {by.ToString().ToLowerInvariant()} ({order.Count} Pokémon)");
    }

    /// <summary>Copying a removed Pokémon in again brings it back: its released/ files go, so syncing won't remove it.</summary>
    private void Unrelease(MonRecord m)
    {
        var dir = Path.Combine(Root, "released");
        if (!Directory.Exists(dir))
            return;
        foreach (var f in Directory.GetFiles(dir, "*.json"))
        {
            try
            {
                var o = JsonSerializer.Deserialize<MonRecord>(File.ReadAllText(f), Json)!;
                if (o.Pid == m.Pid && o.Tid == m.Tid && o.Sid == m.Sid && o.Species == m.Species && o.NativeSpecies == m.NativeSpecies)
                {
                    var keep = Path.Combine(Backups.Root, "released");
                    Directory.CreateDirectory(keep);
                    foreach (var ext in new[] { ".json", ".pk3" })
                        if (File.Exists(Path.ChangeExtension(f, ext)))
                            File.Move(Path.ChangeExtension(f, ext), Path.Combine(keep, Path.GetFileNameWithoutExtension(f) + ext), true);
                }
            }
            catch (Exception) { }
        }
    }

    /// <summary>When a vault Pokémon was put in (its file's time).</summary>
    public DateTime AddedAt(string uid) => File.GetLastWriteTimeUtc(Path.Combine(MonDir, uid + ".json"));

    /// <summary>Pokémon taken out of the vault (their files in released/), with when.</summary>
    public IEnumerable<(MonRecord Mon, DateTime When)> Released()
    {
        var dir = Path.Combine(Root, "released");
        if (!Directory.Exists(dir))
            yield break;
        foreach (var f in Directory.GetFiles(dir, "*.json"))
        {
            MonRecord? m = null;
            try { m = JsonSerializer.Deserialize<MonRecord>(File.ReadAllText(f), Json); } catch (Exception) { }
            if (m != null)
                yield return (m, File.GetLastWriteTimeUtc(f));
        }
    }

    private (int, int) FirstFree()
    {
        for (int b = 0; b < Index.Boxes.Count; b++)
        {
            int s = Array.IndexOf(Index.Boxes[b].Slots, null);
            if (s >= 0)
                return (b, s);
        }
        Index.Boxes.Add(VaultBox.Empty($"VAULT {Index.Boxes.Count + 1}"));
        return (Index.Boxes.Count - 1, 0);
    }

    /// <summary>
    /// The decrypted 80-byte .pk3 PKHeX opens, when the mon is a plain Gen 3 struct
    /// with retail species, moves and item; null otherwise (only the .json is kept).
    /// Heart &amp; Soul 3DS mons never qualify: their misc substruct is laid out differently, so
    /// PKHeX would read their IVs as the egg flag.
    /// </summary>
    public static byte[]? RetailPk3(MonRecord m)
    {
        if (m.Format != "pk3" || m.Origin == GameId.HnS3ds || m.Species is 0 or > 386 || m.Moves.Any(x => x.Native != x.Move || x.Move > 354))
            return null;
        if (m.NativeSpecies != SpeciesConverter.GetInternal3(m.Species))
            return null;
        if (m.NativeHeldItem != 0 && ItemConverter.GetItemFuture3((ushort)m.NativeHeldItem) != m.HeldItem)
            return null;
        var raw = Convert.FromBase64String(m.RawBase64);
        var pk = new PK3(raw[..Gen3Mon.Stored3]);
        var outBytes = new byte[Gen3Mon.Stored3];
        pk.WriteDecryptedDataStored(outBytes);
        return outBytes;
    }

    private void Snapshot()
    {
        if (_snapshotted || !File.Exists(IndexPath))
            return;
        var dir = Path.Combine(Backups.Root, "vault");
        Directory.CreateDirectory(dir);
        File.Copy(IndexPath, Path.Combine(dir, $"vault-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json"), overwrite: true);
        foreach (var old in Directory.GetFiles(dir, "vault-*.json").OrderByDescending(f => f, StringComparer.Ordinal).Skip(50))
            File.Delete(old);
        _snapshotted = true;
    }

    private void SaveIndex()
    {
        AtomicFile.WriteAllText(IndexPath, JsonSerializer.Serialize(Index, Json));
        _indexStamp = IndexStamp();
    }

    private (DateTime, long) _indexStamp;
    private (DateTime, long) IndexStamp()
    {
        var f = new FileInfo(IndexPath);
        return f.Exists ? (f.LastWriteTimeUtc, f.Length) : default;
    }

    /// <summary>
    /// Re-reads vault.json if something else wrote it since (another Mac sharing the folder through iCloud or
    /// Dropbox, or a sync), so a change here never writes over theirs. Pokémon whose files are in the vault but
    /// that no box lists (two devices wrote vault.json at once, or a cloud conflict) are put back into free slots.
    /// Returns true when the layout changed.
    /// </summary>
    public bool Refresh()
    {
        bool changed = false;
        if (IndexStamp() != _indexStamp && File.Exists(IndexPath))
        {
            try
            {
                if (JsonSerializer.Deserialize<VaultIndex>(File.ReadAllText(IndexPath), Json) is { Version: <= FormatVersion } fresh)
                {
                    Index = fresh;
                    changed = true;
                }
            }
            catch (Exception e) when (e is IOException or JsonException)
            {
                // Half-written by a cloud client: keep what we have; the next refresh picks it up.
            }
            _indexStamp = IndexStamp();
        }
        if (Adopt() > 0)
        {
            SaveIndex();
            changed = true;
        }
        return changed;
    }

    /// <summary>Puts Pokémon whose files are in mons/ but in no box into the first free slots. Returns how many.</summary>
    private int Adopt()
    {
        if (!Directory.Exists(MonDir))
            return 0;
        var listed = Occupied().Select(o => o.Uid).ToHashSet(StringComparer.Ordinal);
        int n = 0;
        foreach (var f in Directory.GetFiles(MonDir, "*.json").OrderBy(File.GetLastWriteTimeUtc))
        {
            var uid = Path.GetFileNameWithoutExtension(f);
            if (uid.Length != 32 || listed.Contains(uid))
                continue;
            var (b, sl) = FirstFree();
            Index.Boxes[b].Slots[sl] = uid;
            n++;
        }
        if (n > 0)
            Log($"found {n} Pokémon in mons/ that no box listed (another device wrote the layout at the same time); put back into free slots");
        return n;
    }

    private void Log(string line) =>
        File.AppendAllText(Path.Combine(Root, "log.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
}

public enum VaultSort { Number, Name, Level, Game }

public sealed class VaultIndex
{
    public int Version { get; set; } = VaultStore.FormatVersion;
    public List<VaultBox> Boxes { get; set; } = new();
}

public sealed class VaultBox
{
    public string Name { get; set; } = "";
    public string?[] Slots { get; set; } = new string?[VaultStore.SlotsPerBox];

    public static VaultBox Empty(string name) => new() { Name = name };
}
