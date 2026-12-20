#!/bin/bash
# Builds DutyDesk Warren for Linux: a .deb (Debian, Ubuntu, Mint…) and a .tar.gz with an installer
# (everything else), for x64 and ARM. Runs on Linux, macOS or Windows (Git Bash) with the .NET 10 SDK
# and Python 3; nothing needs .NET on the computer it's installed on.
#
#   Linux/Scripts/publish.sh      → Linux/publish/
set -euo pipefail
cd "$(dirname "$0")/.."

DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
VERSION="$(sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p' Warren/Warren.csproj)"
OUT="publish"
rm -rf "$OUT"
mkdir -p "$OUT"

Scripts/localizations.py check
"$DOTNET" test Warren.Core.Tests --nologo -v quiet

for ARCH in x64 arm64; do
  echo "Building linux-$ARCH…"
  "$DOTNET" publish Warren -c Release -r "linux-$ARCH" --self-contained true --nologo -v quiet \
    -p:DebugType=none -o "$OUT/linux-$ARCH"
  python3 Scripts/package.py "$OUT/linux-$ARCH" "$ARCH" "$VERSION" "$OUT"
done
