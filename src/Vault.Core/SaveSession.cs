using PKHeX.Core;

namespace Vault.Core;

/// <summary>
/// An open save with changes waiting to be written (PKSM/PKHeX style): Pokémon put into it
/// show straight away in <see cref="View"/>, but the file only changes on <see cref="Commit"/>,
/// which backs it up first, writes everything in the file's own shape, reads it back and
/// restores the backup if anything didn't land. <see cref="Undo"/> and <see cref="Discard"/>
/// drop staged changes.
/// </summary>
public sealed class SaveSession
{
    /// <summary>A staged change. Box -1 is the party. <see cref="Pk"/> is the Pokémon that will be written (kept as a copy).</summary>
    public sealed record Change(string Kind, MonRecord Mon, int Box, int Slot, MonRecord Preview, MonRecord? Previous, PKM Pk);

    public const int Party = -1;

    private readonly string? _game;
    private readonly PortTable? _table;

    /// <summary>The ROM / port table this save was opened with (hacks), or null.</summary>
    public PortTable? Table => _table;
    private byte[] _fileBytes;
    private readonly List<Change> _changes = new();

    public string Path { get; }
    /// <summary>The save as it will be after Save: the file's contents plus staged changes.</summary>
    public OpenedSave View { get; private set; }
    public IReadOnlyList<Change> Changes => _changes;
    public bool Dirty => _changes.Count > 0;

    private SaveSession(string path, string? game, PortTable? table)
    {
        Path = path;
        _game = game;
        _table = table;
        _fileBytes = File.ReadAllBytes(path);
        View = SaveOpener.Open(path, game, table);
    }

    public static SaveSession Open(string path, string? game = null, PortTable? table = null) => new(path, game, table);

    public bool IsPending(int box, int slot) => _changes.Any(c => c.Box == box && c.Slot == slot);

    public bool CanWrite(out string why) => SaveWriter.Writable(View, out why);

    /// <summary>The mon at box/slot (box -1 = party) as it will be written, staged edits included.</summary>
    public PKM? GetPk(int box, int slot)
    {
        if (_changes.LastOrDefault(c => c.Box == box && c.Slot == slot) is { } staged)
            return staged.Kind == "remove" ? null : staged.Pk.Clone();
        return Target.Get(box, slot);
    }

    /// <summary>The mon at box/slot when this is a Gen 3 save (the editors work on PK3s), else null.</summary>
    public PK3? GetPk3(int box, int slot) => GetPk(box, slot) as PK3;

    /// <summary>True for DS saves (Diamond to Black 2/White 2), which PKHeX writes and checks itself.</summary>
    public bool IsDs => Target is DsTarget;

    /// <summary>True when this save's party can be changed (retail layouts and CFRU hacks such as Odyssey and Unbound).</summary>
    public bool CanChangeParty => Target.IsRetail || Target is CfruTarget;

    private SaveTarget? _target;

    /// <summary>The file as it is on disk, opened for writing (never changed: Commit builds a fresh one).</summary>
    private SaveTarget Target => _target ??= NewTarget();

    /// <summary>The save as the writer sees it (the bag editor reads hacks' pockets through it).</summary>
    internal SaveTarget WriteTarget => Target;

    private SaveTarget NewTarget()
    {
        if (!SaveWriter.Writable(View, out var why))
            throw new InvalidOperationException(why);
        return SaveTarget.Open(Path, _fileBytes, View.Game, _table);
    }

    /// <summary>The ids this save uses (retail for PKHeX layouts).</summary>
    public IdMap Map => Target.Map;

    /// <summary>Finds where a mon in <see cref="View"/> sits: (-1, i) for the party.</summary>
    public (int Box, int Slot)? Locate(MonRecord m)
    {
        int p = View.Party.IndexOf(m);
        if (p >= 0)
            return (Party, p);
        for (int b = 0; b < View.Boxes.Count; b++)
        {
            int i = Array.IndexOf(View.Boxes[b].Slots, m);
            if (i >= 0)
                return (b, i);
        }
        return null;
    }

