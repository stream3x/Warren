#!/bin/bash
# Builds Warren.app so it can be granted Full Disk Access and copied to other Macs.
# Usage: ./Scripts/make-app.sh
set -euo pipefail
cd "$(dirname "$0")/.."

swift build -c release
BIN_DIR="$(swift build -c release --show-bin-path)"
APP="build/Warren.app"

rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN_DIR/Warren" "$APP/Contents/MacOS/Warren"
cp Resources/AppIcon.icns "$APP/Contents/Resources/AppIcon.icns"

cat > "$APP/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key><string>Warren</string>
    <key>CFBundleDisplayName</key><string>Warren</string>
    <key>CFBundleIdentifier</key><string>com.example.warren</string>
    <key>CFBundleExecutable</key><string>Warren</string>
    <key>CFBundleIconFile</key><string>AppIcon</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>0.1.0</string>
    <key>CFBundleVersion</key><string>1</string>
    <key>LSMinimumSystemVersion</key><string>15.0</string>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST

# Ad-hoc signature: fine for your own Macs. To share with others, sign with a
# Developer ID and notarize (see README).
codesign --force --sign - "$APP"
echo "Built $APP"
