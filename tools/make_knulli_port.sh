#!/bin/bash
# Builds the handheld Boxkeeper for Knulli (Anbernic, arm64) as a ports folder:
#   OUT/Boxkeeper/               the program, fonts, sprites
#   OUT/Boxkeeper.sh             what Knulli's Ports menu runs (a copy also sits in Boxkeeper/ so updates can bring it)
# Copy both into /userdata/roms/ports/ on the card (or over Samba: share/roms/ports).
# With --legacy, OUT is laid out as builds before 0.16 were (PokemonVault/PokemonVaultHandheld), so the updater in
# those builds accepts it; the launcher it brings renames the folder to Boxkeeper on the next start.
set -euo pipefail
OUT="${1:-dist/knulli}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
rm -rf "$OUT" && mkdir -p "$OUT"
dotnet publish "$ROOT/src/Vault.Handheld" -c Release -r linux-arm64 --self-contained true \
  -p:PublishTrimmed=false -p:DebugType=none ${APP_VERSION:+-p:Version="$APP_VERSION"} -o "$OUT/Boxkeeper" >/dev/null
git -C "$ROOT" rev-parse --short HEAD > "$OUT/Boxkeeper/VERSION" 2>/dev/null || echo dev > "$OUT/Boxkeeper/VERSION"
cat > "$OUT/Boxkeeper.sh" <<'SH'
#!/bin/bash
# Boxkeeper (handheld). Saves are only written when you choose Save, after a backup in /userdata/Boxkeeper/backups.
XDG_DATA_HOME=${XDG_DATA_HOME:-$HOME/.local/share}
if [ -d "/opt/system/Tools/PortMaster/" ]; then controlfolder="/opt/system/Tools/PortMaster"
elif [ -d "/opt/tools/PortMaster/" ]; then controlfolder="/opt/tools/PortMaster"
elif [ -d "$XDG_DATA_HOME/PortMaster/" ]; then controlfolder="$XDG_DATA_HOME/PortMaster"
else controlfolder="/roms/ports/PortMaster"; fi
[ -f "$controlfolder/control.txt" ] && source "$controlfolder/control.txt" && get_controls
# PortMaster's button map for this handheld; without it SDL guesses and only the sticks and L2 come through.
[ -n "$sdl_controllerconfig" ] && export SDL_GAMECONTROLLERCONFIG="$sdl_controllerconfig"
PORTS="$(dirname "$(readlink -f "$0")")"
DIR="$PORTS/Boxkeeper"
# Before 0.16 the program folder was called PokemonVault: rename it (and an update waiting in it) once.
[ -d "$PORTS/PokemonVault" ] && [ ! -e "$DIR" ] && mv "$PORTS/PokemonVault" "$DIR"
[ -d "$PORTS/PokemonVault.update" ] && [ ! -e "$DIR.update" ] && mv "$PORTS/PokemonVault.update" "$DIR.update"
# An update downloaded from inside Boxkeeper (Start > Settings > Check for updates) goes in now, before the program starts.
UPD="$DIR.update"
for sub in Boxkeeper PokemonVault; do
  if [ -f "$UPD/$sub/Boxkeeper" ] || [ -f "$UPD/$sub/PokemonVaultHandheld" ]; then
    rm -f "$DIR"/PokemonVaultHandheld*
    cp -rf "$UPD/$sub/." "$DIR/" && rm -rf "$UPD"
    break
  fi
done
cd "$DIR"
EXE=./Boxkeeper
[ -f "$EXE" ] || EXE=./PokemonVaultHandheld
chmod +x "$EXE"
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
"$EXE" > "$DIR/log.txt" 2>&1
exit 0
SH
chmod +x "$OUT/Boxkeeper.sh"
cp "$OUT/Boxkeeper.sh" "$OUT/Boxkeeper/Boxkeeper.sh"
if [ "${2:-}" = "--legacy" ]; then
  mv "$OUT/Boxkeeper" "$OUT/PokemonVault"
  cp "$OUT/PokemonVault/Boxkeeper" "$OUT/PokemonVault/PokemonVaultHandheld"
fi
echo "$OUT"
