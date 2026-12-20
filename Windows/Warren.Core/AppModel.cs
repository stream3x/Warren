namespace Warren;

/// <summary>A row in the sidebar, or a suggestion shown in the map and list.</summary>
public sealed record SidebarItem(SidebarItem.Kinds Kind, CleanupGroup? Group = null, string? SuggestionId = null)
{
    public enum Kinds { All, LargeFiles, OldFiles, Worktrees, Group, Blocked, NotVisible, Suggestion }

    public static readonly SidebarItem All = new(Kinds.All);
    public static readonly SidebarItem LargeFiles = new(Kinds.LargeFiles);
    public static readonly SidebarItem OldFiles = new(Kinds.OldFiles);
    public static readonly SidebarItem Worktrees = new(Kinds.Worktrees);
    public static readonly SidebarItem Blocked = new(Kinds.Blocked);
    public static readonly SidebarItem NotVisible = new(Kinds.NotVisible);
    public static SidebarItem ForGroup(CleanupGroup g) => new(Kinds.Group, g);
    public static SidebarItem ForSuggestion(string id) => new(Kinds.Suggestion, null, id);

    public string Title => Kind switch
    {
        Kinds.All => L.T("Everything"),
        Kinds.LargeFiles => L.T("Large files"),
        Kinds.OldFiles => AppModel.UnusedTitle(Settings.UnusedMonths),
        Kinds.Worktrees => L.T("Worktrees"),
        Kinds.Group => Group!.Value.Title(),
        Kinds.Blocked => L.T("Folders blocked"),
        Kinds.NotVisible => L.T("Not visible to scan"),
        _ => L.T("Suggestion"),
    };
}

[Flags]
public enum ModelChange
{
    None = 0,
    /// <summary>A new tree, or items moved to the Recycle Bin: totals, suggestions and sidebar.</summary>
    Tree = 1,
    /// <summary>The list's items (and the map, which draws the same scope).</summary>
    List = 2,
    Selection = 4,
    /// <summary>Scanning, progress, status message, locked items.</summary>
    Status = 8,
    Focus = 16,
    SavedScans = 32,
    Sidebar = 64,
    Suggestions = 128,
    All = 0xFFFF,
}

/// <summary>
/// The app's state: the scan on screen, where the map is, what's selected, saved scans.
/// Changed only on the UI thread; background work posts back through <see cref="post"/>.
/// </summary>
public sealed class AppModel
{
    readonly IPlatform platform;
    readonly Action<Action> post;
    readonly Classifier classifier;

    /// <summary>Raised after every change, with what changed.</summary>
    public event Action<ModelChange>? Changed;

    /// <summary>Asks "This file or folder was not found" with a Rescan button. Set by the window.</summary>
    public event Action<string>? ItemMissing;

    public AppModel(IPlatform platform, Action<Action> post, Classifier? classifier = null, string? scanRoot = null)
    {
        this.platform = platform;
        this.post = post;
        this.classifier = classifier ?? new Classifier();
        ScanRoot = scanRoot ?? Scanner.DefaultRoot;
        Volume = VolumeInfo.Current(ScanRoot);
        IsElevated = platform.IsElevated;
        hiddenSuggestionIds = new HashSet<string>(Settings.Get(Settings.HiddenSuggestionsKey, Array.Empty<string>()));
        ShowsSuggestions = true;
    }

    void Notify(ModelChange change) => Changed?.Invoke(change);

    /// <summary>Settings › General: what counts as a large file.</summary>
    public static long LargeFileThreshold => Settings.LargeFileSize;
    public static int UnusedMonths => Settings.UnusedMonths;

    public string ScanRoot { get; }
    public string CurrentUser => classifier.CurrentUser;
    public string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public ScanNode? Root { get; private set; }

    ScanNode? focus;
    public ScanNode? Focus
    {
        get => focus;
        set
        {
            var old = focus;
            focus = value;
            // Remember where we were for Back, unless Back or Forward is what moved us.
            if (!isMovingThroughHistory && old is not null && !ReferenceEquals(old, value))
            {
                backStack.Add(old);
                if (backStack.Count > 100) backStack.RemoveAt(0);
                forwardStack.Clear();
            }
            RefreshList();
            Notify(ModelChange.Focus | ModelChange.List);
        }
    }

    // MARK: - History

    readonly List<ScanNode> backStack = new();
    readonly List<ScanNode> forwardStack = new();
    bool isMovingThroughHistory;

    public bool CanGoBack => backStack.Count > 0;
    public bool CanGoForward => forwardStack.Count > 0;
    public bool CanGoUp => Focus?.Parent is not null;

