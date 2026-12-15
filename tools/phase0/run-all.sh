#!/usr/bin/env bash
# Run INSIDE the distrobox, from the repo root: tools/phase0/run-all.sh
# Assumes 00-setup-distrobox.sh (host) and 01-get-tools.sh (box) already ran.
set -euo pipefail
D="$(dirname "$0")"
"$D/04-scan-environment.sh"
"$D/02-dump.sh"
"$D/03-decompile-interop.sh"
"$D/05-extract-and-pack.sh"
