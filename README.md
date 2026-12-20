# DutyDesk Warren

A macOS app from [DutyDesk](https://dutydesk.pro/) that scans the whole startup disk, groups what it finds (developer caches, build output, app data, Docker, Xcode, downloads, media, other users…), labels each item **Safe**, **Review** or **Managed**, and moves what you select to the Trash.

![DutyDesk Warren showing developer caches: a map of the folders, a list with Safe labels, and suggestions of what can be removed](docs/screenshots/warren-en.png)

**[Download the latest version](https://github.com/stream3x/Warren/releases/latest/download/DutyDesk-Warren.zip)** (0.4.2, Apple silicon, macOS 15 or later; the first time, try to open it, then choose Open Anyway in System Settings › Privacy & Security) · [dutydesk.pro/warren](https://dutydesk.pro/warren) · [What's new](https://github.com/stream3x/Warren/releases)

**On Windows?** There's a Windows version in [`Windows/`](Windows/README.md): the same app for Windows 10 and 11, built with .NET.

**On Linux?** There's a Linux version in [`Linux/`](Linux/README.md): the same app for x64 and ARM, as a `.deb` or a `.tar.gz`.

<details>
<summary>In other languages</summary>

| Hebrew | Arabic |
| --- | --- |
| ![DutyDesk Warren in Hebrew](docs/screenshots/warren-he.png) | ![DutyDesk Warren in Arabic](docs/screenshots/warren-ar.png) |

| Russian | Ukrainian |
| --- | --- |
| ![DutyDesk Warren in Russian](docs/screenshots/warren-ru.png) | ![DutyDesk Warren in Ukrainian](docs/screenshots/warren-uk.png) |

</details>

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
./Scripts/make-app.sh       # creates "build/DutyDesk Warren.app"
```

**Keep permissions across rebuilds.** macOS ties Full Disk Access to the app's signature. An ad-hoc signature changes with every build, so macOS asks again each time. To sign with a stable identity, put it in `Scripts/signing.local` (git-ignored):

```bash
security find-identity -v -p codesigning     # list your identities
echo 'SIGN_IDENTITY="Apple Development: Your Name (TEAMID)"' > Scripts/signing.local
```

You can also set `SIGN_IDENTITY` in the environment. Without either, the script signs ad-hoc and prints a warning. Signed builds use the hardened runtime with `Scripts/Warren.entitlements`, which allows the Apple Events behind Move with Finder….

Copy `build/DutyDesk Warren.app` to `/Applications` on the other Mac, open it, and grant it Full Disk Access when the app asks. The ad-hoc signature works on your own Macs; Gatekeeper will warn on others (right-click › Open the first time). For wider distribution, sign with a Developer ID certificate and notarize, so it opens on any Mac without a warning:

```bash
./Scripts/release.sh        # creates build/DutyDesk-Warren.zip, signed, notarized and stapled
```

It needs a "Developer ID Application" certificate and notarization credentials saved with `xcrun notarytool store-credentials`; the top of `Scripts/release.sh` explains both.

## App icon

`Resources/AppIcon.icns` holds every macOS size (16–1024 px); `make-app.sh` copies it into the app. Sizes 16 and 32 use a simplified glyph. `Resources/AppIcon-1024.png` is the master for an Xcode asset catalog later.

## Languages

Warren follows the Mac's language: English, Russian, Ukrainian, Hebrew, German, French, Spanish, Italian, Portuguese (Brazil), Japanese, Korean, Chinese (Simplified) and Arabic. Hebrew and Arabic are laid out right to left. To try one without changing the Mac's settings:

```bash
open "build/DutyDesk Warren.app" --args -AppleLanguages "(he)"
```

Translations are in `Resources/Localization/<language>.lproj`: `Localizable.strings` for plain text, `Localizable.stringsdict` for sentences with a count ("1 item", "5 items"), since languages such as Russian have several plural forms. The keys are the English text in the code. `make-app.sh` copies them into the app.

After changing text in the code, list what each language is missing:

```bash
Scripts/localizations.py check
```

`Scripts/localizations.py import <dir>` writes the `.lproj` files from `<dir>/<language>.json` files (`{"strings": {...}, "plurals": {key: {"one": ..., "other": ...}}}`).

## How it works

| Part | File | Notes |
| --- | --- | --- |
| Scanner | `Scanning/Scanner.swift` | Walks `/System/Volumes/Data` (every user's home, /Applications, /Library, /private) with 4 parallel workers. Uses allocated size, counts hard links once, stays on one volume, folds files under 1 MB into one node per folder. |
| Classifier | `Scanning/Classifier.swift` | Rule tables mapping paths to a group and safety label. Add new tools here. |
| Volume totals | `Scanning/VolumeInfo.swift` | Total, used, free and purgeable from macOS; Full Disk Access check. |
| Treemap | `Treemap/TreemapLayout.swift`, `Views/TreemapView.swift` | Squarified layout, two levels, drawn in a `Canvas`. Click to zoom, ⌘-click to select. |
| App state | `AppModel.swift` | Scan lifecycle, sidebar lists, selection, Move to Trash. |

**Files that belong to the system.** Some installers leave files owned by root, such as rekordbox's drivers in `/Applications`. Your account can't move those, so Move to Trash leaves them in place and says so. **Move with Finder…** then asks Finder to move them: Finder asks for an administrator password, as it does when you drag such a file to the Trash. The first time, macOS also asks whether Warren may control Finder. Warren never asks for or sees the password.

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