    public void GoBack()
    {
        if (backStack.Count == 0) return;
        var target = backStack[^1];
        backStack.RemoveAt(backStack.Count - 1);
        if (Focus is not null) forwardStack.Add(Focus);
        MoveTo(target);
    }

    public void GoForward()
    {
        if (forwardStack.Count == 0) return;
        var target = forwardStack[^1];
        forwardStack.RemoveAt(forwardStack.Count - 1);
        if (Focus is not null) backStack.Add(Focus);
        MoveTo(target);
    }

    void MoveTo(ScanNode node)
    {
        if (!CheckStillExists(node)) return;
        isMovingThroughHistory = true;
        try
        {
            // History is about folders on the map; leave a group or suggestion view to show it.
            if (SidebarSelection != SidebarItem.All) SetSidebarSelection(SidebarItem.All, resetFocus: false);
            Focus = node;
        }
        finally { isMovingThroughHistory = false; }
    }

    /// <summary>Drops history entries that are no longer on disk (moved to the Recycle Bin) or from an old scan.</summary>
    void PruneHistory()
    {
        if (Root is not { } root) { backStack.Clear(); forwardStack.Clear(); return; }
        bool IsLive(ScanNode n) => ReferenceEquals(n, root) || ReferenceEquals(n.Root, root);
        backStack.RemoveAll(n => !IsLive(n));
        forwardStack.RemoveAll(n => !IsLive(n));
    }

    SidebarItem sidebarSelection = SidebarItem.All;
    public SidebarItem SidebarSelection
    {
        get => sidebarSelection;
        set => SetSidebarSelection(value, resetFocus: true);
    }

    void SetSidebarSelection(SidebarItem value, bool resetFocus)
    {
        sidebarSelection = value;
        // Picking a group or a suggestion starts its map from the top, showing its items.
        if (resetFocus && (HighlightedGroup is not null || ShownSuggestion is not null) && !ReferenceEquals(Focus, Root))
        {
            Focus = Root;
        }
        RefreshList();
        Notify(ModelChange.Sidebar | ModelChange.List);
    }

    public List<ScanNode> ListItems { get; private set; } = new();
    public Dictionary<SidebarItem, long> Totals { get; private set; } = new();
    public List<Suggestion> Suggestions { get; private set; } = new();

    // MARK: - Suggestions

    HashSet<string> hiddenSuggestionIds;
    /// <summary>Suggestions the person hid, by id. Kept between launches.</summary>
    public IReadOnlySet<string> HiddenSuggestionIds => hiddenSuggestionIds;

    void SaveHidden()
    {
        Settings.Set(Settings.HiddenSuggestionsKey, hiddenSuggestionIds.Order().ToArray());
        Notify(ModelChange.Suggestions);
    }

    public IEnumerable<Suggestion> VisibleSuggestions => Suggestions.Where(s => !hiddenSuggestionIds.Contains(s.Id));
    public IEnumerable<Suggestion> HiddenSuggestions => Suggestions.Where(s => hiddenSuggestionIds.Contains(s.Id));

    public void HideSuggestion(string id)
    {
        hiddenSuggestionIds.Add(id);
        if (SidebarSelection == SidebarItem.ForSuggestion(id)) SidebarSelection = SidebarItem.All;
        SaveHidden();
    }

    public void RestoreSuggestion(string id)
    {
        hiddenSuggestionIds.Remove(id);
        SaveHidden();
    }

    public void RestoreAllSuggestions()
    {
        hiddenSuggestionIds.Clear();
        SaveHidden();
    }

    bool showsSuggestions;
    public bool ShowsSuggestions
    {
        get => showsSuggestions;
        set { showsSuggestions = value; Notify(ModelChange.Suggestions); }
    }

    // MARK: - State

    public bool IsScanning { get; private set; }
    public ScanProgress Progress { get; private set; }
    public List<string> Unreadable { get; private set; } = new();
    public VolumeInfo? Volume { get; private set; }
    public bool IsElevated { get; private set; }
    public DateTime? ScannedAt { get; private set; }

    readonly Dictionary<ScanNode, ScanNode> selection = new(ReferenceEqualityComparer.Instance);

    string? statusMessage;
    public string? StatusMessage
    {
        get => statusMessage;
        set { statusMessage = value; Notify(ModelChange.Status); }
    }

    CancellationTokenSource? scanCancel;

    // MARK: - Scanning

