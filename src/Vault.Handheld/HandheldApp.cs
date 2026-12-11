using SkiaSharp;
using Vault.Core;

namespace Vault.Handheld;

internal enum Btn { Up, Down, Left, Right, A, B, X, Y, L, R, Start, Select }

/// <summary>
/// Boxkeeper for a handheld (Knulli on the Anbernic): pick a save on the card, look through its party and boxes,
/// copy Pokémon into the vault and put vault Pokémon into the save. Nothing is written until Start → Save, and the
/// old save is backed up first, exactly like the Mac app (same Vault.Core underneath).
/// </summary>
internal sealed partial class HandheldApp
{
    /// <summary>The drawing canvas: 720×480 at Normal size on a 3:2 screen; smaller (so everything looks bigger) at Large
    /// and Extra large, and as wide as the screen's shape allows.</summary>
    public static int W { get; private set; } = 720;
    public static int H { get; private set; } = 480;
    private const int Cols = 6, Rows = 5, GridX = 14, GridY = 92;
    /// <summary>A box slot's size: as big as fits in the left half of the canvas.</summary>
    private static int Cell => Math.Max(30, Math.Min((H - GridY - 40) / Rows, (int)(W * 0.5 - GridX - 6) / Cols));

    private static Palette Pal = Palette.Modern;
    private static SKColor Bg => Pal.Bg;
    private static SKColor Panel => Pal.Panel;
    private static SKColor PanelHi => Pal.PanelHi;
    private static SKColor Text => Pal.Text;
    private static SKColor Dim => Pal.Dim;
    private static SKColor Accent => Pal.Accent;
    private static SKColor Green => Pal.Green;
    private static SKColor Gold => Pal.Gold;
    private static SKColor VaultBlue => Pal.VaultBlue;

    private readonly Settings _settings;
    private float _aspect = 1.5f;

    /// <summary>Sets the canvas for a screen of this shape (width / height) and the chosen size and look.</summary>
    public void Fit(float aspect)
    {
        _aspect = aspect is > 0.5f and < 3f ? aspect : 1.5f;
        H = _settings.CanvasHeight;
        W = Math.Max(440, (int)Math.Round(H * _aspect / 2) * 2);
        Pal = _settings.Look == 1 ? Palette.Classic : Palette.Modern;
    }

    private readonly SKTypeface _regular, _bold;
    private readonly string _assets;
    private readonly Dictionary<string, SKBitmap?> _sprites = new();
    private readonly VaultStore _vault;
    private readonly Func<List<FoundSave>> _find;

    private List<FoundSave>? _saves;
    private int _saveIdx;
    private FoundSave? _current;
    private SaveSession? _session;
    private bool _inVault;
    private int _box = -1;      // save view: -1 = party, else box index
    private int _vaultBox;
    private int _cursor;
    private string _status = "";
    private Overlay? _overlay;
    public bool QuitRequested { get; private set; }

    private sealed record Overlay(string Title, string Body, List<(string Label, Action Act)> Options)
    {
        public int Index { get; set; }
    }

    public string VaultRoot => _vault.Root;
    public VaultStore Vault => _vault;

    public HandheldApp(string assets, VaultStore vault, Func<List<FoundSave>> find)
    {
        _assets = assets;
        _vault = vault;
        _find = find;
        _settings = Settings.Load(vault.Root);
        Fit(_aspect);
        _regular = SKTypeface.FromFile(Path.Combine(assets, "Inter-Regular.otf")) ?? SKTypeface.Default;
        _bold = SKTypeface.FromFile(Path.Combine(assets, "Inter-Bold.otf")) ?? _regular;
    }

    /// <summary>Finds the saves on the card (shown as "Looking for saves…" first).</summary>
    public void Scan()
    {
        _saves = _find();
        _home = null;
        _saveIdx = Math.Clamp(_saveIdx, 0, Math.Max(0, HomeTiles().Count - 1));
        _status = _saves.Count == 0 ? "No Pokémon saves found on the card." : (_saves.Count == 1 ? "1 save found." : $"{_saves.Count} saves found.");
    }

    public bool Scanned => _saves != null;

    // ------------------------------------------------------------------ input

    public void Press(Btn b)
    {
        // A message stays until the next move, so it never hides the controls for long (work in progress ends in "…").
        if (b is Btn.Up or Btn.Down or Btn.Left or Btn.Right or Btn.L or Btn.R && !_status.EndsWith('…'))
            _status = "";
        if (_overlay is { } o)
        {
            switch (b)
            {
                case Btn.Up: o.Index = (o.Index + o.Options.Count - 1) % o.Options.Count; break;
                case Btn.Down: o.Index = (o.Index + 1) % o.Options.Count; break;
                case Btn.A:
                    _overlay = null;
                    o.Options[o.Index].Act();
                    break;
                case Btn.B: _overlay = null; break;
            }
            return;
        }
        if (_picker is { } pk)
            PressPicker(pk, b);
        else if (_kbd is { } kb)
            PressKeyboard(kb, b);
        else if (_evs is { } evs)
            PressEvs(evs, b);
        else if (_editor is { } ed)
            PressEditor(ed, b);
        else if (_bag is { } bag)
            PressBag(bag, b);
        else if (_session == null)
            PressSaves(b);
        else
            PressBoxes(b);
    }

