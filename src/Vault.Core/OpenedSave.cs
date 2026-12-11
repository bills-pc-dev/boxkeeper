namespace Vault.Core;

/// <summary>Game ids used in records and the vault index.</summary>
public static class GameId
{
    public const string FireRed3ds = "firered3ds";
    public const string SwSh3ds = "swsh3ds";
    public const string HnS3ds = "hns3ds";
    public const string Unbound3ds = "unbound3ds";
    /// <summary>A CFRU hack's cartridge save (Unbound, Radical Red, Sword &amp; Shield GBA...).</summary>
    public const string Cfru = "cfru";
    // Retail games use PKHeX's GameVersion name in lower case ("fr", "e", "c", ...).

    /// <summary>A game id as a player reads it: "fr" is FireRed, "hg" HeartGold, "cfru" a CFRU hack.</summary>
    public static string Name(string id) => id switch
    {
        FireRed3ds => "FireRed 3DS",
        SwSh3ds => "Sword & Shield 3DS",
        HnS3ds => "Heart & Soul 3DS",
        Unbound3ds => "Unbound 3DS",
        Cfru => "a CFRU hack",
        "emerald-expansion" => "an Emerald expansion hack",
        "" => "an unknown game",
        _ => Enum.TryParse<PKHeX.Core.GameVersion>(id, ignoreCase: true, out var v) && v != 0
            ? PKHeX.Core.GameInfo.GetVersionName(v) is { Length: > 0 } n ? n : id.ToUpperInvariant()
            : id.ToUpperInvariant(),
    };
}

/// <summary>A save as the vault sees it: trainer, party and boxes as neutral records.</summary>
public sealed class OpenedSave
{
    public required string Path { get; init; }
    public required string Game { get; set; }
    public required string GameName { get; set; }
    public string Trainer { get; init; } = "";
    public ushort Tid { get; init; }
    public ushort Sid { get; init; }
    public string PlayTime { get; init; } = "";
    public bool ChecksumsOk { get; init; }
    public List<MonRecord> Party { get; } = new();
    public List<BoxInfo> Boxes { get; } = new();
    public List<string> Notes { get; } = new();

    /// <summary>How the file wrapped the flash image (trailer, 64 KB...), so it can be written back the same way.</summary>
    public CartSave? Cart { get; set; }

    public IEnumerable<MonRecord> AllMons => Party.Concat(Boxes.SelectMany(b => b.Slots.OfType<MonRecord>()));
}

public sealed class BoxInfo
{
    public required string Name { get; init; }
    public required MonRecord?[] Slots { get; init; }
    public int Count => Slots.Count(s => s != null);
}
