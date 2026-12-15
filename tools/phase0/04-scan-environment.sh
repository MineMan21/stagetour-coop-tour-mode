#!/usr/bin/env bash
# Read-only scan of the game folder for anti-cheat, the online stack, versions and
# the BepInEx log. Writes recon-out/environment.txt. Works on the host or in the box.
set -uo pipefail
. "$(dirname "$0")/../config.sh"
need_game
mkdir -p "$RECON_OUT"
OUT="$RECON_OUT/environment.txt"
{
echo "## Top-level game folder"
ls -la "$GAME_DIR"
echo
echo "## Anti-cheat files (name match, whole game folder, BepInEx excluded)"
find "$GAME_DIR" -path "$GAME_DIR/BepInEx" -prune -o -iregex \
  '.*\(easyanticheat\|eac_\|eaclauncher\|battleye\|beservice\|be_\|anticheat\|anti-cheat\|nprotect\|gameguard\|xigncode\|vanguard\|denuvo\|mhyprot\|acesdk\|ace-\|tpsvc\|wellbia\|equ8\|faceit\).*' \
  -print 2>/dev/null
echo "(end of list)"
echo
echo "## Native plugins (online, input and audio middleware show up here)"
ls -la "$GAME_DATA_DIR/Plugins" "$GAME_DATA_DIR/Plugins/x86_64" 2>/dev/null
echo
echo "## Other DLLs next to the exe"
find "$GAME_DIR" -maxdepth 1 -iname '*.dll' -printf '%f\t%s\n'
echo
echo "## Interop assemblies that hint at online, platform, input or anti-cheat"
ls -1 "$INTEROP_DIR" 2>/dev/null | grep -Ei \
  'steam|epic|eos|playfab|photon|nakama|mirror|netcode|fishnet|unity\.services|gamelift|braincloud|firebase|sentry|backtrace|analytics|telemetry|anticheat|easyanticheat|rewired|inputsystem|wwise|fmod|discord|galaxy|xbox|gdk|playstation' \
  || echo "(none matched)"
echo
echo "## Unity version (from the Unity player file, best effort)"
for f in "$GAME_DIR/UnityPlayer.dll" "$GAME_DATA_DIR/globalgamemanagers" "$GAME_DATA_DIR/data.unity3d"; do
  [ -f "$f" ] && { echo "$f:"; grep -aoE '20[0-9]{2}\.[0-9]+\.[0-9]+[abfp][0-9]+|6000\.[0-9]+\.[0-9]+[abfp][0-9]+' "$f" | sort | uniq -c | sort -rn | head -n 3; }
done
echo
echo "## steam_appid / app manifests"
cat "$GAME_DIR/steam_appid.txt" 2>/dev/null || echo "(no steam_appid.txt)"
echo
echo "## BepInEx/LogOutput.log (first 80 lines)"
head -n 80 "$GAME_DIR/BepInEx/LogOutput.log" 2>/dev/null || echo "(no log)"
echo
echo "## BepInEx/LogOutput.log: errors and warnings (first 60)"
grep -nE '\[(Error|Fatal|Warning)' "$GAME_DIR/BepInEx/LogOutput.log" 2>/dev/null | head -n 60
echo
echo "## BepInEx/plugins"
ls -laR "$GAME_DIR/BepInEx/plugins" 2>/dev/null
} > "$OUT" 2>&1
echo "wrote $OUT"
