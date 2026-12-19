#!/bin/bash
# Same as setup.ps1, for a Claude cloud session:  bash tools/setup.sh MyNewMod "My New Mod"
set -e
NAME="$1"; DISPLAY="$2"
[[ "$NAME" =~ ^[A-Za-z][A-Za-z0-9]*$ ]] && [ -n "$DISPLAY" ] || { echo 'usage: setup.sh MyNewMod "My New Mod"'; exit 1; }
cd "$(dirname "$0")/.."
grep -rlI --exclude-dir=.git --exclude-dir=bin --exclude-dir=obj -e 'TheGodsForgotten' -e 'The Gods Forgotten' . | while read -r f; do
  sed -i "s/The Gods Forgotten/$DISPLAY/g; s/TheGodsForgotten/$NAME/g" "$f"
done
[ -f TheGodsForgotten.csproj ] && git mv TheGodsForgotten.csproj "$NAME.csproj" 2>/dev/null || { [ -f TheGodsForgotten.csproj ] && mv TheGodsForgotten.csproj "$NAME.csproj"; }
echo "Done: $NAME ($DISPLAY)"
