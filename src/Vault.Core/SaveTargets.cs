using System.Buffers.Binary;
using PKHeX.Core;

namespace Vault.Core;

/// <summary>The trainer a new Pokémon is made for (the injector) and whose name fills a blank OT.</summary>
public sealed record TrainerInfo(string Ot, byte Gender, ushort Tid, ushort Sid, int Language, GameVersion Version);

/// <summary>
/// A save opened for writing. Mons go in and out in PK space (see <see cref="IdMap"/>);
/// each kind of save turns them into its own struct and rebuilds its own sectors.
/// </summary>
public abstract class SaveTarget
{
    public const int Party = -1;

    public required string Game { get; init; }
    public required PortTable? Table { get; init; }
    public IdMap Map { get; init; } = IdMap.Retail;
    public abstract TrainerInfo Trainer { get; }

    /// <summary>Retail-layout saves PKHeX writes itself (party stats, Pokédex and all).</summary>
    public virtual bool IsRetail => false;

    public abstract PKM? Get(int box, int slot);
    public abstract void Set(int box, int slot, PKM pk);

    /// <summary>Empties a box slot (removing a Pokémon from the save).</summary>
    public abstract void Clear(int box, int slot);
    /// <summary>The bytes <paramref name="pk"/> would be stored as at box/slot.</summary>
    public abstract byte[] Native(PKM pk, int box, int slot);

    /// <summary>A vault Pokémon as this save stores it (Gen 3 saves: a PK3 in this save's PK space).</summary>
    public virtual PKM FromRecord(MonRecord m) => SaveWriter.ToPk3(m, Trainer, Map);

    /// <summary>What putting a vault Pokémon at box/slot would do, for saves that check it themselves (DS games); null otherwise.</summary>
    public virtual PutCheck? Check(OpenedSave view, MonRecord m, int box, int slot) => null;

    /// <summary>A Pokémon made by the injector, living dex or an event: Gen 3 PK3s, converted where this save needs another format.</summary>
    public virtual PKM Adopt(PK3 pk) => pk;
    /// <summary>Reads stored bytes the way the vault reads this save.</summary>
    public abstract MonRecord Read(byte[] native, int box);
    /// <summary>The whole file, in its original shape.</summary>
    public abstract byte[] Build();

    public MonRecord Preview(PKM pk, int box, int slot)
    {
        if (pk is PK3 p3)
            DefaultName(p3);
        return Read(Native(pk, box, slot), box);
    }

    /// <summary>
    /// Gen 3 has no "nicknamed" flag: a Pokémon counts as un-nicknamed only while its name is exactly this game's species
    /// name (that's how evolution decides whether to rename it). A name that is the species name in another spelling
    /// (PKHeX's "BULBASAUR" going into a hack that writes "Bulbasaur", or the other way round) is set to this game's own.
    /// </summary>
    public void DefaultName(PK3 pk)
    {
        if (pk.IsEgg)
            return;
        int native;
        try { native = Map.SpeciesFromPk(pk.SpeciesInternal); }
        catch (InvalidDataException) { return; }
        int? national = Map.SpeciesNational(native);
        string? own = Table?.SpeciesNameOf(native)?.Trim();
        string? pkhex = national is > 0 and <= 386 ? SpeciesName.GetSpeciesNameGeneration((ushort)national, pk.Language is > 0 and <= 7 ? pk.Language : 2, 3) : null;
        // Only when this game's own spelling is known: its ROM's names, or a retail-layout game (PKHeX's names).
        if (own is not { Length: > 0 } && (Table != null || Map != IdMap.Retail))
            return;
        string target = own is { Length: > 0 } ? own : pkhex ?? "";
        if (target.Length == 0)
            return;
        if (target.Length > 10)
            target = target[..10];
        var now = pk.Nickname.Trim();
        bool isSpeciesName = new[] { own, pkhex, national is > 0 ? SpeciesName.GetSpeciesName((ushort)national, 2) : null }
            .Any(n => n != null && (string.Equals(now, n.Trim(), StringComparison.OrdinalIgnoreCase)
                || n.Trim().Length > 10 && string.Equals(now, n.Trim()[..10], StringComparison.OrdinalIgnoreCase)));
        if (isSpeciesName && now != target)
        {
            pk.Nickname = target;
            pk.RefreshChecksum();
        }
    }

