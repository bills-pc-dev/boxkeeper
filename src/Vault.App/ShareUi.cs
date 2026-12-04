using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Vault.Core;
using static Vault.App.Ui;

namespace Vault.App;

/// <summary>Share…: one Pokémon as a file for a friend (or PKHeX/PKSM), or as Showdown text.</summary>
public sealed partial class MainWindow
{
    public void ShareSelected()
    {
        if (_selected != null)
            ShowShare(_selected);
    }

    private void ShowShare(MonRecord m)
    {
        var status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Dim };
        var text = Showdown.Text(m, AbilityName(m));
        var box = new TextBox { Text = text, IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("Menlo, monospace"), FontSize = 12, Height = 170 };
        bool standard = MonFile.IsStandard(m);

        async void SaveFile()
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = $"Save {m} as a file",
                SuggestedFileName = MonFile.FileName(m),
            });
            if (file?.TryGetLocalPath() is not { } path)
                return;
            try
            {
                File.WriteAllBytes(path, MonFile.Bytes(m));
                status.Foreground = Green;
                status.Text = $"Saved {Path.GetFileName(path)}. Send it to a friend: they drag it onto Boxkeeper and it goes into their vault.";
            }
            catch (Exception e)
            {
                status.Foreground = Red;
                status.Text = e.Message;
            }
        }

        async void CopyText()
        {
            if (Clipboard != null)
                await Clipboard.SetTextAsync(text);
            status.Foreground = Green;
            status.Text = "Copied. Paste it into Showdown's teambuilder, a chat or a forum post.";
        }

        var content = DialogFrame(VaultAccent, new StackPanel
        {
            Spacing = 10,
            Width = 520,
            Children =
            {
                T($"Share {m}", 20, FontWeight.Black),
                Wrap(standard
                    ? $"As a file: a .{m.Format}, which Boxkeeper, PKHeX and PKSM all read. Your friend drags it onto Boxkeeper's window and it goes into their vault, ready to put into their game. Your copy stays where it is."
                    : $"As a file: a .bkmon (Boxkeeper's own file, since ROM hack and 3DS port Pokémon have no official format). Your friend drags it onto Boxkeeper's window and it goes into their vault. Your copy stays where it is.", 12),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Btn("Save as file…", SaveFile, VaultAccent) } },
                T("Showdown text", 14, FontWeight.Bold),
                box,
                status,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { Btn("Close", CloseDialog, Cell), Btn("Copy text", CopyText, Accent) } },
            },
        });
        _dialog = () => content;
        Refresh();
    }

    /// <summary>A .pk3/.pk4/.pk5/.bkmon dropped on the window goes into the vault.</summary>
    private void ImportMonFile(string path)
    {
        try
        {
            var m = MonFile.Read(path);
            var (b, s, _) = _vault.Add(m);
            _status = $"{m} from {Path.GetFileName(path)} is in the vault, box {b + 1} slot {s + 1}.";
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or NotSupportedException or System.Text.Json.JsonException)
        {
            _status = "Couldn't take that file: " + e.Message;
        }
    }
}
