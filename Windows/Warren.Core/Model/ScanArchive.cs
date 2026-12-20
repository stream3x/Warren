using System.IO.Compression;
using System.Text.Json;

namespace Warren;

/// <summary>
/// A finished scan saved to disk, so Warren can show it at launch and go back to earlier scans.
///
/// The tree is stored flat, one entry per node in depth-first order with the index of its parent,
/// which keeps files small and quick to read. Paths aren't stored: each node's path is its
/// parent's path plus its name. Saved under %LOCALAPPDATA%\DutyDesk\Warren\Scans.
/// </summary>
public sealed class ScanArchive
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public DateTime Date { get; set; }
    /// <summary>Where the scan started on disk (e.g. C:\).</summary>
    public string RootPath { get; set; } = "";
    public string RootName { get; set; } = "";
    public List<string> Unreadable { get; set; } = new();

    public List<string> Names { get; set; } = new();
    public List<int> Parents { get; set; } = new();
    public List<long> Sizes { get; set; } = new();
    public List<long> FileCounts { get; set; } = new();
    /// <summary>Seconds since 1970, or 0 when unknown.</summary>
    public List<double> LastAccess { get; set; } = new();
    public List<byte> Groups { get; set; } = new();
    public List<byte> Safeties { get; set; } = new();
    public List<byte> Flags { get; set; } = new();

    static class Flag
    {
        public const byte Directory = 1, Aggregate = 2, Unreadable = 4, RuleMatch = 8, GitWorktree = 16;
    }

    /// <summary>Basic facts shown in the Saved Scans menu without loading the whole tree.</summary>
    public sealed record Summary(DateTime Date, long Size, long FileCount);

    public Summary GetSummary() => new(Date, Sizes.FirstOrDefault(), FileCounts.FirstOrDefault());

    public ScanArchive() { }

    // MARK: - Tree to archive

    public ScanArchive(ScanNode root, DateTime date, List<string> unreadable)
    {
        Date = date;
        RootPath = root.Path;
        RootName = root.Name;
        Unreadable = new(unreadable);
        var stack = new Stack<(ScanNode Node, int Parent)>();
        stack.Push((root, -1));
        while (stack.Count > 0)
        {
            var (node, parent) = stack.Pop();
            int index = Names.Count;
            Names.Add(node.IsAggregate ? "" : node.Name);
            Parents.Add(parent);
            Sizes.Add(node.Size);
            FileCounts.Add(node.FileCount);
            LastAccess.Add(node.LastAccess is { } d ? (d - DateTime.UnixEpoch).TotalSeconds : 0);
            Groups.Add((byte)node.Group);
            Safeties.Add((byte)node.Safety);
            byte flag = 0;
            if (node.IsDirectory) flag |= Flag.Directory;
            if (node.IsAggregate) flag |= Flag.Aggregate;
            if (node.IsUnreadable) flag |= Flag.Unreadable;
            if (node.IsRuleMatch) flag |= Flag.RuleMatch;
            if (node.IsGitWorktree) flag |= Flag.GitWorktree;
            Flags.Add(flag);
            // Reversed so children come out of the stack in their original order.
            for (int i = node.Children.Count - 1; i >= 0; i--) stack.Push((node.Children[i], index));
        }
    }

    // MARK: - Archive to tree

    /// <summary>Rebuilds the tree. Returns null if the archive is damaged.</summary>
    public ScanNode? MakeTree(Classifier? classifier = null)
    {
        classifier ??= new Classifier();
        int count = Names.Count;
        if (count == 0 || new[] { Parents.Count, Sizes.Count, FileCounts.Count, LastAccess.Count,
                                  Groups.Count, Safeties.Count, Flags.Count }.Any(c => c != count))
            return null;
        var nodes = new List<ScanNode>(count);
        int groupCount = GroupInfo.All.Length, safetyCount = SafetyInfo.All.Length;

        for (int i = 0; i < count; i++)
        {
            byte flag = Flags[i];
            int parentIndex = Parents[i];
            ScanNode? parent = parentIndex >= 0 && parentIndex < i ? nodes[parentIndex] : null;
            if (parent is null && i != 0) return null;
            bool isAggregate = (flag & Flag.Aggregate) != 0;
            bool isDirectory = (flag & Flag.Directory) != 0;
            string name, path;
            if (parent is not null)
            {
                if (isAggregate)
                {
                    // Named in the language Warren runs in now, not the one it was saved in.
                    name = Scanner.SmallerFilesName(FileCounts[i]);
                    path = parent.Path;
                }
                else
                {
                    name = Names[i];
                    path = Scanner.Join(parent.Path, name);
                }
            }
            else
            {
                name = RootName;
                path = RootPath;
            }
            var group = Groups[i] < groupCount ? (CleanupGroup)Groups[i] : CleanupGroup.Other;
            var safety = Safeties[i] < safetyCount ? (Safety)Safeties[i] : Safety.Review;
            var classification = new Classification(group, safety, (flag & Flag.RuleMatch) != 0);
            // Warren up to 0.4.1 took installed tools, npm among them, for build output and saved them as Safe.
            if (group == CleanupGroup.BuildOutput && parent is not null && parent.Group != CleanupGroup.BuildOutput
                && !(Classifier.BuildDirectories.TryGetValue(name, out var markers) && markers.Length == 0)
                && classifier.IsInsideInstalledTool(path))
                classification = new(parent.Group, parent.Safety, false);
            var node = new ScanNode(name, path, isDirectory, classification)
            {
                Size = Sizes[i],
                FileCount = FileCounts[i],
                LastAccess = LastAccess[i] > 0 ? DateTime.UnixEpoch.AddSeconds(LastAccess[i]) : null,
                IsAggregate = isAggregate,
                IsUnreadable = (flag & Flag.Unreadable) != 0,
                IsGitWorktree = (flag & Flag.GitWorktree) != 0,
                Parent = parent,
            };
            parent?.Children.Add(node);
            nodes.Add(node);
        }
        return nodes[0];
    }
}

