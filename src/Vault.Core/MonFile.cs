using System.Text.Json;
using System.Text.Json.Serialization;
using PKHeX.Core;

namespace Vault.Core;

/// <summary>
/// One Pokémon as a file, to trade with a friend or keep: official-game Pokémon as the usual .pk3/.pk4/.pk5
/// (PKHeX, PKSM and other tools read them), ROM hack and 3DS port Pokémon as .bkmon (Boxkeeper's own record).
/// </summary>
public static class MonFile
{
    public const string HackExt = ".bkmon";
    public static readonly string[] Patterns = ["*.pk3", "*.pk4", "*.pk5", "*" + HackExt];

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Retail Gen 3 game ids, whose Pokémon are plain PK3s.</summary>
    private static readonly HashSet<string> RetailGen3 = ["fr", "lg", "e", "r", "s", "frlg", "rs", "rse"];

    /// <summary>True when the Pokémon can go out as a standard .pkN file.</summary>
    public static bool IsStandard(MonRecord m) =>
        m.RawBase64.Length > 0 && (m.Format is "pk4" or "pk5" || m.Format == "pk3" && RetailGen3.Contains(m.Origin));

    public static string FileName(MonRecord m)
    {
        var name = m.IsEgg ? "Egg" : m.Nickname.Length > 0 ? m.Nickname : m.SpeciesName;
        var safe = new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is ':' or '/' ? '_' : c).ToArray());
        var ext = IsStandard(m) ? "." + m.Format : HackExt;
        return $"{m.Species:0000} {safe} {m.Pid:X8}{ext}";
    }

    public static byte[] Bytes(MonRecord m)
    {
        if (!IsStandard(m))
        {
            var copy = JsonSerializer.Deserialize<MonRecord>(JsonSerializer.Serialize(m, Json), Json)!;
            copy.Uid = "";
            return System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(copy, Json));
        }
        var pk = EntityFormat.GetFromBytes(Convert.FromBase64String(m.RawBase64))
                 ?? throw new InvalidDataException($"{m} couldn't be turned into a {m.Format} file.");
        var b = new byte[pk.SIZE_STORED];
        pk.WriteDecryptedDataStored(b);
        return b;
    }

    /// <summary>Writes the Pokémon into a folder; returns the file's path.</summary>
    public static string Write(MonRecord m, string dir)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, FileName(m));
        AtomicFile.WriteAllBytes(path, Bytes(m));
        return path;
    }

    public static bool Looks(string path) =>
        Patterns.Any(p => path.EndsWith(p[1..], StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads a .pk3/.pk4/.pk5 or .bkmon file into a record the vault can keep.</summary>
    public static MonRecord Read(string path)
    {
        var data = File.ReadAllBytes(path);
        if (path.EndsWith(HackExt, StringComparison.OrdinalIgnoreCase))
        {
            var m = JsonSerializer.Deserialize<MonRecord>(data, Json) ?? throw new InvalidDataException("That .bkmon file is empty.");
            if (m.Species == 0)
                throw new InvalidDataException("That .bkmon file has no Pokémon in it.");
            m.Uid = "";
            return m;
        }
        var pk = EntityFormat.GetFromBytes(data, EntityFileExtension.GetContextFromExtension(Path.GetExtension(path)))
                 ?? throw new InvalidDataException("That isn't a Pokémon file Boxkeeper knows (.pk3, .pk4, .pk5 or .bkmon).");
        if (pk.Species == 0 || !pk.ChecksumValid)
            throw new InvalidDataException("That Pokémon file is empty or damaged.");
        return pk switch
        {
            PK3 pk3 => Gen3Mon.Read(PkhexSaveReader.Stored(pk3), Gen3Origin(pk3.Version), null),
            PK4 or PK5 => PkhexSaveReader.FromPkm(pk, pk.Version.ToString().ToLowerInvariant()),
            _ => throw new NotSupportedException($"{Path.GetExtension(path)} Pokémon (Gen {pk.Format}) can't go into the games Boxkeeper reads."),
        };
    }

    /// <summary>
    /// Takes every Pokémon file in a folder (the vault's Inbox) into the vault, moving each to Inbox/added after.
    /// Returns how many went in; files that can't be read stay where they are.
    /// </summary>
    public static int ImportFolder(VaultStore vault, string dir)
    {
        if (!Directory.Exists(dir))
            return 0;
        int n = 0;
        foreach (var f in Directory.GetFiles(dir).Where(Looks))
            try
            {
                vault.Add(Read(f), allowSame: true);
                var done = Path.Combine(dir, "added");
                Directory.CreateDirectory(done);
                File.Move(f, Path.Combine(done, Path.GetFileName(f)), overwrite: true);
                n++;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or NotSupportedException or JsonException)
            {
            }
        return n;
    }

    private static string Gen3Origin(GameVersion v) => v switch
    {
        GameVersion.FR => "fr", GameVersion.LG => "lg", GameVersion.E => "e", GameVersion.R => "r", GameVersion.S => "s",
        _ => "e",
    };
}
