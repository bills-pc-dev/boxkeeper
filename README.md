<p align="center"><img src="docs/boxkeeper-logo.png" alt="Boxkeeper" width="420"></p>

<p align="center">
  <a href="LICENSE"><img alt="License: GPLv3" src="https://img.shields.io/badge/license-GPLv3-blue.svg"></a>
  <a href="../../releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/bills-pc-dev/boxkeeper"></a>
</p>

Boxkeeper is a Pokémon storage and save editor for the **Mac** and for **Linux handhelds** (Anbernic and others
running Knulli). Keep Pokémon from all your games in one vault, move them between saves, edit them, and keep a
backup of every save it touches. It is built on [PKHeX.Core](https://github.com/kwsch/PKHeX), and in spirit is
PKSM for devices PKSM doesn't run on.

<p align="center">
  <img src="docs/handheld-home.png" alt="Boxkeeper on a handheld: a tile for each game it found a save for" width="48%">
  <img src="docs/mac-main.png" alt="Boxkeeper on a Mac: the save's boxes, the Pokémon picked and the vault" width="48%">
</p>

Supports the following:

* GBA saves: FireRed, LeafGreen, Ruby, Sapphire, Emerald (`.sav`, `.srm`, `.fla`, Analogue Pocket and EverDrive copies)
* DS saves: Diamond, Pearl, Platinum, HeartGold, SoulSilver, Black, White, Black 2, White 2 (`.sav`, `.dsv`)
* GBA ROM hacks built on CFRU (Unbound, Radical Red, Odyssey…) and pokeemerald-expansion (Heart & Soul, Lazarus, Elite Redux…), with the hack's own ROM next to the save
* Any other save PKHeX can read (Gen 1 to 9), on the Mac, for looking at and copying into the vault
* Moving Pokémon up a generation: GBA to Gen 4 (like Pal Park), Gen 4 to Gen 5 (like Poké Transfer)
* Real event distributions, made exactly as they were given out: all 123 from Gen 3, and the DS games' Mystery Gifts

> **Made with AI.** Almost all of Boxkeeper's code, tests, docs and its logo were written by an AI, Claude by
> Anthropic, working under a human maintainer's direction. See [AI disclosure](#ai-disclosure) for the details.

> **Disclaimer.** Boxkeeper includes no ROMs, saves or game data; you bring your own. It changes save files:
> it backs up first and checks every write, but keep your own copies too. Please don't use it to cheat in
> online or competitive play. Not affiliated with Nintendo, Game Freak or The Pokémon Company.

## Download

**On an iPhone, iPad, Android phone or any computer, nothing to install:** open **[bills-pc-dev.github.io/boxkeeper](https://bills-pc-dev.github.io/boxkeeper/)**
in Safari (or any browser). It's the same Boxkeeper, running entirely in the browser: saves never leave your device.
See [Playing on an iPhone](#playing-on-an-iphone-delta-and-other-emulators).

For the Mac app and handhelds, get the latest from **[Releases](../../releases/latest)**:

| File | For |
|---|---|
| `Boxkeeper-mac.zip` | Apple Silicon Macs, macOS 12 or newer |
| `Boxkeeper-handheld.zip` | 64-bit handhelds running Knulli (see [Which handhelds work](#which-handhelds-work)) |

The release also has `Boxkeeper-knulli.zip` and `Pokemon-Vault-knulli.zip`: the same build for copies installed
before 0.16, which look for those names when they update. You don't need them for a new install.

## Installing on a handheld, step by step

You only do this once. After that, Boxkeeper updates itself over Wi-Fi (**Start** on the home screen →
**Check for updates**).

**No computer?** You can do all of this from a phone instead: see [Installing from a phone](#installing-from-a-phone-no-computer)
just below.

**1. Download.** On your computer, download `Boxkeeper-handheld.zip` from [Releases](../../releases/latest) and
double-click it to unzip. You get a folder with two things inside: `Boxkeeper.sh` and a folder called
`Boxkeeper`. Keep both.

**2. Open the handheld's files on your computer.** Pick whichever is easier:

<details open>
<summary><b>Over Wi-Fi (no need to take the card out)</b></summary>

1. On the handheld, turn on Wi-Fi: **Start** → **Network settings** → turn Wi-Fi on and pick your network.
   The handheld and the computer must be on the same Wi-Fi.
2. Still on the handheld, make a note of its **IP address** on that screen (it looks like `192.168.1.23`).
3. On a **Mac**: in Finder, choose **Go → Connect to Server…** (or press ⌘K), type `smb://knulli.local` and
   click **Connect**. If that doesn't find it, type `smb://` followed by the IP address instead, for example
   `smb://192.168.1.23`. Choose **Guest** if it asks how to connect, then pick the **share** folder.
4. On **Windows**: open File Explorer, click the address bar, type `\\KNULLI\share` and press Enter. If that
   doesn't work, type `\\192.168.1.23\share` with your handheld's IP address instead.
5. You now see the handheld's folders (`roms`, `saves`, `bios`…). Leave the handheld switched on and awake
   while you copy. If it goes to sleep, the copy stops.

</details>

<details>
<summary><b>With the SD card</b></summary>

1. Switch the handheld **off** properly (**Start** → **Quit** → **Shutdown**), then take out the SD card that has
   your games on it. On two-card handhelds, that's usually the card in the second slot (TF2).
2. Put the card in your computer, using an adapter if you need one.
3. Open the drive called **SHARE** (on some cards it's just the only drive that has a `roms` folder in it).
   If your computer offers to "format" or "repair" the card, click **Cancel**.

</details>

**3. Copy Boxkeeper in.** Open the `roms` folder, then the `ports` folder inside it. Drag **both**
`Boxkeeper.sh` and the `Boxkeeper` folder into `ports`. When it's done you should have:

```
roms/
  ports/
    Boxkeeper.sh
    Boxkeeper/
```

Boxkeeper keeps its vault, settings and save backups in a folder of its own, `Boxkeeper` at the top of the
card (next to `roms` and `saves`). Copies from before 0.16 called both folders `PokemonVault`; they're renamed
to `Boxkeeper` by themselves the first time 0.16 starts, with everything in them kept.

If you used the SD card, eject it properly (Mac: the ⏏ button next to it in Finder; Windows: **Safely Remove**)
before taking it out, then put it back in the handheld.

**4. Start it.** On the handheld, go to **Ports** → **Boxkeeper**. If Ports doesn't show it yet, open the
**Start** menu → **Game settings** → **Update gamelists** (or just restart the handheld). The first start takes a
few seconds while it looks for saves.

**Updating later.** Boxkeeper: **Start** on the home screen → **Check for updates**, then quit and start it
again. No computer needed. If the handheld has no Wi-Fi, repeat steps 1 to 3 and say **Replace** when asked.

**Getting saves onto the handheld.** Boxkeeper finds saves in `saves/gba` and `saves/nds` (RetroArch, DraStic),
next to the game in `roms/gba` and `roms/nds`, and in PokeDaisy's saves folder. To bring a save from somewhere
else (an Analogue Pocket, a flash cart, an emulator on your computer), copy it into `saves/gba` (or
`saves/nds`) the same way as above, and give it the **same name as the game file** with `.srm` (GBA, RetroArch)
or `.sav` at the end, e.g. `Pokemon Emerald.gba` → `Pokemon Emerald.srm`. Then choose **Look again** on a grey
tile, or restart Boxkeeper.

**Something wrong?** Open an issue with the "Handheld report" form, and a photo if you can.

### Installing from a phone (no computer)

An iPhone, iPad or Android phone can do the copying over Wi-Fi. The phone and the handheld must be on the same Wi-Fi.

**On the handheld first:** **Start** → **Network settings** → turn Wi-Fi on, pick your network, and note the
**IP address** shown there (it looks like `192.168.1.23`). Keep the handheld switched on and awake until the copy
is done.

<details open>
<summary><b>iPhone or iPad</b></summary>

1. In Safari, open **[the latest release](../../releases/latest)**, tap `Boxkeeper-handheld.zip` and tap
   **Download**.
2. Open the **Files** app → **Downloads**, and tap `Boxkeeper-handheld.zip`. Files unzips it into a folder called
   `Boxkeeper-handheld`, with `Boxkeeper.sh` and a `Boxkeeper` folder inside.
3. Still in Files, go to **Browse**, tap **⋯** (top right) → **Connect to Server**, type `smb://` and the
   handheld's IP address (for example `smb://192.168.1.23`) and tap **Connect**. Choose **Guest**, then **Next**.
4. Go back to **Downloads** → `Boxkeeper-handheld`. Tap **Select**, tap both `Boxkeeper.sh` and `Boxkeeper`, then
   tap the folder button at the bottom (**Move**). Pick the handheld under **Shared**, then **share** → **roms** →
   **ports**, and tap **Copy**. It takes a minute or two.
5. Carry on with [step 4](#installing-on-a-handheld-step-by-step) above: **Ports** → **Boxkeeper** on the handheld.

</details>

<details>
<summary><b>Android</b></summary>

1. Install a file manager that can open network folders, for example **Material Files** or **CX File Explorer**
   (both free).
2. In Chrome, open **[the latest release](../../releases/latest)** and download `Boxkeeper-handheld.zip`. In the
   file manager, open **Downloads** and extract the zip.
3. In the file manager, add a network folder (**SMB** / **LAN**) with the handheld's IP address, signing in as a
   guest or anonymous user. Open **share** → **roms** → **ports**.
4. Copy both `Boxkeeper.sh` and the `Boxkeeper` folder from the extracted zip into **ports**.
5. On the handheld: **Ports** → **Boxkeeper** (if it isn't there yet, **Start** → **Game settings** →
   **Update gamelists**).

</details>

After that first install, updates need nothing at all: **Start** on Boxkeeper's home screen → **Check for updates**.

## How to use it

### On a handheld

The home screen shows a tile for every game Boxkeeper found a save for, with the trainer and play time. Grey
tiles are games it supports but hasn't found a save for yet: choose one to see where it looks.

<p align="center"><img src="docs/handheld-home.png" alt="Home screen: a coloured tile for each game with a save, grey tiles for supported games without one" width="70%"></p>

<p align="center"><img src="docs/guide-handheld.png" alt="Pick a save, choose a Pokémon, edit it, copy it to the vault, put it into another game, save"></p>

Controls: **D-pad** move · **A** choose · **B** back · **X** save ⇄ vault · **L/R** change box · **Start** menu
(Save, Bag, New Pokémon, Event Pokémon, Undo) · **Select + Start** quit. On the home screen, **Y** lists every
save file found by its file name and folder, so you can open a particular one (useful with two saves of one game).

**X** on the home screen opens the vault on its own, and **Y** in the vault sorts it (one box or every box) by
Pokédex number, name, level or the game each Pokémon came from; the old order is backed up first.

**Edit** starts with the **Nickname**: an on-screen keyboard (**A** types, **B** deletes, **Y** switches between
ABC, abc and 123, **X** adds a space, **L** goes back to the species name, **Start** is done).

**A** on a Pokémon also offers **Why isn't it legal?** (every problem PKHeX finds, in full) and **Remove** (from a save:
written when you save, backed up first; from the vault: its files move to the vault's `released` folder). In
**New Pokémon** the list is by National Dex number in generation groups (**L/R** jump a generation, **Y** sorts by
name). For FireRed, LeafGreen, Ruby, Sapphire and Emerald you then pick the game it was caught in, and Boxkeeper
makes it from a real encounter there, so it passes PKHeX's legality check (the level is raised if it can't legally
be that low). Pokémon hatched from an egg show met level 0, as in the real games.

**Settings** (Start on the home screen): **Size** (Normal, Large, Extra large) makes text and pictures bigger,
showing fewer rows at a time, **Layout** switches between the box grid and a list, **Look** switches between Modern and Classic PC, and
**Check for updates** downloads the newest release over Wi-Fi. Boxkeeper fits itself to any screen shape
(4:3, 3:2, 16:9).

<p align="center"><img src="docs/settings-looks.png" alt="Grid and list layouts, Modern and Classic PC looks, Normal and Extra large sizes" width="85%"></p>

### On a Mac

<p align="center"><img src="docs/mac-main.png" alt="Main window: the save's party and boxes, the chosen Pokémon, and the vault" width="85%"></p>

1. **Games** → pick a game and point it at its save (and, for a ROM hack, at its ROM).
2. Click a Pokémon to see it. **Copy to vault** keeps a copy; drag or use **Put** to move vault Pokémon into a save.
3. **Edit…** changes level, nature, shiny, friendship, held item, moves, IVs and EVs. **Bag…** edits items.
4. **Save** writes the changes, after a backup. **Backups…** restores any earlier copy.
5. **Saves…** shows every copy of a game's save (this Mac, a 3DS, an Analogue Pocket or EverDrive card, an
   Anbernic) and which is newest. The Mac and handheld vaults **sync by themselves** whenever the handheld's share is mounted on the Mac (over Wi-Fi in Finder) and Boxkeeper isn't open on the handheld: Pokémon added on either side are copied across, and ones removed on either side are removed on the other. **Anbernic…** does the same by hand. **Vault folder…** (under the vault) moves the Mac's vault into iCloud Drive, Dropbox or any folder, so every Mac using that folder shares one vault; the handheld still syncs through the Mac.

6. **Playing one save on several devices:** play anywhere, then open **Saves…** and press **Bring older copies up to
   date**. The newest copy (by play time inside the save) goes to every older one, each backed up first. Copies
   played separately since are left for you to choose.
7. **Share…** on any Pokémon saves it as a file for a friend (.pk3/.pk4/.pk5, which PKHeX and PKSM read too, or
   .bkmon for ROM hack Pokémon) and shows its Showdown text. Drag a Pokémon file onto the window, or drop it in the
   vault's `Inbox` folder, and it goes into the vault. On the handheld: vault Pokémon › **Share as a file** writes to
   `Boxkeeper/Shared`, and files copied into `Boxkeeper/Inbox` are taken in when Boxkeeper starts.

You can also drag a save file (or a hack's ROM) onto the window to open it.

<p align="center"><img src="docs/mac-edit.png" alt="Editor" width="49%"> <img src="docs/mac-bag.png" alt="Bag editor" width="49%"></p>

### One vault on every device

Boxkeeper keeps one vault file, **Boxkeeper Vault.bkvault**, in iCloud Drive › Boxkeeper Saves. Every device merges
it into its own vault and writes the merged vault back, so Pokémon added (or removed) anywhere reach the rest:

- **Mac:** nothing to do. Boxkeeper keeps the file up to date whenever its window opens, comes back or closes.
- **iPhone or iPad (web version):** **Open vault file…** under the vault, pick it in Files. After changes,
  **Save vault file…** back into the same folder and choose *Replace*.
- **Handheld:** copy the file into the `Boxkeeper` folder on the SD card. Boxkeeper merges it when it starts and
  writes it back when it closes; copy it back into iCloud Drive afterwards. (The Mac also still syncs with the
  handheld by itself when its share is connected in Finder.)

Any shared folder works the same way: Dropbox, Google Drive or a USB stick, as long as it's the same file.

### Playing on an iPhone (Delta and other emulators)

Boxkeeper makes a folder called **Boxkeeper Saves** in iCloud Drive. With Delta:

1. In Delta, touch and hold the game › **Export Save File**, and save it into iCloud Drive › Boxkeeper Saves.
2. On the Mac, open **Games**: the save is listed under *From your iPhone*. Edit it, move Pokémon, then **Save**.
3. Back in Delta, touch and hold the game › **Import Save File**, and pick the same file.

**No Mac?** Use the web version on the phone itself: open [bills-pc-dev.github.io/boxkeeper](https://bills-pc-dev.github.io/boxkeeper/)
in Safari (Share › Add to Home Screen makes it an app icon), export the save from Delta to Files, **Open save**, make
your changes, **Save**, then **Save to Files** and import it back into Delta. Moving, editing, New Pokémon, living
dex and sharing all work there; the web vault is kept in Safari on that phone. A living dex takes about a minute
on a phone.

To keep the iPhone in step with your other devices, add the file in **Saves…** as *iPhone (iCloud Drive)*. Other
iPhone emulators that save into Files (RetroArch, Provenance) work the same way.

## Supported games

| Game | View & copy to vault | Put into | Edit | Bag | New / Event Pokémon | Notes |
|---|:-:|:-:|:-:|:-:|:-:|---|
| FireRed, LeafGreen, Ruby, Sapphire, Emerald | ✓ | ✓ | ✓ | ✓ | ✓ | Living dex helper on the Mac |
| Diamond, Pearl, Platinum, HeartGold, SoulSilver | ✓ | ✓ | ✓ | ✓ | ✓ | Takes Gen 3 and Gen 4 Pokémon. Living dex helper on the Mac |
| Black, White, Black 2, White 2 | ✓ | ✓ | ✓ | ✓ | ✓ | Takes Gen 3, 4 and 5 Pokémon. Living dex helper on the Mac |
| CFRU hacks: Unbound, Radical Red, Odyssey… | ✓ | ✓ | ✓ | ✓\* | ✓ | Needs the hack's ROM. \*Bag found from the ROM: checked on Odyssey and Unbound |
| pokeemerald-expansion hacks: Heart & Soul, Lazarus, Elite Redux… | ✓ | ✓ | ✓ | ✓\* | ✓ | Needs the hack's ROM. \*Checked on Lazarus |
| Gen 1, 2, 6, 7, 8, 9 (Mac only) | ✓ | – | – | – | – | Read through PKHeX |

### ROM hacks

The major hacks on the two engines Boxkeeper reads (hacks with made-up Pokémon aren't included: their Pokémon
couldn't go into any other game). Each gets its own entry in **Games** on the Mac and its own tile on the handheld.

| Hack | Engine | Based on | Status |
|---|---|---|---|
| Radical Red | CFRU | FireRed | Should work, not checked by hand yet |
| Unbound | CFRU | FireRed | **Checked**: saves from an Analogue Pocket, an EverDrive and an Anbernic, and the game itself loads and keeps every change |
| Odyssey | CFRU | FireRed | **Checked**: as above, Pokédex included |
| Inflamed Red | CFRU | FireRed | Should work, not checked by hand yet |
| Heart & Soul | pokeemerald-expansion | Emerald | **Checked**: 2.0.4 saves from an Analogue Pocket and an Anbernic |
| Elite Redux | pokeemerald-expansion | Emerald | Should work, not checked by hand yet |
| Lazarus | pokeemerald-expansion | Emerald | **Checked** |
| Emerald Imperium | pokeemerald-expansion | Emerald | Should work, not checked by hand yet |
| Emerald Seaglass | pokeemerald-expansion | Emerald | Should work, not checked by hand yet |

Other hacks on the same engines usually work too. If one doesn't, or you've checked one marked "should work", please
open an issue with the hack's name and version.

**Where the handheld looks for saves**: `saves/gba`, `saves/nds` (RetroArch, DraStic), `roms/gba`, `roms/nds`
(next to the game) and PokeDaisy's saves folder. A hack's ROM is found next to the save or in `roms/gba`.

## Requirements

* **Mac**: Apple Silicon, macOS 12 Monterey or newer. The app isn't notarised, so after unzipping run once:
  `xattr -cr "/Applications/Boxkeeper.app"`. Intel Macs, Windows and Linux desktops: build from source (below).
* **Handheld**: a 64-bit (arm64) Linux handheld running [Knulli](https://knulli.org). Wi-Fi is only needed for
  updates. See [Which handhelds work](#which-handhelds-work).
* **Your own files**: the save, and for a ROM hack, the hack's ROM (read only, to learn its Pokémon, moves and items).

## Which handhelds work

Boxkeeper is built for 64-bit ARM Linux (`linux-arm64`), draws its own screen with SDL2 and reads buttons through
PortMaster's controller map. Whether a handheld works mostly comes down to its chip and its firmware, not its brand.

| Status | Handhelds | Firmware |
| --- | --- | --- |
| **Tested** | Anbernic RG34XX-SP | Knulli |
| **Should work, untested** | Other Anbernic H700 handhelds (RG35XX Plus / H / SP / 2024, RG40XX H / V, RG CubeXX, RG34XX, RG28XX) and other 64-bit Knulli devices | Knulli |
| **Might work, untested** | The same handhelds on other firmwares that run PortMaster ports | ROCKNIX, muOS, ArkOS |
| **Won't work** | 32-bit-only handhelds (for example the original 2023 RG35XX on its stock firmware), Android handhelds, Windows handhelds | |

If you try it on something new, please open an issue with the handheld, its firmware and version, and whether the
buttons, the screen size and saving worked. Confirmed devices move into the **Tested** row.

## Limitations and restrictions

* **Close the game first.** Editing a save while an emulator has it open means one of you overwrites the other.
* **Pokémon only move up generations**, never down, as in the real games. A hack's own Pokémon (ones that exist
  only in that hack) can't move into an official game.
* **Legality is advisory.** Boxkeeper uses PKHeX's legality check and flags doubtful Pokémon, but it won't stop
  you; edited Pokémon may not be legal for online play.
* **DS games**: the living dex and New Pokémon use encounters from the save's own generation, so a few Pokémon
  only catchable in older games (for example the legendary birds in Black 2 and White 2) are left out.
* **ROM hacks**: party editing is limited to hacks where it has been checked; otherwise put the Pokémon in a box in
  the game first. The Pokédex is marked when a Pokémon is put in for CFRU hacks whose Pokédex Boxkeeper can find
  (checked on Unbound and Odyssey); pokeemerald-expansion hacks (Heart & Soul...) aren't updated yet.
* **Handheld**: saves on encrypted or cloud-only storage aren't found.
* **No online features**: nothing is sent anywhere except the update check, which asks GitHub for the latest
  release.

## Safety

### Your saves

* Nothing is written until you choose **Save**. The old save is backed up first (the newest 20 per save are kept)
  and the new one is read back and checked before Boxkeeper says it's done.
* Saves it can't read with confidence are opened read-only.
* When sending a save to a device (3DS over ftpd, an SD card), it refuses to overwrite a copy that was played since
  your last sync, unless you say so.

### Your vault

**Vault safety** (Mac: the button under the vault; handheld: **Start** → **Settings** → **Vault safety**) shows:

* **A check of every Pokémon**: each one's file is there, reads, and matches its checksum. Anything wrong is listed
  by box and slot.
* **Whole-vault backups**: Boxkeeper zips the whole vault once a day when it starts (the last 14 are kept, in the
  vault's `backups/vault-archives` folder), and you can make one any time with **Back up now**. **Restore** puts
  the vault back as it was; the vault as it was just before is backed up too, so a restore can be undone the same way.
* **History**: every Pokémon added, removed or sorted, every Pokémon put into a save (which game, which box), every
  backup and restore, newest first. The same list is kept as plain text in the vault's `log.txt`.

Taking a Pokémon out of the vault never deletes it: its file moves to the vault's `released` folder. Keeping the vault
in iCloud Drive or Dropbox (**Vault folder…** on the Mac) gives you an off-device copy as well.

<p align="center"><img src="docs/vault-safety.png" alt="Vault safety: healthy, 5 Pokémon, last backup just now, Back up now, Restore and the history" width="70%"></p>

### How transfers are tested

Every change goes through the same tests before a release:

* **Every game to every game**: Pokémon from FireRed, Emerald, Ruby, Diamond, Platinum, HeartGold, Black, Black 2, a
  CFRU hack and a pokeemerald-expansion hack are moved through the vault into each of the others. Each result must
  open with good checksums and be the same Pokémon (species, PID, trainer, IVs, moves); legal Pokémon must stay legal;
  moves that aren't allowed (down a generation, a species the game doesn't have) must be refused with a reason.
* **Visiting a hack and coming back**: a legal FireRed Pokémon put into Unbound or Heart & Soul and taken back again
  must come back byte for byte, and still legal.
* **In the real games**: Boxkeeper edits, removes, adds and moves Pokémon in a save, then the game itself (mGBA, run
  without a screen) loads it and saves in-game, and every box slot, the party and the bag are compared. Checked on
  FireRed, Unbound and Odyssey ([how](DEVELOPING.md#round-trip-in-the-real-game)).

## Roadmap

See [ROADMAP.md](ROADMAP.md) for what's planned. Ideas and bug reports are welcome as issues.

## Building

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet test tests/Vault.Tests
dotnet run --project src/Vault.App           # desktop app (Mac, Windows, Linux)
tools/make_mac_app.sh                         # Boxkeeper.app zip (runs on Linux too)
tools/make_knulli_port.sh                     # handheld ports folder
```

Running the release workflow (`.github/workflows/release.yml`) with a tag builds both zips and publishes a release.
Code layout, the vault format and save-format notes are in [DEVELOPING.md](DEVELOPING.md).

## AI disclosure

Boxkeeper is an AI-written project, and it's said up front so you can decide how much to trust it.

* **Who wrote what.** The code, the tests, this README and the other docs, the release workflow and the logo
  (drawn by a script, `tools/make_icon.py`) were written by Claude, Anthropic's AI model, through Claude Code.
  Nearly every commit is authored `Claude <noreply@anthropic.com>`. A human maintainer chose the features, made
  the design calls, reviewed the results and tested the app on a real Mac and Anbernic handheld with real saves.
* **How it was checked.** Every change goes through the automated test suite (`tests/Vault.Tests`, over 100
  tests that build and read back real save formats), and the release workflow runs those tests before it
  publishes anything. Screens are checked from headless screenshots. Hand tests on real hardware cover the main
  paths, but not every game and hack: see [Limitations](#limitations-and-restrictions).
* **What is not AI.** Save reading and writing for the official games, legality checks and event data come from
  [PKHeX.Core](https://github.com/kwsch/PKHeX), which is written by people. Pokémon pictures are PKHeX's artwork
  or are read from your own ROM. No AI-generated images of Pokémon are included.
* **No AI at run time.** Boxkeeper doesn't call any AI service. It never sends your saves, ROMs or anything else
  anywhere but your own devices: its only connections are the optional update check against this repository's
  GitHub releases and transfers you start yourself (sending a save to your 3DS over ftpd, for example).
* **Mistakes.** AI-written code can be wrong in confident-looking ways. Boxkeeper backs up before every write and
  reads each write back, but keep your own copies, and please report anything odd as an issue.

## Dependencies and credits

* [PKHeX.Core](https://github.com/kwsch/PKHeX) (GPLv3) by Kaphotics and contributors: save reading and writing,
  legality checks, event data. Its artwork sprites are used for Pokémon pictures.
* [Avalonia](https://avaloniaui.net) (MIT) for the desktop app; [SkiaSharp](https://github.com/mono/SkiaSharp) (MIT)
  and SDL2 (zlib) for the handheld; the [Inter](https://rsms.me/inter/) font (OFL).
* Full notices are in [NOTICE.md](NOTICE.md). Boxkeeper is GPLv3 because it builds on PKHeX.Core.

Pokémon is © Nintendo / Game Freak / Creatures. This is a fan project and is not affiliated with them.
