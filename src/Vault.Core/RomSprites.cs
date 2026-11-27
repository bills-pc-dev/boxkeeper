namespace Vault.Core;

/// <summary>
/// Front pictures of a hack's Pokémon, read from the player's own ROM through its GF header (front pics +0x28,
/// shiny/normal palettes +0x34/+0x30): 64×64, 16 colours, LZ77-compressed, as every Gen 3 game stores them. Used for
/// species the vault has no artwork for (a hack's own Pokémon). The ROM is read from disk when a picture is first
/// needed, never kept in memory, and nothing read here is written into this repository.
/// </summary>
public sealed class RomSprites
{
    private const int FrontPics = 0x128, NormalPals = 0x130, ShinyPals = 0x134;
    public const int Size = 64;

    private readonly string _path;
    private readonly int _pics, _normal, _shiny, _count;
    private readonly Dictionary<(int, bool), uint[]?> _cache = new();

    private RomSprites(string path, int pics, int normal, int shiny, int count)
    {
        (_path, _pics, _normal, _shiny, _count) = (path, pics, normal, shiny, count);
    }

    /// <summary>Null when the ROM's picture tables don't read as Gen 3 ones.</summary>
    public static RomSprites? TryCreate(string path, byte[] rom, int speciesCount)
    {
        try
        {
            var s = new RomSprites(path, Ptr(rom, FrontPics), Ptr(rom, NormalPals), Ptr(rom, ShinyPals), speciesCount);
            // Bulbasaur must decode to a full 64×64 picture with a 16-colour palette.
            return s.Decode(rom, 1, false) != null ? s : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>64×64 BGRA pixels (transparent background), or null when this species has no readable picture.</summary>
    public uint[]? Front(int nativeSpecies, bool shiny)
    {
        if (nativeSpecies <= 0 || nativeSpecies >= _count)
            return null;
        lock (_cache)
        {
            if (_cache.TryGetValue((nativeSpecies, shiny), out var px))
                return px;
            try { px = Decode(File.ReadAllBytes(_path), nativeSpecies, shiny); } catch (Exception) { px = null; }
            _cache[(nativeSpecies, shiny)] = px;
            return px;
        }
    }

    private uint[]? Decode(byte[] rom, int species, bool shiny)
    {
        var tiles = Lz77(rom, Ptr(rom, _pics + species * 8));
        var pal = Lz77(rom, Ptr(rom, (shiny ? _shiny : _normal) + species * 8));
        if (tiles == null || tiles.Length < Size * Size / 2 || pal == null || pal.Length < 32)
            return null;
        var colors = new uint[16];
        for (int i = 0; i < 16; i++)
        {
            int c = pal[i * 2] | pal[i * 2 + 1] << 8;
            uint r = (uint)(c & 31) * 255 / 31, g = (uint)(c >> 5 & 31) * 255 / 31, b = (uint)(c >> 10 & 31) * 255 / 31;
            colors[i] = i == 0 ? 0 : 0xFF000000 | r << 16 | g << 8 | b;
        }
        var px = new uint[Size * Size];
        for (int t = 0; t < 64; t++)
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x += 2)
                {
                    byte v = tiles[t * 32 + y * 4 + x / 2];
                    int at = (t / 8 * 8 + y) * Size + t % 8 * 8 + x;
                    px[at] = colors[v & 15];
                    px[at + 1] = colors[v >> 4];
                }
        return px;
    }

    /// <summary>A table pointer: the word at <paramref name="at"/> (a ROM offset) as a ROM offset.</summary>
    private static int Ptr(byte[] rom, int at)
    {
        if (at < 0 || at + 4 > rom.Length)
            throw new InvalidDataException("outside the ROM");
        uint p = BitConverter.ToUInt32(rom, at);
        if (p < 0x08000000 || p >= 0x08000000 + (uint)rom.Length)
            throw new InvalidDataException("pointer outside the ROM");
        return (int)(p - 0x08000000);
    }

    /// <summary>GBA BIOS LZ77 (type 0x10).</summary>
    private static byte[]? Lz77(byte[] rom, int at)
    {
        if (rom[at] != 0x10)
            return null;
        int size = rom[at + 1] | rom[at + 2] << 8 | rom[at + 3] << 16;
        if (size is 0 or > 0x10000)
            return null;
        var o = new byte[size];
        int i = at + 4, n = 0;
        while (n < size)
        {
            byte flags = rom[i++];
            for (int b = 0; b < 8 && n < size; b++, flags <<= 1)
            {
                if ((flags & 0x80) == 0)
                {
                    o[n++] = rom[i++];
                    continue;
                }
                int len = (rom[i] >> 4) + 3, back = ((rom[i] & 15) << 8 | rom[i + 1]) + 1;
                i += 2;
                if (back > n)
                    return null;
                for (int k = 0; k < len && n < size; k++, n++)
                    o[n] = o[n - back];
            }
        }
        return o;
    }
}
