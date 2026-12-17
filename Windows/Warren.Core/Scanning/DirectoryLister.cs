using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Warren;

/// <summary>One entry of a folder, as the scanner needs it.</summary>
public readonly record struct DirEntry(
    string Name,
    bool IsDirectory,
    /// <summary>What the file really takes on disk (allocation size), so sparse and compressed files count at their real size.</summary>
    long AllocatedSize,
    DateTime? LastAccess,
    /// <summary>NTFS file id, the same for every hard link to a file; 0 when unknown.</summary>
    long FileId,
    /// <summary>Junctions, symbolic links and mount points: never followed or counted.</summary>
    bool IsLink);

/// <summary>Lists a folder. Returns null when the folder can't be read.</summary>
public interface IDirectoryLister
{
    List<DirEntry>? List(string path);
}

public static class DirectoryListers
{
    public static IDirectoryLister Default =>
        OperatingSystem.IsWindows() ? new Win32DirectoryLister() : new PortableDirectoryLister();
}

/// <summary>
/// Reads a whole folder at a time with GetFileInformationByHandleEx(FileIdBothDirectoryInfo):
/// names, allocation sizes, times, attributes and file ids in one call per 64 KB of entries,
/// without opening each file.
/// </summary>
public sealed unsafe class Win32DirectoryLister : IDirectoryLister
{
    const uint FILE_LIST_DIRECTORY = 0x0001;
    const uint FILE_SHARE_ALL = 0x7;
    const uint OPEN_EXISTING = 3;
    const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    const int FileIdBothDirectoryInfo = 10;
    const int ERROR_NO_MORE_FILES = 18;
    const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
    const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;
    const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;
    const uint IO_REPARSE_TAG_SYMLINK = 0xA000000C;
    const int BufferSize = 64 * 1024;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
                                             uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, void* buffer, uint size);

    [ThreadStatic] static byte[]? buffer;

    public List<DirEntry>? List(string path)
    {
        using var handle = CreateFileW(LongPath(path), FILE_LIST_DIRECTORY, FILE_SHARE_ALL, IntPtr.Zero,
                                       OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
        if (handle.IsInvalid) return null;

        buffer ??= new byte[BufferSize];
        var result = new List<DirEntry>();
        fixed (byte* start = buffer)
        {
            while (true)
            {
                if (!GetFileInformationByHandleEx(handle, FileIdBothDirectoryInfo, start, BufferSize))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == ERROR_NO_MORE_FILES) break;
                    return result.Count > 0 ? result : null;
                }
                // FILE_ID_BOTH_DIR_INFO, one after another.
                int offset = 0;
                while (true)
                {
                    byte* entry = start + offset;
                    uint next = *(uint*)entry;
                    long lastAccess = *(long*)(entry + 16);
                    long lastWrite = *(long*)(entry + 24);
                    long allocation = *(long*)(entry + 48);
                    uint attributes = *(uint*)(entry + 56);
                    int nameBytes = *(int*)(entry + 60);
                    uint reparseTag = *(uint*)(entry + 64);
                    long fileId = *(long*)(entry + 96);
                    var name = new string((char*)(entry + 104), 0, nameBytes / 2);

                    if (name != "." && name != "..")
                    {
                        bool isDirectory = (attributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
                        // OneDrive placeholders are reparse points too; only real links are skipped.
                        bool isLink = (attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0
                            && (reparseTag == IO_REPARSE_TAG_MOUNT_POINT || reparseTag == IO_REPARSE_TAG_SYMLINK);
                        result.Add(new DirEntry(name, isDirectory, allocation,
                                                Newest(lastAccess, lastWrite), fileId, isLink));
                    }
                    if (next == 0) break;
                    offset += (int)next;
                }
            }
        }
        return result;
    }

    /// <summary>
    /// Windows often doesn't update last-access times, so a file is never treated as opened
    /// before it was last changed.
    /// </summary>
    static DateTime? Newest(long access, long write)
    {
        var best = Math.Max(access, write);
        if (best <= 0) return null;
        try { return DateTime.FromFileTimeUtc(best); } catch (ArgumentOutOfRangeException) { return null; }
    }

    /// <summary>The \\?\ form, so paths over 260 characters (deep node_modules) still open.</summary>
    public static string LongPath(string path)
    {
        if (path.StartsWith(@"\\?\")) return path;
        if (path.StartsWith(@"\\")) return @"\\?\UNC\" + path[2..];
        return @"\\?\" + path;
    }
}

/// <summary>System.IO listing, for other systems (the tests run on a Mac too).</summary>
public sealed class PortableDirectoryLister : IDirectoryLister
{
    public List<DirEntry>? List(string path)
    {
        try
        {
            var result = new List<DirEntry>();
            foreach (var info in new DirectoryInfo(path).EnumerateFileSystemInfos("*", new EnumerationOptions
                     {
                         IgnoreInaccessible = false, AttributesToSkip = 0, RecurseSubdirectories = false,
                     }))
            {
                bool isDirectory = info is DirectoryInfo;
                bool isLink = info.LinkTarget is not null;
                long size = info is FileInfo f ? (f.Length + 4095) / 4096 * 4096 : 0;
                var access = info.LastAccessTimeUtc > info.LastWriteTimeUtc ? info.LastAccessTimeUtc : info.LastWriteTimeUtc;
                result.Add(new DirEntry(info.Name, isDirectory, size, access, 0, isLink));
            }
            return result;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
