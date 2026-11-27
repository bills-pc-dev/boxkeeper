#!/usr/bin/env bash
# Builds "Pokemon Vault.app" (self-contained, Apple Silicon by default) and zips it.
#   tools/make_mac_app.sh [osx-arm64|osx-x64] [OUTDIR]
# Works on Linux or a Mac. The .NET apphost comes ad-hoc signed; on a Mac this
# script also re-signs the whole bundle ad-hoc.
set -euo pipefail
RID=${1:-osx-arm64}
APPVER=$(sed -n "s:.*<Version>\(.*\)</Version>.*:\1:p" "$(dirname "$0")/../src/Vault.App/Vault.App.csproj")
OUT=${2:-dist}
ROOT=$(cd "$(dirname "$0")/.." && pwd)
VERSION=$(git -C "$ROOT" rev-parse --short HEAD 2>/dev/null || echo dev)
APP="$OUT/Pokemon Vault.app"
PUB=$(mktemp -d)

dotnet publish "$ROOT/src/Vault.App" -c Release -r "$RID" --self-contained -o "$PUB" -p:DebugType=none
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -R "$PUB"/. "$APP/Contents/MacOS/"
python3 "$ROOT/tools/make_icon.py" "$PUB/icon"
cp "$PUB/icon.icns" "$APP/Contents/Resources/PokemonVault.icns"
cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>Pokemon Vault</string>
  <key>CFBundleDisplayName</key><string>Pokémon Vault</string>
  <key>CFBundleIdentifier</key><string>com.mayob123.pokemonvault</string>
  <key>CFBundleExecutable</key><string>PokemonVault</string>
  <key>CFBundleIconFile</key><string>PokemonVault</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$APPVER</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>LSApplicationCategoryType</key><string>public.app-category.utilities</string>
</dict>
</plist>
PLIST
chmod +x "$APP/Contents/MacOS/PokemonVault"
if command -v codesign >/dev/null; then
  codesign --force --deep -s - "$APP"
fi
(cd "$OUT" && rm -f "Pokemon-Vault-$RID-$VERSION.zip" && zip -qry "Pokemon-Vault-$RID-$VERSION.zip" "Pokemon Vault.app")
rm -rf "$PUB"
echo "$OUT/Pokemon-Vault-$RID-$VERSION.zip"
