using System.Reflection;
using PKHeX.Core;

namespace Vault.Core;

/// <summary>One real Gen 3 distribution (PKHeX's list), made exactly as it was given out.</summary>
public sealed class EventGift
{
    internal EncounterGift3 Encounter { get; init; } = null!;
    public ushort Species => Encounter.Species;
    public int Level => Encounter.Level;
    public string Ot => Encounter.OriginalTrainerName;
    public ushort Tid => Encounter.TID16;
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";

    /// <summary>The Pokémon as a retail PK3 (also valid PK space for every save target), received by <paramref name="tr"/>'s game.</summary>
    public PK3 Make(TrainerInfo tr)
    {
        var who = new SimpleTrainerInfo(tr.Version is GameVersion.Any or 0 ? GameVersion.E : tr.Version)
        {
            OT = tr.Ot, TID16 = tr.Tid, SID16 = tr.Sid, Gender = tr.Gender,
            Language = tr.Language is > 0 and <= 7 ? tr.Language : (int)LanguageID.English,
        };
        var pk = (PK3)Encounter.ConvertToPKM(who);
        pk.RefreshChecksum();
        return pk;
    }
}

public static class Events
{
    private static readonly Lazy<IReadOnlyList<EventGift>> _all = new(Load);

    /// <summary>Every Gen 3 event PKHeX knows (empty if a PKHeX update moves the list).</summary>
    public static IReadOnlyList<EventGift> All => _all.Value;

    private static IReadOnlyList<EventGift> Load()
    {
        var list = new List<EventGift>();
        var t = typeof(PK3).Assembly.GetType("PKHeX.Core.EncountersWC3");
        if (t == null)
            return list;
        foreach (var field in new[] { "Common", "International", "Japan" })
        {
            if (t.GetField(field, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null) is not EncounterGift3[] gifts)
                continue;
            foreach (var e in gifts)
            {
                if (e.IsEgg)
                    continue;
                list.Add(new EventGift { Encounter = e, Title = Title(e), Detail = Detail(e) });
            }
        }
        return list;
    }

    private static string Lang(int l) => l switch
    {
        1 => "Japan", 2 => "English", 3 => "France", 4 => "Italy", 5 => "Germany", 7 => "Spain", _ => "any language",
    };

    private static string Title(EncounterGift3 e)
    {
        var sp = Names.SpeciesName(e.Species);
        string? what = e.OriginalTrainerName switch
        {
            "WISHMKR" => "WISHMKR Jirachi (Colosseum bonus disc)",
            "CHANNEL" => "Pokémon Channel Jirachi",
            "MYSTRY" => "Pokémon Box Mew",
            "RUBY" or "SAPHIRE" or "ルビー" or "サファイア" => "Pokémon Box shiny Zigzagoon",
            "Aura" or "ハドウ" when e.Species == (ushort)PKHeX.Core.Species.Mew => "Aura Mew",
            "ROCKS" or "フェスタ" => "Metang (ROCKS)",
            "DOEL" => "Deoxys (DOEL, Pokémon Center)",
            "SPACE C" => "Deoxys (SPACE C, Houston)",
            "10ANNIV" or "10JAHRE" or "10ANNI" or "10ANIV" => $"10th Anniversary {sp} (Europe)",
            "10 ANIV" => $"10th Anniversary {sp} (US)",
            _ => null,
        };
        return what ?? $"{sp} ({e.OriginalTrainerName})";
    }

    private static string Detail(EncounterGift3 e) =>
        $"Lv {e.Level} · OT {e.OriginalTrainerName} · ID {e.TID16:00000} · {Lang(e.Language)}" + (e.Shiny == Shiny.Always ? " · shiny" : "");
}
