using PKHeX.Core;

namespace Vault.Core;

/// <summary>What would happen if a mon went into a save: red stops it, amber says what changes.</summary>
public sealed class PutCheck
{
    public List<string> Red { get; } = new();
    public List<string> Amber { get; } = new();
    public bool CanPut => Red.Count == 0;
    public override string ToString() =>
        string.Join("\n", Red.Select(r => "RED   " + r).Concat(Amber.Select(a => "AMBER " + a)));
}

/// <summary>
/// Puts vault mons into saves. Only Gen 3 saves PKHeX writes are supported so far:
/// retail FireRed/LeafGreen/Ruby/Sapphire/Emerald (any cartridge shape) and our FireRed
/// and Sword &amp; Shield 3DS ports. The save is backed up first, written atomically in
/// the same file shape, then read back to check the mon landed.
/// </summary>
public static class SaveWriter
{
    private const int Gen3ItemMax = 376;

    public static PutCheck Check(OpenedSave target, MonRecord m, int box, int slot, IdMap? map = null)
    {
        map ??= IdMap.Retail;
        bool retail = map == IdMap.Retail;
        var c = new PutCheck();
        if (!Writable(target, out var why))
        {
            c.Red.Add(why);
            return c;
        }
        if (box < 0 || box >= target.Boxes.Count || slot < 0 || slot >= target.Boxes[box].Slots.Length)
            c.Red.Add($"There is no box {box + 1} slot {slot + 1} in this save.");
        else if (target.Boxes[box].Slots[slot] != null)
            c.Red.Add($"Box {box + 1} slot {slot + 1} isn't empty.");

        if (m.Species == 0)
            c.Red.Add($"The vault doesn't know what species this is ({m.SpeciesName}), so it can't be converted.");
        else if (m.Species > 386 && map.NativeSpecies(m.Species) == null)
            c.Red.Add(retail ? $"{m.SpeciesName} (#{m.Species}) doesn't exist in Generation 3 games." : $"{m.SpeciesName} (#{m.Species}) isn't in this game.");
        else if (m.Species > 386 && Gen3Mon.Personal(m.Species, 0) == null)
            c.Red.Add($"The vault doesn't know {m.SpeciesName}'s growth rate yet, so it can't be converted.");
        else if (m.Form > 0 && m.Species != (ushort)Species.Unown)
            c.Red.Add($"{m.SpeciesName}'s form ({m.Form}) can't be told apart in this game yet.");
        if (retail && m.Format is "pk4" or "pk5")
            c.Red.Add($"{m.SpeciesName} is from a DS game (Gen {m.Format[2]}); Pokémon only move up, never back down to a GBA game.");
        if (!m.ChecksumOk)
            c.Red.Add("This Pokémon's data failed its checksum when it was read; it won't be written anywhere.");
        if (c.Red.Count > 0)
            return c;

        if (IsSameGen3(m))
        {
            if (!retail)
                c.Amber.Add("This game's Pokédex isn't updated: it shows as caught once the game sees it (or never, for some hacks).");
            return c;   // the game's own bytes go back unchanged
        }

        string where = retail ? "in Generation 3" : "in this game";
        foreach (var mv in m.Moves)
            if (!MoveFits(mv.Move, map))
                c.Amber.Add($"Move {mv.Name} doesn't exist {where} and will be removed.");
        if (m.Moves.All(mv => !MoveFits(mv.Move, map)))
            c.Amber.Add("No moves would be left, so it will get the first move it learns.");
        if (m.HeldItem != 0 || m.NativeHeldItem != 0)
        {
            if (m.HeldItem == 0 || ItemFor(m.HeldItem, map) == 0)
                c.Amber.Add($"Held item {m.HeldItemName} doesn't exist {where} and will be removed.");
        }
        if (!retail && box >= 0)
            c.Amber.Add("This game's Pokédex isn't updated: it shows as caught once the game sees it (or never, for some hacks).");
        if (m.AbilitySlot == 2)
            c.Amber.Add("Its hidden ability can't be carried over yet; it gets its first normal ability.");
        if (m.Ball > 12)
            c.Amber.Add("Its ball doesn't exist in Generation 3; it will be in a Poké Ball.");
        if (retail)
        {
            // A Pokémon rebuilt from a hack or port: say plainly if the real game would see it as not legal.
            try
            {
                var tr = new TrainerInfo(m.OtName, (byte)(m.OtGender == "F" ? 1 : 0), m.Tid, m.Sid,
                    m.Language is > 0 and <= 7 ? m.Language : 2, GameVersion.FR);
                var la = new LegalityAnalysis(ToPk3(m, tr));
                if (!la.Valid)
                    c.Amber.Add("It came from a hack, so PKHeX's legality check will flag it in this game: " + Legality.FirstProblem(la));
            }
            catch (Exception) { }
        }
        return c;
    }

