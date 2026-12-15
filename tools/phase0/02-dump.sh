#!/usr/bin/env bash
# Run INSIDE the distrobox. Reads the game folder, writes only to ./dump and ./recon-out.
set -uo pipefail
. "$(dirname "$0")/../config.sh"
need_game
mkdir -p "$DUMP_DIR" "$RECON_OUT"

echo "== 1. Metadata check =="
python3 -I "$TOOLS_DIR/phase0/check_metadata.py" "$METADATA" | tee "$RECON_OUT/metadata-check.txt"
rc=${PIPESTATUS[0]}
if [ "$rc" = 2 ]; then
  echo "Metadata looks encrypted or obfuscated. Stopping as PLAN.md Phase 0 step 1 says."
  exit 2
fi
META_VERSION=$(sed -n 's/^version: //p' "$RECON_OUT/metadata-check.txt")

echo "== 2. Cpp2IL (diffable-cs) =="
CPP2IL="$LOCAL_TOOLS/cpp2il/Cpp2IL"
[ -x "$CPP2IL" ] || die "Cpp2IL missing; run tools/phase0/01-get-tools.sh"
"$CPP2IL" --help > "$RECON_OUT/cpp2il-help.txt" 2>&1 || true
"$CPP2IL" --game-path "$GAME_DIR" --exe-name "$GAME_EXE_NAME" \
          --output-as diffable-cs --output-to "$DUMP_DIR/cpp2il-diffable" \
          2>&1 | tee "$RECON_OUT/cpp2il.log"
echo "Cpp2IL exit: ${PIPESTATUS[0]} (if it failed, see recon-out/cpp2il-help.txt for this version's flags)"

echo "== 3. Il2CppDumper (dump.cs, script.json) =="
DUMPER="$LOCAL_TOOLS/il2cppdumper/Il2CppDumper.dll"
if [ ! -f "$DUMPER" ]; then
  echo "skipped: Il2CppDumper not installed"
elif [ -n "$META_VERSION" ] && [ "$META_VERSION" -gt 29 ]; then
  echo "skipped: metadata v$META_VERSION is newer than Il2CppDumper supports (<= 29)." \
       "Cpp2IL output is the dump for this game." | tee "$RECON_OUT/il2cppdumper.log"
else
  # Don't wait for a key press at the end.
  python3 -I - "$LOCAL_TOOLS/il2cppdumper/config.json" <<'PY'
import json, sys
p = sys.argv[1]; c = json.load(open(p)); c["RequireAnyKey"] = False
json.dump(c, open(p, "w"), indent=2)
PY
  mkdir -p "$DUMP_DIR/il2cppdumper"
  DOTNET_ROLL_FORWARD=Major dotnet "$DUMPER" "$GAME_ASSEMBLY" "$METADATA" "$DUMP_DIR/il2cppdumper" \
    2>&1 | tee "$RECON_OUT/il2cppdumper.log"
  ls -la "$DUMP_DIR/il2cppdumper" | tee -a "$RECON_OUT/il2cppdumper.log"
fi

echo
du -sh "$DUMP_DIR"/* 2>/dev/null
exit 0
