namespace Warren;

/// <summary>
/// Totals for the disks in the scan. <see cref="Available"/> is what you can fill; the few percent
/// most Linux disks keep for the system count as neither used nor available.
/// </summary>
public sealed record VolumeInfo(long Total, long Used, long Available)
{
    public static VolumeInfo? Current(string root)
    {
        try
        {
            // A scan of one folder (tests) or a system without mountinfo: just the disk it's on.
            var mounts = OperatingSystem.IsLinux() && root == "/" ? Mounts.Current().Included : [];
            if (mounts.Count == 0) return Of(root);
            long total = 0, used = 0, available = 0;
            // Btrfs subvolumes and ZFS datasets share one disk: count it once.
            foreach (var disk in mounts.GroupBy(m => m.Type == "zfs" ? m.Source.Split('/')[0] : m.Type == "btrfs" ? m.Source : m.Device))
            {
                var parts = disk.Select(m => Of(m.Point)).OfType<VolumeInfo>().ToList();
                if (parts.Count == 0) continue;
                // Each ZFS dataset reports only its own files as used; Btrfs reports the whole disk every time.
                bool zfs = disk.First().Type == "zfs";
                long diskUsed = zfs ? parts.Sum(p => p.Used) : parts[0].Used;
                available += parts[0].Available;
                used += diskUsed;
                total += zfs ? diskUsed + parts[0].Available : parts[0].Total;
            }
            return total > 0 ? new VolumeInfo(total, used, available) : null;
        }
        catch (Exception) { return null; }
    }

    static VolumeInfo? Of(string point)
    {
        try
        {
            var drive = new DriveInfo(point);
            return new VolumeInfo(drive.TotalSize, drive.TotalSize - drive.TotalFreeSpace, drive.AvailableFreeSpace);
        }
        catch (Exception) { return null; }
    }
}

/// <summary>Why the scanner couldn't read a folder, and what (if anything) the user can do about it.</summary>
public enum BlockedReason
{
    /// <summary>Belongs to the system or another account: lifted by "Include Protected Folders".</summary>
    NeedsAdministrator,
    /// <summary>In the user's own folder, but not even an administrator can read it (some FUSE mounts).</summary>
    ProtectedInHome,
    /// <summary>Another account's files, still private even to an administrator.</summary>
    OtherAccounts,
    System,
}

public static class BlockedReasonInfo
{
    public static readonly BlockedReason[] All = Enum.GetValues<BlockedReason>();

    public static string Title(this BlockedReason r) => r switch
    {
        BlockedReason.NeedsAdministrator => L.T("Needs administrator"),
        BlockedReason.ProtectedInHome => L.T("Protected by the system"),
        BlockedReason.OtherAccounts => L.T("Other accounts on this computer"),
        _ => L.T("System folders"),
    };

    public static string Explanation(this BlockedReason r) => r switch
    {
        BlockedReason.NeedsAdministrator =>
            L.T("Only an administrator can look inside these. Include protected folders to count them."),
        BlockedReason.OtherAccounts =>
            L.T("Each account's files are private. Sign in as that user to see how much space they use."),
        _ => L.T("Not even an administrator can read these. Nothing to do."),
    };
}

public sealed record BlockedSection(BlockedReason Reason, List<string> Paths);

public static class BlockedFolders
{
    /// <summary>Sorts blocked folder paths by reason, with anything the user can fix first.</summary>
    public static List<BlockedSection> Sections(IEnumerable<string> paths, string currentUser, bool isElevated) =>
        paths.GroupBy(p => Reason(p, currentUser, isElevated)).OrderBy(g => g.Key)
            .Select(g => new BlockedSection(g.Key, g.Order(NaturalComparer.Instance).ToList())).ToList();

    public static BlockedReason Reason(string path, string currentUser, bool isElevated)
    {
        if (!isElevated) return BlockedReason.NeedsAdministrator;
        var c = Classifier.Components(path);
        if (c.Length < 2 || c[0] != "home" || c[1] == "lost+found") return BlockedReason.System;
        return c[1] == currentUser ? BlockedReason.ProtectedInHome : BlockedReason.OtherAccounts;
    }
}
