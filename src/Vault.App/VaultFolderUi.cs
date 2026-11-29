using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Vault.Core;
using static Vault.App.Ui;

namespace Vault.App;

/// <summary>Vault folder…: keep the vault on this Mac, or in a cloud folder so every Mac shares one vault.</summary>
public sealed partial class MainWindow
{
    public void ShowVaultFolder()
    {
        _dialog = VaultFolderDialog();
        Refresh();
    }

    /// <summary>Cloud folders this Mac has, each with the Boxkeeper folder that would go in it.</summary>
    private static List<(string Name, string Path)> CloudFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var list = new List<(string, string)>();
        var icloud = Path.Combine(home, "Library", "Mobile Documents", "com~apple~CloudDocs");
        if (Directory.Exists(icloud))
            list.Add(("iCloud Drive", Path.Combine(icloud, "Boxkeeper")));
        var storage = Path.Combine(home, "Library", "CloudStorage");
        if (Directory.Exists(storage))
            foreach (var d in Directory.GetDirectories(storage))
            {
                var n = Path.GetFileName(d);
                string? name = n.StartsWith("Dropbox", StringComparison.OrdinalIgnoreCase) ? "Dropbox"
                    : n.StartsWith("GoogleDrive", StringComparison.OrdinalIgnoreCase) ? "Google Drive"
                    : n.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase) ? "OneDrive" : null;
                if (name != null)
                    list.Add((name, Path.Combine(d, name == "Google Drive" ? Path.Combine("My Drive", "Boxkeeper") : "Boxkeeper")));
            }
        if (Directory.Exists(Path.Combine(home, "Dropbox")) && list.All(x => x.Item1 != "Dropbox"))
            list.Add(("Dropbox", Path.Combine(home, "Dropbox", "Boxkeeper")));
        return list;
    }

    private Func<Control> VaultFolderDialog()
    {
        var status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Dim, Width = 520 };
        void Use(string root)
        {
            if (_session is { Dirty: true })
            {
                status.Foreground = Red;
                status.Text = "Save or discard your changes first.";
                return;
            }
            try
            {
                var r = VaultStore.MoveTo(_vault, root);
                status.Foreground = Green;
                status.Text = $"Using {root}. {r.Message} Quit Boxkeeper and open it again to finish switching.";
                _status = status.Text;
            }
            catch (Exception e)
            {
                status.Foreground = Red;
                status.Text = e.Message;
            }
        }
        async void Choose()
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "A folder for the vault", AllowMultiple = false });
            if (picked.FirstOrDefault()?.TryGetLocalPath() is { } dir)
                Use(Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)) == "Boxkeeper" ? dir : Path.Combine(dir, "Boxkeeper"));
        }
        var buttons = new StackPanel { Spacing = 8 };
        foreach (var (name, path) in CloudFolders())
            buttons.Children.Add(Btn($"Use {name}", () => Use(path), Accent));
        buttons.Children.Add(Btn("Choose a folder… (a NAS, Syncthing, another drive)", Choose, Cell));
        if (VaultStore.ChosenRoot() != null)
            buttons.Children.Add(Btn("Back to this Mac only", () => Use(VaultStore.LocalRoot), Cell));
        var content = DialogFrame(VaultAccent, new StackPanel
        {
            Spacing = 12,
            Width = 560,
            Children =
            {
                T("Vault folder", 20, FontWeight.Black),
                Wrap($"Now: {_vault.Root}", 12),
                Wrap("Put the vault in a cloud folder and every Mac that uses the same folder shares one vault. " +
                     "The handheld can't reach the cloud on its own: it syncs with the Mac's vault whenever its share is open in Finder, " +
                     "so the Mac passes its Pokémon on to the cloud and back.", 12),
                Wrap("Switching copies every Pokémon across (both ways) and keeps the old folder, so nothing is lost. " +
                     "With iCloud Drive, keep the Boxkeeper folder downloaded (right-click it in Finder > Keep Downloaded).", 11),
                buttons,
                status,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = {
                    Btn("Close", () => { CloseDialog(); Refresh(); }, Cell) } },
            },
        });
        return () => content;
    }
}