    /// <summary>Stages an edit of the mon at box/slot. Nothing is written until <see cref="Commit"/>.</summary>
    public Change StageEdit(int box, int slot, MonEdit edit)
    {
        if (!CanWrite(out var why))
            throw new InvalidOperationException(why);
        if (box == Party && !CanChangeParty)
            throw new InvalidOperationException("Party Pokémon in this game can't be edited yet: put it in a box in the game, save there, then edit it here.");
        var pk = GetPk(box, slot) ?? throw new InvalidOperationException("There's no Pokémon there.");
        var previous = Get(box, slot);
        // PKHeX works out retail party stats; CFRU works them out from the hack's own base stats when it writes.
        edit.Apply(pk, isParty: box == Party && Target.IsRetail);
        var preview = Target.Preview(pk, box, slot);
        if (edit.Moves != null && !preview.Moves.Select(x => x.Native).Where(x => x != 0)
                .SequenceEqual(edit.Moves.Where(x => x != 0).Select(x => Target.Map.MoveFromPk(x))))
            throw new InvalidOperationException("The moves didn't come out as chosen, so nothing was changed. Please tell Claude which moves you picked.");
        if (!preview.ChecksumOk || preview.IsEgg != pk.IsEgg || (previous != null && preview.Species != (edit.EvolveTo ?? previous.Species)))
            throw new InvalidOperationException("The edit didn't read back correctly, so nothing was changed.");
        var change = new Change("edit", previous ?? preview, box, slot, preview, previous, pk.Clone());
        _changes.Add(change);
        Set(box, slot, preview);
        return change;
    }

    /// <summary>Stages taking a Pokémon out of a box (the slot becomes empty). Nothing is written until Commit.</summary>
    public Change StageRemove(int box, int slot)
    {
        if (!CanWrite(out var why))
            throw new InvalidOperationException(why);
        if (box == Party)
            throw new InvalidOperationException("Party Pokémon can't be removed here (the game needs at least one, and the party has no gaps). Put it in a box in the game first.");
        var pk = GetPk(box, slot) ?? throw new InvalidOperationException("There's no Pokémon there.");
        var previous = Get(box, slot)!;
        var change = new Change("remove", previous, box, slot, previous, previous, pk.Clone());
        _changes.Add(change);
        Set(box, slot, (MonRecord?)null);
        return change;
    }

    /// <summary>
    /// Makes a new Pokémon as if this save's trainer caught it now (the injector): their OT and ID,
    /// a Poké Ball, the moves it knows at that level, random nature and IVs. Staged into box/slot.
    /// </summary>
    public Change StageNew(ushort species, int level, int box, int slot, GameVersion? from = null)
    {
        if (!CanWrite(out var why))
            throw new InvalidOperationException(why);
        if (!CanMake(species))
            throw new InvalidOperationException($"{Names.SpeciesName(species)} isn't in this game.");
        if (box < 0 || box >= View.Boxes.Count || View.Boxes[box].Slots[slot] != null)
            throw new InvalidOperationException($"Box {box + 1} slot {slot + 1} isn't free.");
        PKM pk = DsSav is { } ds
            ? LivingDex.Legal(species, Target.Trainer, new LivingDexOptions { Level = LivingDexLevel.Fixed, FixedLevel = Math.Clamp(level, 1, 100) }, from, ds).Pk
              ?? throw new InvalidOperationException($"PKHeX couldn't make a legal {Names.SpeciesName(species)} from any {(ds.Generation == 4 ? "Diamond to SoulSilver" : "Black or White")} encounter.")
            : MakeLegal(species, level, from) ?? MakeNew(species, level);
        var preview = Target.Preview(pk, box, slot);
        var change = new Change("new", preview, box, slot, preview, null, pk.Clone());
        _changes.Add(change);
        Set(box, slot, preview);
        return change;
    }

    /// <summary>The Pokémon New Pokémon would make for this save (not staged).</summary>
    public PK3 MakeNew(ushort species, int level)
    {
        level = Math.Clamp(level, 1, 100);
        return species <= 386 ? NewPk3(Target.Trainer, species, level)
            : SaveWriter.ToPk3(NewRecord(Target.Trainer, species, level, Target.Map), Target.Trainer, Target.Map);
    }

