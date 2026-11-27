using PKHeX.Core;

namespace Vault.Core;

/// <summary>
/// An edit to a Gen 3 Pokémon, PKSM style. Null fields stay as they are. Nature and
/// shininess live in the PID in Gen 3, so changing either picks a new PID that keeps
/// the gender (and Unown's letter).
/// </summary>
public sealed class MonEdit
{
    public string? Nickname { get; set; }
    public int? Level { get; set; }
    public Nature? Nature { get; set; }
    public bool? Shiny { get; set; }
    public ushort? HeldItem { get; set; }        // national item id, 0 = none
    /// <summary>Held item as PK space stores it (see <see cref="IdMap.HeldItems"/>); wins over <see cref="HeldItem"/>.</summary>
    public ushort? HeldItemPk { get; set; }
    public ushort[]? Moves { get; set; }         // up to 4 national move ids (0 = empty)
    public int[]? Ivs { get; set; }              // HP, Atk, Def, Spe, SpA, SpD
    public int[]? Evs { get; set; }
    public int? Friendship { get; set; }
    public ushort? EvolveTo { get; set; }        // national species, by trade (see TradeEvolution)

    public const int MaxEvTotal = 510;

    /// <summary>Problems that stop the edit (empty when it's fine).</summary>
    public List<string> Problems(PKM any)
    {
        if (any is not PK3 pk)
            return ModernProblems(any);
        var p = new List<string>();
        if (Level is < 1 or > 100) p.Add("Level must be 1 to 100.");
        if (Ivs != null && Ivs.Any(v => v is < 0 or > 31)) p.Add("IVs must be 0 to 31.");
        if (Evs != null && Evs.Any(v => v is < 0 or > 255)) p.Add("Each EV must be 0 to 255.");
        if (Evs != null && Evs.Sum() > MaxEvTotal) p.Add($"EVs add up to {Evs.Sum()}; the most is {MaxEvTotal}.");
        if (Moves != null && Moves.Any(m => m is > Gen3Mon.RetailMoveMax and < IdMap.Foreign)) p.Add("That move doesn't exist in Generation 3.");
        if (Moves != null && Moves.All(m => m == 0)) p.Add("A Pokémon needs at least one move.");
        if (HeldItem is > 0 && ItemConverter.GetItemOld3(HeldItem.Value) is 0 or > 376) p.Add("That item doesn't exist in Generation 3.");
        if (Friendship is < 0 or > 255) p.Add("Friendship must be 0 to 255.");
        if (Nickname is { Length: > 10 }) p.Add("Nicknames are at most 10 letters.");
        if (pk.IsEgg && (Level != null || Nature != null)) p.Add("Hatch the egg first.");
        if (pk.SpeciesInternal >= IdMap.Foreign && (Level != null || Nature != null || Shiny != null))
            p.Add("Level, nature and shininess can't be changed yet for Pokémon that only this game has.");
        return p;
    }

