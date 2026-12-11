using System.IO.Compression;
using System.Text.Json;
using Microsoft.JSInterop;
using PKHeX.Core;
using Vault.Core;

namespace Vault.Web;

/// <summary>
/// Boxkeeper in the browser: the same core as the Mac app, working on files in the browser's memory.
/// The vault lives in IndexedDB between visits; a save is opened from Files and handed back as a download.
/// </summary>
public sealed class WebState(IJSRuntime js)
{
    public const string VaultRoot = "/boxkeeper/vault", SaveDir = "/boxkeeper/saves", RomDir = "/boxkeeper/roms";

    public VaultStore Vault { get; private set; } = null!;
    public SaveSession? Session { get; private set; }
    public PortTable? Table { get; private set; }
    public string? RomName { get; private set; }
    public string? SaveName { get; private set; }
    public KnownHack? Hack { get; private set; }
    /// <summary>Saved changes not yet handed back to the person (Save to Files).</summary>
    public bool Unsent { get; set; }

    public async Task Start()
    {
        Directory.CreateDirectory(VaultRoot);
        Directory.CreateDirectory(SaveDir);
        Directory.CreateDirectory(RomDir);
        // Stored as the vault file (exact file times kept, which decide removals when syncing).
        if (await js.InvokeAsync<byte[]?>("bk.get", "vaultfile") is { Length: > 0 } packed)
            try { VaultFile.Unpack(packed, VaultRoot); } catch (InvalidDataException) { }
        else if (await js.InvokeAsync<string?>("bk.get", "vault") is { Length: > 0 } stored)
            try
            {
                foreach (var (rel, text) in JsonSerializer.Deserialize<Dictionary<string, string>>(stored) ?? [])
                {
                    var path = Path.Combine(VaultRoot, rel);
                    if (!Path.GetFullPath(path).StartsWith(VaultRoot + "/", StringComparison.Ordinal))
                        continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllText(path, text);
                }
            }
            catch (JsonException) { }
        Directory.CreateDirectory(VaultRoot);
        Vault = VaultStore.Open(VaultRoot);
    }

    /// <summary>Keeps the vault (not its save backups) in the browser's storage.</summary>
    public async Task<bool> Persist()
    {
        VaultUnsent = true;
        return await js.InvokeAsync<bool>("bk.set", "vaultfile", VaultFile.Pack(Vault));
    }

    /// <summary>Changes to the vault not yet saved into the shared vault file.</summary>
    public bool VaultUnsent { get; set; }

    /// <summary>Merges a vault file (from iCloud Drive) into this browser's vault; returns what changed.</summary>
    public async Task<VaultSyncResult> MergeVaultFile(byte[] data)
    {
        var (_, r) = VaultFile.Sync(Vault, data, "/boxkeeper/incoming");
        Vault = VaultStore.Open(VaultRoot);
        await Persist();
        VaultUnsent = r.ToThere > 0 || r.Removed > 0;
        return r;
    }

    public void OpenSave(string name, byte[] data)
    {
        foreach (var old in Directory.GetFiles(SaveDir))
            File.Delete(old);
        var path = Path.Combine(SaveDir, Path.GetFileName(name));
        File.WriteAllBytes(path, data);
        Hack = Hacks.ForFile(name);
        // A hack's ROM stays loaded only for a save of that hack.
        if (Table != null && (Hack == null || RomName == null || Hacks.ForFile(RomName) != Hack))
        {
            Table = null;
            RomName = null;
        }
        Session = SaveSession.Open(path, Hack?.NeedsRom == true ? GameId.Cfru : null, Table);
        SaveName = Path.GetFileName(name);
        Unsent = false;
    }

    public void OpenRom(string name, Stream data)
    {
        foreach (var old in Directory.GetFiles(RomDir))
            File.Delete(old);
        var path = Path.Combine(RomDir, Path.GetFileName(name));
        using (var f = File.Create(path))
            data.CopyTo(f);
        Table = RomTable.FromRom(path);
        RomName = Path.GetFileNameWithoutExtension(name);
        if (Session != null && SaveName != null)
            Session = SaveSession.Open(Session.Path, Hack?.NeedsRom == true || Session.View.Game == GameId.Cfru ? GameId.Cfru : null, Table);
    }

    public bool IsHackSave => Session?.View is { } v && (v.Game is GameId.Cfru or GameId.Unbound3ds || v.Game.EndsWith("-expansion", StringComparison.Ordinal));

    public string GameTitle => Session == null ? ""
        : Hack?.Title ?? (Session.View.Game == GameId.Cfru && RomName != null ? RomName : Session.View.GameName);