    private void PressSaves(Btn b)
    {
        var tiles = HomeTiles();
        int n = tiles.Count, cols = HomeCols;
        switch (b)
        {
            case Btn.Left when n > 0: _saveIdx = Math.Max(0, _saveIdx - 1); break;
            case Btn.Right when n > 0: _saveIdx = Math.Min(n - 1, _saveIdx + 1); break;
            case Btn.Up when n > 0: _saveIdx = _saveIdx - cols >= 0 ? _saveIdx - cols : _saveIdx; break;
            case Btn.Down when n > 0: _saveIdx = Math.Min(n - 1, _saveIdx + cols); break;
            case Btn.A when n > 0:
                var t = tiles[_saveIdx];
                if (t.Save != null)
                    OpenSave(t.Save);
                else
                    Ask($"No {t.Title} save found yet", t.Help, ("OK", () => { }), ("Look again", Scan));
                break;
            case Btn.X:
                _inVault = true;
                _session = null;
                break;
            case Btn.Y: PickSaveFile(); break;
            case Btn.Start: SettingsMenu(); break;
            case Btn.B or Btn.Select:
                Ask("Quit Boxkeeper?", "", ("Quit", () => QuitRequested = true), ("Stay", () => { }));
                break;
        }
    }

    /// <summary>Every save file found on the card, by file name and folder, to open one directly.</summary>
    private void PickSaveFile()
    {
        var saves = _saves ?? [];
        var rows = saves.Select((f, i) => new PickRow(Path.GetFileName(f.Path),
            $"{f.View.Game.ToUpperInvariant()} · {f.View.Trainer} · {f.View.PlayTime} · {ShortDir(f.Path)}", (ushort)i)).ToList();
        rows.Add(new PickRow("Look again (scan the card)", "After copying a save over, choose this to find it", ushort.MaxValue));
        OpenPicker($"Save files ({saves.Count})", rows, 0, i =>
        {
            if (i == ushort.MaxValue)
                Scan();
            else if (i < saves.Count)
                OpenSave(saves[i]);
        });
    }

    private static string ShortDir(string path)
    {
        var dir = Path.GetDirectoryName(path) ?? "";
        return dir.StartsWith("/userdata/", StringComparison.Ordinal) ? dir["/userdata/".Length..] : dir;
    }

    private void OpenSave(FoundSave f)
    {
        try
        {
            _session = SaveSession.Open(f.Path, null, f.Table);
            _current = f;
            _inVault = false;
            _box = -1;
            _cursor = 0;
            _status = _session.CanWrite(out var why) ? "" : why;
        }
        catch (Exception e)
        {
            _status = $"Couldn't open it: {e.Message}";
        }
    }

    private void PressBoxes(Btn b)
    {
        int boxes = _inVault ? _vault.Index.Boxes.Count : _session!.View.Boxes.Count;
        if (_settings.Layout == 1)
        {
            // List: Up/Down move through the slots, Left/Right change box like L/R.
            int n = !_inVault && _box < 0 ? 6 : Cols * Rows;
            if (b is Btn.Up or Btn.Down)
            {
                _cursor = (_cursor + (b == Btn.Up ? n - 1 : 1)) % n;
                return;
            }
            if (b is Btn.Left or Btn.Right)
                b = b == Btn.Left ? Btn.L : Btn.R;
        }
        switch (b)
        {
            case Btn.Left: _cursor = _cursor % Cols == 0 ? _cursor + Cols - 1 : _cursor - 1; break;
            case Btn.Right: _cursor = _cursor % Cols == Cols - 1 ? _cursor - Cols + 1 : _cursor + 1; break;
            case Btn.Up: _cursor = (_cursor - Cols + Cols * Rows) % (Cols * Rows); break;
            case Btn.Down: _cursor = (_cursor + Cols) % (Cols * Rows); break;
            case Btn.L or Btn.R:
            {
                int d = b == Btn.R ? 1 : -1;
                if (_inVault)
                    _vaultBox = (_vaultBox + d + boxes) % boxes;
                else
                    _box = (_box + 1 + d + boxes + 1) % (boxes + 1) - 1; // party, then each box
                break;
            }
            case Btn.X:
                _inVault = _session != null && !_inVault;
                break;
            case Btn.A: Options(); break;
            case Btn.Y when _inVault: SortVault(); break;
            case Btn.Start when _inVault: AskSave(); break;
            case Btn.Start: Menu(); break;
            case Btn.B or Btn.Select: Leave(); break;
        }
        if (!_inVault && _box < 0 && _cursor >= 6)
            _cursor %= Cols;
    }

    private MonRecord? Selected()
    {
        if (_inVault)
        {
            var uid = _vault.Index.Boxes.ElementAtOrDefault(_vaultBox)?.Slots.ElementAtOrDefault(_cursor);
            return uid == null ? null : VaultMon(uid);
        }
        var v = _session!.View;
        return _box < 0 ? v.Party.ElementAtOrDefault(_cursor) : v.Boxes[_box].Slots.ElementAtOrDefault(_cursor);
    }

    private void TradeEvolve(TradeEvolution.Option evo)
    {
        try
        {
            int box = _box < 0 ? SaveSession.Party : _box;
            var c = _session!.StageEdit(box, _cursor, new MonEdit { EvolveTo = evo.To });
            _status = $"Evolved into {evo.ToName}" + (evo.ItemName.Length > 0 ? $" (used its {evo.ItemName})" : "") + ". Press Start to save it to the card.";
        }
        catch (Exception ex)
        {
            Ask("Can't evolve it", ex.Message, ("OK", () => { }));
        }
    }

