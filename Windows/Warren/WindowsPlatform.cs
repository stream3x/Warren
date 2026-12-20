using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;

namespace Warren.App;

/// <summary>Warren's link to Windows: the Recycle Bin, File Explorer, running as administrator.</summary>
public sealed class WindowsPlatform : PortablePlatform
{
    public override bool IsElevated
    {
        get
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch (Exception) { return false; }
        }
    }

    // MARK: - Recycle Bin

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);

    const uint FO_DELETE = 3;
    const ushort FOF_SILENT = 0x0004, FOF_NOCONFIRMATION = 0x0010, FOF_ALLOWUNDO = 0x0040,
                 FOF_NOERRORUI = 0x0400, FOF_WANTNUKEWARNING = 0x4000;
    const int ERROR_ACCESS_DENIED = 5, DE_ACCESSDENIEDSRC = 0x78, ERROR_SHARING_VIOLATION = 32;

    /// <summary>Warren's window, so a dialog Windows shows while moving (an item too large for the Recycle Bin) belongs to it and blocks it.</summary>
    public Func<IntPtr>? OwnerWindow { get; set; }

    /// <summary>
    /// The shell's way, used when the fast way can't be: FOF_ALLOWUNDO makes it recoverable, and
    /// FOF_WANTNUKEWARNING makes Windows ask before anything would be deleted for good (an item too
    /// large for the Recycle Bin), so Warren never deletes permanently without the person agreeing
    /// in Windows' own dialog. Slow for big folders: Windows reads every file inside first.
    /// </summary>
    public static int RecycleCode(string path, IntPtr owner = default)
    {
        var op = new SHFILEOPSTRUCT
        {
            hwnd = owner,
            wFunc = FO_DELETE,
            pFrom = path + "\0\0",
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT | FOF_WANTNUKEWARNING,
        };
        int result = SHFileOperationW(ref op);
        if (result == 0 && op.fAnyOperationsAborted != 0) return -1;
        return result;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool MoveFileExW(string existing, string target, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern void SHChangeNotify(int eventId, uint flags, string? item1, IntPtr item2);

    [DllImport("shell32.dll")]
    static extern int SHUpdateRecycleBinIcon();

    const int SHCNE_DELETE = 0x4, SHCNE_RMDIR = 0x10, SHCNE_UPDATEDIR = 0x1000;
    const uint SHCNF_PATHW = 0x5;

    /// <summary>
    /// The fast way: writes the item's <c>$I</c> record into the Recycle Bin on its drive, then renames
    /// the item to its <c>$R</c> name next to it, the pair Windows itself makes (see
    /// <see cref="RecycleBinRecord"/>). A rename takes a moment however big the folder, nothing
    /// is deleted, and the item can be restored from the Recycle Bin as usual. False, with nothing
    /// changed, whenever it can't: no Recycle Bin folder on that drive yet (Windows makes it the first
    /// time something there is recycled), a network or removable drive, or the rename failed.
    /// </summary>
    public static bool TryFastRecycle(string path, long size)
    {
        try
        {
            string? sid;
            using (var identity = WindowsIdentity.GetCurrent()) sid = identity.User?.Value;
            if (sid is null) return false;
            var bin = RecycleBinRecord.BinFolder(path, sid);
            if (bin is null || !Directory.Exists(bin)) return false;
            if (new DriveInfo(path[..1]).DriveType != DriveType.Fixed) return false;
            if (!FitsInRecycleBin(path[..3], size)) return false;

            var attributes = File.GetAttributes(Win32DirectoryLister.LongPath(path));
            if (IsCloudSynced(path, attributes)) return false;
            bool isFolder = attributes.HasFlag(FileAttributes.Directory);
            var extension = RecycleBinRecord.Extension(path);

            for (int attempt = 0; attempt < 10; attempt++)
            {
                var stem = RecycleBinRecord.Stem(Random.Shared);
                var info = Path.Combine(bin, "$I" + stem + extension);
                var target = Path.Combine(bin, "$R" + stem + extension);
                if (File.Exists(info) || File.Exists(target) || Directory.Exists(target)) continue;

                FileStream stream;
                try { stream = new FileStream(info, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
                catch (IOException e) when (e.HResult is unchecked((int)0x80070050) or unchecked((int)0x800700B7)) { continue; } // the name is taken
                try
                {
                    using (stream) stream.Write(RecycleBinRecord.Info(path, size, DateTime.UtcNow));
                }
                catch (Exception)
                {
                    // Disk full or similar: never leave half a record behind.
                    try { File.Delete(info); } catch (Exception) { }
                    return false;
                }

                // No MOVEFILE_COPY_ALLOWED: on another volume (a folder mounted inside this drive) the
                // rename fails rather than turning into a slow copy and delete.
                if (MoveFileExW(Win32DirectoryLister.LongPath(path), Win32DirectoryLister.LongPath(target), 0))
                {
                    SHChangeNotify(isFolder ? SHCNE_RMDIR : SHCNE_DELETE, SHCNF_PATHW, path, IntPtr.Zero);
                    SHChangeNotify(SHCNE_UPDATEDIR, SHCNF_PATHW, bin, IntPtr.Zero);
                    try { SHUpdateRecycleBinIcon(); } catch (Exception) { }
                    return true;
                }
                // In use, not allowed, or anything else: take the record back and leave it to the shell.
                try { File.Delete(info); } catch (Exception) { }
                return false;
            }
            return false;
        }
        catch (Exception) { return false; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool GetVolumeNameForVolumeMountPointW(string mountPoint, System.Text.StringBuilder name, uint length);

    [StructLayout(LayoutKind.Sequential)]
    struct SHQUERYRBINFO
    {
        public uint cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHQueryRecycleBinW(string root, ref SHQUERYRBINFO info);

    /// <summary>
    /// Whether <paramref name="size"/> more still fits in the drive's Recycle Bin, as large as the
    /// person set it (Recycle Bin › Properties). Windows makes room in a full Recycle Bin by deleting
    /// the oldest items for good, so anything that doesn't fit goes the shell's way, where Windows
    /// asks first. False when the Recycle Bin's contents can't be read.
    /// </summary>
    static bool FitsInRecycleBin(string root, long size)
    {
        var volume = new System.Text.StringBuilder(64);
        if (!GetVolumeNameForVolumeMountPointW(root, volume, (uint)volume.Capacity)) return false;
        var name = volume.ToString();
        int open = name.IndexOf('{'), close = name.IndexOf('}');
        if (open < 0 || close < open) return false;
        var guid = name[open..(close + 1)];

        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + guid);
        long max;
        if (key?.GetValue("MaxCapacity") is int maxMegabytes && maxMegabytes > 0)
            max = (long)maxMegabytes * 1024 * 1024;
        else
        {
            // Not set for this drive: Windows' default is a share of the drive. 5% is at or below it,
            // so this never lets in more than Windows would keep.
            try { max = new DriveInfo(root).TotalSize / 20; } catch (Exception) { return false; }
        }

        var info = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO>() };
        if (SHQueryRecycleBinW(root, ref info) != 0) return false;
        return info.i64Size + Math.Max(0, size) <= max;
    }

    const FileAttributes RecallOnOpen = (FileAttributes)0x40000, RecallOnDataAccess = (FileAttributes)0x400000;

    /// <summary>
    /// Items a cloud client (OneDrive, Dropbox…) keeps in sync, or links of any kind: moving them out
    /// of their folder by a rename could make the client download or delete them in the cloud in ways
    /// recycling them through the shell doesn't, so they go the shell's way.
    /// </summary>
    static bool IsCloudSynced(string path, FileAttributes attributes)
    {
        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0)
            return true;
        foreach (var name in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
        {
            var root = Environment.GetEnvironmentVariable(name)?.TrimEnd('\\');
            // The sync folder itself, anything in it, or a folder that holds it.
            if (!string.IsNullOrEmpty(root) && (path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) ||
                root.StartsWith(path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return path.Split('\\').Any(part => part.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase) ||
                                            part.Equals("Dropbox", StringComparison.OrdinalIgnoreCase) ||
                                            part.Equals("Google Drive", StringComparison.OrdinalIgnoreCase) ||
                                            part.Equals("iCloudDrive", StringComparison.OrdinalIgnoreCase));
    }

    public override RecycleOutcome Recycle(string path, long size)
    {
        if (TryFastRecycle(path, size)) return RecycleOutcome.Moved;
        int code = RecycleCode(path, OwnerWindow?.Invoke() ?? IntPtr.Zero);
        if (code == 0) return RecycleOutcome.Moved;
        if (code is ERROR_ACCESS_DENIED or DE_ACCESSDENIEDSRC && !IsElevated) return RecycleOutcome.NeedsAdministrator;
        // Whatever part was moved before the failure is gone from its folder; the caller rescans.
        return RecycleOutcome.Failed;
    }

    /// <summary>
    /// Starts a copy of Warren as administrator that moves the listed items to the Recycle Bin and
    /// quits. Windows shows its own prompt (UAC) first; saying no leaves everything where it is.
    /// </summary>
    public override void RecycleAsAdministrator(IReadOnlyList<(string Path, long Size)> items)
    {
        var list = Path.Combine(Path.GetTempPath(), $"Warren-recycle-{Guid.NewGuid():N}.txt");
        // One item a line, its size, a tab, then its path: a Windows path can't hold a tab.
        File.WriteAllLines(list, items.Select(i => $"{i.Size}\t{i.Path}"));
        try
        {
            var info = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                ArgumentList = { "--recycle", list },
            };
            using var process = Process.Start(info);
            process?.WaitForExit();
        }
        catch (System.ComponentModel.Win32Exception) { /* the person said no */ }
        finally
        {
            try { File.Delete(list); } catch (Exception) { }
        }
    }

    /// <summary>The administrator copy's whole job: recycle each listed path. Paths come from a file Warren wrote, never from the command line.</summary>
    public static int RunRecycleHelper(string listFile)
    {
        int failures = 0;
        foreach (var line in File.ReadAllLines(listFile))
        {
            var tab = line.IndexOf('\t');
            if (tab < 0 || !long.TryParse(line[..tab], out var size)) continue;
            var path = line[(tab + 1)..];
            if (path.Length == 0) continue;
            if (TryFastRecycle(path, size)) continue;
            if (RecycleCode(path) != 0) failures++;
        }
        return failures == 0 ? 0 : 1;
    }

    // MARK: - File Explorer

    public override void Reveal(string path)
    {
        try
        {
            if (Directory.Exists(path) && !File.Exists(path) && path.Length <= 3)
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception) { }
    }

    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception) { }
    }

    public static void CopyText(string text)
    {
        try { Clipboard.SetText(text); } catch (Exception) { /* the clipboard is busy; nothing to do */ }
    }

    // MARK: - Administrator

    /// <summary>Starts Warren again as administrator and closes this copy. False when the person said no.</summary>
    public static bool RestartAsAdministrator()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>Starts Warren again (after a language change) and closes this copy.</summary>
    public static void Relaunch()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true });
            Application.Current.Shutdown();
        }
        catch (Exception) { }
    }

    /// <summary>
    /// Opens a PowerShell window that runs <paramref name="command"/>, as administrator if asked.
    /// The task ends when the command does, or when its window is closed.
    /// </summary>
    public static Task RunInPowerShell(string command, bool asAdministrator)
    {
        var marker = CommandMarker.Create();
        var script = TerminalCommand.WriteScript(command, marker);
        var info = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = true,
            ArgumentList = { "-NoProfile", "-NoExit", "-ExecutionPolicy", "Bypass", "-File", script },
        };
        if (asAdministrator) info.Verb = "runas";
        Process? window;
        try { window = Process.Start(info); }
        catch (Exception) { CommandMarker.Delete(marker); throw; }
        return CommandMarker.WaitAsync(marker, () =>
        {
            // Windows may not let us ask about a window that runs as administrator.
            try { return window?.HasExited == true; } catch (Exception) { return false; }
        });
    }
}