    public static SaveTarget Open(string path, byte[] file, string game, PortTable? table)
    {
        var cart = CartSave.Normalize(file);
        var flash = (cart?.Flash ?? file).ToArray();
        switch (game)
        {
            case GameId.HnS3ds:
                table ??= PortTable.Embedded("hns3ds");
                return new Hns3dsTarget(flash, cart) { Game = game, Table = table, Map = new IdMap(table) };
            case GameId.Cfru or GameId.Unbound3ds:
                return new CfruTarget(flash, cart) { Game = game, Table = table, Map = new IdMap(table) };
        }
        if (SaveUtil.TryGetSaveFile(file, out var ds, path) && ds is SAV4 or SAV5)
            return new DsTarget(ds) { Game = game, Table = null, Map = IdMap.Ds(ds) };
        if (!SaveUtil.TryGetSaveFile(flash, out var sav, path) || sav is not SAV3 sav3)
            throw new InvalidDataException("This isn't a Gen 3 save the vault can write.");
        if (game == "emerald-expansion")
            return new ExpansionTarget(sav3, cart) { Game = game, Table = table, Map = new IdMap(Gen3Mon.Expansion.Value) };
        return new RetailTarget(sav3, cart) { Game = game, Table = table };
    }

    protected static ushort U16(byte[] d, int at) => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at));
}

/// <summary>Retail FRLG/RSE and the ports that keep their layout (FireRed 3DS, Sword &amp; Shield 3DS), through PKHeX.</summary>
public sealed class RetailTarget(SAV3 sav, CartSave? cart) : SaveTarget
{
    public override bool IsRetail => true;

    /// <summary>The PKHeX save underneath (the bag editor works on it).</summary>
    internal SAV3 Sav => sav;

    public override TrainerInfo Trainer => new(sav.OT, sav.Gender, sav.TID16, sav.SID16,
        sav.Language is > 0 and <= 7 ? sav.Language : (int)LanguageID.English,
        sav.Version is GameVersion.FR or GameVersion.LG or GameVersion.E or GameVersion.R or GameVersion.S ? sav.Version : GameVersion.FR);

    public override PKM? Get(int box, int slot)
    {
        if (box == Party)
            return slot < sav.PartyCount ? (PK3)sav.GetPartySlotAtIndex(slot) : null;
        var pk = (PK3)sav.GetBoxSlotAtIndex(box, slot);
        return pk.Species == 0 ? null : pk;
    }

    public override void Set(int box, int slot, PKM pk)
    {
        if (box == Party)
            sav.SetPartySlotAtIndex(pk, slot);
        else
            sav.SetBoxSlotAtIndex(pk, box, slot);
    }

    public override void Clear(int box, int slot) => sav.SetBoxSlotAtIndex(sav.BlankPKM, box, slot);

    public override byte[] Native(PKM pk, int box, int slot) => box == Party ? PkhexSaveReader.Party(pk) : PkhexSaveReader.Stored(pk);

    public override MonRecord Read(byte[] native, int box) => Gen3Mon.Read(native, Game, Table);

    public override byte[] Build()
    {
        var flash = sav.Write().ToArray();
        return cart != null ? cart.Rebuild(flash) : flash;
    }
}

/// <summary>Heart &amp; Soul 2.x and other pokeemerald-expansion hacks: retail sectors, expansion mons. Boxes only.</summary>
public sealed class ExpansionTarget(SAV3 sav, CartSave? cart) : SaveTarget
{
    public override TrainerInfo Trainer => new(sav.OT, sav.Gender, sav.TID16, sav.SID16, (int)LanguageID.English, GameVersion.E);

    private Span<byte> Slot(int box, int slot)
    {
        if (box == Party)
            throw new InvalidOperationException("Party Pokémon in this game can't be changed yet: put it in a box in the game first.");
        return sav.Storage.Slice(sav.GetBoxSlotOffset(box, slot), NativeCodec.Stored);
    }

