# DutyDesk Warren for Windows

The Windows version of Warren: it scans the system drive (usually `C:\`), groups what it finds (developer caches, project build output, app caches, Docker and WSL, Android SDKs and emulators, downloads, media, other users…), labels each item **Safe**, **Review** or **Managed**, and moves what you select to the Recycle Bin.

It does what the Mac app does, in the Windows way: the same map, list, suggestions, saved scans, settings, themes and 13 languages. Windows 10 and 11, x64 and ARM.

## Build

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on Windows, macOS or Linux; it runs only on Windows.

```bash
dotnet test Windows/Warren.Core.Tests     # the scanner, rules, model and translations
dotnet run --project Windows/Warren       # on Windows: build and open the app
Windows/Scripts/publish.sh                # Windows/publish/DutyDesk-Warren-Windows-x64.zip and -arm64.zip
```

`publish.sh` makes one self-contained `Warren.exe` per processor: nothing to install, copy it anywhere and open it. It isn't signed yet, so SmartScreen warns the first time (More info › Run anyway). Sign it with a code-signing certificate to remove the warning:

```bash
signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 Warren.exe
```

## How it differs from the Mac app

| Mac | Windows |
| --- | --- |
| Scans the Data volume | Scans the drive Windows runs from |
| Full Disk Access | Running as administrator: **Restart as Administrator** (File menu, the welcome screen, Folders blocked) lets the scan read other accounts and protected system folders |
| Move to Trash | Move to Recycle Bin, as a rename into the Recycle Bin on the same drive, so even a huge folder takes a moment and can be restored as usual. When that can't be done (an item bigger than the room left in the Recycle Bin, since Windows makes room by deleting the oldest items for good; a drive whose Recycle Bin Windows hasn't made yet; a network or removable drive; an item in use; OneDrive and other synced folders), Warren asks Windows to recycle it, which is slower; Windows then asks before anything too large for the Recycle Bin would be deleted for good |
| Move with Finder… (items owned by root) | Move as Administrator…: a copy of Warren runs as administrator to move them, after Windows' own permission prompt |
| Xcode & simulators | SDKs & emulators (Android SDK, emulators, Windows Kits) |
| Docker and VMs | Docker Desktop, WSL distributions, Hyper-V and VirtualBox |
| Run in Terminal | Run in PowerShell (and Run as Administrator for `powercfg /hibernate off`) |
| — | Extra suggestions: Windows update leftovers, the hibernation file |
| ⌘ shortcuts | Ctrl shortcuts; Back and Forward are Alt+Left and Alt+Right |

Program Files and per-user apps are **Managed** on Windows: removing their folders breaks their uninstallers, so Warren points to Settings › Apps instead.

## Layout

`Warren.Core` is shared: the [Linux app](../Linux/README.md) compiles most of it too, so run both test projects after changing it.

| Part | File | Notes |
| --- | --- | --- |
| Scanner | `Warren.Core/Scanning/Scanner.cs`, `DirectoryLister.cs` | Reads each folder in one call with `GetFileInformationByHandleEx(FileIdBothDirectoryInfo)`: allocation sizes, times and file ids without opening files. Counts hard links once (WinSxS), never follows junctions or symbolic links, folds files under 1 MB into one node per folder. 4 parallel workers. |
| Rules | `Warren.Core/Scanning/Classifier.cs` | Folder rules for the user folder, the drive and AppData cache folders. Add new tools here. |
| App state | `Warren.Core/AppModel.cs` | Scan lifecycle, sidebar lists, selection, Move to Recycle Bin, saved scans. Plain .NET, so it's tested on any OS. |
| Windows | `Warren/WindowsPlatform.cs` | Recycle Bin, File Explorer, administrator, PowerShell. |
| Recycle Bin records | `Warren.Core/Model/RecycleBinRecord.cs` | The `$I` record Windows keeps for each recycled item (version 2, Windows 10 and 11), written by Warren for its fast move. |
| Views | `Warren/MainWindow.cs`, `Warren/Views/` | WPF, built in code, with Windows' Fluent controls in Warren's colors. |

Saved scans are in `%LOCALAPPDATA%\DutyDesk\Warren\Scans`, settings in `%APPDATA%\DutyDesk\Warren\settings.json`.

## Translations

The Windows app reads the Mac translations in `Resources/Localization` as they are. Text only the Windows app has (the Recycle Bin, administrator, PowerShell…) is in `Windows/Localization/<language>.json`, which wins over the Mac file. After changing text in the code, list what each language is missing:

```bash
Windows/Scripts/localizations.py check
```

## Updates

The update check reads `https://dutydesk.pro/downloads/warren/latest-windows.json`, the same format as the Mac feed (`version`, `build`, `url`, `notes`). Until that file is on the website, the check finds nothing and stays quiet.
