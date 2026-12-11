using Vault.Core;

// vault: command-line front end for the Pokémon vault core.
// The Mac app (later) sits on the same library; this is for tests and quick looks.

var opts = new Dictionary<string, string>();
var pos = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    if (args[i].StartsWith("--", StringComparison.Ordinal))
    {
        var key = args[i][2..];
        opts[key] = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "true";
    }
    else
    {
        pos.Add(args[i]);
    }
}

string? Opt(string k) => opts.TryGetValue(k, out var v) ? v : null;
OpenedSave OpenSave(string path) =>
    SaveOpener.Open(path, Opt("game"),
        Opt("table") is { } t ? PortTable.Load(t) : Opt("rom") is { } rom ? RomTable.FromRom(rom) : null);
VaultStore OpenVault() => VaultStore.Open(Opt("vault") ?? VaultStore.DefaultRoot);

try
{
    switch (pos.FirstOrDefault())
    {
        case "info" when pos.Count == 2:
            Info(OpenSave(pos[1]));
            break;
        case "boxes" when pos.Count == 2:
            Boxes(OpenSave(pos[1]), opts.ContainsKey("all"));
            break;
        case "show" when pos.Count == 4:
            Show(Pick(OpenSave(pos[1]), int.Parse(pos[2]), int.Parse(pos[3])));
            break;
        case "copy" when pos.Count == 4:
        {
            var mon = Pick(OpenSave(pos[1]), int.Parse(pos[2]), int.Parse(pos[3]));
            var v = OpenVault();
            var (b, s, uid) = v.Add(mon, opts.ContainsKey("allow-same"));
            Console.WriteLine($"Copied {mon} to vault box {b + 1} slot {s + 1} ({uid}). The save was not changed.");
            break;
        }
        case "vault":
        {
            var v = OpenVault();
            Console.WriteLine($"Vault: {v.Root}");
            foreach (var (b, s, uid) in v.Occupied())
                Console.WriteLine($"  {v.Index.Boxes[b].Name,-10} {s + 1,2}  {v.Get(uid),-28} from {GameId.Name(v.Get(uid).Origin)}");
            break;
        }
        case "health":
        {
            // health [--backup]: the vault check, its backups and the latest history
            var v = OpenVault();
            if (opts.ContainsKey("backup"))
                Console.WriteLine($"Backed up to {VaultHealth.Archive(v)}");
            var r = VaultHealth.Check(v);
            Console.WriteLine(r.Summary);
            foreach (var p in r.Problems)
                Console.WriteLine("  " + p);
            Console.WriteLine($"Whole-vault backups: {VaultHealth.Archives(v).Count} (newest {(r.LastArchive?.ToString("yyyy-MM-dd HH:mm") ?? "none")})");
            foreach (var e in VaultHealth.History(v, 20))
                Console.WriteLine($"  {e.When:yyyy-MM-dd HH:mm}  {e.What}");
            return r.Healthy ? 0 : 1;
        }
        case "put" when pos.Count == 5:
        {
            // put SAVE BOX SLOT VAULT-UID   (box/slot from 1; the mon stays in the vault)
            var save = OpenSave(pos[1]);
            var v = OpenVault();
            var mon = v.Get(pos[4]);
            int box = int.Parse(pos[2]) - 1, slot = int.Parse(pos[3]) - 1;
            var check = SaveWriter.Check(save, mon, box, slot);
            foreach (var r in check.Red) Console.WriteLine("  RED   " + r);
            foreach (var a in check.Amber) Console.WriteLine("  AMBER " + a);
            if (!check.CanPut)
                return 1;
            if (check.Amber.Count > 0 && !opts.ContainsKey("yes"))
            {
                Console.WriteLine("Run again with --yes to accept these changes.");
                return 1;
            }
            var backup = SaveWriter.Put(save, mon, box, slot, v.Backups, acceptAmber: true);
            Console.WriteLine($"Put {mon} into box {box + 1} slot {slot + 1}. Backup: {backup}");
            break;
        }
        case "remove-illegal" when pos.Count == 2:
        {
            // remove-illegal SAVE [--shiny-only] [--yes]   takes box Pokémon PKHeX flags as not legal out of the save (backed up first)
            var session = SaveSession.Open(pos[1], Opt("game"),
                Opt("table") is { } t3 ? PortTable.Load(t3) : Opt("rom") is { } rom3 ? RomTable.FromRom(rom3) : null);
            var drop = new List<(int Box, int Slot, MonRecord Mon, string Why)>();
            for (int b = 0; b < session.View.Boxes.Count; b++)
                for (int i = 0; i < session.View.Boxes[b].Slots.Length; i++)
                    if (session.View.Boxes[b].Slots[i] is { } m && (!opts.ContainsKey("shiny-only") || m.IsShiny)
                        && Legality.Check(m) is (false, var why))
                        drop.Add((b, i, m, why));
            foreach (var d in drop)
                Console.WriteLine($"  box {d.Box + 1,2} slot {d.Slot + 1,2}  {d.Mon,-24} {d.Why}");
            Console.WriteLine($"{drop.Count} not legal.");
            if (drop.Count == 0 || !opts.ContainsKey("yes"))
            {
                if (drop.Count > 0) Console.WriteLine("Run again with --yes to remove them (the save is backed up first).");
                break;
            }
            foreach (var d in drop)
                session.StageRemove(d.Box, d.Slot);
            var bk = session.Commit(OpenVault().Backups);
            Console.WriteLine($"Removed {drop.Count}. Backup of the old save: {bk}");
            break;
        }
        case "livingdex" when pos.Count == 2:
        {
            // livingdex SAVE [--shiny] [--level N] [--all]   one of every species the save can hold, into empty box slots
            var session = SaveSession.Open(pos[1], Opt("game"),
                Opt("table") is { } t2 ? PortTable.Load(t2) : Opt("rom") is { } rom2 ? RomTable.FromRom(rom2) : null);
            var plan = LivingDex.Plan(session, new LivingDexOptions
            {
                Shiny = opts.ContainsKey("shiny"),
                OnlyMissing = !opts.ContainsKey("all"),
                Level = Opt("level") != null ? LivingDexLevel.Fixed : LivingDexLevel.Lowest,
                FixedLevel = int.TryParse(Opt("level"), out var lv) ? lv : 50,
            });
            Console.WriteLine(plan.Summary());
            int n = session.StageLivingDex(plan);
            session.Commit(OpenVault().Backups);
            Console.WriteLine($"Put {n} Pokémon into {pos[1]} (backed up first).");
            break;
        }
        case "roundtrip" when pos.Count >= 3 && pos[1] == "prep":
            return RoundTrip.Prep(pos[2], Opt("from"), Opt("vault") ?? Path.Combine(Path.GetTempPath(), "bk-roundtrip"), Opt("rom") is { } rr ? RomTable.FromRom(rr) : null);
        case "roundtrip" when pos.Count == 4 && pos[1] == "compare":
            return RoundTrip.Compare(pos[2], pos[3], Opt("rom") is { } rc ? RomTable.FromRom(rc) : null);
        case "backup" when pos.Count == 2:
        {
            var save = OpenSave(pos[1]);
            Console.WriteLine("Backed up to " + OpenVault().Backups.Backup(pos[1], save.Game));
            break;
        }
        default:
            Console.WriteLine("""
                vault: the Pokémon vault (read saves from carts, Pocket, EverDrive, emulators and our 3DS ports)

                  vault info   SAVE                 game, trainer, party, box counts
                  vault boxes  SAVE [--all]         every box (--all: empty slots too)
                  vault show   SAVE BOX SLOT        one mon in full (BOX 0 = party; numbers from 1)
                  vault put    SAVE BOX SLOT UID    put a vault mon into an empty box slot (backup first; --yes accepts changes)
                  vault copy   SAVE BOX SLOT        copy a mon into the vault (save untouched)
                  vault vault                       list the vault
                  vault backup SAVE                 Checkpoint-style backup into the vault's backups/

                options: --game firered3ds|swsh3ds|hns3ds|unbound3ds|cfru   (else from the file name or layout)
                         --rom GAME.gba     the hack's ROM, to name its species/moves/items (Unbound, Radical Red...)
                         --table FILE.tsv   port species/move table (Sword & Shield 3DS)
                         --vault DIR        vault folder (default ~/Boxkeeper or $BOXKEEPER)
                """);
            return pos.Count == 0 ? 0 : 2;
    }
    return 0;
}
catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or NotSupportedException or ArgumentException)
{
    Console.Error.WriteLine("error: " + e.Message + (Environment.GetEnvironmentVariable("BK_DEBUG") == "1" ? "\n" + e.StackTrace : ""));
    return 1;
}