    public void Apply(PKM any, bool isParty)
    {
        if (any is not PK3 pk)
        {
            ApplyModern(any, isParty);
            return;
        }
        var problems = Problems(pk);
        if (problems.Count > 0)
            throw new InvalidOperationException(string.Join(" ", problems));
        if (EvolveTo is { } evo)
            TradeEvolution.Evolve(pk, evo);

        if (Nickname != null && !(pk.SpeciesInternal >= IdMap.Foreign && Nickname.Trim().Length == 0))
        {
            var species = pk.SpeciesInternal >= IdMap.Foreign ? pk.Nickname : SpeciesName.GetSpeciesNameGeneration(pk.Species, pk.Language, 3);
            var nick = Nickname.Trim();
            // PK3.IsNicknamed is worked out from the name itself, so decide here and set the name.
            bool nicknamed = nick.Length > 0 && !string.Equals(nick, species, StringComparison.OrdinalIgnoreCase);
            pk.Nickname = nicknamed ? nick : species;
            pk.IsNicknamed = nicknamed;
        }
        if (Level is { } lv)
            pk.CurrentLevel = (byte)lv;
        if (Nature != null || Shiny != null)
            pk.PID = NewPid(pk, Nature ?? (Nature)(pk.PID % 25), Shiny ?? pk.IsShiny);
        if (HeldItemPk is { } raw)
            pk.HeldItem = raw;
        else if (HeldItem is { } item)
            pk.HeldItem = item == 0 ? (ushort)0 : ItemConverter.GetItemOld3(item);
        if (Moves != null)
        {
            var moves = Moves.Concat(Enumerable.Repeat((ushort)0, 4)).Take(4).ToArray();
            ushort[] oldMoves = [pk.Move1, pk.Move2, pk.Move3, pk.Move4];
            int[] oldPp = [pk.Move1_PP, pk.Move2_PP, pk.Move3_PP, pk.Move4_PP];
            int[] oldUps = [pk.Move1_PPUps, pk.Move2_PPUps, pk.Move3_PPUps, pk.Move4_PPUps];
            var ups = new int[4];
            var pp = new int[4];
            for (int i = 0; i < 4; i++)
            {
                int was = Array.IndexOf(oldMoves, moves[i]);
                ups[i] = moves[i] == 0 ? 0 : was >= 0 ? oldUps[was] : oldUps[i];
                // A move only this game has: keep its PP if it was already known (the game fills it at a Pokémon Center).
                pp[i] = moves[i] == 0 ? 0 : moves[i] <= Gen3Mon.RetailMoveMax ? pk.GetMovePP(moves[i], ups[i]) : was >= 0 ? oldPp[was] : 0;
            }
            pk.Move1 = moves[0]; pk.Move2 = moves[1]; pk.Move3 = moves[2]; pk.Move4 = moves[3];
            pk.Move1_PPUps = ups[0]; pk.Move2_PPUps = ups[1]; pk.Move3_PPUps = ups[2]; pk.Move4_PPUps = ups[3];
            pk.Move1_PP = pp[0]; pk.Move2_PP = pp[1]; pk.Move3_PP = pp[2]; pk.Move4_PP = pp[3];
        }
        if (Ivs is { } iv)
        {
            pk.IV_HP = iv[0]; pk.IV_ATK = iv[1]; pk.IV_DEF = iv[2]; pk.IV_SPE = iv[3]; pk.IV_SPA = iv[4]; pk.IV_SPD = iv[5];
        }
        if (Evs is { } ev)
        {
            pk.EV_HP = ev[0]; pk.EV_ATK = ev[1]; pk.EV_DEF = ev[2]; pk.EV_SPE = ev[3]; pk.EV_SPA = ev[4]; pk.EV_SPD = ev[5];
        }
        if (Friendship is { } f)
            pk.OriginalTrainerFriendship = (byte)f;
        if (isParty)
            pk.ResetPartyStats();
        pk.RefreshChecksum();
    }

    /// <summary>DS games (Gen 4 and 5): ids are national already, so the checks are this game's own limits.</summary>
    private List<string> ModernProblems(PKM pk)
    {
        var p = new List<string>();
        if (Level is < 1 or > 100) p.Add("Level must be 1 to 100.");
        if (Ivs != null && Ivs.Any(v => v is < 0 or > 31)) p.Add("IVs must be 0 to 31.");
        if (Evs != null && Evs.Any(v => v is < 0 or > 255)) p.Add("Each EV must be 0 to 255.");
        if (Evs != null && Evs.Sum() > MaxEvTotal) p.Add($"EVs add up to {Evs.Sum()}; the most is {MaxEvTotal}.");
        if (Moves != null && Moves.Any(m => m > pk.MaxMoveID)) p.Add("That move doesn't exist in this game.");
        if (Moves != null && Moves.All(m => m == 0)) p.Add("A Pokémon needs at least one move.");
        if (HeldItem is > 0 && HeldItem > pk.MaxItemID) p.Add("That item doesn't exist in this game.");
        if (Friendship is < 0 or > 255) p.Add("Friendship must be 0 to 255.");
        if (Nickname is { Length: > 10 }) p.Add("Nicknames are at most 10 letters.");
        if (pk.IsEgg && (Level != null || Nature != null)) p.Add("Hatch the egg first.");
        return p;
    }

