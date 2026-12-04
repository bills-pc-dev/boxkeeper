using System.Buffers.Binary;
using PKHeX.Core;

namespace Vault.Core;

/// <summary>
/// A game's own ids against PKHeX's Gen 3 ones, both ways. Mons are edited as PKHeX PK3s
/// ("PK space"): species, moves and items that exist in retail Gen 3 hold their retail ids,
/// and anything only this game has is kept as <see cref="Foreign"/> + its own id, so it
/// survives an edit untouched.
/// </summary>
public sealed class IdMap
{
    public const int Foreign = 0x1000;

    private readonly PortTable? _table;
    private readonly Dictionary<int, int> _speciesBack = new(), _moveBack = new(), _itemBack = new();

    /// <summary>Retail Gen 3: every id is already PKHeX's.</summary>
    public static readonly IdMap Retail = new(null);

    public bool NationalIds => _table is { NationalIds: true };

    /// <summary>A DS game's map: moves and species are their national numbers as they are.</summary>
    public bool IsDs => _ds != null;

    /// <summary>A DS game (Gen 4 or 5): national ids, with that game's own moves, items and learnsets from PKHeX.</summary>
    private readonly SaveFile? _ds;

    public static IdMap Ds(SaveFile sav) => new(null, sav);

    private IdMap(PortTable? table, SaveFile ds) : this(table) => _ds = ds;

    private EntityContext DsContext => _ds!.Context;

    private ILearnSource DsLearn => _ds switch
    {
        SAV4HGSS => LearnSource4HGSS.Instance,
        SAV4Pt => LearnSource4Pt.Instance,
        SAV4 => LearnSource4DP.Instance,
        SAV5B2W2 => LearnSource5B2W2.Instance,
        _ => LearnSource5BW.Instance,
    };

    public IdMap(PortTable? table)
    {
        _table = table;
        if (table == null)
            return;
        int max = table.NationalIds ? 2047 : 4095;
        for (int id = 1; id <= max; id++)
        {
            if (SpeciesNational(id) is { } sp && !table.IsFormUnsure(id) && (!_speciesBack.ContainsKey(sp) || HomeSpecies(id, sp)))
                _speciesBack[sp] = id;
            if (MoveNational(id) is { } mv && (!_moveBack.ContainsKey(mv) || id == mv))
                _moveBack[mv] = id;
            if (id <= 1023 && ItemNational(id) is { } it && (!_itemBack.ContainsKey(it) || id == ItemConverter.GetItemOld3((ushort)it)))
                _itemBack[it] = id;
        }
    }

    /// <summary>Every move this game has, by its own names, with the value PK space stores (hack-only moves as Foreign + id).</summary>
    public IReadOnlyList<(string Name, ushort Pk)> Moves()
    {
        var list = new List<(string, ushort)>();
        var seen = new HashSet<ushort>();
        if (_ds != null)
            return Enumerable.Range(1, _ds.MaxMoveID).Select(i => (Names.Strings.movelist[i], (ushort)i)).Where(x => x.Item1.Length > 0).ToList();
        int max = _table == null ? Gen3Mon.RetailMoveMax : NationalIds ? 919 : 1023;
        for (int native = 1; native <= max; native++)
        {
            if (MoveNational(native) is not { } nat)
                continue;
            string? name = null;
            if (_table != null && _table.TryMove(native, out _, out var own))
                name = own?.Trim();
            if (string.IsNullOrEmpty(name))
                name = nat < Names.Strings.movelist.Length ? Names.Strings.movelist[nat] : "";
            ushort pk = MoveToPk(native);
            if (name.Length == 0 || name.Contains('?') || !seen.Add(pk))
                continue;
            list.Add((name, pk));
        }
        return list;
    }