    private void Options()
    {
        var m = Selected();
        if (m == null)
            return;
        if (!_inVault)
        {
            string where = _box < 0 ? "the party" : _session!.View.Boxes[_box].Name;
            var opts = new List<(string, Action)>();
            if (!m.IsEgg)
                opts.Add(("Edit (nickname, moves, level, nature, item, IVs, EVs)", OpenEditor));
            if (_session!.GetPk(_box < 0 ? SaveSession.Party : _box, _cursor) is { } pk)
                foreach (var evo in TradeEvolution.Options(pk))
                    opts.Add(evo.Ready
                        ? ($"Evolve into {evo.ToName} (as if traded)", () => TradeEvolve(evo))
                        : ($"Evolve into {evo.ToName}: hold a {evo.ItemName} first", () => { }));
            opts.Add(("Copy to vault", () => CopyToVault(m)));
            opts.Add(($"Copy all of {where} to the vault", CopyBoxToVault));
            if (LegalityOf(m) is (false, _))
                opts.Add(("Why isn't it legal? (full report)", () => LegalityReport(m)));
            if (_box >= 0)
                opts.Add(("Remove from this save", () => RemoveFromSave(m)));
            opts.Add(("Cancel", () => { }));
            _overlay = new Overlay($"{m}", "", opts);
            return;
        }
        if (_session == null || _current == null || !_session.CanWrite(out var why))
        {
            var vopts = new List<(string, Action)>();
            if (LegalityOf(m) is (false, _))
                vopts.Add(("Why isn't it legal? (full report)", () => LegalityReport(m)));
            vopts.Add(("Share as a file (vault's Shared folder)", () => ShareMon(m)));
            vopts.Add(("Remove from the vault", () => RemoveFromVault(m)));
            vopts.Add(("Cancel", () => { }));
            string note = _session == null || _current == null ? "Open a save first (B, then pick one) to put this Pokémon into it."
                : _session.CanWrite(out var w2) ? "" : w2;
            _overlay = new Overlay($"{m}", note, vopts);
            return;
        }
        var at = FirstFree();
        if (at == null)
        {
            Ask($"{m}", "Every box in this save is full.", ("OK", () => { }));
            return;
        }
        var check = _session.Check(m, at.Value.Box, at.Value.Slot);
        if (check.Red.Count > 0)
        {
            Ask($"Can't put {m} in", string.Join(" ", check.Red), ("OK", () => { }));
            return;
        }
        var body = $"Goes into {_session.View.Boxes[at.Value.Box].Name}, slot {at.Value.Slot + 1}. Nothing is written until you save (Start)."
                   + (check.Amber.Count > 0 ? "\n" + string.Join(" ", check.Amber) : "");
        var put = new List<(string, Action)>
        {
            ("Put it in", () => Put(m, at.Value.Box, at.Value.Slot)),
            ($"Put all of {_vault.Index.Boxes[_vaultBox].Name} in", PutVaultBox),
        };
        if (LegalityOf(m) is (false, _))
            put.Add(("Why isn't it legal? (full report)", () => LegalityReport(m)));
        put.Add(("Share as a file (vault's Shared folder)", () => ShareMon(m)));
        put.Add(("Remove from the vault", () => RemoveFromVault(m)));
        put.Add(("Cancel", () => { }));
        Ask($"Put {m} into {_current.Title}?", body, put.ToArray());
    }

    // Vault Pokémon by uid. A vault file never changes under the same uid, so each is read (and legality checked)
    // once, not on every frame: reading 30 files and checking them 60 times a second froze the handheld.
    private readonly Dictionary<string, MonRecord> _vaultMons = new();

    private MonRecord VaultMon(string uid)
    {
        if (!_vaultMons.TryGetValue(uid, out var m))
            _vaultMons[uid] = m = _vault.Get(uid);
        return m;
    }

    private void SortVault()
    {
        var name = _vault.Index.Boxes[_vaultBox].Name;
        void Pick(int? box)
        {
            var opts = new List<(string, Action)>();
            foreach (var (label, by) in new[] { ("Pokédex number", VaultSort.Number), ("Name", VaultSort.Name), ("Level (highest first)", VaultSort.Level), ("Game it came from", VaultSort.Game) })
                opts.Add((label, () =>
                {
                    try
                    {
                        _vault.Sort(by, box);
                        _cursor = 0;
                        _status = $"Sorted {(box == null ? "the whole vault" : name)} by {label.ToLowerInvariant()}. The old order is backed up.";
                    }
                    catch (Exception e) { Ask("Couldn't sort", e.Message, ("OK", () => { })); }
                }));
            opts.Add(("Cancel", () => { }));
            Ask(box == null ? "Sort the whole vault by…" : $"Sort {name} by…",
                box == null ? "Pokémon fill the boxes in order from the first slot of the first box; empty slots end up at the end." : "", opts.ToArray());
        }
        Ask("Sort the vault", "", ($"Just {name}", () => Pick(_vaultBox)), ("The whole vault (every box)", () => Pick(null)), ("Cancel", () => { }));
    }

    private void LegalityReport(MonRecord m)
    {
        var problems = Legality.Problems(m);
        string body = problems switch
        {
            null => "This one can't be checked (hacks and ports use their own moves, items and places).",
            [] => "PKHeX finds nothing wrong with it.",
            _ => string.Join("\n", problems.Select(p => "• " + p)),
        };
        Ask($"{m}: legality", body, ("OK", () => { }));
    }

