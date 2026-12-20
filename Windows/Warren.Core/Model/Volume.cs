namespace Warren;

/// <summary>Totals for the scanned drive, as Windows reports them.</summary>
public sealed record VolumeInfo(long Total, long Available)
{
    public long Used => Total - Available;

    public static VolumeInfo? Current(string root)
    {
        try
        {
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return null;
            return new VolumeInfo(drive.TotalSize, drive.AvailableFreeSpace);
        }
        catch (Exception) { return null; }
    }
}

/// <summary>Why the scanner couldn't read a folder, and what (if anything) the user can do about it.</summary>
public enum BlockedReason
{
    /// <summary>Outside the user's own folder while Warren isn't running as administrator: lifted by running as administrator.</summary>
    NeedsAdministrator,
    /// <summary>In the user's own folder: Windows keeps it to itself.</summary>
    ProtectedInHome,
    /// <summary>Another account's files, still private even to an administrator.</summary>
    OtherAccounts,
    /// <summary>System internals that only Windows itself can read.</summary>
    System,
}

public static class BlockedReasonInfo
{
    public static readonly BlockedReason[] All = Enum.GetValues<BlockedReason>();

    public static string Title(this BlockedReason r) => r switch
    {
        BlockedReason.NeedsAdministrator => L.T("Needs administrator"),
        BlockedReason.ProtectedInHome => L.T("Protected by Windows"),
        BlockedReason.OtherAccounts => L.T("Other accounts on this PC"),
        _ => L.T("Windows system folders"),
    };

    public static string Explanation(this BlockedReason r) => r switch
    {
        BlockedReason.NeedsAdministrator =>
            L.T("Windows lets only administrators look inside these. Restart Warren as administrator to include them."),
        BlockedReason.ProtectedInHome =>
            L.T("Windows keeps these to itself, even from administrators. Nothing to do."),
        BlockedReason.OtherAccounts =>
            L.T("Each account's files are private. Sign in as that user to see how much space they use."),
        _ =>
            L.T("Only Windows can read these: restore points, logs and files it manages itself. Nothing to do."),
    };
}

public sealed record BlockedSection(BlockedReason Reason, List<string> Paths);

public static class BlockedFolders
{
    /// <summary>
    /// Sorts blocked folder paths by reason. Sections come in the order of <see cref="BlockedReason"/>,
    /// so anything the user can fix is first.
    /// </summary>
    public static List<BlockedSection> Sections(IEnumerable<string> paths, string currentUser, bool isElevated)
    {
        var byReason = new Dictionary<BlockedReason, List<string>>();
        foreach (var path in paths)
        {
            var reason = Reason(path, currentUser, isElevated);
            if (!byReason.TryGetValue(reason, out var list)) byReason[reason] = list = new();
            list.Add(path);
        }
        return BlockedReasonInfo.All
            .Where(byReason.ContainsKey)
            .Select(r => new BlockedSection(r, byReason[r].Order(NaturalComparer.Instance).ToList()))
            .ToList();
    }

    public static BlockedReason Reason(string path, string currentUser, bool isElevated)
    {
        var c = Classifier.Components(path);
        bool inUsers = c.Length >= 2 && c[0].Equals("Users", StringComparison.OrdinalIgnoreCase);
        if (inUsers && c[1].Equals(currentUser, StringComparison.OrdinalIgnoreCase)) return BlockedReason.ProtectedInHome;
        if (!isElevated) return BlockedReason.NeedsAdministrator;
        if (inUsers && !c[1].Equals("Public", StringComparison.OrdinalIgnoreCase)
                    && !c[1].StartsWith("Default", StringComparison.OrdinalIgnoreCase)
                    && !c[1].Equals("All Users", StringComparison.OrdinalIgnoreCase))
            return BlockedReason.OtherAccounts;
        return BlockedReason.System;
    }
}
