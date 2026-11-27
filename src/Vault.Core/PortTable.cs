using System.Reflection;

namespace Vault.Core;

/// <summary>
/// A game's own ids for species, moves and items, as names, matched to PKHeX's
/// national ids. Two kinds:
/// <list type="bullet">
/// <item>a port table (Data/*.tsv, tools/gen_port_table.py): only ids past the retail
/// ranges; anything else is read as retail Gen 3;</item>
/// <item>a ROM table (<see cref="RomTable"/>): every id, read from the player's own ROM
/// (Unbound and other hacks), never stored in this repository.</item>
/// </list>
/// A name PKHeX doesn't know is reported, never guessed.
/// </summary>
public sealed class PortTable
{
    private readonly Dictionary<int, (ushort Species, byte Form, string Name)> _species = new();
    private readonly Dictionary<int, string> _speciesNames = new();
    private readonly HashSet<int> _formUnsure = new();
    private readonly Dictionary<int, (ushort Move, string Name)> _moves = new();
    private readonly Dictionary<int, (ushort Item, string Name)> _items = new();
    private readonly Dictionary<string, int> _firstIdOfName = new();

    public string Name { get; }

    /// <summary>Species and moves PKHeX doesn't know.</summary>
    public List<string> Unmatched { get; } = new();

    /// <summary>The game's own items PKHeX has no id for (named from the table).</summary>
    public List<string> UnmatchedItems { get; } = new();

    /// <summary>True for ROM tables: an id missing from the table is unknown, not retail.</summary>
    public bool OwnsAllSpecies { get; init; }
    public bool OwnsAllMoves { get; init; }

    /// <summary>The game's species and move ids already are national numbers (pokeemerald-expansion).</summary>
    public bool NationalIds { get; init; }

    public PortTable(string name) => Name = name;

    /// <summary>Move details, level-up and TM lists read from the player's ROM (FireRed-based hacks), when found.</summary>
    public RomMoves? RomMoves { get; set; }

    private readonly Dictionary<int, byte[]> _baseStats = new();

    /// <summary>A species' 28-byte base stats entry from the ROM (HP, Atk, Def, Spe, SpA, SpD, ... growth at 0x13), when read.</summary>
    public byte[]? BaseStats(int nativeSpecies) => _baseStats.GetValueOrDefault(nativeSpecies);
    internal void SetBaseStats(int nativeSpecies, byte[] entry) => _baseStats[nativeSpecies] = entry;

    /// <summary>The ROM's own type names, by the game's type ids (read with the base stats).</summary>
    public IReadOnlyList<string>? TypeNames { get; internal set; }

    /// <summary>Front pictures from the player's ROM, for species the vault has no artwork for.</summary>
    public RomSprites? Sprites { get; internal set; }

    public int MaxMoveId => _moves.Count == 0 ? 0 : _moves.Keys.Max();
    public IEnumerable<int> SpeciesIds => _speciesNames.Keys;