    private void RemoveFromSave(MonRecord m)
    {
        int box = _box, slot = _cursor;
        Ask($"Remove {m}?", $"Takes it out of {_session!.View.Boxes[box].Name}, slot {slot + 1}. Copy it to the vault first if you want to keep it. " +
            "Nothing is written until you save (Start), and the save is backed up first.",
            ("Remove it", () =>
            {
                try
                {
                    _session!.StageRemove(box, slot);
                    _status = $"{m} removed. Press Start to save, or undo from the Start menu.";
                }
                catch (Exception e) { Ask("Couldn't remove it", e.Message, ("OK", () => { })); }
            }),
            ("Cancel", () => { }));
    }

    private void RemoveFromVault(MonRecord m)
    {
        int box = _vaultBox, slot = _cursor;
        Ask($"Remove {m} from the vault?", "Its files move to the vault's released folder (nothing is deleted), so it can be put back by hand.",
            ("Remove it", () =>
            {
                try
                {
                    _vault.Remove(box, slot);
                    _status = $"{m} removed from the vault (kept in released/).";
                }
                catch (Exception e) { Ask("Couldn't remove it", e.Message, ("OK", () => { })); }
            }),
            ("Cancel", () => { }));
    }

    private (int Box, int Slot)? FirstFree()
    {
        var boxes = _session!.View.Boxes;
        int start = Math.Max(0, _box);
        for (int i = 0; i < boxes.Count; i++)
        {
            int b = (start + i) % boxes.Count;
            for (int s = 0; s < boxes[b].Slots.Length; s++)
                if (boxes[b].Slots[s] == null && !_session.IsPending(b, s))
                    return (b, s);
        }
        return null;
    }

    private void CopyToVault(MonRecord m)
    {
        try
        {
            var (box, slot, _) = _vault.Add(m);
            _status = $"Copied {m.SpeciesName} to vault box {box + 1}, slot {slot + 1}. The save wasn't changed.";
        }
        catch (Exception e)
        {
            _status = e.Message;
        }
    }

    private void CopyBoxToVault()
    {
        var v = _session!.View;
        var mons = (_box < 0 ? v.Party : v.Boxes[_box].Slots.ToList()).Where(x => x != null).ToList();
        int copied = 0, skipped = 0;
        foreach (var m in mons)
            try { _vault.Add(m!); copied++; }
            catch (Exception) { skipped++; } // already in the vault
        _status = $"Copied {copied} to the vault" + (skipped > 0 ? $", {skipped} already there" : "") + ". The save wasn't changed.";
    }

    private void PutVaultBox()
    {
        var uids = _vault.Index.Boxes[_vaultBox].Slots.Where(u => u != null).ToList();
        int put = 0, refused = 0;
        bool full = false;
        foreach (var uid in uids)
        {
            var at = FirstFree();
            if (at == null) { full = true; break; }
            var m = VaultMon(uid!);
            if (_session!.Check(m, at.Value.Box, at.Value.Slot).Red.Count > 0) { refused++; continue; }
            try { _session.Stage(m, at.Value.Box, at.Value.Slot, acceptAmber: true); put++; }
            catch (Exception) { refused++; }
        }
        _status = $"Put {put} in" + (refused > 0 ? $", {refused} can't go in this game" : "") + (full ? ", the save's boxes are full" : "")
                  + (put > 0 ? ". Press Start to save it to the card." : ".");
    }

    private void Put(MonRecord m, int box, int slot)
    {
        try
        {
            _session!.Stage(m, box, slot, acceptAmber: true);
            _inVault = false;
            _box = box;
            _cursor = slot;
            _status = $"{m.SpeciesName} is in {_session.View.Boxes[box].Name}. Press Start to save it to the card.";
        }
        catch (Exception e)
        {
            _status = e.Message;
        }
    }

    private void AskSave()
    {
        if (_session is not { Dirty: true } s)
        {
            _status = "Nothing to save yet.";
            return;
        }
        int n = s.Changes.Count;
        Ask($"Save {n} change{(n == 1 ? "" : "s")} to {_current!.Title}?",
            "The save on the card is backed up first, then checked after writing. Close the game before saving here.",
            ("Save", () =>
            {
                try
                {
                    var backup = s.Commit(_vault.Backups);
                    _session = SaveSession.Open(_current.Path, null, _current.Table);
                    _status = $"Saved. Backup: {Path.GetFileName(backup)}";
                }
                catch (Exception e)
                {
                    _status = "Not saved: " + e.Message;
                }
            }),
            ("Cancel", () => { }));
    }

    private void Leave()
    {
        if (_session is { Dirty: true } s)
        {
            Ask("Leave without saving?", $"{s.Changes.Count} change(s) haven't been written to the card.",
                ("Keep editing", () => { }), ("Discard them", () => { s.Discard(); Close(); }));
            return;
        }
        Close();
    }

    private void Close()
    {
        _session = null;
        _inVault = false;
        _status = "";
    }

    /// <summary>True after a size or look change, so the program makes a new canvas.</summary>
    public bool CanvasChanged { get; set; }

    private void SettingsMenu(int index = 0)
    {
        var s = _settings;
        void Cycle(Action change)
        {
            change();
            s.Save();
            Fit(_aspect);
            CanvasChanged = true;
        }
        _overlay = new Overlay("Settings", "Size makes everything bigger on small screens. Changes apply at once and are remembered.",
        [
            ($"Size: {Settings.Sizes[s.Size]}", () => { Cycle(() => s.Size = (s.Size + 1) % 3); SettingsMenu(0); }),
            ($"Layout: {Settings.Layouts[s.Layout]}", () => { Cycle(() => s.Layout = (s.Layout + 1) % 2); SettingsMenu(1); }),
            ($"Look: {Settings.Looks[s.Look]}", () => { Cycle(() => s.Look = (s.Look + 1) % 2); SettingsMenu(2); }),
            ("Vault safety", VaultSafety),
            ("Check for updates", AskUpdate),
            ("Close", () => { }),
        ]) { Index = index };
    }

