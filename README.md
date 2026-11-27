<p align="center"><img src="docs/boxkeeper-logo.png" alt="Boxkeeper" width="420"></p>


A home for all your Pokémon, across every game you play: GBA cartridges, DS games, emulators, handhelds and ROM
hacks. Keep them in one place, move them between games, edit them, and see which copy of a save is newest.
Think of PKSM, but for a Mac and for Linux handhelds such as the Anbernic, built on
[PKHeX.Core](https://github.com/kwsch/PKHeX).

**Download:** see [Releases](../../releases). There are two zips:

| File | For |
|---|---|
| `Boxkeeper-mac.zip` | Apple Silicon Macs (macOS 12 or newer) |
| `Boxkeeper-knulli.zip` | Anbernic and other arm64 handhelds running Knulli |

No ROMs, saves or game data are included. You bring your own.

## What it does

- **Reads and edits saves**:
  - Gen 3: FireRed, LeafGreen, Ruby, Sapphire, Emerald
  - DS: Diamond, Pearl, Platinum, HeartGold, SoulSilver, Black, White, Black 2, White 2
  - Popular GBA ROM hacks: CFRU hacks such as Unbound, Odyssey and Radical Red, and pokeemerald-expansion hacks such as Heart & Soul and Lazarus. Put the hack's ROM next to its save and its own Pokémon, moves, items and pictures are read from it.
- **The vault.** Copy Pokémon out of any save into one vault, then put them into another game. Every save is
  backed up before it is written, and you can restore any backup.
- **Moving up.** GBA Pokémon go into DS games (like Pal Park), and Gen 4 Pokémon go into Gen 5 (like Poké Transfer). Pokémon never move back down, and a Pokémon that looks doubtful gets a legality warning.
- **Editor**: level, nature, held item, moves (with type, power and the game's own learnsets), shiny, friendship.
- **Bag editor** for retail games, DS games and the hacks above.
- **Pokédex**: which species you own and where each one is kept, including a hack's own Pokédex.
- **Saves screen**: every copy of a game's save (this Mac, a 3DS over ftpd, an Analogue Pocket or EverDrive card,
  an Anbernic) side by side, showing which is newest, so you can carry on with the right one.
- **Anbernic sync.** With the handheld's share mounted in Finder, the Mac's vault and the handheld's vault can be
  merged (nothing is ever removed), and its saves added to the Saves screen.

## Installing

### Mac

1. Unzip `Boxkeeper-mac.zip` and move **Boxkeeper.app** to Applications.
2. The app isn't notarised, so run this once in Terminal, otherwise macOS says it is damaged:
   ```
   xattr -cr "/Applications/Boxkeeper.app"
   ```
3. Open it, choose **Games**, and point each game at its save (and a hack at its ROM).

The vault lives in `~/PokemonVault`, outside Documents, so iCloud doesn't sync it unless you want it to.

### Anbernic (Knulli)

1. If Boxkeeper is running on the handheld, close it.
2. Unzip `Boxkeeper-knulli.zip` into `roms/ports/` on the SD card, or over the network share
   (Finder > Go > Connect to Server > `smb://` and the handheld's address).
3. It appears under **Ports > Boxkeeper** (with its artwork after *Update gamelists*). The handheld finds saves in RetroArch's and DraStic's folders, in PokeDaisy's, and next to the ROMs.

**Settings** (Start on the list of saves):
- **Size**: Normal, Large or Extra large. Makes everything bigger on small screens. Boxkeeper also fits itself to the screen's shape (4:3, 3:2, 16:9).
- **Layout**: Grid (box slots with a details panel) or List (one row per Pokémon).
- **Look**: Modern (dark) or Classic PC (light).
- **Check for updates**: with Wi-Fi on, downloads the newest release from this page and puts it in the next time you start Boxkeeper.

<p align="center"><img src="docs/handheld-grid.png" width="45%"> <img src="docs/handheld-classic-list.png" width="40%"></p>

Controls: D-pad to move, **A** to edit or copy, **X** to switch to the vault, **B** back, **L/R** change box, **Start** for the menu (Save, Bag, Undo). Nothing is written until you choose Save, and the old save is backed up first in `PokemonVault/backups`.

## Safety

- A save is only written when you press **Save**, after a backup.
- Saves the app can't read with confidence are opened read-only.
- Updating a save on a device (3DS over ftpd, SD card) refuses to overwrite a copy that was played since your
  last sync, unless you say so.

## Building from source

Needs the .NET 10 SDK.

```
dotnet test tests/Vault.Tests
dotnet run --project src/Vault.App           # the desktop app (Mac, Windows, Linux)
tools/make_mac_app.sh                         # Mac .app zip (works on Linux too)
tools/make_knulli_port.sh                     # Knulli ports folder
```

Pushing a tag such as `v1.0` builds both zips and publishes a release (`.github/workflows/release.yml`).
More detail on the code, the vault format and the save formats is in [DEVELOPING.md](DEVELOPING.md).

## Licence and credits

GPLv3 (see [LICENSE](LICENSE)), because it builds on PKHeX.Core. Credits for PKHeX, its sprites, the
Inter font and others are in [NOTICE.md](NOTICE.md).

Pokémon is © Nintendo / Game Freak / Creatures. This is a fan project, not affiliated with them.