static MonRecord Pick(OpenedSave s, int box, int slot)
{
    if (box == 0)
        return slot >= 1 && slot <= s.Party.Count ? s.Party[slot - 1] : throw new ArgumentException($"Party slot {slot} is empty.");
    if (box < 1 || box > s.Boxes.Count || slot < 1 || slot > s.Boxes[box - 1].Slots.Length)
        throw new ArgumentException("No such box/slot.");
    return s.Boxes[box - 1].Slots[slot - 1] ?? throw new ArgumentException($"Box {box} slot {slot} is empty.");
}

static void Info(OpenedSave s)
{
    Console.WriteLine($"{s.GameName}  ({s.Game})  {Path.GetFileName(s.Path)}");
    Console.WriteLine($"Trainer {s.Trainer}  ID {s.Tid:00000}  played {s.PlayTime}  checksums {(s.ChecksumsOk ? "OK" : "NOT OK")}");
    foreach (var n in s.Notes)
        Console.WriteLine("  note: " + n);
    Console.WriteLine("Party:");
    foreach (var m in s.Party)
        Console.WriteLine($"  {m}{Flags(m)}");
    var total = s.Boxes.Sum(b => b.Count);
    Console.WriteLine($"Boxes: {s.Boxes.Count}, {total} Pokémon stored");
    var unknown = s.AllMons.Count(m => !m.IsKnown);
    if (unknown > 0)
        Console.WriteLine($"  {unknown} with a species the vault can't name yet");
}

