using PKHeX.Core;
using SkiaSharp;
using Vault.Core;

namespace Vault.Handheld;

/// <summary>The handheld's editor (moves, level, nature, held item), the long-list picker it uses, the bag, and box copying.</summary>
internal sealed partial class HandheldApp
{
    // ------------------------------------------------------------------ picker (moves, items)

    private sealed record PickRow(string Label, string Sub, ushort Value, bool Header = false);

    private sealed class Picker
    {
        public required string Title { get; init; }
        public required List<PickRow> Rows { get; init; }
        public required Action<ushort> Chosen { get; init; }
        public int Index { get; set; }
        /// <summary>Optional orders Y cycles through (e.g. by number, by name, by generation).</summary>
        public (string Name, Func<List<PickRow>> Rows)[]? Sorts { get; init; }
        public int Sort { get; set; }
        public List<PickRow> Current { get; set; } = [];
    }

    private Picker? _picker;

    private void OpenPicker(string title, List<PickRow> rows, ushort current, Action<ushort> chosen)
    {
        int at = rows.FindIndex(r => !r.Header && r.Value == current);
        _picker = new Picker { Title = title, Rows = rows, Chosen = chosen, Index = at >= 0 ? at : rows.FindIndex(r => !r.Header), Current = rows };
    }

    private void OpenSortedPicker(string title, (string Name, Func<List<PickRow>> Rows)[] sorts, Action<ushort> chosen)
    {
        var rows = sorts[0].Rows();
        _picker = new Picker { Title = title, Rows = rows, Chosen = chosen, Sorts = sorts, Current = rows, Index = rows.FindIndex(r => !r.Header) };
    }

    private static void Resort(Picker p)
    {
        if (p.Sorts is not { Length: > 1 } sorts)
            return;
        ushort keep = p.Current[p.Index].Value;
        p.Sort = (p.Sort + 1) % sorts.Length;
        p.Current = sorts[p.Sort].Rows();
        int at = p.Current.FindIndex(r => !r.Header && r.Value == keep);
        p.Index = at >= 0 ? at : p.Current.FindIndex(r => !r.Header);
    }

    private void PressPicker(Picker p, Btn b)
    {
        int n = p.Current.Count;
        int Step(int from, int d)
        {
            int i = Math.Clamp(from + d, 0, n - 1);
            while (p.Current[i].Header && i + Math.Sign(d) is >= 0 and var nx && nx < n)
                i = nx;
            return p.Current[i].Header ? from : i;
        }
        switch (b)
        {
            case Btn.Up: p.Index = Step(p.Index, -1); break;
            case Btn.Down: p.Index = Step(p.Index, 1); break;
            case Btn.Left: p.Index = Step(p.Index, -PickVisible); break;
            case Btn.Right: p.Index = Step(p.Index, PickVisible); break;
            case Btn.Y: Resort(p); break;
            case Btn.L or Btn.R when p.Current.Any(r => r.Header):
            {
                // Jump to the next / previous group (a generation, say).
                int d = b == Btn.R ? 1 : -1, i = p.Index + d;
                while (i >= 0 && i < n && !p.Current[i].Header) i += d;
                if (b == Btn.L)
                {
                    i--; // the header above this group's first row: go to the group before it
                    while (i >= 0 && !p.Current[i].Header) i--;
                }
                p.Index = Step(Math.Clamp(i, 0, n - 1), 1);
                break;
            }
            case Btn.L or Btn.R:
            {
                // Jump to the next / previous starting letter.
                char Letter(int i) => p.Current[i].Label.Length > 0 ? char.ToUpperInvariant(p.Current[i].Label[0]) : ' ';
                int d = b == Btn.R ? 1 : -1, i = p.Index;
                char cur = Letter(i);
                while (i + d >= 0 && i + d < n && (p.Current[i + d].Header || Letter(i + d) == cur))
                    i += d;
                if (b == Btn.L)
                {
                    if (i + d >= 0) i += d;
                    char c2 = Letter(i);
                    while (i - 1 >= 0 && !p.Current[i - 1].Header && Letter(i - 1) == c2) i--;
                }
                else if (i + d < n) i += d;
                p.Index = p.Current[i].Header ? Step(i, d) : i;
                break;
            }
            case Btn.A:
                _picker = null;
                p.Chosen(p.Current[p.Index].Value);
                break;
            case Btn.B: _picker = null; break;
        }
    }

    private static int PickVisible => Math.Max(3, (H - 84 - 48) / 38);

