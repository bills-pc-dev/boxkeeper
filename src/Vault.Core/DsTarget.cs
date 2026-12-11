using PKHeX.Core;

namespace Vault.Core;

/// <summary>
/// DS games (Diamond/Pearl/Platinum, HeartGold/SoulSilver, Black/White, Black 2/White 2) through PKHeX, which writes
/// their boxes, party, checksums and emulator footers itself. Pokémon from older games are moved up the way the
/// games did it (Pal Park for Gen 3 to Gen 4, Poké Transfer for Gen 4 to Gen 5); nothing goes back down.
/// </summary>
public sealed class DsTarget(SaveFile sav) : SaveTarget
{
    public static bool IsDsGame(string game) => game is "d" or "p" or "pt" or "dp" or "dppt" or "hg" or "ss" or "hgss"
        or "b" or "w" or "bw" or "b2" or "w2" or "b2w2";

    public override bool IsRetail => true;

    internal SaveFile Sav => sav;

    public int Generation => sav.Generation;

    public override TrainerInfo Trainer => new(sav.OT, sav.Gender, sav.TID16, sav.SID16, sav.Language, sav.Version);

    public override PKM? Get(int box, int slot)
    {
        if (box == Party)
            return slot < sav.PartyCount ? sav.GetPartySlotAtIndex(slot) : null;
        var pk = sav.GetBoxSlotAtIndex(box, slot);
        return pk.Species == 0 ? null : pk;
    }

    public override void Clear(int box, int slot) => sav.SetBoxSlotAtIndex(sav.BlankPKM, box, slot);

    public override void Set(int box, int slot, PKM pk)
    {
        if (box == Party)
            sav.SetPartySlotAtIndex(pk, slot);
        else
            sav.SetBoxSlotAtIndex(pk, box, slot);
    }

    public override byte[] Native(PKM pk, int box, int slot) => box == Party ? PkhexSaveReader.Party(pk) : PkhexSaveReader.Stored(pk);

    public override MonRecord Read(byte[] native, int box)
    {
        var pk = sav.GetDecryptedPKM(native);
        return PkhexSaveReader.FromPkm(pk, Game);
    }

    public override byte[] Build() => sav.Write().ToArray();

    /// <summary>The vault Pokémon as PKHeX's own struct for its generation (null when the vault only kept a summary).</summary>
    internal static PKM? Decode(MonRecord m)
    {
        if (m.Format == "pk3")
            return VaultStore.RetailPk3(m) is { } raw ? new PK3(raw) : null;
        if (m.Format is not ("pk4" or "pk5") || m.RawBase64.Length == 0)
            return null;
        var bytes = System.Convert.FromBase64String(m.RawBase64);
        // PK4 and PK5 are the same size and encryption: the record says which one it is.
        PokeCrypto.DecryptIfEncrypted45(bytes);
        return m.Format == "pk5" ? new PK5(bytes) : new PK4(bytes);
    }

    public override PKM FromRecord(MonRecord m) => Convert(m, out var why) ?? throw new InvalidOperationException(why);

    private PKM? Convert(MonRecord m, out string why)
    {
        why = "";
        var src = Decode(m);
        if (src == null)
        {
            // Hack and port Pokémon: only the summary is kept. Species 1-386 can be rebuilt as a retail Gen 3 mon first.
            if (m.Format == "pk3" && m.Species is > 0 and <= 386)
                src = SaveWriter.ToPk3(m, new TrainerInfo(m.OtName, (byte)(m.OtGender == "F" ? 1 : 0), m.Tid, m.Sid, m.Language is > 0 and <= 7 ? m.Language : 2, GameVersion.FR));
            else
            {
                why = $"The vault can't rebuild {m.SpeciesName} for a DS game yet (it came from {m.Origin}).";
                return null;
            }
        }
        if (src.Format > sav.Generation)
        {
            why = $"{m.SpeciesName} is from a newer generation (Gen {src.Format}); Pokémon only move up, never back down.";
            return null;
        }
        var result = EntityConverterResult.Success;
        var pk = src.GetType() == sav.PKMType ? src.Clone() : EntityConverter.ConvertToType(src, sav.PKMType, out result);
        if (pk == null)
        {
            why = $"PKHeX couldn't move {m.SpeciesName} into this game ({result}).";
            return null;
        }
        sav.AdaptToSaveFile(pk);
        pk.RefreshChecksum();
        return pk;
    }

    public override PutCheck Check(OpenedSave view, MonRecord m, int box, int slot)
    {
        var c = new PutCheck();
        if (box < 0 || box >= view.Boxes.Count || slot < 0 || slot >= view.Boxes[box].Slots.Length)
            c.Red.Add($"There is no box {box + 1} slot {slot + 1} in this save.");
        else if (view.Boxes[box].Slots[slot] != null)
            c.Red.Add($"Box {box + 1} slot {slot + 1} isn't empty.");
        if (m.Species == 0)
            c.Red.Add($"The vault doesn't know what species this is ({m.SpeciesName}).");
        else if (m.Species > sav.MaxSpeciesID)
            c.Red.Add($"{m.SpeciesName} (#{m.Species}) doesn't exist in {view.GameName}.");
        if (!m.ChecksumOk)
            c.Red.Add("This Pokémon's data failed its checksum when it was read; it won't be written anywhere.");
        if (c.Red.Count > 0)
            return c;
        var pk = Convert(m, out var why);
        if (pk == null)
        {
            c.Red.Add(why);
            return c;
        }
        int from = m.Format switch { "pk3" => 3, "pk4" => 4, "pk5" => 5, _ => sav.Generation };
        if (from < sav.Generation)
            c.Amber.Add(from == 3
                ? $"It moves up to Gen {sav.Generation} the way Pal Park{(sav.Generation == 5 ? " and Poké Transfer" : "")} did it. The vault keeps its Gen 3 copy, but this one can't go back to a GBA game."
                : "It moves up to Gen 5 the way Poké Transfer did it, and can't go back to a Gen 4 game.");
        var src = Decode(m);
        if (src != null)
        {
            var kept = new HashSet<ushort>(Enumerable.Range(0, 4).Select(i => pk.GetMove(i)));
            var lost = Enumerable.Range(0, 4).Select(i => src.GetMove(i)).Where(mv => mv != 0 && !kept.Contains(mv)).ToList();
            if (lost.Count > 0)
                c.Amber.Add($"{string.Join(" and ", lost.Select(mv => GameInfo.Strings.Move[mv]))} can't come along, as with Pal Park and Poké Transfer (HM moves never could), so {(lost.Count == 1 ? "it is" : "they are")} removed.");
        }
        if (src == null)
            c.Amber.Add("The vault only kept a summary of this one (it came from a hack or port), so it's rebuilt from that.");
        var la = new LegalityAnalysis(pk);
        if (!la.Valid)
            c.Amber.Add("PKHeX's legality check flags it: " + Legality.FirstProblem(la));
        return c;
    }
}
