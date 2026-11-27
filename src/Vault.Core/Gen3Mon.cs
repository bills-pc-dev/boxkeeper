using PKHeX.Core;

namespace Vault.Core;

/// <summary>A Gen 3-family mon's fields, however the game packed them (retail encrypted, CFRU plain or compressed).</summary>
public sealed class Gen3Fields
{
    public uint Pid, OtId, Exp;
    public byte[] Nickname = new byte[10], OtName = new byte[7];
    public int Language, Friendship, Ball, MetLocation, MetLevel, Version, Pokerus, PpUps;
    public bool IsEgg, OtFemale, ChecksumOk = true, HiddenAbility;
    public int AbilityBit;
    public int Species, Item;
    public int[] Moves = new int[4], Pp = new int[4], Ivs = new int[6], Evs = new int[6];
    public int PartyLevel;      // from the party struct, 0 for box mons
}

/// <summary>
/// Gen 3 mons into <see cref="MonRecord"/>s. Retail structs (80/100 bytes, encrypted as
/// stored) go through PKHeX's PK3; <see cref="Build"/> then names species, moves and
/// items, with a <see cref="PortTable"/> for ids past the retail ranges.
/// </summary>
public static class Gen3Mon
{
    public const int RetailSpeciesMax = 411;   // internal ids: 1-251, 252-276 unused, 277-411 Hoenn
    public const int RetailMoveMax = 354;
    public const int Stored3 = 80, Party3 = 100;

    public static bool IsEmpty(ReadOnlySpan<byte> stored) => !stored.ContainsAnyExcept((byte)0);

    /// <summary>
    /// True if a retail-encrypted struct is really pokeemerald-expansion's (Heart &amp; Soul 2.x
    /// and other Emerald-expansion hacks): its checksum holds, but the species word carries
    /// extra bits (tera type) above the 11-bit species.
    /// </summary>
    public static bool LooksExpansion(ReadOnlySpan<byte> stored)
    {
        var pk = new PK3(stored[..Stored3].ToArray());
        return pk.ChecksumValid && pk.SpeciesInternal > 0x7FF;
    }

    /// <summary>A retail-format struct (encrypted, 80 or 100 bytes).</summary>
    /// <param name="expansion">Decode pokeemerald-expansion's bitfields (species 11 bits, item 10, exp 21,
    /// moves 11, ball in the growth substruct; ids are national for species and moves).</param>
    public static MonRecord Read(ReadOnlySpan<byte> stored, string origin, PortTable? table, bool expansion = false)
    {
        var raw = stored.ToArray();
        var pk = new PK3(raw.Length >= Party3 ? raw[..Party3] : raw[..Stored3]);
        var data = pk.Data;
        var f = new Gen3Fields
        {
            Pid = pk.PID,
            OtId = pk.ID32,
            Exp = pk.EXP,
            Language = pk.Language,
            Friendship = pk.OriginalTrainerFriendship,
            Ball = pk.Ball,
            MetLocation = pk.MetLocation,
            MetLevel = pk.MetLevel,
            Version = (int)pk.Version,
            Pokerus = data[0x44],
            IsEgg = pk.IsEgg,
            OtFemale = pk.OriginalTrainerGender == 1,
            ChecksumOk = pk.ChecksumValid,
            AbilityBit = pk.AbilityBit ? 1 : 0,
            Species = pk.SpeciesInternal,
            Item = BitConverter.ToUInt16(data.Slice(0x22, 2)),      // raw id; PKHeX's HeldItem converts
            Moves = [pk.Move1, pk.Move2, pk.Move3, pk.Move4],
            Pp = [pk.Move1_PP, pk.Move2_PP, pk.Move3_PP, pk.Move4_PP],
            PpUps = data[0x28],
            Ivs = [pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPE, pk.IV_SPA, pk.IV_SPD],
            Evs = [pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPE, pk.EV_SPA, pk.EV_SPD],
            PartyLevel = raw.Length >= Party3 ? pk.Stat_Level : 0,
        };
        data.Slice(0x08, 10).CopyTo(f.Nickname);
        data.Slice(0x14, 7).CopyTo(f.OtName);
        if (origin == GameId.HnS3ds)
            HnsMisc(data, f);
        if (expansion)
        {
            f.Species = BitConverter.ToUInt16(data.Slice(0x20, 2)) & 0x7FF;
            f.Item = BitConverter.ToUInt16(data.Slice(0x22, 2)) & 0x3FF;
            f.Exp = BitConverter.ToUInt32(data.Slice(0x24, 4)) & 0x1FFFFF;
            f.Ball = BitConverter.ToUInt16(data.Slice(0x2A, 2)) & 0x3F;
            for (int i = 0; i < 4; i++)
                f.Moves[i] = BitConverter.ToUInt16(data.Slice(0x2C + 2 * i, 2)) & 0x7FF;
            ushort met = BitConverter.ToUInt16(data.Slice(0x46, 2));
            f.MetLevel = met & 0x7F;
            f.Version = (met >> 7) & 0xF;
            f.OtFemale = (met >> 15) != 0;
            f.AbilityBit = 0;
            return Build(f, raw, "pk3x", origin, table ?? Expansion.Value);
        }
        return Build(f, raw, "pk3", origin, table);
    }

