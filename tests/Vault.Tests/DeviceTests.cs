using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Vault.Core;

namespace Vault.Tests;

public class DeviceTests
{
    private static (string Dir, string Local, BackupStore Backups) Setup(byte[] local)
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(dir, "game.sav");
        File.WriteAllBytes(path, local);
        return (dir, path, new BackupStore(Path.Combine(dir, "vault")));
    }

    [Fact]
    public void CardSendGetAndPlayedSinceGuard()
    {
        var (dir, local, backups) = Setup([1, 2, 3, 4]);
        var cardPath = Path.Combine(dir, "card", "Pokemon.sav");
        Directory.CreateDirectory(Path.GetDirectoryName(cardPath)!);
        File.WriteAllBytes(cardPath, [9, 9, 9, 9]);
        var card = new CardDevice(cardPath);

        // Got from the card, edited on the Mac, sent back.
        var got = DeviceSync.Get(local, card, backups, "fr");
        Assert.Equal([9, 9, 9, 9], File.ReadAllBytes(local));
        File.WriteAllBytes(local, [5, 5, 5, 5]);
        var sent = DeviceSync.Send(local, card, backups, "fr", got.Sha, overwritePlayed: false);
        Assert.Equal([5, 5, 5, 5], File.ReadAllBytes(cardPath));
        Assert.Equal([9, 9, 9, 9], File.ReadAllBytes(sent.Backup!));

        // Played on the device since: refused unless asked.
        File.WriteAllBytes(cardPath, [7, 7, 7, 7]);
        File.WriteAllBytes(local, [6, 6, 6, 6]);
        Assert.Throws<DevicePlayedException>(() => DeviceSync.Send(local, card, backups, "fr", sent.Sha, overwritePlayed: false));
        Assert.Equal([7, 7, 7, 7], File.ReadAllBytes(cardPath));
        DeviceSync.Send(local, card, backups, "fr", sent.Sha, overwritePlayed: true);
        Assert.Equal([6, 6, 6, 6], File.ReadAllBytes(cardPath));

        // Different save types are never mixed.
        File.WriteAllBytes(cardPath, new byte[8]);
        Assert.ThrowsAny<IOException>(() => DeviceSync.Send(local, card, backups, "fr", null, overwritePlayed: true));
        Assert.ThrowsAny<IOException>(() => DeviceSync.Get(local, card, backups, "fr"));
        Assert.Equal([6, 6, 6, 6], File.ReadAllBytes(local));
    }

    [Fact]
    public void FtpSendAndGetLikeFtpd()
    {
        if (Process.Start(new ProcessStartInfo("python3", "-c \"import pyftpdlib\"") { RedirectStandardError = true }) is not { } check)
            return;
        check.WaitForExit();
        if (check.ExitCode != 0)
            return;
        var (dir, local, backups) = Setup(Enumerable.Range(0, 70000).Select(i => (byte)i).ToArray());
        var root = Path.Combine(dir, "sd");
        Directory.CreateDirectory(Path.Combine(root, "3ds", "firered3ds"));
        File.WriteAllBytes(Path.Combine(root, "3ds", "firered3ds", "firered3ds.sav"), new byte[70000]);
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        using var server = Process.Start(new ProcessStartInfo("python3", $"-m pyftpdlib -i 127.0.0.1 -p {port} -d {root} -w")
            { RedirectStandardError = true, RedirectStandardOutput = true })!;
        try
        {
            var dev = new FtpDevice("127.0.0.1", port, DeviceSync.Default3dsPath("firered3ds")!);
            for (int i = 0; i < 50; i++)
            {
                try { dev.Read(); break; }
                catch (IOException) { Thread.Sleep(100); }
            }
            Assert.Equal(new byte[70000], dev.Read());
            var sent = DeviceSync.Send(local, dev, backups, "firered3ds", null, overwritePlayed: false);
            Assert.Equal(File.ReadAllBytes(local), File.ReadAllBytes(Path.Combine(root, "3ds", "firered3ds", "firered3ds.sav")));
            Assert.Equal(new byte[70000], File.ReadAllBytes(sent.Backup!));
            File.WriteAllBytes(local, new byte[70000]);
            DeviceSync.Get(local, dev, backups, "firered3ds");
            Assert.Equal(File.ReadAllBytes(Path.Combine(root, "3ds", "firered3ds", "firered3ds.sav")), File.ReadAllBytes(local));
            Assert.ThrowsAny<IOException>(() => new FtpDevice("127.0.0.1", port, "/nope.sav").Read());
        }
        finally
        {
            server.Kill();
        }
    }
}

public class SyncStateTests
{
    [Fact]
    public void WhichSideChanged()
    {
        byte[] a = [1], b = [2], c = [3];
        var sa = DeviceSync.Sha(a);
        Assert.Equal(SyncState.InSync, DeviceSync.Compare(a, a, null));
        Assert.Equal(SyncState.BothChanged, DeviceSync.Compare(a, b, null));
        Assert.Equal(SyncState.DeviceNewer, DeviceSync.Compare(a, b, sa));
        Assert.Equal(SyncState.MacNewer, DeviceSync.Compare(b, a, sa));
        Assert.Equal(SyncState.BothChanged, DeviceSync.Compare(b, c, sa));
    }
}