    /// <summary>
    /// Retail Gen 3 saves: a Pokémon PKHeX passes as legal, from a real encounter (in <paramref name="from"/> when it
    /// has one, else any Gen 3 game) caught by this save's trainer, at <paramref name="level"/> or the lowest level
    /// above it that's legal. Null for hacks and species past #386, or when no legal one can be made.
    /// </summary>
    public PK3? MakeLegal(ushort species, int level, GameVersion? from = null)
    {
        if (!IsRetailMap || species is 0 or > 386)
            return null;
        var e = LivingDex.Legal(species, Target.Trainer, new LivingDexOptions { Level = LivingDexLevel.Fixed, FixedLevel = Math.Clamp(level, 1, 100) }, from);
        return e.Pk as PK3;
    }

    /// <summary>The games New Pokémon can say it was caught in (this save's game first). Empty when legality can't be checked.</summary>
    public IReadOnlyList<(string Name, GameVersion Version)> LegalOrigins(ushort species)
    {
        if (DsSav is { } ds)
            return [];   // DS games: made from an encounter of the save's own generation, no choice needed
        if (!IsRetailMap || species is 0 or > 386)
            return [];
        var own = Target.Trainer.Version;
        return LivingDex.Gen3Versions.OrderBy(v => v == own ? 0 : 1)
            .Select(v => (v switch { GameVersion.FR => "FireRed", GameVersion.LG => "LeafGreen", GameVersion.R => "Ruby", GameVersion.S => "Sapphire", GameVersion.E => "Emerald", _ => "Colosseum / XD" }, v))
            .ToList();
    }

    /// <summary>This save's trainer (OT, IDs, game), as new Pokémon get it.</summary>
    public TrainerInfo Trainer => Target.Trainer;

    /// <summary>True for retail-numbered saves (FRLG/RSE and the ports that keep their layout), where PKHeX can check legality.</summary>
    public bool IsRetailMap => Target.Map == IdMap.Retail;

    /// <summary>The PKHeX save behind a DS game (Diamond to White 2); null for GBA games.</summary>
    internal SaveFile? DsSav => (Target as DsTarget)?.Sav;

    /// <summary>Stages every ready entry of a <see cref="LivingDex"/> plan. Returns how many went in.</summary>
    public int StageLivingDex(LivingDexPlan plan)
    {
        if (!CanWrite(out var why))
            throw new InvalidOperationException(why);
        int n = 0;
        foreach (var e in plan.Ready)
        {
            if (View.Boxes[e.Box].Slots[e.Slot] != null || IsPending(e.Box, e.Slot))
                continue;
            var pk = e.Pk!.Clone();
            var preview = Target.Preview(pk, e.Box, e.Slot);
            if (preview.Species != e.Species || preview.IsEgg)
                throw new InvalidOperationException($"{e.Name} didn't read back correctly, so the living dex stopped there (the ones before it are staged; Undo or Discard to drop them).");
            _changes.Add(new Change("livingdex", preview, e.Box, e.Slot, preview, null, pk.Clone()));
            Set(e.Box, e.Slot, preview);
            n++;
        }
        return n;
    }

    /// <summary>A real event Pokémon (see <see cref="Events"/>) with its original OT, ID and moves, staged into box/slot.</summary>
    public Change StageEvent(EventGift gift, int box, int slot)
    {
        if (!CanWrite(out var why))
            throw new InvalidOperationException(why);
        if (!CanMake(gift.Species))
            throw new InvalidOperationException($"{Names.SpeciesName(gift.Species)} isn't in this game.");
        if (box < 0 || box >= View.Boxes.Count || View.Boxes[box].Slots[slot] != null)
            throw new InvalidOperationException($"Box {box + 1} slot {slot + 1} isn't free.");
        var pk = gift.Make(Target.Trainer, DsSav);
        // A hack without the item it was given out holding (Odyssey has no Salac Berry): it comes without one.
        if (pk.HeldItem != 0 && Target.Map != IdMap.Retail && Target.Map.NativeItem(ItemConverter.GetItemFuture3((ushort)pk.HeldItem)) == null)
            pk.HeldItem = 0;
        var preview = Target.Preview(pk, box, slot);
        if (preview.Species != gift.Species || preview.Tid != pk.TID16 || preview.IsEgg)
            throw new InvalidOperationException("The event Pokémon didn't read back correctly, so nothing was changed.");
        var change = new Change("event", preview, box, slot, preview, null, pk.Clone());
        _changes.Add(change);
        Set(box, slot, preview);
        return change;
    }

