namespace Warren;

public record struct ScanProgress(long Files, long Bytes, string CurrentPath);

/// <summary>
/// Walks a drive and builds a ScanNode tree.
///
/// - Sizes are allocation sizes (what the file really takes on disk).
/// - Hard-linked files are counted once (Windows' WinSxS and pnpm stores rely on hard links).
/// - The walk never follows junctions, symbolic links or mount points, so it stays on one drive.
/// - Files under 1 MB are folded into one "Smaller files" node per folder to keep memory low.
/// </summary>
public sealed class Scanner
{
    public const long KeepFileThreshold = 1_000_000;
    public const int MaxConcurrentFolders = 4;
    /// <summary>How many blocked folders the scan keeps for the "Folders blocked" list.</summary>
    public const int MaxUnreadableListed = 1_000;

    readonly Classifier classifier;
    readonly IDirectoryLister lister;
    readonly Action<ScanProgress> onProgress;
    readonly object gate = new();
    readonly HashSet<long> seenFileIds = new();
    readonly List<string> unreadable = new();
    long files, bytes;

    /// <summary>The drive Windows runs from, e.g. C:\.</summary>
    public static string DefaultRoot
    {
        get
        {
            var system = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return string.IsNullOrEmpty(system) ? System.IO.Path.GetPathRoot(Environment.CurrentDirectory) ?? "/"
                                                : System.IO.Path.GetPathRoot(system)!;
        }
    }

    public Scanner(Action<ScanProgress> onProgress, Classifier? classifier = null, IDirectoryLister? lister = null)
    {
        this.classifier = classifier ?? new Classifier();
        this.lister = lister ?? DirectoryListers.Default;
        this.onProgress = onProgress;
    }

    /// <summary>A drive's name as File Explorer shows it: "Windows (C:)", or "Local Disk (C:)".</summary>
    public static string DriveName(string root)
    {
        var letter = root.TrimEnd('\\', '/');
        if (!OperatingSystem.IsWindows()) return letter.Length == 0 ? "/" : System.IO.Path.GetFileName(letter);
        try
        {
            var label = new DriveInfo(root).VolumeLabel;
            return $"{(string.IsNullOrWhiteSpace(label) ? L.T("Local Disk") : label)} ({letter})";
        }
        catch (Exception) { return letter; }
    }

    /// <summary>Scans <paramref name="root"/> and returns the tree plus the folders that could not be read.</summary>
    public async Task<(ScanNode Root, List<string> Unreadable)> ScanAsync(string root, CancellationToken token)
    {
        var rootNode = new ScanNode(DriveName(root), root, true, Classification.Unclassified);
        var contents = List(root, rootNode);
        if (contents is null) return (rootNode, unreadable);

        var siblings = SiblingSet(contents);
        var folders = new List<(string Path, string Name, Classification Cls)>();
        long smallBytes = 0, smallCount = 0;

        foreach (var entry in contents)
        {
            if (entry.IsLink) continue;
            var path = Join(root, entry.Name);
            if (entry.IsDirectory)
            {
                var cls = classifier.Classify(path, entry.Name, true, siblings, rootNode.Classification);
                folders.Add((path, entry.Name, cls));
            }
            else
            {
                AddFile(entry, path, rootNode, ref smallBytes, ref smallCount);
            }
        }

        // Scan top-level folders in parallel; each subtree is walked depth-first on its own thread.
        using var limit = new SemaphoreSlim(MaxConcurrentFolders);
        var tasks = folders.Select(async f =>
        {
            await limit.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Factory.StartNew(() => ScanFolder(f.Path, f.Name, f.Cls, rootNode, token),
                    token, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);
            }
            finally { limit.Release(); }
        }).ToList();

        try { await Task.WhenAll(tasks).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }

        foreach (var task in tasks)
        {
            var child = task.Result;
            rootNode.Children.Add(child);
            rootNode.Size += child.Size;
            rootNode.FileCount += child.FileCount;
            rootNode.NoteAccess(child.LastAccess);
        }