    private void DrawPicker(SKCanvas c, Picker p)
    {
        c.DrawRect(0, 0, W, H, Paint(new SKColor(0, 0, 0, 170)));
        int x = 40, w = W - 80, y = 46, h = H - 84;
        Fill(c, x, y, w, h, Panel, 12);
        Stroke(c, x, y, w, h, Accent, 12, 2);
        Label(c, p.Title, x + 18, y + 28, 15, Text, bold: true, maxW: w - 200);
        if (p.Sorts is { Length: > 1 } sorts)
            Label(c, $"By {sorts[p.Sort].Name} · Y to change", x + w - 90, y + 28, 12, Gold, right: true);
        Label(c, $"{p.Index + 1}/{p.Current.Count}", x + w - 18, y + 28, 12, Dim, right: true);
        int rowH = 38;
        int first = Math.Clamp(p.Index - PickVisible / 2, 0, Math.Max(0, p.Current.Count - PickVisible));
        for (int i = first; i < Math.Min(p.Current.Count, first + PickVisible); i++)
        {
            var r = p.Current[i];
            int ry = y + 40 + (i - first) * rowH;
            if (r.Header)
            {
                Label(c, r.Label.ToUpperInvariant(), x + 18, ry + 24, 11, Gold, bold: true);
                continue;
            }
            bool sel = i == p.Index;
            Fill(c, x + 10, ry, w - 20, rowH - 4, sel ? PanelHi : Panel, 6);
            if (sel)
                Stroke(c, x + 10, ry, w - 20, rowH - 4, Accent, 6, 2);
            Label(c, r.Label, x + 20, ry + (r.Sub.Length > 0 ? 16 : 23), 14, Text, bold: true, maxW: w - 40);
            if (r.Sub.Length > 0)
                Label(c, r.Sub, x + 20, ry + 30, 11, Dim, maxW: w - 40);
        }
    }

    // ------------------------------------------------------------------ editor

    private sealed class Editor
    {
        public required int Box { get; init; }
        public required int Slot { get; init; }
        public required MonRecord Mon { get; init; }
        public required int StartLevel { get; init; }
        public required int StartNature { get; init; }
        public required ushort StartItem { get; init; }
        public required bool StartShiny { get; init; }
        public required int StartFriendship { get; init; }
        public bool Shiny { get; set; }
        public int Friendship { get; set; }
        public required ushort[] StartMoves { get; init; }
        public required int[] StartEvs { get; init; }
        public required int[] StartIvs { get; init; }
        public int[] Ivs { get; set; } = new int[6];
        public int[] Evs { get; set; } = new int[6];
        public required bool Foreign { get; init; }
        public int Level { get; set; }
        public int Nature { get; set; }
        public ushort Item { get; set; }
        public ushort[] Moves { get; set; } = new ushort[4];
        public required string StartName { get; init; }
        public string Name { get; set; } = "";
        public int Row { get; set; }
        public bool Changed => Name != StartName || Level != StartLevel || Nature != StartNature || Item != StartItem || Shiny != StartShiny || Friendship != StartFriendship || !Moves.SequenceEqual(StartMoves) || !Evs.SequenceEqual(StartEvs) || !Ivs.SequenceEqual(StartIvs);
    }

    private Editor? _editor;
    private const int RowName = 0, RowLevel = 1, RowNature = 2, RowShiny = 3, RowFriend = 4, RowItem = 5, RowIvs = 6, RowEvs = 7, RowMove = 8, RowDone = 12;
    /// <summary>EV order as MonEdit takes them.</summary>
    private static readonly string[] EvNames = ["HP", "Attack", "Defense", "Speed", "Sp. Atk", "Sp. Def"];

    /// <summary>The EV screen opened from the editor's EVs row: six stats and Done.</summary>
    private sealed class EvScreen { public required Editor E { get; init; } public bool Ivs { get; init; } public int Row { get; set; } public int[] Values => Ivs ? E.Ivs : E.Evs; }
    private EvScreen? _evs;

