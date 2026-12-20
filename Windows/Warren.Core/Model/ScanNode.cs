namespace Warren;

/// <summary>How risky it is to remove an item.</summary>
public enum Safety
{
    /// <summary>Tools re-create it automatically (caches, build output).</summary>
    Safe,
    /// <summary>User data, or hard to re-create. Needs a second look.</summary>
    Review,
    /// <summary>Remove only through the owning app or command (Docker, emulators, games, Windows).</summary>
    Managed,
}

/// <summary>The groups shown in the sidebar. Every scanned item belongs to exactly one.</summary>
public enum CleanupGroup
{
    Applications,
    AppData,
    AppCaches,
    DeveloperCaches,
    BuildOutput,
    /// <summary>Android SDK, emulators and Windows SDKs: the Windows counterpart of the Mac's Xcode group.</summary>
    Sdks,
    Docker,
    Downloads,
    Media,
    Trash,
    OtherUsers,
    System,
    Other,
}

public static class SafetyInfo
{
    public static readonly Safety[] All = [Safety.Safe, Safety.Review, Safety.Managed];

    public static string Title(this Safety s) => s switch
    {
        Safety.Safe => L.T("Safe"),
        Safety.Review => L.T("Review"),
        _ => L.T("Managed"),
    };

    /// <summary>For sorting: Safe first, then Review, then Managed.</summary>
    public static int SortRank(this Safety s) => (int)s;

    public static string Explanation(this Safety s) => s switch
    {
        Safety.Safe => L.T("Re-created automatically when needed."),
        Safety.Review => L.T("May be your data. Check before removing."),
        _ => L.T("Remove it through the app or tool that owns it."),
    };
}

public static class GroupInfo
{
    public static readonly CleanupGroup[] All = Enum.GetValues<CleanupGroup>();

    /// <summary>A stable identifier, used for saved scans and suggestion ids.</summary>
    public static string Id(this CleanupGroup g) => g.ToString();

    public static string Title(this CleanupGroup g) => g switch
    {
        CleanupGroup.Applications => L.T("Applications"),
        CleanupGroup.AppData => L.T("Application data"),
        CleanupGroup.AppCaches => L.T("App caches"),
        CleanupGroup.DeveloperCaches => L.T("Developer caches"),
        CleanupGroup.BuildOutput => L.T("Project build output"),
        CleanupGroup.Sdks => L.T("SDKs & emulators"),
        CleanupGroup.Docker => L.T("Docker and VMs"),
        CleanupGroup.Downloads => L.T("Downloads"),
        CleanupGroup.Media => L.T("Media"),
        CleanupGroup.Trash => L.T("Recycle Bin"),
        CleanupGroup.OtherUsers => L.T("Other users"),
        CleanupGroup.System => L.T("System"),
        _ => L.T("Other files"),
    };

    /// <summary>
    /// The cleanup command for groups that have one, shown with Copy and Run in PowerShell.
    /// Not translated: it's typed into a shell.
    /// </summary>
    public static string? ManagedCommand(this CleanupGroup g) => g switch
    {
        CleanupGroup.Docker => "docker system prune -a",
        _ => null,
    };

    /// <summary>What else to do, shown under the command.</summary>
    public static string? ManagedAlternative(this CleanupGroup g) => g switch
    {
        CleanupGroup.Docker => L.T("Or use Docker Desktop's cleanup. Volumes are kept."),
        _ => g.ManagedHint(),
    };

    /// <summary>Shown for Managed items instead of a way to remove them.</summary>
    public static string? ManagedHint(this CleanupGroup g) => g switch
    {
        CleanupGroup.Docker => L.T("Run `docker system prune -a`, or use Docker Desktop's cleanup. Volumes are kept."),
        CleanupGroup.Sdks => L.T("Remove SDK packages in Android Studio's SDK Manager, and emulators in its Device Manager."),
        CleanupGroup.Applications => L.T("Uninstall it from Settings › Apps › Installed apps."),
        CleanupGroup.AppData => L.T("Uninstall the game or app from its own launcher."),
        CleanupGroup.System => L.T("Managed by Windows."),
        _ => null,
    };
}

public readonly record struct Classification(CleanupGroup Group, Safety Safety, bool IsRuleMatch = false)
{
    public static readonly Classification Unclassified = new(CleanupGroup.Other, Safety.Review);
}

