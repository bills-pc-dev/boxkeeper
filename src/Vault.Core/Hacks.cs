namespace Vault.Core;

/// <summary>A well-known ROM hack on an engine Boxkeeper reads (no fakemon hacks: their Pokémon can't go anywhere else).</summary>
public sealed record KnownHack(string Id, string Title, string Engine, string Base, bool Tested, ushort Mascot, params string[] Keys)
{
    /// <summary>"CFRU" hacks always need their ROM; pokeemerald-expansion ones read better with it.</summary>
    public bool NeedsRom => Engine == Hacks.Cfru;

    /// <summary>True when a save or ROM file name looks like this hack ("Pokemon - Radical Red v4.1.srm").</summary>
    public bool Matches(string fileName)
    {
        var flat = new string(fileName.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        return Keys.Any(k => flat.Contains(k, StringComparison.Ordinal));
    }
}

public static class Hacks
{
    public const string Cfru = "CFRU", Expansion = "pokeemerald-expansion";

    /// <summary>
    /// The major hacks on the two engines Boxkeeper reads, most played first. Tested = checked by hand with real saves;
    /// the others share the engine and should work (please report one that doesn't).
    /// </summary>
    public static readonly IReadOnlyList<KnownHack> All =
    [
        new("radicalred", "Radical Red", Cfru, "FireRed", false, 6, "radicalred"),
        new("unbound", "Unbound", Cfru, "FireRed", true, 487, "unbound"),
        new("odyssey", "Odyssey", Cfru, "FireRed", true, 25, "odyssey"),
        new("inflamedred", "Inflamed Red", Cfru, "FireRed", false, 146, "inflamedred"),
        new("hns", "Heart & Soul", Expansion, "Emerald", true, 155, "heartandsoul", "heartsoul", "hns"),
        new("eliteredux", "Elite Redux", Expansion, "Emerald", false, 384, "eliteredux"),
        new("lazarus", "Lazarus", Expansion, "Emerald", true, 637, "lazarus"),
        new("imperium", "Emerald Imperium", Expansion, "Emerald", false, 383, "imperium"),
        new("seaglass", "Emerald Seaglass", Expansion, "Emerald", false, 380, "seaglass"),
    ];

    public static KnownHack? ForFile(string fileName) => All.FirstOrDefault(h => h.Matches(fileName));
}
