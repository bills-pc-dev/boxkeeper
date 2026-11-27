using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Vault.Core;

/// <summary>Where a game's save lives on a real device: a 3DS running ftpd, or a file on an SD card (EverDrive, Analogue Pocket).</summary>
public interface IDevice
{
    string Describe { get; }
    byte[] Read();
    void Write(byte[] data);
}

/// <summary>A save file on a mounted SD card (or any folder).</summary>
public sealed class CardDevice(string path) : IDevice
{
    public string Path { get; } = path;
    public string Describe => Path;
    public byte[] Read() => File.Exists(Path) ? File.ReadAllBytes(Path) : throw new IOException($"{Path} isn't there. Is the SD card in?");
    public void Write(byte[] data) => AtomicFile.WriteAllBytes(Path, data);
}

/// <summary>A save file on a 3DS running ftpd (anonymous FTP, passive mode).</summary>
public sealed class FtpDevice(string host, int port, string path) : IDevice
{
    public string Host { get; } = host;
    public int Port { get; } = port;
    public string Path { get; } = path;
    public string Describe => $"{Host}:{Port}{Path}";
    public int TimeoutMs { get; init; } = 8000;

    public byte[] Read() => Session(c => c.Retrieve(Path));

    public void Write(byte[] data) => Session(c => { c.Store(Path, data); return 0; });

    private T Session<T>(Func<FtpClient, T> work)
    {
        using var c = FtpClient.Connect(Host, Port, TimeoutMs);
        return work(c);
    }
}

/// <summary>The few FTP commands ftpd needs: login, binary mode, passive RETR/STOR.</summary>
internal sealed class FtpClient : IDisposable
{
    private readonly TcpClient _tcp;
    private readonly StreamReader _in;
    private readonly Stream _out;
    private readonly string _host;
    private readonly int _timeout;

    private FtpClient(TcpClient tcp, string host, int timeout)
    {
        _tcp = tcp;
        _host = host;
        _timeout = timeout;
        var s = tcp.GetStream();
        s.ReadTimeout = timeout;
        s.WriteTimeout = timeout;
        _in = new StreamReader(s, Encoding.UTF8);
        _out = s;
    }

    public static FtpClient Connect(string host, int port, int timeout)
    {
        var tcp = new TcpClient();
        try
        {
            if (!tcp.ConnectAsync(host, port).Wait(timeout))
                throw new IOException($"Couldn't reach {host}:{port}. Is ftpd open on the 3DS, and is this Mac on the same Wi-Fi?");
        }
        catch (AggregateException e)
        {
            tcp.Dispose();
            throw new IOException($"Couldn't reach {host}:{port} ({e.InnerException?.Message}). Is ftpd open on the 3DS, and is this Mac on the same Wi-Fi?");
        }
        var c = new FtpClient(tcp, host, timeout);
        c.Expect(c.Reply(), 2);
        var r = c.Command("USER anonymous");
        if (r.Code / 100 == 3)
            r = c.Command("PASS vault");
        c.Expect(r, 2);
        c.Expect(c.Command("TYPE I"), 2);
        return c;
    }

    public byte[] Retrieve(string path)
    {
        using var data = Passive();
        var r = Command("RETR " + path);
        if (r.Code / 100 != 1)
            throw new IOException($"The device has no {path} ({r.Text}).");
        using var ms = new MemoryStream();
        data.GetStream().CopyTo(ms);
        data.Close();
        Expect(Reply(), 2);
        return ms.ToArray();
    }

    public void Store(string path, byte[] bytes)
    {
        using var data = Passive();
        var r = Command("STOR " + path);
        if (r.Code / 100 != 1)
            throw new IOException($"The device wouldn't take {path} ({r.Text}).");
        var s = data.GetStream();
        s.Write(bytes);
        s.Flush();
        data.Client.Shutdown(SocketShutdown.Send);
        data.Close();
        Expect(Reply(), 2);
    }

    private TcpClient Passive()
    {
        var r = Command("PASV");
        Expect(r, 2);
        int a = r.Text.IndexOf('('), b = r.Text.IndexOf(')');
        var n = r.Text[(a + 1)..b].Split(',').Select(int.Parse).ToArray();
        var tcp = new TcpClient();
        // ftpd reports its own address; use the host we reached in case it's behind NAT.
        if (!tcp.ConnectAsync(_host, n[4] * 256 + n[5]).Wait(_timeout))
            throw new IOException("The device stopped answering.");
        tcp.GetStream().ReadTimeout = _timeout;
        return tcp;
    }

    private (int Code, string Text) Command(string line)
    {
        _out.Write(Encoding.UTF8.GetBytes(line + "\r\n"));
        _out.Flush();
        return Reply();
    }

    private (int Code, string Text) Reply()
    {
        var line = _in.ReadLine() ?? throw new IOException("The device closed the connection.");
        if (line.Length < 3 || !int.TryParse(line[..3], out int code))
            throw new IOException("The device sent something that isn't FTP: " + line);
        if (line.Length > 3 && line[3] == '-')
        {
            string end = line[..3] + " ";
            string? next;
            do next = _in.ReadLine() ?? throw new IOException("The device closed the connection.");
            while (!next.StartsWith(end, StringComparison.Ordinal));
            line = next;
        }
        return (code, line.Length > 4 ? line[4..] : "");
    }

