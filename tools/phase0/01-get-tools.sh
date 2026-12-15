#!/usr/bin/env bash
# Run INSIDE the distrobox. Downloads the Phase 0 tools into ./.tools (gitignored).
#
#   Cpp2IL       - official GitHub release, SamboyCoding/Cpp2IL (Linux build)
#   Il2CppDumper - official GitHub release, Perfare/Il2CppDumper (net6 build)
#                  Only useful if the metadata version is <= 29 (see 02-dump.sh).
#   ilspycmd     - official icsharpcode package. NOTE: ilspycmd is published on
#                  NuGet as a dotnet tool, not as a GitHub release asset. Skip it
#                  with SKIP_ILSPYCMD=1 if you don't approve that source.
set -euo pipefail
. "$(dirname "$0")/../config.sh"
mkdir -p "$LOCAL_TOOLS"

gh_asset_url() {  # repo, asset-name regex, [tag]
  local repo="$1" pat="$2" tag="${3:-}" api
  if [ -n "$tag" ]; then api="https://api.github.com/repos/$repo/releases/tags/$tag"
  else api="https://api.github.com/repos/$repo/releases?per_page=10"; fi
  curl -fsSL "$api" | python3 -I -c '
import json, re, sys
data = json.load(sys.stdin)
rels = data if isinstance(data, list) else [data]
pat = re.compile(sys.argv[1])
for r in rels:                      # newest first, pre-releases included
    for a in r.get("assets", []):
        if pat.search(a["name"]):
            print(r["tag_name"], a["browser_download_url"]); sys.exit(0)
sys.exit("no matching asset")' "$pat"
}

# --- Cpp2IL ---
if [ ! -x "$LOCAL_TOOLS/cpp2il/Cpp2IL" ]; then
  read -r tag url < <(gh_asset_url SamboyCoding/Cpp2IL '^Cpp2IL-.*-Linux$' "${CPP2IL_TAG:-}")
  echo "Cpp2IL $tag <- $url"
  mkdir -p "$LOCAL_TOOLS/cpp2il"
  curl -fL -o "$LOCAL_TOOLS/cpp2il/Cpp2IL" "$url"
  chmod +x "$LOCAL_TOOLS/cpp2il/Cpp2IL"
  echo "$tag" > "$LOCAL_TOOLS/cpp2il/VERSION"
fi

# --- Il2CppDumper (optional) ---
if [ "${SKIP_IL2CPPDUMPER:-0}" != 1 ] && [ ! -f "$LOCAL_TOOLS/il2cppdumper/Il2CppDumper.dll" ]; then
  read -r tag url < <(gh_asset_url Perfare/Il2CppDumper 'net6.*\.zip$')
  echo "Il2CppDumper $tag <- $url"
  mkdir -p "$LOCAL_TOOLS/il2cppdumper"
  curl -fL -o "$LOCAL_TOOLS/il2cppdumper.zip" "$url"
  unzip -oq "$LOCAL_TOOLS/il2cppdumper.zip" -d "$LOCAL_TOOLS/il2cppdumper"
  rm "$LOCAL_TOOLS/il2cppdumper.zip"
  echo "$tag" > "$LOCAL_TOOLS/il2cppdumper/VERSION"
fi

# --- ilspycmd (NuGet) ---
if [ "${SKIP_ILSPYCMD:-0}" != 1 ] && ! command -v ilspycmd >/dev/null; then
  # Newest ilspycmd needs a newer SDK than .NET 8; pin a 9.x release.
  dotnet tool install --global ilspycmd --version "${ILSPYCMD_VERSION:-9.1.0.7988}"
fi

echo
echo "Installed:"
ls -1 "$LOCAL_TOOLS"
command -v ilspycmd && ilspycmd --version || true
