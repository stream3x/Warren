# Warren

A macOS app that scans the whole startup disk, groups what it finds (developer caches, build output, app data, Docker, Xcode, downloads, media, other users…), labels each item **Safe**, **Review** or **Managed**, and moves what you select to the Trash.

## Run it

Requires macOS 15+ and Xcode 16+ (Swift 6 toolchain).

```bash
open Package.swift          # opens in Xcode; press Run
# or
swift run Warren
```

When run from Xcode or `swift run`, the app inherits Xcode's or Terminal's permissions. Give **that** app Full Disk Access (System Settings › Privacy & Security › Full Disk Access) to see protected folders.

## Build an app to copy to other Macs

```bash
./Scripts/make-app.sh       # creates build/Warren.app
```

**Keep permissions across rebuilds.** macOS ties Full Disk Access to the app's signature. An ad-hoc signature changes with every build, so macOS asks again each time. To sign with a stable identity, put it in `Scripts/signing.local` (git-ignored):

```bash
security find-identity -v -p codesigning     # list your identities
echo 'SIGN_IDENTITY="Apple Development: Your Name (TEAMID)"' > Scripts/signing.local
```

You can also set `SIGN_IDENTITY` in the environment. Without either, the script signs ad-hoc and prints a warning.

Copy `build/Warren.app` to `/Applications` on the other Mac, open it, and grant it Full Disk Access when the app asks. The ad-hoc signature works on your own Macs; Gatekeeper will warn on others (right-click › Open the first time). For wider distribution, sign with a Developer ID certificate and notarize:

```bash
codesign --force --options runtime --sign "Developer ID Application: YOUR NAME" build/Warren.app
ditto -c -k --keepParent build/Warren.app Warren.zip
xcrun notarytool submit Warren.zip --keychain-profile "notary" --wait
xcrun stapler staple build/Warren.app
```

## App icon

`Resources/AppIcon.icns` holds every macOS size (16–1024 px); `make-app.sh` copies it into the app. Sizes 16 and 32 use a simplified glyph. `Resources/AppIcon-1024.png` is the master for an Xcode asset catalog later.

## How it works

| Part | File | Notes |
| --- | --- | --- |
| Scanner | `Scanning/Scanner.swift` | Walks `/System/Volumes/Data` (every user's home, /Applications, /Library, /private) with 4 parallel workers. Uses allocated size, counts hard links once, stays on one volume, folds files under 1 MB into one node per folder. |
| Classifier | `Scanning/Classifier.swift` | Rule tables mapping paths to a group and safety label. Add new tools here. |
| Volume totals | `Scanning/VolumeInfo.swift` | Total, used, free and purgeable from macOS; Full Disk Access check. |
| Treemap | `Treemap/TreemapLayout.swift`, `Views/TreemapView.swift` | Squarified layout, two levels, drawn in a `Canvas`. Click to zoom, ⌘-click to select. |
| App state | `AppModel.swift` | Scan lifecycle, sidebar lists, selection, Move to Trash. |

Space the scan can't see (the sealed system volume, local snapshots, folders macOS blocks) shows in the sidebar as "not visible to scan", computed as used space minus scanned total, so the numbers always add up.

## Not built yet

- **Privileged helper** (spec phase MVP): reading other users' home folders and some system folders needs a root helper registered with `SMAppService.daemon`. That requires an Xcode app project (not a Swift package) with a launchd plist and a second target. Until then, other accounts show as blocked folders.
- Faster scanning with `getattrlistbulk` and APFS clone de-duplication.
- Saved index for quick rescans.
- Docker and Xcode actions that run their own cleanup commands.
- Scheduled scans and a menu bar item.

## Tests

```bash
swift test
```
