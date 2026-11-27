namespace Vault.Core;

/// <summary>
/// One Pokémon in neutral terms: PKHeX's national ids for species, moves, items
/// and balls, plus the exact bytes the game stored, so a mon that goes back to
/// its own game comes back unchanged. This is what the vault keeps.
/// </summary>
public sealed class MonRecord
{
    public string? Uid { get; set; }
    public string Origin { get; set; } = "";          // game id, see GameId
    public string Format { get; set; } = "";          // native struct: "pk3" (Gen 3 box/party)

    public int NativeSpecies { get; set; }
    public ushort Species { get; set; }               // national dex; 0 = unknown to the vault
    public byte Form { get; set; }
    public string SpeciesName { get; set; } = "";
    public string Nickname { get; set; } = "";
    public bool IsEgg { get; set; }
    public bool IsShiny { get; set; }
    public int Level { get; set; }
    public uint Exp { get; set; }
    public string Nature { get; set; } = "";
    public string Gender { get; set; } = "";          // "M", "F", "-" or "" when the species is unknown
    public int AbilitySlot { get; set; }

    public uint Pid { get; set; }
    public ushort Tid { get; set; }
    public ushort Sid { get; set; }
    public string OtName { get; set; } = "";
    public string OtGender { get; set; } = "";

    public int NativeHeldItem { get; set; }
    public ushort HeldItem { get; set; }
    public string HeldItemName { get; set; } = "";

    public List<MoveSlot> Moves { get; set; } = new();
    public int[] Ivs { get; set; } = new int[6];      // HP, Atk, Def, Spe, SpA, SpD
    public int[] Evs { get; set; } = new int[6];
    public int Friendship { get; set; }
    public int Ball { get; set; }
    public int MetLevel { get; set; }
    public int MetLocation { get; set; }
    public int Version { get; set; }
    public int Language { get; set; }
    public bool ChecksumOk { get; set; }

    /// <summary>The struct exactly as stored in the save (Gen 3: encrypted, 80 or 100 bytes).</summary>
    public string RawBase64 { get; set; } = "";

    /// <summary>Anything the vault couldn't read for sure (unknown species or move, bad checksum...).</summary>
    public List<string> Warnings { get; set; } = new();

    public bool IsKnown => Species != 0;

    /// <summary>The ROM table this mon was read with (its own pictures), when there was one. Not stored in the vault.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public PortTable? Rom { get; set; }

    /// <summary>This mon's front picture from its ROM (64×64 BGRA), when it has one there.</summary>
    public uint[]? RomPicture() => IsEgg ? null : Rom?.Sprites?.Front(NativeSpecies, IsShiny);

    public override string ToString()
    {
        var name = IsEgg ? "Egg" : Nickname.Length > 0 && !string.Equals(Nickname, SpeciesName, StringComparison.OrdinalIgnoreCase) ? $"{Nickname} ({SpeciesName})" : SpeciesName;
        return $"{name} Lv{Level}{(IsShiny ? " ★" : "")}";
    }
}

public sealed record MoveSlot(int Native, ushort Move, string Name, int Pp, int PpUps);