    /// <summary>
    /// Writes <paramref name="m"/> into box/slot (0-based) straight away. Throws if the check is red,
    /// or amber and not accepted. Returns the backup path. (The app stages changes in a
    /// <see cref="SaveSession"/> and writes them on Save instead.)
    /// </summary>
    public static string Put(OpenedSave target, MonRecord m, int box, int slot, BackupStore backups, bool acceptAmber)
    {
        var session = SaveSession.Open(target.Path, target.Game is GameId.FireRed3ds or GameId.SwSh3ds or GameId.HnS3ds or GameId.Unbound3ds or GameId.Cfru ? target.Game : null);
        session.Stage(m, box, slot, acceptAmber);
        var backup = session.Commit(backups);
        target.Boxes[box].Slots[slot] = session.View.Boxes[box].Slots[slot];
        return backup;
    }

    public static bool Writable(OpenedSave target, out string why)
    {
        if (!target.ChecksumsOk)
        {
            why = "This save's checksums don't match the way the vault read it, so it may be a format the vault doesn't understand (a ROM hack read as a retail game?). Nothing will be written to it.";
            return false;
        }
        if (Path.GetFileName(target.Path).Equals("hns3ds-pksm.sav", StringComparison.OrdinalIgnoreCase))
        {
            why = "This is the copy Heart & Soul 3DS makes for PKSM. Open hns3ds.sav (same folder) instead: that's the game's real save.";
            return false;
        }
        why = target.Game switch
        {
            GameId.HnS3ds or GameId.Unbound3ds or GameId.Cfru or "emerald-expansion" => "",
            GameId.FireRed3ds or GameId.SwSh3ds or "fr" or "lg" or "e" or "r" or "s" or "frlg" or "rs" => "",
            _ when DsTarget.IsDsGame(target.Game) => "",
            _ => $"Writing into {target.GameName} saves isn't supported yet (Generation 3 and DS games only for now).",
        };
        return why.Length == 0;
    }

    /// <summary>A plain retail Gen 3 struct whose bytes can go back as they are.</summary>
    private static bool IsSameGen3(MonRecord m) => VaultStore.RetailPk3(m) != null;

    internal static bool MoveFits(ushort national, IdMap map) =>
        national != 0 && (national <= Gen3Mon.RetailMoveMax || (map != IdMap.Retail && map.NativeMove(national) != null));

    /// <summary>The PK-space item for a national item id, 0 if this game has no such item.</summary>
    private static ushort ItemFor(ushort national, IdMap map)
    {
        if (ItemConverter.GetItemOld3(national) is var g and > 0 and <= Gen3ItemMax && (map == IdMap.Retail || map.NativeItem(national) != null))
            return g;
        return map != IdMap.Retail && !map.NationalIds && map.NativeItem(national) is { } n ? (ushort)(IdMap.Foreign + n) : (ushort)0;
    }