    /// <summary>The vault check, a backup now, and the latest history (the same as the Mac's Vault safety…).</summary>
    private void VaultSafety()
    {
        var r = VaultHealth.Check(_vault);
        var last = r.LastArchive is { } t ? $"Last whole-vault backup: {t:d MMM HH:mm}." : "No whole-vault backup yet.";
        var problems = r.Problems.Count == 0 ? "" : " " + string.Join(" ", r.Problems.Take(3)) + (r.Problems.Count > 3 ? " …" : "");
        Ask(r.Healthy ? "Vault safety: healthy" : "Vault safety: needs a look", $"{r.Summary}{problems} {last} A backup is made by itself once a day.",
            ("Back up now", () =>
            {
                try { _status = "Backed up the vault: " + Path.GetFileName(VaultHealth.Archive(_vault)); }
                catch (Exception e) { _status = e.Message; }
            }),
            ("History", () =>
            {
                var h = VaultHealth.History(_vault, 6);
                Ask("Vault history", h.Count == 0 ? "Nothing yet." : string.Join("\n", h.Select(e => $"{e.When:d MMM HH:mm}  {e.What}")),
                    ("Back", VaultSafety));
            }),
            ("Close", () => { }));
    }

    /// <summary>Work to run after the next frame is drawn (so "Downloading…" shows first).</summary>
    public Action? Pending { get; private set; }

    private void AskUpdate() =>
        Ask("Update Boxkeeper?", $"Checks GitHub ({Updater.Repo}) over Wi-Fi for a newer build. This is build {Updater.Installed}. Your saves and vault are not touched.",
            ("Check now", () =>
            {
                _status = "Checking for an update…";
                Pending = () =>
                {
                    try
                    {
                        var r = Updater.Latest();
                        if (Updater.IsCurrent(r))
                        {
                            _status = $"Up to date ({r.Tag}).";
                            return;
                        }
                        Ask($"{r.Tag} is out", $"Build {r.Build}; you have {Updater.Installed}. Download it now? It goes in the next time you start Vault.",
                            ("Download", () =>
                            {
                                _status = $"Downloading {r.Tag}… (about 50 MB)";
                                Pending = () =>
                                {
                                    try
                                    {
                                        Updater.Stage(r);
                                        _status = $"{r.Tag} downloaded. Quit and start Boxkeeper again to use it.";
                                    }
                                    catch (Exception e) { _status = e.Message; }
                                };
                            }),
                            ("Not now", () => { }));
                    }
                    catch (Exception e) { _status = e.Message; }
                };
            }),
            ("Cancel", () => { }));

    /// <summary>Runs work queued by <see cref="Pending"/>; returns true when something ran (draw again).</summary>
    public bool RunPending()
    {
        if (Pending is not { } p)
            return false;
        Pending = null;
        p();
        return true;
    }

    private void Ask(string title, string body, params (string, Action)[] options) =>
        _overlay = new Overlay(title, body, options.ToList());

    // ------------------------------------------------------------------ drawing

    public void Draw(SKCanvas c)
    {
        c.Clear(Bg);
        TopBar(c);
        if (!Scanned)
            Label(c, "Looking for saves on the card…", W / 2, H / 2, 18, Dim, center: true);
        else if (_session == null && !_inVault)
            DrawSaves(c);
        else if (_editor is { } ed)
        {
            DrawEditor(c, ed);
            if (_evs is { } evs)
                DrawEvs(c, evs);
            if (_kbd is { } kb)
                DrawKeyboard(c, kb);
        }
        else if (_bag is { } bag)
            DrawBag(c, bag);
        else
            DrawBoxes(c);
        BottomBar(c);
        if (_picker is { } pk)
            DrawPicker(c, pk);
        if (_overlay != null)
            DrawOverlay(c, _overlay);
    }

    private void TopBar(SKCanvas c)
    {
        Fill(c, 0, 0, W, 40, Panel);
        c.DrawCircle(22, 20, 9, Paint(Accent));
        Label(c, "BOXKEEPER", 40, 27, 17, Text, bold: true, maxW: W * 0.4f);
        if (_current != null && _session != null)
        {
            var v = _session.View;
            Label(c, $"{_current.Title}  ·  {v.Trainer}  ·  {v.PlayTime}", W - 14, 26, 13, Dim, right: true, maxW: W * 0.55f);
        }
    }

