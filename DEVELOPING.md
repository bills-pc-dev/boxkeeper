# poke-em-on: the Pokémon vault

A PKSM-like tool for every Pokémon save: retail GB/GBC/GBA games, our
3DS ports, and (later) popular ROM hacks. Store Pokémon in one vault, move them
between games, edit them. Built on [PKHeX.Core](https://github.com/kwsch/PKHeX).



## Status: first milestone

| Piece | State |
|---|---|
| `Vault.Core` library on PKHeX.Core 26.10.18 (.NET 10) | ✓ |
| Read retail saves (anything PKHeX reads, Gen 1-9) | ✓ |
| Read FireRed 3DS (`firered3ds.sav`) | ✓ |
| Read Sword & Shield 3DS (`swsh3ds.sav`) | ✓ Kanto mons; Galar species need the build's species table (`--table`) |
| Read Heart & Soul 3DS (`hns3ds.sav`: 4084-byte sectors, 15 boxes, Gen 4+ ids) | ✓ synthetic saves; Sylveon, Bloodmoon Ursaluna, Moonblast etc. named |
| GBA cartridge saves from the Analogue Pocket, EverDrive, MiSTer and emulators: raw `.sav`/`.srm`, 64 KB halves, RTC trailers, padded files | ✓ shape kept for writing back |
| CFRU hacks (Unbound, Radical Red, Odyssey, Sword & Shield GBA...), cartridge or Unbound 3DS: 25 compressed boxes or 14 plain ones, unencrypted party | ✓ Odyssey save; names from the player's ROM (`--rom`) |
| pokeemerald-expansion hacks (Heart & Soul 2.x, Elite Redux...): species/moves by national number | ✓ Heart & Soul 2.0.4 save; held items not named yet |
| Vault folder + copy a mon in (save untouched), duplicate check | ✓ |
| Checkpoint-style save backups + restore | ✓ (library + `backup` command) |
| Mac app (`src/Vault.App`, Avalonia): save party + boxes, vault boxes, details with flags, copy to vault | ✓ first screen (read-only besides copy) |
| Mac `.app` bundle (`tools/make_mac_app.sh`, Apple Silicon, ad-hoc signed) | ✓ |
| Moving mons into a save, editor, drag and drop | next milestones |

## The app

```
dotnet run --project src/Vault.App                                   # Mac/Windows/Linux window
dotnet run --project src/Vault.App -- SAVE --rom HACK.gba --select 1,2
dotnet run --project src/Vault.App -- SAVE --screenshot out.png       # headless render, no window
```

A zip built off the Mac (`tools/make_mac_app.sh` on Linux) is only partly signed, so
macOS calls it damaged. After unzipping, run once:
`xattr -cr "/Applications/Pokemon Vault.app" && codesign --force --deep -s - "/Applications/Pokemon Vault.app"`.
Built on the Mac, the script signs the bundle itself.

Sprites are PKHeX's artwork set (`Assets/sprites`, GPLv3).

## Command line

```
dotnet run --project src/Vault.Cli -- info  ~/saves/hns3ds.sav
dotnet run --project src/Vault.Cli -- boxes ~/saves/firered3ds.sav
dotnet run --project src/Vault.Cli -- show  ~/saves/firered3ds.sav 0 1     # party slot 1
dotnet run --project src/Vault.Cli -- copy  ~/saves/firered3ds.sav 3 12    # box 3 slot 12 -> vault
dotnet run --project src/Vault.Cli -- vault
```

Save round trip (does the game itself keep every kind of change?): `roundtrip prep SAVE [--rom ROM] [--from OTHER.sav]`
edits, removes, makes New and Event Pokémon, puts Pokémon from another save and adds Rare Candies, all through the
same code the apps use. Load the result in an emulator, save in the game, then `roundtrip compare PREPPED GAME-SAVED
[--rom ROM]` checks every box slot, the party and the bag came back the same. Checked this way on FireRed, Odyssey
and Unbound (mGBA's libretro core driven headless).

For a CFRU hack, pass its ROM to name the hack's own species, moves and items:
`vault boxes "Pokemon Unbound.sav" --rom ~/roms/unbound.gba`. Names are read from the
ROM each time and never stored in this repository.

The game is picked from the file name (`firered3ds.sav`, `swsh3ds.sav`,
`hns3ds.sav`), from Heart & Soul's sector layout, or `--game`. Anything else
goes through PKHeX. The vault lives in `~/Boxkeeper` (or `$BOXKEEPER`; `~/PokemonVault` from before 0.16 is renamed on first start,
`--vault DIR`), outside `~/Documents` so it isn't synced to iCloud by default.

## Round trip in the real game

`tools/roundtrip_games.sh WORK NAME ROM SAVE OTHER.sav [--rom]` does the whole round trip without a screen: `roundtrip
prep` (with two Pokémon from OTHER.sav), then `tools/emu_save.py` loads the save into the game with mGBA's libretro core
(`apt install libretro-mgba`), presses through the title screen, opens the Start menu and saves in-game, then
`roundtrip compare`. Screenshots of each step land in WORK/NAME/shots. Odyssey's grid menu needs `EMU_KEYS=down,down`.
Results 11 Dec 2026: FireRed 398 slots + bag, Unbound 129, Odyssey 32, all kept.

`dotnet test` also runs `TransferMatrixTests`: ten kinds of save, every pair, through the vault (set
`BOXKEEPER_MATRIX_OUT=matrix.md` for the whole table).

## Vault safety

`VaultHealth` (Core): `Check` (every slot's file reads and passes its checksum), `Archive` / `AutoArchive` (zip of
vault.json, mons/, released/, log.txt, games.json in backups/vault-archives, newest 14; the apps make one a day on
start), `Restore` (archives first; Pokémon not in the backup move to released/), `History` (log.txt, newest first;
`SaveSession.Commit` adds a line per change when its backups folder is a vault's). CLI: `vault health [--backup]`.

## Vault folder (format 1)

```
vault.json         box names; each slot holds a mon's uid or null
mons/<uid>.json    the neutral record: national ids (PKHeX numbering) for species,
                   form, moves, item, ball; IVs/EVs, PID, OT...; plus RawBase64,
                   the exact bytes the game stored, so a mon returns unchanged
mons/<uid>.pk3     a standard PKHeX file, written when the mon fits retail Gen 3
backups/<game>/    save backups (newest 20 per save), backups/vault/ index snapshots
log.txt            one line per change (vault and saves); backups/vault-archives/ daily zips
```

Every file is written to a temporary name and renamed into place.

## Port tables

Ports whose ids go past retail Gen 3 ship a table of constant names
(`src/Vault.Core/Data/*.tsv`, made by `tools/gen_port_table.py` from the
decomp's headers). Names are matched to PKHeX ids at load; a name PKHeX doesn't
know is reported, never guessed. Heart & Soul's own items (GS Ball, Fertilizer…)
are named but have no PKHeX id.

## Build and test

```
dotnet build
dotnet test      # synthetic FireRed/SwSh/HnS saves; real test saves when present
```

## Rules

- Never commit saves or ROMs (`.gitignore` blocks the usual extensions).
- Unbound is personal use only: its tables will be read from the player's ROM at run
  time and never committed.
- PKHeX.Core is GPLv3, so this project is GPLv3 if it's ever shared (see NOTICE.md).

## Web version (src/Vault.Web)

Blazor WebAssembly on the same Vault.Core. Saves, ROMs and the vault live in the browser's in-memory file system;
the vault is copied to IndexedDB after each change (`WebState.Persist`). Release builds are compiled ahead of time
(`dotnet workload install wasm-tools`, about 5 minutes); `.github/workflows/web.yml` publishes to GitHub Pages on
pushes to main. Local check: `dotnet publish src/Vault.Web -c Release -o out && python3 -m http.server -d out/wwwroot`.
Debug builds skip AOT (`dotnet run --project src/Vault.Web`); the sprites are copied only on publish.
