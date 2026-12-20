#!/bin/bash
# Makes the Thunderstore upload zip: TheGodsForgotten-<version>.zip in bin/.
# Thunderstore wants manifest.json, README.md and icon.png (256x256) at the top of the zip;
# the DLL and CHANGELOG.md go there too. The mod manager puts the DLL in BepInEx/plugins.
#
# usage: tools/package.sh [dll]     (default: bin/TheGodsForgotten.dll from tools/cloud-build/build.sh;
#                                   on the PC pass bin/Release/net462/TheGodsForgotten.dll)
set -e
cd "$(dirname "$0")/.."
DLL="${1:-bin/TheGodsForgotten.dll}"
[ -f "$DLL" ] || { echo "No DLL at $DLL: build first."; exit 1; }
VER=$(sed -n 's/.*"version_number": *"\([^"]*\)".*/\1/p' package/manifest.json)
grep -q "ModVersion = \"$VER\"" src/Plugin.cs || { echo "Plugin.ModVersion doesn't match manifest $VER"; exit 1; }
OUT="bin/TheGodsForgotten-$VER.zip"
TMP=$(mktemp -d)
cp package/manifest.json package/README.md package/icon.png CHANGELOG.md "$TMP/"
cp "$DLL" "$TMP/TheGodsForgotten.dll"
rm -f "$OUT"
(cd "$TMP" && zip -q -X "$OLDPWD/$OUT" manifest.json README.md icon.png CHANGELOG.md TheGodsForgotten.dll)
rm -rf "$TMP"
ls -la "$OUT"
