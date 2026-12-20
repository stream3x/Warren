using System.Runtime.InteropServices;
using System.Text;

namespace Warren;

/// <summary>One entry of a folder, as the scanner needs it.</summary>
public readonly record struct DirEntry(
    string Name,
    bool IsDirectory,
    /// <summary>What the file really takes on disk, so sparse and compressed files count at their real size.</summary>
    long AllocatedSize,
    DateTime? LastAccess,
    /// <summary>The same for every hard link to a file; 0 when the file has only one name.</summary>
    long FileId,
    /// <summary>Symbolic links, and folders where something else is mounted: never followed or counted.</summary>
    bool IsLink);

/// <summary>Lists a folder. Returns null when the folder can't be read.</summary>
public interface IDirectoryLister
{
    List<DirEntry>? List(string path);
}

public static class DirectoryListers
{
    /// <summary>Reads the folders this account can't, once the person has allowed it.</summary>
    public static AdminLister? Admin { get; set; }

    /// <summary>A new lister for each scan, so it knows what's mounted now.</summary>
    public static IDirectoryLister Default =>
        OperatingSystem.IsLinux() ? new LinuxDirectoryLister(Mounts.Current(), Admin) : new PortableDirectoryLister();
}

/// <summary>Reads a folder with readdir and statx: names, disk blocks, times, owners and hard links, without opening any file.</summary>
public sealed unsafe class LinuxDirectoryLister(Mounts mounts, IDirectoryLister? fallback = null) : IDirectoryLister
{
    public List<DirEntry>? List(string path)
    {
        var dir = Libc.opendir(path);
        if (dir == IntPtr.Zero)
            return Marshal.GetLastPInvokeError() is Libc.EACCES or Libc.EPERM ? fallback?.List(path) : null;
        try
        {
            int fd = Libc.dirfd(dir);
            var result = new List<DirEntry>();
            while (true)
            {
                byte* entry = Libc.readdir(dir);
                if (entry is null) break;
                byte* nameStart = entry + 19; // struct dirent on 64-bit Linux
                var bytes = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(nameStart);
                if (bytes.SequenceEqual("."u8) || bytes.SequenceEqual(".."u8)) continue;
                // Gone since the folder was opened, or a broken network mount: nothing to count.
                if (!Libc.StatAt(fd, nameStart, out var stat)) continue;

                var name = Encoding.UTF8.GetString(bytes);
                bool skip = stat.IsSymbolicLink
                    || mounts.IsSkipped(path == "/" ? "/" + name : path + "/" + name)
                    || (stat.IsDirectory && IsSnapshots(fd, name, stat));
                result.Add(new DirEntry(name, stat.IsDirectory, stat.IsRegular ? stat.Allocated : 0,
                                        Newest(stat), stat.Links > 1 && !stat.IsDirectory ? FileId(stat) : 0, skip));
            }
            return result;
        }
        finally { Libc.closedir(dir); }
    }

    /// <summary>
    /// Snapper keeps Btrfs snapshots in .snapshots, each a whole copy of the disk that shares its space
    /// with the original. Counting them would show many times what's really used.
    /// </summary>
    static bool IsSnapshots(int parent, string name, Libc.FileStat stat)
    {
        if (name != ".snapshots") return false;
        fixed (byte* dot = "."u8) return Libc.StatAt(parent, dot, out var folder) && folder.Device != stat.Device;
    }

    /// <summary>Two disks can use the same file number, so the disk is mixed in.</summary>
    static long FileId(Libc.FileStat s) => unchecked((long)(s.Inode ^ (s.Device * 0x9E3779B97F4A7C15UL))) is var id && id != 0 ? id : 1;

    /// <summary>Many systems update last-access times rarely, so a file is never treated as opened before it was last changed.</summary>
    static DateTime? Newest(Libc.FileStat s)
    {
        var best = Math.Max(s.Access, s.Modified);
        return best is > 0 and < 253402300800 ? DateTime.UnixEpoch.AddSeconds(best) : null;
    }
}

/// <summary>System.IO listing, so the tests also run on a Mac.</summary>
public sealed class PortableDirectoryLister : IDirectoryLister
{
    public List<DirEntry>? List(string path)
    {
        try
        {
            return new DirectoryInfo(path).EnumerateFileSystemInfos("*", new EnumerationOptions
            {
                IgnoreInaccessible = false, AttributesToSkip = 0, RecurseSubdirectories = false,
            }).Select(info => new DirEntry(info.Name, info is DirectoryInfo,
                info is FileInfo f && f.LinkTarget is null ? (f.Length + 4095) / 4096 * 4096 : 0,
                info.LastAccessTimeUtc > info.LastWriteTimeUtc ? info.LastAccessTimeUtc : info.LastWriteTimeUtc,
                0, info.LinkTarget is not null)).ToList();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
