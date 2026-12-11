using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using PKHeX.Core;
using Vault.Core;
using static Vault.App.Ui;

namespace Vault.App;

/// <summary>
/// The vault's main screen, laid out like PKSM's storage: the open save's party and
/// boxes on the left, the selected Pokémon in the middle, the vault's boxes on the right.
/// </summary>
public sealed partial class MainWindow : Window
{
    private const int Cols = 6, Rows = 5, CellW = 72, CellH = 62;

    private SaveSession? _session;
    private OpenedSave? _save => _session?.View;
    private Func<Control>? _dialog;
    private readonly GameLibrary _games;
    private GameEntry? _game;
    private bool _closeConfirmed;
    private PortTable? _table;
    private string? _romName;
    /// <summary>The save the ROM table belongs to (null: whichever save is opened next). Any other save drops it,
    /// so one hack's moves and names never show up in another game.</summary>
    private string? _tableFor;
    private VaultStore _vault;
    private int _saveBox, _vaultBox;
    private MonRecord? _selected;
    private bool _selectedInVault;
    private string _status = "";

    private readonly Border _top = new();
    private readonly ContentControl _left = new(), _middle = new(), _right = new(), _overlay = new();
    private (MonRecord Mon, int Box, int Slot, PutCheck Check)? _pending;

    public MainWindow(VaultStore vault)
    {
        _vault = vault;
        _games = GameLibrary.Open(vault.Root);
        Title = "Boxkeeper";
        Width = 1440;
        Height = 880;
        MinWidth = 1200;
        MinHeight = 760;
        Background = WindowBg;

        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Margin = new Thickness(16, 0, 16, 16),
        };
        Grid.SetColumn(_left, 0);
        Grid.SetColumn(_middle, 1);
        Grid.SetColumn(_right, 2);
        _middle.Margin = new Thickness(16, 0);
        body.Children.Add(_left);
        body.Children.Add(_middle);
        body.Children.Add(_right);

