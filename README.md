<p align="center"><img src="docs/boxkeeper-logo.png" alt="Boxkeeper" width="420"></p>

<p align="center">
  <a href="LICENSE"><img alt="License: GPLv3" src="https://img.shields.io/badge/license-GPLv3-blue.svg"></a>
  <a href="../../releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/bills-pc-dev/boxkeeper"></a>
</p>

Boxkeeper is a Pokémon storage and save editor for the **Mac** and for **Linux handhelds** (Anbernic and others
running Knulli). Keep Pokémon from all your games in one vault, move them between saves, edit them, and keep a
backup of every save it touches. It is built on [PKHeX.Core](https://github.com/kwsch/PKHeX), and in spirit is
PKSM for devices PKSM doesn't run on.

Supports the following:

* GBA saves: FireRed, LeafGreen, Ruby, Sapphire, Emerald (`.sav`, `.srm`, `.fla`, Analogue Pocket and EverDrive copies)
* DS saves: Diamond, Pearl, Platinum, HeartGold, SoulSilver, Black, White, Black 2, White 2 (`.sav`, `.dsv`)
* GBA ROM hacks built on CFRU (Unbound, Radical Red, Odyssey…) and pokeemerald-expansion (Heart & Soul, Lazarus, Elite Redux…), with the hack's own ROM next to the save
* Any other save PKHeX can read (Gen 1 to 9), on the Mac, for looking at and copying into the vault
* Moving Pokémon up a generation: GBA to Gen 4 (like Pal Park), Gen 4 to Gen 5 (like Poké Transfer)
* All 123 real Gen 3 event distributions, made exactly as they were given out

> **Made with AI.** Almost all of Boxkeeper's code, tests, docs and its logo were written by an AI, Claude by
> Anthropic, working under a human maintainer's direction. See [AI disclosure](#ai-disclosure) for the details.

> **Disclaimer.** Boxkeeper includes no ROMs, saves or game data; you bring your own. It changes save files:
> it backs up first and checks every write, but keep your own copies too. Please don't use it to cheat in
> online or competitive play. Not affiliated with Nintendo, Game Freak or The Pokémon Company.

## Download

Get the latest from **[Releases](../../releases/latest)**:

| File | For |
|---|---|
| `Boxkeeper-mac.zip` | Apple Silicon Macs, macOS 12 or newer |
| `Boxkeeper-knulli.zip` | 64-bit handhelds running Knulli (see [Which handhelds work](#which-handhelds-work)) |

## How to use it

### On a handheld

<p align="center"><img src="docs/guide-handheld.png" alt="Pick a save, choose a Pokémon, edit it, copy it to the vault, put it into another game, save"></p>

Controls: **D-pad** move · **A** choose · **B** back · **X** save ⇄ vault · **L/R** change box · **Start** menu
(Save, Bag, New Pokémon, Event Pokémon, Undo) · **Select + Start** quit.

**Settings** (Start on the list of saves): **Size** (Normal, Large, Extra large) makes everything bigger on small
screens, **Layout** switches between the box grid and a list, **Look** switches between Modern and Classic PC, and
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
   Anbernic) and which is newest. **Anbernic…** appears when a handheld's share is mounted and merges the two vaults.

<p align="center"><img src="docs/mac-edit.png" alt="Editor" width="49%"> <img src="docs/mac-bag.png" alt="Bag editor" width="49%"></p>

## Supported games

| Game | View & copy to vault | Put into | Edit | Bag | New / Event Pokémon | Notes |
|---|:-:|:-:|:-:|:-:|:-:|---|
| FireRed, LeafGreen, Ruby, Sapphire, Emerald | ✓ | ✓ | ✓ | ✓ | ✓ | Living dex helper on the Mac |
| Diamond, Pearl, Platinum, HeartGold, SoulSilver | ✓ | ✓ | ✓ | ✓ | – | Takes Gen 3 and Gen 4 Pokémon |
| Black, White, Black 2, White 2 | ✓ | ✓ | ✓ | ✓ | – | Takes Gen 3, 4 and 5 Pokémon |
| CFRU hacks: Unbound, Radical Red, Odyssey… | ✓ | ✓ | ✓ | ✓\* | ✓ | Needs the hack's ROM. \*Bag found from the ROM: checked on Odyssey and Unbound |
| pokeemerald-expansion hacks: Heart & Soul, Lazarus, Elite Redux… | ✓ | ✓ | ✓ | ✓\* | ✓ | Needs the hack's ROM. \*Checked on Lazarus |
| Gen 1, 2, 6, 7, 8, 9 (Mac only) | ✓ | – | – | – | – | Read through PKHeX |

**Checked by hand**: Odyssey, Unbound, Heart & Soul 2.0.4 and Lazarus saves from an Analogue Pocket and an Anbernic.
Other hacks on the same engines usually work; if one doesn't, please open an issue with the hack's name and version.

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
* **DS games**: no living dex helper or event Pokémon yet, and TM lists aren't shown (those moves are listed under
  "Every other move").
* **ROM hacks**: party editing is limited to hacks where it has been checked; otherwise put the Pokémon in a box in
  the game first. The Pokédex isn't updated when a Pokémon is put in.
* **Handheld**: nicknames can't be typed yet. Saves on encrypted or cloud-only storage aren't found.
* **No online features**: nothing is sent anywhere except the update check, which asks GitHub for the latest
  release.

## Safety

* Nothing is written until you choose **Save**. The old save is backed up first (the newest 20 per save are kept)
  and the new one is read back and checked before Boxkeeper says it's done.
* Saves it can't read with confidence are opened read-only.
* When sending a save to a device (3DS over ftpd, an SD card), it refuses to overwrite a copy that was played since
  your last sync, unless you say so.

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
