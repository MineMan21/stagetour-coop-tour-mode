#!/usr/bin/env bash
# Run INSIDE the distrobox after 02 to 04. Builds the signatures-only index and
# packs recon-out/ into recon-out.tar.gz for you to send back. No method bodies
# and no game binaries go into the archive.
set -euo pipefail
. "$(dirname "$0")/../config.sh"
[ -d "$INTEROP_SRC" ] || die "interop-src missing; run 03-decompile-interop.sh first"
python3 -I "$TOOLS_DIR/phase0/extract_candidates.py" "$INTEROP_SRC" "$RECON_OUT" | tee "$RECON_OUT/extract-summary.txt"
cp "$TOOLS_DIR/../.tools/cpp2il/VERSION" "$RECON_OUT/cpp2il-version.txt" 2>/dev/null || true
tar -C "$REPO_DIR" -czf "$REPO_DIR/recon-out.tar.gz" recon-out
size=$(du -m "$REPO_DIR/recon-out.tar.gz" | cut -f1)
echo
echo "Packed: $REPO_DIR/recon-out.tar.gz (${size} MB)"
[ "$size" -gt 25 ] && echo "That's large. Send recon-out/candidates/ and the .txt files first; types.tsv can follow."
exit 0
