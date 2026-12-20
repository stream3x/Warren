namespace Warren;

/// <summary>
/// Which parts of the folder tree are really on the computer's own disks.
///
/// Linux puts everything in one tree: /proc and /sys aren't files at all, a USB stick or a network
/// share can appear anywhere, and /home is often its own partition or Btrfs subvolume. Warren scans
/// / and the internal disks mounted under it, and skips the rest.
/// </summary>
public sealed class Mounts
{
    public sealed record Mount(string Device, string Root, string Point, string Type, string Source);

    static readonly HashSet<string> DiskTypes = new()
    {
        "ext2", "ext3", "ext4", "xfs", "btrfs", "f2fs", "zfs", "jfs", "reiserfs", "bcachefs", "nilfs2",
    };

    /// <summary>Where removable and other people's disks are mounted: never part of the scan.</summary>
    static readonly string[] OutsidePlaces = ["/media", "/mnt", "/run"];

    /// <summary>Mount points the scan goes into, / first.</summary>
    public IReadOnlyList<Mount> Included { get; }
    /// <summary>Every mount point, for finding the disk a file is on.</summary>
    public IReadOnlyList<string> Points { get; }
    readonly HashSet<string> skipped;

    public bool IsSkipped(string path) => skipped.Contains(path);

    public static Mounts Current()
    {
        try { return new Mounts(File.ReadLines("/proc/self/mountinfo")); }
        catch (Exception) { return new Mounts([]); }
    }

    public Mounts(IEnumerable<string> mountinfo)
    {
        // A later mount on the same folder hides the earlier one.
        var byPoint = new Dictionary<string, Mount>();
        foreach (var line in mountinfo)
            if (Parse(line) is { } m) byPoint[m.Point] = m;

        var included = new List<Mount>();
        foreach (var m in byPoint.Values.OrderBy(m => m.Point.Length).ThenBy(m => m.Point, StringComparer.Ordinal))
            if (m.Point == "/" || (IsOwnDisk(m) && !IsDuplicate(m, included))) included.Add(m);

        Included = included;
        Points = byPoint.Keys.OrderByDescending(p => p.Length).ToList();
        skipped = byPoint.Keys.Except(included.Select(m => m.Point)).ToHashSet();
    }

    static bool IsOwnDisk(Mount m)
    {
        if (OutsidePlaces.Any(p => IsInside(m.Point, p))) return false;
        if (m.Type == "vfat") return IsInside(m.Point, "/boot") || IsInside(m.Point, "/efi");
        return DiskTypes.Contains(m.Type) && !m.Source.StartsWith("/dev/loop");
    }

    /// <summary>True when the same files already show somewhere else in the scan (a bind mount, or the top of a Btrfs disk).</summary>
    static bool IsDuplicate(Mount m, List<Mount> included)
    {
        foreach (var other in included)
        {
            if (other.Device != m.Device && !(m.Type == "btrfs" && other.Type == "btrfs" && other.Source == m.Source)) continue;
            if (IsInside(other.Root, m.Root)) return true;
            if (!IsInside(m.Root, other.Root)) continue;
            // Its files are inside the other mount. That's fine only if they'd show in this very place.
            var suffix = other.Root == "/" ? m.Root : m.Root[other.Root.Length..];
            if ((other.Point == "/" ? "" : other.Point) + suffix != m.Point) return true;
        }
        return false;
    }

    public static bool IsInside(string path, string folder) =>
        folder == "/" || path == folder || path.StartsWith(folder + "/", StringComparison.Ordinal);

    /// <summary>The mount point that holds <paramref name="path"/>.</summary>
    public string PointOf(string path) => Points.FirstOrDefault(p => IsInside(path, p)) ?? "/";

    /// <summary>"36 35 98:0 /root /point rw,noatime master:1 - ext4 /dev/sda1 rw", with any number of optional fields before the dash.</summary>
    static Mount? Parse(string line)
    {
        var parts = line.Split(' ');
        int dash = Array.IndexOf(parts, "-", Math.Min(6, parts.Length));
        if (dash < 0 || parts.Length < dash + 3) return null;
        return new Mount(parts[2], Unescape(parts[3]), Unescape(parts[4]), parts[dash + 1], Unescape(parts[dash + 2]));
    }

    /// <summary>Spaces, tabs, newlines and backslashes are written as \040, \011, \012 and \134.</summary>
    static string Unescape(string s) => s.Contains('\\')
        ? s.Replace("\\040", " ").Replace("\\011", "\t").Replace("\\012", "\n").Replace("\\134", "\\") : s;
}