static void Boxes(OpenedSave s, bool all)
{
    for (int b = 0; b < s.Boxes.Count; b++)
    {
        var box = s.Boxes[b];
        if (box.Count == 0 && !all)
            continue;
        Console.WriteLine($"Box {b + 1} \"{box.Name}\" ({box.Count}/{box.Slots.Length})");
        for (int i = 0; i < box.Slots.Length; i++)
            if (box.Slots[i] is { } m)
                Console.WriteLine($"  {i + 1,2}  {m}{Flags(m)}");
            else if (all)
                Console.WriteLine($"  {i + 1,2}  -");
    }
}

static void Show(MonRecord m)
{
    Console.WriteLine($"{m}   {m.SpeciesName} (#{m.Species}{(m.Form != 0 ? $"-{m.Form}" : "")}, native id {m.NativeSpecies})");
    Console.WriteLine($"  OT {m.OtName} ({m.OtGender}) {m.Tid:00000}/{m.Sid:00000}  PID {m.Pid:X8}  from {GameId.Name(m.Origin)}");
    Console.WriteLine($"  {m.Nature}, gender {m.Gender}, ability slot {m.AbilitySlot}, friendship {m.Friendship}, ball {m.Ball}");
    Console.WriteLine($"  Item: {(m.HeldItem == 0 && m.NativeHeldItem == 0 ? "none" : m.HeldItemName)}");
    Console.WriteLine($"  Moves: {string.Join(", ", m.Moves.Select(x => x.Name))}");
    Console.WriteLine($"  IVs {string.Join("/", m.Ivs)}   EVs {string.Join("/", m.Evs)}");
    Console.WriteLine($"  Exp {m.Exp}, met Lv{m.MetLevel} at location {m.MetLocation}");
    foreach (var w in m.Warnings)
        Console.WriteLine("  warning: " + w);
}

static string Flags(MonRecord m) => m.Warnings.Count > 0 ? "   (!) " + m.Warnings[0] : "";