    public override PKM? Get(int box, int slot)
    {
        var raw = Slot(box, slot).ToArray();
        return Gen3Mon.IsEmpty(raw) ? null : NativeCodec.ExpToPk(raw, Map);
    }

    public override byte[] Native(PKM any, int box, int slot)
    {
        var pk = (PK3)any;
        var orig = Slot(box, slot).ToArray();
        return NativeCodec.ExpFromPk(pk, Gen3Mon.IsEmpty(orig) ? null : orig, Map, party: false);
    }

    public override void Set(int box, int slot, PKM pk) => Native(pk, box, slot).CopyTo(Slot(box, slot));

    public override void Clear(int box, int slot) => Slot(box, slot).Clear();

    public override MonRecord Read(byte[] native, int box) => Gen3Mon.Read(native, Game, Table, expansion: true);

    public override byte[] Build()
    {
        var flash = sav.Write().ToArray();
        return cart != null ? cart.Rebuild(flash) : flash;
    }
}

/// <summary>
/// A Gen 3 flash image whose sectors the vault rebuilds itself: each sector's data is
/// put back where it came from, and its footer checksum is recomputed only if it held before.
/// </summary>
public abstract class SectorTarget : SaveTarget
{
    protected readonly byte[] Flash;
    protected readonly CartSave? Cart;
    protected readonly int SlotIndex;
    protected readonly int[] SectorOf;

    protected SectorTarget(byte[] flash, CartSave? cart, Func<int, int> chunkSize, string what)
    {
        Flash = flash;
        Cart = cart;
        SlotIndex = Gen3Flash.NewestSlot(flash, chunkSize, out SectorOf, out _);
        if (SlotIndex < 0)
            throw new InvalidDataException($"No complete {what} save slot to write into.");
    }

    protected Span<byte> SectorData(int id) =>
        Flash.AsSpan((SlotIndex * Gen3Flash.SectorsPerSlot + SectorOf[id]) * Gen3Flash.SectorSize, Gen3Flash.FooterId);

    protected static void Refoot(Span<byte> sector, int checksumSize)
    {
        ushort sum = Gen3Flash.Checksum(sector, checksumSize);
        BinaryPrimitives.WriteUInt16LittleEndian(sector[Gen3Flash.FooterChecksum..], sum);
    }

    protected byte[] Finish() => Cart != null ? Cart.Rebuild(Flash) : Flash;

    protected TrainerInfo TrainerFrom(byte[] sb2, GameVersion version) => new(
        StringConverter3.GetString(sb2.AsSpan(0, 8), false), sb2[8], U16(sb2, 0x0A), U16(sb2, 0x0C), (int)LanguageID.English, version);
}

/// <summary>Heart &amp; Soul 3DS (hns3ds.sav): 4084-byte sectors, 15 boxes, its own misc substructure. Boxes only.</summary>
public sealed class Hns3dsTarget : SectorTarget
{
    private readonly byte[] _sb2, _sb1, _ps;

    public Hns3dsTarget(byte[] flash, CartSave? cart) : base(flash, cart, Hns3dsSaveReader.ChunkSize, "Heart & Soul")
    {
        (_sb2, _sb1, _ps) = Hns3dsSaveReader.Gather(flash, SlotIndex, SectorOf);
    }

    public override TrainerInfo Trainer
    {
        get
        {
            var version = GameVersion.E;
            if (_sb1[Hns3dsSaveReader.Sb1PartyCount] > 0)
            {
                var lead = Gen3Mon.Read(_sb1.AsSpan(Hns3dsSaveReader.Sb1Party, NativeCodec.Party), GameId.HnS3ds, Table);
                if ((GameVersion)lead.Version is GameVersion.FR or GameVersion.LG or GameVersion.E or GameVersion.R or GameVersion.S)
                    version = (GameVersion)lead.Version;
            }
            return TrainerFrom(_sb2, version);
        }
    }

    private Span<byte> Slot(int box, int slot)
    {
        if (box == Party)
            throw new InvalidOperationException("Party Pokémon in Heart & Soul 3DS can't be changed yet: put it in a box in the game first.");
        return _ps.AsSpan(Hns3dsSaveReader.PsBoxes + (box * Hns3dsSaveReader.BoxMons + slot) * NativeCodec.Stored, NativeCodec.Stored);
    }

