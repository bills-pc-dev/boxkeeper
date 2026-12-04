namespace Vault.Core;

/// <summary>Showdown text for one Pokémon, the way players paste sets to each other and into Showdown.</summary>
public static class Showdown
{
    public static string Text(MonRecord m, string? ability)
    {
        var sb = new System.Text.StringBuilder();
        var name = m.Nickname.Length > 0 && !m.Nickname.Equals(m.SpeciesName, StringComparison.OrdinalIgnoreCase)
            ? $"{m.Nickname} ({m.SpeciesName})" : m.SpeciesName;
        if (m.Gender is "M" or "F")
            name += $" ({m.Gender})";
        if (m.HeldItem != 0 || m.NativeHeldItem != 0)
            name += $" @ {m.HeldItemName}";
        sb.AppendLine(name);
        if (!string.IsNullOrEmpty(ability) && ability != "?")
            sb.AppendLine("Ability: " + ability.Replace(" (hidden)", ""));
        if (m.Level != 100)
            sb.AppendLine($"Level: {m.Level}");
        if (m.IsShiny)
            sb.AppendLine("Shiny: Yes");
        // Records keep HP, Atk, Def, Spe, SpA, SpD; Showdown lists HP, Atk, Def, SpA, SpD, Spe.
        (string N, int I)[] order = [("HP", 0), ("Atk", 1), ("Def", 2), ("SpA", 4), ("SpD", 5), ("Spe", 3)];
        var evs = order.Where(o => m.Evs[o.I] > 0).Select(o => $"{m.Evs[o.I]} {o.N}").ToList();
        if (evs.Count > 0)
            sb.AppendLine("EVs: " + string.Join(" / ", evs));
        if (m.Nature.Length > 0)
            sb.AppendLine($"{m.Nature} Nature");
        var ivs = order.Where(o => m.Ivs[o.I] < 31).Select(o => $"{m.Ivs[o.I]} {o.N}").ToList();
        if (ivs.Count > 0)
            sb.AppendLine("IVs: " + string.Join(" / ", ivs));
        foreach (var mv in m.Moves.Where(x => x.Move != 0 || x.Native != 0))
            sb.AppendLine("- " + mv.Name);
        return sb.ToString().TrimEnd();
    }
}