    /// <summary>National numbers New Pokémon can make here: #1-386, plus every later one this game has (hacks and the HnS ports).</summary>
    public IReadOnlyList<ushort> NewSpecies()
    {
        var list = new List<ushort>();
        for (ushort n = 1; n <= Pokedex.NationalMax; n++)
            if (CanMake(n))
                list.Add(n);
        return list;
    }

    private bool CanMake(ushort n) => DsSav is { } ds ? n > 0 && n <= ds.MaxSpeciesID : n is > 0 and <= Pokedex.NationalMax
        && (n <= 386 ? Target.Map == IdMap.Retail || Target.Map.NativeSpecies(n) != null
                     : Target.Map != IdMap.Retail && Target.Map.NativeSpecies(n) != null && Gen3Mon.Personal(n, 0) != null);

    /// <summary>
    /// A just-caught record for a species past #386, for <see cref="SaveWriter.ToPk3"/> to turn into this game's ids:
    /// level-up moves from the newest game that has it (only those this game has), random PID and IVs.
    /// </summary>
    public static MonRecord NewRecord(TrainerInfo sav, ushort species, int level, IdMap map)
    {
        var rnd = new Random();
        var pi = Gen3Mon.Personal(species, 0) ?? throw new InvalidOperationException($"{Names.SpeciesName(species)} isn't known.");
        var moves = LatestLevelMoves(species, level).Where(m => SaveWriter.MoveFits(m, map)).TakeLast(4)
            .Select(m => new MoveSlot(m, m, Names.Strings.movelist[m], MoveInfo.GetPP(EntityContext.Gen9, m), 0)).ToList();
        return new MonRecord
        {
            Species = species,
            SpeciesName = Names.SpeciesName(species),
            Nickname = Names.SpeciesName(species),
            Level = level,
            Exp = Experience.GetEXP((byte)level, pi.EXPGrowth),
            Pid = (uint)rnd.NextInt64(0x1_0000_0000),
            AbilitySlot = rnd.Next(2),
            Tid = sav.Tid,
            Sid = sav.Sid,
            OtName = sav.Ot,
            OtGender = sav.Gender == 1 ? "F" : "M",
            Language = sav.Language,
            Friendship = pi.BaseFriendship,
            Ball = (int)Ball.Poke,
            MetLevel = level,
            MetLocation = 0xFF,
            Version = (int)sav.Version,
            Ivs = Enumerable.Range(0, 6).Select(_ => rnd.Next(32)).ToArray(),
            Moves = moves,
        };
    }

    /// <summary>Moves learnt by level up to <paramref name="level"/>, from the newest game with a learnset for it.</summary>
    public static ushort[] LatestLevelMoves(ushort species, int level)
    {
        foreach (var src in new ILearnSource[] { LearnSource9SV.Instance, LearnSource8SWSH.Instance, LearnSource8BDSP.Instance, LearnSource7USUM.Instance, LearnSource6AO.Instance, LearnSource5B2W2.Instance, LearnSource4HGSS.Instance })
        {
            ushort[] moves;
            try { moves = src.GetLearnset(species, 0).GetMoveRange((byte)level).ToArray(); }
            catch (IndexOutOfRangeException) { continue; }
            if (moves.Length > 0)
                return moves.Where(m => m != 0).Distinct().ToArray();
        }
        return [];
    }

