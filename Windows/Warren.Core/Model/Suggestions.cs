namespace Warren;

/// <summary>One cleanup idea shown in the Suggestions panel, built from a finished scan.</summary>
public sealed class Suggestion
{
    /// <summary>
    /// Null when the items can be selected and moved to the Recycle Bin from Warren. Otherwise
    /// Warren shouldn't remove them itself, and the text says how to do it instead, with a
    /// command to copy or run when there is one.
    /// </summary>
    public sealed record Instructions(string Text, string? Command = null, bool CommandNeedsAdministrator = false);

    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Detail { get; init; }
    public required string Symbol { get; init; }
    public required Safety Safety { get; init; }
    public CleanupGroup? Group { get; init; }
    public required List<ScanNode> Items { get; init; }
    public Instructions? HowTo { get; init; }

    public bool IsSelectable => HowTo is null;

    public long Size => Items.Sum(i => i.Size);

    /// <summary>
    /// Combined size of several suggestions, counting an item only once when it sits inside
    /// another suggestion's item.
    /// </summary>
    public static long CombinedSize(IEnumerable<Suggestion> suggestions)
    {
        var all = suggestions.SelectMany(s => s.Items).ToList();
        var ids = new HashSet<ScanNode>(all, ReferenceEqualityComparer.Instance);
        var seen = new HashSet<ScanNode>(ReferenceEqualityComparer.Instance);
        long total = 0;
        foreach (var node in all)
        {
            if (seen.Contains(node) || node.Ancestors.Any(ids.Contains)) continue;
            seen.Add(node);
            total += node.Size;
        }
        return total;
    }

    /// <summary>Suggestions smaller than this aren't worth a card.</summary>
    public const long MinimumSize = 50_000_000;
    public static readonly TimeSpan StaleDownloadAge = TimeSpan.FromDays(90);

    public static string OldLargeTitle(int months) => months switch
    {
        < 12 => L.T("Large files not opened in 6 months"),
        12 => L.T("Large files not opened in a year"),
        _ => L.T("Large files not opened in 2 years"),
    };

    public static string OldLargeDetail(int months, string size) => months switch
    {
        < 12 => L.T("Files over %@ you haven't opened in 6 months. Check each one before removing it.", size),
        12 => L.T("Files over %@ you haven't opened in a year. Check each one before removing it.", size),
        _ => L.T("Files over %@ you haven't opened in 2 years. Check each one before removing it.", size),
    };

