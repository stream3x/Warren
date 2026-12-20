using System.Runtime.InteropServices;

namespace Warren;

public enum RecycleOutcome { Moved, NeedsAdministrator, Failed }

/// <summary>What the app model asks of Windows. The WPF app provides it; tests use a fake.</summary>
public interface IPlatform
{
    /// <summary>True when Warren runs as administrator (the Windows counterpart of Full Disk Access).</summary>
    bool IsElevated { get; }
    /// <summary>
    /// Moves one file or folder to the Recycle Bin. Never deletes permanently. <paramref name="size"/>
    /// is what the scan measured, shown as the item's size in the Recycle Bin.
    /// </summary>
    RecycleOutcome Recycle(string path, long size);
    /// <summary>
    /// Moves items to the Recycle Bin from a copy of Warren that runs as administrator. Windows asks
    /// the person first (UAC). Returns when that copy has finished or the person said no.
    /// </summary>
    void RecycleAsAdministrator(IReadOnlyList<(string Path, long Size)> items);
    /// <summary>Only "no such file" counts as missing. An item Windows won't let Warren look at still exists.</summary>
    bool IsMissing(string path);
    /// <summary>Where recycled items go, for when the scan ran before that folder existed.</summary>
    IReadOnlyList<string> TrashFolders => [];
    void Reveal(string path);
}

/// <summary>Plain .NET behaviour, for tests and other systems.</summary>
public class PortablePlatform : IPlatform
{
    public virtual bool IsElevated => false;

    public virtual RecycleOutcome Recycle(string path, long size) => RecycleOutcome.Failed;

    public virtual void RecycleAsAdministrator(IReadOnlyList<(string Path, long Size)> items) { }

    public virtual bool IsMissing(string path)
    {
        if (!OperatingSystem.IsWindows()) return !File.Exists(path) && !Directory.Exists(path);
        return Win32.IsMissing(path);
    }

    public virtual void Reveal(string path) { }
}

static class Win32
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetFileAttributesW(string path);

    const uint INVALID_FILE_ATTRIBUTES = 0xFFFFFFFF;
    const int ERROR_FILE_NOT_FOUND = 2, ERROR_PATH_NOT_FOUND = 3, ERROR_INVALID_NAME = 123;

    public static bool IsMissing(string path)
    {
        if (GetFileAttributesW(Win32DirectoryLister.LongPath(path)) != INVALID_FILE_ATTRIBUTES) return false;
        var error = Marshal.GetLastWin32Error();
        return error is ERROR_FILE_NOT_FOUND or ERROR_PATH_NOT_FOUND or ERROR_INVALID_NAME;
    }
}