    public static PK3 NewPk3(TrainerInfo sav, ushort species, int level)
    {
        var rnd = new Random();
        var pi = PersonalTable.E[species];
        var pk = new PK3
        {
            Species = species,
            Language = sav.Language,
            OriginalTrainerName = sav.Ot,
            OriginalTrainerGender = sav.Gender,
            TID16 = sav.Tid,
            SID16 = sav.Sid,
            Version = sav.Version,
            Ball = (byte)Ball.Poke,
            MetLevel = (byte)level,
            MetLocation = 0xFF,
            OriginalTrainerFriendship = pi.BaseFriendship,
        };
        pk.Nickname = SpeciesName.GetSpeciesNameGeneration(species, pk.Language, 3);
        pk.CurrentLevel = (byte)level;
        pk.PID = (uint)rnd.NextInt64(0x1_0000_0000);
        pk.AbilityBit = pi.Ability2 != 0 && pi.Ability2 != pi.Ability1 && rnd.Next(2) == 1;
        pk.IV_HP = rnd.Next(32); pk.IV_ATK = rnd.Next(32); pk.IV_DEF = rnd.Next(32);
        pk.IV_SPE = rnd.Next(32); pk.IV_SPA = rnd.Next(32); pk.IV_SPD = rnd.Next(32);
        var learn = (sav.Version is GameVersion.FR or GameVersion.LG ? (ILearnSource)LearnSource3FR.Instance : LearnSource3E.Instance);
        var moves = learn.GetLearnset(species, 0).GetMoveRange((byte)level).ToArray().Distinct().TakeLast(4).ToArray();
        if (moves.Length == 0)
            moves = [(ushort)Move.Tackle];
        new MonEdit { Moves = moves }.Apply(pk, isParty: false);
        return pk;
    }

    private MonRecord? Get(int box, int slot) =>
        box == Party ? View.Party.ElementAtOrDefault(slot) : View.Boxes[box].Slots[slot];

    private void Set(int box, int slot, MonRecord? m)
    {
        if (m != null && _table?.Sprites != null)
            m.Rom ??= _table;
        if (box == Party)
        {
            if (m != null)
                View.Party[slot] = m;
        }
        else
            View.Boxes[box].Slots[slot] = m;
    }

    public PutCheck Check(MonRecord m, int box, int slot)
    {
        if (!SaveWriter.Writable(View, out _))
            return SaveWriter.Check(View, m, box, slot, null);
        var c = Target.Check(View, m, box, slot) ?? SaveWriter.Check(View, m, box, slot, Target.Map);
        if (Target is CfruTarget { Dex: not null })
            c.Amber.RemoveAll(a => a.Contains("Pokédex isn't updated", StringComparison.Ordinal));   // it is, here
        return c;
    }

    /// <summary>Stages a Pokémon for box/slot (0-based). Nothing is written until <see cref="Commit"/>.</summary>
    public Change Stage(MonRecord m, int box, int slot, bool acceptAmber)
    {
        var check = Check(m, box, slot);
        if (!check.CanPut)
            throw new InvalidOperationException(string.Join(" ", check.Red));
        if (check.Amber.Count > 0 && !acceptAmber)
            throw new InvalidOperationException("Changes need accepting first: " + string.Join(" ", check.Amber));

        // Preview exactly what will be written (moves dropped, ability fixed...), read the way the vault reads saves.
        var pk = Target.FromRecord(m);
        var preview = Target.Preview(pk, box, slot);
        var change = new Change("put", m, box, slot, preview, null, pk.Clone());
        _changes.Add(change);
        Set(box, slot, preview);
        return change;
    }

    public Change? Undo()
    {
        if (_changes.Count == 0)
            return null;
        var last = _changes[^1];
        _changes.RemoveAt(_changes.Count - 1);
        Set(last.Box, last.Slot, last.Previous);
        return last;
    }

    public void Discard()
    {
        _changes.Clear();
        View = SaveOpener.Open(Path, _game, _table);
    }

    /// <summary>The PKHeX save under retail layouts (null for hacks and the HnS/Unbound ports).</summary>
    internal SAV3? RetailSav => (Target as RetailTarget)?.Sav;

