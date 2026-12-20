#!/bin/sh
# Installs DutyDesk Warren for this account only, under ~/.local. No administrator needed.
#
#   ./install.sh              install, or replace an older version
#   ./install.sh --uninstall  remove it (settings and saved scans stay)
set -eu
cd "$(dirname "$0")"
data="${XDG_DATA_HOME:-$HOME/.local/share}"
app="$HOME/.local/lib/dutydesk-warren"
link="$HOME/.local/bin/dutydesk-warren"
entry="$data/applications/dutydesk-warren.desktop"
icon="$data/icons/hicolor/256x256/apps/dutydesk-warren.png"

if [ "${1:-}" = "--uninstall" ]; then
  rm -rf "$app"
  rm -f "$link" "$entry" "$icon"
  echo "DutyDesk Warren was removed."
  exit 0
fi

rm -rf "$app"
mkdir -p "$app" "$HOME/.local/bin" "$(dirname "$entry")" "$(dirname "$icon")"
cp -R app/. "$app/"
ln -sf "$app/Warren" "$link"
cp dutydesk-warren.png "$icon"
# The full path, since ~/.local/bin isn't in every desktop's PATH.
sed "s|^Exec=.*|Exec=\"$app/Warren\"|" dutydesk-warren.desktop > "$entry"
echo "DutyDesk Warren is installed. Open it from your apps, or run: $link"