    /// <summary>
    /// Heart &amp; Soul widened the ball to 5 bits, which pushes the misc substruct along by one bit
    /// (as GCC packs pokemonHnS's PokemonSubstruct3): the u16 at +2 is met level 7, game 4, ball 5;
    /// the u32 at +4 is OT gender (bit 0), six 5-bit IVs from bit 1, egg (bit 31); the ability bit
    /// is bit 0 of the ribbon word at +8. Read the retail way, a 31 Sp. Def IV looks like an egg.
    /// </summary>
    private static void HnsMisc(ReadOnlySpan<byte> data, Gen3Fields f)
    {
        ushort met = BitConverter.ToUInt16(data.Slice(0x46, 2));
        uint iv = BitConverter.ToUInt32(data.Slice(0x48, 4));
        uint rib = BitConverter.ToUInt32(data.Slice(0x4C, 4));
        f.MetLevel = met & 0x7F;
        f.Version = (met >> 7) & 0xF;
        f.Ball = (met >> 11) & 0x1F;
        f.OtFemale = (iv & 1) != 0;
        for (int k = 0; k < 6; k++)
            f.Ivs[k] = (int)((iv >> (1 + 5 * k)) & 31);
        f.IsEgg = (iv >> 31) != 0;
        f.AbilityBit = (int)(rib & 1);
    }

    /// <summary>pokeemerald-expansion: species and moves already use national numbers; items don't (unknown without the ROM).</summary>
    public static readonly Lazy<PortTable> Expansion = new(() =>
    {
        var t = new PortTable("pokeemerald-expansion") { OwnsAllSpecies = true, OwnsAllMoves = true, NationalIds = true };
        return t;
    });