        var dock = new DockPanel();
        DockPanel.SetDock(_top, Dock.Top);
        dock.Children.Add(_top);
        dock.Children.Add(body);
        Content = new Grid { Children = { dock, _overlay } };
        AutoSync();
        PhoneFolder();
        TakeInbox();
        SyncVaultFile();
        Refresh();
        // The Anbernic's share may be mounted after Boxkeeper opens: look again every half minute until it syncs once.
        Avalonia.Threading.DispatcherTimer.Run(() => { if (!_autoSynced) { AutoSync(); if (_autoSynced) Refresh(); } return !_autoSynced; },
            TimeSpan.FromSeconds(30));
        // A vault in iCloud Drive or Dropbox may be changed by another Mac: pick that up when this window comes back.
        // Drop a save (or a hack's ROM) anywhere on the window to open it.
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
#pragma warning disable CS0618 // GetFiles is fine on Avalonia 11
            if (e.Data.GetFiles()?.FirstOrDefault()?.TryGetLocalPath() is not { } path)
#pragma warning restore CS0618
                return;
            if (MonFile.Looks(path))
                ImportMonFile(path);
            else if (_session is { Dirty: true })
                _status = "Save or discard your changes before opening another file.";
            else if (path.EndsWith(".gba", StringComparison.OrdinalIgnoreCase))
                LoadRom(path);
            else
            {
                _game = _games.ForSave(path);
                LoadSave(path);
            }
            _dialog = null;
            Refresh();
        });
        // Leaving the window or closing it writes this Mac's Pokémon into the shared vault file for the other devices.
        Deactivated += (_, _) => SyncVaultFile();
        Closing += (_, _) => SyncVaultFile();
        Activated += (_, _) => { try { if (_dialog == null && (_vault.Refresh() | TakeInbox() | SyncVaultFile())) Refresh(); } catch (Exception) { } };
    }

    private bool _autoSynced;

    /// <summary>iCloud Drive › Boxkeeper Saves, made once so it shows in the iPhone's Files app for Delta and other emulators.</summary>
    internal static string? PhoneFolderPath()
    {
        var icloud = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Mobile Documents", "com~apple~CloudDocs");
        return Directory.Exists(icloud) ? Path.Combine(icloud, "Boxkeeper Saves") : null;
    }

    /// <summary>Pokémon files dropped into the vault's Inbox folder (by a friend, or from another device) go into the vault.</summary>
    private bool TakeInbox()
    {
        try
        {
            int n = MonFile.ImportFolder(_vault, Path.Combine(_vault.Root, "Inbox"));
            if (n > 0)
                _status = $"{n} Pokémon from the vault's Inbox folder went into the vault.";
            return n > 0;
        }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// iCloud Drive › Boxkeeper Saves › Boxkeeper Vault.bkvault: one vault file every device merges and writes back
    /// (the iPhone web version opens it, a handheld picks up a copy on its SD card). True when the vault changed.
    /// </summary>
    private bool SyncVaultFile()
    {
        try
        {
            if (PhoneFolderPath() is not { } dir || !Directory.Exists(dir))
                return false;
            var r = VaultFile.SyncFile(_vault, Path.Combine(dir, VaultFile.Name));
            if (r is { ToHere: > 0 } or { Removed: > 0 })
            {
                _status = "Vault file in iCloud Drive: " + r.Message;
                return true;
            }
        }
        catch (Exception) { }
        return false;
    }

    private static void PhoneFolder()
    {
        try
        {
            if (PhoneFolderPath() is { } dir && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
        }
        catch (Exception) { }
    }

    /// <summary>When the Anbernic's share is mounted, the two vaults are merged once by themselves (adds and removals).</summary>
    private void AutoSync()
    {
        if (Environment.GetEnvironmentVariable("BOXKEEPER_NO_AUTOSYNC") == "1" || Anbernic.Mounted() is not { } share)
            return;
        try
        {
            var root = Anbernic.VaultRoot(share);
            if (!Directory.Exists(root))
                return;
            if (VaultSync.InUse(root))
            {
                _status = "Boxkeeper is open on the Anbernic: close it there and the vaults sync by themselves.";
                return;
            }
            _autoSynced = true;
            var r = VaultSync.Merge(_vault, VaultStore.Open(root));
            _status = "Anbernic vault synced: " + r.Message;
        }
        catch (Exception e)
        {
            _status = "Couldn't sync with the Anbernic's vault: " + e.Message;
        }
    }

    // ---------------------------------------------------------------- loading

    public void LoadSave(string path) => LoadSave(path, _game?.SavePath == path ? _game.Reader : null);

    public void LoadSave(string path, string? reader)
    {
        if (_session is { Dirty: true })
        {
            _status = "Save or discard your changes before opening another save.";
            Refresh();
            return;
        }
        if (_table != null)
        {
            if (_tableFor == null)
                _tableFor = path;
            else if (!string.Equals(Path.GetFullPath(_tableFor), Path.GetFullPath(path), StringComparison.Ordinal))
            {
                _table = null;
                _romName = null;
                _tableFor = null;
            }
        }
        try
        {
            _session = SaveSession.Open(path, reader, _table);
            _saveBox = 0;
            _selected = _save!.Party.FirstOrDefault() ?? _save.AllMons.FirstOrDefault();
            _selectedInVault = false;
            _status = $"Opened {Path.GetFileName(path)}";
        }
        catch (Exception e)
        {
            _status = $"Couldn't open {Path.GetFileName(path)}: {e.Message}";
        }
        Refresh();
    }

    public void LoadRom(string path)
    {
        if (_session is { Dirty: true })
        {
            _status = "Save or discard your changes before adding a ROM.";
            Refresh();
            return;
        }
        try
        {
            _table = RomTable.FromRom(path);
            _romName = Path.GetFileNameWithoutExtension(path);
            _tableFor = _save?.Path;
            _status = $"Names now come from {Path.GetFileName(path)}";
            if (_save != null)
            {
                var keep = (_saveBox, Index: SelectedIndex());
                LoadSave(_save.Path);
                _saveBox = keep._saveBox;
                Reselect(keep.Index);
            }
        }
        catch (Exception e)
        {
            _status = $"Couldn't read that ROM: {e.Message}";
        }
        Refresh();
    }

    /// <summary>Selects a mon in the open save: box 0 is the party, slots count from 1.</summary>
    public void Select(int box, int slot) => Reselect((box, slot - 1));

    private (int Box, int Slot)? SelectedIndex()
    {
        if (_save == null || _selected == null || _selectedInVault)
            return null;
        int p = _save.Party.IndexOf(_selected);
        if (p >= 0)
            return (0, p);
        for (int b = 0; b < _save.Boxes.Count; b++)
        {
            int s = Array.IndexOf(_save.Boxes[b].Slots, _selected);
            if (s >= 0)
                return (b + 1, s);
        }
        return null;
    }

    private void Reselect((int Box, int Slot)? at)
    {
        if (_save == null || at is not { } a)
            return;
        if (a.Box == 0 && a.Slot >= 0 && a.Slot < _save.Party.Count)
            _selected = _save.Party[a.Slot];
        else if (a.Box > 0 && a.Box <= _save.Boxes.Count)
        {
            _saveBox = a.Box - 1;
            _selected = _save.Boxes[a.Box - 1].Slots.ElementAtOrDefault(a.Slot);
        }
        _selectedInVault = false;
        Refresh();
    }

    private async Task<string?> PickFile(string title, string kind, string[] patterns)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(kind) { Patterns = patterns }],
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    private static readonly string[] SavePatterns = ["*.sav", "*.srm", "*.sa1", "*.fla", "*.dsv", "*.bin", "*"];

    // ---------------------------------------------------------------- games menu

    public void ShowGames()
    {
        _dialog = GamesDialog;
        Refresh();
    }

    /// <summary>Opens the game last used, if its save is still there; otherwise shows the Games menu.</summary>
    public void OpenLastOrMenu()
    {
        if (_games.LastOpened is { } g && File.Exists(g.SavePath))
            OpenGame(g);
        else
            ShowGames();
    }

    public async void OpenGame(GameEntry g)
    {
        if (_session is { Dirty: true })
        {
            _status = "Save or discard your changes before switching game.";
            CloseDialog();
            return;
        }
        if (g.SavePath == null || !File.Exists(g.SavePath))
        {
            var path = await PickFile($"Where is your {g.Title} save?", "Saves", SavePatterns);
            if (path == null)
                return;
            g.SavePath = path;
        }
        if (g.NeedsRom && (g.RomPath == null || !File.Exists(g.RomPath)))
        {
            var rom = await PickFile($"{g.Title}'s ROM (only read, to name its own Pokémon and moves)", "GBA ROMs", ["*.gba"]);
            if (rom != null)
                g.RomPath = rom;
        }
        _game = g;
        g.LastOpened = DateTime.Now;
        _games.Save();
        _dialog = null;
        _table = null;
        _romName = null;
        _tableFor = g.SavePath;
        if (g.RomPath != null && File.Exists(g.RomPath))
        {
            try
            {
                _table = RomTable.FromRom(g.RomPath);
                _romName = Path.GetFileNameWithoutExtension(g.RomPath);
            }
            catch (Exception e)
            {
                _status = $"Couldn't read the ROM: {e.Message}";
            }
        }
        _session = null;
        _sync = SyncState.NotSetUp;
        LoadSave(g.SavePath, g.Reader);
        CheckDevice(autoGet: true);
    }

    private async void ChangeSave(GameEntry g)
    {
        var path = await PickFile($"Where is your {g.Title} save?", "Saves", SavePatterns);
        if (path == null)
            return;
        g.SavePath = path;
        _games.Save();
        Refresh();
    }

    private async void ChangeRom(GameEntry g)
    {
        var path = await PickFile($"{g.Title}'s ROM", "GBA ROMs", ["*.gba"]);
        if (path == null)
            return;
        g.RomPath = path;
        _games.Save();
        Refresh();
    }

    private Control GamesDialog()
    {
        var groups = new StackPanel { Spacing = 6 };
        void Section(string title, IEnumerable<GameEntry> games)
        {
            var list = games.ToList();
            if (list.Count == 0)
                return;
            var wrap = new WrapPanel { Orientation = Orientation.Horizontal, Width = 4 * 236 };
            foreach (var g in list)
                wrap.Children.Add(GameTile(g));
            groups.Children.Add(T(title.ToUpperInvariant(), 11, FontWeight.Bold, Dim));
            groups.Children.Add(wrap);
        }
        bool Found(GameEntry g) => g.SavePath != null && File.Exists(g.SavePath);
        Section("Your games", _games.Games.Where(Found).OrderByDescending(g => g.LastOpened));
        // Saves exported from an iPhone emulator (Delta…) into iCloud Drive › Boxkeeper Saves.
        var phone = PhoneFolderPath() is { } pf && Directory.Exists(pf)
            ? Directory.GetFiles(pf).Where(f => SavePatterns.Any(x => x != "*" && f.EndsWith(x[1..], StringComparison.OrdinalIgnoreCase)))
                .Where(f => _games.ForSave(f) == null).OrderByDescending(File.GetLastWriteTime).Take(8).ToList()
            : [];
        if (phone.Count > 0)
        {
            var row = new WrapPanel { Orientation = Orientation.Horizontal, Width = 4 * 236 };
            foreach (var f in phone)
            {
                var file = f;
                var b = Btn(Path.GetFileNameWithoutExtension(file), () => { _dialog = null; _game = null; LoadSave(file); Refresh(); }, Cell);
                b.Margin = new Thickness(0, 0, 8, 8);
                row.Children.Add(b);
            }
            groups.Children.Add(T("FROM YOUR IPHONE (ICLOUD DRIVE › BOXKEEPER SAVES)", 11, FontWeight.Bold, Dim));
            groups.Children.Add(row);
        }
        foreach (var kind in GameLibrary.Sections)
            Section(GameLibrary.SectionTitle(kind), _games.Games.Where(g => g.Kind == kind && !Found(g)));
        var s = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                T("Games", 22, FontWeight.Black),
                Wrap("Click a game to open it. The first time, show Boxkeeper where its save is; it remembers after that. " +
                     "You can also drag a save file onto the window.", 13),
                groups,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { Btn("Other save file…", () => { _dialog = null; PickSave(); }, Cell), Btn("Close", CloseDialog, Cell) } },
            },
        };
        return DialogFrame(Accent, new ScrollViewer { MaxHeight = 760, Content = s });
    }

    private Control GameTile(GameEntry g)
    {
        bool known = g.SavePath != null && File.Exists(g.SavePath);
        bool current = _game == g && _session != null;
        var pic = new Image
        {
            Source = g.Mascot > 0 ? Sprites.Mon(new MonRecord { Species = g.Mascot }) : Sprites.Ball(g.NeedsRom ? 5 : 4),
            Width = g.Mascot > 0 ? 68 : 40, Height = g.Mascot > 0 ? 56 : 40,
        };
        RenderOptions.SetBitmapInterpolationMode(pic, BitmapInterpolationMode.HighQuality);
        var info = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = g.Title, FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Text, TextWrapping = TextWrapping.Wrap },
                T(known ? Path.GetFileName(g.SavePath!) : "Locate save…", 11, FontWeight.SemiBold, known ? Green : Amber),
            },
        };
        if (g.NeedsRom)
            info.Children.Add(T(g.RomPath != null ? "ROM: " + Path.GetFileNameWithoutExtension(g.RomPath) : "ROM not set", 11, FontWeight.Normal,
                g.RomPath != null ? Dim : Amber));
        var head = new DockPanel();
        var picBox = new Border { Width = 72, Height = 60, Child = pic };
        DockPanel.SetDock(picBox, Dock.Left);
        head.Children.Add(picBox);
        head.Children.Add(info);

        var links = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        if (known)
            links.Children.Add(SmallLink("Change save", () => ChangeSave(g)));
        if (g.NeedsRom)
            links.Children.Add(SmallLink(g.RomPath != null ? "Change ROM" : "Set ROM", () => ChangeRom(g)));

        var tile = new Border
        {
            Width = 228, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(10),
            CornerRadius = new CornerRadius(12),
            Background = Cell,
            BorderBrush = current ? Selected : Brushes.Transparent,
            BorderThickness = new Thickness(2),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel { Children = { head, links } },
        };
        tile.PointerEntered += (_, _) => tile.Background = CellHover;
        tile.PointerExited += (_, _) => tile.Background = Cell;
        tile.PointerReleased += (_, e) => { if (e.Source is not TextBlock { Tag: "link" }) OpenGame(g); };
        return tile;
    }

    private static Control SmallLink(string text, Action click)
    {
        var t = new TextBlock { Text = text, FontSize = 11, Foreground = Selected, Tag = "link", Cursor = new Cursor(StandardCursorType.Hand), TextDecorations = TextDecorations.Underline };
        t.PointerReleased += (_, e) => { e.Handled = true; click(); };
        return t;
    }

    private async void PickSave()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a Pokémon save",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Saves") { Patterns = ["*.sav", "*.srm", "*.sa1", "*.fla", "*.dsv", "*.bin", "*"] }],
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path)
            LoadSave(path);
    }

    private async void PickRom()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "The hack's ROM (only read, to name its Pokémon and moves)",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("GBA ROMs") { Patterns = ["*.gba"] }],
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path)
            LoadRom(path);
    }

    private MonRecord? _confirmRemove;

    private void RemoveSelected()
    {
        var m = _selected;
        _confirmRemove = null;
        if (m == null)
            return;
        try
        {
            if (_selectedInVault)
            {
                int slot = Array.IndexOf(_vault.Index.Boxes[_vaultBox].Slots, m.Uid);
                if (slot < 0)
                    throw new InvalidOperationException("Couldn't find it in this vault box.");
                _vault.Remove(_vaultBox, slot);
                _status = $"Removed {m.SpeciesName} from the vault (its files are in the released folder).";
            }
            else if (_session != null && SelectedIndex() is ({ } box, var at) && box > 0)
            {
                _session.StageRemove(box - 1, at);
                _status = $"Removed {m.SpeciesName}. Click Save to write it, or Undo.";
            }
            _selected = null;
        }
        catch (Exception e)
        {
            _status = e.Message;
        }
        Refresh();
    }

    private void CopyToVault()
    {
        if (_selected == null || _selectedInVault)
            return;
        try
        {
            var (box, slot, uid) = _vault.Add(_selected);
            _vaultBox = box;
            _status = $"Copied {_selected.SpeciesName} to vault box {box + 1}, slot {slot + 1}. The save was not changed.";
            _selected = _vault.Get(uid);
            _selectedInVault = true;
        }
        catch (Exception e)
        {
            _status = e.Message;
        }
        Refresh();
    }

    /// <summary>Picks the first empty slot (current box first) and shows what putting the mon there means.</summary>
    public void AskPut()
    {
        if (_save == null || _selected == null || !_selectedInVault)
            return;
        var order = Enumerable.Range(0, _save.Boxes.Count).Select(i => (_saveBox + i) % _save.Boxes.Count);
        (int Box, int Slot) at = (-1, -1);
        foreach (var b in order)
        {
            int free = Array.IndexOf(_save.Boxes[b].Slots, null);
            if (free >= 0) { at = (b, free); break; }
        }
        var check = at.Box < 0 ? new PutCheck() : _session!.Check(_selected, at.Box, at.Slot);
        if (at.Box < 0)
            check.Red.Add("Every box in this save is full.");
        _pending = (_selected, at.Box, at.Slot, check);
        var mon = _selected;
        _dialog = () => PutDialog(mon, at.Box, at.Slot, check);
        Refresh();
    }

    public void DoPut()
    {
        if (_pending is not { } p || _session == null)
            return;
        try
        {
            var change = _session.Stage(p.Mon, p.Box, p.Slot, acceptAmber: true);
            _saveBox = p.Box;
            _selected = change.Preview;
            _selectedInVault = false;
            _status = $"{p.Mon.SpeciesName} is in {_save!.Boxes[p.Box].Name}, slot {p.Slot + 1}. Not written yet: click Save to keep it.";
        }
        catch (Exception e)
        {
            _status = e.Message;
        }
        CloseDialog();
    }

    private Control PutDialog(MonRecord m, int box, int slot, PutCheck check)
    {
        var s = new StackPanel { Spacing = 12, Width = 520 };
        var img = new Image { Source = Sprites.Mon(m), Width = 68, Height = 56 };
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { img,
            new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = {
                T($"Put {m.Nickname} in the save?", 20, FontWeight.Black),
                T(check.CanPut ? $"{_save!.GameName}  ·  {_save.Boxes[box].Name}, slot {slot + 1}" : _save!.GameName, 13, FontWeight.Normal, Dim) } } } };
        s.Children.Add(title);

        Control Line(string text, IBrush colour, string tag) => new DockPanel
        {
            Children =
            {
                Pill(tag, colour == Red ? Hex("#5A1E22") : Hex("#4D3A1A"), colour, 11).Also(x => { DockPanel.SetDock(x, Dock.Left); x.Margin = new Thickness(0, 0, 10, 0); x.VerticalAlignment = VerticalAlignment.Top; }),
                Wrap(text, 13, Text),
            },
        };
        foreach (var r in check.Red)
            s.Children.Add(Line(r, Red, "CAN'T"));
        foreach (var a in check.Amber)
            s.Children.Add(Line(a, Amber, "CHANGES"));
        if (check.CanPut && check.Amber.Count == 0)
            s.Children.Add(Wrap("It goes in exactly as it is.", 13, Green));
        if (check.CanPut)
            s.Children.Add(Wrap("Nothing is written until you click Save (the save is backed up then). The vault keeps its copy.", 12));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Btn(check.CanPut ? "Cancel" : "OK", CloseDialog, Cell));
        if (check.CanPut)
            buttons.Children.Add(Btn(check.Amber.Count > 0 ? "Put it in with these changes" : "Put it in", DoPut, Accent));
        s.Children.Add(buttons);

        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#B0080A18")),
            Child = new Border
            {
                Background = PanelBg,
                BorderBrush = check.CanPut ? (check.Amber.Count > 0 ? Amber : Green) : Red,
                BorderThickness = new Thickness(1, 3, 1, 1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(22),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = s,
            },
        };
    }

    /// <summary>Selects a mon in the vault (box and slot from 1).</summary>
    public void SelectVault(int box, int slot)
    {
        _vaultBox = box - 1;
        var uid = _vault.Index.Boxes.ElementAtOrDefault(box - 1)?.Slots.ElementAtOrDefault(slot - 1);
        if (uid != null)
        {
            _selected = _vault.Get(uid);
            _selectedInVault = true;
        }
        Refresh();
    }

    private void CloseDialog()
    {
        _pending = null;
        _dialog = null;
        Refresh();
    }

    private void UndoChange()
    {
        if (_session?.Undo() is { } c)
        {
            _status = $"Took {c.Mon.SpeciesName} back out of box {c.Box + 1}, slot {c.Slot + 1}.";
            if (ReferenceEquals(_selected, c.Preview))
                _selected = null;
        }
        Refresh();
    }

    private void DiscardChanges()
    {
        if (_session == null)
            return;
        int n = _session.Changes.Count;
        _session.Discard();
        _selected = null;
        _status = $"Discarded {n} unsaved change{(n == 1 ? "" : "s")}. The save file wasn't touched.";
        Refresh();
    }

    /// <summary>Writes staged changes (backup first). False if it failed.</summary>
    public bool SaveChanges()
    {
        if (_session == null)
            return true;
        try
        {
            int n = _session.Changes.Count;
            var backup = _session.Commit(_vault.Backups);
            _selected = null;
            _status = $"Saved {n} change{(n == 1 ? "" : "s")} to {Path.GetFileName(_session.Path)}. Backup of the old file: {Path.GetFileName(backup)}.";
            Refresh();
            return true;
        }
        catch (Exception e)
        {
            _status = "Not saved: " + e.Message;
            Refresh();
            return false;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_session is { Dirty: true } && !_closeConfirmed)
        {
            e.Cancel = true;
            _dialog = UnsavedDialog;
            Refresh();
        }
        base.OnClosing(e);
    }

    private Control UnsavedDialog()
    {
        var n = _session!.Changes.Count;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Btn("Cancel", CloseDialog, Cell));
        buttons.Children.Add(Btn("Don't save", () => { _closeConfirmed = true; Close(); }, Cell));
        buttons.Children.Add(Btn("Save", () => { _dialog = null; if (SaveChanges()) { _closeConfirmed = true; Close(); } }, Hex("#1F8A5B")));
        return DialogFrame(Amber, new StackPanel
        {
            Spacing = 12,
            Width = 460,
            Children =
            {
                T($"Save {n} change{(n == 1 ? "" : "s")} to {Path.GetFileName(_session.Path)}?", 20, FontWeight.Black),
                Wrap("If you don't save, the save file stays as it was.", 13),
                buttons,
            },
        });
    }

    public void ShowBackups()
    {
        if (_session == null)
            return;
        _dialog = BackupsDialog;
        Refresh();
    }

    private Control BackupsDialog()
    {
        var save = _session!.View;
        var stem = Path.GetFileNameWithoutExtension(save.Path);
        var list = _vault.Backups.List(save.Game, stem).Take(12).ToList();
        var s = new StackPanel { Spacing = 10, Width = 560 };
        s.Children.Add(T($"Backups of {Path.GetFileName(save.Path)}", 20, FontWeight.Black));
        s.Children.Add(Wrap("Made every time the vault writes this save. Restoring backs up the current file first, so it can be undone too.", 12));
        if (list.Count == 0)
            s.Children.Add(Wrap("No backups yet: the vault hasn't written this save.", 13, Text));
        foreach (var b in list)
        {
            var when = File.GetLastWriteTime(b);
            var row = new DockPanel();
            var btn = Btn("Restore", () => RestoreBackup(b), Cell);
            DockPanel.SetDock(btn, Dock.Right);
            row.Children.Add(btn);
            row.Children.Add(new StackPanel { Children = { T(when.ToString("ddd d MMM yyyy, HH:mm:ss"), 14, FontWeight.SemiBold), T(Path.GetFileName(b), 11, FontWeight.Normal, Dim) } });
            s.Children.Add(new Border { Background = Cell, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8), Child = row });
        }
        s.Children.Add(new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Children = { Btn("Close", CloseDialog, Cell) } });
        return DialogFrame(VaultAccent, new ScrollViewer { MaxHeight = 640, Content = s });
    }

    private void RestoreBackup(string backup)
    {
        var path = _session!.Path;
        try
        {
            _vault.Backups.Restore(backup, path, _session.View.Game);
            _session = null;
            LoadSave(path);
            _status = $"Restored {Path.GetFileName(path)} from {Path.GetFileName(backup)}. The file it replaced was backed up too.";
        }
        catch (Exception e)
        {
            _status = "Couldn't restore: " + e.Message;
        }
        CloseDialog();
    }

    private static Control DialogFrame(IBrush edge, Control content) => new Border
    {
        Background = new SolidColorBrush(Color.Parse("#B0080A18")),
        Child = new Border
        {
            Background = PanelBg,
            BorderBrush = edge,
            BorderThickness = new Thickness(1, 3, 1, 1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(22),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = content,
        },
    };

    // ---------------------------------------------------------------- views

    private void Refresh()
    {
        _top.Child = TopBar();
        _left.Content = SavePanel();
        _middle.Content = Details();
        _right.Content = VaultPanel();
        _overlay.Content = _dialog?.Invoke();
        _overlay.IsVisible = _dialog != null;
    }

    private Control TopBar()
    {
        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new Border
                {
                    Width = 30, Height = 30, CornerRadius = new CornerRadius(15),
                    Background = Accent,
                    Child = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                },
                T("BOXKEEPER", 18, FontWeight.Black),
                T("v" + (typeof(MainWindow).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}" : "?"), 11, FontWeight.SemiBold, Dim),
            },
        };

        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (_save != null)
        {
            chips.Children.Add(Pill(_game != null && _game.SavePath == _save.Path ? _game.Title
                : _save.Game == GameId.Cfru && _romName != null ? $"{_romName}  ·  CFRU" : _save.GameName, Cell));
            chips.Children.Add(Pill($"{_save.Trainer}  ·  ID {_save.Tid:00000}  ·  {_save.PlayTime}", Cell, Dim));
            chips.Children.Add(Pill(_save.ChecksumsOk ? "checksums OK" : "checksum problem", _save.ChecksumsOk ? Hex("#1E4D3A") : Hex("#5A1E22"),
                _save.ChecksumsOk ? Green : Red));
            var flagged = _save.AllMons.Count(m => m.Warnings.Count > 0);
            if (flagged > 0)
                chips.Children.Add(Pill($"{flagged} flagged", Hex("#4D3A1A"), Amber));
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (_session is { Dirty: true } ses)
        {
            buttons.Children.Add(Pill(ses.Changes.Count == 1 ? "1 unsaved change" : $"{ses.Changes.Count} unsaved changes", Hex("#4D3A1A"), Amber));
            buttons.Children.Add(Btn("Undo", UndoChange, Cell));
            buttons.Children.Add(Btn("Discard", DiscardChanges, Cell));
            if (SyncedGame is { } sg && sg.Device() != null)
            {
                buttons.Children.Add(Btn("Save on Mac only", () => { if (SaveChanges()) { _sync = SyncState.MacNewer; Refresh(); } }, Cell));
                buttons.Children.Add(Btn($"Save & send to {DeviceName(sg)}", SaveAndSend, Hex("#1F8A5B")));
            }
            else
                buttons.Children.Add(Btn("Save", () => SaveChanges(), Hex("#1F8A5B")));
        }
        else
        {
            buttons.Children.Add(Btn("Games", ShowGames, Accent));
            buttons.Children.Add(Btn("Pokédex", () => ShowPokedex(), Hex("#E5484D")));
            buttons.Children.Add(Btn("Saves…", () => ShowSaves(), Hex("#1F8A5B")));
            if (Anbernic.Mounted() != null)
                buttons.Children.Add(Btn("Anbernic…", ShowAnbernic, Hex("#7A3FD1")));
            // Only a hack's save needs its ROM (and Games remembers it per game).
            if (_save != null && (_save.Game is GameId.Cfru or GameId.Unbound3ds || _save.Game.EndsWith("-expansion", StringComparison.Ordinal)))
                buttons.Children.Add(Btn(_table != null ? "Hack ROM ✓" : "Hack ROM…", PickRom, Cell));
            if (_session != null)
                buttons.Children.Add(Btn("Backups…", ShowBackups, Cell));
            if (_session != null && Bag.Supported(_session, out _))
                buttons.Children.Add(Btn("Bag…", ShowBag, Cell));
            if (_session != null && _game != null && _game.SavePath == _session.Path)
                buttons.Children.Add(Btn("Device…", ShowDevice, Hex("#2D5BD8")));
        }

        var row = new DockPanel { Margin = new Thickness(20, 14, 20, 4) };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { brand, chips } });

        var status = T(_status, 12, FontWeight.Normal, Dim);
        status.Margin = new Thickness(22, 0, 20, 10);
        return new StackPanel { Children = { row, SyncStrip(), status } };
    }

    /// <summary>A folder as people know it: ~/Boxkeeper, or "iCloud Drive › Boxkeeper Saves".</summary>
    internal static string Friendly(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var icloud = Path.Combine(home, "Library", "Mobile Documents", "com~apple~CloudDocs");
        if (path.StartsWith(icloud, StringComparison.Ordinal))
            return "iCloud Drive" + path[icloud.Length..].Replace("/", " › ");
        return path.StartsWith(home, StringComparison.Ordinal) && home.Length > 1 ? "~" + path[home.Length..] : path;
    }

    private static Control Step(string n, string title, string text) => new DockPanel
    {
        Children =
        {
            new Border { [DockPanel.DockProperty] = Dock.Left, Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Accent,
                Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = n, FontWeight = FontWeight.Black, Foreground = Text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } },
            new StackPanel { Spacing = 2, Children = { T(title, 14, FontWeight.Bold), Wrap(text, 12) } },
        },
    };

    private static Button Btn(string text, Action onClick, IBrush background, bool enabled = true)
    {
        var b = new Button
        {
            Content = T(text, 13, FontWeight.SemiBold),
            Background = background,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 8),
            IsEnabled = enabled,
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private Control SavePanel()
    {
        var stack = new StackPanel { Spacing = 14, Width = Cols * (CellW + 4) + 36 };
        if (_save == null)
        {
            stack.Children.Add(Card(new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    T("Welcome to Boxkeeper", 20, FontWeight.Black),
                    Step("1", "Open a save", "Choose Games, or drag a save file onto this window. Boxkeeper remembers where it is after that."),
                    Step("2", "Move your Pokémon", "Copy any Pokémon into the vault on the right, then put it into another game. " +
                         "Edit, add legal Pokémon and events, or fill a living dex."),
                    Step("3", "Save", "Nothing changes until you press Save, and the old save is backed up first."),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
                        Children = { Btn("Games", ShowGames, Accent), Btn("Other save file…", PickSave, Cell) } },
                },
            }, pad: 20));
            stack.Children.Add(Card(new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    T("Where's my save?", 15, FontWeight.Bold),
                    Wrap("Analogue Pocket: Saves/gba/common on its SD card.  EverDrive: the SAVE folder.  " +
                         "Anbernic (Knulli): saves/gba, or choose Anbernic… when its share is connected.  " +
                         "Mac emulators: OpenEmu (File › Show in Finder on a save state) or mGBA (next to the ROM).", 12),
                    Wrap("iPhone (Delta): touch and hold the game, Export Save File, and save it to iCloud Drive › Boxkeeper Saves. " +
                         "Open it here, save, then in Delta choose Import Save File. See Saves… to keep every copy in step.", 12),
                },
            }, pad: 20));
            return stack;
        }

        stack.Children.Add(SectionTitle("PARTY", Accent, $"{_save.Party.Count}/6"));
        var party = new UniformGrid { Columns = 6, Rows = 1 };
        for (int i = 0; i < 6; i++)
            party.Children.Add(MonCell(i < _save.Party.Count ? _save.Party[i] : null, false));
        stack.Children.Add(Card(party, pad: 14));

        if (_save.Boxes.Count > 0)
        {
            var box = _save.Boxes[Math.Clamp(_saveBox, 0, _save.Boxes.Count - 1)];
            stack.Children.Add(SectionTitle("IN THE SAVE", Accent, $"{_save.Boxes.Sum(b => b.Count)} stored"));
            stack.Children.Add(BoxCard(box.Name, box.Count, _saveBox, _save.Boxes.Count, box.Slots, false,
                d => { _saveBox = (_saveBox + d + _save.Boxes.Count) % _save.Boxes.Count; Refresh(); }, Accent));
        }

        stack.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { Btn("+  New Pokémon…", NewPokemon, Cell) } });
        if (_save.Notes.Count > 0)
            stack.Children.Add(Wrap(string.Join("\n", _save.Notes), 11));
        return stack;
    }

    private Control VaultPanel()
    {
        var stack = new StackPanel { Spacing = 14, Width = Cols * (CellW + 4) + 36 };
        var boxes = _vault.Index.Boxes;
        int total = _vault.Occupied().Count();
        stack.Children.Add(SectionTitle("VAULT", VaultAccent, $"{total} kept"));
        _vaultBox = Math.Clamp(_vaultBox, 0, boxes.Count - 1);
        var vb = boxes[_vaultBox];
        var mons = vb.Slots.Select(uid => uid == null ? null : _vault.Get(uid)).ToArray();
        stack.Children.Add(BoxCard(vb.Name, mons.Count(m => m != null), _vaultBox, boxes.Count, mons, true,
            d => { _vaultBox = (_vaultBox + d + boxes.Count) % boxes.Count; Refresh(); }, VaultAccent));
        var sort = new ComboBox { ItemsSource = new[] { "Sort the vault by…", "Pokédex number", "Name", "Level (highest first)", "Game it came from" }, SelectedIndex = 0 };
        sort.SelectionChanged += (_, _) =>
        {
            if (sort.SelectedIndex <= 0)
                return;
            var by = (VaultSort)(sort.SelectedIndex - 1);
            try
            {
                _vault.Sort(by);
                _vaultBox = 0;
                _status = $"Sorted the whole vault by {sort.SelectedItem?.ToString()?.ToLowerInvariant()}. The old order is backed up in backups/vault.";
            }
            catch (Exception e) { _status = e.Message; }
            Refresh();
        };
        if (total > 1)
            stack.Children.Add(sort);
        stack.Children.Add(Wrap($"Kept in {Friendly(_vault.Root)}. Every change is backed up first.", 11));
        stack.Children.Add(Btn("Vault folder… (share it through iCloud or Dropbox)", ShowVaultFolder, Cell));
        stack.Children.Add(Btn("Vault safety… (check, backups, history)", ShowVaultSafety, Cell));
        return stack;
    }

    private static Control SectionTitle(string text, IBrush accent, string right)
    {
        var d = new DockPanel { Margin = new Thickness(4, 0) };
        var r = T(right, 12, FontWeight.Normal, Dim);
        DockPanel.SetDock(r, Dock.Right);
        d.Children.Add(r);
        d.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { new Border { Width = 4, Height = 16, CornerRadius = new CornerRadius(2), Background = accent }, T(text, 13, FontWeight.Bold) },
        });
        return d;
    }

    private Control BoxCard(string name, int count, int index, int boxes, MonRecord?[] slots, bool inVault, Action<int> turn, IBrush accent)
    {
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 10) };
        var prev = Arrow("◀", () => turn(-1));
        var next = Arrow("▶", () => turn(1));
        var title = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Text, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = $"box {index + 1} of {boxes}  ·  {count}/30", FontSize = 11, Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center },
            },
        };
        Grid.SetColumn(prev, 0);
        Grid.SetColumn(title, 1);
        Grid.SetColumn(next, 2);
        header.Children.Add(prev);
        header.Children.Add(title);
        header.Children.Add(next);

        var grid = new UniformGrid { Columns = Cols, Rows = Rows };
        for (int i = 0; i < Cols * Rows; i++)
            grid.Children.Add(MonCell(i < slots.Length ? slots[i] : null, inVault, inVault ? -1 : index, i));

        return new Border
        {
            Background = PanelBg,
            BorderBrush = PanelEdge,
            BorderThickness = new Thickness(1, 3, 1, 1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14),
            Child = new StackPanel { Children = { header, grid } },
        }.WithTopEdge(accent);
    }

    private static Button Arrow(string glyph, Action click)
    {
        var b = new Button
        {
            Content = T(glyph, 14, FontWeight.Bold),
            Background = Cell,
            CornerRadius = new CornerRadius(10),
            Width = 40,
            Height = 36,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        b.Click += (_, _) => click();
        return b;
    }

    private Control MonCell(MonRecord? m, bool inVault, int box = -1, int slot = -1)
    {
        bool selected = m != null && ReferenceEquals(m, _selected) || (m != null && inVault && _selectedInVault && m.Uid == _selected?.Uid);
        bool pending = !inVault && box >= 0 && _session?.IsPending(box, slot) == true;
        var cell = new Border
        {
            Width = CellW,
            Height = CellH,
            Margin = new Thickness(2),
            CornerRadius = new CornerRadius(10),
            Background = m == null ? CellEmpty : Cell,
            BorderBrush = selected ? Selected : pending ? Green : Brushes.Transparent,
            BorderThickness = new Thickness(2),
        };
        if (m == null)
            return cell;
        if (pending)
            ToolTip.SetTip(cell, "Not saved yet");

        var g = new Grid();
        var img = new Image { Source = Sprites.Mon(m), Width = 68, Height = 56, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapInterpolationMode(img, BitmapInterpolationMode.HighQuality);
        g.Children.Add(img);
        if (img.Source == null)
            g.Children.Add(new TextBlock { Text = "?", FontSize = 24, FontWeight = FontWeight.Black, Foreground = Red,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        if (m.Warnings.Count > 0 || !m.IsKnown)
            g.Children.Add(new Border
            {
                Width = 10, Height = 10, CornerRadius = new CornerRadius(5),
                Background = m.IsKnown ? Amber : Red,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 4, 0),
            });
        if (m.IsShiny)
            g.Children.Add(new TextBlock { Text = "★", FontSize = 12, Foreground = Amber, Margin = new Thickness(5, 2, 0, 0) });
        var legal = LegalityOf(m);
        if (legal is (false, _))
            g.Children.Add(new TextBlock
            {
                Text = "✕", FontSize = 11, FontWeight = FontWeight.Black, Foreground = Red,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(5, 0, 0, 2),
            });
        if (m.HeldItem != 0 || m.NativeHeldItem != 0)
            g.Children.Add(new Border
            {
                Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Hex("#C9D2F0"),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 5, 5),
            });
        cell.Child = g;
        ToolTip.SetTip(cell, $"{m.Nickname} Lv{m.Level}" + (legal is (false, var why) ? $"\nNot legal: {why}" : ""));
        cell.Cursor = new Cursor(StandardCursorType.Hand);
        cell.PointerEntered += (_, _) => { if (!selected) cell.Background = CellHover; };
        cell.PointerExited += (_, _) => { if (!selected) cell.Background = Cell; };
        cell.PointerPressed += (_, _) => { _selected = m; _selectedInVault = inVault; Refresh(); };
        return cell;
    }

    // PKHeX's check is slow enough to notice on a full box, so each Pokémon is checked once per object.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MonRecord, Tuple<(bool, string)?>> LegalityCache = new();

    /// <summary>Legal or not, and why; null when the vault only keeps a summary (hacks and ports).</summary>
    private static (bool Legal, string Why)? LegalityOf(MonRecord m) =>
        LegalityCache.GetValue(m, mon => Tuple.Create(Legality.Check(mon))).Item1;

    // ---------------------------------------------------------------- details

    private Control Details()
    {
        if (_selected is not { } m)
            return Card(new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children = { T("Pick a Pokémon to see it here", 15, FontWeight.Normal, Dim) },
            }, pad: 24);

        var s = new StackPanel { Spacing = 16 };

        // Header: sprite, names, chips
        var sprite = new Image { Source = Sprites.Mon(m), Width = 112, Height = 100, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapInterpolationMode(sprite, BitmapInterpolationMode.HighQuality);
        var spriteBox = new Border
        {
            Width = 124, Height = 120, CornerRadius = new CornerRadius(14),
            Background = new RadialGradientBrush
            {
                GradientStops = { new GradientStop(Color.Parse("#34427F"), 0), new GradientStop(Color.Parse("#1A2042"), 1) },
            },
            Child = sprite,
        };

        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var shownName = m.Nickname.Length > 0 ? m.Nickname : m.SpeciesName;
        // Long names (CHARMANDER, nicknames of 10, hacks' species) get smaller rather than cut off.
        nameRow.Children.Add(T(shownName, shownName.Length > 10 ? 18 : shownName.Length > 8 ? 21 : 26, FontWeight.Black));
        if (GenderGlyph(m.Gender) is { } gg)
            nameRow.Children.Add(gg);
        if (m.IsShiny)
            nameRow.Children.Add(T("★", 20, FontWeight.Bold, Amber));

        var sub = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (Sprites.Ball(m.Ball) is { } ball)
            sub.Children.Add(new Image { Source = ball, Width = 22, Height = 22 });
        bool nicknamed = !string.Equals(shownName, m.SpeciesName, StringComparison.OrdinalIgnoreCase);
        sub.Children.Add(T($"Lv {m.Level}  ·  #{m.Species:000}{(nicknamed ? " " + m.SpeciesName : "")}", 14, FontWeight.SemiBold, Dim));

        var chips = new WrapPanel { Orientation = Orientation.Horizontal };
        void Chip(string t, IBrush bg, IBrush? fg = null) { var p = Pill(t, bg, fg); p.Margin = new Thickness(0, 0, 6, 6); chips.Children.Add(p); }
        Chip(_selectedInVault ? "In the vault" : "In the save", _selectedInVault ? Hex("#2E2766") : Hex("#4A1F2A"), _selectedInVault ? Hex("#B7AEFF") : Hex("#FFB3B1"));
        Chip($"from {OriginName(m.Origin)}", Cell, Dim);
        if (m.IsEgg) Chip("Egg", Cell);
        if (!m.ChecksumOk) Chip("bad checksum", Hex("#5A1E22"), Red);
        switch (LegalityOf(m))
        {
            case (true, _): Chip("Legal", Hex("#1F4A33"), Green); break;
            case (false, _): Chip("Not legal", Hex("#5A1E22"), Red); break;
        }

        // Side by side when there's room; the names go under the picture in a narrow window.
        var head = new WrapPanel { Orientation = Orientation.Horizontal, LineSpacing = 8 };
        head.Children.Add(spriteBox);
        head.Children.Add(new StackPanel
        {
            Margin = new Thickness(14, 2, 0, 0),
            MaxWidth = 228,   // so the chips wrap under the name and it all fits beside the picture
            Spacing = 6,
            Children = { nameRow, sub, chips },
        });
        s.Children.Add(head);

        // Facts
        var facts = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
        void Fact(int r, int c, string label, Control value)
        {
            var sp = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 12, 10), Children = { T(label.ToUpperInvariant(), 10, FontWeight.Bold, Dim), value } };
            Grid.SetRow(sp, r);
            Grid.SetColumn(sp, c);
            facts.Children.Add(sp);
        }
        Fact(0, 0, "Nature", T(m.Nature.Length > 0 ? m.Nature : "?", 14, FontWeight.SemiBold));
        Fact(0, 1, "Ability", T(AbilityName(m), 14, FontWeight.SemiBold));
        var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (Sprites.Item(m.HeldItem) is { } ib)
            item.Children.Add(new Image { Source = ib, Width = 24, Height = 24 });
        item.Children.Add(T(m.NativeHeldItem == 0 && m.HeldItem == 0 ? "none" : m.HeldItemName, 14, FontWeight.SemiBold,
            m.HeldItem == 0 && m.NativeHeldItem != 0 ? Amber : null));
        Fact(1, 0, "Held item", item);
        Fact(1, 1, "Trainer", T($"{m.OtName}  {m.Tid:00000}", 14, FontWeight.SemiBold, m.OtGender == "F" ? Female : Male));
        Fact(2, 0, "Met", T(m.MetLevel > 0 ? $"Lv {m.MetLevel}" : "hatched or traded (Lv 0)", 14, FontWeight.SemiBold));
        Fact(2, 1, "Friendship", T($"{m.Friendship}", 14, FontWeight.SemiBold));
        s.Children.Add(facts);
        if (LegalityOf(m) is (false, var why))
            s.Children.Add(Wrap("Not legal: " + (Legality.Problems(m) is { Count: > 0 } all ? string.Join("\n", all) : why), 13, Red));

        // Moves
        s.Children.Add(T("MOVES", 10, FontWeight.Bold, Dim));
        var moves = new UniformGrid { Columns = 2 };
        for (int i = 0; i < 4; i++)
        {
            var mv = i < m.Moves.Count ? m.Moves[i] : null;
            var onlyHere = mv != null && mv.Move == 0;
            var pill = new Border
            {
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(12, 9),
                CornerRadius = new CornerRadius(10),
                Background = mv == null ? CellEmpty : onlyHere ? Hex("#4D3A1A") : Cell,
                BorderBrush = onlyHere ? Amber : Brushes.Transparent,
                BorderThickness = new Thickness(1),
            };
            var row = new DockPanel();
            if (mv != null)
            {
                var pp = T($"PP {mv.Pp}", 11, FontWeight.Normal, Dim);
                DockPanel.SetDock(pp, Dock.Right);
                row.Children.Add(pp);
            }
            row.Children.Add(T(mv?.Name ?? "—", 14, FontWeight.SemiBold, onlyHere ? Amber : mv == null ? Dim : null));
            pill.Child = row;
            if (onlyHere)
                ToolTip.SetTip(pill, "This move exists only in this game. It's kept as it is, and flagged if you move the Pokémon elsewhere.");
            moves.Children.Add(pill);
        }
        s.Children.Add(moves);

        // IVs / EVs
        s.Children.Add(StatsBlock(m));

        // Flags
        if (m.Warnings.Count > 0)
        {
            var flags = new StackPanel { Spacing = 4 };
            flags.Children.Add(T("FLAGS", 10, FontWeight.Bold, Amber));
            foreach (var w in m.Warnings)
                flags.Children.Add(Wrap("• " + w, 12, Amber));
            s.Children.Add(new Border
            {
                Background = Hex("#2E2614"),
                BorderBrush = Hex("#6B5220"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12),
                Child = flags,
            });
        }

        // Actions
        // Wraps onto a second row when the window is narrow, instead of cutting the last button off.
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8 };
        bool staged = _session?.Changes.Any(c => ReferenceEquals(c.Preview, m)) == true;
        if (staged)
            actions.Children.Add(Pill("Not saved yet: click Save at the top", Hex("#1E4D3A"), Green));
        else if (!_selectedInVault)
            actions.Children.Add(Btn("Copy to vault  ▶", CopyToVault, VaultAccent));
        else if (_save != null)
            actions.Children.Add(Btn("◀  Put in save", AskPut, Accent));
        actions.Children.Add(Btn("Edit…", EditSelected, Cell));
        if (!staged && !m.IsEgg)
            actions.Children.Add(Btn("Share…", () => ShowShare(m), Cell));
        if (!staged && (_selectedInVault || SelectedIndex() is ({ } bx, _) && bx > 0))
            actions.Children.Add(_confirmRemove == m
                ? Btn("Click again to remove", RemoveSelected, Red)
                : Btn("Remove…", () => { _confirmRemove = m; _status = _selectedInVault
                    ? "Remove from the vault? Its files move to the vault's released folder, nothing is deleted. Click again to confirm."
                    : "Remove from the save? Nothing is written until you click Save (the save is backed up first). Click again to confirm."; Refresh(); }, Cell));
        s.Children.Add(actions);

        return Card(new ScrollViewer { Content = s }, pad: 20);
    }

    private static Control StatsBlock(MonRecord m)
    {
        // Records keep HP, Atk, Def, Spe, SpA, SpD; show the familiar order.
        (string Name, int I)[] order = [("HP", 0), ("Atk", 1), ("Def", 2), ("SpA", 4), ("SpD", 5), ("Spe", 3)];
        var pi = Gen3Mon.Personal(m.Species, m.Form);
        int[] bases = pi == null ? new int[6] : [pi.HP, pi.ATK, pi.DEF, pi.SPE, pi.SPA, pi.SPD];

        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("44,36,*,64") };
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        AddCell(g, 0, 0, T("STATS", 10, FontWeight.Bold, Dim));
        AddCell(g, 0, 1, T("BASE", 10, FontWeight.Bold, Dim));
        AddCell(g, 0, 2, T("IV", 10, FontWeight.Bold, Dim));
        AddCell(g, 0, 3, T("EV", 10, FontWeight.Bold, Dim));
        for (int r = 0; r < 6; r++)
        {
            var (name, i) = order[r];
            g.RowDefinitions.Add(new RowDefinition(new GridLength(24)));
            AddCell(g, r + 1, 0, T(name, 12, FontWeight.SemiBold));
            AddCell(g, r + 1, 1, T(bases[i] > 0 ? bases[i].ToString() : "?", 12, FontWeight.Normal, Dim));
            int iv = m.Ivs.ElementAtOrDefault(i);
            var bar = new Grid { ColumnDefinitions = new ColumnDefinitions($"{Math.Max(iv, 0.01)}*,{Math.Max(31 - iv, 0.01)}*"), Height = 8, Margin = new Thickness(0, 0, 10, 0) };
            var fill = new Border { CornerRadius = new CornerRadius(4), Background = iv == 31 ? Green : Selected };
            var rest = new Border { CornerRadius = new CornerRadius(4), Background = CellEmpty };
            Grid.SetColumn(rest, 1);
            bar.Children.Add(fill);
            bar.Children.Add(rest);
            var ivRow = new DockPanel();
            var ivText = T(iv.ToString(), 12, FontWeight.SemiBold, iv == 31 ? Green : null);
            ivText.Width = 24;
            DockPanel.SetDock(ivText, Dock.Right);
            ivRow.Children.Add(ivText);
            ivRow.Children.Add(bar);
            AddCell(g, r + 1, 2, ivRow);
            AddCell(g, r + 1, 3, T(m.Evs.ElementAtOrDefault(i).ToString(), 12, FontWeight.Normal, Dim));
        }
        return g;
    }

    private static void AddCell(Grid g, int r, int c, Control x)
    {
        Grid.SetRow(x, r);
        Grid.SetColumn(x, c);
        g.Children.Add(x);
    }

    private static Control? GenderGlyph(string g) => g switch
    {
        "M" => T("♂", 20, FontWeight.Bold, Male),
        "F" => T("♀", 20, FontWeight.Bold, Female),
        _ => null,
    };

    private static string AbilityName(MonRecord m)
    {
        if (m.Species == 0)
            return "?";
        var strings = Names.Strings.abilitylist;
        IPersonalInfo? pi = m.AbilitySlot == 2
            ? new IPersonalTable[] { PersonalTable.SV, PersonalTable.LA, PersonalTable.USUM }
                .FirstOrDefault(t => t.IsSpeciesInGame(m.Species))?.GetFormEntry(m.Species, m.Form)
            : Gen3Mon.Personal(m.Species, m.Form);
        if (pi == null)
            return "?";
        int id = pi.GetAbilityAtIndex(Math.Clamp(m.AbilitySlot, 0, pi.AbilityCount - 1));
        var name = id > 0 && id < strings.Length ? strings[id] : "?";
        return m.AbilitySlot == 2 ? name + " (hidden)" : name;
    }

    private string OriginName(string origin) => origin switch
    {
        GameId.Cfru => _romName != null && !_selectedInVault ? _romName : "a CFRU hack",
        _ => GameId.Name(origin),
    };

    private static TextBlock Wrap(string text, double size = 13, IBrush? color = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = color ?? Dim,
        TextWrapping = TextWrapping.Wrap,
    };
}

internal static class BorderExt
{
    public static T Also<T>(this T x, Action<T> f)
    {
        f(x);
        return x;
    }

    public static Border WithTopEdge(this Border b, IBrush edge)
    {
        b.BorderBrush = edge;
        b.BorderThickness = new Thickness(0, 3, 0, 0);
        return b;
    }
}