    private void Expect((int Code, string Text) r, int cls)
    {
        if (r.Code / 100 != cls)
            throw new IOException($"The device said: {r.Code} {r.Text}");
    }

    public void Dispose()
    {
        try { _out.Write("QUIT\r\n"u8); } catch (Exception) { }
        _tcp.Dispose();
    }
}

/// <summary>How the Mac's copy of a save compares with the device's.</summary>
public enum SyncState { NotSetUp, Checking, Unreachable, InSync, MacNewer, DeviceNewer, BothChanged }

/// <summary>What happened (or would happen) when syncing with a device.</summary>
public sealed record SyncResult(string Message, string? Backup, string Sha);

/// <summary>
/// Moves a save between the Mac and a device, safely: the side being replaced is backed up
/// first, the copy is read back to check it, and a device copy that changed since the last
/// sync (you played since) is only replaced when <c>overwritePlayed</c> is set.
/// </summary>
public static class DeviceSync
{
    public static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    /// <summary>
    /// Which side changed since the last Get/Send (<paramref name="lastSha"/>). With no sync yet,
    /// two different copies count as both changed, so the player picks.
    /// </summary>
    public static SyncState Compare(byte[] local, byte[] device, string? lastSha)
    {
        string l = Sha(local), d = Sha(device);
        if (l == d)
            return SyncState.InSync;
        if (lastSha == null)
            return SyncState.BothChanged;
        if (l == lastSha)
            return SyncState.DeviceNewer;
        if (d == lastSha)
            return SyncState.MacNewer;
        return SyncState.BothChanged;
    }

    /// <summary>True when the device copy has changed since <paramref name="lastSha"/> and differs from the Mac copy.</summary>
    public static bool DevicePlayedSince(byte[] device, byte[] local, string? lastSha) =>
        lastSha != null && Sha(device) != lastSha && Sha(device) != Sha(local);

    public static SyncResult Send(string localPath, IDevice device, BackupStore backups, string game, string? lastSha, bool overwritePlayed)
    {
        var local = File.ReadAllBytes(localPath);
        byte[]? old = null;
        try { old = device.Read(); }
        catch (IOException) when (device is CardDevice) { }
        string? backup = null;
        if (old != null)
        {
            if (old.Length != local.Length)
                throw new IOException($"The device's save is {old.Length:N0} bytes but this one is {local.Length:N0}: they're different save types, so it wasn't sent.");
            if (Sha(old) == Sha(local))
                return new SyncResult("The device already has this save.", null, Sha(local));
            if (DevicePlayedSince(old, local, lastSha) && !overwritePlayed)
                throw new DevicePlayedException();
            backup = BackupBytes(backups, game, localPath, old, "device");
        }
        device.Write(local);
        var back = device.Read();
        if (Sha(back) != Sha(local))
        {
            if (old != null)
                device.Write(old);
            throw new IOException("The copy on the device didn't read back the same, so the old one was put back.");
        }
        return new SyncResult($"Sent to {device.Describe}.", backup, Sha(local));
    }

    public static SyncResult Get(string localPath, IDevice device, BackupStore backups, string game)
    {
        var fresh = device.Read();
        var sha = Sha(fresh);
        if (File.Exists(localPath))
        {
            var local = File.ReadAllBytes(localPath);
            if (Sha(local) == sha)
                return new SyncResult("This Mac already has the device's save.", null, sha);
            if (local.Length != fresh.Length)
                throw new IOException($"The device's save is {fresh.Length:N0} bytes but this one is {local.Length:N0}: they're different save types, so nothing was copied.");
        }
        string? backup = File.Exists(localPath) ? backups.Backup(localPath, game) : null;
        AtomicFile.WriteAllBytes(localPath, fresh);
        if (Sha(File.ReadAllBytes(localPath)) != sha)
            throw new IOException("The copy on this Mac didn't read back the same.");
        return new SyncResult($"Got the save from {device.Describe}.", backup, sha);
    }

    internal static string BackupBytes(BackupStore backups, string game, string localPath, byte[] bytes, string tag)
    {
        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"{System.IO.Path.GetFileNameWithoutExtension(localPath)}-{tag}{System.IO.Path.GetExtension(localPath)}");
        File.WriteAllBytes(tmp, bytes);
        try { return backups.Backup(tmp, game); }
        finally { File.Delete(tmp); }
    }

    /// <summary>The usual save path on the 3DS for our ports.</summary>
    public static string? Default3dsPath(string gameId) => gameId switch
    {
        "firered3ds" or "hns3ds" or "swsh3ds" or "unbound3ds" => $"/3ds/{gameId}/{gameId}.sav",
        _ => null,
    };
}

public sealed class DevicePlayedException() : IOException(
    "The save on the device has changed since you last got it (you've played since). Sending would replace that progress.");
