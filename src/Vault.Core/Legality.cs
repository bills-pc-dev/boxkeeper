using PKHeX.Core;

namespace Vault.Core;

/// <summary>PKHeX's legality check in the vault's words: whether a Pokémon could exist in the real games, and why not.</summary>
public static class Legality
{
    /// <summary>The first thing PKHeX flags, in its own words ("" when it's legal).</summary>
    public static string FirstProblem(LegalityAnalysis la)
    {
        if (la.Valid)
            return "";
        var text = la.Report().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => l.Length > 0 && !l.StartsWith("Legal", StringComparison.OrdinalIgnoreCase)) ?? "not legal";
        return text.TrimStart('-', ' ', '*').TrimEnd('.') + ".";
    }

    /// <summary>Everything PKHeX flags, one plain line each (empty when it's legal).</summary>
    public static List<string> AllProblems(LegalityAnalysis la)
    {
        if (la.Valid)
            return [];
        var lines = la.Report().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Length > 0 && !l.StartsWith("Legal", StringComparison.OrdinalIgnoreCase) && !l.StartsWith("===", StringComparison.Ordinal))
            .Select(l => l.TrimStart('-', ' ', '*').TrimEnd('.') + ".")
            .Distinct().ToList();
        return lines.Count > 0 ? lines : ["Not legal."];
    }

    /// <summary>Every problem PKHeX finds with a vault or save Pokémon; null when it can't be checked (see <see cref="Check"/>).</summary>
    public static List<string>? Problems(MonRecord m)
    {
        try
        {
            return DsTarget.Decode(m) is { } pk ? AllProblems(new LegalityAnalysis(pk)) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Legality of a vault Pokémon whose real struct the vault kept (retail Gen 3, DS games). Null when the vault only has
    /// a summary (hacks and ports): their moves, items and places aren't the real games', so PKHeX can't judge them.
    /// </summary>
    public static (bool Legal, string Why)? Check(MonRecord m)
    {
        try
        {
            if (DsTarget.Decode(m) is not { } pk)
                return null;
            var la = new LegalityAnalysis(pk);
            return (la.Valid, FirstProblem(la));
        }
        catch (Exception)
        {
            return null;
        }
    }
}