    public override PKM? Get(int box, int slot)
    {
        var raw = Slot(box, slot).ToArray();
        return Gen3Mon.IsEmpty(raw) ? null : NativeCodec.HnsToPk(raw, Map);
    }

    public override byte[] Native(PKM any, int box, int slot)
    {
        var pk = (PK3)any;
        var orig = Slot(box, slot).ToArray();
        return NativeCodec.HnsFromPk(pk, Gen3Mon.IsEmpty(orig) ? null : orig, Map, party: false);
    }

    public override void Set(int box, int slot, PKM pk) => Native(pk, box, slot).CopyTo(Slot(box, slot));

    public override void Clear(int box, int slot) => Slot(box, slot).Clear();

    public override MonRecord Read(byte[] native, int box) => Gen3Mon.Read(native, GameId.HnS3ds, Table);

    /// <summary>One bag slot (item u16, quantity u16) in SaveBlock1, for expansion hacks whose pockets the ROM gives.</summary>
    internal Memory<byte>? BagSlot(int sb1Offset) =>
        sb1Offset >= 0 && sb1Offset + 4 <= _sb1.Length ? _sb1.AsMemory(sb1Offset, 4) : (Memory<byte>?)null;

    /// <summary>A u32 of SaveBlock2 (where expansion hacks keep the bag's quantity key).</summary>
    internal uint Sb2U32(int at) => at + 4 <= _sb2.Length ? BinaryPrimitives.ReadUInt32LittleEndian(_sb2.AsSpan(at)) : 0;

    public override byte[] Build()
    {
        for (int id = 0; id < Gen3Flash.SectorsPerSlot; id++)
        {
            int size = Hns3dsSaveReader.ChunkSize(id);
            var sec = Flash.AsSpan((SlotIndex * Gen3Flash.SectorsPerSlot + SectorOf[id]) * Gen3Flash.SectorSize, Gen3Flash.SectorSize);
            if (id == 0)
                _sb2.AsSpan(0, size).CopyTo(sec);
            else if (id <= 4)
                _sb1.AsSpan((id - 1) * Hns3dsSaveReader.SectorData, size).CopyTo(sec);
            else if (size > 0)
                _ps.AsSpan((id - 5) * Hns3dsSaveReader.SectorData, size).CopyTo(sec);
            Refoot(sec, size);
        }
        return Finish();
    }
}

/// <summary>CFRU hacks (Unbound, Unbound 3DS, Odyssey...): 25 boxes of 58-byte mons, or 14 plain ones, and the party.</summary>
public sealed class CfruTarget : SectorTarget
{
    private const int Data = CfruSaveReader.Data;
    private readonly byte[] _sb2 = new byte[CfruSaveReader.Sb2Size], _sb1 = new byte[CfruSaveReader.Sb1Size],
        _ps = new byte[CfruSaveReader.PsSize], _parasite = new byte[CfruSaveReader.ParasiteSize], _extra = new byte[2 * Data];
    private readonly CfruSaveReader.Ram _ram = new();
    private readonly bool _plain;

    public CfruTarget(byte[] flash, CartSave? cart) : base(flash, cart, CfruSaveReader.ChunkSize, "CFRU")
    {
        for (int id = 0; id < Gen3Flash.SectorsPerSlot; id++)
        {
            var sec = SectorData(id);
            int size = CfruSaveReader.ChunkSize(id);
            var dest = id == 0 ? _sb2.AsSpan() : id <= 4 ? _sb1.AsSpan((id - 1) * Data) : _ps.AsSpan((id - 5) * Data);
            sec[..size].CopyTo(dest);
            if (Part(id) is { } part)
                sec.Slice(Data - CfruSaveReader.ParasiteParts[part], CfruSaveReader.ParasiteParts[part]).CopyTo(_parasite.AsSpan(PartAt(part)));
        }
        flash.AsSpan(30 * Gen3Flash.SectorSize, Data).CopyTo(_extra);
        flash.AsSpan(31 * Gen3Flash.SectorSize, Data).CopyTo(_extra.AsSpan(Data));
        _ram.Add(CfruSaveReader.Sb2Ram, _sb2);
        _ram.Add(CfruSaveReader.Sb1Ram, _sb1);
        _ram.Add(CfruSaveReader.PsRam, _ps);
        _ram.Add(CfruSaveReader.ParasiteRam, _parasite);
        _ram.Add(CfruSaveReader.Extra30Ram, _extra);
        _plain = CfruSaveReader.PlainBoxScore(_ps) > CfruSaveReader.CompressedScore(_ram);
    }

