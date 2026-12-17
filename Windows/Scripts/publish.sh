#!/bin/bash
# Builds DutyDesk Warren for Windows as one self-contained Warren.exe per processor, and zips each.
# Runs on macOS, Linux or Windows (Git Bash) with the .NET 10 SDK; nothing needs installing on the PC.
#
#   Windows/Scripts/publish.sh            → Windows/publish/DutyDesk-Warren-Windows-x64.zip and -arm64.zip
#
# The exe isn't signed. Windows SmartScreen warns the first time ("More info › Run anyway") until it is
# signed with a code-signing certificate (signtool sign /fd SHA256 /tr <timestamp-url> /td SHA256 Warren.exe).
set -euo pipefail
cd "$(dirname "$0")/.."

DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
OUT="publish"
rm -rf "$OUT"
mkdir -p "$OUT"

"$DOTNET" test Warren.Core.Tests --nologo -v quiet

for RID in win-x64 win-arm64; do
  echo "Building $RID…"
  "$DOTNET" publish Warren -c Release -r "$RID" --self-contained true --nologo -v quiet \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true \
    -p:DebugType=none \
    -o "$OUT/$RID"
  ARCH="${RID#win-}"
  ( cd "$OUT/$RID" && zip -q -9 "../DutyDesk-Warren-Windows-$ARCH.zip" Warren.exe )
  echo "  $OUT/DutyDesk-Warren-Windows-$ARCH.zip ($(du -h "$OUT/DutyDesk-Warren-Windows-$ARCH.zip" | cut -f1))"
done
