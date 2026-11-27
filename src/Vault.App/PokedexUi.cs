using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Vault.Core;
using static Vault.App.Ui;

namespace Vault.App;

/// <summary>
/// The Pokédex: every Pokémon (national, or a hack's own list read from its ROM, with the
/// hack's types, stats and abilities), lit up where the player has one in the vault or any
/// save in their Games list, and where each one is.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly Lazy<Pokedex> NationalDex = new(Pokedex.National);
    private static readonly Dictionary<string, Pokedex> RomDexes = new();
    private static readonly Dictionary<string, PortTable> RomTables = new();

    private static PortTable RomTableOf(string rom)
    {
        lock (RomTables)
        {
            if (!RomTables.TryGetValue(rom, out var t))
                RomTables[rom] = t = RomTable.FromRom(rom);
            return t;
        }
    }

    private static Pokedex RomDexOf(string rom, string title)
    {
        lock (RomDexes)
        {
            if (!RomDexes.TryGetValue(rom, out var d))
                RomDexes[rom] = d = Pokedex.FromRom(File.ReadAllBytes(rom), RomTableOf(rom), title);
            return d;
        }
    }

    public void ShowPokedex(int source = -1)
    {
        _dialog = PokedexDialog(source);
        Refresh();
    }

    /// <summary>The vault plus every save in the Games list that's on this Mac (the open one as it is now, unsaved changes included).</summary>
    private DexOwnership ScanOwnership()
    {
        var own = new DexOwnership();
        own.AddVault(_vault);
        var openPath = _session?.Path;
        if (_session != null)
            own.AddSave(_session.View, SyncedGame?.Title ?? Path.GetFileName(_session.Path));
        foreach (var g in _games.Games)
        {
            if (g.SavePath == null || g.SavePath == openPath || !File.Exists(g.SavePath))
                continue;
            try
            {
                var table = g.RomPath != null && File.Exists(g.RomPath) ? RomTableOf(g.RomPath) : null;
                own.AddSave(SaveOpener.Open(g.SavePath, g.Reader, table), g.Title);
            }
            catch (Exception)
            {
                // A save that won't open just isn't counted.
            }
        }
        return own;
    }

    private Func<Control> PokedexDialog(int start)
    {
        // Sources: national, then each game in the Games list whose ROM is known.
        var sources = new List<(string Label, Func<Pokedex> Load)> { ("National Pokédex (all 1025)", () => NationalDex.Value) };
        foreach (var g in _games.Games.Where(g => g.RomPath != null && File.Exists(g.RomPath)))
            sources.Add(($"{g.Title} (from its ROM)", () => RomDexOf(g.RomPath!, g.Title)));
        if (_table != null && _game?.RomPath == null && _romName != null && _session != null)
            sources.Add(($"{_romName} (from its ROM)", () => throw new InvalidOperationException("Add this ROM to the game in Games to see its Pokédex.")));

        var source = new ComboBox { ItemsSource = sources.Select(x => x.Label).ToList(), SelectedIndex = 0, Width = 300 };
        if (SyncedGame is { RomPath: not null } cur && sources.FindIndex(x => x.Label.StartsWith(cur.Title + " (")) is var ci and > 0)
            source.SelectedIndex = ci;
        if (start >= 0 && start < sources.Count)
            source.SelectedIndex = start;
        var search = new TextBox { Watermark = "Search name, number or type", Width = 240 };
        var filter = new ComboBox { ItemsSource = new[] { "All", "Have", "Missing" }, SelectedIndex = 0, Width = 120 };
        var count = T("", 13, FontWeight.SemiBold, Dim);
        var note = T("Looking through the vault and your saves…", 12, FontWeight.Normal, Dim);
        var grid = new WrapPanel { Orientation = Orientation.Horizontal };
        var detail = new StackPanel { Spacing = 10, Width = 320 };
        Pokedex dex = NationalDex.Value;
        DexOwnership? own = null;
        DexEntry? picked = null;

        void ShowDetail(DexEntry e)
        {
            picked = e;
            detail.Children.Clear();
            var mon = new MonRecord { Species = (ushort)e.Number };
            detail.Children.Add(new Border { Background = Cell, CornerRadius = new CornerRadius(14), Height = 150,
                Child = new Image { Source = e.Look > 0 ? Sprites.Mon(new MonRecord { Species = (ushort)e.Look }) : null, Width = 136, Height = 112, HorizontalAlignment = HorizontalAlignment.Center } });
            detail.Children.Add(T(e.Name, 22, FontWeight.Black));
            detail.Children.Add(T(e.Number > 0 ? $"#{e.Number:0000}" + (e.NativeId != e.Number ? $"  ·  this game's #{e.NativeId}" : "") : $"this game's #{e.NativeId} (a form)", 12, FontWeight.Normal, Dim));
            var types = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var t in e.Types)
                types.Children.Add(Pill(t, TypeBrush(t), Brushes.White, 12));
            detail.Children.Add(types);

            var stats = new Grid { ColumnDefinitions = new ColumnDefinitions("40,36,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto") };
            string[] labels = ["HP", "Atk", "Def", "SpA", "SpD", "Spe"];
            for (int i = 0; i < 6; i++)
            {
                void Put(Control c, int col) { Grid.SetRow(c, i); Grid.SetColumn(c, col); c.Margin = new Thickness(0, 2); stats.Children.Add(c); }
                Put(T(labels[i], 12, FontWeight.SemiBold, Dim), 0);
                Put(T(e.BaseStats[i].ToString(), 12, FontWeight.Bold), 1);
                Put(new Border { Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                    Width = Math.Max(4, Math.Min(200, e.BaseStats[i] * 200 / 180.0)), Background = e.BaseStats[i] >= 100 ? Green : e.BaseStats[i] >= 60 ? Amber : Red }, 2);
            }
            var total = T($"Total {e.Total}", 12, FontWeight.Bold, Dim);
            Grid.SetRow(total, 6);
            Grid.SetColumnSpan(total, 3);
            stats.Children.Add(total);
            detail.Children.Add(stats);
            if (e.Abilities.Length > 0 || e.HiddenAbility != null)
                detail.Children.Add(Wrap("Abilities: " + string.Join(", ", e.Abilities) + (e.HiddenAbility != null ? $"  ·  hidden: {e.HiddenAbility}" : ""), 12, Text));

            var places = e.Number > 0 && own != null ? own.Of(e.Number) : [];
            detail.Children.Add(T(places.Count == 0 ? "You don't have one yet." : $"You have {places.Count}:", 13, FontWeight.Bold, places.Count == 0 ? Dim : Green));
            foreach (var p in places.Take(12))
                detail.Children.Add(Wrap($"{p.Where}  ·  Lv {p.Mon.Level}{(p.Mon.IsShiny ? "  ★" : "")}" + (p.Mon.Nickname != p.Mon.SpeciesName && p.Mon.Nickname.Length > 0 ? $"  ·  {p.Mon.Nickname}" : ""), 12, Text));
            if (places.Count > 12)
                detail.Children.Add(Wrap($"…and {places.Count - 12} more.", 12));
        }

        void Fill()
        {
            grid.Children.Clear();
            var q = (search.Text ?? "").Trim();
            int have = 0, shown = 0;
            foreach (var e in dex.Entries)
            {
                bool owned = e.Number > 0 && own != null && own.Of(e.Number).Count > 0;
                if (owned)
                    have++;
                if (filter.SelectedIndex == 1 && !owned || filter.SelectedIndex == 2 && owned)
                    continue;
                if (q.Length > 0 && !e.Name.Contains(q, StringComparison.OrdinalIgnoreCase) && e.Number.ToString() != q.TrimStart('#', '0')
                    && !e.Types.Any(t => t.Equals(q, StringComparison.OrdinalIgnoreCase)))
                    continue;
                shown++;
                var tile = new Border
                {
                    Width = 92, Height = 100, Margin = new Thickness(3), CornerRadius = new CornerRadius(10),
                    Background = owned ? Cell : CellEmpty,
                    Opacity = owned || own == null ? 1 : 0.45,
                    Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                    Child = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), Children = {
                        new Image { Source = e.Look > 0 ? Sprites.Mon(new MonRecord { Species = (ushort)e.Look }) : null, Width = 56, Height = 46, HorizontalAlignment = HorizontalAlignment.Center },
                        T(e.Number > 0 ? $"#{e.Number:000}" : "form", 10, FontWeight.Normal, Dim),
                        new TextBlock { Text = e.Name, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Text, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 86, HorizontalAlignment = HorizontalAlignment.Center } } },
                };
                var entry = e;
                tile.PointerReleased += (_, ev) => { ev.Handled = true; ShowDetail(entry); };
                grid.Children.Add(tile);
            }
            int numbered = dex.Entries.Count(x => x.Number > 0);
            count.Text = own == null ? $"{dex.Entries.Count} Pokémon" : $"You have {have} of {numbered}" + (shown != dex.Entries.Count ? $"  ·  showing {shown}" : "");
            ShowDetail(picked != null && dex.Entries.Contains(picked) ? picked : dex.Entries.First());
        }

        void Load()
        {
            try
            {
                dex = sources[Math.Max(0, source.SelectedIndex)].Load();
                note.Text = dex.Source + (own == null ? " Looking through the vault and your saves…" : "");
            }
            catch (Exception e)
            {
                note.Text = e.Message;
                dex = NationalDex.Value;
            }
            picked = null;
            Fill();
        }

        source.SelectionChanged += (_, _) => Load();
        filter.SelectionChanged += (_, _) => Fill();
        search.TextChanged += (_, _) => Fill();
        Load();
        Task.Run(ScanOwnership).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            own = t.IsCompletedSuccessfully ? t.Result : new DexOwnership();
            note.Text = dex.Source + "  Lit up: in your vault or a save in Games.";
            Fill();
        }));

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var close = Btn("Close", CloseDialog, Cell);
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center, Children = {
            T("POKÉDEX", 22, FontWeight.Black), source, search, filter, count } });

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,20,Auto") };
        var scroll = new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var side = new ScrollViewer { Content = detail };
        Grid.SetColumn(side, 2);
        body.Children.Add(scroll);
        body.Children.Add(side);

        var page = new DockPanel { Width = 1240, Height = 760 };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(note, Dock.Bottom);
        note.Margin = new Thickness(0, 8, 0, 0);
        page.Children.Add(header);
        page.Children.Add(note);
        page.Children.Add(body);
        var content = DialogFrame(Hex("#E5484D"), page);
        return () => content;
    }

    private static IBrush TypeBrush(string type) => Hex(type.ToLowerInvariant() switch
    {
        "normal" => "#9FA19F", "fire" => "#E62829", "water" => "#2980EF", "grass" => "#3FA129", "electric" => "#FAC000",
        "ice" => "#3DCEF3", "fighting" => "#FF8000", "poison" => "#9141CB", "ground" => "#915121", "flying" => "#81B9EF",
        "psychic" => "#EF4179", "bug" => "#91A119", "rock" => "#AFA981", "ghost" => "#704170", "dragon" => "#5060E1",
        "dark" => "#624D4E", "steel" => "#60A1B8", "fairy" => "#EF70EF", _ => "#6B6F8E",
    });
}