    private static int? Part(int id) => id switch { 0 => 0, 4 => 1, 13 => 2, _ => null };
    private static int PartAt(int part) => CfruSaveReader.ParasiteParts.Take(part).Sum();

    public override TrainerInfo Trainer => TrainerFrom(_sb2, GameVersion.FR);

    private Span<byte> Slot(int box, int slot)
    {
        if (box == Party)
        {
            if (slot < 0 || slot >= Math.Min((int)_sb1[0x34], 6))
                throw new InvalidOperationException("There's no Pokémon in that party slot.");
            return _sb1.AsSpan(0x38 + slot * NativeCodec.Party, NativeCodec.Party);
        }
        if (_plain)
            return _ps.AsSpan(4 + (box * CfruSaveReader.BoxMons + slot) * NativeCodec.Stored, NativeCodec.Stored);
        if (box is >= 19 and <= 21 && Cart is { Shape: CartShape.Half })
            throw new InvalidOperationException($"Box {box + 1} isn't in this 64 KB save file.");
        return _ram.At(CfruSaveReader.BoxAddress(box) + (uint)(slot * CfruSaveReader.MonSize), CfruSaveReader.MonSize);
    }

    private bool Empty(byte[] raw) => U16(raw, raw.Length == NativeCodec.Compressed ? 0x1C : 0x20) == 0;

    public override PKM? Get(int box, int slot)
    {
        var raw = Slot(box, slot).ToArray();
        return Empty(raw) ? null : NativeCodec.CfruToPk(raw, Map);
    }

    public override byte[] Native(PKM any, int box, int slot)
    {
        var pk = (PK3)any;
        var orig = Slot(box, slot).ToArray();
        var d = NativeCodec.CfruFromPk(pk, Empty(orig) ? null : orig, Map, orig.Length);
        if (box == Party)
            PartyStats(d, orig);
        return d;
    }

