#!/bin/bash
# Builds the mod in a Claude cloud session, where NuGet and `dotnet build` of this csproj don't work.
#
# usage: tools/cloud-build/build.sh <managed dir> <bepinex core dir> [out dll]
#   managed dir      = a copy of F:\Steam\steamapps\common\Valheim\valheim_Data\Managed
#   bepinex core dir = a copy of the test profile's BepInEx\core (BepInEx.dll, 0Harmony.dll)
#
# One-time setup in a fresh session:
#   apt-get update && apt-get install -y dotnet-sdk-8.0
#   mkdir -p /tmp/refs && tar xzf rr-refs.tgz -C /tmp/refs     (the refs bundle, see START-HERE.md)
set -e
M="$1"; B="$2"
cd "$(dirname "$0")/../.."
NAME=$(sed -n 's:.*<AssemblyName>\(.*\)</AssemblyName>.*:\1:p' *.csproj | head -1)
OUT="${3:-bin/$NAME.dll}"
mkdir -p "$(dirname "$OUT")"
CSC=$(ls /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll 2>/dev/null | head -1)
[ -n "$CSC" ] || { echo "No Roslyn found: apt-get install -y dotnet-sdk-8.0"; exit 1; }

refs=""
for f in "$M"/*.dll; do
  case "$(basename "$f")" in
    mscorlib.dll|netstandard.dll|System*.dll|assembly_*|UnityEngine*|Unity.*|SoftReferenceableAssets.dll) refs="$refs -r:$f";;
  esac
done
# Files packed into the DLL (kept in step with the EmbeddedResource lines in the csproj):
#  - every file directly in src/Assets, as <name>.Assets.<file name>
#  - only the JPGs in the picture folders, as <name>.Assets.<folder>.<file name>
#  - the map pins (PNGs and pins.txt), as <name>.Assets.MapPins.<file name>
# An array, so file names with spaces work.
res=()
for f in src/Assets/*; do
  [ -f "$f" ] && [ "$(basename "$f")" != ".gitkeep" ] && res+=("-resource:$f,$NAME.Assets.$(basename "$f")")
done
for d in StartScreens LoadingScreens CharacterScreen; do
  for f in src/Assets/$d/*.jpg src/Assets/$d/*.jpeg; do
    [ -f "$f" ] && res+=("-resource:$f,$NAME.Assets.$d.$(basename "$f")")
  done
done
for f in src/Assets/MapPins/*.png src/Assets/MapPins/pins.txt; do
  [ -f "$f" ] && res+=("-resource:$f,$NAME.Assets.MapPins.$(basename "$f")")
done

dotnet "$CSC" -nologo -nostdlib -noconfig -langversion:7.3 -target:library -optimize \
  -nowarn:CS0436,CS1701,CS0649,CS0169,CS0414 -out:"$OUT" \
  $refs -r:"$B/BepInEx.dll" -r:"$B/0Harmony.dll" "${res[@]}" $(find src -name '*.cs')
ls -la "$OUT"
