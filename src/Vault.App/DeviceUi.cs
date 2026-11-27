using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Vault.Core;
using static Vault.App.Ui;

namespace Vault.App;

/// <summary>Send to / Get from device: a 3DS running ftpd, or a save file on an EverDrive or Analogue Pocket SD card.</summary>
public sealed partial class MainWindow
{
    /// <summary>Headless screenshots: treat the open save as game <paramref name="id"/> and show its device dialog.</summary>
    public void ShowDeviceAs(string id)
    {
        if (_session == null || _games.Games.FirstOrDefault(x => x.Id == id) is not { } g)
            return;
        g.SavePath = _session.Path;
        _game = g;
        ShowDevice();
    }

    public void ShowDevice()
    {
        if (_game == null || _session == null)
            return;
        _dialog = DeviceDialog(_game);
        Refresh();
    }

    private Func<Control> DeviceDialog(GameEntry g)
    {
        bool is3ds = g.DeviceKind == "3ds" || (g.DeviceKind == null && DeviceSync.Default3dsPath(g.Id) != null);
        var kind3ds = new RadioButton { GroupName = "dev", Content = T("3DS over Wi-Fi (ftpd)", 13, FontWeight.SemiBold), IsChecked = is3ds };
        var kindCard = new RadioButton { GroupName = "dev", Content = T("SD card file (EverDrive, Analogue Pocket)", 13, FontWeight.SemiBold), IsChecked = !is3ds };
        var host = new TextBox { Text = g.DeviceHost ?? "", Width = 170, Watermark = "3DS address" };
        var port = new NumericUpDown { Value = g.DevicePort, Minimum = 1, Maximum = 65535, FormatString = "0", Width = 90, ShowButtonSpinner = false };
        var ftpPath = new TextBox { Text = g.DeviceKind == "3ds" ? g.DevicePath : DeviceSync.Default3dsPath(g.Id) ?? "/", Width = 330 };
        var cardPath = new TextBox { Text = g.DeviceKind == "card" ? g.DevicePath : "", Width = 420, Watermark = "/Volumes/…/Saves/…/game.sav" };
        var status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Dim, Width = 520 };
        var busy = false;
        Button? sendAnywayRef = null;
        var sendAnyway = Btn("Send anyway", () => Run(send: true, force: true), Hex("#8A3A1F"));
        sendAnywayRef = sendAnyway;
        sendAnyway.IsVisible = false;

        var ftpFields = new StackPanel { Spacing = 8, Children = {
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { Field("3DS address (shown in ftpd)", host), Field("Port", port) } },
            Field("Save file on the 3DS", ftpPath),
            Wrap("Open ftpd on the 3DS first (the game must be closed).", 11) } };
        var cardFields = new StackPanel { Spacing = 8, Children = {
            Field("Save file on the SD card", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { cardPath, Btn("Choose…", ChooseCard, Cell) } }),
            Wrap("Put the card in this Mac. Analogue Pocket: Saves/gba/common/. EverDrive: GBASYS/save/ (the .sav or .fla next to your game's name).", 11) } };
        void Show() { ftpFields.IsVisible = kind3ds.IsChecked == true; cardFields.IsVisible = kindCard.IsChecked == true; }
        kind3ds.IsCheckedChanged += (_, _) => Show();
        kindCard.IsCheckedChanged += (_, _) => Show();
        Show();

        async void ChooseCard()
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = $"{g.Title}'s save on the SD card",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Saves") { Patterns = ["*.sav", "*.srm", "*.fla", "*.sa1", "*"] }],
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } p)
                cardPath.Text = p;
        }

        void Remember()
        {
            g.DeviceKind = kind3ds.IsChecked == true ? "3ds" : "card";
            g.DeviceHost = host.Text?.Trim();
            g.DevicePort = (int)(port.Value ?? 5000);
            g.DevicePath = (g.DeviceKind == "3ds" ? ftpPath.Text : cardPath.Text)?.Trim();
            _games.Save();
        }

        async void Run(bool send, bool force = false)
        {
            if (busy)
                return;
            Remember();
            sendAnywayRef!.IsVisible = false;
            if (g.Device() is not { } dev)
            {
                status.Foreground = Red;
                status.Text = "Fill in where the save is on the device first.";
                return;
            }
            if (_session is { Dirty: true })
            {
                status.Foreground = Amber;
                status.Text = "Click Save (or Discard) first: only saved changes go to the device.";
                return;
            }
            busy = true;
            status.Foreground = Dim;
            status.Text = send ? $"Sending to {dev.Describe}…" : $"Getting from {dev.Describe}…";
            var path = g.SavePath!;
            var game = _session!.View.Game;
            try
            {
                var r = await Task.Run(() => send
                    ? DeviceSync.Send(path, dev, _vault.Backups, game, g.DeviceSha, force)
                    : DeviceSync.Get(path, dev, _vault.Backups, game));
                g.DeviceSha = r.Sha;
                _games.Save();
                _sync = SyncState.InSync;
                status.Foreground = Green;
                status.Text = r.Message + (r.Backup != null ? $" The copy it replaced is in Backups ({Path.GetFileName(r.Backup)})." : "");
                if (!send)
                {
                    _session = null;
                    LoadSave(path, g.Reader);
                    _status = r.Message;
                }
            }
            catch (DevicePlayedException e)
            {
                status.Foreground = Amber;
                status.Text = e.Message + " Get from device instead to keep it, or Send anyway (the device's copy is backed up first).";
                sendAnywayRef!.IsVisible = true;
            }
            catch (Exception e)
            {
                status.Foreground = Red;
                status.Text = e.Message;
            }
            finally
            {
                busy = false;
            }
        }

        var content = DialogFrame(Hex("#2D5BD8"), new StackPanel
        {
            Spacing = 12,
            Width = 560,
            Children =
            {
                T($"{g.Title} on a device", 20, FontWeight.Black),
                Wrap("Get from device copies the save from your 3DS or SD card to this Mac (do this before editing). Send to device puts the Mac's saved copy back so you can play it. Whatever gets replaced is backed up first.", 12),
                new StackPanel { Spacing = 4, Children = { kind3ds, kindCard } },
                ftpFields,
                cardFields,
                status,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = {
                    Btn("Close", () => { Remember(); CloseDialog(); CheckDevice(autoGet: false); }, Cell),
                    sendAnyway,
                    Btn("Get from device", () => Run(send: false), Cell),
                    Btn("Send to device", () => Run(send: true), Hex("#1F8A5B")) } },
            },
        });
        return () => content;
    }
}
