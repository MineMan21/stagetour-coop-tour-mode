#!/usr/bin/env bash
# Copy the built plugin into the game's BepInEx/plugins/StageTourCoop/ folder.
# This is the only write the project makes to the game folder (PLAN.md ground rule 1).
set -euo pipefail
. "$(dirname "$0")/config.sh"
SRC="$REPO_DIR/src/StageTourCoop/bin/Release/StageTourCoop.dll"
[ -f "$SRC" ] || die "Not built yet: run tools/build.sh"
DEST="$GAME_DIR/BepInEx/plugins/StageTourCoop"
mkdir -p "$DEST"
cp -v "$SRC" "$DEST/"
