using PKHeX.Core;

namespace Vault.Core;

/// <summary>
/// Any save PKHeX.Core reads: retail Gen 1-9 and our ports that keep a retail
/// layout (FireRed 3DS; Sword &amp; Shield 3DS, whose box mons above Gen 3 are named
/// from a port table when one is given).
/// </summary>
public static class PkhexSaveReader
{
    public static OpenedSave? TryRead(string path, byte[] data, string? game, string? gameName, PortTable? table)
    {
        if (!SaveUtil.TryGetSaveFile(data, out var sav, path) || sav == null)
            return null;
        var id = game ?? (sav.Version is GameVersion.Any ? sav switch
        {
            SAV4HGSS => "hgss", SAV4Pt => "pt", SAV4DP => "dp", SAV5B2W2 => "b2w2", SAV5BW => "bw",
            _ => sav.Version.ToString().ToLowerInvariant(),
        } : sav.Version.ToString().ToLowerInvariant());
        var s = new OpenedSave
        {
            Path = path,
            Game = id,
            GameName = gameName ?? GameInfo.GetVersionName(sav.Version),
            Trainer = sav.OT,
            Tid = sav.TID16,
            Sid = sav.SID16,
            PlayTime = $"{sav.PlayedHours}:{sav.PlayedMinutes:00}",
            ChecksumsOk = sav.ChecksumsValid,
        };
        if (!sav.ChecksumsValid)
            s.Notes.Add("PKHeX reports a checksum mismatch: " + sav.ChecksumInfo.Replace(Environment.NewLine, "; "));

        if (sav is SAV3 sav3)
        {
            // Read Gen 3 mons ourselves so port species/moves past the retail ranges
            // are named, not dropped, and pokeemerald-expansion hacks are spotted.
            var boxBytes = new List<(int Box, int Slot, byte[] Bytes)>();
            for (int b = 0; b < sav.BoxCount; b++)
                for (int i = 0; i < sav.BoxSlotCount; i++)
                {
                    var bytes = Stored(sav.GetBoxSlotAtIndex(b, i));
                    if (!Gen3Mon.IsEmpty(bytes))
                        boxBytes.Add((b, i, bytes));
                }
            bool expansion = table == null && boxBytes.Any(x => Gen3Mon.LooksExpansion(x.Bytes));
            if (expansion)
            {
                s.Game = id = "emerald-expansion";
                s.GameName = "Emerald-expansion hack (Heart & Soul 2.x, Elite Redux...)";
                s.Notes.Add("pokeemerald-expansion save: species and moves read by national number; held items need the hack's item list (not yet).");
            }

            var party = expansion ? ExpansionParty(sav3) : Enumerable.Range(0, sav.PartyCount).Select(i => Party(sav.GetPartySlotAtIndex(i))).ToList();
            foreach (var p in party)
                s.Party.Add(Gen3Mon.Read(p, id, table, expansion));
            for (int b = 0; b < sav.BoxCount; b++)
            {
                var slots = new MonRecord?[sav.BoxSlotCount];
                foreach (var (_, i, bytes) in boxBytes.Where(x => x.Box == b))
                    if (new PK3(bytes[..80]).SpeciesInternal != 0)
                        slots[i] = Gen3Mon.Read(bytes, id, table, expansion);
                s.Boxes.Add(new BoxInfo { Name = BoxName(sav, b), Slots = slots });
            }
            return s;
        }

        for (int i = 0; i < sav.PartyCount; i++)
            s.Party.Add(FromPkm(sav.GetPartySlotAtIndex(i), id));
        for (int b = 0; b < sav.BoxCount; b++)
        {
            var slots = new MonRecord?[sav.BoxSlotCount];
            for (int i = 0; i < slots.Length; i++)
            {
                var pk = sav.GetBoxSlotAtIndex(b, i);
                slots[i] = pk.Species == 0 ? null : FromPkm(pk, id);
            }
            s.Boxes.Add(new BoxInfo { Name = BoxName(sav, b), Slots = slots });
        }
        return s;
    }

