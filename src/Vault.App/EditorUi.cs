using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PKHeX.Core;
using Vault.Core;
using static Vault.App.Ui;

namespace Vault.App;

/// <summary>The editor and the injector ("New Pokémon…"): both stage changes that wait for Save.</summary>
public sealed partial class MainWindow
{
    private static readonly Lazy<List<string>> Gen3Species = new(() =>
        Enumerable.Range(1, 386).Select(i => Names.Strings.specieslist[i]).ToList());

    /// <summary>Opens the editor for the selected Pokémon in the open save.</summary>
    public void EditSelected()
    {
        if (_selected == null)
            return;
        if (_selectedInVault)
        {
            _status = "Vault Pokémon can't be edited yet: put it in a save first, or edit it there.";
            Refresh();
            return;
        }
        string why = "Open a save first.";
        if (_session == null || !_session.CanWrite(out why))
        {
            _status = why.Replace("Writing into", "Editing");
            Refresh();
            return;
        }
        if (_session.Locate(_selected) is not { } at)
            return;
        if (at.Box == SaveSession.Party && !_session.CanChangeParty)
        {
            _status = "Party Pokémon in this game can't be edited yet: put it in a box in the game and save there, then edit it here.";
            Refresh();
            return;
        }
        var pk = _session.GetPk(at.Box, at.Slot);
        if (pk == null)
            return;
        _dialog = EditorDialog(at.Box, at.Slot, pk);
        Refresh();
    }