    public static MonRecord Build(Gen3Fields f, byte[] raw, string format, string origin, PortTable? table)
    {
        var r = new MonRecord
        {
            Origin = origin,
            Format = format,
            RawBase64 = Convert.ToBase64String(raw),
            NativeSpecies = f.Species,
            Nickname = StringConverter3.GetString(f.Nickname, f.Language == 1),
            IsEgg = f.IsEgg,
            Exp = f.Exp,
            Nature = ((Nature)(f.Pid % 25)).ToString(),
            AbilitySlot = f.HiddenAbility ? 2 : f.AbilityBit,
            Pid = f.Pid,
            Tid = (ushort)f.OtId,
            Sid = (ushort)(f.OtId >> 16),
            OtName = StringConverter3.GetString(f.OtName, f.Language == 1),
            OtGender = f.OtFemale ? "F" : "M",
            Friendship = f.Friendship,
            Ball = f.Ball,
            MetLevel = f.MetLevel,
            MetLocation = f.MetLocation,
            Version = f.Version,
            Language = f.Language,
            ChecksumOk = f.ChecksumOk,
            Ivs = f.Ivs,
            Evs = f.Evs,
        };
        uint x = (f.OtId >> 16) ^ (f.OtId & 0xFFFF) ^ (f.Pid >> 16) ^ (f.Pid & 0xFFFF);
        r.IsShiny = x < 8;
        if (!f.ChecksumOk)
            r.Warnings.Add("checksum doesn't match (bad egg or damaged data)");

        // Species
        int sp = f.Species;
        if (table is { NationalIds: true })
        {
            if (sp is > 0 and <= 1025)
                r.Species = (ushort)sp;
        }
        else if (table != null && table.TrySpecies(sp, out var nat, out var form))
        {
            (r.Species, r.Form) = (nat, form);
            if (table.IsFormUnsure(sp))
                r.Warnings.Add($"species id {sp} is a form of {Names.SpeciesName(nat)} the vault can't tell apart yet");
        }
        else if (sp is > 0 and <= RetailSpeciesMax && (table == null || !table.OwnsAllSpecies))
            r.Species = SpeciesConverter.GetNational3((ushort)sp);
        if (r.Species == 0 && sp > RetailSpeciesMax && !f.IsEgg && table == null
            && Names.TrySpecies(r.Nickname, out var guess, out var guessForm) && guess > 386)
        {
            // Port builds (Sword & Shield 3DS) give new species their own ids; an un-nicknamed
            // mon still carries the species name, so use that rather than show it as unknown.
            (r.Species, r.Form) = (guess, guessForm);
            r.Warnings.Add($"species id {sp} named from the Pokémon's own name ({Names.SpeciesName(guess)}); add the game's species table to be sure");
        }
        if (r.Species == 0)
        {
            r.SpeciesName = table?.SpeciesNameOf(sp) is { } n ? $"{n} (#{sp})" : $"unknown species #{sp}";
            r.Warnings.Add($"species id {sp} isn't matched in the {(table?.Name ?? "retail")} table");
        }
        else
        {
            r.SpeciesName = Names.SpeciesName(r.Species);
            if (r.Species == (ushort)PKHeX.Core.Species.Unown)
                r.Form = (byte)EntityPID.GetUnownForm3(r.Pid);
        }
        if (r.IsEgg)
            r.Nickname = "Egg";

        // Held item
        int item = f.Item;
        r.NativeHeldItem = item;
        if (item != 0)
        {
            string portName = "";
            if (table is { NationalIds: true })
                r.HeldItem = 0;      // expansion item ids aren't retail or national
            else if (table != null && table.TryItem(item, out var ni, out portName))
                r.HeldItem = ni;
            else if (item <= 376)
                r.HeldItem = (ushort)ItemConverter.GetItemFuture3((ushort)item);
            r.HeldItemName = r.HeldItem != 0 ? Names.ItemName(r.HeldItem)
                : portName.Length > 0 ? portName.Replace('_', ' ') : $"unknown item #{item}";
            if (r.HeldItem == 0)
                r.Warnings.Add(portName.Length > 0 ? $"held item {portName} exists only in this game" : $"held item id {item} unknown");
        }

        // Moves
        for (int i = 0; i < 4; i++)
        {
            int m = f.Moves[i];
            if (m == 0)
                continue;
            ushort national = 0;
            string? portMove = null;
            if (table is { NationalIds: true })
                national = m <= 919 ? (ushort)m : (ushort)0;
            else if (table != null && table.TryMove(m, out var tm, out portMove))
                national = tm;
            else if (m <= RetailMoveMax && (table == null || !table.OwnsAllMoves))
                national = (ushort)m;
            if (national == 0)
                r.Warnings.Add(portMove != null ? $"move {portMove} (id {m}) exists only in this game" : $"move id {m} unknown");
            int ups = (f.PpUps >> (2 * i)) & 3;
            r.Moves.Add(new MoveSlot(m, national, national != 0 ? Names.MoveName(national) : portMove ?? $"unknown move #{m}", f.Pp[i], ups));
        }

        // Level and gender need growth rate and gender ratio, looked up by national id.
        var pi = Personal(r.Species, r.Form);
        if (pi != null)
        {
            r.Level = Experience.GetLevel(r.Exp, pi.EXPGrowth);
            r.Gender = pi.Genderless ? "-" : pi.OnlyFemale ? "F" : pi.OnlyMale ? "M" : (r.Pid & 0xFF) < pi.Gender ? "F" : "M";
        }
        else
        {
            r.Level = f.PartyLevel;
        }
        return r;
    }

    public static IPersonalInfo? Personal(ushort species, byte form)
    {
        if (species == 0)
            return null;
        if (species <= 386)
            return PersonalTable.E.GetFormEntry(species, form);
        foreach (IPersonalTable t in new IPersonalTable[] { PersonalTable.SV, PersonalTable.LA, PersonalTable.USUM, PersonalTable.SWSH })
        {
            if (t.IsSpeciesInGame(species))
                return t.GetFormEntry(species, form);
        }
        return null;
    }
}