/// <summary>
/// One folder or large file in the scanned tree.
/// Small files are folded into a single "Smaller files" node per folder to keep memory low.
/// </summary>
public sealed class ScanNode
{
    public string Name { get; }
    /// <summary>The real path on disk. A "Smaller files" node has its folder's path.</summary>
    public string Path { get; }
    public bool IsDirectory { get; }
    public long Size { get; set; }
    public long FileCount { get; set; }
    public DateTime? LastAccess { get; set; }
    public CleanupGroup Group { get; set; }
    public Safety Safety { get; set; }
    public bool IsRuleMatch { get; set; }
    public bool IsUnreadable { get; set; }
    public bool IsAggregate { get; set; }
    /// <summary>A linked git worktree: its .git is a file pointing into the main repository's .git/worktrees.</summary>
    public bool IsGitWorktree { get; set; }
    public ScanNode? Parent { get; set; }
    public List<ScanNode> Children { get; set; } = new();

    public ScanNode(string name, string path, bool isDirectory, Classification classification)
    {
        Name = name;
        Path = path;
        IsDirectory = isDirectory;
        Group = classification.Group;
        Safety = classification.Safety;
        IsRuleMatch = classification.IsRuleMatch;
    }

    public Classification Classification => new(Group, Safety, false);

    public IEnumerable<ScanNode> Ancestors
    {
        get { for (var n = Parent; n is not null; n = n.Parent) yield return n; }
    }

    public bool HasAncestor(ScanNode node)
    {
        for (var n = Parent; n is not null; n = n.Parent) if (ReferenceEquals(n, node)) return true;
        return false;
    }

    /// <summary>The topmost node of the tree this node is in.</summary>
    public ScanNode Root
    {
        get { var n = this; while (n.Parent is not null) n = n.Parent; return n; }
    }

    /// <summary>Keeps the newest date: for a folder, when anything inside it was last opened.</summary>
    public void NoteAccess(DateTime? date)
    {
        if (date is null) return;
        if (LastAccess is null || date > LastAccess) LastAccess = date;
    }

    /// <summary>For sorting by date: never-opened (unknown) sorts as oldest.</summary>
    public DateTime LastAccessForSorting => LastAccess ?? DateTime.MinValue;

    public void SortChildren() => Children.Sort((a, b) => b.Size.CompareTo(a.Size));

    /// <summary>Detach from the tree and subtract this node's size from every ancestor.</summary>
    public void RemoveFromParent()
    {
        if (Parent is not { } p) return;
        p.Children.Remove(this);
        for (var n = p; n is not null; n = n.Parent)
        {
            n.Size -= Size;
            n.FileCount -= FileCount;
        }
        Parent = null;
    }

    /// <summary>Put a detached node under this one and add its size to every ancestor.</summary>
    public void Attach(ScanNode child)
    {
        child.Parent = this;
        Children.Add(child);
        SortChildren();
        for (ScanNode? n = this; n is not null; n = n.Parent)
        {
            n.Size += child.Size;
            n.FileCount += child.FileCount;
            n.NoteAccess(child.LastAccess);
        }
    }

    /// <summary>Depth-first walk. Return false from <paramref name="visit"/> to skip a node's children.</summary>
    public void Walk(Func<ScanNode, bool> visit)
    {
        // A stack instead of recursion: trees can be deep.
        var stack = new Stack<ScanNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!visit(node)) continue;
            for (int i = node.Children.Count - 1; i >= 0; i--) stack.Push(node.Children[i]);
        }
    }

    /// <summary>The node's own bytes: its size minus its children's.</summary>
    public long OwnSize
    {
        get { long s = Size; foreach (var c in Children) s -= c.Size; return s; }
    }

    public override string ToString() => Path;
}

public static class Bytes
{
    /// <summary>Decimal units (1 GB = 1,000,000,000 bytes), as File Explorer's own "size on disk" in most tools and as the Mac app shows.</summary>
    public static string Format(long bytes)
    {
        if (bytes == 0) return L.T("Zero KB");
        var abs = Math.Abs((double)bytes);
        if (abs < 1000) return L.T("%lld bytes", bytes);
        string[] units = ["KB", "MB", "GB", "TB", "PB"];
        int i = 0;
        double value = abs / 1000;
        while (value >= 999.5 && i < units.Length - 1) { value /= 1000; i++; }
        // Like the Mac: whole kilobytes, one decimal for megabytes, two from gigabytes up.
        var decimals = i == 0 ? 0 : i == 1 ? 1 : 2;
        var number = Math.Round(value, decimals);
        var text = number.ToString(decimals == 0 ? "N0" : "0." + new string('#', decimals), L.Culture);
        return L.T("%@ " + units[i], (bytes < 0 ? "-" : "") + text);
    }

    public static string Formatted(this long bytes) => Format(bytes);
}
