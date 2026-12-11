#!/bin/bash
# Real-game transfer check: for each game, Boxkeeper edits, removes, adds, makes New/Event Pokémon, puts in two
# Pokémon from another game's save and changes the bag; then the real game (mGBA, headless) loads that save and saves
# in-game; then `roundtrip compare` checks the game kept every change. Nothing here includes ROMs or saves: pass your own.
#
#   tools/roundtrip_games.sh WORKDIR NAME ROM SAVE OTHER_SAVE [--rom]   (one game; repeat for each)
#
# EMU_KEYS=down,down tells emu_save.py how to reach Save from the menu's first item (see it).
# --rom passes the ROM to Boxkeeper too (hacks: their own species, moves and items come from it).
set -euo pipefail
WORK="$1"; NAME="$2"; ROM="$3"; SAVE="$4"; OTHER="$5"; WITHROM="${6:-}"
CLI="${VAULT_CLI:-dotnet run --project $(dirname "$0")/../src/Vault.Cli --}"
mkdir -p "$WORK/$NAME"
cp "$SAVE" "$WORK/$NAME/prepped.sav"
ROMARG=(); [ "$WITHROM" = "--rom" ] && ROMARG=(--rom "$ROM")
$CLI roundtrip prep "$WORK/$NAME/prepped.sav" --from "$OTHER" --vault "$WORK/$NAME/vault" "${ROMARG[@]}" | tee "$WORK/$NAME/prep.txt"
python3 -I "$(dirname "$0")/emu_save.py" "$ROM" "$WORK/$NAME/prepped.sav" "$WORK/$NAME/game-saved.sav" --shots "$WORK/$NAME/shots" ${EMU_KEYS:+--keys "$EMU_KEYS"}
$CLI roundtrip compare "$WORK/$NAME/prepped.sav" "$WORK/$NAME/game-saved.sav" "${ROMARG[@]}" | tee "$WORK/$NAME/compare.txt"