    public void StartScan()
    {
        if (IsScanning) return;
        IsScanning = true;
        statusMessage = null;
        LockedItems = new();
        Progress = default;
        selection.Clear();
        RefreshPermissions();
        Notify(ModelChange.Status | ModelChange.Selection);

        var cancel = new CancellationTokenSource();
        scanCancel = cancel;
        long lastPosted = 0;
        var scanner = new Scanner(update =>
        {
            // Progress arrives from scanning threads; show at most a few updates a second.
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref lastPosted) < 100 && update.CurrentPath.Length > 0) return;
            Interlocked.Exchange(ref lastPosted, now);
            post(() =>
            {
                if (!ReferenceEquals(scanCancel, cancel)) return;
                Progress = update;
                Notify(ModelChange.Status);
            });
        }, classifier);

        Task.Run(async () =>
        {
            try
            {
                var (tree, unreadable) = await scanner.ScanAsync(ScanRoot, cancel.Token);
                post(() =>
                {
                    if (cancel.IsCancellationRequested || !ReferenceEquals(scanCancel, cancel)) return;
                    IsScanning = false;
                    Show(tree, unreadable, DateTime.Now, savedAt: null);
                    SaveCurrentScan();
                    // Something was cleaned up while the scan ran, maybe after it passed that folder.
                    RescanPending();
                });
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                post(() =>
                {
                    if (!ReferenceEquals(scanCancel, cancel)) return;
                    IsScanning = false;
                    StatusMessage = L.T("The scan stopped: %@", e.Message);
                    RescanPending();
                });
            }
        });
    }

    public void StopScan()
    {
        scanCancel?.Cancel();
        scanCancel = null;
        IsScanning = false;
        Notify(ModelChange.Status);
        RescanPending();
    }

    // MARK: - Rescanning after a cleanup

    /// <summary>Folders being scanned again after a cleanup.</summary>
    readonly HashSet<string> rescanningPaths = new();
    /// <summary>Cleaned up during a scan that may have passed them already; scanned again when it ends.</summary>
    readonly HashSet<string> pendingPaths = new();
    /// <summary>When a folder was last scanned on its own. Others: <see cref="ScannedAt"/>.</summary>
    readonly Dictionary<string, DateTime> rescannedAt = new();

    public bool IsRescanningAnything => rescanningPaths.Count > 0;
    public bool IsRescanning(Suggestion s) => Places(s).Any(n => rescanningPaths.Contains(n.Path));

    /// <summary>The folders and files that change when a suggestion is followed outside Warren.</summary>
    public List<ScanNode> Places(Suggestion s)
    {
        if (Root is not { } root) return new();
        var places = s.Group switch
        {
            // "System" is most of Windows; these cards are about a few folders in it.
            CleanupGroup.System => s.Items,
            { } group => TreeQueries.GroupRoots(group, root),
            null => s.Items.Select(n => n.Parent).OfType<ScanNode>(),
        };
        return places.Where(n => !n.IsAggregate && !ReferenceEquals(n, root)).Distinct().ToList();
    }

    /// <summary>Free space right now, to compare with after a cleanup.</summary>
    public long? CurrentFreeSpace()
    {
        RefreshVolume();
        return Volume?.Available;
    }

    void RefreshVolume()
    {
        var now = VolumeInfo.Current(ScanRoot);
        if (now == Volume) return;
        Volume = now;
        // The header and sidebar show it and redraw for the tree.
        Notify(ModelChange.Tree);
    }

    public void Rescan(Suggestion s, long? freedSince = null) => Rescan(Places(s).Select(n => n.Path), freedSince);

    void RescanPending()
    {
        if (IsScanning || pendingPaths.Count == 0) return;
        var paths = pendingPaths.ToList();
        pendingPaths.Clear();
        Rescan(paths);
    }

    static bool Overlaps(string a, string b) => a == b || IsInside(a, b) || IsInside(b, a);
    static bool IsInside(string path, string folder) => path.StartsWith(Scanner.Join(folder, ""), StringComparison.Ordinal);

    /// <summary>
    /// Scans only these folders and files again and updates the map, suggestions and free space.
    /// With <paramref name="freedSince"/> (the free space earlier), also says how much was freed.
    /// </summary>
    public void Rescan(IEnumerable<string> paths, long? freedSince = null)
    {
        RefreshVolume();
        if (Root is not { } root) return;
        var wanted = paths.ToHashSet();
        if (IsScanning) { pendingPaths.UnionWith(wanted); return; }
        var targets = new List<(string Path, Classification Inherited, bool AtTop)>();
        foreach (var path in wanted)
        {
            // Being scanned now, perhaps from before this change: again afterwards.
            if (rescanningPaths.Any(p => Overlaps(p, path))) { pendingPaths.Add(path); continue; }
            // Inside another one on the list, which covers it.
            if (wanted.Any(p => IsInside(path, p))) continue;
            if (TreeQueries.At(TreeQueries.ParentPath(path), root) is { IsDirectory: true } parent)
                targets.Add((path, parent.Classification, ReferenceEquals(parent, root)));
        }
        if (targets.Count == 0) return;
        rescanningPaths.UnionWith(targets.Select(t => t.Path));
        Notify(ModelChange.Suggestions);

        var started = DateTime.Now;
        Task.Run(() =>
        {
            var results = targets.Select(t =>
            {
                try { return (t.Path, Result: new Scanner(_ => { }, classifier).Rescan(t.Path, t.Inherited, t.AtTop)); }
                catch (Exception) { return (t.Path, Result: (Scanner.RescanOutcome.Unknown, null, new List<string>())); }
            }).ToList();
            post(() =>
            {
                rescanningPaths.ExceptWith(targets.Select(t => t.Path));
                Volume = VolumeInfo.Current(ScanRoot);
                // A full scan replaced the tree meanwhile: it's newer than these results.
                if (ReferenceEquals(Root, root))
                {
                    foreach (var (path, (outcome, node, blocked)) in results)
                    {
                        rescannedAt[path] = started;
                        if (outcome != Scanner.RescanOutcome.Unknown) Replace(path, node, blocked);
                    }
                    FinishRescan(root);
                    if (freedSince is { } before && Volume is { } v && v.Available > before)
                        statusMessage = L.T("%@ freed now.", Bytes.Format(v.Available - before));
                }
                Notify(ModelChange.All & ~ModelChange.SavedScans);
                RescanPending();
            });
        });
    }

    /// <summary>Swaps an item in the tree for its newly scanned self, or takes it out when it's gone (null).</summary>
    void Replace(string path, ScanNode? node, List<string> blocked)
    {
        if (Root is not { } root || TreeQueries.At(TreeQueries.ParentPath(path), root) is not { } parent) return;
        var old = TreeQueries.At(path, root);
        // Scanned with an administrator's rights earlier and closed to us now: that isn't freed space.
        if (node is { IsUnreadable: true } && old is { IsUnreadable: false }) return;
        Unreadable = Unreadable.Where(p => p != path && !IsInside(p, path)).Concat(blocked).ToList();
        old?.RemoveFromParent();
        if (node is not null) parent.Attach(node);
    }

    /// <summary>Points the map, selection and history at the new nodes, then rebuilds everything shown.</summary>
    void FinishRescan(ScanNode root)
    {
        ScanNode? Current(ScanNode n) => ReferenceEquals(n.Root, root) ? n
            : TreeQueries.At(n.Path, root) is { } now && now.IsDirectory == n.IsDirectory ? now : null;

        var selected = selection.Keys.Select(Current).OfType<ScanNode>().Where(CanSelect).ToList();
        selection.Clear();
        foreach (var n in selected) selection[n] = n;
        LockedItems = LockedItems.Select(Current).OfType<ScanNode>().ToList();
        foreach (var stack in new[] { backStack, forwardStack })
        {
            var live = stack.Select(Current).OfType<ScanNode>().ToList();
            stack.Clear();
            stack.AddRange(live);
        }
        if (focus is { } shown && !ReferenceEquals(shown.Root, root))
        {
            // The folder shown was scanned again: stay in it, or in the nearest one still there.
            var path = shown.Path;
            var place = TreeQueries.At(path, root);
            while (place is not { IsDirectory: true } && path.Length > 0)
            {
                path = TreeQueries.ParentPath(path);
                place = TreeQueries.At(path, root);
            }
            focus = place ?? root;
        }
        RecomputeTotals();
        if (SidebarSelection.Kind == SidebarItem.Kinds.Suggestion && ShownSuggestion is null)
        {
            sidebarSelection = SidebarItem.All;
            RefreshList();
        }
        SaveCurrentScan();
    }

    /// <summary>
    /// Back in Warren: free space may have changed, and so may the folders whose cleanup happens
    /// elsewhere (emptying the Recycle Bin, deleting a backup). Only changed ones are scanned.
    /// </summary>
    public void RefreshAfterReturning()
    {
        RefreshVolume();
        if (ScannedAt is not { } scannedAt || IsScanning) return;
        bool Changed(ScanNode n, DateTime since) => platform.IsMissing(n.Path) || File.GetLastWriteTime(n.Path) > since;
        var changed = Suggestions.Where(s => !s.IsSelectable).SelectMany(Places).Distinct().Where(n =>
        {
            var since = rescannedAt.GetValueOrDefault(n.Path, scannedAt);
            // Emptying the bin changes the folders in it (one per account, or "files"), not the bin itself.
            return Changed(n, since) || (n.Group == CleanupGroup.Trash && n.Children.Any(c => c.IsDirectory && Changed(c, since)));
        }).Select(n => n.Path).ToList();
        if (changed.Count > 0) Rescan(changed);
    }

    /// <summary>Puts a scan on screen, fresh or loaded from disk.</summary>
    void Show(ScanNode tree, List<string> unreadable, DateTime scannedAt, string? savedAt)
    {
        Root = tree;
        Unreadable = unreadable;
        ScannedAt = scannedAt;
        OpenedScanPath = savedAt;
        Volume = VolumeInfo.Current(ScanRoot);
        selection.Clear();
        sidebarSelection = SidebarItem.All;
        isMovingThroughHistory = true;
        try { Focus = tree; } finally { isMovingThroughHistory = false; }
        backStack.Clear();
        forwardStack.Clear();
        rescannedAt.Clear();
        RecomputeTotals();
        Notify(ModelChange.All);
    }

    // MARK: - Saved scans

    /// <summary>The saved scan on screen, when it was opened from disk rather than scanned this session.</summary>
    public string? OpenedScanPath { get; private set; }
    /// <summary>Where the scan on screen is saved; updated after Move to Recycle Bin so the saved copy matches.</summary>
    public string? CurrentScanPath { get; private set; }
    public List<ScanStore.Entry> SavedScans { get; private set; } = new();
    public bool IsOpeningScan { get; private set; }

    /// <summary>True while showing a scan from an earlier session: what's on disk may have changed.</summary>
    public bool IsShowingSavedScan => OpenedScanPath is not null;

    public static int KeepsScans => Settings.KeptScans;

    public void RefreshSavedScans()
    {
        SavedScans = ScanStore.Entries();
        Notify(ModelChange.SavedScans);
    }

    /// <summary>Saves the scan on screen in the background, replacing its earlier copy.</summary>
    public void SaveCurrentScan()
    {
        if (Root is not { } root || ScannedAt is not { } scannedAt || KeepsScans <= 0) return;
        var archive = new ScanArchive(root, scannedAt, Unreadable);
        int keep = KeepsScans;
        Task.Run(() =>
        {
            string? path = null;
            try { path = ScanStore.Save(archive); } catch (Exception) { }
            ScanStore.Prune(keep);
            var entries = ScanStore.Entries();
            post(() =>
            {
                CurrentScanPath = path;
                SavedScans = entries;
                Notify(ModelChange.SavedScans);
            });
        });
    }

    /// <summary>Opens a saved scan. Reading a large scan takes a moment, so it happens in the background.</summary>
    public void OpenSavedScan(ScanStore.Entry entry)
    {
        if (IsScanning || IsOpeningScan) return;
        IsOpeningScan = true;
        Notify(ModelChange.Status);
        Task.Run(() =>
        {
            ScanArchive? archive = null;
            ScanNode? tree = null;
            try
            {
                archive = ScanStore.Load(entry.Path);
                tree = archive.MakeTree(classifier);
            }
            catch (Exception) { }
            post(() =>
            {
                IsOpeningScan = false;
                if (archive is null || tree is null)
                {
                    StatusMessage = L.T("That saved scan couldn't be opened.");
                    return;
                }
                // A new scan finished while this one loaded: keep the newer one on screen.
                if (Root is not null && OpenedScanPath is null && (ScannedAt ?? DateTime.MinValue) > archive.Date)
                {
                    Notify(ModelChange.Status);
                    return;
                }
                Show(tree, archive.Unreadable, archive.Date, entry.Path);
                CurrentScanPath = entry.Path;
                Notify(ModelChange.SavedScans);
            });
        });
    }

    /// <summary>At launch: show the newest saved scan, if Settings allows it.</summary>
    public void OpenLatestSavedScan()
    {
        RefreshSavedScans();
        if (Root is not null || !Settings.OpenLastScan || SavedScans.Count == 0) return;
        OpenSavedScan(SavedScans[0]);
    }

    public void DeleteAllSavedScans()
    {
        ScanStore.DeleteAll();
        CurrentScanPath = null;
        RefreshSavedScans();
    }

    /// <summary>
    /// Set by clicks on the map just before they change the focus, so the map zooms for those and
    /// not for keyboard or menu navigation. It lapses on its own.
    /// </summary>
    public bool AnimatesNextZoom
    {
        get => DateTime.UtcNow < zoomClickDeadline;
        set => zoomClickDeadline = value ? DateTime.UtcNow.AddSeconds(0.5) : DateTime.MinValue;
    }
    DateTime zoomClickDeadline = DateTime.MinValue;

    // MARK: - Missing items

    /// <summary>False (and the "not found" message shown) when the item was moved or deleted since the scan.</summary>
    public bool CheckStillExists(ScanNode node)
    {
        if (!platform.IsMissing(node.Path)) return true;
        ItemMissing?.Invoke(node.IsAggregate ? node.Parent?.Name ?? node.Name : node.Name);
        return false;
    }

    public void RefreshPermissions()
    {
        IsElevated = platform.IsElevated;
    }

    /// <summary>
    /// Space the scan could not see: used space minus what was scanned. Covers restore points,
    /// NTFS's own records, and folders Windows blocked.
    /// </summary>
    public long UnaccountedBytes => Volume is { } v && Root is { } r ? Math.Max(0, v.Used - r.Size) : 0;

    // MARK: - Navigation

    public void ZoomInto(ScanNode node)
    {
        if (!node.IsDirectory || node.Children.Count == 0 || !CheckStillExists(node)) return;
        Focus = node;
    }

    /// <summary>A node for the item list to select, set by the map's "Show in List".</summary>
    public ScanNode? RevealedNode { get; private set; }
    public event Action<ScanNode>? Revealed;

    /// <summary>Lists the node's folder and selects the node in the list.</summary>
    public void ShowInList(ScanNode node)
    {
        if (!CheckStillExists(node)) return;
        SetSidebarSelection(SidebarItem.All, resetFocus: false);
        Focus = node.Parent ?? Root;
        RevealedNode = node;
        Revealed?.Invoke(node);
    }

    public void ZoomOut()
    {
        if (Focus?.Parent is not { } parent) return;
        // While a group or suggestion is shown, stepping out of one of its items goes back to its map.
        bool leavesGroup = HighlightedGroup is { } g && parent.Group != g;
        bool isScoped = HighlightedGroup is not null || ShownSuggestion is not null;
        if (isScoped && (leavesGroup || ListItems.Any(n => ReferenceEquals(n, Focus))))
            Focus = Root;
        else
            Focus = parent;
    }

    public void GoToTop()
    {
        SetSidebarSelection(SidebarItem.All, resetFocus: false);
        Focus = Root;
    }

    public List<ScanNode> Breadcrumb
    {
        get
        {
            if (Focus is null) return new();
            var list = Focus.Ancestors.Reverse().ToList();
            list.Add(Focus);
            return list;
        }
    }

    /// <summary>Folders the scan couldn't read, sorted by why.</summary>
    public List<BlockedSection> BlockedSections => BlockedFolders.Sections(Unreadable, CurrentUser, IsElevated);

    public CleanupGroup? HighlightedGroup => SidebarSelection.Kind == SidebarItem.Kinds.Group ? SidebarSelection.Group : null;

    /// <summary>The suggestion whose items the map and list show, when one was picked in the panel.</summary>
    public Suggestion? ShownSuggestion => SidebarSelection.Kind == SidebarItem.Kinds.Suggestion
        ? Suggestions.FirstOrDefault(s => s.Id == SidebarSelection.SuggestionId)
        : null;

    /// <summary>
    /// What the map shows instead of the drive's top level: a picked group's or suggestion's items,
    /// while the map isn't zoomed into a folder. Null means the map shows the focus.
    /// </summary>
    public (string Title, long Size)? MapScope
    {
        get
        {
            if (Focus is not null && !ReferenceEquals(Focus, Root)) return null;
            if (HighlightedGroup is { } g) return (g.Title(), Totals.GetValueOrDefault(SidebarItem.ForGroup(g)));
            if (ShownSuggestion is { } s) return (s.Title, s.Size);
            return null;
        }
    }

    // MARK: - Lists

    public const int MaxSearchResults = 1_000;

    string searchQuery = "";
    /// <summary>Text in the search field. While it's set, the list shows matches from the whole scan.</summary>
    public string SearchQuery
    {
        get => searchQuery;
        set
        {
            if (searchQuery == value) return;
            searchQuery = value;
            RefreshList();
            Notify(ModelChange.List);
        }
    }

    public bool IsSearching => SearchQuery.Trim().Length >= 2;

    /// <summary>The sidebar row for files nobody opened lately, worded for the chosen period.</summary>
    public static string UnusedTitle(int months) => months switch
    {
        < 12 => L.T("Unused for 6 months"),
        12 => L.T("Unused for a year"),
        _ => L.T("Unused for 2 years"),
    };

    /// <summary>Settings changed what counts as large or unused: rebuild the lists and suggestions.</summary>
    public void SettingsChanged()
    {
        RecomputeTotals();
        Notify(ModelChange.Tree | ModelChange.List | ModelChange.Suggestions | ModelChange.Sidebar);
    }

    public void RefreshList()
    {
        if (Root is not { } root) { ListItems = new(); return; }
        if (IsSearching)
        {
            ListItems = TreeQueries.Search(SearchQuery, root, MaxSearchResults);
            return;
        }
        ListItems = SidebarSelection.Kind switch
        {
            SidebarItem.Kinds.All => new List<ScanNode>((Focus ?? root).Children),
            SidebarItem.Kinds.Group => TreeQueries.GroupItems(SidebarSelection.Group!.Value, root),
            SidebarItem.Kinds.Blocked or SidebarItem.Kinds.NotVisible => new(),
            SidebarItem.Kinds.Suggestion => (ShownSuggestion?.Items ?? new()).OrderByDescending(n => n.Size).ToList(),
            SidebarItem.Kinds.LargeFiles => TreeQueries.Files(root, n => n.Size >= LargeFileThreshold),
            SidebarItem.Kinds.OldFiles => TreeQueries.OldFiles(root, UnusedMonths, DateTime.Now),
            SidebarItem.Kinds.Worktrees => TreeQueries.Worktrees(root),
            _ => new(),
        };
    }

    /// <summary>Sidebar order: largest group first, groups with nothing in them last.</summary>
    public List<CleanupGroup> SortedGroups
    {
        get
        {
            if (Root is null) return GroupInfo.All.ToList();
            return GroupInfo.All
                .Select((g, i) => (g, i))
                .OrderByDescending(p => Totals.GetValueOrDefault(SidebarItem.ForGroup(p.g)))
                .ThenBy(p => p.i)
                .Select(p => p.g)
                .ToList();
        }
    }

    /// <summary>True when other accounts' folders were blocked, so their total means nothing.</summary>
    public bool OtherAccountsUnreadable =>
        BlockedSections.Any(s => s.Reason == BlockedReason.OtherAccounts)
        || (!IsElevated && Unreadable.Any(p => BlockedFolders.Reason(p, CurrentUser, true) == BlockedReason.OtherAccounts));

    readonly Dictionary<ScanNode, (CleanupGroup, Safety)> makeupCache = new(ReferenceEqualityComparer.Instance);

    /// <summary>What most of a folder's bytes are, by group and by safety. Cached until the next scan.</summary>
    public (CleanupGroup Group, Safety Safety) Makeup(ScanNode node)
    {
        if (!node.IsDirectory || node.Children.Count == 0) return (node.Group, node.Safety);
        if (makeupCache.TryGetValue(node, out var cached)) return cached;
        var makeup = TreeQueries.Makeup(node);
        makeupCache[node] = makeup;
        return makeup;
    }

    void RecomputeTotals()
    {
        makeupCache.Clear();
        if (Root is not { } root) { Totals = new(); return; }
        var result = new Dictionary<SidebarItem, long> { [SidebarItem.All] = root.Size };
        foreach (var (group, total) in TreeQueries.GroupTotals(root)) result[SidebarItem.ForGroup(group)] = total;
        result[SidebarItem.LargeFiles] = TreeQueries.Files(root, n => n.Size >= LargeFileThreshold).Sum(n => n.Size);
        result[SidebarItem.OldFiles] = TreeQueries.OldFiles(root, UnusedMonths, DateTime.Now).Sum(n => n.Size);
        result[SidebarItem.Worktrees] = TreeQueries.Worktrees(root).Sum(n => n.Size);
        Totals = result;
        Suggestions = Suggestion.Make(root, CanSelect, DateTime.Now, Home, LargeFileThreshold, UnusedMonths);
        RefreshList();
    }

    // MARK: - Selection

    public bool CanSelect(ScanNode node)
    {
        if (node.Parent is null || node.IsAggregate || node.IsUnreadable) return false;
        if (node.Safety == Safety.Managed) return false;
        return node.Group is not (CleanupGroup.OtherUsers or CleanupGroup.System);
    }

    public bool IsSelected(ScanNode node) => selection.ContainsKey(node);

    public void SetSelected(ScanNode node, bool selected) => SetSelected([node], selected);

    public void SetSelected(IEnumerable<ScanNode> nodes, bool selected)
    {
        foreach (var node in nodes)
        {
            if (selected && CanSelect(node)) selection[node] = node;
            else selection.Remove(node);
        }
        Notify(ModelChange.Selection);
    }

    public void ClearSelection()
    {
        selection.Clear();
        Notify(ModelChange.Selection);
    }

    public bool AreAllSelected(IReadOnlyCollection<ScanNode> nodes) => nodes.Count > 0 && nodes.All(IsSelected);

    /// <summary>Selects every node, or clears them all if they are already selected.</summary>
    public void ToggleSelection(IReadOnlyCollection<ScanNode> nodes) => SetSelected(nodes, !AreAllSelected(nodes));

    /// <summary>Selected nodes, minus any whose ancestor is also selected (recycling the parent covers them).</summary>
    public List<ScanNode> EffectiveSelection =>
        selection.Keys.Where(n => !n.Ancestors.Any(selection.ContainsKey)).OrderByDescending(n => n.Size).ToList();

    public long SelectionSize => EffectiveSelection.Sum(n => n.Size);

    // MARK: - Actions

    /// <summary>False (and the "not found" message shown) when something selected is no longer on disk.</summary>
    public bool SelectionStillExists()
    {
        var missing = EffectiveSelection.FirstOrDefault(n => platform.IsMissing(n.Path));
        if (missing is null) return true;
        ItemMissing?.Invoke(missing.Name);
        return false;
    }

    /// <summary>Moves the selection to the Recycle Bin. Nothing is deleted permanently.</summary>
    public void MoveSelectionToRecycleBin()
    {
        // Something selected may be gone already (saved scans can be old): say so and change nothing.
        if (!SelectionStillExists()) return;
        long before = Volume?.Available ?? 0;
        var moved = new List<string>();
        var locked = new List<ScanNode>();
        var failures = new List<string>();

        foreach (var node in EffectiveSelection)
        {
            switch (platform.Recycle(node.Path, node.Size))
            {
                case RecycleOutcome.Moved:
                    node.RemoveFromParent();
                    moved.Add(node.Path);
                    break;
                case RecycleOutcome.NeedsAdministrator:
                    // Items owned by the system or another account: Windows needs an administrator's OK.
                    locked.Add(node);
                    break;
                default:
                    failures.Add(node.Name);
                    break;
            }
        }

        selection.Clear();
        LockedItems = locked;
        FinishRecycling(moved, before, failures);
    }

    /// <summary>Items the last Move to Recycle Bin couldn't move without an administrator.</summary>
    public List<ScanNode> LockedItems { get; private set; } = new();
    public bool IsMovingAsAdministrator { get; private set; }

    /// <summary>
    /// Moves <see cref="LockedItems"/> to the Recycle Bin from a copy of Warren running as
    /// administrator. Windows asks the person first, as it does for any change that needs it.
    /// </summary>
    public void MoveLockedItemsAsAdministrator()
    {
        var items = LockedItems;
        if (items.Count == 0 || IsMovingAsAdministrator) return;
        IsMovingAsAdministrator = true;
        Notify(ModelChange.Status);
        long before = Volume?.Available ?? 0;
        var paths = items.Select(n => (n.Path, n.Size)).ToList();
        Task.Run(() =>
        {
            try { platform.RecycleAsAdministrator(paths); } catch (Exception) { }
            post(() =>
            {
                IsMovingAsAdministrator = false;
                // Whatever is gone now was moved; the rest stays (the person said no, or it failed).
                var moved = new List<string>();
                var left = new List<ScanNode>();
                foreach (var node in items)
                {
                    if (platform.IsMissing(node.Path)) { node.RemoveFromParent(); moved.Add(node.Path); }
                    else left.Add(node);
                }
                LockedItems = left;
                FinishRecycling(moved, before, new());
            });
        });
    }

    void FinishRecycling(List<string> paths, long before, List<string> failures)
    {
        int moved = paths.Count;
        Volume = VolumeInfo.Current(ScanRoot);
        if (moved > 0)
        {
            if (Focus is { } f && !ReferenceEquals(f, Root) && !ReferenceEquals(f.Root, Root))
            {
                isMovingThroughHistory = true;
                try { Focus = Root; } finally { isMovingThroughHistory = false; }
            }
            PruneHistory();
            RecomputeTotals();
            SaveCurrentScan();
        }
        var parts = new List<string>();
        if (moved > 0)
        {
            parts.Add(L.T("Moved %lld items to the Recycle Bin.", moved));
            long freed = Math.Max(0, (Volume?.Available ?? 0) - before);
            if (freed > 0) parts.Add(L.T("%@ freed now.", Bytes.Format(freed)));
            parts.Add(L.T("Empty the Recycle Bin to free the rest."));
        }
        if (LockedItems.Count > 0)
            parts.Add(L.T("%lld items belong to the system or another account, so Windows needs an administrator to move them.", LockedItems.Count));
        if (failures.Count > 0)
            parts.Add(L.T("Couldn't move: %@.", ListFormat(failures.Take(3).ToList())));
        statusMessage = parts.Count == 0 ? null : string.Join(" ", parts);
        Notify(ModelChange.All);
        // The Recycle Bin grew, and running apps may already have made their caches again.
        if (moved > 0 && Root is { } root)
            Rescan(paths.Concat(TreeQueries.GroupRoots(CleanupGroup.Trash, root).Select(n => n.Path)).Concat(platform.TrashFolders));
    }

    /// <summary>"a, b and c" in the language in use.</summary>
    public static string ListFormat(IReadOnlyList<string> items) => items.Count switch
    {
        0 => "",
        1 => items[0],
        _ => L.T("%@ and %@", string.Join(L.T(", "), items.Take(items.Count - 1)), items[^1]),
    };

    public void Reveal(ScanNode node)
    {
        if (!CheckStillExists(node)) return;
        platform.Reveal(node.IsAggregate ? node.Path : node.Path);
    }
}