    /// <summary>
    /// The mon as a PK3 (in <see cref="IdMap"/>'s PK space) for a save with trainer <paramref name="tr"/>:
    /// its own bytes when it's retail Gen 3, otherwise rebuilt from the record.
    /// </summary>
    public static PK3 ToPk3(MonRecord m, TrainerInfo tr, IdMap? map = null)
    {
        map ??= IdMap.Retail;
        if (VaultStore.RetailPk3(m) is { } raw)
            return new PK3(raw);

        var pi = Gen3Mon.Personal(m.Species, 0) ?? throw new InvalidOperationException($"{m.SpeciesName} can't be converted.");
        bool gen3 = m.Species <= 386;
        var pk = new PK3
        {
            Species = gen3 ? m.Species : (ushort)1,
            PID = m.Pid,
            TID16 = m.Tid,
            SID16 = m.Sid,
            OriginalTrainerName = m.OtName.Length > 0 ? m.OtName : tr.Ot,
            OriginalTrainerGender = (byte)(m.OtGender == "F" ? 1 : 0),
            Language = m.Language is > 0 and <= 7 ? m.Language : (int)LanguageID.English,
            OriginalTrainerFriendship = (byte)Math.Clamp(m.Friendship, 0, 255),
            Ball = (byte)(m.Ball is >= 1 and <= 12 ? m.Ball : (int)PKHeX.Core.Ball.Poke),
            MetLevel = (byte)Math.Clamp(m.MetLevel, 0, 100),
            MetLocation = (ushort)(m.MetLocation is >= 0 and <= 255 ? m.MetLocation : 255),
            Version = m.Version is >= 1 and <= 5 ? (GameVersion)m.Version : GameVersion.FR,
            IsEgg = m.IsEgg,
        };
        pk.EXP = Math.Min(m.Exp, Experience.GetEXP(100, pi.EXPGrowth));
        if (m.Species == (ushort)Species.Unown)
            pk.Form = EntityPID.GetUnownForm3(m.Pid);
        if (gen3)
        {
            pk.AbilityNumber = m.AbilitySlot == 1 ? 2 : 1;
            if (m.AbilitySlot == 1 && PersonalTable.E[m.Species] is var pe && (pe.Ability2 == 0 || pe.Ability2 == pe.Ability1))
                pk.AbilityNumber = 1;
        }
        else
            pk.AbilityBit = m.AbilitySlot == 1;

        string species = gen3 ? SpeciesName.GetSpeciesNameGeneration(m.Species, pk.Language, 3) : Names.SpeciesName(m.Species);
        var nick = m.IsEgg ? SpeciesName.GetEggName((int)LanguageID.English, 3) : m.Nickname;
        bool nicknamed = !m.IsEgg && nick.Length > 0 && !string.Equals(nick, species, StringComparison.OrdinalIgnoreCase);
        var shown = nicknamed ? nick : gen3 ? species : species.ToUpperInvariant();
        pk.Nickname = shown.Length > 10 ? shown[..10] : shown;
        pk.IsNicknamed = nicknamed;
        // The games pad the trainer name with 0xFF after its end, not zeros: keep that, so a Pokémon that visited a hack
        // comes back byte for byte as it left.
        var ot = pk.OriginalTrainerName;
        StringConverter3.SetString(pk.OriginalTrainerTrash, ot.AsSpan(), 7, pk.Japanese, StringConverterOption.ClearFF);

        pk.IV_HP = m.Ivs[0]; pk.IV_ATK = m.Ivs[1]; pk.IV_DEF = m.Ivs[2];
        pk.IV_SPE = m.Ivs[3]; pk.IV_SPA = m.Ivs[4]; pk.IV_SPD = m.Ivs[5];
        pk.EV_HP = m.Evs[0]; pk.EV_ATK = m.Evs[1]; pk.EV_DEF = m.Evs[2];
        pk.EV_SPE = m.Evs[3]; pk.EV_SPA = m.Evs[4]; pk.EV_SPD = m.Evs[5];

        var moves = m.Moves.Where(x => MoveFits(x.Move, map)).Take(4).ToList();
        if (moves.Count == 0)
        {
            ushort first = 0;
            if (gen3)
            {
                var learn = LearnSource3FR.Instance.GetLearnset(m.Species, 0);
                first = learn.GetMoveRange((byte)Math.Max(1, m.Level)).ToArray().LastOrDefault();
            }
            pk.Move1 = first != 0 ? first : (ushort)Move.Tackle;
            pk.Move1_PP = pk.GetMovePP(pk.Move1, 0);
        }
        else
        {
            // CFRU's compressed box Pokémon keep no PP (the game fills it when they leave the box): fill it here too.
            for (int i = 0; i < moves.Count; i++)
            {
                var mv = moves[i];
                bool retailMove = mv.Move <= Gen3Mon.RetailMoveMax;
                pk.SetMove(i, retailMove ? mv.Move : (ushort)(IdMap.Foreign + map.NativeMove(mv.Move)!.Value));
                pk.SetPPUp(i, mv.PpUps);
                int max = MoveInfo.GetPP(EntityContext.Gen9, mv.Move) * (5 + mv.PpUps) / 5;
                pk.SetPP(i, Math.Min(m.Format == "cfru58" ? int.MaxValue : mv.Pp, retailMove ? pk.GetMovePP(mv.Move, mv.PpUps) : max));
            }
        }

        if (m.HeldItem != 0 && ItemFor(m.HeldItem, map) is var item and > 0)
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(pk.Data[0x22..], item);
        if (!gen3)
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(pk.Data[0x20..], (ushort)(IdMap.Foreign + map.NativeSpecies(m.Species)!.Value));

        pk.RefreshChecksum();
        return pk;
    }
}

file static class PkExt
{
    public static void SetMove(this PK3 pk, int i, ushort move)
    {
        switch (i) { case 0: pk.Move1 = move; break; case 1: pk.Move2 = move; break; case 2: pk.Move3 = move; break; default: pk.Move4 = move; break; }
    }

    public static void SetPPUp(this PK3 pk, int i, int ups)
    {
        switch (i) { case 0: pk.Move1_PPUps = ups; break; case 1: pk.Move2_PPUps = ups; break; case 2: pk.Move3_PPUps = ups; break; default: pk.Move4_PPUps = ups; break; }
    }

    public static void SetPP(this PK3 pk, int i, int pp)
    {
        switch (i) { case 0: pk.Move1_PP = pp; break; case 1: pk.Move2_PP = pp; break; case 2: pk.Move3_PP = pp; break; default: pk.Move4_PP = pp; break; }
    }
}
