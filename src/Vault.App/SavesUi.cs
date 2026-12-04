using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Vault.Core;
using static Vault.App.Ui;

namespace Vault.App;

/// <summary>
/// Saves…: every copy of a game's save across devices, which one is newest (by play time in the save),
/// and "Continue here" to copy the newest to another device, backing up what was there first.
/// </summary>
public sealed partial class MainWindow
{
    private IReadOnlyList<SaveCopy>? _scan;
    private string? _scanGame;

    private static readonly (string Name, string Kind, string? Host, string Path)[] PlacePresets =
    [
        ("New 3DS", "3ds", "", ""),
        ("Old 3DS", "3ds", "", ""),
        ("Anbernic RetroArch", "card", null, "/Volumes/share/saves/gba/"),
        ("Anbernic PokeDaisy", "card", null, "/Volumes/share/roms/ports/pokedaisy/saves/"),
        ("Analogue Pocket", "card", null, "/Volumes/POCKET/Saves/gba/common/"),
        ("EverDrive", "card", null, "/Volumes/EVERDRIVE/GBASYS/save/"),
        ("iPhone (iCloud Drive)", "card", null, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Mobile Documents", "com~apple~CloudDocs", "Boxkeeper Saves") + "/"),
    ];

    public void ShowSaves(string? gameId = null, bool scanNow = false)
    {
        var g = (gameId != null ? _games.Games.FirstOrDefault(x => x.Id == gameId) : null)
                ?? _game ?? _games.LastOpened ?? _games.Games.FirstOrDefault();
        if (g == null)
            return;
        if (_scanGame != g.Id)
            _scan = null;
        _scanGame = g.Id;
        _dialog = SavesDialog(g);
        Refresh();
        if (scanNow) // headless screenshots: scan on this thread
        {
            _scan = SaveTracker.Scan(g.AllPlaces(), g.Reader ?? Retail(g), null);
            _dialog = SavesDialog(g);
            Refresh();
        }
    }

    /// <summary>The retail game id for a cartridge entry (so other games' saves are told apart).</summary>
    private static string? Retail(GameEntry g) => g.Id switch
    {
        "firered" => "fr", "leafgreen" => "lg", "emerald" => "e", "ruby" => "r", "sapphire" => "s",
        "hns-gba" => "emerald-expansion",
        _ => null,
    };

    private Func<Control> SavesDialog(GameEntry g)
    {
        var places = g.AllPlaces();
        var status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Dim };
        var list = new StackPanel { Spacing = 8 };
        var check = Btn(_scan == null ? "Check all" : "Check again", () => { }, Accent);

        var picker = new ComboBox { Width = 260, ItemsSource = _games.Games.Select(x => x.Title).ToList(), SelectedIndex = _games.Games.IndexOf(g) };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex >= 0 && _games.Games[picker.SelectedIndex] != g)
                ShowSaves(_games.Games[picker.SelectedIndex].Id);
        };

        async void Scan()
        {
            check.IsEnabled = false;
            status.Text = "Reading every copy… (a 3DS takes a few seconds; ftpd must be open on it)";
            var reader = g.Reader ?? Retail(g);
            try
            {
                _scan = await Task.Run(() => SaveTracker.Scan(places, reader, null));
                _games.Save();
                _dialog = SavesDialog(g);
                Refresh();
            }
            catch (Exception e)
            {
                status.Text = e.Message;
                check.IsEnabled = true;
            }
        }
        check.Click += (_, _) => Scan();

        var newest = _scan?.FirstOrDefault(c => c.State == CopyState.Newest);
        foreach (var place in places)
        {
            var copy = _scan?.FirstOrDefault(c => c.Place == place);
            list.Children.Add(PlaceRow(g, place, copy, newest, status));
        }
        if (places.Count == 0)
            list.Children.Add(Wrap("No places yet. Add the devices you play this game on below.", 12, Dim));

        // One press for the usual case: every older copy gets the newest (copies played separately are left for a person to decide).
        var older = newest == null ? [] : _scan!.Where(c => c.State == CopyState.Older).ToList();
        var syncAll = Btn(older.Count == 0 ? "All up to date" : $"Bring {older.Count} older {(older.Count == 1 ? "copy" : "copies")} up to date", () =>
        {
            int done = 0;
            var errors = new List<string>();
            foreach (var c in older)
                try
                {
                    SaveTracker.ContinueOn(newest!, c.Place, _vault.Backups, g.Id);
                    if (c.Place.Kind == "mac")
                        ReopenIfOpen(c.Place.Path);
                    _scan = _scan!.Select(x => x.Place == c.Place ? x with { Bytes = newest!.Bytes, Facts = newest.Facts, State = CopyState.SameAsNewest, Note = "Same as the newest." } : x).ToList();
                    done++;
                }
                catch (Exception e)
                {
                    errors.Add($"{c.Place.Name}: {e.Message}");
                }
            _games.Save();
            _dialog = SavesDialog(g);
            Refresh();
            _status = $"{done} {(done == 1 ? "copy" : "copies")} brought up to date (old ones backed up)." + (errors.Count > 0 ? " " + string.Join(" ", errors) : "");
        }, Hex("#1F8A5B"), older.Count > 0);

        var content = DialogFrame(Hex("#1F8A5B"), new ScrollViewer
        {
            MaxHeight = 820,
            Content = new StackPanel
            {
                Spacing = 12,
                Width = 680,
                Children =
                {
                    new DockPanel { Children = { T("Saves", 20, FontWeight.Black), new Border { Width = 16 }, picker } },
                    Wrap("Every copy of this game's save on your devices. 3DS port saves and GBA saves (emulators, Pocket, EverDrive, Anbernic) are different inside, so track them under their own game: FireRed 3DS for the 3DS, FireRed for the rest. The newest is the one with the most play time in the save itself, since file dates change when files are copied. \"Continue here\" copies the newest to that device: what was there is backed up first, and the copy has to read back the same. Play on any device, then come here and bring the others up to date. For an iPhone emulator such as Delta, export the save into iCloud Drive › Boxkeeper Saves, add it here as \"iPhone\", and import it back into Delta after.", 12),
                    list,
                    status,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                        Children = { Btn("Close", CloseDialog, Cell), check, syncAll } },
                    AddPlace(g),
                },
            },
        });
        return () => content;
    }

    private Control PlaceRow(GameEntry g, SavePlace place, SaveCopy? copy, SaveCopy? newest, TextBlock status)
    {
        var (chip, chipBg, chipFg) = copy?.State switch
        {
            CopyState.Newest => ("Newest", Hex("#1E4D3A"), Green),
            CopyState.SameAsNewest => ("Up to date", Hex("#1E4D3A"), Green),
            CopyState.Older => ("Older", Hex("#4D3A1A"), Amber),
            CopyState.BothPlayed => ("Played separately", Hex("#5A1E22"), Red),
            CopyState.OtherTrainer => ("Other playthrough", Cell, Dim),
            CopyState.OtherFormat => ("Other save format", Hex("#4D3A1A"), Amber),
            CopyState.Unreadable => ("Not this game", Cell, Dim),
            CopyState.Unreachable => ("Can't reach", Cell, Dim),
            _ => ("Not checked", Cell, Dim),
        };
        var facts = copy?.Facts is { } f
            ? $"{f.Trainer} · ID {f.Tid:00000} · {f.PlayTime} played · {f.Mons} Pokémon ({f.Species} kinds)"
            : "";
        var info = new StackPanel { Spacing = 2, Children = {
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { T(place.Name, 14, FontWeight.SemiBold), Pill(chip, chipBg, chipFg) } },
            T(place.Describe, 11, FontWeight.Normal, Dim) } };
        if (facts.Length > 0)
            info.Children.Add(T(facts, 12));
        if (copy?.Note is { Length: > 0 } note && copy.State != CopyState.Newest)
            info.Children.Add(Wrap(note, 11, Dim));

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (newest != null && copy != null && copy.State is CopyState.Older or CopyState.BothPlayed or CopyState.OtherTrainer
            || newest != null && copy?.State == CopyState.Unreachable && place.Kind != "3ds" && place.IsPortSave == newest.Place.IsPortSave)
        {
            bool risky = copy!.State is CopyState.BothPlayed or CopyState.OtherTrainer;
            Button? go = null;
            go = Btn(risky ? "Replace with newest…" : "Continue here", () =>
            {
                if (risky && go!.Tag == null)
                {
                    go.Tag = "armed";
                    go.Content = "Sure? Its progress is backed up, then replaced";
                    return;
                }
                try
                {
                    var r = SaveTracker.ContinueOn(newest!, place, _vault.Backups, g.Id);
                    if (place.Kind == "mac")
                        ReopenIfOpen(place.Path);
                    _games.Save();
                    status.Foreground = Green;
                    status.Text = r.Message + (r.Backup != null ? " The old one is in Backups." : "");
                    _scan = _scan!.Select(c => c.Place == place ? c with { Bytes = newest!.Bytes, Facts = newest.Facts, State = CopyState.SameAsNewest, Note = "Same as the newest." } : c).ToList();
                    _dialog = SavesDialog(g);
                    Refresh();
                }
                catch (Exception e)
                {
                    status.Foreground = Red;
                    status.Text = e.Message;
                }
            }, risky ? Hex("#8A3A1F") : Hex("#1F8A5B"));
            actions.Children.Add(go);
        }
        if (place.Kind != "mac")
            actions.Children.Add(Btn("Remove", () => { g.Places.Remove(place); _games.Save(); _dialog = SavesDialog(g); Refresh(); }, Cell));

        var row = new DockPanel();
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);
        row.Children.Add(info);
        return new Border { Background = Cell, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10), Child = row };
    }

    private Control AddPlace(GameEntry g)
    {
        var name = new TextBox { Width = 200, Watermark = "e.g. Anbernic" };
        var kind3ds = new RadioButton { GroupName = "placekind", Content = "3DS (ftpd)", IsChecked = false };
        var kindFile = new RadioButton { GroupName = "placekind", Content = "File: SD card, shared folder or emulator", IsChecked = true };
        var host = new TextBox { Width = 150, Watermark = "3DS address, e.g. 192.168.1.20" };
        var path = new TextBox { Width = 420, Watermark = "/Volumes/share/saves/gba/Pokemon - FireRed.srm" };
        var problems = new TextBlock { Foreground = Red, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var hostField = Field("3DS address", host);
        void Kind() => hostField.IsVisible = kind3ds.IsChecked == true;
        kind3ds.IsCheckedChanged += (_, _) => Kind();
        Kind();

        var presets = new WrapPanel();
        foreach (var p in PlacePresets)
        {
            var preset = p;
            var b = Btn(preset.Name, () =>
            {
                name.Text = preset.Name;
                (preset.Kind == "3ds" ? kind3ds : kindFile).IsChecked = true;
                host.Text = preset.Host ?? "";
                path.Text = preset.Kind == "3ds" ? DeviceSync.Default3dsPath(g.Id) ?? "/3ds/" : preset.Path;
            }, Cell);
            b.Margin = new Thickness(0, 0, 6, 6);
            presets.Children.Add(b);
        }

        async void Choose()
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = $"{g.Title}'s save",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Saves") { Patterns = ["*.sav", "*.srm", "*.fla", "*.sa1", "*"] }],
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } chosen)
            {
                path.Text = chosen;
                kindFile.IsChecked = true;
            }
        }

        void Add()
        {
            var place = new SavePlace
            {
                Name = (name.Text ?? "").Trim(),
                Kind = kind3ds.IsChecked == true ? "3ds" : "card",
                Host = host.Text?.Trim(),
                Path = (path.Text ?? "").Trim(),
            };
            if (place.Name.Length == 0 || place.Path.Length == 0 || place.Path.EndsWith('/'))
            {
                problems.Text = "Give it a name and the save file itself (not just its folder). Choose… helps for cards and shared folders.";
                return;
            }
            if (place.Kind == "3ds" && string.IsNullOrWhiteSpace(place.Host))
            {
                problems.Text = "Put in the 3DS's address (ftpd shows it).";
                return;
            }
            g.Places.Add(place);
            _games.Save();
            _dialog = SavesDialog(g);
            Refresh();
        }

        return new Border
        {
            Background = PanelBg, CornerRadius = new CornerRadius(12), Padding = new Thickness(14),
            Child = new StackPanel { Spacing = 8, Children = {
                T("Add a place", 14, FontWeight.SemiBold),
                presets,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { kind3ds, kindFile } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { Field("Name", name), hostField } },
                Field("Save file", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { path, Btn("Choose…", Choose, Cell) } }),
                Wrap("Anbernic (Knulli): in Finder, Go > Connect to Server, smb:// and the Anbernic's address (Knulli: Settings > Network), with Knulli's default login. Then Choose… the save: RetroArch keeps <game>.srm in saves/gba; PokeDaisy keeps <game>.gba.sav in roms/ports/pokedaisy/saves. 3DS: open ftpd first.", 11, Dim),
                problems,
                new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Children = { Btn("Add", Add, Accent) } } } },
        };
    }

    /// <summary>After this Mac's copy was replaced, reopen it if it's the save on screen (no unsaved changes are lost: Saves is only offered without them).</summary>
    private void ReopenIfOpen(string path)
    {
        if (_session != null && _session.Path == path && !_session.Dirty)
            LoadSave(path);
    }
}