    private void ApplyModern(PKM pk, bool isParty)
    {
        var problems = ModernProblems(pk);
        if (problems.Count > 0)
            throw new InvalidOperationException(string.Join(" ", problems));
        if (EvolveTo is { } evo)
            TradeEvolution.Evolve(pk, evo);
        if (Nickname != null && !pk.IsEgg)
        {
            var nick = Nickname.Trim();
            var species = SpeciesName.GetSpeciesNameGeneration(pk.Species, pk.Language, pk.Format);
            bool nicknamed = nick.Length > 0 && !string.Equals(nick, species, StringComparison.OrdinalIgnoreCase);
            pk.IsNicknamed = nicknamed;
            pk.Nickname = nicknamed ? nick : species;
        }
        if (Level is { } lv)
            pk.CurrentLevel = (byte)lv;
        if (pk.Format <= 4 && (Nature != null || Shiny != null))
            pk.PID = NewPid(pk, Nature ?? (Nature)(pk.PID % 25), Shiny ?? pk.IsShiny);   // Gen 4 keeps nature in the PID
        else
        {
            if (Nature is { } n)
                pk.Nature = n;
            if (Shiny is { } sh && sh != pk.IsShiny)
            {
                if (sh)
                    pk.SetShiny();
                else
                    pk.SetPIDGender(pk.Gender);
            }
        }
        if (HeldItemPk is { } raw)
            pk.HeldItem = raw;
        else if (HeldItem is { } item)
            pk.HeldItem = item;
        if (Moves != null)
        {
            var moves = Moves.Concat(Enumerable.Repeat((ushort)0, 4)).Take(4).ToArray();
            ushort[] oldMoves = [pk.Move1, pk.Move2, pk.Move3, pk.Move4];
            int[] oldUps = [pk.Move1_PPUps, pk.Move2_PPUps, pk.Move3_PPUps, pk.Move4_PPUps];
            var ups = new int[4];
            for (int i = 0; i < 4; i++)
                ups[i] = moves[i] == 0 ? 0 : Array.IndexOf(oldMoves, moves[i]) is var was and >= 0 ? oldUps[was] : oldUps[i];
            pk.Move1 = moves[0]; pk.Move2 = moves[1]; pk.Move3 = moves[2]; pk.Move4 = moves[3];
            pk.Move1_PPUps = ups[0]; pk.Move2_PPUps = ups[1]; pk.Move3_PPUps = ups[2]; pk.Move4_PPUps = ups[3];
            pk.HealPP();
        }
        if (Ivs is { } iv)
        {
            pk.IV_HP = iv[0]; pk.IV_ATK = iv[1]; pk.IV_DEF = iv[2]; pk.IV_SPE = iv[3]; pk.IV_SPA = iv[4]; pk.IV_SPD = iv[5];
        }
        if (Evs is { } ev)
        {
            pk.EV_HP = ev[0]; pk.EV_ATK = ev[1]; pk.EV_DEF = ev[2]; pk.EV_SPE = ev[3]; pk.EV_SPA = ev[4]; pk.EV_SPD = ev[5];
        }
        if (Friendship is { } f)
            pk.CurrentFriendship = (byte)f;
        if (isParty)
            pk.ResetPartyStats();
        pk.RefreshChecksum();
    }

    /// <summary>A PID with this nature and shininess that keeps the gender and Unown letter.</summary>
    public static uint NewPid(PKM pk, Nature nature, bool shiny)
    {
        var pi = pk is PK3 ? PersonalTable.E[pk.Species] : pk.PersonalInfo;
        int ratio = pi.Gender;
        bool genderFixed = ratio is PersonalInfo.RatioMagicGenderless or PersonalInfo.RatioMagicFemale or PersonalInfo.RatioMagicMale;
        bool female = pk.Gender == 1;
        int unown = pk.Species == (ushort)Species.Unown ? pk.Form : -1;
        uint tsv = (uint)(pk.TID16 ^ pk.SID16);
        var rnd = new Random();
        for (int tries = 0; tries < 50_000_000; tries++)
        {
            uint pid;
            if (shiny)
            {
                // Pick the low half, then a high half that makes TID^SID^hi^lo < 8.
                uint lo = (uint)rnd.Next(0x10000);
                uint hi = (tsv ^ lo ^ (uint)rnd.Next(8)) & 0xFFFF;
                pid = (hi << 16) | lo;
            }
            else
                pid = (uint)rnd.NextInt64(0x1_0000_0000);
            if (pid % 25 != (uint)nature)
                continue;
            bool isShiny = (tsv ^ (pid >> 16) ^ (pid & 0xFFFF)) < 8;
            if (isShiny != shiny)
                continue;
            if (!genderFixed && ((pid & 0xFF) < ratio) != female)
                continue;
            if (unown >= 0 && EntityPID.GetUnownForm3(pid) != unown)
                continue;
            if ((pid & 1) != (pk.PID & 1))
                continue;   // CFRU hacks take the ability from the PID's lowest bit
            return pid;
        }
        throw new InvalidOperationException("Couldn't find a PID with that nature and shininess.");
    }
}