    /// <summary>
    /// A party Pokémon keeps its level and stats in the save (the game only works them out on level up), so they're
    /// worked out again here from the game's own base stats: the ROM's when it's open, else the official ones.
    /// HP keeps the damage it had taken.
    /// </summary>
    private void PartyStats(byte[] d, byte[] orig)
    {
        int native = U16(d, 0x20);
        byte[]? b = Table?.BaseStats(native);
        int[] bs;
        int growth;
        if (b != null)
        {
            bs = [b[0], b[1], b[2], b[3], b[4], b[5]];
            growth = b[0x13];
        }
        else
        {
            var sp = Map.SpeciesNational(native) ?? throw new InvalidOperationException("This Pokémon's base stats aren't known without the game's ROM, so its party stats can't be worked out. Open the ROM in Games first.");
            var pi = PersonalTable.E[sp];
            bs = [pi.HP, pi.ATK, pi.DEF, pi.SPE, pi.SPA, pi.SPD];
            growth = pi.EXPGrowth;
        }
        uint exp = BitConverter.ToUInt32(d, 0x24);
        int level = Experience.GetLevel(exp, (byte)growth);
        uint iv = BitConverter.ToUInt32(d, 0x48);
        int nature = (int)(BitConverter.ToUInt32(d, 0) % 25);
        // Stored order: HP, Atk, Def, Spe, SpA, SpD (EVs at 0x38 in the same order).
        var stat = new int[6];
        for (int i = 0; i < 6; i++)
        {
            int ivi = (int)((iv >> (5 * i)) & 31), ev = d[0x38 + i];
            int core = (2 * bs[i] + ivi + ev / 4) * level / 100;
            if (i == 0)
                stat[i] = bs[0] == 1 ? 1 : core + level + 10;
            else
            {
                int up = nature / 5 + 1, down = nature % 5 + 1; // stat order Atk, Def, Spe, SpA, SpD
                int v = core + 5;
                stat[i] = i == up && up != down ? v * 110 / 100 : i == down && up != down ? v * 90 / 100 : v;
            }
        }
        int oldMax = U16(orig, 0x58), oldHp = U16(orig, 0x56);
        int hp = oldMax == 0 ? stat[0] : Math.Clamp(stat[0] - (oldMax - oldHp), oldHp == 0 ? 0 : 1, stat[0]);
        d[0x54] = (byte)level;
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(0x56), (ushort)hp);
        for (int i = 0; i < 6; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(0x58 + 2 * i), (ushort)stat[i]);
    }

    public override void Set(int box, int slot, PKM pk)
    {
        var native = Native(pk, box, slot);
        native.CopyTo(Slot(box, slot));
        if (Dex is { } dex && Read(native, box) is { Species: > 0, IsEgg: false } m)
            dex.MarkCaught(m.Species);
    }

    public override void Clear(int box, int slot) => Slot(box, slot).Clear();

    private CfruDex? _dex;
    private bool _dexLooked;

    /// <summary>Where this hack keeps its Pokédex flags, worked out from the save itself; null when it can't be told.</summary>
    internal CfruDex? Dex
    {
        get
        {
            if (!_dexLooked)
            {
                _dexLooked = true;
                var have = new List<ushort>();
                for (int b = -1; b < (_plain ? 14 : CfruSaveReader.Boxes); b++)
                    for (int sl = 0; sl < (b < 0 ? Math.Min((int)_sb1[0x34], 6) : CfruSaveReader.BoxMons); sl++)
                    {
                        try
                        {
                            var raw = Slot(b < 0 ? Party : b, sl).ToArray();
                            if (!Empty(raw) && Read(raw, b < 0 ? Party : b) is { Species: > 0, IsEgg: false, ChecksumOk: true } m)
                                have.Add(m.Species);
                        }
                        catch (Exception)
                        {
                            // A box this save doesn't have (64 KB file): skip it.
                        }
                    }
                _dex = CfruDex.Find(_sb1, _sb2, have);
            }
            return _dex;
        }
    }

    /// <summary>Odyssey keeps the tail of sector 13 at this RAM address (CFRU proper puts its "parasite" block elsewhere).</summary>
    private const uint OdysseySector13Tail = 0x0203C424;

    /// <summary>
    /// The save bytes behind a bag pocket at a GBA RAM address: SaveBlock1, else either CFRU's own places (its
    /// "parasite" block and sectors 30/31: Unbound) or, with <paramref name="odyssey"/>, the tail of sector 13 the way
    /// Odyssey keeps it. Null when the address isn't in this save that way.
    /// </summary>
    /// <summary>One 4-byte bag slot (item, quantity) at a GBA RAM address, or null when it isn't in this save that way.</summary>
    internal Memory<byte>? BagSlot(uint ram, bool odyssey) =>
        BagBytes(ram, 4, odyssey) is { } at ? at.Buffer.AsMemory(at.Offset, 4) : (Memory<byte>?)null;

    private (byte[] Buffer, int Offset)? BagBytes(uint ram, int length, bool odyssey)
    {
        if (ram >= CfruSaveReader.Sb1Ram && ram + length <= CfruSaveReader.Sb1Ram + _sb1.Length)
            return (_sb1, (int)(ram - CfruSaveReader.Sb1Ram));
        if (odyssey)
        {
            int tail = PartAt(2), tailLen = CfruSaveReader.ParasiteParts[2];
            return ram >= OdysseySector13Tail && ram + length <= OdysseySector13Tail + tailLen
                ? (_parasite, tail + (int)(ram - OdysseySector13Tail)) : null;
        }
        if (ram >= CfruSaveReader.ParasiteRam && ram + length <= CfruSaveReader.ParasiteRam + _parasite.Length)
            return (_parasite, (int)(ram - CfruSaveReader.ParasiteRam));
        if (ram >= CfruSaveReader.Extra30Ram && ram + length <= CfruSaveReader.Extra30Ram + _extra.Length)
            return (_extra, (int)(ram - CfruSaveReader.Extra30Ram));
        return null;
    }

    /// <summary>The XOR key Gen 3 puts on bag quantities (SaveBlock2 0xF20; 0 when the hack turns it off).</summary>
    internal ushort BagKey => U16(_sb2, 0xF20);

    public override MonRecord Read(byte[] native, int box) => native.Length == NativeCodec.Compressed
        ? CfruSaveReader.ReadBoxMon(native, Game, Table)
        : CfruSaveReader.ReadPartyMon(native, Game, Table);

    public override byte[] Build()
    {
        for (int id = 0; id < Gen3Flash.SectorsPerSlot; id++)
        {
            int size = CfruSaveReader.ChunkSize(id);
            var sec = Flash.AsSpan((SlotIndex * Gen3Flash.SectorsPerSlot + SectorOf[id]) * Gen3Flash.SectorSize, Gen3Flash.SectorSize);
            var src = id == 0 ? _sb2.AsSpan() : id <= 4 ? _sb1.AsSpan((id - 1) * Data) : _ps.AsSpan((id - 5) * Data);
            src[..size].CopyTo(sec);
            if (Part(id) is { } part)
                _parasite.AsSpan(PartAt(part), CfruSaveReader.ParasiteParts[part]).CopyTo(sec[(Data - CfruSaveReader.ParasiteParts[part])..]);
            Refoot(sec, size);
        }
        for (int k = 0; k < 2; k++)
        {
            var sec = Flash.AsSpan((30 + k) * Gen3Flash.SectorSize, Gen3Flash.SectorSize);
            bool footed = Gen3Flash.Checksum(sec, Data) == BinaryPrimitives.ReadUInt16LittleEndian(sec[Gen3Flash.FooterChecksum..]);
            _extra.AsSpan(k * Data, Data).CopyTo(sec);
            if (footed)
                Refoot(sec, Data);
        }
        return Finish();
    }
}


