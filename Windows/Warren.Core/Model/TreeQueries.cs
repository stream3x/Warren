namespace Warren;

/// <summary>Questions asked of a scanned tree: what's in a group, which files are large or old.</summary>
public static class TreeQueries
{
    /// <summary>
    /// Bytes per group, each byte counted once: a node contributes only its own bytes, so a folder
    /// in one group that contains folders of other groups does not count them again.
    /// The totals add up to the root's size.
    /// </summary>
    public static Dictionary<CleanupGroup, long> GroupTotals(ScanNode root)
    {
        var result = new Dictionary<CleanupGroup, long>();
        root.Walk(node =>
        {
            var own = node.OwnSize;
            if (own != 0) result[node.Group] = result.GetValueOrDefault(node.Group) + own;
            return true;
        });
        return result;
    }

    /// <summary>Topmost nodes of a group: where the group starts, without their descendants.</summary>
    public static List<ScanNode> GroupRoots(CleanupGroup group, ScanNode root)
    {
        var result = new List<ScanNode>();
        foreach (var child in root.Children)
        {
            child.Walk(node =>
            {
                if (node.Group == group && (node.Parent?.Group != group || ReferenceEquals(node.Parent, root)))
                {
                    result.Add(node);
                    return false;
                }
                return true;
            });
        }
        return result;
    }

    /// <summary>
    /// What a group holds, for its list: the things inside the folders where the group starts
    /// (each app, each app's cache folder, each download), largest first. A folder that also holds
    /// other groups is opened up and only this group's part is kept, so every item's size belongs
    /// to this group and nothing is counted twice.
    /// </summary>
    public static List<ScanNode> GroupItems(CleanupGroup group, ScanNode root)
    {
        var result = new List<ScanNode>();

        bool IsPure(ScanNode node)
        {
            bool pure = true;
            node.Walk(n =>
            {
                if (n.Group != group) pure = false;
                return pure;
            });
            return pure;
        }

        void Add(ScanNode node)
        {
            if (node.Group != group || node.Size <= 0) return;
            if (node.IsDirectory && node.Children.Count > 0 && !IsPure(node))
                foreach (var c in node.Children) Add(c); // holds other groups too: list its own parts instead
            else
                result.Add(node);
        }

        foreach (var start in GroupRoots(group, root))
        {
            // Build output folders are the items themselves; elsewhere list what's inside.
            if (group != CleanupGroup.BuildOutput && start.IsDirectory && start.Children.Count > 0)
                foreach (var c in start.Children) Add(c);
            else
                Add(start);
        }
        return result.OrderByDescending(n => n.Size).ToList();
    }

    /// <summary>
    /// Linked git worktrees, largest first. A worktree inside another is counted with the outer
    /// one only, so the total doesn't count anything twice.
    /// </summary>
    public static List<ScanNode> Worktrees(ScanNode root)
    {
        var result = new List<ScanNode>();
        root.Walk(node =>
        {
            if (!node.IsGitWorktree) return true;
            result.Add(node);
            return false;
        });
        return result.OrderByDescending(n => n.Size).ToList();
    }

    public static List<ScanNode> Files(ScanNode root, Func<ScanNode, bool> match)
    {
        var result = new List<ScanNode>();
        root.Walk(node =>
        {
            if (!node.IsDirectory && !node.IsAggregate && match(node)) result.Add(node);
            return true;
        });
        return result.OrderByDescending(n => n.Size).ToList();
    }

    public const long OldFileThreshold = 100_000_000;

    /// <summary>Files over <see cref="OldFileThreshold"/> not opened for the chosen period, largest first.</summary>
    public static List<ScanNode> OldFiles(ScanNode root, int months, DateTime now)
    {
        var cutoff = now.AddMonths(-months);
        return Files(root, n => n.Size >= OldFileThreshold && (n.LastAccess ?? now) < cutoff);
    }

    /// <summary>Files and folders anywhere in the scan whose name contains the query, largest first.</summary>
    public static List<ScanNode> Search(string query, ScanNode root, int limit)
    {
        query = query.Trim();
        if (query.Length == 0) return new();
        var compare = L.Culture.CompareInfo;
        var options = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
        var matches = new List<ScanNode>();
        root.Walk(node =>
        {
            if (!ReferenceEquals(node, root) && !node.IsAggregate && compare.IndexOf(node.Name, query, options) >= 0)
                matches.Add(node);
            return true;
        });
        // Drop matches inside another match (node_modules inside node_modules) to keep sizes honest.
        var set = new HashSet<ScanNode>(matches, ReferenceEqualityComparer.Instance);
        matches.RemoveAll(m => m.Ancestors.Any(set.Contains));
        return matches.OrderByDescending(n => n.Size).Take(limit).ToList();
    }

    /// <summary>The scanned folder at a path, or null if the scan didn't reach it.</summary>
    public static ScanNode? Find(string path, ScanNode root)
    {
        var rootParts = Classifier.Components(root.Path);
        var parts = Classifier.Components(path);
        var rootDrive = root.Path.Length >= 2 && root.Path[1] == ':' ? root.Path[..2] : "";
        var drive = path.Length >= 2 && path[1] == ':' ? path[..2] : "";
        if (!rootDrive.Equals(drive, StringComparison.OrdinalIgnoreCase) || parts.Length < rootParts.Length) return null;
        for (int i = 0; i < rootParts.Length; i++)
            if (!parts[i].Equals(rootParts[i], StringComparison.OrdinalIgnoreCase)) return null;
        var node = root;
        foreach (var name in parts[rootParts.Length..])
        {
            var next = node.Children.FirstOrDefault(c => c.IsDirectory && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (next is null) return null;
            node = next;
        }
        return node;
    }

    static string Trimmed(string path) => path.TrimEnd(path.StartsWith('/') ? ['/'] : ['\\', '/']);

    /// <summary>The folder or file at exactly this path, as the scan wrote it (Linux tells Cache from cache).</summary>
    public static ScanNode? At(string path, ScanNode root)
    {
        path = Trimmed(path);
        if (path == Trimmed(root.Path)) return root;
        var node = root;
        while (true)
        {
            var next = node.Children.FirstOrDefault(c => !c.IsAggregate
                && (c.Path == path || (c.IsDirectory && path.StartsWith(Scanner.Join(c.Path, ""), StringComparison.Ordinal))));
            if (next is null || next.Path == path) return next;
            node = next;
        }
    }

    /// <summary>The path of the folder a path is in.</summary>
    public static string ParentPath(string path)
    {
        path = Trimmed(path);
        int cut = path.StartsWith('/') ? path.LastIndexOf('/') : path.LastIndexOfAny(['\\', '/']);
        return cut < 0 ? "" : path[..(cut + 1)];
    }

    /// <summary>
    /// What most of a folder's bytes are, by group and by safety. A folder's own label can differ:
    /// AppData's Local is mostly Application data but holds caches too.
    /// </summary>
    public static (CleanupGroup Group, Safety Safety) Makeup(ScanNode node)
    {
        var groups = new Dictionary<CleanupGroup, long>();
        var safety = new Dictionary<Safety, long>();
        node.Walk(n =>
        {
            var own = n.OwnSize;
            if (own > 0)
            {
                groups[n.Group] = groups.GetValueOrDefault(n.Group) + own;
                safety[n.Safety] = safety.GetValueOrDefault(n.Safety) + own;
            }
            return true;
        });
        return (groups.Count > 0 ? groups.MaxBy(p => p.Value).Key : node.Group,
                safety.Count > 0 ? safety.MaxBy(p => p.Value).Key : node.Safety);
    }
}
