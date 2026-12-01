using PKHeX.Core;

namespace Vault.Core;

/// <summary>What a living dex should look like. Shown back in the plan summary before anything is staged.</summary>
public sealed record LivingDexOptions
{
    /// <summary>Lowest = each Pokémon at the lowest level it can legally be (met level, or the level it evolves at).</summary>
    public LivingDexLevel Level { get; init; } = LivingDexLevel.Lowest;
    /// <summary>Used when <see cref="Level"/> is Fixed (a fixed level is raised to the lowest legal one where needed).</summary>
    public int FixedLevel { get; init; } = 50;
    public bool Shiny { get; init; }
    /// <summary>Skip species the save already has somewhere (party or boxes).</summary>
    public bool OnlyMissing { get; init; } = true;
    public int FirstBox { get; init; }
}

public enum LivingDexLevel { Lowest, Fixed }

/// <summary>One species in a living dex plan: ready to stage (Pk set: a PK3, or the DS game's PK4/PK5) or left out (Reason set).</summary>
public sealed record LivingDexEntry(ushort Species, string Name, int Level, bool Shiny, bool Legal, PKM? Pk, string? Reason)
{
    public int Box { get; init; } = -1;
    public int Slot { get; init; } = -1;
}

public sealed class LivingDexPlan
{
    public required LivingDexOptions Options { get; init; }
    public required IReadOnlyList<LivingDexEntry> Entries { get; init; }
    /// <summary>True when PKHeX checked every Pokémon (retail games); hacks can't be legality checked.</summary>
    public bool Checked { get; init; }

    public IEnumerable<LivingDexEntry> Ready => Entries.Where(e => e.Pk != null && e.Box >= 0);
    public IEnumerable<LivingDexEntry> LeftOut => Entries.Where(e => e.Pk == null || e.Box < 0);

    /// <summary>The plain-language summary shown before anything is put in.</summary>
    public string Summary()
    {
        var ready = Ready.ToList();
        if (ready.Count == 0)
            return "Nothing to put in." + (LeftOut.Any() ? $" {LeftOut.Count()} left out." : "");
        var lines = new List<string>
        {
            $"{ready.Count} Pokémon, levels {ready.Min(e => e.Level)}–{ready.Max(e => e.Level)}"
                + (Options.Level == LivingDexLevel.Lowest ? " (each at the lowest level it can legally be)" : $" (level {Options.FixedLevel}, or higher where it must be)"),
            Options.Shiny ? $"{ready.Count(e => e.Shiny)} shiny, the rest normal (shiny only where that's legal)" : "None shiny",
            Checked ? $"All {ready.Count} pass PKHeX's legality check" : "This game is a hack, so PKHeX can't legality check them (they're made as if caught by you at that level)",
            $"Boxes {ready.Min(e => e.Box) + 1}–{ready.Max(e => e.Box) + 1}, empty slots only, in National Dex order. Nothing already in the save is changed.",
        };
        var outs = LeftOut.ToList();
        if (outs.Count > 0)
            lines.Add($"Left out ({outs.Count}): " + string.Join(", ", outs.Select(e => $"{e.Name} ({e.Reason})")));
        lines.Add("Note: levels can't be lowered later (in Pokémon HOME either), so check them now.");
        return string.Join("\n", lines);
    }
}

public static class LivingDex
{
    internal static readonly GameVersion[] Gen3Versions = [GameVersion.FR, GameVersion.LG, GameVersion.E, GameVersion.R, GameVersion.S, GameVersion.CXD];