/// <summary>
/// A CFRU hack's Pokédex seen/caught flags (one bit per National Dex number). Unbound keeps 999 of each in SaveBlock1
/// at 0x310/0x38D; others (Odyssey) keep Fire Red's 416 in SaveBlock2 at 0x5C/0x28. Which one is in use is told
/// from the save: the Pokémon already in it must nearly all be marked caught there, and everything caught also seen.
/// </summary>
internal sealed class CfruDex
{
    private readonly byte[] _block;
    private readonly int _seen, _owned, _bytes;

    private CfruDex(byte[] block, int seen, int owned, int bytes) => (_block, _seen, _owned, _bytes) = (block, seen, owned, bytes);

    public static CfruDex? Find(byte[] sb1, byte[] sb2, IReadOnlyCollection<ushort> have)
    {
        if (have.Count < 3)
            return null;
        CfruDex? best = null;
        double bestScore = 0;
        foreach (var d in new[] { new CfruDex(sb1, 0x310, 0x38D, 125), new CfruDex(sb2, 0x5C, 0x28, 52) })
        {
            var fits = have.Where(sp => (sp - 1) / 8 < d._bytes).ToList();
            if (fits.Count < have.Count * 0.9)
                continue;
            double score = fits.Count(d.Caught) / (double)fits.Count;
            bool ownedAreSeen = Enumerable.Range(0, d._bytes).All(i => (d._block[d._owned + i] & ~d._block[d._seen + i]) == 0);
            if (score >= 0.8 && ownedAreSeen && score > bestScore)
                (best, bestScore) = (d, score);
        }
        return best;
    }

    public bool Caught(ushort national) => (_block[_owned + (national - 1) / 8] >> ((national - 1) % 8) & 1) != 0;

    public void MarkCaught(ushort national)
    {
        if (national == 0 || (national - 1) / 8 >= _bytes)
            return;
        byte bit = (byte)(1 << ((national - 1) % 8));
        _block[_seen + (national - 1) / 8] |= bit;
        _block[_owned + (national - 1) / 8] |= bit;
    }
}
