namespace Warren;

public enum RecycleOutcome { Moved, NeedsAdministrator, Failed }

/// <summary>What the app model asks of the system. The names are shared with the Windows app; here the Recycle Bin is the Trash.</summary>
public interface IPlatform
{
    /// <summary>True when the scan can read folders that belong to other accounts and the system.</summary>
    bool IsElevated { get; }
    /// <summary>Moves one file or folder to the Trash. Never deletes permanently.</summary>
    RecycleOutcome Recycle(string path, long size);
    /// <summary>Not used on Linux: Warren never changes files as an administrator.</summary>
    void RecycleAsAdministrator(IReadOnlyList<(string Path, long Size)> items);
    /// <summary>Only "no such file" counts as missing. An item Warren isn't allowed to look at still exists.</summary>
    bool IsMissing(string path);
    /// <summary>Where trashed items go, for when the scan ran before that folder existed.</summary>
    IReadOnlyList<string> TrashFolders { get; }
    void Reveal(string path);
}

/// <summary>What Linux does without a window. Tests use it as a base for a fake.</summary>
public class PortablePlatform : IPlatform
{
    public virtual bool IsElevated =>
        DirectoryListers.Admin is { IsRunning: true } || (OperatingSystem.IsLinux() && Libc.geteuid() == 0);

    public virtual RecycleOutcome Recycle(string path, long size) => Trash.Move(path);

    public virtual void RecycleAsAdministrator(IReadOnlyList<(string Path, long Size)> items) { }

    public virtual IReadOnlyList<string> TrashFolders => OperatingSystem.IsLinux() ? [Trash.HomeTrash] : [];

    public virtual bool IsMissing(string path) => OperatingSystem.IsLinux()
        ? Libc.Stat(path, out _) is Libc.ENOENT or Libc.ENOTDIR
        : !File.Exists(path) && !Directory.Exists(path);

    public virtual void Reveal(string path) { }
}
