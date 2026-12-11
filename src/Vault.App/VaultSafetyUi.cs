using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Vault.Core;
using static Vault.App.Ui;

namespace Vault.App;

/// <summary>Vault safety…: the vault check, whole-vault backups (daily by themselves) with restore, and the history.</summary>
public sealed partial class MainWindow
{
    public void ShowVaultSafety()
    {
        _dialog = VaultSafetyDialog();
        Refresh();
    }

    private Func<Control> VaultSafetyDialog()
    {
        var status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Dim, Width = 560 };
        var body = new StackPanel { Spacing = 12, Width = 600 };

        void Build()
        {
            body.Children.Clear();
            var r = VaultHealth.Check(_vault);
            body.Children.Add(T("Vault safety", 20, FontWeight.Black));
            body.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                Children =
                {
                    Pill(r.Healthy ? "✓ Healthy" : "⚠ Needs a look", r.Healthy ? Green : Amber, WindowBg),
                    Pill($"{r.Pokemon} Pokémon", Cell),
                    Pill(r.LastArchive is { } last ? $"Last backup {Ago(last)}" : "No backup yet", Cell),
                },
            });
            body.Children.Add(Wrap(r.Summary, 12));
            foreach (var p in r.Problems.Take(8))
                body.Children.Add(Wrap("• " + p, 12, Amber));
            if (r.Problems.Count > 8)
                body.Children.Add(Wrap($"…and {r.Problems.Count - 8} more.", 12, Amber));
            body.Children.Add(Wrap("Boxkeeper backs up the whole vault once a day when it starts (the last " + VaultHealth.KeepArchives +
                                   " are kept), and every save before it writes to it. Taking a Pokémon out moves its file to released/, so nothing is ever deleted.", 11));

            var archives = VaultHealth.Archives(_vault);
            var pick = new ComboBox { Width = 320, PlaceholderText = archives.Count > 0 ? "Restore a backup…" : "No backups yet", IsEnabled = archives.Count > 0 };
            foreach (var a in archives)
                pick.Items.Add(Path.GetFileNameWithoutExtension(a).Replace("vault-", "") is var s && s.Length >= 15
                    ? $"{s[..4]}-{s[4..6]}-{s[6..8]} {s[9..11]}:{s[11..13]}" : s);
            body.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                Children =
                {
                    Btn("Back up now", () =>
                    {
                        try
                        {
                            var path = VaultHealth.Archive(_vault);
                            status.Foreground = Green;
                            status.Text = $"Backed up to {Friendly(path)}.";
                        }
                        catch (Exception e) { status.Foreground = Red; status.Text = e.Message; }
                        Build();
                    }, Accent),
                    pick,
                    Btn("Restore", () =>
                    {
                        if (pick.SelectedIndex < 0)
                        {
                            status.Foreground = Amber;
                            status.Text = "Pick a backup to restore first.";
                            return;
                        }
                        if (_session is { Dirty: true })
                        {
                            status.Foreground = Red;
                            status.Text = "Save or discard your changes first.";
                            return;
                        }
                        try
                        {
                            _vault = VaultHealth.Restore(_vault, archives[pick.SelectedIndex]);
                            status.Foreground = Green;
                            status.Text = "Restored. The vault as it was just before is backed up too, so this can be undone the same way.";
                        }
                        catch (Exception e) { status.Foreground = Red; status.Text = e.Message; }
                        Build();
                    }, Cell),
                },
            });

            body.Children.Add(T("History", 15, FontWeight.Bold));
            var list = new StackPanel { Spacing = 2 };
            foreach (var e in VaultHealth.History(_vault, 200))
                list.Children.Add(new DockPanel
                {
                    Children =
                    {
                        new TextBlock { Text = e.When.ToString("d MMM HH:mm"), Width = 110, FontSize = 12, Foreground = Dim },
                        new TextBlock { Text = e.What, FontSize = 12, Foreground = Text, TextWrapping = TextWrapping.Wrap },
                    },
                });
            if (list.Children.Count == 0)
                list.Children.Add(Wrap("Nothing yet: every change to the vault and every Pokémon put into a save is listed here.", 12));
            body.Children.Add(new Border
            {
                Background = CellEmpty, CornerRadius = new Avalonia.CornerRadius(10), Padding = new Avalonia.Thickness(10),
                Child = new ScrollViewer { MaxHeight = 260, Content = list },
            });
            body.Children.Add(status);
            body.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Children = { Btn("Close", () => { CloseDialog(); Refresh(); }, Cell) },
            });
        }

        Build();
        var content = DialogFrame(VaultAccent, body);
        return () => content;
    }

    private static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalMinutes < 2 ? "just now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min ago"
            : d.TotalDays < 1 ? $"{(int)d.TotalHours} h ago" : d.TotalDays < 2 ? "yesterday" : $"{(int)d.TotalDays} days ago";
    }
}
