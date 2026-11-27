using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Vault.Core;
using static Vault.App.Ui;

namespace Vault.App;

/// <summary>
/// Keeping the Mac's copy of a game's save and the device's in step, always in view:
/// opening a game gets the device's newer save (backing up the Mac's), and Save can send
/// straight back. The strip under the top bar says which side is newer.
/// </summary>
public sealed partial class MainWindow
{
    private SyncState _sync = SyncState.NotSetUp;
    private string _syncDetail = "";
    private bool _syncBusy;

    /// <summary>Headless screenshots: treat the open save as game <paramref name="id"/>, its device an SD card file.</summary>
    public void UseGameWithCard(string id, string card)
    {
        if (_session == null || _games.Games.FirstOrDefault(x => x.Id == id) is not { } g)
            return;
        g.SavePath = _session.Path;
        g.DeviceKind = "card";
        g.DevicePath = card;
        _game = g;
        CheckDevice(autoGet: true);
    }

    private GameEntry? SyncedGame => _game != null && _session != null && _game.SavePath == _session.Path ? _game : null;

    private static string DeviceName(GameEntry g) => g.DeviceKind == "3ds" ? "3DS" : "SD card";

    /// <summary>Reads the device's save and compares. With <paramref name="autoGet"/>, a newer device save is fetched when nothing here would be lost.</summary>
    public async void CheckDevice(bool autoGet)
    {
        if (SyncedGame is not { } g || g.Device() is not { } dev)
        {
            _sync = SyncState.NotSetUp;
            Refresh();
            return;
        }
        _sync = SyncState.Checking;
        Refresh();
        try
        {
            var device = await Task.Run(dev.Read);
            var local = File.ReadAllBytes(g.SavePath!);
            _sync = DeviceSync.Compare(local, device, g.DeviceSha);
            if (_sync == SyncState.InSync && g.DeviceSha != DeviceSync.Sha(local))
            {
                g.DeviceSha = DeviceSync.Sha(local);
                _games.Save();
            }
            if (_sync == SyncState.DeviceNewer && autoGet && _session is { Dirty: false })
                await SyncGet(auto: true);
        }
        catch (Exception e)
        {
            _sync = SyncState.Unreachable;
            _syncDetail = e.Message;
        }
        Refresh();
    }

    private async Task SyncGet(bool auto = false)
    {
        if (SyncedGame is not { } g || g.Device() is not { } dev || _syncBusy)
            return;
        if (_session is { Dirty: true })
        {
            _status = "Save or discard your changes first: getting the device's save replaces this one.";
            Refresh();
            return;
        }
        _syncBusy = true;
        var name = DeviceName(g);
        try
        {
            var path = g.SavePath!;
            var game = _session!.View.Game;
            var r = await Task.Run(() => DeviceSync.Get(path, dev, _vault.Backups, game));
            g.DeviceSha = r.Sha;
            _games.Save();
            _session = null;
            LoadSave(path, g.Reader);
            _sync = SyncState.InSync;
            _status = (auto ? $"Got your latest save from the {name}." : r.Message)
                      + (r.Backup != null ? " The copy that was on this Mac is in Backups." : "");
        }
        catch (Exception e)
        {
            _sync = SyncState.Unreachable;
            _syncDetail = e.Message;
        }
        finally
        {
            _syncBusy = false;
        }
        Refresh();
    }

    private async Task SyncSend(bool force)
    {
        if (SyncedGame is not { } g || g.Device() is not { } dev || _syncBusy)
            return;
        _syncBusy = true;
        _sync = SyncState.Checking;
        Refresh();
        var name = DeviceName(g);
        try
        {
            var path = g.SavePath!;
            var game = _session!.View.Game;
            var r = await Task.Run(() => DeviceSync.Send(path, dev, _vault.Backups, game, g.DeviceSha, force));
            g.DeviceSha = r.Sha;
            _games.Save();
            _sync = SyncState.InSync;
            _status = $"Sent to your {name}: it's ready to play." + (r.Backup != null ? $" The save it replaced is in Backups." : "");
        }
        catch (DevicePlayedException)
        {
            _sync = SyncState.BothChanged;
        }
        catch (Exception e)
        {
            _sync = SyncState.Unreachable;
            _syncDetail = e.Message;
        }
        finally
        {
            _syncBusy = false;
        }
        Refresh();
    }