    private void BottomBar(SKCanvas c)
    {
        Fill(c, 0, H - 30, W, 30, Panel);
        string hint = _picker is { } pk ? $"A choose   Up/Down move   Left/Right page   L/R {(pk.Current.Any(r => r.Header) ? "group" : "letter")}{(pk.Sorts != null ? "   Y sort" : "")}   B back"
            : _kbd != null ? "A type   B delete   Y ABC/abc/123   X space   L no nickname   Start done"
            : _evs != null ? (_evs.Ivs ? "Left/Right ±1   L 0   R 31   Y all 31   A done" : "Left/Right ±4   L none   R 252   A done")
            : _editor != null ? "A choose   Left/Right change   Y clear move   Start done   B back"
            : _bag != null ? "Left/Right ±1   X/Y ±10   L/R pocket   Start save bag   B back"
            : _session == null && !_inVault ? "A open   Y all save files   X vault   Start settings   B quit"
            : _inVault ? $"A {(_session != null ? "put into save" : "choose")}   Y sort{(_session != null ? "   X back to save" : "")}   L/R box   B back"
            : "A edit / copy   X vault   L/R box   Start menu   B back";
        if (_session is { Dirty: true } s)
            hint = $"{s.Changes.Count} unsaved · " + hint;
        Label(c, hint, 12, H - 10, 12, Dim, maxW: W - 24);
        if (_status.Length > 0)
        {
            // Messages sit just above the controls instead of replacing them.
            Fill(c, 0, H - 56, W, 26, PanelHi);
            Label(c, _status, 12, H - 38, 12, Text, maxW: W - 24);
        }
    }

    private void DrawSaves(SKCanvas c) => DrawHome(c);

    private void DrawBoxes(SKCanvas c)
    {
        MonRecord?[] slots;
        string title;
        if (_inVault)
        {
            var vb = _vault.Index.Boxes[_vaultBox];
            slots = vb.Slots.Select(uid => uid == null ? null : VaultMon(uid)).ToArray();
            title = $"VAULT · {vb.Name}";
        }
        else
        {
            var v = _session!.View;
            slots = _box < 0 ? v.Party.Cast<MonRecord?>().Concat(Enumerable.Repeat<MonRecord?>(null, 6 - v.Party.Count)).ToArray() : v.Boxes[_box].Slots;
            title = _box < 0 ? "PARTY" : v.Boxes[_box].Name.ToUpperInvariant();
        }
        var head = _inVault ? VaultBlue : Accent;
        if (_settings.Layout == 1)
        {
            DrawList(c, slots, title, head, !_inVault && _box < 0 ? 6 : Cols * Rows);
            return;
        }
        Fill(c, GridX - 4, 50, Cols * Cell + 8, 34, Panel, 8);
        Label(c, "◀", GridX + 8, 72, 13, Dim);
        Label(c, "▶", GridX + Cols * Cell - 14, 72, 13, Dim);
        Label(c, title, GridX + Cols * Cell / 2, 73, 15, head, bold: true, center: true);
        int rows = !_inVault && _box < 0 ? 1 : Rows;
        for (int i = 0; i < rows * Cols; i++)
        {
            int x = GridX + i % Cols * Cell, y = GridY + i / Cols * Cell;
            bool sel = i == _cursor;
            bool pending = !_inVault && _box >= 0 && _session!.IsPending(_box, i);
            Fill(c, x + 2, y + 2, Cell - 4, Cell - 4, sel ? PanelHi : Panel, 6);
            if (sel)
                Stroke(c, x + 2, y + 2, Cell - 4, Cell - 4, head, 6, 2.5f);
            if (pending)
                c.DrawCircle(x + Cell - 9, y + 9, 4, Paint(Gold));
            if (i < slots.Length && slots[i] is { } m)
            {
                Sprite(c, m, x + 3, y + 5, Cell - 6, Cell - 10);
                if (LegalityOf(m) is (false, _))
                    Cross(c, x + 10, y + Cell - 12);
            }
        }
        Details(c, Selected(), GridX + Cols * Cell + 16, 50);
    }

    /// <summary>List layout: one row per slot with picture, name, level, types and held item.</summary>
    private void DrawList(SKCanvas c, MonRecord?[] slots, string title, SKColor head, int n)
    {
        Fill(c, 10, 50, W - 20, 32, Panel, 8);
        Label(c, "◀", 24, 71, 13, Dim);
        Label(c, "▶", W - 24, 71, 13, Dim, right: true);
        Label(c, title, W / 2, 72, 15, head, bold: true, center: true);
        int rowH = 46, top = 88, visible = Math.Max(1, (H - top - 36) / rowH);
        int first = Math.Clamp(_cursor - visible / 2, 0, Math.Max(0, n - visible));
        var map = !_inVault && _session != null ? _session.Map : IdMap.Retail;
        for (int i = first; i < Math.Min(n, first + visible); i++)
        {
            int ry = top + (i - first) * rowH;
            bool sel = i == _cursor;
            Fill(c, 10, ry, W - 20, rowH - 4, sel ? PanelHi : Panel, 6);
            if (sel)
                Stroke(c, 10, ry, W - 20, rowH - 4, head, 6, 2);
            if (!_inVault && _box >= 0 && _session!.IsPending(_box, i))
                c.DrawCircle(W - 22, ry + 10, 4, Paint(Gold));
            Label(c, $"{i + 1}", 30, ry + 27, 11, Dim, right: true);
            if (i >= slots.Length || slots[i] is not { } m)
            {
                Label(c, "—", 92, ry + 27, 13, Dim);
                continue;
            }
            Sprite(c, m, 38, ry + 1, 46, rowH - 6);
            string name = m.IsEgg ? "Egg" : (m.Nickname.Length > 0 ? m.Nickname : m.SpeciesName) + (m.IsShiny ? " ★" : "");
            float half = (W - 100) * 0.45f;
            Label(c, name, 92, ry + 19, 14, Text, bold: true, maxW: half);
            if (LegalityOf(m) is (false, _))
                Cross(c, 20, ry + 11);
            Label(c, m.IsEgg ? "" : $"Lv {m.Level}  ·  {m.Nature}", 92, ry + 35, 11, Dim, maxW: half);
            if (m.IsEgg)
                continue;
            var types = "";
            try { types = map.Types(m); } catch (Exception) { }
            Label(c, types, W - 28, ry + 19, 12, Gold, bold: true, right: true, maxW: W - 120 - half);
            Label(c, m.HeldItemName.Length > 0 ? m.HeldItemName : "", W - 28, ry + 35, 11, Dim, right: true, maxW: W - 120 - half);
        }
    }

