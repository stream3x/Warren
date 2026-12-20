# DutyDesk Warren for Linux

The Linux version of Warren: it scans the system's disks, groups what it finds (developer caches, project build output, app caches, Docker, Podman and virtual machines, downloads, media, other users…), labels each item **Safe**, **Review** or **Managed**, and moves what you select to the Trash.

![DutyDesk Warren on Linux: a map of the folders, a list with safety labels, and suggestions of what can be removed](../docs/screenshots/warren-linux.png)

It has the same map, list, suggestions, saved scans, settings, themes and 13 languages as the Mac and Windows apps. For desktops on x64 and ARM with glibc 2.31 or later (Ubuntu 20.04, Debian 11, Fedora 32 and newer). On Wayland it runs through XWayland.

## Install

**[Download 0.4.1 for Linux](https://github.com/stream3x/Warren/releases/tag/linux-v0.4.1)** (pre-release: tested on Ubuntu 24.04, Debian 13 and Fedora in containers, not yet on a wide range of desktops)

On Debian, Ubuntu, Mint and others that use `.deb`:

```bash
sudo apt install ./dutydesk-warren_0.4.1_amd64.deb
```

Anywhere else, unpack the `.tar.gz` and install it for your account, no administrator needed (`--uninstall` removes it):

```bash
tar xzf DutyDesk-Warren-Linux-x64.tar.gz && ./dutydesk-warren/install.sh
```

.NET is included. The `.tar.gz` needs ICU and OpenSSL 1.1 or 3, which nearly every desktop already has.

## Build

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download) and Python 3. It builds on any OS.

```bash
dotnet test Linux/Warren.Core.Tests     # some tests need Linux and are skipped elsewhere
dotnet run --project Linux/Warren
Linux/Scripts/publish.sh                # Linux/publish/: .deb and .tar.gz for x64 and ARM
```

## How it differs from the Mac app

| Mac | Linux |
| --- | --- |
| Scans the Data volume | Scans `/` and the internal disks mounted under it, including a separate `/home` and Btrfs subvolumes. USB sticks, network shares, and anything in `/mnt`, `/media` or `/run` are left out, and so are Btrfs snapshots, which share their space with the original |
| Full Disk Access | **Include Protected Folders…** (File menu, the welcome screen, Folders blocked) asks for an administrator's password and starts a small helper that can only list folders. Warren's window never runs as root, and the helper quits with it |
| Move to Trash | The same Trash your file manager uses ([freedesktop.org specification](https://specifications.freedesktop.org/trash-spec/latest/)), as a rename on the same disk, so even a huge folder takes a moment and can be restored as usual |
| Move with Finder… (items owned by root) | **Make Them Yours…** for items in your own folders that another account owns, often root after a container made them: it shows the `sudo chown` command and runs it in a terminal if you agree. Then move them as usual |
| Xcode & simulators | SDKs & emulators (Android SDK and emulators) |
| — | Extra suggestions: the package manager's old downloads (apt, dnf, pacman, zypper) and a large system journal |
| ⌘ shortcuts | Ctrl shortcuts; Back and Forward are Alt+Left and Alt+Right |

`/usr`, `/opt`, Flatpaks and Snaps are **Managed**: remove them with your software app or package manager. Downloads, Videos, Music and Pictures are recognized in any language, from `~/.config/user-dirs.dirs`.

## Layout

| Part | File | Notes |
| --- | --- | --- |
| Shared code | `../Windows/Warren.Core` | `Warren.Core.csproj` compiles the Windows app's core as it is, and replaces only the files it excludes. **A change there changes both apps.** |
| Scanner | `Warren.Core/DirectoryLister.cs`, `Libc.cs` | `readdir` and `statx`: disk blocks, times and hard links without opening any file. |
| Disks | `Warren.Core/Mounts.cs` | Reads `/proc/self/mountinfo` to decide what's part of the scan. |
| Rules | `Warren.Core/Classifier.cs` | Folder rules for home and `/`. Add new tools here. |
| Protected folders | `Warren.Core/AdminLister.cs` | The helper started with `pkexec`, and what Warren says to it. |
| Trash | `Warren.Core/Trash.cs` | |
| Views | `Warren/MainWindow.cs`, `Warren/Views/` | [Avalonia](https://avaloniaui.net/), built in code. |
| Packages | `Packaging/`, `Scripts/package.py` | |

Saved scans are in `~/.local/share/DutyDesk/Warren/Scans`, settings in `~/.config/DutyDesk/Warren/settings.json`.

## Translations

The Linux app reads the Mac translations, then `Windows/Localization`, then `Linux/Localization` for text only it has. `aliases.json` there swaps a Windows sentence in the shared code for the Linux one ("Recycle Bin" for "Trash"). After changing text, list what each language is missing:

```bash
Linux/Scripts/localizations.py check
```

## Updates

The update check reads `https://dutydesk.pro/downloads/warren/latest-linux.json`, the same format as the Mac feed (`version`, `build`, `url`, `notes`). Until that file is on the website, the check finds nothing and stays quiet.