    /// <summary>Writes the staged changes into the save (checked to read back); then it's ready to hand back.</summary>
    public void Commit()
    {
        Session!.Commit(Vault.Backups);
        Unsent = true;
    }

    public byte[] SaveBytes() => File.ReadAllBytes(Session!.Path);

    public (int Box, int Slot)? FirstEmpty(int fromBox = 0)
    {
        var boxes = Session!.View.Boxes;
        for (int k = 0; k < boxes.Count; k++)
        {
            int b = (fromBox + k) % boxes.Count;
            for (int i = 0; i < boxes[b].Slots.Length; i++)
                if (boxes[b].Slots[i] == null && !Session.IsPending(b, i))
                    return (b, i);
        }
        return null;
    }

    // ------------------------------------------------------------------ pictures

    private readonly Dictionary<string, string> _romPics = new();

    /// <summary>The picture for a Pokémon: PKHeX's artwork, or for a hack's own Pokémon its picture from the ROM.</summary>
    public string Sprite(MonRecord m, out string fallback)
    {
        fallback = "sprites/ball/_ball4.png";
        if (m.IsEgg)
            return "sprites/mon/a_egg.png";
        if (m.Species == 0)
            return RomPicture(m) ?? fallback;
        var f = m.Form > 0 ? $"-{m.Form}" : "";
        fallback = $"sprites/mon/a_{m.Species}.png";
        return m.IsShiny ? $"sprites/shiny/a_{m.Species}{f}s.png" : $"sprites/mon/a_{m.Species}{f}.png";
    }

    private string? RomPicture(MonRecord m)
    {
        if (m.RomPicture() is not { } px)
            return null;
        var key = $"{m.Rom!.Name}:{m.NativeSpecies}:{m.IsShiny}";
        if (!_romPics.TryGetValue(key, out var url))
            _romPics[key] = url = "data:image/png;base64," + Convert.ToBase64String(Png(px, RomSprites.Size, RomSprites.Size));
        return url;
    }

    /// <summary>A minimal PNG (RGBA) from BGRA pixels.</summary>
    private static byte[] Png(uint[] bgra, int w, int h)
    {
        var raw = new byte[h * (w * 4 + 1)];
        for (int y = 0; y < h; y++)
        {
            int row = y * (w * 4 + 1);
            for (int x = 0; x < w; x++)
            {
                uint p = bgra[y * w + x];
                int o = row + 1 + x * 4;
                raw[o] = (byte)(p >> 16);
                raw[o + 1] = (byte)(p >> 8);
                raw[o + 2] = (byte)p;
                raw[o + 3] = (byte)(p >> 24);
            }
        }
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            var len = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
            ms.Write(len);
            var t = System.Text.Encoding.ASCII.GetBytes(type);
            ms.Write(t);
            ms.Write(data);
            var crc = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crc, Crc(t, data));
            ms.Write(crc);
        }
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr, w);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
        ihdr[8] = 8;
        ihdr[9] = 6;
        Chunk("IHDR", ihdr);
        using (var z = new MemoryStream())
        {
            using (var zs = new ZLibStream(z, CompressionLevel.Fastest, leaveOpen: true))
                zs.Write(raw);
            Chunk("IDAT", z.ToArray());
        }
        Chunk("IEND", []);
        return ms.ToArray();
    }

    private static uint[]? _crcTable;

    private static uint Crc(byte[] a, byte[] b)
    {
        _crcTable ??= Enumerable.Range(0, 256).Select(n =>
        {
            uint c = (uint)n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            return c;
        }).ToArray();
        uint crc = 0xFFFFFFFF;
        foreach (var x in a.Concat(b))
            crc = _crcTable[(crc ^ x) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFF;
    }

    // ------------------------------------------------------------------ words

    public static string AbilityName(MonRecord m)
    {
        if (m.Species == 0)
            return "?";
        var strings = Names.Strings.abilitylist;
        IPersonalInfo? pi = m.AbilitySlot == 2
            ? new IPersonalTable[] { PersonalTable.SV, PersonalTable.LA, PersonalTable.USUM }
                .FirstOrDefault(t => t.IsSpeciesInGame(m.Species))?.GetFormEntry(m.Species, m.Form)
            : Gen3Mon.Personal(m.Species, m.Form);
        if (pi == null)
            return "?";
        int id = pi.GetAbilityAtIndex(Math.Clamp(m.AbilitySlot, 0, pi.AbilityCount - 1));
        var name = id > 0 && id < strings.Length ? strings[id] : "?";
        return m.AbilitySlot == 2 ? name + " (hidden)" : name;
    }
}
