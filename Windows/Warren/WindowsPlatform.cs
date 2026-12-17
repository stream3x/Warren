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

    /// <summary>
    /// Moves one item to the Recycle Bin. FOF_ALLOWUNDO makes it recoverable; FOF_WANTNUKEWARNING
    /// makes Windows ask before anything would be deleted for good (an item too large for the Recycle
    /// Bin), so Warren never deletes permanently without the person agreeing in Windows' own dialog.
    /// </summary>
    /// <summary>Warren's window, so a dialog Windows shows while moving (an item too large for the Recycle Bin) belongs to it and blocks it.</summary>
    public Func<IntPtr>? OwnerWindow { get; set; }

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

    public override RecycleOutcome Recycle(string path)
    {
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
    public override void RecycleAsAdministrator(IReadOnlyList<string> paths)
    {
        var list = Path.Combine(Path.GetTempPath(), $"Warren-recycle-{Guid.NewGuid():N}.txt");
        File.WriteAllLines(list, paths);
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
        foreach (var path in File.ReadAllLines(listFile))
        {
            if (path.Length == 0) continue;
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

    /// <summary>Opens a PowerShell window that runs <paramref name="command"/>, as administrator if asked.</summary>
    public static void RunInPowerShell(string command, bool asAdministrator)
    {
        var script = TerminalCommand.WriteScript(command);
        var info = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = true,
            ArgumentList = { "-NoProfile", "-NoExit", "-ExecutionPolicy", "Bypass", "-File", script },
        };
        if (asAdministrator) info.Verb = "runas";
        Process.Start(info);
    }
}