    private void Details(SKCanvas c, MonRecord? m, int x, int y)
    {
        Fill(c, x, y, W - x - 10, H - y - 40, Panel, 10);
        if (m == null)
        {
            Label(c, "Empty slot", x + 16, y + 30, 14, Dim);
            return;
        }
        int pw = W - x - 10;
        int sw = Math.Clamp(pw / 3, 56, 102), sh = sw * 84 / 102;
        Sprite(c, m, x + 8, y + 8, sw, sh);
        int tx = x + sw + 16;
        string name = m.IsEgg ? "Egg" : m.Nickname.Length > 0 ? m.Nickname : m.SpeciesName;
        Label(c, name + (m.IsShiny ? " ★" : ""), tx, y + 30, 18, Text, bold: true, maxW: W - tx - 22);
        var types = "";
        try { types = (!_inVault && _session != null ? _session.Map : IdMap.Retail).Types(m); } catch (Exception) { }
        Label(c, m.IsEgg ? "" : $"#{m.Species:000} {m.SpeciesName}  ·  Lv {m.Level}", tx, y + 48, 12, Dim, maxW: W - tx - 22);
        Label(c, $"{m.Nature}{(m.Gender is "M" ? " · male" : m.Gender is "F" ? " · female" : "")}  ·  OT {m.OtName}", tx, y + 82, 12, Dim, maxW: W - tx - 22);
        Label(c, types, tx, y + 65, 12, Gold, bold: true, maxW: W - tx - 22);
        Label(c, m.HeldItemName.Length > 0 ? $"Holds {m.HeldItemName}" : "No held item", tx, y + 99, 12, Dim, maxW: W - tx - 22);

        int my = Math.Max(y + 124, y + sh + 24);
        Label(c, "MOVES", x + 14, my, 11, Dim, bold: true);
        var map = !_inVault && _session != null ? _session.Map : IdMap.Retail;
        foreach (var mv in m.Moves.Where(s => s.Native != 0 || s.Move != 0).Take(4))
        {
            if (my + 38 > H - 96)   // room for the legality line and the IVs line below
                break;
            my += 38;
            Label(c, mv.Name, x + 14, my - 14, 14, Text, bold: true, maxW: W - x - 40);
            MoveFacts? f = null;
            try { f = map.Facts(map == IdMap.Retail || map.IsDs ? mv.Move : map.MoveToPk(mv.Native)); } catch (Exception) { }
            Label(c, f?.Line ?? "", x + 14, my + 2, 11, Dim, maxW: W - x - 40);
        }
        int iy = H - 62;
        if (LegalityOf(m) is (var legal, var why))
            Label(c, legal ? "Legal" : $"Not legal: {why}", x + 14, iy - 18, 11, legal ? Green : Bad, bold: !legal, maxW: pw - 24);
        Label(c, $"IVs {string.Join("/", m.Ivs)}   EVs {m.Evs.Sum()}   Friendship {m.Friendship}", x + 14, iy, 11, Dim, maxW: pw - 24);
    }

    private static readonly SKColor Bad = new(0xE5, 0x48, 0x4D);

    /// <summary>A small red cross (the font has no ✕): this Pokémon fails the legality check.</summary>
    private static void Cross(SKCanvas c, float cx, float cy)
    {
        using var p = new SKPaint { Color = Bad, StrokeWidth = 2.5f, IsAntialias = true, StrokeCap = SKStrokeCap.Round };
        c.DrawLine(cx - 4, cy - 4, cx + 4, cy + 4, p);
        c.DrawLine(cx - 4, cy + 4, cx + 4, cy - 4, p);
    }

    // PKHeX's check is slow enough to notice on a full box, so each Pokémon is checked once.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MonRecord, Tuple<(bool, string)?>> LegalityCache = new();

    /// <summary>Legal or not, and why; null for hacks and ports (PKHeX can't judge their Pokémon).</summary>
    private static (bool Legal, string Why)? LegalityOf(MonRecord m) =>
        LegalityCache.GetValue(m, mon => Tuple.Create(Legality.Check(mon))).Item1;

    private void DrawOverlay(SKCanvas c, Overlay o)
    {
        c.DrawRect(0, 0, W, H, Paint(new SKColor(0, 0, 0, 150)));
        int w = Math.Min(520, W - 30), x = (W - w) / 2;
        var lines = Wrap(o.Body, 13, w - 40);
        // On Large / Extra large the buttons get closer together so the whole box fits between the bars.
        int step = Math.Clamp((H - 90 - 70 - lines.Count * 18) / Math.Max(1, o.Options.Count), 28, 38);
        int h = 70 + lines.Count * 18 + o.Options.Count * step;
        int y = Math.Max(44, (H - h) / 2);
        Fill(c, x, y, w, h, Panel, 12);
        Stroke(c, x, y, w, h, Accent, 12, 2);
        Label(c, o.Title, x + 20, y + 32, 16, Text, bold: true);
        int ly = y + 56;
        foreach (var line in lines)
        {
            Label(c, line, x + 20, ly, 13, Dim);
            ly += 18;
        }
        ly += 6;
        for (int i = 0; i < o.Options.Count; i++)
        {
            bool sel = i == o.Index;
            Fill(c, x + 20, ly, w - 40, step - 6, sel ? Accent : PanelHi, 8);
            Label(c, o.Options[i].Label, x + w / 2, ly + (step - 6) / 2 + 5, 14, sel ? Pal.OnAccent : Text, bold: true, center: true, maxW: w - 50);
            ly += step;
        }
    }