    /// <summary>Disk images and installer packages. An .exe counts only in Downloads, where it's usually a setup program.</summary>
    public static readonly HashSet<string> InstallerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".iso", ".img",
    };

    /// <summary>
    /// Builds suggestions from a scanned tree, biggest first within each safety level
    /// (Safe, then Review, then Managed).
    /// </summary>
    public static List<Suggestion> Make(ScanNode root, Func<ScanNode, bool> canSelect, DateTime now,
                                        string home, long largeFileThreshold, int unusedMonths)
    {
        var result = new List<Suggestion>();

        List<ScanNode> Roots(CleanupGroup group) =>
            TreeQueries.GroupRoots(group, root).Where(canSelect).OrderByDescending(n => n.Size).ToList();

        // What's inside the group, one entry per app cache, tool cache or project folder, as the
        // sidebar lists it. Suggestions built from these never overlap.
        List<ScanNode> SafeItems(CleanupGroup group) =>
            TreeQueries.GroupItems(group, root).Where(n => canSelect(n) && n.Safety == Safety.Safe).ToList();

        result.Add(new Suggestion
        {
            Id = "developerCaches", Title = L.T("Clear developer caches"),
            Detail = L.T("Package manager and tool caches. They are downloaded again when a tool needs them."),
            Symbol = "hammer", Safety = Safety.Safe, Group = CleanupGroup.DeveloperCaches,
            Items = SafeItems(CleanupGroup.DeveloperCaches),
        });

        result.Add(new Suggestion
        {
            Id = "buildOutput", Title = L.T("Remove project build output"),
            Detail = L.T("node_modules, bin, obj, build and target folders. Rebuild or reinstall the project to get them back."),
            Symbol = "gear", Safety = Safety.Safe, Group = CleanupGroup.BuildOutput,
            Items = SafeItems(CleanupGroup.BuildOutput),
        });

        result.Add(new Suggestion
        {
            Id = "appCaches", Title = L.T("Clear app caches"),
            Detail = L.T("Apps rebuild these caches as they run. Quit the apps first for the best result."),
            Symbol = "archive", Safety = Safety.Safe, Group = CleanupGroup.AppCaches,
            Items = SafeItems(CleanupGroup.AppCaches),
        });

        result.Add(new Suggestion
        {
            Id = "trash", Title = L.T("Empty the Recycle Bin"),
            Detail = L.T("Items already in the Recycle Bin still take up space until it is emptied."),
            Symbol = "trash", Safety = Safety.Safe, Group = CleanupGroup.Trash,
            Items = TreeQueries.GroupItems(CleanupGroup.Trash, root),
            HowTo = new(L.T("Right-click the Recycle Bin on the desktop and choose Empty Recycle Bin."), "Clear-RecycleBin"),
        });

        var staleDownloads = Roots(CleanupGroup.Downloads).SelectMany(n => n.Children)
            .Where(n => !n.IsAggregate && canSelect(n) && n.LastAccess is { } d && now - d > StaleDownloadAge)
            .OrderByDescending(n => n.Size).ToList();
        result.Add(new Suggestion
        {
            Id = "downloads", Title = L.T("Old downloads"),
            Detail = L.T("Files in Downloads you haven't opened in 90 days."),
            Symbol = "download", Safety = Safety.Review, Group = CleanupGroup.Downloads,
            Items = staleDownloads,
        });

        var cutoff = now.AddMonths(-unusedMonths);
        var oldLarge = TreeQueries.Files(root, n => n.Size >= largeFileThreshold && (n.LastAccess ?? now) < cutoff)
            .Where(canSelect).ToList();
        result.Add(new Suggestion
        {
            Id = "oldLargeFiles", Title = OldLargeTitle(unusedMonths),
            Detail = OldLargeDetail(unusedMonths, Bytes.Format(largeFileThreshold)),
            Symbol = "clock", Safety = Safety.Review, Items = oldLarge,
        });

        // Disk images and installer packages in your own folders. Apps they installed stay put.
        var installers = TreeQueries.Files(root, n =>
        {
            var ext = System.IO.Path.GetExtension(n.Name);
            bool installer = InstallerExtensions.Contains(ext)
                || (n.Group == CleanupGroup.Downloads && ext.Equals(".exe", StringComparison.OrdinalIgnoreCase));
            return installer && n.Group is not (CleanupGroup.Trash or CleanupGroup.Applications or CleanupGroup.System)
                && !n.Path.Contains("\\AppData\\", StringComparison.OrdinalIgnoreCase);
        }).Where(canSelect).OrderByDescending(n => n.Size).ToList();
        result.Add(new Suggestion
        {
            Id = "installers", Title = L.T("Old installers"),
            Detail = L.T("Disk images and installer packages. Apps you installed from them keep working."),
            Symbol = "package", Safety = Safety.Review, Items = installers,
        });

        // iPhone and iPad backups from iTunes or Apple Devices: delete them there, so the app
        // doesn't list backups that are gone.
        var backups = TreeQueries.Find(System.IO.Path.Combine(home, "Apple", "MobileSync", "Backup"), root)
                      ?? TreeQueries.Find(System.IO.Path.Combine(home, "AppData", "Roaming", "Apple Computer", "MobileSync", "Backup"), root);
        if (backups is not null)
        {
            result.Add(new Suggestion
            {
                Id = "deviceBackups", Title = L.T("iPhone and iPad backups"),
                Detail = L.T("Local backups of your devices. Keep the newest backup of each device you still use."),
                Symbol = "phone", Safety = Safety.Review,
                Items = backups.Children.Where(n => !n.IsAggregate).OrderByDescending(n => n.Size).ToList(),
                HowTo = new(L.T("In Apple Devices or iTunes, open the device's backups and delete the ones you don't need.")),
            });
        }

        // Android emulators: removing the folders leaves broken entries behind in Android Studio.
        if (TreeQueries.Find(System.IO.Path.Combine(home, ".android", "avd"), root) is { } avd)
        {
            result.Add(new Suggestion
            {
                Id = "androidEmulators", Title = L.T("Android emulators"),
                Detail = L.T("Virtual devices from Android Studio. Each holds a full system image and its data."),
                Symbol = "cpu", Safety = Safety.Managed,
                Items = avd.Children.Where(n => !n.IsAggregate).OrderByDescending(n => n.Size).ToList(),
                HowTo = new(L.T("In Android Studio open Device Manager and delete the emulators you don't use, or wipe their data to keep them.")),
            });
        }

        // Windows' own leftovers: update downloads, the previous Windows, its temporary files.
        var drive = root.Path;
        var windowsLeftovers = new[]
        {
            System.IO.Path.Combine(drive, "Windows", "SoftwareDistribution", "Download"),
            System.IO.Path.Combine(drive, "Windows.old"),
            System.IO.Path.Combine(drive, "Windows", "Temp"),
            System.IO.Path.Combine(drive, "$Windows.~BT"),
            System.IO.Path.Combine(drive, "$Windows.~WS"),
        }.Select(p => TreeQueries.Find(p, root)).OfType<ScanNode>().OrderByDescending(n => n.Size).ToList();
        result.Add(new Suggestion
        {
            Id = "windowsCleanup", Title = L.T("Windows update leftovers"),
            Detail = L.T("Downloaded updates, a previous version of Windows and Windows' own temporary files."),
            Symbol = "windows", Safety = Safety.Managed, Group = CleanupGroup.System,
            Items = windowsLeftovers,
            HowTo = new(L.T("In Settings › System › Storage › Temporary files, tick Windows Update Cleanup and Previous Windows installations, then click Remove files.")),
        });

        // The hibernation file is as large as a good part of memory, and only needed to hibernate.
        if (TreeQueries.Find(drive, root) is { } top
            && top.Children.FirstOrDefault(n => n.Name.Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase)) is { } hiberfil)
        {
            result.Add(new Suggestion
            {
                Id = "hibernation", Title = L.T("Hibernation file"),
                Detail = L.T("Windows keeps a copy of memory here to hibernate. If you never hibernate, turning it off frees this space."),
                Symbol = "moon", Safety = Safety.Managed, Group = CleanupGroup.System,
                Items = [hiberfil],
                HowTo = new(L.T("Run this as administrator. Fast startup stops working too; turn it back on with powercfg /hibernate on."),
                            "powercfg /hibernate off", CommandNeedsAdministrator: true),
            });
        }

        foreach (var group in new[] { CleanupGroup.Sdks, CleanupGroup.Docker })
        {
            if (group.ManagedHint() is not { } hint) continue;
            result.Add(new Suggestion
            {
                Id = group.Id(), Title = L.T("Clean up %@", group.Title()),
                Detail = L.T("Managed by its own tools, so Warren won't move it to the Recycle Bin."),
                Symbol = group == CleanupGroup.Docker ? "cube" : "phone", Safety = Safety.Managed, Group = group,
                Items = TreeQueries.GroupItems(group, root),
                HowTo = new(group.ManagedAlternative() ?? hint, group.ManagedCommand()),
            });
        }

        return result
            .Where(s => s.Size >= MinimumSize)
            .OrderBy(s => s.Safety.SortRank())
            .ThenByDescending(s => s.Size)
            .ToList();
    }
}