    public static PortTable Parse(string name, TextReader reader)
    {
        var t = new PortTable(name);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length == 0 || line[0] == '#')
                continue;
            var cols = line.Split('\t');
            if (cols.Length >= 3 && int.TryParse(cols[1], out var id))
                t.Add(cols[0], id, cols[2].Trim());
        }
        return t;
    }

    public static PortTable Load(string path) =>
        Parse(Path.GetFileNameWithoutExtension(path), new StreamReader(path));

    /// <summary>A table shipped inside the library (Data/*.tsv).</summary>
    public static PortTable Embedded(string name, string? displayName = null)
    {
        var asm = Assembly.GetExecutingAssembly();
        var res = asm.GetManifestResourceNames().Single(r => r.EndsWith($".Data.{name}.tsv", StringComparison.Ordinal));
        using var s = asm.GetManifestResourceStream(res)!;
        return Parse(displayName ?? name, new StreamReader(s));
    }

    public void Add(string kind, int id, string n)
    {
        switch (kind)
        {
            case "species":
            {
                if (Names.Key(n) is "EGG" or "BADEGG" or "MISSINGNO")
                    break;
                _speciesNames[id] = n;
                var key = Names.Key(n);
                if (_firstIdOfName.TryGetValue(key, out var first) && _species.TryGetValue(first, out var b))
                {
                    // Hacks give forms (Megas, regional forms, Rotom...) their own ids under the
                    // base species' name: same species, form not known.
                    _species[id] = (b.Species, 0, n);
                    // The copy sitting at the species' own retail/national slot is the base;
                    // the other one is the unknown form.
                    if (IsHomeSlot(id, b.Species) && !IsHomeSlot(first, b.Species))
                        _formUnsure.Add(first);
                    else
                        _formUnsure.Add(id);
                    break;
                }
                _firstIdOfName.TryAdd(key, id);
                if (Names.TrySpecies(n, out var sp, out var form) || Names.TrySpeciesPrefix(n, out sp))
                    _species[id] = (sp, form, n);
                else
                    Unmatched.Add($"species {id} {n}");
                break;
            }
            case "move":
                if (Names.TryMove(n, out var mv) || Names.TryMovePrefix(n, out mv))
                    _moves[id] = (mv, n);
                else
                {
                    _moves[id] = (0, n);
                    Unmatched.Add($"move {id} {n}");
                }
                break;
            case "item":
                // Items that keep their retail Gen 3 id and name are read the retail way.
                if (Names.IsRetailItem3(id, n))
                    break;
                if (Names.TryItem(n, out var it))
                    _items[id] = (it, n);
                else
                {
                    _items[id] = (0, n);
                    UnmatchedItems.Add($"item {id} {n}");
                }
                break;
        }
    }

    public bool TrySpecies(int nativeId, out ushort species, out byte form)
    {
        if (_species.TryGetValue(nativeId, out var v))
        {
            (species, form) = (v.Species, v.Form);
            return true;
        }
        (species, form) = (0, 0);
        return false;
    }

    private bool IsHomeSlot(int id, ushort species) => NationalIds
        ? id == species
        : id is > 0 and <= 411 && PKHeX.Core.SpeciesConverter.GetNational3((ushort)id) == species;

    public bool IsFormUnsure(int nativeId) => _formUnsure.Contains(nativeId);

    public string? SpeciesNameOf(int nativeId) => _speciesNames.GetValueOrDefault(nativeId);

    public int SpeciesCount => _speciesNames.Count;

    /// <summary>True if the table knows this move id; <paramref name="move"/> is 0 when PKHeX has no id for it.</summary>
    public bool TryMove(int nativeId, out ushort move, out string? name)
    {
        var ok = _moves.TryGetValue(nativeId, out var v);
        (move, name) = (v.Move, ok ? v.Name : null);
        return ok;
    }

    public bool TryMove(int nativeId, out ushort move) => TryMove(nativeId, out move, out _) && move != 0;

    private readonly Dictionary<int, (string Name, int Pocket)> _romItems = new();

    /// <summary>
    /// Where a hack keeps its bag pockets (Items, Key Items, Poké Balls, TMs &amp; HMs, Berries): GBA RAM address and slot
    /// count each, read from the ROM's own pocket setup code when the hack moved or enlarged them; null otherwise.
    /// </summary>
    public IReadOnlyList<(uint Ram, int Capacity)>? BagPockets { get; internal set; }

    /// <summary>
    /// Emerald-expansion hacks (Lazarus): each pocket's SaveBlock1 offset and slot count, in the editor's pocket order
    /// (Items, Key Items, Poké Balls, TMs &amp; HMs, Berries), read from the ROM's pocket setup code. Null otherwise.
    /// </summary>
    public IReadOnlyList<(int Sb1Offset, int Capacity)>? SaveBlockBag { get; internal set; }

    /// <summary>Every item in the ROM's item table, by the game's own id: its name and bag pocket (1 Items, 2 Key Items, 3 Poké Balls, 4 TMs &amp; HMs, 5 Berries).</summary>
    public IReadOnlyDictionary<int, (string Name, int Pocket)> RomItems => _romItems;
    internal void SetRomItem(int id, string name, int pocket) => _romItems[id] = (name, pocket);

    /// <summary>True if the table knows this item id; <paramref name="item"/> is 0 when PKHeX has no id for it.</summary>
    public bool TryItem(int nativeId, out ushort item, out string name)
    {
        var ok = _items.TryGetValue(nativeId, out var v);
        (item, name) = (v.Item, v.Name ?? "");
        return ok;
    }
}
