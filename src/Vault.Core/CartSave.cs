namespace Vault.Core;

/// <summary>
/// The shapes a GBA cartridge save turns up in, depending on what made the file:
/// <list type="bullet">
/// <item>raw 128 KiB flash (Analogue Pocket openFPGA cores, EverDrive GBA X5/Mini, mGBA, our ports);</item>
/// <item>the same plus a short trailer: the real-time clock (16 bytes from mGBA, MiSTer and
/// some RetroArch cores, for Ruby/Sapphire/Emerald), or our 3DS ports' marker;</item>
/// <item>padded past 128 KiB with 0xFF or 0x00 (some flash carts and dumpers);</item>
/// <item>cut to 64 KiB (an emulator set to the wrong flash size: only the first save slot);</item>
/// <item><c>.srm</c> from RetroArch is the same bytes under another name.</item>
/// </list>
/// GBA saves are little-endian on every device we know of; nothing is byte-swapped.
/// <see cref="Normalize"/> hands the readers the plain flash image and remembers the
/// rest, so a save written back keeps exactly its original shape.
/// </summary>
public sealed class CartSave
{
    public const int Flash128 = 0x20000, Flash64 = 0x10000;
    public const int MaxTrailer = 0x400;

    /// <summary>The flash image the save readers see.</summary>
    public required byte[] Flash { get; init; }

    /// <summary>Bytes after the flash image (RTC, port marker, padding), written back unchanged.</summary>
    public byte[] Trailer { get; init; } = [];

    public required CartShape Shape { get; init; }
    public int OriginalLength { get; init; }
    public List<string> Notes { get; } = new();

    public static bool IsGbaSize(int length) =>
        length == Flash64 || (length >= Flash128 && length <= Flash128 + MaxTrailer) || IsPowerOfTwoAbove(length);

    private static bool IsPowerOfTwoAbove(int length) => length > Flash128 && (length & (length - 1)) == 0 && length <= 0x100000;

    /// <summary>Returns null when the file isn't a GBA flash save size (GB/GBC, DS... go to PKHeX as is).</summary>
    public static CartSave? Normalize(byte[] data)
    {
        int n = data.Length;
        if (n == Flash128)
            return new CartSave { Flash = data, Shape = CartShape.Raw, OriginalLength = n };

        if (n == Flash64)
        {
            // Read as 128 KB with the second slot erased; written back at 64 KB.
            var full = new byte[Flash128];
            Array.Fill(full, (byte)0xFF);
            data.CopyTo(full, 0);
            var c = new CartSave { Flash = full, Shape = CartShape.Half, OriginalLength = n };
            c.Notes.Add("64 KB save: only one of the game's two save slots is in this file (the emulator or cart was set to 64 KB flash). It reads fine; it will be written back at 64 KB.");
            return c;
        }

        if (n > Flash128 && n <= Flash128 + MaxTrailer)
        {
            var trailer = data[Flash128..];
            var c = new CartSave { Flash = data[..Flash128], Trailer = trailer, OriginalLength = n,
                Shape = trailer.Length == 16 ? CartShape.Rtc : CartShape.Trailer };
            c.Notes.Add(trailer.Length == 16
                ? "Has a 16-byte clock (RTC) block after the save, as mGBA/MiSTer write for Ruby/Sapphire/Emerald; kept as it is."
                : $"Has {trailer.Length} extra bytes after the save; kept as they are.");
            return c;
        }

        if (IsPowerOfTwoAbove(n))
        {
            var rest = data.AsSpan(Flash128);
            bool pad = !rest.ContainsAnyExcept((byte)0xFF) || !rest.ContainsAnyExcept((byte)0x00);
            var c = new CartSave { Flash = data[..Flash128], Trailer = data[Flash128..], OriginalLength = n, Shape = CartShape.Padded };
            c.Notes.Add(pad
                ? $"Padded to {n / 1024} KB; only the first 128 KB is the save."
                : $"File is {n / 1024} KB and the part after 128 KB isn't blank. Reading the first 128 KB; check this is a GBA save.");
            return c;
        }
        return null;
    }

    /// <summary>The file bytes for a changed flash image, in the original shape.</summary>
    public byte[] Rebuild(byte[] flash)
    {
        if (flash.Length != Flash.Length)
            throw new ArgumentException($"Flash image is {flash.Length} bytes; this save holds {Flash.Length}.");
        return Shape == CartShape.Half ? flash[..Flash64] : [.. flash, .. Trailer];
    }

    /// <summary>True when the whole image is erased flash (a new cart, or a save never made).</summary>
    public bool IsBlank => !Flash.AsSpan().ContainsAnyExcept((byte)0xFF) || !Flash.AsSpan().ContainsAnyExcept((byte)0x00);
}

public enum CartShape { Raw, Half, Rtc, Trailer, Padded }
