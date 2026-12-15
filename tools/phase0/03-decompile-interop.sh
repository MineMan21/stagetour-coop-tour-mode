#!/usr/bin/env bash
# Run INSIDE the distrobox. Decompiles the BepInEx interop assemblies into ./interop-src.
# Unity, System and other framework assemblies are skipped; everything else is
# decompiled (Assembly-CSharp plus any game or third-party assemblies).
set -uo pipefail
. "$(dirname "$0")/../config.sh"
[ -d "$INTEROP_DIR" ] || die "interop folder not found: $INTEROP_DIR"
command -v ilspycmd >/dev/null || die "ilspycmd missing; run tools/phase0/01-get-tools.sh"
mkdir -p "$INTEROP_SRC" "$RECON_OUT"

SKIP='^(Unity|UnityEngine|System|Mono|mscorlib|netstandard|Microsoft|Il2Cpp|__Generated|Sentry|io\.sentry|Boxophobic|AmazingAssets|AllIn1|ColorStudio|DistantLands|MagicaCloth|MeshCombine|OmniShade|ScreenSpaceReflections|EliteSDF|BlobShadow|com\.|EZhex|Voxler|MeshExtension|material-timeline|BouncyCastle|ZLogger|ZString|Utf8String|PrimeTween)'
ls -1 "$INTEROP_DIR" > "$RECON_OUT/interop-assemblies.txt"
: > "$RECON_OUT/ilspycmd.log"
for dll in "$INTEROP_DIR"/*.dll; do
  name="$(basename "$dll" .dll)"
  if [[ "$name" =~ $SKIP ]] && [ "$name" != "Assembly-CSharp" ]; then continue; fi
  echo "decompiling $name"
  ilspycmd -p -o "$INTEROP_SRC/$name" -r "$INTEROP_DIR" -r "$BEPINEX_CORE" "$dll" \
    >> "$RECON_OUT/ilspycmd.log" 2>&1 || echo "  FAILED: $name (see recon-out/ilspycmd.log)"
done
du -sh "$INTEROP_SRC"/* 2>/dev/null | sort -h | tail -n 30
exit 0