    /// <summary>
    /// Writes a change made straight on a fresh target (the bag editor): backup first, write, reopen,
    /// and restore the backup unless <paramref name="check"/> passes on the reopened file.
    /// </summary>
    internal string CommitWith(BackupStore backups, Action<SaveTarget> change, Func<SaveSession, bool> check)
    {
        if (!File.ReadAllBytes(Path).AsSpan().SequenceEqual(_fileBytes))
            throw new IOException("The save file changed on disk since it was opened (a game or another app wrote it). Open it again.");
        var target = NewTarget();
        change(target);
        var bytes = target.Build();
        var backup = backups.Backup(Path, View.Game);
        AtomicFile.WriteAllBytes(Path, bytes);
        bool ok;
        SaveSession? again = null;
        try
        {
            again = Open(Path, _game, _table);
            ok = again.View.ChecksumsOk && check(again);
        }
        catch (Exception)
        {
            ok = false;
        }
        if (!ok)
        {
            backups.Restore(backup, Path, View.Game);
            throw new InvalidDataException("The written save didn't read back correctly, so it was restored from the backup.");
        }
        _fileBytes = bytes;
        _target = null;
        View = again!.View;
        return backup;
    }

    /// <summary>Writes every staged change. Returns the backup made first ("" when there was nothing to write).</summary>
    /// <summary>The vault's history gets a line for each change written to a save (the vault owns the backups folder).</summary>
    private void LogToVault(BackupStore backups)
    {
        var root = System.IO.Path.GetDirectoryName(backups.Root);
        if (root == null || !File.Exists(System.IO.Path.Combine(root, "vault.json")))
            return;
        string where(Change c) => c.Box == Party ? $"the party slot {c.Slot + 1}" : $"box {c.Box + 1} slot {c.Slot + 1}";
        int n = 0;
        foreach (var c in _changes)
        {
            if (n++ == 40)
            {
                VaultHealth.AppendLog(root, $"…and {_changes.Count - 40} more changes to {View.GameName}");
                break;
            }
            var mon = $"{c.Preview.SpeciesName} Lv{c.Preview.Level}";
            VaultHealth.AppendLog(root, c.Kind switch
            {
                "put" => $"put {c.Mon.Uid ?? "-"} {mon} into {View.GameName} {where(c)}".Replace(" - ", " "),
                "remove" => $"Removed {mon} from {View.GameName} {where(c)} (the save was backed up first)",
                "edit" => $"Edited {mon} in {View.GameName} {where(c)}",
                "livingdex" or "new" => $"Made a new {mon} in {View.GameName} {where(c)}",
                "event" => $"Made the event {mon} in {View.GameName} {where(c)}",
                _ => $"{c.Kind} {mon} in {View.GameName} {where(c)}",
            });
        }
    }

    public string Commit(BackupStore backups)
    {
        if (!Dirty)
            return "";
        if (!File.ReadAllBytes(Path).AsSpan().SequenceEqual(_fileBytes))
            throw new IOException("The save file changed on disk since it was opened (a game or another app wrote it). Discard and open it again.");

        var target = NewTarget();
        foreach (var c in _changes)
            if (c.Kind == "remove")
                target.Clear(c.Box, c.Slot);
            else
                target.Set(c.Box, c.Slot, c.Pk.Clone());
        var bytes = target.Build();

        var backup = backups.Backup(Path, View.Game);
        AtomicFile.WriteAllBytes(Path, bytes);

        var again = SaveOpener.Open(Path, _game, _table);
        var last = _changes.GroupBy(c => (c.Box, c.Slot)).Select(g => g.Last());
        bool ok = again.ChecksumsOk && last.All(c => c.Kind == "remove"
            ? again.Boxes.ElementAtOrDefault(c.Box)?.Slots.ElementAtOrDefault(c.Slot) == null
            : (c.Box == Party ? again.Party.ElementAtOrDefault(c.Slot) : again.Boxes.ElementAtOrDefault(c.Box)?.Slots.ElementAtOrDefault(c.Slot)) is { } got
            && got.Pid == c.Preview.Pid && got.Species == c.Preview.Species && got.Level == c.Preview.Level
            && got.Ivs.SequenceEqual(c.Preview.Ivs) && got.Moves.Select(x => x.Move).SequenceEqual(c.Preview.Moves.Select(x => x.Move)));
        if (!ok)
        {
            backups.Restore(backup, Path, View.Game);
            throw new InvalidDataException("The written save didn't read back correctly, so it was restored from the backup.");
        }
        LogToVault(backups);
        _fileBytes = bytes;
        _target = null;
        _changes.Clear();
        View = again;
        return backup;
    }
}