    private void OpenEditor()
    {
        var s = _session!;
        int box = _box < 0 ? SaveSession.Party : _box;
        var m = Selected();
        if (m == null || m.IsEgg)
            return;
        if (!s.CanWrite(out var why))
        {
            Ask("Can't edit this save", why, ("OK", () => { }));
            return;
        }
        if (box == SaveSession.Party && !s.CanChangeParty)
        {
            Ask("Can't edit the party here", "Party Pokémon in this game can't be edited yet: put it in a box in the game, save there, then edit it here.", ("OK", () => { }));
            return;
        }
        var pk = s.GetPk(box, _cursor);
        if (pk == null)
            return;
        bool foreign = pk is PK3 p3 && p3.SpeciesInternal >= IdMap.Foreign;
        ushort item = pk is PK3 ? BitConverter.ToUInt16(pk.Data[0x22..]) : (ushort)pk.HeldItem;   // Gen 3: as PK space stores it
        ushort[] moves = [pk.Move1, pk.Move2, pk.Move3, pk.Move4];
        int[] ivs = [pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPE, pk.IV_SPA, pk.IV_SPD];
        int[] evs = [pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPE, pk.EV_SPA, pk.EV_SPD];
        _editor = new Editor
        {
            Box = box, Slot = _cursor, Mon = m, Foreign = foreign,
            StartName = m.Nickname.Length > 0 ? m.Nickname : m.SpeciesName, Name = m.Nickname.Length > 0 ? m.Nickname : m.SpeciesName,
            StartLevel = foreign ? m.Level : pk.CurrentLevel, StartNature = (int)pk.Nature, StartItem = item, StartMoves = moves,
            StartShiny = pk.IsShiny, Shiny = pk.IsShiny, StartFriendship = pk.CurrentFriendship, Friendship = pk.CurrentFriendship,
            Level = foreign ? m.Level : pk.CurrentLevel, Nature = (int)pk.Nature, Item = item, Moves = moves.ToArray(), StartEvs = evs, Evs = evs.ToArray(), StartIvs = ivs, Ivs = ivs.ToArray(),
        };
    }

    private void PressEditor(Editor e, Btn b)
    {
        switch (b)
        {
            case Btn.Up: e.Row = (e.Row + RowDone) % (RowDone + 1); break;
            case Btn.Down: e.Row = (e.Row + 1) % (RowDone + 1); break;
            case Btn.Left or Btn.Right or Btn.L or Btn.R:
            {
                int d = b switch { Btn.Left => -1, Btn.Right => 1, Btn.L => -10, _ => 10 };
                if (e.Row == RowLevel && !e.Foreign)
                    e.Level = Math.Clamp(e.Level + d, 1, 100);
                else if (e.Row == RowNature && !e.Foreign)
                    e.Nature = ((e.Nature + Math.Sign(d)) % 25 + 25) % 25;
                else if (e.Row == RowShiny && !e.Foreign)
                    e.Shiny = !e.Shiny;
                else if (e.Row == RowFriend)
                    e.Friendship = b is Btn.L or Btn.R ? (d > 0 ? 255 : 0) : Math.Clamp(e.Friendship + d * 5, 0, 255);
                break;
            }
            case Btn.Y when e.Row >= RowMove && e.Row < RowDone:
                e.Moves[e.Row - RowMove] = 0;
                break;
            case Btn.A when e.Row == RowShiny && !e.Foreign:
                e.Shiny = !e.Shiny;
                break;
            case Btn.A when e.Row == RowName:
                _kbd = new Keyboard { E = e, Text = e.Name };
                break;
            case Btn.A when e.Row is RowEvs or RowIvs:
                _evs = new EvScreen { E = e, Ivs = e.Row == RowIvs };
                break;
            case Btn.A when e.Row == RowItem:
                OpenPicker("Held item", ItemRows(), e.Item, v => e.Item = v);
                break;
            case Btn.A when e.Row >= RowMove && e.Row < RowDone:
            {
                int i = e.Row - RowMove;
                OpenPicker($"Move {i + 1}", MoveRows(e.Mon, e.Moves[i]), e.Moves[i], v => e.Moves[i] = v);
                break;
            }
            case Btn.A or Btn.Start:
                FinishEdit(e);
                break;
            case Btn.B:
                if (e.Changed)
                    Ask("Drop these edits?", "Nothing has been changed in the save.", ("Keep editing", () => { }), ("Drop them", () => _editor = null));
                else
                    _editor = null;
                break;
        }
    }