    private Func<Control> EditorDialog(int box, int slot, PKM pk)
    {
        // Controls are made once so typing survives re-renders of the page behind.
        var m = _selected!;
        var nick = new TextBox { Text = pk.IsNicknamed ? pk.Nickname : "", Watermark = pk.Nickname, MaxLength = 10, Width = 170 };
        bool foreignMon = pk is PK3 p3 && p3.SpeciesInternal >= IdMap.Foreign;
        int startLevel = foreignMon ? m.Level : pk.CurrentLevel;
        var level = Num(startLevel, 1, 100, 80);
        var friendship = Num(pk.CurrentFriendship, 0, 255, 80);
        var nature = new ComboBox { ItemsSource = Enumerable.Range(0, 25).Select(NatureLabel).ToList(), SelectedIndex = (int)pk.Nature, Width = 220, MaxDropDownHeight = 320 };
        var shiny = new CheckBox { Content = T("Shiny", 13, FontWeight.SemiBold), IsChecked = pk.IsShiny };
        ushort rawItem = pk is PK3 ? BitConverter.ToUInt16(pk.Data[0x22..]) : (ushort)pk.HeldItem;
        // This game's holdable items, by its own names (hacks: read from the ROM / port table).
        var heldByName = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        foreach (var (n, v) in (_session?.Map ?? IdMap.Retail).HeldItems())
            heldByName.TryAdd(heldByName.ContainsKey(n) ? $"{n} (#{v & 0xFFF})" : n, v);
        string itemName = rawItem == 0 ? NoItem
            : heldByName.FirstOrDefault(x => x.Value == rawItem).Key
              ?? (rawItem >= IdMap.Foreign ? $"{m.HeldItemName} (this game's)"
                  : pk.HeldItem < Names.Strings.itemlist.Length ? Names.Strings.itemlist[pk.HeldItem] : $"item #{rawItem}");
        if (itemName != NoItem)
            heldByName.TryAdd(itemName, rawItem);
        var itemNames = new List<string> { NoItem };
        itemNames.AddRange(heldByName.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
        var item = Pick(itemNames, itemName, 220);
        ushort[] cur = [pk.Move1, pk.Move2, pk.Move3, pk.Move4];
        // This game's own moves (hacks: from the ROM / port table), what the species learns first.
        var map = _session?.Map ?? IdMap.Retail;
        var ownMoves = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        foreach (var (n, v) in map.Moves())
            ownMoves.TryAdd(ownMoves.ContainsKey(n) ? $"{n} (#{v & 0xFFF})" : n, v);
        for (int i = 0; i < 4; i++)
            if (cur[i] != 0 && !ownMoves.ContainsValue(cur[i]))
                ownMoves.TryAdd($"{m.Moves.FirstOrDefault(x => x.Native == cur[i] - IdMap.Foreign)?.Name ?? $"move #{cur[i] & 0xFFF}"} (this game's)", cur[i]);
        var moveNames = MoveChoices(ownMoves, map.LevelMoves(m.Species), map.TmMoves(m.Species));
        string MoveLabel(ushort mv) => ownMoves.FirstOrDefault(x => x.Value == mv).Key ?? NoMove;
        var moves = cur.Select(mv => Pick(moveNames, MoveLabel(mv), 220)).ToArray();
        // What each chosen move does: type, physical/special, power, accuracy, PP and the game's own description.
        var moveRows = moves.Select(box =>
        {
            var line = T("", 11, FontWeight.SemiBold, Dim);
            var desc = new TextBlock { FontSize = 11, Foreground = Dim, TextWrapping = TextWrapping.Wrap, MaxWidth = 300 };
            void Show()
            {
                var f = ownMoves.TryGetValue(box.SelectedItem as string ?? "", out var v) ? map.Facts(v) : null;
                line.Text = f?.Line ?? "";
                desc.Text = f?.Description ?? "";
                desc.IsVisible = desc.Text.Length > 0;
            }
            box.SelectionChanged += (_, _) => Show();
            Show();
            return new StackPanel { Spacing = 1, Children = { box, line, desc } };
        }).ToArray();
        string learnNote = map.OwnLearnsets ? "Moves this Pokémon learns in this game (by level, then by TM/HM) come first."
            : IdMap.Retail == map ? "Moves this Pokémon learns by level, then by TM/HM, come first."
            : "Moves it learns in the official games come first (this hack's own lists couldn't be read from its ROM).";
        int[] ivs = [pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPE, pk.IV_SPA, pk.IV_SPD];
        int[] evs = [pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPE, pk.EV_SPA, pk.EV_SPD];
        var ivBoxes = ivs.Select(v => Num(v, 0, 31, 70)).ToArray();
        var evBoxes = evs.Select(v => Num(v, 0, 255, 70)).ToArray();
        var evTotal = T("", 12, FontWeight.Normal, Dim);
        void UpdateTotal()
        {
            int t = evBoxes.Sum(b => (int)(b.Value ?? 0));
            evTotal.Text = $"total {t} / {MonEdit.MaxEvTotal}";
            evTotal.Foreground = t > MonEdit.MaxEvTotal ? Red : Dim;
        }
        foreach (var b in evBoxes)
            b.ValueChanged += (_, _) => UpdateTotal();
        UpdateTotal();
        var problems = new TextBlock { Foreground = Red, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        // Trade evolutions: a tick box per one this species has in its own game (most have none).
        var evolutions = TradeEvolution.Options(pk);
        var evolveBoxes = evolutions.Select(o => new CheckBox
        {
            Content = T(o.ItemName.Length == 0 ? $"Evolve into {o.ToName} (as if traded)"
                : o.Ready ? $"Evolve into {o.ToName} (as if traded; uses its {o.ItemName})"
                : $"Evolve into {o.ToName}: hold a {o.ItemName} first", 13, FontWeight.SemiBold, o.Ready ? null : Dim),
            IsEnabled = o.Ready,
        }).ToList();
        var evolvePanel = new StackPanel { Spacing = 4, IsVisible = evolveBoxes.Count > 0 };
        evolvePanel.Children.AddRange(evolveBoxes);
        foreach (var cb in evolveBoxes)
            cb.IsCheckedChanged += (_, _) => { if (cb.IsChecked == true) foreach (var other in evolveBoxes) if (other != cb) other.IsChecked = false; };

        MonEdit Build()
        {
            var e = new MonEdit
            {
                Nickname = nick.Text ?? "",
                Level = (int)(level.Value ?? 1) is var lv && lv != startLevel ? lv : null,
                Friendship = (int)(friendship.Value ?? 0),
                Ivs = ivBoxes.Select(b => (int)(b.Value ?? 0)).ToArray(),
                Evs = evBoxes.Select(b => (int)(b.Value ?? 0)).ToArray(),
            };
            if (nature.SelectedIndex != (int)pk.Nature)
                e.Nature = (Nature)nature.SelectedIndex;
            if (shiny.IsChecked != pk.IsShiny)
                e.Shiny = shiny.IsChecked == true;
            var itemText = item.SelectedItem as string ?? NoItem;
            if (itemText != itemName)
                e.HeldItemPk = heldByName.TryGetValue(itemText, out var id) ? id : (ushort)0;
            var mv = new List<ushort>();
            foreach (var box in moves)
            {
                var label = box.SelectedItem as string ?? "";
                if (ownMoves.TryGetValue(label, out var own))
                    mv.Add(own);
            }
            e.Moves = mv.ToArray();
            for (int i = 0; i < evolveBoxes.Count; i++)
                if (evolveBoxes[i].IsChecked == true)
                    e.EvolveTo = evolutions[i].To;
            return e;
        }

        void Apply()
        {
            try
            {
                var e = Build();
                var change = _session!.StageEdit(box, slot, e);
                _selected = change.Preview;
                _status = $"Edited {change.Preview.Nickname}. Not written yet: click Save to keep it.";
                CloseDialog();
            }
            catch (Exception ex)
            {
                problems.Text = ex.Message;
            }
        }

        void MaxIvs()
        {
            foreach (var b in ivBoxes)
                b.Value = 31;
        }

        var img = new Image { Source = Sprites.Mon(m), Width = 68, Height = 56 };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { img,
            new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = {
                T($"Edit {m.Nickname}", 20, FontWeight.Black),
                T($"#{m.Species:000} {m.SpeciesName}  ·  {(box == SaveSession.Party ? $"party slot {slot + 1}" : $"{_save!.Boxes[box].Name}, slot {slot + 1}")}", 12, FontWeight.Normal, Dim) } } } };

        var stats = new Grid { ColumnDefinitions = new ColumnDefinitions("50,80,80"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto") };
        void Cell(int r, int c, Control x) { Grid.SetRow(x, r); Grid.SetColumn(x, c); x.Margin = new Thickness(0, 0, 6, 4); stats.Children.Add(x); }
        Cell(0, 1, T("IV", 10, FontWeight.Bold, Dim));
        Cell(0, 2, T("EV", 10, FontWeight.Bold, Dim));
        string[] labels = ["HP", "Atk", "Def", "Spe", "SpA", "SpD"];
        for (int i = 0; i < 6; i++)
        {
            Cell(i + 1, 0, T(labels[i], 12, FontWeight.SemiBold));
            Cell(i + 1, 1, ivBoxes[i]);
            Cell(i + 1, 2, evBoxes[i]);
        }

        var left = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                Field("Nickname (blank = species name)", nick),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { Field("Level", level), Field("Friendship", friendship) } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { Field("Nature", nature), Field(" ", shiny) } },
                Field("Held item", item),
                Field("Moves", new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Left, Children = { moveRows[0], moveRows[1], moveRows[2], moveRows[3], new TextBlock { Text = learnNote, FontSize = 10, Foreground = Dim, TextWrapping = TextWrapping.Wrap, MaxWidth = 300 } } }),
            },
        };
        var right = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                stats,
                evTotal,
                Btn("All IVs 31", MaxIvs, Ui.Cell),
            },
        };
        var cols = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,24,Auto") };
        Grid.SetColumn(right, 2);
        cols.Children.Add(left);
        cols.Children.Add(right);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Btn("Cancel", CloseDialog, Ui.Cell));
        buttons.Children.Add(Btn("Apply", Apply, Accent));

        var content = DialogFrame(Selected, new StackPanel
        {
            Spacing = 14,
            Children =
            {
                header,
                evolvePanel,
                cols,
                Wrap("Nature and shiny live in the PID in Generation 3, so changing them gives it a new PID (same gender). Edits wait for Save.", 11),
                problems,
                buttons,
            },
        });
        return () => content;
    }

    /// <summary>The injector: choose a species and level; it's made as if this save's trainer caught it.</summary>
    public void NewPokemon()
    {
        string why = "Open a save first.";
        if (_session == null || !_session.CanWrite(out why))
        {
            _status = why.Replace("Writing into", "Adding Pokémon to");
            Refresh();
            return;
        }
        var choices = _session.NewSpecies();
        var names = choices.Select(n => Names.SpeciesName(n)).ToList();
        var species = Auto(names, "", "e.g. Bulbasaur", 240);
        var level = Num(5, 1, 100, 90);
        var problems = new TextBlock { Foreground = Red, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        void Create()
        {
            var name = (species.Text ?? "").Trim();
            int idx = names.FindIndex(x => x.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                problems.Text = name.Length == 0 ? "Pick a Pokémon." : $"\"{name}\" isn't in this game.";
                return;
            }
            var free = FreeSlot();
            if (free == null)
            {
                problems.Text = "Every box in this save is full.";
                return;
            }
            try
            {
                var c = _session!.StageNew(choices[idx], (int)(level.Value ?? 5), free.Value.Box, free.Value.Slot);
                _saveBox = free.Value.Box;
                _selected = c.Preview;
                _selectedInVault = false;
                _status = $"Made {c.Preview.SpeciesName} Lv{c.Preview.Level} in {_save!.Boxes[c.Box].Name}, slot {c.Slot + 1}. Edit it if you like; click Save to keep it.";
                var pk = _session.GetPk(c.Box, c.Slot)!;
                _dialog = EditorDialog(c.Box, c.Slot, pk);
                Refresh();
            }
            catch (Exception e)
            {
                problems.Text = e.Message;
            }
        }
        var content = DialogFrame(Accent, new StackPanel
        {
            Spacing = 12,
            Width = 440,
            Children =
            {
                T("New Pokémon", 20, FontWeight.Black),
                Wrap($"Made as if {_save!.Trainer} caught it: their name and ID, a Poké Ball, the moves it knows at that level, random nature and IVs. You can edit it next.", 12),
                Wrap(_session.IsDs ? $"All {choices.Count} Pokémon this game has. Each is made from a real encounter in this generation's games, so it passes PKHeX's legality check (the level is raised if it can't legally be that low)."
                    : choices.Count > 386 ? $"This game has {choices.Count} Pokémon to choose from, newer ones included. Those past #386 get the moves they learn in the newest games, where this game has them." : "Pokémon #1-386, the ones Generation 3 games have.", 12, Dim),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { Field("Pokémon", species), Field("Level", level) } },
                problems,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { Btn("Living dex…", () => ShowLivingDex(), Ui.Cell), Btn("Event Pokémon…", ShowEvents, Ui.Cell), Btn("Cancel", CloseDialog, Ui.Cell), Btn("Create", Create, Accent) } },
            },
        });
        _dialog = () => content;
        Refresh();
    }

    /// <summary>Real Gen 3 distributions (WISHMKR Jirachi, Aura Mew, 10th Anniversary...), made as they were given out.</summary>
    public void ShowEvents()
    {
        string why = "Open a save first.";
        if (_session == null || !_session.CanWrite(out why))
        {
            _status = why.Replace("Writing into", "Adding Pokémon to");
            Refresh();
            return;
        }
        var gifts = Events.For(_session!);
        var search = new TextBox { Watermark = "Search: Jirachi, Aura, 10th, Deoxys…", Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
        var list = new StackPanel { Spacing = 4 };
        var problems = new TextBlock { Foreground = Red, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        EventGift? chosen = null;
        var make = Btn("Put in the save", () => { }, Accent, enabled: false);
        var rows = new List<(EventGift Gift, Border Row)>();

        void Pick(EventGift g)
        {
            chosen = g;
            foreach (var (gift, row) in rows)
                row.Background = gift == g ? Accent : Ui.Cell;
            make.IsEnabled = true;
        }
        foreach (var g in gifts)
        {
            var row = new Border
            {
                Background = Ui.Cell, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 6),
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = {
                    new Image { Source = Sprites.Mon(new MonRecord { Species = g.Species }), Width = 40, Height = 34 },
                    new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { T(g.Title, 13, FontWeight.SemiBold), T(g.Detail, 11, FontWeight.Normal, Dim) } } } },
            };
            var gift = g;
            row.PointerReleased += (_, ev) => { ev.Handled = true; Pick(gift); };
            rows.Add((g, row));
            list.Children.Add(row);
        }
        void Filter()
        {
            var q = (search.Text ?? "").Trim();
            foreach (var (g, row) in rows)
                row.IsVisible = q.Length == 0 || (g.Title + " " + g.Detail + " " + Names.SpeciesName(g.Species)).Contains(q, StringComparison.OrdinalIgnoreCase);
        }
        search.TextChanged += (_, _) => Filter();

        make.Click += (_, _) =>
        {
            if (chosen == null)
                return;
            var free = FreeSlot();
            if (free == null)
            {
                problems.Text = "Every box in this save is full.";
                return;
            }
            try
            {
                var c = _session!.StageEvent(chosen, free.Value.Box, free.Value.Slot);
                _saveBox = free.Value.Box;
                _selected = c.Preview;
                _selectedInVault = false;
                _status = $"Put {chosen.Title} in {_save!.Boxes[c.Box].Name}, slot {c.Slot + 1}. Click Save to keep it.";
                CloseDialog();
            }
            catch (Exception e)
            {
                problems.Text = e.Message;
            }
        };

        var content = DialogFrame(Accent, new StackPanel
        {
            Spacing = 12,
            Width = 560,
            Children =
            {
                T("Event Pokémon", 20, FontWeight.Black),
                Wrap($"The real {(_session.IsDs ? "Mystery Gift distributions this game could receive" : "Generation 3 distributions")} ({gifts.Count}), made exactly as they were given out: their original trainer, ID, level and moves, so they count as genuine events. " +
                     (_session.Map == IdMap.Retail || _session.IsDs ? "" : "This game is a hack, so it gets the same Pokémon but won't treat it as anything special."), 12),
                search,
                new ScrollViewer { Content = list, Height = 420 },
                problems,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { Btn("Cancel", CloseDialog, Ui.Cell), make } },
            },
        });
        _dialog = () => content;
        Refresh();
    }

    private (int Box, int Slot)? FreeSlot()
    {
        if (_save == null)
            return null;
        for (int i = 0; i < _save.Boxes.Count; i++)
        {
            int b = (_saveBox + i) % _save.Boxes.Count;
            int s = Array.IndexOf(_save.Boxes[b].Slots, null);
            if (s >= 0)
                return (b, s);
        }
        return null;
    }

    private static NumericUpDown Num(int value, int min, int max, double width) => new()
    {
        Value = value, Minimum = min, Maximum = max, Increment = 1, FormatString = "0", Width = width,
        ShowButtonSpinner = false,
    };

    private const string NoItem = "none", NoMove = "—", AllMoves = "── every other move ──", TmMoves = "── by TM / HM ──";

    /// <summary>"Relaxed  (+Def, −Spe)": what the nature raises and lowers by 10%.</summary>
    private static string NatureLabel(int n)
    {
        string[] stat = ["Atk", "Def", "Spe", "SpA", "SpD"];
        int up = n / 5, down = n % 5;
        var name = ((Nature)n).ToString();
        return up == down ? $"{name}  (no change)" : $"{name}  (+{stat[up]}, −{stat[down]})";
    }

    /// <summary>Moves for a dropdown: none, then what this species learns by level, then every other move this game has.</summary>
    private static List<string> MoveChoices(Dictionary<string, ushort> all, IReadOnlyList<ushort> learnt, IReadOnlyList<ushort> tms)
    {
        var cmp = StringComparer.OrdinalIgnoreCase;
        var learns = new SortedSet<string>(all.Where(x => learnt.Contains(x.Value)).Select(x => x.Key), cmp);
        var byTm = new SortedSet<string>(all.Where(x => tms.Contains(x.Value) && !learns.Contains(x.Key)).Select(x => x.Key), cmp);
        var list = new List<string> { NoMove };
        list.AddRange(learns);
        if (byTm.Count > 0)
        {
            list.Add(TmMoves);
            list.AddRange(byTm);
        }
        list.Add(AllMoves);
        list.AddRange(all.Keys.Where(x => !learns.Contains(x) && !byTm.Contains(x)).OrderBy(x => x, cmp));
        return list;
    }

    private static ComboBox Pick(List<string> items, string selected, double width)
    {
        var c = new ComboBox { ItemsSource = items, Width = width, MaxDropDownHeight = 320, IsTextSearchEnabled = true };
        c.SelectedItem = items.Contains(selected) ? selected : items[0];
        c.SelectionChanged += (_, _) => { if (c.SelectedItem as string is AllMoves or TmMoves) c.SelectedItem = items[0]; };
        return c;
    }

    private static AutoCompleteBox Auto(List<string> items, string text, string watermark, double width) => new()
    {
        ItemsSource = items, Text = text, Watermark = watermark, Width = width,
        FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1, MaxDropDownHeight = 260,
    };

    private static Control Field(string label, Control input) => new StackPanel
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        Spacing = 3,
        Children = { T(label.ToUpperInvariant(), 10, FontWeight.Bold, Dim), input.Also(x => { x.HorizontalAlignment = HorizontalAlignment.Left; x.Margin = new Thickness(0); }) },
    };
}
