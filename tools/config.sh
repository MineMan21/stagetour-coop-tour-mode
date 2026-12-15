#!/usr/bin/env bash
# Shared settings for tools/ scripts. Override any value in tools/local.env
# (gitignored) or in the environment.
TOOLS_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(cd "$TOOLS_DIR/.." && pwd)"
[ -f "$TOOLS_DIR/local.env" ] && . "$TOOLS_DIR/local.env"

: "${GAME_DIR:=$HOME/.local/share/Steam/steamapps/common/STAGE TOUR}"
: "${GAME_EXE_NAME:=StageTour}"                       # without .exe
: "${GAME_DATA_DIR:=$GAME_DIR/${GAME_EXE_NAME}_Data}"
: "${METADATA:=$GAME_DATA_DIR/il2cpp_data/Metadata/global-metadata.dat}"
: "${GAME_ASSEMBLY:=$GAME_DIR/GameAssembly.dll}"
: "${INTEROP_DIR:=$GAME_DIR/BepInEx/interop}"
: "${BEPINEX_CORE:=$GAME_DIR/BepInEx/core}"

# Tool installs live inside the repo (gitignored), never in the game folder.
: "${LOCAL_TOOLS:=$REPO_DIR/.tools}"
: "${DUMP_DIR:=$REPO_DIR/dump}"
: "${INTEROP_SRC:=$REPO_DIR/interop-src}"
: "${RECON_OUT:=$REPO_DIR/recon-out}"

export DOTNET_CLI_TELEMETRY_OPTOUT=1
# Let .NET 8 tools (ilspycmd 9.x) run on a newer runtime, e.g. a .NET 9 in ~/.dotnet.
export DOTNET_ROLL_FORWARD="${DOTNET_ROLL_FORWARD:-Major}"
export PATH="$HOME/.dotnet/tools:$PATH"

die() { echo "ERROR: $*" >&2; exit 1; }
need_game() {
  [ -f "$GAME_ASSEMBLY" ] || die "GameAssembly.dll not found at: $GAME_ASSEMBLY (set GAME_DIR in tools/local.env)"
  [ -f "$METADATA" ]      || die "global-metadata.dat not found at: $METADATA"
}
