#!/bin/bash
# Builds the handheld Vault for Knulli (Anbernic, arm64) as a ports folder:
#   OUT/PokemonVault/            the program, fonts, sprites
#   OUT/Boxkeeper.sh             what Knulli's Ports menu runs (a copy also sits in PokemonVault/ so updates can bring it)
# Copy both into /userdata/roms/ports/ on the card (or over Samba: share/roms/ports).
set -euo pipefail
OUT="${1:-dist/knulli}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
rm -rf "$OUT" && mkdir -p "$OUT"
dotnet publish "$ROOT/src/Vault.Handheld" -c Release -r linux-arm64 --self-contained true \
  -p:PublishTrimmed=false -p:DebugType=none -o "$OUT/PokemonVault" >/dev/null
git -C "$ROOT" rev-parse --short HEAD > "$OUT/PokemonVault/VERSION" 2>/dev/null || echo dev > "$OUT/PokemonVault/VERSION"
cat > "$OUT/Boxkeeper.sh" <<'SH'
#!/bin/bash
# Boxkeeper (handheld). Saves are only written when you choose Save, after a backup in /userdata/PokemonVault/backups.
XDG_DATA_HOME=${XDG_DATA_HOME:-$HOME/.local/share}
if [ -d "/opt/system/Tools/PortMaster/" ]; then controlfolder="/opt/system/Tools/PortMaster"
elif [ -d "/opt/tools/PortMaster/" ]; then controlfolder="/opt/tools/PortMaster"
elif [ -d "$XDG_DATA_HOME/PortMaster/" ]; then controlfolder="$XDG_DATA_HOME/PortMaster"
else controlfolder="/roms/ports/PortMaster"; fi
[ -f "$controlfolder/control.txt" ] && source "$controlfolder/control.txt" && get_controls
# PortMaster's button map for this handheld; without it SDL guesses and only the sticks and L2 come through.
[ -n "$sdl_controllerconfig" ] && export SDL_GAMECONTROLLERCONFIG="$sdl_controllerconfig"
DIR="$(dirname "$(readlink -f "$0")")/PokemonVault"
# An update downloaded from inside Boxkeeper (Start > Settings > Check for updates) goes in now, before the program starts.
UPD="$DIR.update"
if [ -f "$UPD/PokemonVault/PokemonVaultHandheld" ]; then
  cp -rf "$UPD/PokemonVault/." "$DIR/" && rm -rf "$UPD"
fi
cd "$DIR"
chmod +x ./PokemonVaultHandheld
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
./PokemonVaultHandheld > "$DIR/log.txt" 2>&1
SH
chmod +x "$OUT/Boxkeeper.sh"
cp "$OUT/Boxkeeper.sh" "$OUT/PokemonVault/Boxkeeper.sh"
echo "$OUT"