    private void FinishEdit(Editor e)
    {
        if (!e.Changed)
        {
            _editor = null;
            return;
        }
        var edit = new MonEdit();
        if (e.Name != e.StartName) edit.Nickname = e.Name;
        if (e.Level != e.StartLevel) edit.Level = e.Level;
        if (e.Nature != e.StartNature) edit.Nature = (Nature)e.Nature;
        if (e.Item != e.StartItem) edit.HeldItemPk = e.Item;
        if (e.Shiny != e.StartShiny) edit.Shiny = e.Shiny;
        if (e.Friendship != e.StartFriendship) edit.Friendship = e.Friendship;
        if (!e.Evs.SequenceEqual(e.StartEvs)) edit.Evs = e.Evs.ToArray();
        if (!e.Ivs.SequenceEqual(e.StartIvs)) edit.Ivs = e.Ivs.ToArray();
        if (!e.Moves.SequenceEqual(e.StartMoves))
        {
            // Keep the moves in order without gaps.
            edit.Moves = e.Moves.Where(v => v != 0).Concat(Enumerable.Repeat((ushort)0, 4)).Take(4).ToArray();
        }
        try
        {
            _session!.StageEdit(e.Box, e.Slot, edit);
            _editor = null;
            _status = $"{e.Mon.SpeciesName} edited. Press Start to save it to the card.";
        }
        catch (Exception ex)
        {
            Ask("Can't make that edit", ex.Message, ("OK", () => { }));
        }
    }