    /// <summary>
    /// Moves <paramref name="species"/> (national) learns by level, as PK values this game can hold:
    /// FRLG/RSE for retail, the hack's own lists when its ROM has them, else the newest games' learnsets.
    /// </summary>
    public IReadOnlyList<ushort> LevelMoves(ushort species)
    {
        if (species == 0)
            return [];
        if (_ds != null)
            return species > _ds.MaxSpeciesID ? [] : DsLearn.GetLearnset(species, 0).GetMoveRange(100).ToArray().Distinct().ToList();
        if (OwnLearnset(species) is { } own)
            return own.Select(x => MoveToPk(x.Move)).Where(v => v != 0).Distinct().ToList();
        IEnumerable<ushort> nat = _table == null && species <= 386
            ? new ILearnSource[] { LearnSource3FR.Instance, LearnSource3E.Instance }.SelectMany(src => src.GetLearnset(species, 0).GetMoveRange(100).ToArray())
            : SaveSession.LatestLevelMoves(species, 100);
        return nat.Select(n => NativeMove(n) is { } native ? MoveToPk(native) : (ushort)0).Where(v => v != 0).Distinct().ToList();
    }

    /// <summary>True when level-up and TM lists come from the hack's own ROM rather than the official games.</summary>
    public bool OwnLearnsets => _table?.RomMoves is { HasLearnsets: true };

    /// <summary>The hack's own level-up list for a national species (levels and native moves), when its ROM has one.</summary>
    public IReadOnlyList<(int Level, int Move)>? OwnLearnset(ushort species) =>
        _table?.RomMoves is { } rm && NativeSpecies(species) is { } nat ? rm.Learnset(nat) : null;

    /// <summary>TM and HM moves a species can learn, as PK values: FRLG/RSE for retail, the hack's own ROM lists for hacks.</summary>
    public IReadOnlyList<ushort> TmMoves(ushort species)
    {
        if (species == 0)
            return [];
        if (_ds != null)
            return species > _ds.MaxSpeciesID ? [] : DsMachineMoves(species);
        if (_table?.RomMoves is { } rm && NativeSpecies(species) is { } nat && rm.TmMoves(nat) is { } own)
            return own.Select(MoveToPk).Where(v => v != 0).Distinct().ToList();
        if (_table != null || species > 386)
            return [];
        var pi = PersonalTable.FR[species];
        var tms = new List<ushort>();
        for (int i = 0; i < Tm3Moves.Length; i++)
            if (pi.TMHM[i])
                tms.Add(Tm3Moves[i]);
        return tms;
    }

    /// <summary>The DS game's own TMs and HMs this species can learn (HMs differ between DPPt and HGSS).</summary>
    private List<ushort> DsMachineMoves(ushort species)
    {
        var tms = new List<ushort>();
        switch (_ds!.Personal[species])
        {
            case PersonalInfo4 p4:
            {
                var tm = PersonalInfo4.MachineMovesTechnical;
                for (int i = 0; i < tm.Length; i++)
                    if (p4.GetIsLearnTM(i))
                        tms.Add(tm[i]);
                var hm = _ds is SAV4HGSS ? PersonalInfo4.MachineMovesHiddenHGSS : PersonalInfo4.MachineMovesHiddenDPPt;
                for (int i = 0; i < hm.Length; i++)
                    if (p4.GetIsLearnHM(i))
                        tms.Add(hm[i]);
                break;
            }
            case PersonalInfo5BW p5:
            {
                var mm = PersonalInfo5BW.MachineMoves;
                for (int i = 0; i < mm.Length; i++)
                    if (p5.GetIsLearnTM(i))
                        tms.Add(mm[i]);
                break;
            }
            case PersonalInfo5B2W2 p52:
            {
                var mm = PersonalInfo5BW.MachineMoves;
                for (int i = 0; i < mm.Length; i++)
                    if (p52.GetIsLearnTM(i))
                        tms.Add(mm[i]);
                break;
            }
        }
        return tms.Distinct().ToList();
    }

    private static readonly ushort[] Tm3Moves =
    [
        264, 337, 352, 347, 46, 92, 258, 339, 331, 237, 241, 269, 58, 59, 63, 113, 182, 240, 202, 219, 218, 76, 231, 85, 87,
        89, 216, 91, 94, 247, 280, 104, 115, 351, 53, 188, 201, 126, 317, 332, 259, 263, 290, 156, 213, 168, 211, 285, 289, 315,
        15, 19, 57, 70, 148, 249, 127, 291,
    ];