    /// <summary>
    /// The party of a pokeemerald-expansion save: SaveBlock1 grew in front of it, so the
    /// count and the six mons sit a few bytes later than retail (0x234/0x238). Found by
    /// trying offsets until the count is 1-6 and every mon's checksum holds.
    /// </summary>
    private static List<byte[]> ExpansionParty(SAV3 sav)
    {
        var sb1 = sav.Large.ToArray();
        for (int at = 0x234; at <= 0x260; at += 4)
        {
            int n = sb1[at];
            if (n is < 1 or > 6)
                continue;
            var mons = Enumerable.Range(0, n).Select(i => sb1.AsSpan(at + 4 + i * 100, 100).ToArray()).ToList();
            if (mons.All(m => new PK3(m[..80]).ChecksumValid && !Gen3Mon.IsEmpty(m)))
                return mons;
        }
        return [];
    }

    /// <summary>The struct as a save stores it in a box (encrypted).</summary>
    public static byte[] Stored(PKM pk)
    {
        var b = new byte[pk.SIZE_STORED];
        pk.WriteEncryptedDataStored(b);
        return b;
    }

    public static byte[] Party(PKM pk)
    {
        var b = new byte[pk.SIZE_PARTY];
        pk.WriteEncryptedDataParty(b);
        return b;
    }

    private static string BoxName(SaveFile sav, int box) =>
        sav is IBoxDetailNameRead n ? n.GetBoxName(box) : $"Box {box + 1}";

    /// <summary>Non-Gen 3 games: PKHeX already gives national ids.</summary>
    public static MonRecord FromPkm(PKM pk, string origin)
    {
        var r = new MonRecord
        {
            Origin = origin,
            Format = pk.Extension,
            RawBase64 = Convert.ToBase64String(Stored(pk)),
            NativeSpecies = pk.Species,
            Species = pk.Species,
            Form = pk.Form,
            SpeciesName = Names.SpeciesName(pk.Species),
            Nickname = pk.IsEgg ? "Egg" : pk.Nickname,
            IsEgg = pk.IsEgg,
            IsShiny = pk.IsShiny,
            Level = pk.CurrentLevel,
            Exp = pk.EXP,
            Nature = pk.Nature.ToString(),
            Gender = pk.Gender switch { 0 => "M", 1 => "F", _ => "-" },
            Pid = pk.PID,
            Tid = pk.TID16,
            Sid = pk.SID16,
            OtName = pk.OriginalTrainerName,
            OtGender = pk.OriginalTrainerGender == 1 ? "F" : "M",
            NativeHeldItem = pk.HeldItem,
            HeldItem = (ushort)pk.HeldItem,
            HeldItemName = pk.HeldItem != 0 ? Names.ItemName(pk.HeldItem) : "",
            Friendship = pk.CurrentFriendship,
            Ball = pk.Ball,
            MetLevel = pk.MetLevel,
            MetLocation = pk.MetLocation,
            Version = (int)pk.Version,
            Language = pk.Language,
            ChecksumOk = pk.ChecksumValid,
            Ivs = [pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPE, pk.IV_SPA, pk.IV_SPD],
            Evs = [pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPE, pk.EV_SPA, pk.EV_SPD],
        };
        ushort[] moves = [pk.Move1, pk.Move2, pk.Move3, pk.Move4];
        int[] pp = [pk.Move1_PP, pk.Move2_PP, pk.Move3_PP, pk.Move4_PP];
        int[] ups = [pk.Move1_PPUps, pk.Move2_PPUps, pk.Move3_PPUps, pk.Move4_PPUps];
        for (int i = 0; i < 4; i++)
            if (moves[i] != 0)
                r.Moves.Add(new MoveSlot(moves[i], moves[i], Names.MoveName(moves[i]), pp[i], ups[i]));
        return r;
    }
}