    // ------------------------------------------------------------------ helpers

    private void Sprite(SKCanvas c, MonRecord m, int x, int y, int w, int h)
    {
        var bmp = SpriteFor(m);
        if (bmp == null)
        {
            Label(c, m.IsEgg ? "Egg" : m.SpeciesName.Length > 0 ? m.SpeciesName[..Math.Min(4, m.SpeciesName.Length)] : "?", x + w / 2, y + h / 2 + 4, 11, Dim, center: true);
            return;
        }
        float scale = Math.Min((float)w / bmp.Width, (float)h / bmp.Height);
        float dw = bmp.Width * scale, dh = bmp.Height * scale;
        using var p = new SKPaint { FilterQuality = scale >= 1.5f ? SKFilterQuality.None : SKFilterQuality.Medium };
        c.DrawBitmap(bmp, new SKRect(x + (w - dw) / 2, y + (h - dh) / 2, x + (w + dw) / 2, y + (h + dh) / 2), p);
    }

    private SKBitmap? SpriteFor(MonRecord m)
    {
        string f = m.Form > 0 ? $"-{m.Form}" : "";
        string[] tries = m.IsEgg ? ["mon/a_egg.png"]
            : m.Species == 0 ? []
            : m.IsShiny ? [$"shiny/a_{m.Species}{f}s.png", $"shiny/a_{m.Species}s.png", $"mon/a_{m.Species}{f}.png", $"mon/a_{m.Species}.png"]
            : [$"mon/a_{m.Species}{f}.png", $"mon/a_{m.Species}.png"];
        foreach (var t in tries)
        {
            if (!_sprites.TryGetValue(t, out var b))
            {
                var path = Path.Combine(_assets, "sprites", t);
                b = File.Exists(path) ? SKBitmap.Decode(path) : null;
                _sprites[t] = b;
            }
            if (b != null)
                return b;
        }
        // A hack's own Pokémon: its picture from the ROM.
        if (m.RomPicture() is { } px)
        {
            string key = $"rom:{m.Rom!.Name}:{m.NativeSpecies}:{m.IsShiny}";
            if (!_sprites.TryGetValue(key, out var rb))
            {
                rb = new SKBitmap(new SKImageInfo(RomSprites.Size, RomSprites.Size, SKColorType.Bgra8888, SKAlphaType.Unpremul));
                var bytes = new byte[px.Length * 4];
                Buffer.BlockCopy(px, 0, bytes, 0, bytes.Length);
                System.Runtime.InteropServices.Marshal.Copy(bytes, 0, rb.GetPixels(), bytes.Length);
                _sprites[key] = rb;
            }
            return rb;
        }
        return null;
    }

    private static SKPaint Paint(SKColor col) => new() { Color = col, IsAntialias = true };

    private static void Fill(SKCanvas c, float x, float y, float w, float h, SKColor col, float r = 0)
    {
        using var p = Paint(col);
        c.DrawRoundRect(x, y, w, h, r, r, p);
    }

    private static void Stroke(SKCanvas c, float x, float y, float w, float h, SKColor col, float r, float width = 1.5f)
    {
        using var p = Paint(col);
        p.Style = SKPaintStyle.Stroke;
        p.StrokeWidth = width;
        c.DrawRoundRect(x, y, w, h, r, r, p);
    }

    private SKPaint TextPaint(float size, SKColor col, bool bold) =>
        new() { Color = col, IsAntialias = true, TextSize = size, Typeface = bold ? _bold : _regular, SubpixelText = true };

    private void Label(SKCanvas c, string s, float x, float y, float size, SKColor col, bool bold = false, bool center = false, bool right = false, float maxW = 0)
    {
        if (string.IsNullOrEmpty(s))
            return;
        using var p = TextPaint(size, col, bold);
        if (maxW <= 0)
            maxW = W - 20;
        while (s.Length > 4 && p.MeasureText(s) > maxW)
            s = s[..^4] + "…";
        float w = p.MeasureText(s);
        c.DrawText(s, center ? x - w / 2 : right ? x - w : x, y, p);
    }

    private List<string> Wrap(string text, float size, float width)
    {
        var lines = new List<string>();
        using var p = TextPaint(size, Text, false);
        foreach (var para in text.Split('\n'))
        {
            var line = "";
            foreach (var word in para.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var next = line.Length == 0 ? word : line + " " + word;
                if (p.MeasureText(next) > width && line.Length > 0)
                {
                    lines.Add(line);
                    line = word;
                }
                else
                    line = next;
            }
            if (line.Length > 0)
                lines.Add(line);
        }
        return lines;
    }

    /// <summary>Writes the Pokémon to Boxkeeper/Shared as a .pk3/.pk4/.pk5 (or .bkmon) to send to a friend.</summary>
    private void ShareMon(MonRecord m)
    {
        try
        {
            var file = MonFile.Write(m, Path.Combine(_vault.Root, "Shared"));
            _status = $"Saved {Path.GetFileName(file)} in {ShortDir(file)}. A friend copies it into their Boxkeeper/Inbox.";
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _status = "Couldn't share it: " + e.Message;
        }
    }
}