    /// <summary>"Fire / Flying": a Pokémon's types in this game (hacks: from the ROM's base stats), or "" when unknown.</summary>
    public string Types(MonRecord m)
    {
        if (m.IsEgg)
            return "";
        if (_ds != null)
        {
            if (m.Species is 0 || m.Species > _ds.MaxSpeciesID)
                return "";
            var p = _ds.Personal[m.Species];
            var t = Names.Strings.types;
            return p.Type1 == p.Type2 ? t[p.Type1] : $"{t[p.Type1]} / {t[p.Type2]}";
        }
        if (_table != null)
        {
            if (_table.BaseStats(m.NativeSpecies) is { } bs && _table.TypeNames is { } tn)
            {
                string N(int t) => t < tn.Count ? tn[t] : t == 23 ? "Fairy" : $"type {t}";
                return bs[6] == bs[7] ? N(bs[6]) : $"{N(bs[6])} / {N(bs[7])}";
            }
            if (m.Species is 0 or > 386)
                return "";
        }
        if (m.Species is 0 or > 386)
            return "";
        var pi = PersonalTable.E[m.Species];
        var types = Names.Strings.types;
        string R(int t) => t < types.Length ? types[t] : $"type {t}";
        return pi.Type1 == pi.Type2 ? R(pi.Type1) : $"{R(pi.Type1)} / {R(pi.Type2)}";
    }

    /// <summary>What a move (PK value) does in this game: from the hack's ROM, or PKHeX's Gen 3 data for retail.</summary>
    public MoveFacts? Facts(ushort pk)
    {
        if (pk == 0)
            return null;
        if (_ds != null)
        {
            if (pk > _ds.MaxMoveID)
                return null;
            int ty = MoveInfo.GetType(pk, DsContext);
            return new MoveFacts(ty < Names.Strings.types.Length ? Names.Strings.types[ty] : $"type {ty}", "", -1, -1, MoveInfo.GetPP(DsContext, pk), null);
        }
        if (_table?.RomMoves is { } rm)
        {
            try
            {
                if (rm.Facts(MoveFromPk(pk)) is { } f)
                    return f;
            }
            catch (InvalidDataException) { }
        }
        if (pk >= Foreign || pk > Gen3Mon.RetailMoveMax)
            return null;
        return RetailFacts(pk);
    }

    /// <summary>Retail: PKHeX knows each move's type and PP (power and accuracy need the game's ROM).</summary>
    private static MoveFacts RetailFacts(ushort move)
    {
        int type = MoveInfo.GetType(move, EntityContext.Gen3);
        var types = Names.Strings.types;
        return new MoveFacts(type < types.Length ? types[type] : $"type {type}", "", -1, -1, MoveInfo.GetPP(EntityContext.Gen3, move), null);
    }

    private static readonly Lazy<IReadOnlyList<(string Name, ushort Pk)>> RetailHeld = new(() =>
    {
        var names = GameInfo.Strings.GetItemStrings(EntityContext.Gen3, GameVersion.FR);
        return BlankSaveFile.Get(GameVersion.FR).HeldItems.ToArray().Where(i => i != 0 && i < names.Length)
            .Select(i => (names[i], i)).ToList();
    });

    /// <summary>
    /// Items a Pokémon can hold in this game, by this game's own names, with the value PK space stores
    /// (retail Gen 3 index, or <see cref="Foreign"/> + this game's id for items only it has). Key items are left out.
    /// Retail and games without an item table get the 244 Gen 3 holdable items.
    /// </summary>
    public IReadOnlyList<(string Name, ushort Pk)> HeldItems()
    {
        if (_ds != null)
        {
            var names = GameInfo.Strings.GetItemStrings(DsContext, _ds.Version);
            return _ds.HeldItems.ToArray().Where(i => i != 0 && i < names.Length && names[i].Length > 0).Select(i => (names[i], i)).ToList();
        }
        if (_table == null || NationalIds)
            return RetailHeld.Value;
        var holdable = RetailHeld.Value.Select(x => x.Pk).ToHashSet();
        var seen = new HashSet<ushort>();
        var list = new List<(string, ushort)>();
        for (int native = 1; native <= 1023; native++)
        {
            string name;
            if (_table.TryItem(native, out _, out var tableName))
                name = tableName.Trim();
            else if (native <= 376 && ItemNational(native) != null)
                name = RetailHeld.Value.FirstOrDefault(x => x.Pk == native).Name ?? "";
            else
                continue;
            ushort pk = ItemToPk(native);
            if (name.Length == 0 || name.Contains('?') || name.Equals("NONE", StringComparison.OrdinalIgnoreCase)
                || pk < Foreign && !holdable.Contains(pk) || !seen.Add(pk))
                continue;
            list.Add((name, pk));
        }
        return list;
    }

