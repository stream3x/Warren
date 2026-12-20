using System.Text;

namespace Warren;

/// <summary>
/// The Trash, as the desktops share it (freedesktop.org Trash specification 1.0), so anything Warren
/// moves there can be restored from the file manager. Moving is always a rename on the same disk: it
/// takes a moment however big the folder is, and nothing is ever copied or deleted.
/// </summary>
public static class Trash
{
    static string DataHome => Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { } x && x.StartsWith('/')
        ? x : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");

    public static string HomeTrash => Path.Combine(DataHome, "Trash");

    public static RecycleOutcome Move(string path) => OperatingSystem.IsLinux()
        ? Move(path, HomeTrash, Mounts.Current()) : RecycleOutcome.Failed;

    internal static RecycleOutcome Move(string path, string homeTrash, Mounts mounts)
    {
        path = path.TrimEnd('/');
        // Never the Trash itself, what's already in it, or a folder that holds it.
        if (!path.StartsWith('/') || Mounts.IsInside(path, homeTrash) || Mounts.IsInside(homeTrash, path)) return RecycleOutcome.Failed;
        try
        {
            if (Libc.Stat(path, out var item) != 0) return RecycleOutcome.Failed;
            CreatePrivate(homeTrash);
            if (Libc.Stat(homeTrash, out var home) == 0 && home.Device == item.Device)
            {
                int error = MoveInto(homeTrash, path, path);
                if (error != Libc.EXDEV) return Outcome(error);
            }
            // On another disk: that disk's own Trash, which file managers show together with yours.
            var top = mounts.PointOf(path);
            if (top == path || DiskTrash(top) is not { } trash) return RecycleOutcome.Failed;
            return Outcome(MoveInto(trash, path, Path.GetRelativePath(top, path)));
        }
        catch (UnauthorizedAccessException) { return RecycleOutcome.Failed; }
        catch (IOException) { return RecycleOutcome.Failed; }
    }

    static RecycleOutcome Outcome(int error) => error switch
    {
        0 => RecycleOutcome.Moved,
        Libc.EACCES or Libc.EPERM => RecycleOutcome.NeedsAdministrator,
        _ => RecycleOutcome.Failed,
    };

    static void CreatePrivate(string folder) => Directory.CreateDirectory(folder,
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

    /// <summary>$top/.Trash/uid when an administrator made a proper shared .Trash there, otherwise $top/.Trash-uid.</summary>
    static string? DiskTrash(string top)
    {
        uint uid = Libc.geteuid();
        var shared = Path.Combine(top, ".Trash");
        if (Libc.Stat(shared, out var s) == 0 && s.IsDirectory && s.IsSticky)
        {
            var mine = Path.Combine(shared, uid.ToString());
            try { CreatePrivate(mine); if (IsMine(mine, uid)) return mine; }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
        }
        var own = Path.Combine(top, $".Trash-{uid}");
        CreatePrivate(own);
        return IsMine(own, uid) ? own : null;
    }

    /// <summary>A real folder of this account, not a link someone else left there.</summary>
    static bool IsMine(string folder, uint uid) => Libc.Stat(folder, out var s) == 0 && s.IsDirectory && s.Uid == uid;

    /// <summary>Writes the record that says where the item was, then renames the item into place. Returns 0 or the error number.</summary>
    static int MoveInto(string trash, string path, string recordedPath)
    {
        var files = Path.Combine(trash, "files");
        var info = Path.Combine(trash, "info");
        CreatePrivate(files);
        CreatePrivate(info);
        var name = Path.GetFileName(path);
        for (int attempt = 1; attempt < 10_000; attempt++)
        {
            var candidate = attempt == 1 ? name : $"{Shortened(name)}.{attempt}";
            var record = Path.Combine(info, candidate + ".trashinfo");
            FileStream stream;
            // The record is made first, and only if the name is free: that's what reserves the name.
            try { stream = new FileStream(record, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (PathTooLongException) when (attempt == 1) { continue; }
            catch (IOException) when (File.Exists(record)) { continue; }
            catch (IOException) when (attempt == 1 && Encoding.UTF8.GetByteCount(name) > 200) { continue; }
            int error;
            try
            {
                using (stream) stream.Write(Encoding.UTF8.GetBytes(Info(recordedPath, DateTime.Now)));
                error = Libc.RenameNew(path, Path.Combine(files, candidate));
            }
            catch (Exception) { File.Delete(record); throw; } // disk full: never leave half a record behind
            if (error == 0) return 0;
            File.Delete(record);
            if (error != Libc.EEXIST) return error;
        }
        return Libc.EEXIST;
    }

    /// <summary>Leaves room for ".2" and ".trashinfo" in names close to the 255-byte limit.</summary>
    static string Shortened(string name)
    {
        while (Encoding.UTF8.GetByteCount(name) > 200)
            name = name[..^(name.Length > 1 && char.IsLowSurrogate(name[^1]) ? 2 : 1)];
        return name;
    }

    public static string Info(string path, DateTime now) =>
        $"[Trash Info]\nPath={string.Join('/', path.Split('/').Select(Uri.EscapeDataString))}\n" +
        $"DeletionDate={now.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}\n";
}
