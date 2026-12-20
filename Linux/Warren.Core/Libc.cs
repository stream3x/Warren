using System.Runtime.InteropServices;

namespace Warren;

/// <summary>The few C library calls Warren needs. statx is used because its layout is the same on every processor.</summary>
static unsafe class Libc
{
    public const int EPERM = 1, ENOENT = 2, EACCES = 13, EEXIST = 17, EXDEV = 18, ENOTDIR = 20, EINVAL = 22, ENOSYS = 38;
    const int AT_FDCWD = -100, AT_SYMLINK_NOFOLLOW = 0x100, AT_NO_AUTOMOUNT = 0x800;
    const uint STATX_BASIC_STATS = 0x7ff, RENAME_NOREPLACE = 1;
    public const int W_OK = 2, X_OK = 1;

    [DllImport("libc")] public static extern uint geteuid();
    [DllImport("libc")] public static extern uint getegid();
    [DllImport("libc", SetLastError = true)] public static extern IntPtr opendir([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport("libc")] public static extern byte* readdir(IntPtr dir);
    [DllImport("libc")] public static extern int closedir(IntPtr dir);
    [DllImport("libc")] public static extern int dirfd(IntPtr dir);
    [DllImport("libc", SetLastError = true)] static extern int statx(int dirfd, byte* path, int flags, uint mask, byte* buffer);
    [DllImport("libc", SetLastError = true)] static extern int statx(int dirfd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, byte* buffer);
    [DllImport("libc", SetLastError = true)] static extern int rename([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to);
    [DllImport("libc", SetLastError = true)]
    static extern int renameat2(int fromDir, [MarshalAs(UnmanagedType.LPUTF8Str)] string from,
                                int toDir, [MarshalAs(UnmanagedType.LPUTF8Str)] string to, uint flags);
    [DllImport("libc", SetLastError = true)] static extern int access([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);

    public readonly record struct FileStat(uint Links, uint Uid, ushort Mode, ulong Inode, long Allocated,
                                           long Access, long Modified, ulong Device)
    {
        public bool IsDirectory => (Mode & 0xF000) == 0x4000;
        public bool IsRegular => (Mode & 0xF000) == 0x8000;
        public bool IsSymbolicLink => (Mode & 0xF000) == 0xA000;
        public bool IsSticky => (Mode & 0x200) != 0;
    }

    static FileStat Read(byte* b) => new(
        Links: *(uint*)(b + 16), Uid: *(uint*)(b + 20), Mode: *(ushort*)(b + 28), Inode: *(ulong*)(b + 32),
        Allocated: *(long*)(b + 48) * 512, Access: *(long*)(b + 64), Modified: *(long*)(b + 112),
        Device: ((ulong)*(uint*)(b + 136) << 32) | *(uint*)(b + 140));

    /// <summary>The item itself, never what a symbolic link points to. Returns 0 or the error number.</summary>
    public static int Stat(string path, out FileStat stat)
    {
        byte* buffer = stackalloc byte[256];
        stat = default;
        if (statx(AT_FDCWD, path, AT_SYMLINK_NOFOLLOW | AT_NO_AUTOMOUNT, STATX_BASIC_STATS, buffer) != 0)
            return Marshal.GetLastPInvokeError();
        stat = Read(buffer);
        return 0;
    }

    public static bool StatAt(int dirfd, byte* name, out FileStat stat)
    {
        byte* buffer = stackalloc byte[256];
        stat = default;
        if (statx(dirfd, name, AT_SYMLINK_NOFOLLOW | AT_NO_AUTOMOUNT, STATX_BASIC_STATS, buffer) != 0) return false;
        stat = Read(buffer);
        return true;
    }

    /// <summary>Renames without ever replacing something that's already there. Returns 0 or the error number.</summary>
    public static int RenameNew(string from, string to)
    {
        if (renameat2(AT_FDCWD, from, AT_FDCWD, to, RENAME_NOREPLACE) == 0) return 0;
        int error = Marshal.GetLastPInvokeError();
        if (error is not (EINVAL or ENOSYS)) return error;
        // EINVAL is also the answer for moving a folder into itself, which plain rename refuses too.
        if (Stat(to, out _) != ENOENT) return EEXIST;
        return rename(from, to) == 0 ? 0 : Marshal.GetLastPInvokeError();
    }

    public static bool CanWrite(string folder) => access(folder, W_OK | X_OK) == 0;
}