/// <summary>Reads and writes saved scans.</summary>
public static class ScanStore
{
    public const string FileExtension = ".warrenscan";

    /// <summary>Where scans are kept. Tests point it at a temporary folder.</summary>
    public static string Folder { get; set; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DutyDesk", "Warren", "Scans");

    /// <summary>A saved scan on disk.</summary>
    public sealed record Entry(string Path, ScanArchive.Summary Summary);

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string PathFor(DateTime date)
    {
        long stamp = (long)(date.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds;
        return System.IO.Path.Combine(Folder, $"scan-{stamp}{FileExtension}");
    }

    /// <summary>Saves the archive (JSON, Brotli-compressed) and its small summary file next to it.</summary>
    public static string Save(ScanArchive archive)
    {
        Directory.CreateDirectory(Folder);
        var path = PathFor(archive.Date);
        var temp = path + ".tmp";
        using (var file = File.Create(temp))
        using (var brotli = new BrotliStream(file, CompressionLevel.Fastest))
        {
            JsonSerializer.Serialize(brotli, archive, Json);
        }
        File.Move(temp, path, overwrite: true);
        File.WriteAllText(SummaryPath(path), JsonSerializer.Serialize(archive.GetSummary(), Json));
        return path;
    }

    public static ScanArchive Load(string path)
    {
        using var file = File.OpenRead(path);
        using var brotli = new BrotliStream(file, CompressionMode.Decompress);
        var archive = JsonSerializer.Deserialize<ScanArchive>(brotli, Json)
                      ?? throw new InvalidDataException("Empty scan file");
        if (archive.Version > ScanArchive.CurrentVersion) throw new InvalidDataException("Scan saved by a newer Warren");
        return archive;
    }

    /// <summary>Saved scans, newest first.</summary>
    public static List<Entry> Entries()
    {
        if (!Directory.Exists(Folder)) return new();
        var result = new List<Entry>();
        foreach (var path in Directory.EnumerateFiles(Folder, "*" + FileExtension))
        {
            try
            {
                var summary = JsonSerializer.Deserialize<ScanArchive.Summary>(File.ReadAllText(SummaryPath(path)), Json);
                if (summary is not null) result.Add(new Entry(path, summary));
            }
            catch (Exception) { /* a damaged or half-written summary: skip it */ }
        }
        return result.OrderByDescending(e => e.Summary.Date).ToList();
    }

    /// <summary>Keeps the newest <paramref name="count"/> scans and deletes the rest.</summary>
    public static void Prune(int count)
    {
        foreach (var entry in Entries().Skip(Math.Max(0, count))) Delete(entry.Path);
    }

    public static void Delete(string path)
    {
        try { File.Delete(path); } catch (Exception) { }
        try { File.Delete(SummaryPath(path)); } catch (Exception) { }
    }

    public static void DeleteAll()
    {
        foreach (var entry in Entries()) Delete(entry.Path);
    }

    static string SummaryPath(string path) => System.IO.Path.ChangeExtension(path, ".summary.json");
}
