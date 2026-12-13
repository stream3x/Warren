#!/bin/bash
# Builds a notarized "DutyDesk Warren.app" and zips it for a GitHub release.
# Usage: ./Scripts/release.sh            -> build/DutyDesk-Warren.zip
#
# Needs, once per Mac:
#   1. A "Developer ID Application" certificate in the login keychain
#      (Xcode › Settings › Accounts › Manage Certificates › + › Developer ID Application).
#   2. Notarization credentials saved in the keychain:
#        xcrun notarytool store-credentials warren-notary --apple-id <your Apple ID> --team-id <TEAMID>
#      It asks for an app-specific password (appleid.apple.com › Sign-In and Security).
# Set them in Scripts/signing.local (git-ignored):
#   DEVELOPER_ID="Developer ID Application: Your Name (TEAMID)"
#   NOTARY_PROFILE="warren-notary"
set -euo pipefail
cd "$(dirname "$0")/.."

[[ -f Scripts/signing.local ]] && source Scripts/signing.local
: "${DEVELOPER_ID:?Set DEVELOPER_ID in Scripts/signing.local (see the top of this script)}"
NOTARY_PROFILE="${NOTARY_PROFILE:-warren-notary}"

./Scripts/make-app.sh
APP="build/DutyDesk Warren.app"
ZIP="build/DutyDesk-Warren.zip"

# Developer ID signature with the hardened runtime and a secure timestamp: both are
# required for notarization.
codesign --force --deep --options runtime --timestamp --entitlements Scripts/Warren.entitlements --sign "$DEVELOPER_ID" "$APP"
codesign --verify --deep --strict "$APP"

# Notarize: Apple checks the app and, if it passes, issues a ticket.
rm -f "$ZIP"
ditto -c -k --keepParent "$APP" "$ZIP"
xcrun notarytool submit "$ZIP" --keychain-profile "$NOTARY_PROFILE" --wait

# Staple the ticket to the app so it opens without a network check, then zip again.
xcrun stapler staple "$APP"
xcrun stapler validate "$APP"
spctl --assess --type execute --verbose=2 "$APP"
rm -f "$ZIP"
ditto -c -k --keepParent "$APP" "$ZIP"

shasum -a 256 "$ZIP"
echo "Notarized $ZIP"
