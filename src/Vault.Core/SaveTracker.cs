using System.Text.Json.Serialization;

namespace Vault.Core;

/// <summary>One place a game's save lives: this Mac, a 3DS over ftpd, or a file on an SD card / mounted share (Pocket, EverDrive, Anbernic).</summary>
public sealed class SavePlace
{
    public string Name { get; set; } = "";
    /// <summary>"mac" (a file here), "3ds" (ftpd), "card" (a file on a card or a mounted share).</summary>
    public string Kind { get; set; } = "card";
    public string? Host { get; set; }
    public int Port { get; set; } = 5000;
    public string Path { get; set; } = "";
    /// <summary>Sha of the copy here after the last Continue on…, so "played since" can be told.</summary>
    public string? LastSha { get; set; }

    /// <summary>
    /// True for a save written by one of our 3DS ports (on a 3DS, or a copy named like one). Those look like GBA saves
    /// but their insides are laid out differently, so the real GBA game can't use them, and the other way round.
    /// </summary>
    [JsonIgnore]
    public bool IsPortSave => Kind == "3ds" || PortFiles.Contains(System.IO.Path.GetFileName(Path.Trim()).ToLowerInvariant());

    public static readonly string[] PortFiles = ["firered3ds.sav", "hns3ds.sav", "swsh3ds.sav", "unbound3ds.sav"];

    [JsonIgnore]
    public string Describe => Kind == "3ds" ? $"{Host}:{Port}{Path}" : Path;

    public IDevice Device() => Kind == "3ds"
        ? new FtpDevice((Host ?? "").Trim(), Port, Path.Trim()) { TimeoutMs = 5000 }
        : new CardDevice(Path.Trim());
}

/// <summary>What a save copy says about itself: more trustworthy than file dates, which change when files are copied.</summary>
public sealed record SaveFacts(string Trainer, ushort Tid, int PlayMinutes, string PlayTime, int Mons, int Species, bool ChecksumsOk);

public enum CopyState { Newest, SameAsNewest, Older, BothPlayed, OtherTrainer, OtherFormat, Unreadable, Unreachable }

/// <summary>A copy of a game's save at one place, read just now.</summary>
public sealed record SaveCopy(SavePlace Place, byte[]? Bytes, SaveFacts? Facts, string? Error)
{
    public string? Sha => Bytes == null ? null : DeviceSync.Sha(Bytes);
    public CopyState State { get; init; }
    public string Note { get; init; } = "";
    /// <summary>A 3DS port save where a GBA one is expected, or the other way round.</summary>
    public bool OtherFormat { get; init; }
}