    private bool HomeSpecies(int id, int national) => NationalIds ? id == national : id <= Gen3Mon.RetailSpeciesMax && SpeciesConverter.GetNational3((ushort)id) == national;

    /// <summary>National species for a native id, as the readers name it; null when unknown.</summary>
    public int? SpeciesNational(int native)
    {
        if (native <= 0)
            return null;
        if (NationalIds)
            return native <= 1025 ? native : null;
        if (_table != null && _table.TrySpecies(native, out var nat, out var form))
            return form == 0 ? nat : null;
        if (native <= Gen3Mon.RetailSpeciesMax && (_table == null || !_table.OwnsAllSpecies))
        {
            int n = SpeciesConverter.GetNational3((ushort)native);
            return n == 0 ? null : n;
        }
        return null;
    }

    public int? MoveNational(int native)
    {
        if (native <= 0)
            return null;
        if (NationalIds)
            return native <= 919 ? native : null;
        if (_table != null && _table.TryMove(native, out var m, out _))
            return m == 0 ? null : m;
        return native <= Gen3Mon.RetailMoveMax && (_table == null || !_table.OwnsAllMoves) ? native : null;
    }

    /// <summary>National item for a native id (expansion items aren't known yet).</summary>
    public int? ItemNational(int native)
    {
        if (native <= 0 || NationalIds)
            return null;
        if (_table != null && _table.TryItem(native, out var it, out _))
            return it == 0 ? null : it;
        if (native > 376)
            return null;
        int n = ItemConverter.GetItemFuture3((ushort)native);
        return n == 0 ? null : n;
    }

    public int? NativeSpecies(int national) => _table == null
        ? (national is > 0 and <= 386 ? SpeciesConverter.GetInternal3((ushort)national) : null)
        : _speciesBack.TryGetValue(national, out var id) ? id : null;

    public int? NativeMove(int national) => _table == null
        ? (national is > 0 and <= Gen3Mon.RetailMoveMax ? national : null)
        : _moveBack.TryGetValue(national, out var id) ? id : null;

    public int? NativeItem(int national)
    {
        if (_table == null)
            return ItemConverter.GetItemOld3((ushort)national) is var i and > 0 and <= 376 ? i : null;
        return _itemBack.TryGetValue(national, out var id) ? id : null;
    }

    // ---- native <-> PK space

    public ushort SpeciesToPk(int native)
    {
        if (native == 0)
            return 0;
        return SpeciesNational(native) is { } n and <= 386 ? SpeciesConverter.GetInternal3((ushort)n) : (ushort)(Foreign + native);
    }

    public int SpeciesFromPk(ushort pk)
    {
        if (pk == 0)
            return 0;
        if (pk >= Foreign)
            return pk - Foreign;
        int national = SpeciesConverter.GetNational3(pk);
        return NativeSpecies(national) ?? throw new InvalidDataException($"{Names.SpeciesName((ushort)national)} doesn't exist in this game.");
    }

    public ushort MoveToPk(int native)
    {
        if (native == 0)
            return 0;
        return MoveNational(native) is { } n and <= Gen3Mon.RetailMoveMax ? (ushort)n : (ushort)(Foreign + native);
    }

    public int MoveFromPk(ushort pk)
    {
        if (pk == 0)
            return 0;
        if (pk >= Foreign)
            return pk - Foreign;
        return NativeMove(pk) ?? throw new InvalidDataException($"The move {Names.MoveName(pk)} doesn't exist in this game.");
    }

    /// <summary>PK space keeps retail Gen 3 item indexes (what PK3 stores).</summary>
    public ushort ItemToPk(int native)
    {
        if (native == 0)
            return 0;
        return ItemNational(native) is { } n && ItemConverter.GetItemOld3((ushort)n) is var g and > 0 and <= 376 ? g : (ushort)(Foreign + native);
    }

    public int ItemFromPk(ushort pk)
    {
        if (pk == 0)
            return 0;
        if (pk >= Foreign)
            return pk - Foreign;
        int national = ItemConverter.GetItemFuture3(pk);
        return NativeItem(national) ?? throw new InvalidDataException($"The item {Names.ItemName((ushort)national)} doesn't exist in this game.");
    }
}

