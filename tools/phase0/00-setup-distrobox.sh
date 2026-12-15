#!/usr/bin/env bash
# Run on the Bazzite HOST. Creates an Ubuntu 24.04 distrobox with the .NET 8 SDK,
# python3, curl and unzip. Nothing is installed on the host itself.
#
# Downloads: the ubuntu:24.04 container image (Docker Hub) and Ubuntu's own
# dotnet-sdk-8.0 / python3 / unzip / curl packages.
set -euo pipefail
BOX="${BOX:-stagetour-dev}"

if ! distrobox list | grep -q "\b$BOX\b"; then
  distrobox create --yes --name "$BOX" --image docker.io/library/ubuntu:24.04
fi
distrobox enter "$BOX" -- sudo apt-get update
distrobox enter "$BOX" -- sudo apt-get install -y dotnet-sdk-8.0 python3 curl unzip ca-certificates
distrobox enter "$BOX" -- dotnet --info | head -n 20
echo
echo "Done. Enter the box with:  distrobox enter $BOX"
echo "Your home folder (and the Steam library under it) is visible inside the box."