    /// <summary>
    /// Plans a living dex for <paramref name="session"/>: one of every species it can hold that it doesn't have yet,
    /// in National Dex order, into empty box slots. Retail games: built from real encounters with this save's trainer
    /// and kept only if PKHeX says they're legal. Nothing is staged until <see cref="SaveSession.StageLivingDex"/>.
    /// </summary>
    public static LivingDexPlan Plan(SaveSession session, LivingDexOptions options)
    {
        var have = options.OnlyMissing ? session.View.AllMons.Where(m => !m.IsEgg).Select(m => m.Species).ToHashSet() : [];
        var tr = session.Trainer;
        bool retail = session.IsRetailMap;
        var ds = session.DsSav;
        var entries = new List<LivingDexEntry>();
        foreach (var sp in session.NewSpecies())
        {
            if (have.Contains(sp))
                continue;
            entries.Add(ds != null ? Legal(sp, tr, options, null, ds) : sp <= 386 && retail ? Legal(sp, tr, options) : HackMon(sp, session, options));
        }

        // Empty slots from FirstBox on, in order.
        var free = new Queue<(int Box, int Slot)>();
        for (int b = Math.Max(0, options.FirstBox); b < session.View.Boxes.Count; b++)
            for (int s = 0; s < session.View.Boxes[b].Slots.Length; s++)
                if (session.View.Boxes[b].Slots[s] == null && !session.IsPending(b, s))
                    free.Enqueue((b, s));
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Pk == null)
                continue;
            entries[i] = free.TryDequeue(out var at) ? entries[i] with { Box = at.Box, Slot = at.Slot }
                : entries[i] with { Reason = "no empty box slot left" };
        }
        return new LivingDexPlan { Options = options, Entries = entries, Checked = retail || ds != null };
    }

    private static string Name(ushort sp) => Names.SpeciesName(sp);

    internal static readonly GameVersion[] Gen4Versions = [GameVersion.D, GameVersion.P, GameVersion.Pt, GameVersion.HG, GameVersion.SS];
    internal static readonly GameVersion[] Gen5Versions = [GameVersion.B, GameVersion.W, GameVersion.B2, GameVersion.W2];

    /// <summary>
    /// The lowest-level legal one from any encounter of the save's generation (the save's own game first): Gen 3,
    /// or with <paramref name="ds"/> the DS game's own generation (caught in Gen 4 games for a Gen 4 save, Gen 5 for Gen 5).
    /// </summary>
    internal static LivingDexEntry Legal(ushort sp, TrainerInfo t, LivingDexOptions o, GameVersion? from = null, SaveFile? ds = null)
    {
        if (from is { } only && only != GameVersion.Any)
        {
            var there = Legal(sp, t, o, ds, [only]);
            if (there.Pk != null)
                return there;
        }
        return Legal(sp, t, o, ds, null);
    }

    private static LivingDexEntry Legal(ushort sp, TrainerInfo t, LivingDexOptions o, SaveFile? ds, GameVersion[]? only)
    {
        ITrainerInfo tr = ds ?? (ITrainerInfo)new SimpleTrainerInfo(t.Version is GameVersion.Any or 0 ? GameVersion.FR : t.Version)
        {
            OT = t.Ot, TID16 = t.Tid, SID16 = t.Sid, Gender = t.Gender,
            Language = t.Language is > 0 and <= 7 ? t.Language : (int)LanguageID.English,
        };
        var all = ds == null ? Gen3Versions : ds.Generation == 4 ? Gen4Versions : Gen5Versions;
        var own = ds?.Version ?? tr.Version;
        var versions = only ?? all.OrderBy(v => v == own ? 0 : 1).ToArray();
        PKM blank = ds?.BlankPKM ?? new PK3();
        blank.Species = sp;
        blank.Gender = (byte)(OnlyFemale(sp) ? 1 : 0);   // the encounter search goes by it
        var want = blank.GetType();
        PKM? best = null, bestEgg = null;
        int target = o.Level == LivingDexLevel.Fixed ? Math.Clamp(o.FixedLevel, 1, 100) : 1;
        string reason = "no legal encounter";
        foreach (var shiny in o.Shiny ? new[] { true, false } : [false])
        {
            foreach (var enc in EncounterMovesetGenerator.GenerateEncounters(blank, tr, ReadOnlyMemory<ushort>.Empty, versions))
            {
                if (enc is not IEncounterConvertible conv)
                    continue;
                // Some species only work for some PIDs (Wurmple's line) or need a contest stat (Milotic): try a few.
                for (int attempt = 0; attempt < (PidPicky(sp) ? 24 : 2); attempt++)
                {
                    // Hatched ones have met level 0, which reads like a mistake: only use an egg when nothing else works.
                    bool egg = enc.IsEgg;
                    var cur = egg ? bestEgg : best;
                    PKM? pk = Make(conv, tr, sp, shiny, target, cur?.CurrentLevel ?? 101, want);
                    if (pk == null)
                        continue;
                    if (cur == null || pk.CurrentLevel < cur.CurrentLevel)
                    {
                        if (egg) bestEgg = pk; else best = pk;
                    }
                    break;
                }
            }
            best ??= bestEgg;
            if (best != null)
                break;
            reason = shiny ? reason : "PKHeX couldn't make a legal one";
        }
        if (best == null)
            return new LivingDexEntry(sp, Name(sp), 0, false, false, null, reason);
        return new LivingDexEntry(sp, Name(sp), best.CurrentLevel, best.IsShiny, true, best, null);
    }

    /// <summary>Wurmple's line: which one it evolves into depends on its PID, so most random ones won't do.</summary>
    private static bool OnlyFemale(ushort sp) => sp is (ushort)Species.Wormadam or (ushort)Species.Vespiquen or (ushort)Species.Froslass;

    /// <summary>
    /// Species whose evolution depends on the PID, IVs or gender of the one before (Wurmple's line, Tyrogue's,
    /// Gallade, Froslass, Wormadam, Mothim, Vespiquen), so most random ones won't do: worth more tries.
    /// </summary>
    private static bool PidPicky(ushort sp) => sp is (ushort)Species.Silcoon or (ushort)Species.Beautifly or (ushort)Species.Cascoon or (ushort)Species.Dustox
        or (ushort)Species.Hitmonlee or (ushort)Species.Hitmonchan or (ushort)Species.Hitmontop or (ushort)Species.Gallade or (ushort)Species.Froslass
        or (ushort)Species.Wormadam or (ushort)Species.Mothim or (ushort)Species.Vespiquen;

    private static PKM? Make(IEncounterConvertible conv, ITrainerInfo tr, ushort sp, bool shiny, int fromLevel, int belowLevel, Type want)
    {
        PKM pk;
        // Evolutions only one gender makes (Froslass, Gallade...): ask for that gender from the start.
        var gender = OnlyFemale(sp) ? Gender.Female
            : sp is (ushort)Species.Gallade or (ushort)Species.Mothim ? Gender.Male : Gender.Random;
        try { pk = conv.ConvertToPKM(tr, new EncounterCriteria { Shiny = shiny ? Shiny.Always : Shiny.Never, Gender = gender }); }
        catch (Exception) { return null; }
        if (pk.GetType() != want || (shiny && !pk.IsShiny))
            return null;
        if (pk.IsEgg)
            pk.ForceHatchPKM(tr); // baby Pokémon only come from eggs: hatched by this trainer
        if (pk.Species != sp)
        {
            pk.Species = sp;
            pk.ClearNickname();
            // Gen 4 and 5 keep the ability itself, not which of the two it is: give the evolved one's.
            if (pk.Format >= 4)
                pk.RefreshAbility(pk.AbilityNumber == 4 ? 2 : pk.AbilityNumber >> 1);
        }
        if (sp == (ushort)Species.Milotic && pk is IContestStats cs)
        {
            cs.ContestBeauty = 170; // Feebas evolves at 170 Beauty, which needs some Sheen from Pokéblocks
            cs.ContestSheen = 255;
        }
        Span<ushort> moves = stackalloc ushort[4];
        for (int lv = Math.Max(fromLevel, pk.MetLevel); lv < belowLevel && lv <= 100; lv++)
        {
            pk.CurrentLevel = (byte)lv;
            new LegalityAnalysis(pk).GetSuggestedCurrentMoves(moves, MoveSourceType.All);
            pk.SetMoves(moves);
            pk.HealPP();
            pk.RefreshChecksum();
            if (new LegalityAnalysis(pk).Valid)
                return pk;
        }
        return null;
    }

    /// <summary>Hacks: made as if caught by this trainer at the level it can first be (5, or the level it evolves at).</summary>
    private static LivingDexEntry HackMon(ushort sp, SaveSession session, LivingDexOptions o)
    {
        int level = Math.Max(MinLevel(sp), o.Level == LivingDexLevel.Fixed ? Math.Clamp(o.FixedLevel, 1, 100) : 1);
        try
        {
            var pk = session.MakeNew(sp, level);
            if (o.Shiny)
                pk.SetShiny();
            pk.RefreshChecksum();
            return new LivingDexEntry(sp, Name(sp), level, pk.IsShiny, false, pk, null);
        }
        catch (Exception e)
        {
            return new LivingDexEntry(sp, Name(sp), level, false, false, null, e.Message);
        }
    }

    /// <summary>The lowest level a species can be met at without trading tricks: 5 for a first stage, else its evolution level.</summary>
    public static int MinLevel(ushort sp)
    {
        foreach (var tree in new[] { EvolutionTree.Evolves3, EvolutionTree.Evolves9, EvolutionTree.Evolves8, EvolutionTree.Evolves7 })
        {
            EvolutionLink link;
            try { link = tree.Reverse.GetReverse(sp, 0).First; }
            catch (Exception) { continue; }
            if (link.Species == 0)
            {
                if (tree == EvolutionTree.Evolves3 && sp > 386)
                    continue;
                return 5;
            }
            int pre = MinLevel(link.Species);
            return link.Method.Level > 0 ? Math.Max(link.Method.Level, pre) : pre + 1;
        }
        return 5;
    }
}