    private async void SaveAndSend()
    {
        if (SaveChanges())
            await SyncSend(force: false);
    }

    /// <summary>The line under the top bar: where this save lives and which copy is newer.</summary>
    private Control SyncStrip()
    {
        if (SyncedGame is not { } g)
            return new Panel();
        var name = DeviceName(g);
        var row = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        void Button(string text, Action a, IBrush bg) => buttons.Children.Add(SmallBtn(text, a, bg));

        (string Icon, string Text, IBrush Edge) look;
        switch (_sync)
        {
            case SyncState.NotSetUp:
                var savePath = g.SavePath ?? "";
                if (savePath.StartsWith("/Volumes/"))
                {
                    var vol = savePath.Split('/', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1) ?? "the card";
                    look = ("💾", $"Editing the save on {vol} directly. Eject the card before you put it back in the device.", Dim);
                }
                else
                {
                    var when = File.Exists(savePath) ? File.GetLastWriteTime(savePath).ToString("ddd d MMM, HH:mm") : "?";
                    look = ("⚠", $"This is a copy on your Mac (last changed {when}). Your device won't see changes made here, and anything you've played since isn't in it. Set up the device to fetch your latest save and send changes back.", Amber);
                }
                Button("Set up device…", ShowDevice, Hex("#2D5BD8"));
                break;
            case SyncState.Checking:
                look = ("⏳", $"Checking your {name}…", Dim);
                break;
            case SyncState.Unreachable:
                look = ("⚠", $"Couldn't reach your {name}: {_syncDetail} Your changes stay on this Mac until you send them.", Amber);
                Button("Try again", () => CheckDevice(autoGet: true), Cell);
                Button("Device…", ShowDevice, Cell);
                break;
            case SyncState.InSync:
                look = ("✓", $"Same as on your {name} ({g.Device()!.Describe}).", Green);
                Button("Check again", () => CheckDevice(autoGet: true), Cell);
                break;
            case SyncState.MacNewer:
                look = ("⬆", $"Saved on this Mac but not on your {name} yet. Send it to play these changes.", Hex("#5B8CFF"));
                Button($"Send to {name}", () => _ = SyncSend(force: false), Hex("#1F8A5B"));
                break;
            case SyncState.DeviceNewer:
                look = ("⬇", $"Your {name} has newer progress than this Mac. Get it before editing.", Amber);
                Button($"Get from {name}", () => _ = SyncGet(), Hex("#1F8A5B"));
                break;
            default:
                look = ("⚠", g.DeviceSha == null
                    ? $"This Mac's save and your {name}'s are different. Pick which one to keep; the other is backed up."
                    : $"This Mac's save and your {name}'s both changed since last time. Pick which one to keep; the other is backed up.", Red);
                Button($"Keep the {name}'s", () => _ = SyncGet(), Cell);
                Button("Keep this Mac's", () => _ = SyncSend(force: true), Cell);
                break;
        }
        row.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = {
            T(look.Icon, 14, FontWeight.Bold, look.Edge), new TextBlock { Text = look.Text, FontSize = 12.5, Foreground = Text, TextWrapping = TextWrapping.Wrap, MaxWidth = 980, VerticalAlignment = VerticalAlignment.Center } } });
        return new Border
        {
            Margin = new Thickness(20, 2, 20, 6),
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(10),
            Background = PanelBg,
            BorderBrush = look.Edge,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Child = row,
        };
    }

    private static Button SmallBtn(string text, Action onClick, IBrush background)
    {
        var b = Btn(text, onClick, background);
        b.Padding = new Thickness(10, 4);
        return b;
    }
}
