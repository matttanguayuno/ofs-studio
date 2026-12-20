#!/usr/bin/env bash
# Prepares Warp's Linux runner (the warpdotdev/dev-base image) to build, run and check OFS Studio.
# factory/runners/linux.yaml runs this. It follows the Uno Lab runner, which works on Warp.
set -euo pipefail
export DEBIAN_FRONTEND=noninteractive
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"

# Warp runs setup as a regular user, so system packages are installed through sudo.
SUDO=""; [ "$(id -u)" = 0 ] || SUDO="sudo -E"

# Libraries Uno's desktop version needs on Linux, a virtual screen, and the tools the scripts below use.
$SUDO apt-get update -qq
$SUDO apt-get install -y -qq --no-install-recommends \
  ca-certificates curl xvfb xauth x11-utils \
  libgl1 libgl1-mesa-dri libegl1 libfontconfig1 libfreetype6 fonts-dejavu-core \
  libx11-6 libxext6 libxrandr2 libxi6 libxcursor1 dbus dbus-x11 \
  python3 procps libstdc++6 zlib1g \
  "$(apt-cache pkgnames libicu | grep -E '^libicu[0-9]+(t64)?$' | sort -V | tail -n 1)"  # .NET needs ICU; its package name changes per release

# The .NET 10 SDK (global.json pins the 10.0 line).
if ! command -v dotnet >/dev/null || ! dotnet --list-sdks | grep -q '^10\.'; then
  if apt-cache show dotnet-sdk-10.0 >/dev/null 2>&1; then
    $SUDO apt-get install -y -qq dotnet-sdk-10.0
  else
    curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
    $SUDO bash /tmp/dotnet-install.sh --channel 10.0 --install-dir /usr/share/dotnet
    $SUDO ln -sf /usr/share/dotnet/dotnet /usr/local/bin/dotnet
  fi
fi

# Uno's DevServer, which runs the app and the App MCP. The version Uno Lab uses with Uno.Sdk 7.0.22.
# It goes in a folder that is not on the PATH: the workers reach it only through the wrapper below,
# which adds the license and a screen.
TOOLS="$HOME/.local/share/uno-devserver"
dotnet tool update --tool-path "$TOOLS" uno.devserver --version 7.0.65
$SUDO install -m 755 "$HERE/uno-devserver" /usr/local/bin/uno-devserver
$SUDO sed -i "s|@REAL@|$TOOLS/uno-devserver|" /usr/local/bin/uno-devserver
# Copied rather than linked, so a branch checkout cannot change them mid-run.
$SUDO install -m 755 "$HERE/uno-app-mcp" /usr/local/bin/uno-app-mcp
$SUDO install -m 755 "$HERE/mcp-whole-numbers.py" /usr/local/bin/mcp-whole-numbers.py

# Needed for the net10.0-browserwasm target.
dotnet workload install wasm-tools || $SUDO dotnet workload install wasm-tools
# Download packages now, so the workers do not wait for them.
dotnet restore "$REPO/OfsStudio.sln"
dotnet --version