    private List<PickRow> MoveRows(MonRecord m, ushort current)
    {
        var map = _session!.Map;
        var all = new List<(string Name, ushort Pk)>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (n, v) in map.Moves())
            all.Add((names.Add(n) ? n : $"{n} (#{v & 0xFFF})", v));
        if (current != 0 && all.All(x => x.Pk != current))
            all.Add((m.Moves.FirstOrDefault(x => x.Native == current - IdMap.Foreign)?.Name ?? $"move #{current & 0xFFF}", current));
        var learnt = map.LevelMoves(m.Species).ToHashSet();
        var tms = map.TmMoves(m.Species).ToHashSet();
        PickRow Row((string Name, ushort Pk) x)
        {
            MoveFacts? f = null;
            try { f = map.Facts(x.Pk); } catch (Exception) { }
            return new PickRow(x.Name, f?.Line ?? "", x.Pk);
        }
        var cmp = StringComparer.OrdinalIgnoreCase;
        var rows = new List<PickRow> { new("— no move —", "", 0) };
        var lv = all.Where(x => learnt.Contains(x.Pk)).OrderBy(x => x.Name, cmp).ToList();
        var tm = all.Where(x => tms.Contains(x.Pk) && !learnt.Contains(x.Pk)).OrderBy(x => x.Name, cmp).ToList();
        if (lv.Count > 0)
        {
            rows.Add(new PickRow(map.OwnLearnsets ? "Learns by level in this game" : "Learns by level", "", 0, true));
            rows.AddRange(lv.Select(Row));
        }
        if (tm.Count > 0)
        {
            rows.Add(new PickRow("By TM / HM", "", 0, true));
            rows.AddRange(tm.Select(Row));
        }
        rows.Add(new PickRow("Every other move", "", 0, true));
        rows.AddRange(all.Where(x => !learnt.Contains(x.Pk) && !tms.Contains(x.Pk)).OrderBy(x => x.Name, cmp).Select(Row));
        return rows;
    }

    private List<PickRow> ItemRows()
    {
        var rows = new List<PickRow> { new("— nothing —", "", 0) };
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (n, v) in _session!.Map.HeldItems().OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            rows.Add(new PickRow(names.Add(n) ? n : $"{n} (#{v & 0xFFF})", "", v));
        return rows;
    }

    private string MoveName(Editor e, ushort v)
    {
        if (v == 0)
            return "—";
        foreach (var (n, pk) in _session!.Map.Moves())
            if (pk == v)
                return n;
        return e.Mon.Moves.FirstOrDefault(x => x.Native == v - IdMap.Foreign)?.Name ?? $"move #{v & 0xFFF}";
    }

    private string ItemName(Editor e, ushort v)
    {
        if (v == 0)
            return "nothing";
        foreach (var (n, pk) in _session!.Map.HeldItems())
            if (pk == v)
                return n;
        return v == e.StartItem && e.Mon.HeldItemName.Length > 0 ? e.Mon.HeldItemName : $"item #{v & 0xFFF}";
    }

    private static string NatureLabel(int n)
    {
        string[] stat = ["Atk", "Def", "Spe", "SpA", "SpD"];
        int up = n / 5, down = n % 5;
        return up == down ? $"{(Nature)n}  (no change)" : $"{(Nature)n}  (+{stat[up]}, −{stat[down]})";
    }

    private void DrawEditor(SKCanvas c, Editor e)
    {
        Fill(c, 10, 50, W - 20, H - 90, Panel, 10);
        Sprite(c, e.Mon, 24, 54, 78, 64);
        string name = e.Mon.Nickname.Length > 0 ? e.Mon.Nickname : e.Mon.SpeciesName;
        Label(c, $"Editing {name}", 120, 80, 18, Text, bold: true);
        var types = "";
        try { types = _session!.Map.Types(e.Mon); } catch (Exception) { }
        Label(c, $"#{e.Mon.Species:000} {e.Mon.SpeciesName}" + (types.Length > 0 ? $" · {types}" : "") + (e.Box == SaveSession.Party ? " · party" : ""), 120, 102, 12, Dim);
        string lock_ = e.Foreign ? "  (can't change for this game's own Pokémon)" : "";
        var rows = new List<(string Label, string Value, string Sub)>
        {
            ("Nickname", e.Name.Length > 0 && !string.Equals(e.Name, e.Mon.SpeciesName, StringComparison.OrdinalIgnoreCase) ? e.Name : $"{e.Mon.SpeciesName}  (no nickname)", "A to type"),
            ("Level", $"◀ {e.Level} ▶" + lock_, e.Foreign ? "" : "Left/Right ±1 · L/R ±10"),
            ("Nature", $"◀ {NatureLabel(e.Nature)} ▶" + lock_, ""),
            ("Shiny", (e.Shiny ? "★ Yes" : "No") + lock_, ""),
            ("Friendship", $"◀ {e.Friendship} ▶  " + (e.Friendship >= 220 ? "(enough to evolve)" : e.Friendship == 255 ? "" : "(220+ evolves friendship Pokémon)"), ""),
            ("Held item", ItemName(e, e.Item), "A to choose"),
            ("IVs", $"{string.Join(" / ", e.Ivs)}" + (e.Ivs.All(v => v == 31) ? "  (perfect)" : ""), "A to change"),
            ("EVs", $"{string.Join(" / ", e.Evs)}  ({e.Evs.Sum()}/{MonEdit.MaxEvTotal})", "A to change"),
        };
        var map = _session!.Map;
        for (int i = 0; i < 4; i++)
        {
            MoveFacts? f = null;
            try { f = map.Facts(e.Moves[i]); } catch (Exception) { }
            rows.Add(($"Move {i + 1}", MoveName(e, e.Moves[i]), f?.Line ?? ""));
        }
        rows.Add(("", e.Changed ? "Done: keep these changes" : "Done (nothing changed)", ""));
        int y = 120, rowH = 25;
        int fit = Math.Max(4, (H - y - 36 - (e.Row >= RowMove && e.Row < RowDone ? 16 : 0)) / rowH);
        int top = Math.Clamp(e.Row - fit / 2, 0, Math.Max(0, rows.Count - fit));
        for (int i = top; i < Math.Min(rows.Count, top + fit); i++)
        {
            bool sel = i == e.Row;
            int ry = y + (i - top) * rowH;
            Fill(c, 20, ry, W - 40, rowH - 4, sel ? PanelHi : Bg, 6);
            if (sel)
                Stroke(c, 20, ry, W - 40, rowH - 4, Accent, 6, 2);
            if (i == RowDone)
            {
                Label(c, rows[i].Value, W / 2, ry + 17, 14, e.Changed ? Green : Dim, bold: true, center: true);
                continue;
            }
            Label(c, rows[i].Label.ToUpperInvariant(), 32, ry + 16, 11, Dim, bold: true);
            Label(c, rows[i].Value, 140, ry + (rows[i].Sub.Length > 0 && i >= RowMove ? 12 : 17), 14, Text, bold: true, maxW: W - 180);
            if (rows[i].Sub.Length > 0 && i >= RowMove)
                Label(c, rows[i].Sub, 140, ry + 22, 10f, Dim, maxW: W - 180);
        }
        // The chosen move's description, from the game itself when it has one.
        if (e.Row >= RowMove && e.Row < RowDone)
        {
            MoveFacts? f = null;
            try { f = map.Facts(e.Moves[e.Row - RowMove]); } catch (Exception) { }
            if (f?.Description is { Length: > 0 } d)
                Label(c, d, 22, H - 44, 11.5f, Dim, maxW: W - 44);
        }
    }

    private void PressEvs(EvScreen v, Btn b)
    {
        var ev = v.Values;
        switch (b)
        {
            case Btn.Up: v.Row = (v.Row + 6) % 7; break;
            case Btn.Down: v.Row = (v.Row + 1) % 7; break;
            case (Btn.Left or Btn.Right or Btn.L or Btn.R) when v.Row < 6:
            {
                if (v.Ivs)
                {
                    ev[v.Row] = b switch { Btn.Left => Math.Max(0, ev[v.Row] - 1), Btn.Right => Math.Min(31, ev[v.Row] + 1), Btn.L => 0, _ => 31 };
                    break;
                }
                int room = MonEdit.MaxEvTotal - ev.Sum() + ev[v.Row];   // the most this stat can have
                int want = b switch { Btn.Left => ev[v.Row] - 4, Btn.Right => ev[v.Row] + 4, Btn.L => 0, _ => 252 };
                ev[v.Row] = Math.Clamp(want, 0, Math.Min(255, room));
                break;
            }
            case Btn.Y when v.Ivs:
                for (int i = 0; i < 6; i++) ev[i] = 31;
                break;
            case Btn.A or Btn.B or Btn.Start: _evs = null; break;
        }
    }

    private void DrawEvs(SKCanvas c, EvScreen v)
    {
        var ev = v.Values;
        int full = v.Ivs ? 31 : 252;
        c.DrawRect(0, 0, W, H, Paint(new SKColor(0, 0, 0, 170)));
        int w = Math.Min(560, W - 40), x = (W - w) / 2, h = 7 * 34 + 52, y = Math.Max(8, (H - h) / 2);
        Fill(c, x, y, w, h, Panel, 12);
        Stroke(c, x, y, w, h, Accent, 12, 2);
        Label(c, v.Ivs ? "Individual values (IVs)" : "Effort values (EVs)", x + 18, y + 28, 15, Text, bold: true);
        int total = ev.Sum();
        if (!v.Ivs)
            Label(c, $"{total}/{MonEdit.MaxEvTotal}", x + w - 18, y + 28, 13, total == MonEdit.MaxEvTotal ? Gold : Dim, right: true, bold: true);
        for (int i = 0; i < 7; i++)
        {
            int ry = y + 40 + i * 34;
            bool sel = i == v.Row;
            Fill(c, x + 10, ry, w - 20, 30, sel ? PanelHi : Panel, 6);
            if (sel)
                Stroke(c, x + 10, ry, w - 20, 30, Accent, 6, 2);
            if (i == 6)
            {
                Label(c, "Done", x + w / 2, ry + 20, 14, Green, bold: true, center: true);
                continue;
            }
            int vx = x + (int)(w * 0.30f), bx = x + (int)(w * 0.52f), bw = w - (bx - x) - 24;
            Label(c, EvNames[i], x + 24, ry + 20, 13, Dim, bold: true);
            Label(c, $"◀ {ev[i]} ▶", vx, ry + 20, 14, Text, bold: true);
            Fill(c, bx, ry + 11, bw, 8, Bg, 4);
            if (ev[i] > 0)
                Fill(c, bx, ry + 11, Math.Max(4, bw * ev[i] / full), 8, ev[i] >= full ? Gold : Accent, 4);
        }
    }

    // ------------------------------------------------------------------ menu (Start) and box copy

    private void Menu()
    {
        var s = _session!;
        var opts = new List<(string, Action)>();
        if (s.Dirty)
            opts.Add(($"Save {s.Changes.Count} change{(s.Changes.Count == 1 ? "" : "s")} to the card", AskSave));
        opts.Add(("Bag", OpenBag));
        opts.Add(("New Pokémon…", NewPokemon));
        opts.Add(("Event Pokémon…", EventPokemon));
        if (s.Dirty)
            opts.Add(("Undo the last change", () => { var u = s.Undo(); _status = u == null ? "" : $"Undid: {u.Kind} {u.Mon.SpeciesName}."; }));
        opts.Add(("Close", () => { }));
        _overlay = new Overlay(_current!.Title, "", opts);
    }

    // ------------------------------------------------------------------ new and event Pokémon

    /// <summary>A free box slot and the check that this save can take new Pokémon; shows why not otherwise.</summary>
    private (int Box, int Slot)? NewSlot(string what)
    {
        if (!_session!.CanWrite(out var why))
        {
            Ask(what, why, ("OK", () => { }));
            return null;
        }
        if (FirstFree() is not { } at)
        {
            Ask(what, "Every box in this save is full.", ("OK", () => { }));
            return null;
        }
        return at;
    }

    private void Placed(SaveSession.Change c, string what)
    {
        _box = c.Box;
        _cursor = c.Slot;
        _status = $"{what}{(c.Preview.Level > 0 ? $" (Lv {c.Preview.Level})" : "")} is in {_session!.View.Boxes[c.Box].Name}, slot {c.Slot + 1}. Press Start to save it to the card.";
    }

    private static readonly (int Last, string Region)[] Generations =
        [(151, "Kanto"), (251, "Johto"), (386, "Hoenn"), (493, "Sinnoh"), (649, "Unova"), (721, "Kalos"), (809, "Alola"), (905, "Galar"), (1025, "Paldea")];

    private static int GenOf(ushort sp) => Array.FindIndex(Generations, g => sp <= g.Last) + 1;

    private void NewPokemon()
    {
        if (NewSlot("New Pokémon") is not { } at)
            return;
        var species = _session!.NewSpecies().ToList();
        PickRow Row(ushort n) => new(Names.SpeciesName(n), $"#{n:000} · Gen {GenOf(n)}", n);
        List<PickRow> ByNumber()
        {
            var rows = new List<PickRow>();
            foreach (var g in species.OrderBy(n => n).GroupBy(GenOf))
            {
                var (_, region) = Generations[Math.Max(0, g.Key - 1)];
                rows.Add(new PickRow($"Generation {g.Key} · {region} ({g.Count()})", "", 0, Header: true));
                rows.AddRange(g.Select(Row));
            }
            return rows;
        }
        List<PickRow> ByName() => species.Select(Row).OrderBy(r => r.Label, StringComparer.OrdinalIgnoreCase).ToList();
        OpenSortedPicker("New Pokémon: which one?", [("number", ByNumber), ("name", ByName)], sp =>
        {
            var levels = new[] { 1, 5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 75, 80, 85, 90, 95, 100 }
                .Select(l => new PickRow($"Level {l}", "", (ushort)l)).ToList();
            OpenPicker($"{Names.SpeciesName(sp)}: what level?", levels, 5, lv =>
            {
                var games = _session!.LegalOrigins(sp);
                if (games.Count == 0)
                {
                    Make(sp, lv, null);
                    return;
                }
                var rows = games.Select((g, i) => new PickRow(g.Name, i == 0 ? "This save's game (recommended)" : "Caught there, then traded over", (ushort)i)).ToList();
                OpenPicker($"{Names.SpeciesName(sp)}: caught in which game?", rows, 0, i => Make(sp, lv, games[i].Version));
            });
        });

        void Make(ushort sp, int lv, PKHeX.Core.GameVersion? from)
        {
            try { Placed(_session!.StageNew(sp, lv, at.Box, at.Slot, from), Names.SpeciesName(sp)); }
            catch (Exception e) { Ask("Couldn't make it", e.Message, ("OK", () => { })); }
        }
    }

    private void EventPokemon()
    {
        if (NewSlot("Event Pokémon") is not { } at)
            return;
        var gifts = Events.For(_session!);
        var rows = gifts.Select((g, i) => new PickRow(g.Title, g.Detail, (ushort)i)).ToList();
        OpenPicker($"Event Pokémon ({gifts.Count} real distributions{(_session!.IsDs ? " for this game" : "")})", rows, 0, i =>
        {
            try { Placed(_session!.StageEvent(gifts[i], at.Box, at.Slot), gifts[i].Title); }
            catch (Exception e) { Ask("Couldn't make it", e.Message, ("OK", () => { })); }
        });
    }

    // ------------------------------------------------------------------ bag

    private sealed class BagState
    {
        public required List<BagPouch> Pouches { get; init; }
        public int Pouch { get; set; }
        public int Index { get; set; }
        public bool Changed { get; set; }
    }

    private BagState? _bag;

    private void OpenBag()
    {
        var s = _session!;
        if (!Bag.Supported(s, out var why))
        {
            Ask("Bag", why, ("OK", () => { }));
            return;
        }
        if (s.Dirty)
        {
            Ask("Save first", "Save or undo your Pokémon changes first, then open the bag.", ("OK", () => { }));
            return;
        }
        _bag = new BagState { Pouches = Bag.Read(s).ToList() };
    }

    private void PressBag(BagState g, Btn b)
    {
        var p = g.Pouches[g.Pouch];
        int rows = p.Slots.Count + 1; // + "Add an item"
        void Count(int d)
        {
            if (g.Index >= p.Slots.Count)
                return;
            var s = p.Slots[g.Index];
            int n = Math.Clamp(s.Count + d, 0, p.Max(s.Item));
            p.Slots[g.Index] = s with { Count = n };
            g.Changed = true;
        }
        switch (b)
        {
            case Btn.Up: g.Index = (g.Index + rows - 1) % rows; break;
            case Btn.Down: g.Index = (g.Index + 1) % rows; break;
            case Btn.L or Btn.R:
                g.Pouch = (g.Pouch + (b == Btn.R ? 1 : -1) + g.Pouches.Count) % g.Pouches.Count;
                g.Index = 0;
                break;
            case Btn.Left: Count(-1); break;
            case Btn.Right: Count(1); break;
            case Btn.Y: Count(-10); break;
            case Btn.X: Count(10); break;
            case Btn.A when g.Index >= p.Slots.Count:
            {
                if (p.Slots.Count(x => x.Count > 0) >= p.Capacity)
                {
                    Ask(p.Name, $"{p.Name} is full ({p.Capacity} different items).", ("OK", () => { }));
                    break;
                }
                var have = p.Slots.Select(x => x.Item).ToHashSet();
                var rowsList = p.Allowed.Where(a => !have.Contains(a.Item)).Select(a => new PickRow(a.Name, "", a.Item)).ToList();
                if (rowsList.Count == 0)
                    break;
                OpenPicker($"Add to {p.Name}", rowsList, rowsList[0].Value, v =>
                {
                    var a = p.Allowed.First(x => x.Item == v);
                    p.Slots.Add(new BagSlot(v, a.Name, 1));
                    g.Index = p.Slots.Count - 1;
                    g.Changed = true;
                });
                break;
            }
            case Btn.Start:
                SaveBag(g);
                break;
            case Btn.B:
                if (g.Changed)
                    Ask("Leave the bag?", "Your bag changes haven't been saved.", ("Keep editing", () => { }), ("Save them", () => SaveBag(g)), ("Drop them", () => _bag = null));
                else
                    _bag = null;
                break;
        }
    }

    private void SaveBag(BagState g)
    {
        if (!g.Changed)
        {
            _bag = null;
            return;
        }
        foreach (var p in g.Pouches)
            p.Slots.RemoveAll(x => x.Count <= 0);
        var problems = Bag.Problems(g.Pouches);
        if (problems.Count > 0)
        {
            Ask("Can't save the bag", string.Join(" ", problems), ("OK", () => { }));
            return;
        }
        Ask($"Save the bag to {_current!.Title}?", "The save on the card is backed up first, then checked after writing. Close the game before saving here.",
            ("Save", () =>
            {
                try
                {
                    var backup = Bag.Commit(_session!, g.Pouches, _vault.Backups);
                    _session = SaveSession.Open(_current.Path, null, _current.Table);
                    _bag = null;
                    _status = $"Bag saved. Backup: {Path.GetFileName(backup)}";
                }
                catch (Exception e)
                {
                    Ask("Bag not saved", e.Message, ("OK", () => { }));
                }
            }),
            ("Cancel", () => { }));
    }

    private void DrawBag(SKCanvas c, BagState g)
    {
        var p = g.Pouches[g.Pouch];
        Fill(c, 10, 50, W - 20, 34, Panel, 8);
        Label(c, "◀ L", 22, 72, 12, Dim);
        Label(c, "R ▶", W - 22, 72, 12, Dim, right: true);
        Label(c, $"{p.Name.ToUpperInvariant()}  ·  {p.Slots.Count(x => x.Count > 0)}/{p.Capacity}", W / 2, 73, 15, Gold, bold: true, center: true);
        int rows = p.Slots.Count + 1, rowH = 34, visible = (H - 140) / rowH;
        int first = Math.Clamp(g.Index - visible / 2, 0, Math.Max(0, rows - visible));
        for (int i = first; i < Math.Min(rows, first + visible); i++)
        {
            int ry = 92 + (i - first) * rowH;
            bool sel = i == g.Index;
            Fill(c, 20, ry, W - 40, rowH - 4, sel ? PanelHi : Panel, 6);
            if (sel)
                Stroke(c, 20, ry, W - 40, rowH - 4, Accent, 6, 2);
            if (i == p.Slots.Count)
            {
                Label(c, "+ Add an item", 34, ry + 20, 14, Green, bold: true);
                continue;
            }
            var s = p.Slots[i];
            Label(c, s.Name, 34, ry + 20, 14, s.Count > 0 ? Text : Dim, bold: true, maxW: W - 200);
            Label(c, s.Count > 0 ? $"◀ ×{s.Count} ▶" : "removed", W - 34, ry + 20, 14, s.Count > 0 ? Text : Accent, right: true);
        }
    }
}
