#!/usr/bin/env bash
# Build the plugin (Release). Run where the .NET SDK is installed (the distrobox).
# References come from the game folder, so GAME_DIR must point at the install.
set -euo pipefail
. "$(dirname "$0")/config.sh"
[ -f "$GAME_DIR/BepInEx/core/BepInEx.Unity.IL2CPP.dll" ] || die "BepInEx not found under GAME_DIR=$GAME_DIR"
dotnet build "$REPO_DIR/src/StageTourCoop/StageTourCoop.csproj" -c Release -p:GameDir="$GAME_DIR" "$@"
OUT="$REPO_DIR/src/StageTourCoop/bin/Release/StageTourCoop.dll"
[ -f "$OUT" ] && echo "Built: $OUT"
