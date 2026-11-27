using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Vault.Core;
using static Vault.App.Ui;

namespace Vault.App;

/// <summary>Anbernic…: with the handheld's share mounted in Finder, sync the two vaults and find each game's save on it.</summary>
public sealed partial class MainWindow
{
    public void ShowAnbernic()
    {
        if (Anbernic.Mounted() is not { } share)
            return;
        _dialog = AnbernicDialog(share);
        Refresh();
    }

    private Func<Control> AnbernicDialog(string share)
    {
        var status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Dim, Width = 520 };
        var games = new StackPanel { Spacing = 6 };
        foreach (var g in _games.Games.Where(x => x.SavePath != null))
        {
            var found = Anbernic.FindSave(share, Path.GetFileName(g.SavePath!));
            if (found.Count == 0 && g.RomPath != null)
                found = Anbernic.FindSave(share, Path.GetFileName(g.RomPath));
            if (found.Count == 0)
                continue;
            var path = found[0];
            var known = g.Places.Any(p => p.Kind == "card" && p.Path == path);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = {
                new StackPanel { Width = 380, Children = { T(g.Title, 13, FontWeight.SemiBold), Wrap(path[share.Length..].TrimStart('/'), 11) } } } };
            if (known)
                row.Children.Add(T("In Saves", 12, FontWeight.Normal));
            else
                row.Children.Add(Btn("Add to Saves", () =>
                {
                    g.Places.Add(new SavePlace { Name = "Anbernic", Kind = "card", Path = path });
                    _games.Save();
                    _dialog = AnbernicDialog(share);
                    Refresh();
                }, Cell));
            games.Children.Add(row);
        }
        if (games.Children.Count == 0)
            games.Children.Add(Wrap("None of your games' saves were found on it (same file name as the save on this Mac).", 12));

        void Sync()
        {
            try
            {
                var there = VaultStore.Open(Anbernic.VaultRoot(share));
                var r = VaultSync.Merge(_vault, there);
                status.Foreground = Green;
                status.Text = r.Message;
                _status = r.Message;
            }
            catch (Exception e)
            {
                status.Foreground = Red;
                status.Text = e.Message;
            }
        }

        var content = DialogFrame(Hex("#7A3FD1"), new StackPanel
        {
            Spacing = 12,
            Width = 560,
            Children =
            {
                T("Anbernic", 20, FontWeight.Black),
                Wrap($"Found at {share}. Close Pokémon Vault on the Anbernic first.", 12),
                T("Vault", 14, FontWeight.Bold),
                Wrap("Sync vaults copies every Pokémon this Mac's vault is missing from the Anbernic's vault, and the other way round. Nothing is removed from either.", 12),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Btn("Sync vaults", Sync, Hex("#1F8A5B")) } },
                status,
                T("Saves on the Anbernic", 14, FontWeight.Bold),
                Wrap("Add to Saves puts the Anbernic's copy on the game's Saves… screen, where you can see which copy is newest and carry on with it.", 12),
                games,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = {
                    Btn("Close", () => { CloseDialog(); Refresh(); }, Cell) } },
            },
        });
        return () => content;
    }
}