        AddAggregate(rootNode, smallBytes, smallCount);
        rootNode.SortChildren();
        Report(force: true, path: null);
        return (rootNode, unreadable);
    }

    public enum RescanOutcome
    {
        Found,
        /// <summary>No longer in its folder, or now a link to somewhere else.</summary>
        Gone,
        /// <summary>The folder it's in can't be read, so there's no telling.</summary>
        Unknown,
    }

    /// <summary>
    /// Scans one folder or file again, on its own. The caller attaches the result to the tree.
    /// Hard links to files outside this folder can't be seen here, so those count in full until
    /// the next full scan.
    /// </summary>
    public (RescanOutcome Outcome, ScanNode? Node, List<string> Unreadable) Rescan(
        string path, Classification inherited, bool atTop)
    {
        var parentPath = TreeQueries.ParentPath(path);
        var name = path[parentPath.Length..];
        if (lister.List(parentPath) is not { } contents) return (RescanOutcome.Unknown, null, unreadable);
        var compare = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        int index = contents.FindIndex(e => e.Name.Equals(name, compare));
        if (index < 0 || contents[index].IsLink) return (RescanOutcome.Gone, null, unreadable);
        var entry = contents[index];
        if (!entry.IsDirectory)
        {
            var own = atTop ? classifier.Classify(path, name, false, Array.Empty<string>(), inherited) : inherited;
            return (RescanOutcome.Found, new ScanNode(name, path, false, own)
            {
                Size = entry.AllocatedSize, FileCount = 1, LastAccess = entry.LastAccess,
            }, unreadable);
        }
        // Only the top of the drive has no parent, so give the folder a stand-in until it's attached.
        var standIn = new ScanNode("", parentPath, true, inherited);
        var cls = classifier.Classify(path, name, true, SiblingSet(contents), inherited);
        return (RescanOutcome.Found, ScanFolder(path, name, cls, standIn, CancellationToken.None), unreadable);
    }

    // MARK: - Walking

    ScanNode ScanFolder(string path, string name, Classification classification, ScanNode parent, CancellationToken token)
    {
        var node = new ScanNode(name, path, true, classification) { Parent = parent };
        if (token.IsCancellationRequested) return node;
        var contents = List(path, node);
        if (contents is null) return node;

        var siblings = SiblingSet(contents);
        long smallBytes = 0, smallCount = 0;

        foreach (var entry in contents)
        {
            if (entry.IsLink) continue;
            var childPath = Join(path, entry.Name);
            if (entry.IsDirectory)
            {
                var cls = classifier.Classify(childPath, entry.Name, true, siblings, node.Classification);
                var sub = ScanFolder(childPath, entry.Name, cls, node, token);
                node.Children.Add(sub);
                node.Size += sub.Size;
                node.FileCount += sub.FileCount;
                node.NoteAccess(sub.LastAccess);
            }
            else
            {
                if (entry.Name == ".git" && IsWorktreeLink(childPath)) node.IsGitWorktree = true;
                AddFile(entry, childPath, node, ref smallBytes, ref smallCount);
            }
        }

        AddAggregate(node, smallBytes, smallCount);
        node.SortChildren();
        return node;
    }

    List<DirEntry>? List(string path, ScanNode node)
    {
        var contents = lister.List(path);
        if (contents is not null) return contents;
        node.IsUnreadable = true;
        lock (gate)
        {
            if (unreadable.Count < MaxUnreadableListed) unreadable.Add(node.Path);
        }
        return null;
    }

    void AddFile(DirEntry entry, string path, ScanNode node, ref long smallBytes, ref long smallCount)
    {
        long size = entry.AllocatedSize;
        if (entry.FileId != 0)
        {
            bool isNew;
            lock (gate) isNew = seenFileIds.Add(entry.FileId);
            if (!isNew) size = 0;
        }

        node.Size += size;
        node.FileCount += 1;
        // A folder was last opened when anything in it was.
        node.NoteAccess(entry.LastAccess);
        Count(size, path);

        // Files Windows owns at the top of the drive get their own rule (pagefile.sys).
        var cls = node.Parent is null
            ? classifier.Classify(path, entry.Name, false, Array.Empty<string>(), node.Classification)
            : node.Classification;

        if (size >= KeepFileThreshold || cls != node.Classification)
        {
            node.Children.Add(new ScanNode(entry.Name, path, false, cls)
            {
                Size = size, FileCount = 1, LastAccess = entry.LastAccess, Parent = node,
            });
        }
        else
        {
            smallBytes += size;
            smallCount += 1;
        }
    }

    static void AddAggregate(ScanNode node, long bytes, long count)
    {
        if (bytes <= 0) return;
        node.Children.Add(new ScanNode(SmallerFilesName(count), node.Path, false, node.Classification)
        {
            Size = bytes, FileCount = count, IsAggregate = true, Parent = node,
        });
    }

    public static string SmallerFilesName(long count) => L.T("Smaller files (%lld)", count);

    // MARK: - Progress

    void Count(long size, string path)
    {
        bool report;
        lock (gate)
        {
            files++;
            bytes += size;
            report = files % 5_000 == 0;
        }
        if (report) Report(force: false, path);
    }

    void Report(bool force, string? path)
    {
        ScanProgress snapshot;
        lock (gate) snapshot = new ScanProgress(files, bytes, path ?? "");
        onProgress(snapshot);
    }

    // MARK: - Helpers

    static HashSet<string> SiblingSet(List<DirEntry> contents)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in contents) set.Add(e.Name);
        return set;
    }

    public static string Join(string folder, string name)
    {
        // On Linux and the Mac a backslash is an ordinary character in a name.
        if (folder.StartsWith('/')) return folder.EndsWith('/') ? folder + name : folder + "/" + name;
        var separator = folder.Contains('\\') || folder.EndsWith(':') ? '\\' : System.IO.Path.DirectorySeparatorChar;
        return folder.EndsWith('\\') || folder.EndsWith('/') ? folder + name : folder + separator + name;
    }

    /// <summary>
    /// True for the .git file of a linked worktree ("gitdir: C:/repo/.git/worktrees/name").
    /// Submodules also have a .git file, but theirs points into .git/modules.
    /// </summary>
    public static bool IsWorktreeLink(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[4096];
            int read = stream.Read(buffer, 0, buffer.Length);
            var text = System.Text.Encoding.UTF8.GetString(buffer, 0, read);
            return text.StartsWith("gitdir:") && (text.Contains("/worktrees/") || text.Contains("\\worktrees\\"));
        }
        catch (Exception) { return false; }
    }
}