public static class SaveTracker
{
    /// <summary>Reads the trainer, play time and Pokémon from a save as <paramref name="game"/> (null when it isn't one).</summary>
    public static SaveFacts? Facts(byte[] bytes, string? game, PortTable? table)
    {
        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vault-track-{Guid.NewGuid():N}.sav");
        try
        {
            if (game != null && Family(game) is { } want && Family(bytes) != want)
                return null;
            File.WriteAllBytes(tmp, bytes);
            var s = SaveOpener.Open(tmp, game, table);
            var mons = s.AllMons.Where(m => !m.IsEgg).ToList();
            return new SaveFacts(s.Trainer, s.Tid, Minutes(s.PlayTime), s.PlayTime, mons.Count, mons.Select(m => m.Species).Distinct().Count(), s.ChecksumsOk);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    /// <summary>
    /// The save's file format, from its bytes: copies can only stand in for each other within one family
    /// (FireRed 3DS and an emulator's FireRed can; Heart &amp; Soul 3DS and Heart &amp; Soul 2.x on GBA can't).
    /// </summary>
    public static string? Family(byte[] bytes)
    {
        var flash = CartSave.Normalize(bytes)?.Flash ?? bytes;
        if (Hns3dsSaveReader.Looks(flash))
            return "hns3ds";
        if (CfruSaveReader.Looks(flash))
            return "cfru";
        if (PKHeX.Core.SaveUtil.TryGetSaveFile(flash, out var sav) && sav is PKHeX.Core.SAV3 s3)
            return s3 is PKHeX.Core.SAV3FRLG ? "gen3-frlg" : "gen3-rse";
        return null;
    }

    /// <summary>The family a game id's saves are in (null: any).</summary>
    public static string? Family(string game) => game switch
    {
        GameId.HnS3ds => "hns3ds",
        GameId.Cfru or GameId.Unbound3ds => "cfru",
        GameId.FireRed3ds or GameId.SwSh3ds or "fr" or "lg" => "gen3-frlg",
        "e" or "r" or "s" or "emerald-expansion" => "gen3-rse",
        _ => null,
    };

    public static int Minutes(string playTime) =>
        playTime.Split(':') is [var h, var m] && int.TryParse(h, out var hh) && int.TryParse(m, out var mm) ? hh * 60 + mm : -1;

    /// <summary>Reads every place (unreachable ones say so) and works out which copy is newest.</summary>
    public static IReadOnlyList<SaveCopy> Scan(IEnumerable<SavePlace> places, string? game, PortTable? table)
    {
        bool portGame = game is GameId.FireRed3ds or GameId.HnS3ds or GameId.SwSh3ds or GameId.Unbound3ds;
        var copies = places.AsParallel().AsOrdered().Select(p =>
        {
            if (game != null && p.IsPortSave != portGame)
                return new SaveCopy(p, null, null, null) { OtherFormat = true };
            try
            {
                var bytes = p.Device().Read();
                return new SaveCopy(p, bytes, Facts(bytes, game, table), null);
            }
            catch (Exception e)
            {
                return new SaveCopy(p, null, null, e.Message);
            }
        }).ToList();
        return Judge(copies);
    }

    /// <summary>
    /// Newest = most play time in the save (ties: the copy that changed since its last sync). Copies with a different
    /// trainer are another playthrough. Two copies that both changed since they last matched are flagged, so neither is overwritten blindly.
    /// </summary>
    public static IReadOnlyList<SaveCopy> Judge(IReadOnlyList<SaveCopy> copies)
    {
        // The most played playthrough is the one being tracked; copies with another trainer are separate games.
        var main = copies.Where(c => c.Facts != null).MaxBy(c => c.Facts!.PlayMinutes) is { } top ? (top.Facts!.Trainer, top.Facts.Tid) : default((string, ushort)?);
        var read = copies.Where(c => c.Facts != null && (c.Facts.Trainer, c.Facts.Tid) == main).ToList();
        var newest = read.OrderByDescending(c => c.Facts!.PlayMinutes)
            .ThenByDescending(c => c.Place.LastSha != null && c.Sha != c.Place.LastSha)
            .FirstOrDefault();
        var played = read.Where(c => c.Place.LastSha != null && c.Sha != c.Place.LastSha).Select(c => c.Sha).Distinct().Count();
        return copies.Select(c =>
        {
            if (c.OtherFormat)
                return c with { State = CopyState.OtherFormat, Note = c.Place.IsPortSave
                    ? "This is a 3DS port save. The GBA game can't read those, so it can't be swapped with GBA copies. Track it under the 3DS game."
                    : "This is a GBA (emulator or cartridge) save. Our 3DS ports use a different layout inside, so it can't be swapped with 3DS copies. Track it under the GBA game, e.g. FireRed." };
            if (c.Bytes == null)
                return c with { State = CopyState.Unreachable, Note = c.Error ?? "Couldn't be read." };
            if (c.Facts == null)
                return c with { State = CopyState.Unreadable, Note = "Not a save of this game (or a different version of it), so it can't take part." };
            if (c == newest)
                return c with { State = CopyState.Newest, Note = $"Most play time ({c.Facts.PlayTime})." };
            if (c.Facts.Trainer != newest!.Facts!.Trainer || c.Facts.Tid != newest.Facts.Tid)
                return c with { State = CopyState.OtherTrainer, Note = $"A different playthrough ({c.Facts.Trainer}, ID {c.Facts.Tid:00000})." };
            if (c.Sha == newest.Sha)
                return c with { State = CopyState.SameAsNewest, Note = "Same as the newest." };
            bool bothPlayed = played > 1 && c.Place.LastSha != null && c.Sha != c.Place.LastSha
                && newest.Place.LastSha != null && newest.Sha != newest.Place.LastSha;
            if (bothPlayed || c.Facts.PlayMinutes == newest.Facts.PlayMinutes)
                return c with { State = CopyState.BothPlayed, Note = "Played separately from the newest. Continuing there would lose the progress made here (it's backed up first)." };
            int behind = newest.Facts.PlayMinutes - c.Facts.PlayMinutes;
            return c with { State = CopyState.Older, Note = $"{behind / 60}:{behind % 60:00} of play behind." };
        }).ToList();
    }

    /// <summary>
    /// Copies <paramref name="from"/> to <paramref name="to"/> so play can go on there: the save is fitted to the target's
    /// file shape (64/128 KB, emulator trailers), the target's current file is backed up first, and the copy must read back.
    /// </summary>
    public static SyncResult ContinueOn(SaveCopy from, SavePlace to, BackupStore backups, string game)
    {
        if (from.Bytes == null || from.Facts == null)
            throw new InvalidOperationException("That copy can't be read, so it can't be continued from.");
        if (from.Place.IsPortSave != to.IsPortSave)
            throw new InvalidOperationException("3DS port saves and GBA saves are laid out differently inside, so one can't replace the other.");
        var device = to.Device();
        byte[]? old = null;
        try { old = device.Read(); }
        catch (IOException) when (to.Kind != "3ds") { }

        var data = from.Bytes;
        string? backup = null;
        if (old != null)
        {
            if (DeviceSync.Sha(old) == DeviceSync.Sha(data))
            {
                to.LastSha = DeviceSync.Sha(data);
                return new SyncResult($"{to.Name} already has this save.", null, to.LastSha);
            }
            data = Fit(data, old) ?? throw new IOException($"{to.Name}'s save is a different kind of file ({old.Length:N0} bytes), so it wasn't replaced.");
            backup = DeviceSync.BackupBytes(backups, game, $"{Safe(to.Name)}.sav", old, "before-continue");
        }
        device.Write(data);
        var back = device.Read();
        if (DeviceSync.Sha(back) != DeviceSync.Sha(data))
        {
            if (old != null)
                device.Write(old);
            throw new IOException($"The copy on {to.Name} didn't read back the same, so the old one was put back.");
        }
        to.LastSha = DeviceSync.Sha(data);
        if (from.Place.LastSha == null || from.Place.LastSha != from.Sha)
            from.Place.LastSha = from.Sha;
        return new SyncResult($"{to.Name} now has the save from {from.Place.Name} ({from.Facts.PlayTime}).", backup, to.LastSha);
    }

    /// <summary>The source save in the target's shape: same size and wrapping, or null if they can't be matched.</summary>
    internal static byte[]? Fit(byte[] source, byte[] target)
    {
        if (source.Length == target.Length)
            return source;
        var s = CartSave.Normalize(source);
        var t = CartSave.Normalize(target);
        if (s == null || t == null || s.Flash.Length > t.Flash.Length && !s.Flash.AsSpan(t.Flash.Length).ToArray().All(b => b == 0xFF || b == 0))
            return null;
        var flash = new byte[t.Flash.Length];
        Array.Fill(flash, (byte)0xFF);
        s.Flash.AsSpan(0, Math.Min(s.Flash.Length, flash.Length)).CopyTo(flash);
        return t.Rebuild(flash);
    }

    private static string Safe(string name) => string.Concat(name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-'));
}
