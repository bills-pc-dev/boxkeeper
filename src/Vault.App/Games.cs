using System.Text.Json;
using Vault.Core;

namespace Vault.App;

/// <summary>A game in the Games menu: where its save (and, for hacks, its ROM) lives.</summary>
public sealed class GameEntry
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Kind { get; set; } = "";        // "3DS port", "GBA cartridge", "ROM hack"
    public ushort Mascot { get; set; }             // species for the tile's picture (0 = ball)
    public bool NeedsRom { get; set; }
    /// <summary>Reader to use instead of detecting (hacks that would otherwise pass as retail).</summary>
    public string? Reader => Id switch
    {
        "odyssey" or "unbound" or "radicalred" or "inflamedred" => GameId.Cfru,
        "unbound3ds" => GameId.Unbound3ds,
        "hns3ds" => GameId.HnS3ds,
        "firered3ds" => GameId.FireRed3ds,
        "swsh3ds" => GameId.SwSh3ds,
        _ => null,
    };
    public string? SavePath { get; set; }
    public string? RomPath { get; set; }
    public DateTime? LastOpened { get; set; }

    /// <summary>"3ds" (ftpd over Wi-Fi) or "card" (a save file on an SD card); null = not set up.</summary>
    public string? DeviceKind { get; set; }
    public string? DeviceHost { get; set; }
    public int DevicePort { get; set; } = 5000;
    public string? DevicePath { get; set; }
    /// <summary>Hash of the save as last got from / sent to the device, to notice play since.</summary>
    public string? DeviceSha { get; set; }

    /// <summary>Every place this game's save is kept (Saves screen): 3DSes, Anbernic, Pocket, EverDrive, this Mac.</summary>
    public List<SavePlace> Places { get; set; } = new();

    /// <summary>Places, with this Mac's copy and the Device… setting included (kept up to date with them).</summary>
    public List<SavePlace> AllPlaces()
    {
        if (SavePath != null)
        {
            var mac = Places.FirstOrDefault(p => p.Kind == "mac") ?? Add(new SavePlace { Name = "This Mac", Kind = "mac" });
            mac.Path = SavePath;
        }
        if (Device() != null && !Places.Any(p => p.Kind == DeviceKind && p.Path == DevicePath?.Trim() && (DeviceKind != "3ds" || p.Host == DeviceHost?.Trim())))
            Add(new SavePlace { Name = DeviceKind == "3ds" ? $"3DS {DeviceHost}" : "SD card", Kind = DeviceKind!, Host = DeviceHost?.Trim(), Port = DevicePort, Path = DevicePath!.Trim(), LastSha = DeviceSha });
        return Places;
    }

    private SavePlace Add(SavePlace p)
    {
        Places.Add(p);
        return p;
    }

    public IDevice? Device() => DeviceKind switch
    {
        "3ds" when !string.IsNullOrWhiteSpace(DeviceHost) && !string.IsNullOrWhiteSpace(DevicePath) => new FtpDevice(DeviceHost.Trim(), DevicePort, DevicePath.Trim()),
        "card" when !string.IsNullOrWhiteSpace(DevicePath) => new CardDevice(DevicePath.Trim()),
        _ => null,
    };
}

/// <summary>
/// The Games menu's list, remembered in the vault folder (games.json) so a game opens
/// with one click once its save has been located.
/// </summary>
public sealed class GameLibrary
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;

    public List<GameEntry> Games { get; private set; } = new();

    private GameLibrary(string path) => _path = path;

    public static GameLibrary Open(string vaultRoot)
    {
        var lib = new GameLibrary(Path.Combine(vaultRoot, "games.json"));
        try
        {
            if (File.Exists(lib._path))
                lib.Games = JsonSerializer.Deserialize<List<GameEntry>>(File.ReadAllText(lib._path)) ?? new();
        }
        catch (Exception)
        {
            lib.Games = new();
        }
        // The 3DS ports aren't public: only listed once one is set up, or with BOXKEEPER_3DS=1.
        bool ports = Environment.GetEnvironmentVariable("BOXKEEPER_3DS") == "1";
        foreach (var d in Defaults())
            if (lib.Games.All(g => g.Id != d.Id) && (d.Kind != "3DS port" || ports))
                lib.Games.Add(d);
        return lib;
    }

    public static IEnumerable<GameEntry> Defaults() =>
    [
        new() { Id = "firered3ds", Title = "FireRed 3DS", Kind = "3DS port", Mascot = 6 },
        new() { Id = "hns3ds", Title = "Heart & Soul 3DS", Kind = "3DS port", Mascot = 250 },
        new() { Id = "swsh3ds", Title = "Sword & Shield 3DS", Kind = "3DS port", Mascot = 888 },
        new() { Id = "unbound3ds", Title = "Unbound 3DS", Kind = "3DS port", NeedsRom = true },
        .. Hacks.All.Select(h => new GameEntry
        {
            // Ids kept from before the list grew, so set-up games stay set up.
            Id = h.Id == "hns" ? "hns-gba" : h.Id,
            Title = h.Id == "hns" ? "Heart & Soul (GBA)" : h.Id is "odyssey" or "unbound" ? $"Pokémon {h.Title}" : h.Title,
            Kind = "ROM hack", Mascot = h.Mascot, NeedsRom = h.NeedsRom,
        }),
        new() { Id = "firered", Title = "FireRed", Kind = "GBA cartridge", Mascot = 6 },
        new() { Id = "leafgreen", Title = "LeafGreen", Kind = "GBA cartridge", Mascot = 3 },
        new() { Id = "emerald", Title = "Emerald", Kind = "GBA cartridge", Mascot = 384 },
        new() { Id = "ruby", Title = "Ruby", Kind = "GBA cartridge", Mascot = 383 },
        new() { Id = "sapphire", Title = "Sapphire", Kind = "GBA cartridge", Mascot = 382 },
        new() { Id = "diamond", Title = "Diamond", Kind = "DS cartridge", Mascot = 483 },
        new() { Id = "pearl", Title = "Pearl", Kind = "DS cartridge", Mascot = 484 },
        new() { Id = "platinum", Title = "Platinum", Kind = "DS cartridge", Mascot = 487 },
        new() { Id = "heartgold", Title = "HeartGold", Kind = "DS cartridge", Mascot = 250 },
        new() { Id = "soulsilver", Title = "SoulSilver", Kind = "DS cartridge", Mascot = 249 },
        new() { Id = "black", Title = "Black", Kind = "DS cartridge", Mascot = 643 },
        new() { Id = "white", Title = "White", Kind = "DS cartridge", Mascot = 644 },
        new() { Id = "black2", Title = "Black 2", Kind = "DS cartridge", Mascot = 646 },
        new() { Id = "white2", Title = "White 2", Kind = "DS cartridge", Mascot = 646 },
    ];

    /// <summary>The Games window's sections, in order.</summary>
    public static readonly string[] Sections = ["GBA cartridge", "DS cartridge", "ROM hack", "3DS port"];
    public static string SectionTitle(string kind) => kind switch
    {
        "GBA cartridge" => "GBA games", "DS cartridge" => "DS games", "ROM hack" => "ROM hacks", "3DS port" => "3DS ports", _ => kind,
    };

    public GameEntry? LastOpened => Games.Where(g => g.LastOpened != null && g.SavePath != null).MaxBy(g => g.LastOpened);

    public GameEntry? ForSave(string path) => Games.FirstOrDefault(g => g.SavePath == path);

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(Games, Json));
    }
}