/// <summary>
/// Gen 3 struct layouts that aren't retail, to and from PK space (decrypted, PKHeX's
/// substructure order, retail bit layout). What PK space can't hold (Heart &amp; Soul's
/// 5-bit ball, CFRU's hidden ability and Gigantamax flag, expansion's tera type and
/// 12-letter nicknames...) is taken back from the original struct when it's written.
/// </summary>
public static class NativeCodec
{
    public const int Stored = 80, Party = 100, Compressed = 58;

    private static ushort U16(byte[] d, int at) => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at));
    private static uint U32(byte[] d, int at) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at));
    private static void W16(byte[] d, int at, int v) => BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(at), (ushort)v);
    private static void W32(byte[] d, int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(at), v);

    public static ushort Checksum(byte[] d)
    {
        ushort sum = 0;
        for (int i = 0x20; i < 0x50; i += 2)
            sum += U16(d, i);
        return sum;
    }

    private static PK3 ToPk(byte[] d)
    {
        W16(d, 0x1C, Checksum(d));
        return new PK3(d);
    }

    private static int RetailBall(int ball) => ball is >= 1 and <= 15 ? ball : (int)PKHeX.Core.Ball.Poke;

    private static void MapIds(byte[] d, IdMap map, bool toPk)
    {
        if (toPk)
        {
            W16(d, 0x20, map.SpeciesToPk(U16(d, 0x20)));
            W16(d, 0x22, map.ItemToPk(U16(d, 0x22)));
            for (int i = 0; i < 4; i++)
                W16(d, 0x2C + 2 * i, map.MoveToPk(U16(d, 0x2C + 2 * i)));
        }
        else
        {
            W16(d, 0x20, map.SpeciesFromPk(U16(d, 0x20)));
            W16(d, 0x22, map.ItemFromPk(U16(d, 0x22)));
            for (int i = 0; i < 4; i++)
                W16(d, 0x2C + 2 * i, map.MoveFromPk(U16(d, 0x2C + 2 * i)));
        }
    }

    // ---------------------------------------------------------------- Heart & Soul 3DS

    public static PK3 HnsToPk(byte[] native, IdMap map)
    {
        var d = (byte[])native.Clone();
        PokeCrypto.Decrypt3(d);
        MapIds(d, map, toPk: true);
        ushort met = U16(d, 0x46);
        uint iv = U32(d, 0x48), rib = U32(d, 0x4C);
        int ball = (met >> 11) & 0x1F;
        W16(d, 0x46, (met & 0x7FF) | (RetailBall(ball) << 11) | (int)((iv & 1) << 15));
        W32(d, 0x48, ((iv >> 1) & 0x3FFFFFFF) | ((iv >> 31) << 30) | ((rib & 1) << 31));
        W32(d, 0x4C, rib & ~1u);
        return ToPk(d);
    }

    public static byte[] HnsFromPk(PK3 pk, byte[]? orig, IdMap map, bool party)
    {
        var d = pk.Data[..(party ? Party : Stored)].ToArray();
        MapIds(d, map, toPk: false);
        ushort met = U16(d, 0x46);
        uint iv = U32(d, 0x48), rib = U32(d, 0x4C);
        int ball = (met >> 11) & 0xF;
        if (Decrypted(orig) is { } o && RetailBall((U16(o, 0x46) >> 11) & 0x1F) == ball)
            ball = (U16(o, 0x46) >> 11) & 0x1F;
        W16(d, 0x46, (met & 0x7FF) | (ball << 11));
        W32(d, 0x48, (uint)(met >> 15) | ((iv & 0x3FFFFFFF) << 1) | (((iv >> 30) & 1) << 31));
        W32(d, 0x4C, (rib & ~1u) | (iv >> 31));
        W16(d, 0x1C, Checksum(d));
        PokeCrypto.Encrypt3(d);
        return d;
    }

    private static byte[]? Decrypted(byte[]? orig)
    {
        if (orig == null || orig.All(b => b == 0))
            return null;
        var d = (byte[])orig.Clone();
        PokeCrypto.Decrypt3(d);
        return d;
    }

    // ---------------------------------------------------------------- CFRU

    /// <summary>CFRU's 58-byte box mon as an 80-byte unencrypted struct (no PP, contest stats or ribbons).</summary>
    public static byte[] CfruUnpack(byte[] c)
    {
        var d = new byte[Stored];
        c.AsSpan(0, 0x1C).CopyTo(d);
        W16(d, 0x20, U16(c, 0x1C));
        W16(d, 0x22, U16(c, 0x1E));
        W32(d, 0x24, U32(c, 0x20));
        d[0x28] = c[0x24];
        d[0x29] = c[0x25];
        d[0x2A] = c[0x26];
        ulong bits = 0;
        for (int i = 0; i < 5; i++)
            bits |= (ulong)c[0x27 + i] << (8 * i);
        for (int i = 0; i < 4; i++)
            W16(d, 0x2C + 2 * i, (int)((bits >> (10 * i)) & 0x3FF));
        c.AsSpan(0x2C, 6).CopyTo(d.AsSpan(0x38));
        c.AsSpan(0x32, 8).CopyTo(d.AsSpan(0x44));
        return d;
    }

    public static byte[] CfruPack(byte[] d)
    {
        var c = new byte[Compressed];
        d.AsSpan(0, 0x1C).CopyTo(c);
        W16(c, 0x1C, U16(d, 0x20));
        W16(c, 0x1E, U16(d, 0x22));
        W32(c, 0x20, U32(d, 0x24));
        c[0x24] = d[0x28];
        c[0x25] = d[0x29];
        c[0x26] = d[0x2A];
        ulong bits = 0;
        for (int i = 0; i < 4; i++)
        {
            int mv = U16(d, 0x2C + 2 * i);
            if (mv > 0x3FF)
                throw new InvalidDataException($"Move id {mv} doesn't fit this game's boxes.");
            bits |= (ulong)mv << (10 * i);
        }
        for (int i = 0; i < 5; i++)
            c[0x27 + i] = (byte)(bits >> (8 * i));
        d.AsSpan(0x38, 6).CopyTo(c.AsSpan(0x2C));
        d.AsSpan(0x44, 8).CopyTo(c.AsSpan(0x32));
        return c;
    }

    /// <param name="native">58 (compressed box), 80 (plain box) or 100 (party) bytes, unencrypted.</param>
    public static PK3 CfruToPk(byte[] native, IdMap map)
    {
        bool compressed = native.Length == Compressed;
        var d = compressed ? CfruUnpack(native) : (byte[])native.Clone();
        MapIds(d, map, toPk: true);
        int ball = d[0x2A];
        d[0x2A] = 0;
        d[0x2B] = 0;
        ushort met = U16(d, 0x46);
        uint iv = U32(d, 0x48);
        uint pid = U32(d, 0);
        W16(d, 0x46, (met & 0x87FF) | (RetailBall(ball) << 11));
        W32(d, 0x48, (iv & 0x7FFFFFFF) | ((pid & 1) << 31));
        var pk = ToPk(d);
        if (compressed)
        {
            // Boxes don't keep PP: the game fills it. Show full PP for the moves PKHeX knows.
            ushort[] mv = [pk.Move1, pk.Move2, pk.Move3, pk.Move4];
            for (int i = 0; i < 4; i++)
                d[0x34 + i] = (byte)(mv[i] is > 0 and <= Gen3Mon.RetailMoveMax ? pk.GetMovePP(mv[i], (pk.Data[0x28] >> (2 * i)) & 3) : 0);
            pk = ToPk(d);
        }
        return pk;
    }

    public static byte[] CfruFromPk(PK3 pk, byte[]? orig, IdMap map, int size)
    {
        var d = pk.Data[..Math.Max(size, Stored)].ToArray();
        MapIds(d, map, toPk: false);
        byte[]? o = orig == null || orig.All(b => b == 0) ? null : orig.Length == Compressed ? CfruUnpack(orig) : orig;
        ushort met = U16(d, 0x46);
        uint iv = U32(d, 0x48);
        int ball = (met >> 11) & 0xF;
        if (o != null && RetailBall(o[0x2A]) == ball)
            ball = o[0x2A];
        d[0x2A] = (byte)ball;
        d[0x2B] = o?[0x2B] ?? 0;
        W16(d, 0x46, (met & 0x87FF) | (o != null ? U16(o, 0x46) & 0x7800 : 0));
        W32(d, 0x48, (iv & 0x7FFFFFFF) | (o != null ? U32(o, 0x48) & 0x80000000 : 0));
        W16(d, 0x1C, o != null ? U16(o, 0x1C) : 0);
        return size == Compressed ? CfruPack(d) : d[..size];
    }

    // ---------------------------------------------------------------- pokeemerald-expansion

    // Newer expansion ball ids (Strange, Poké, Great, Ultra, Master, Premier...) against retail ones.
    private static readonly int[] ExpBallToRetail = [4, 4, 3, 2, 1, 12];

    public static PK3 ExpToPk(byte[] native, IdMap map)
    {
        var d = (byte[])native.Clone();
        PokeCrypto.Decrypt3(d);
        int species = U16(d, 0x20) & 0x7FF, item = U16(d, 0x22) & 0x3FF;
        uint exp = U32(d, 0x24) & 0x1FFFFF;
        int ball = U16(d, 0x2A) & 0x3F;
        W16(d, 0x20, map.SpeciesToPk(species));
        W16(d, 0x22, item == 0 ? 0 : IdMap.Foreign + item);
        W32(d, 0x24, exp);
        W16(d, 0x2A, 0);
        for (int i = 0; i < 4; i++)
            W16(d, 0x2C + 2 * i, map.MoveToPk(U16(d, 0x2C + 2 * i) & 0x7FF));
        d[0x12] &= 7;
        ushort met = U16(d, 0x46);
        W16(d, 0x46, (met & 0x87FF) | ((ball < ExpBallToRetail.Length ? ExpBallToRetail[ball] : 4) << 11));
        W32(d, 0x48, U32(d, 0x48) & 0x7FFFFFFF);
        return ToPk(d);
    }

    public static byte[] ExpFromPk(PK3 pk, byte[]? orig, IdMap map, bool party)
    {
        var d = pk.Data[..(party ? Party : Stored)].ToArray();
        var o = Decrypted(orig);
        int species = map.SpeciesFromPk(U16(d, 0x20));
        ushort pkItem = U16(d, 0x22);
        if (pkItem != 0 && pkItem < IdMap.Foreign)
            throw new InvalidDataException("This game's items aren't known yet, so a held item can't be given here.");
        int item = pkItem == 0 ? 0 : pkItem - IdMap.Foreign;
        int retailBall = (U16(d, 0x46) >> 11) & 0xF;
        int ball = Array.IndexOf(ExpBallToRetail, retailBall, 1);
        if (ball < 0)
            ball = 1;
        if (o != null && (U16(o, 0x2A) & 0x3F) is var ob && (ob < ExpBallToRetail.Length ? ExpBallToRetail[ob] : 4) == retailBall)
            ball = ob;
        W16(d, 0x20, (o != null ? U16(o, 0x20) & ~0x7FF : 0) | species);
        W16(d, 0x22, (o != null ? U16(o, 0x22) & ~0x3FF : 0) | item);
        W32(d, 0x24, (o != null ? U32(o, 0x24) & ~0x1FFFFFu : 0xFFu << 21) | (U32(d, 0x24) & 0x1FFFFF));
        W16(d, 0x2A, (o != null ? U16(o, 0x2A) & ~0x3F : 0xFF << 6) | ball);
        for (int i = 0; i < 4; i++)
        {
            int mv = map.MoveFromPk(U16(d, 0x2C + 2 * i));
            W16(d, 0x2C + 2 * i, (o != null ? U16(o, 0x2C + 2 * i) & ~0x7FF : 0) | mv);
        }
        d[0x12] = (byte)((d[0x12] & 7) | (o != null ? o[0x12] & ~7 : 0));
        ushort met = U16(d, 0x46);
        W16(d, 0x46, (met & 0x87FF) | (o != null ? U16(o, 0x46) & 0x7800 : 0));
        W32(d, 0x48, (U32(d, 0x48) & 0x7FFFFFFF) | (o != null ? U32(o, 0x48) & 0x80000000 : 0));
        W16(d, 0x1E, o != null ? U16(o, 0x1E) : 0);
        W16(d, 0x1C, Checksum(d));
        PokeCrypto.Encrypt3(d);
        return d;
    }
}
