import AppKit
import Foundation
import Observation

enum SidebarItem: Hashable {
    case all
    case largeFiles
    case oldFiles
    /// Linked git worktrees found anywhere on the disk.
    case worktrees
    case group(CleanupGroup)
    case blocked
    /// Used space the scan couldn't account for, and why.
    case notVisible
    /// One card from the Suggestions panel: exactly the items it would clean up.
    case suggestion(String)

    var title: String {
        switch self {
        case .all: String(localized: "Everything")
        case .largeFiles: String(localized: "Large files")
        case .oldFiles: AppModel.unusedTitle(months: AppModel.unusedMonths)
        case .worktrees: String(localized: "Worktrees")
        case .group(let group): group.title
        case .blocked: String(localized: "Folders blocked")
        case .notVisible: String(localized: "Not visible to scan")
        case .suggestion: String(localized: "Suggestion")
        }
    }

    var symbol: String {
        switch self {
        case .all: "internaldrive"
        case .largeFiles: "doc.badge.arrow.up"
        case .oldFiles: "clock.arrow.circlepath"
        case .worktrees: "arrow.triangle.branch"
        case .group(let group): group.symbol
        case .blocked: "lock"
        case .notVisible: "eye.slash"
        case .suggestion: "lightbulb"
        }
    }
}

@MainActor
@Observable
final class AppModel {
    /// Settings › General: what counts as a large file, and how long unopened counts as unused.
    nonisolated static var largeFileThreshold: Int64 {
        let value = UserDefaults.standard.object(forKey: SettingsKey.largeFileSize) as? Int
        return Int64(value ?? 500_000_000)
    }
    nonisolated static var unusedMonths: Int {
        (UserDefaults.standard.object(forKey: SettingsKey.unusedMonths) as? Int) ?? 12
    }
    static let oldFileThreshold: Int64 = 100_000_000

    var root: ScanNode?
    var focus: ScanNode? {
        didSet {
            // Remember where we were for Back, unless Back or Forward is what moved us.
            if !isMovingThroughHistory, let oldValue, oldValue !== focus {
                backStack.append(oldValue)
                if backStack.count > 100 { backStack.removeFirst() }
                forwardStack.removeAll()
            }
            refreshList()
        }
    }

    // MARK: - History

    private(set) var backStack: [ScanNode] = []
    private(set) var forwardStack: [ScanNode] = []
    @ObservationIgnored private var isMovingThroughHistory = false

    var canGoBack: Bool { !backStack.isEmpty }
    var canGoForward: Bool { !forwardStack.isEmpty }
    var canGoUp: Bool { focus?.parent != nil }

    func goBack() {
        guard let target = backStack.popLast() else { return }
        if let focus { forwardStack.append(focus) }
        move(to: target)
    }

    func goForward() {
        guard let target = forwardStack.popLast() else { return }
        if let focus { backStack.append(focus) }
        move(to: target)
    }

    private func move(to node: ScanNode) {
        guard checkStillExists(node) else { return }
        isMovingThroughHistory = true
        defer { isMovingThroughHistory = false }
        // History is about folders on the map; leave a group or suggestion view to show it.
        if sidebarSelection != .all, sidebarSelection != nil { sidebarSelection = .all }
        focus = node
    }

    /// Drops history entries that are no longer on disk (moved to the Trash) or from an old scan.
    private func pruneHistory() {
        guard let root else { backStack = []; forwardStack = []; return }
        let isLive: (ScanNode) -> Bool = { $0 === root || $0.ancestors.last === root }
        backStack.removeAll { !isLive($0) }
        forwardStack.removeAll { !isLive($0) }
    }
    var sidebarSelection: SidebarItem? = .all {
        didSet {
            // Picking a group or a suggestion starts its map from the top, showing its items.
            if (highlightedGroup != nil || shownSuggestion != nil), focus !== root { focus = root }
            refreshList()
        }
    }
    private(set) var listItems: [ScanNode] = []
    private(set) var totals: [SidebarItem: Int64] = [:]
    private(set) var suggestions: [Suggestion] = []

    /// Suggestions the person hid, by id. Kept between launches.
    var hiddenSuggestionIDs: Set<String> = Set(UserDefaults.standard.stringArray(forKey: "hiddenSuggestions") ?? []) {
        didSet { UserDefaults.standard.set(Array(hiddenSuggestionIDs).sorted(), forKey: "hiddenSuggestions") }
    }

    var visibleSuggestions: [Suggestion] { suggestions.filter { !hiddenSuggestionIDs.contains($0.id) } }
    var hiddenSuggestions: [Suggestion] { suggestions.filter { hiddenSuggestionIDs.contains($0.id) } }

    func hideSuggestion(_ id: String) {
        hiddenSuggestionIDs.insert(id)
        if sidebarSelection == .suggestion(id) { sidebarSelection = .all }
    }
    var showsSuggestions = true

    var isScanning = false
    var progress = ScanProgress()
    var unreadable: [String] = []
    var volume: VolumeInfo? = VolumeInfo.current()
    var hasFullDiskAccess = Permissions.hasFullDiskAccess
    var scannedAt: Date?

    private(set) var selection: [ObjectIdentifier: ScanNode] = [:]
    var statusMessage: String?

    private var scanTask: Task<Void, Never>?

    // MARK: - Scanning

    func startScan() {
        guard !isScanning else { return }
        isScanning = true
        statusMessage = nil
        lockedItems = []
        progress = ScanProgress()
        selection = [:]
        refreshPermissions()

        let scanner = Scanner { [weak self] update in
            Task { @MainActor in self?.progress = update }
        }
        scanTask = Task {
            let (tree, unreadable) = await scanner.scan()
            guard !Task.isCancelled else { self.isScanning = false; return }
            self.isScanning = false
            self.show(tree, unreadable: unreadable, scannedAt: Date(), savedAt: nil)
            self.saveCurrentScan()
            // Something was cleaned up while the scan ran, maybe after it passed that folder.
            self.rescanPending()
        }
    }

    // MARK: - Rescanning after a cleanup

    /// Folders being scanned again after a cleanup, by path.
    private(set) var rescanningPaths: Set<String> = []
    /// Cleaned up during a scan that may have passed them already; scanned again when it ends.
    @ObservationIgnored private var foldersToRescan: [URL] = []
    /// When each instruction card's folders were last scanned, by path. Others: `scannedAt`.
    @ObservationIgnored private var rescannedAt: [String: Date] = [:]

    func isRescanning(_ suggestion: Suggestion) -> Bool {
        folders(of: suggestion).contains { rescanningPaths.contains($0.url.path) }
    }

    /// The folders that change when a suggestion is followed outside Warren.
    func folders(of suggestion: Suggestion) -> [ScanNode] {
        guard let root else { return [] }
        if let group = suggestion.group { return Self.groupRoots(group, in: root).filter(\.isDirectory) }
        var seen = Set<ObjectIdentifier>()
        return suggestion.items.compactMap(\.parent).filter { seen.insert(ObjectIdentifier($0)).inserted }
    }

    /// Free space right now, to compare with after a cleanup.
    func currentFreeSpace() -> Int64? {
        refreshVolume()
        return volume?.available
    }

    private func rescanPending() {
        guard !isScanning, !foldersToRescan.isEmpty else { return }
        let urls = foldersToRescan
        foldersToRescan = []
        rescan(urls)
    }

    func rescan(_ suggestion: Suggestion, freedSince before: Int64? = nil) {
        rescan(folders(of: suggestion).map(\.url), freedSince: before)
    }

    /// Scans only these folders again and updates the map, suggestions and free space.
    /// With `before` (the free space earlier), also says how much was freed.
    func rescan(_ urls: [URL], freedSince before: Int64? = nil) {
        refreshVolume()
        guard let root else { return }
        if isScanning { foldersToRescan += urls; return }
        // A folder inside another one on the list is covered by it.
        let paths = Set(urls.map(\.path))
        // Being scanned now, perhaps from before this change: again afterwards.
        let busy = paths.filter { path in
            rescanningPaths.contains { $0 == path || $0.hasPrefix(path + "/") || path.hasPrefix($0 + "/") }
        }
        foldersToRescan += busy.map { URL(fileURLWithPath: $0) }
        let targets = paths.subtracting(busy).filter { path in
            !paths.contains { path.hasPrefix($0 + "/") }
        }.compactMap { path -> (URL, Classification)? in
            let url = URL(fileURLWithPath: path)
            return Self.folder(at: url.deletingLastPathComponent(), in: root).map { (url, $0.classification) }
        }
        guard !targets.isEmpty else { return }
        rescanningPaths.formUnion(targets.map(\.0.path))

        let rootURL = root.url, started = Date()
        Task.detached(priority: .userInitiated) {
            let results = targets.map { url, inherited in
                (url, Scanner(root: rootURL) { _ in }.rescan(url, inheriting: inherited, root: rootURL))
            }
            await MainActor.run {
                self.rescanningPaths.subtract(targets.map(\.0.path))
                self.refreshVolume()
                defer { self.rescanPending() }
                // A full scan replaced the tree meanwhile: it's newer than these results.
                guard self.root === root else { return }
                for (url, result) in results {
                    self.replaceFolder(at: url, with: result?.0, unreadable: result?.1 ?? [])
                    self.rescannedAt[url.path] = started
                }
                self.finishRescan()
                if let before, let available = self.volume?.available, available > before {
                    self.statusMessage = String(localized: "\((available - before).formattedBytes) freed now.")
                }
            }
        }
    }

    /// Back in Warren: free space may have changed, and so may the folders whose cleanup happens
    /// elsewhere (emptying the Trash in Finder, deleting a backup). Only changed ones are scanned.
    func refreshAfterReturning() {
        refreshVolume()
        guard let scannedAt, !isScanning else { return }
        let changed = suggestions.filter { !$0.kind.isSelectable }.flatMap(folders).filter { node in
            let values = try? FileManager.default.attributesOfItem(atPath: node.url.path)
            guard let modified = values?[.modificationDate] as? Date else { return isGone(node.url) }
            return modified > rescannedAt[node.url.path] ?? scannedAt
        }
        if !changed.isEmpty { rescan(changed.map(\.url)) }
    }

    private func refreshVolume() {
        volume = VolumeInfo.current()
    }

    /// The scanned folder at a real location on disk.
    static func folder(at url: URL, in root: ScanNode) -> ScanNode? {
        node(at: url, isDirectory: true, in: root)
    }

    /// Where a location sits in the tree. macOS lists what's in /System/Volumes/Data under its
    /// short path (/Users/…), while saved scans keep the long one, so accept both.
    private static func namesBelowRoot(_ url: URL, in root: ScanNode) -> [String] {
        let names = url.pathComponents, base = root.url.pathComponents
        return Array(names.dropFirst(names.starts(with: base) ? base.count : 1))
    }

    private static func node(at url: URL, isDirectory: Bool, in root: ScanNode) -> ScanNode? {
        let names = namesBelowRoot(url, in: root)
        var node = root
        for (index, name) in names.enumerated() {
            let wantsFolder = isDirectory || index < names.count - 1
            guard let next = node.children.first(where: {
                $0.name == name && !$0.isAggregate && $0.isDirectory == wantsFolder
            }) else { return nil }
            node = next
        }
        return node
    }

    /// Swaps a folder in the tree for a newly scanned one, or takes it out when it's gone (nil).
    private func replaceFolder(at url: URL, with new: ScanNode?, unreadable blocked: [String]) {
        guard let root, let parent = Self.folder(at: url.deletingLastPathComponent(), in: root) else { return }
        let old = Self.folder(at: url, in: root)
        // Readable when it was scanned and closed to us now: that isn't freed space.
        if let new, new.isUnreadable, let old, !old.isUnreadable { return }
        if let path = old?.path ?? new?.path {
            unreadable.removeAll { $0 == path || $0.hasPrefix(path + "/") }
            unreadable += blocked
        }
        old?.removeFromParent()
        if let new { parent.attach(new) }
    }

    /// Points the map, selection and history at the new nodes, then rebuilds everything shown.
    private func finishRescan() {
        guard let root else { return }
        func current(_ node: ScanNode) -> ScanNode? {
            if node === root || node.ancestors.last === root { return node }
            return Self.node(at: node.url, isDirectory: node.isDirectory, in: root)
        }
        let selected = selection.values.compactMap(current).filter(canSelect)
        selection = Dictionary(selected.map { (ObjectIdentifier($0), $0) }, uniquingKeysWith: { a, _ in a })
        lockedItems = lockedItems.compactMap(current)
        backStack = backStack.compactMap(current)
        forwardStack = forwardStack.compactMap(current)
        recomputeTotals()
        if let focus, current(focus) !== focus {
            // The folder shown was scanned again: stay in it, or in the nearest one still there.
            var url = focus.url
            var place = Self.folder(at: url, in: root)
            while place == nil, !Self.namesBelowRoot(url, in: root).isEmpty {
                url.deleteLastPathComponent()
                place = Self.folder(at: url, in: root)
            }
            isMovingThroughHistory = true
            self.focus = place ?? root
            isMovingThroughHistory = false
        }
        if case .suggestion = sidebarSelection, shownSuggestion == nil { sidebarSelection = .all }
        saveCurrentScan()
    }

    /// Puts a scan on screen, fresh or loaded from disk.
    private func show(_ tree: ScanNode, unreadable: [String], scannedAt: Date, savedAt url: URL?) {
        root = tree
        self.unreadable = unreadable
        self.scannedAt = scannedAt
        openedScanURL = url
        volume = VolumeInfo.current()
        selection = [:]
        sidebarSelection = .all
        focus = tree
        backStack = []
        forwardStack = []
        rescannedAt = [:]
        recomputeTotals()
    }

    // MARK: - Saved scans

    /// The saved scan on screen, when it was opened from disk rather than scanned this session.
    private(set) var openedScanURL: URL?
    /// Where the scan on screen is saved; updated after Move to Trash so the saved copy matches.
    private(set) var currentScanURL: URL?
    private(set) var savedScans: [ScanStore.Entry] = []
    private(set) var isOpeningScan = false

    /// True while showing a scan from an earlier session: what's on disk may have changed.
    var isShowingSavedScan: Bool { openedScanURL != nil }

    nonisolated static var keepsScans: Int {
        (UserDefaults.standard.object(forKey: SettingsKey.keptScans) as? Int) ?? 10
    }

    func refreshSavedScans() {
        savedScans = ScanStore.entries()
    }

    /// Saves the scan on screen in the background, replacing its earlier copy.
    func saveCurrentScan() {
        guard let root, let scannedAt, Self.keepsScans > 0 else { return }
        let archive = ScanArchive(root: root, date: scannedAt, unreadable: unreadable)
        let keep = Self.keepsScans
        Task.detached(priority: .utility) {
            let url = try? ScanStore.save(archive)
            ScanStore.prune(keeping: keep)
            await MainActor.run {
                self.currentScanURL = url
                self.refreshSavedScans()
            }
        }
    }

    /// Opens a saved scan. Reading a large scan takes a moment, so it happens in the background.
    func openSavedScan(_ entry: ScanStore.Entry) {
        guard !isScanning, !isOpeningScan else { return }
        isOpeningScan = true
        Task.detached(priority: .userInitiated) {
            let archive = try? ScanStore.load(entry.url)
            let tree = archive?.makeTree()
            await MainActor.run {
                self.isOpeningScan = false
                guard let archive, let tree else {
                    self.statusMessage = String(localized: "That saved scan couldn't be opened.")
                    return
                }
                // A new scan finished while this one loaded: keep the newer one on screen.
                if self.root != nil, self.openedScanURL == nil, (self.scannedAt ?? .distantPast) > archive.date { return }
                self.show(tree, unreadable: archive.unreadable, scannedAt: archive.date, savedAt: entry.url)
                self.currentScanURL = entry.url
            }
        }
    }

    /// At launch: show the newest saved scan, if Settings allows it.
    func openLatestSavedScan() {
        refreshSavedScans()
        guard root == nil, UserDefaults.standard.object(forKey: SettingsKey.openLastScan) as? Bool ?? true,
              let latest = savedScans.first else { return }
        openSavedScan(latest)
    }

    /// Asks before deleting every saved scan (from the menu or Settings).
    var confirmingDeleteScans = false

    func deleteAllSavedScans() {
        ScanStore.deleteAll()
        currentScanURL = nil
        refreshSavedScans()
    }

    /// Set by clicks on the map just before they change `focus`, so the map zooms for those
    /// and not for keyboard or menu navigation. It lapses on its own, so a click that changes
    /// nothing (a file tile) can't make a later keyboard jump animate.
    var animatesNextZoom: Bool {
        get { Date() < zoomClickDeadline }
        set { zoomClickDeadline = newValue ? Date().addingTimeInterval(0.5) : .distantPast }
    }
    @ObservationIgnored private var zoomClickDeadline = Date.distantPast

    // MARK: - Missing items

    /// Set when an action finds that an item from the scan is no longer on disk.
    var missingItemName: String?

    /// False (and the "not found" message shown) when the item was moved or deleted since the scan.
    func checkStillExists(_ node: ScanNode) -> Bool {
        guard isGone(node.url) else { return true }
        missingItemName = node.isAggregate ? (node.parent?.name ?? node.name) : node.name
        return false
    }

    /// Whether an item is gone from disk. Tests replace it to use made-up paths.
    @ObservationIgnored var isGone: (URL) -> Bool = { AppModel.isMissing($0) }

    /// Only "no such file" counts as missing. An item macOS won't let Warren look at still exists.
    nonisolated static func isMissing(_ url: URL) -> Bool {
        var info = stat()
        if lstat(url.path, &info) == 0 { return false }
        return errno == ENOENT || errno == ENOTDIR
    }

    func stopScan() {
        scanTask?.cancel()
        isScanning = false
        rescanPending()
    }

    func refreshPermissions() {
        hasFullDiskAccess = Permissions.hasFullDiskAccess
    }

    /// Space the scan could not see: used space minus what was scanned.
    /// Covers the read-only system volume, snapshots, and folders macOS blocked.
    var unaccountedBytes: Int64 {
        guard let volume, let root else { return 0 }
        return max(0, volume.used - root.size)
    }

    // MARK: - Navigation

    func zoom(into node: ScanNode) {
        guard node.isDirectory, !node.children.isEmpty, checkStillExists(node) else { return }
        focus = node
    }

    /// A node for the item list to select, set by the map's "Show in List".
    var revealedNode: ScanNode?

    /// Lists the node's folder and selects the node in the list.
    func showInList(_ node: ScanNode) {
        guard checkStillExists(node) else { return }
        sidebarSelection = .all
        focus = node.parent ?? root
        revealedNode = node
    }

    func zoomOut() {
        guard let parent = focus?.parent else { return }
        // While a group or suggestion is shown, stepping out of one of its items goes back to its map.
        let leavesGroup = highlightedGroup.map { parent.group != $0 } ?? false
        let isScoped = highlightedGroup != nil || shownSuggestion != nil
        if isScoped, leavesGroup || listItems.contains(where: { $0 === focus }) {
            focus = root
        } else {
            focus = parent
        }
    }

    var breadcrumb: [ScanNode] {
        guard let focus else { return [] }
        return (focus.ancestors.reversed()) + [focus]
    }

    /// Folders the scan couldn't read, sorted by why.
    var blockedSections: [BlockedSection] {
        BlockedFolders.sections(for: unreadable, hasFullDiskAccess: hasFullDiskAccess)
    }

    var highlightedGroup: CleanupGroup? {
        if case .group(let group) = sidebarSelection { return group }
        return nil
    }

    /// The suggestion whose items the map and list show, when one was picked in the panel.
    var shownSuggestion: Suggestion? {
        guard case .suggestion(let id) = sidebarSelection else { return nil }
        return suggestions.first { $0.id == id }
    }

    /// What the map shows instead of the disk's top level: a picked group's or suggestion's
    /// items, while the map isn't zoomed into a folder. Nil means the map shows `focus`.
    struct MapScope: Equatable {
        let title: String
        let size: Int64
    }

    var mapScope: MapScope? {
        guard focus == nil || focus === root else { return nil }
        if let group = highlightedGroup {
            return MapScope(title: group.title, size: totals[.group(group)] ?? 0)
        }
        if let suggestion = shownSuggestion {
            return MapScope(title: suggestion.title, size: suggestion.size)
        }
        return nil
    }

    // MARK: - Lists

    /// Text in the toolbar's search field. While it's set, the list shows matches from the whole scan.
    var searchQuery = "" { didSet { if searchQuery != oldValue { refreshList() } } }
    nonisolated static let maxSearchResults = 1_000

    /// Bumped by the Find command; the window focuses its search field when it changes.
    var searchFocusRequest = 0

    var isSearching: Bool { searchQuery.trimmingCharacters(in: .whitespaces).count >= 2 }

    /// Files and folders anywhere in the scan whose name contains the query, largest first.
    static func search(_ query: String, in root: ScanNode, limit: Int = maxSearchResults) -> [ScanNode] {
        let query = query.trimmingCharacters(in: .whitespaces)
        guard !query.isEmpty else { return [] }
        var matches: [ScanNode] = []
        root.walk { node in
            if node !== root, !node.isAggregate,
               node.name.range(of: query, options: [.caseInsensitive, .diacriticInsensitive]) != nil {
                matches.append(node)
            }
            return true
        }
        // Drop matches inside another match (node_modules inside node_modules) to keep sizes honest.
        let ids = Set(matches.map(ObjectIdentifier.init))
        matches.removeAll { $0.ancestors.contains { ids.contains(ObjectIdentifier($0)) } }
        return Array(matches.sorted { $0.size > $1.size }.prefix(limit))
    }

    /// The sidebar row for files nobody opened lately, worded for the chosen period.
    nonisolated static func unusedTitle(months: Int) -> String {
        switch months {
        case ..<12: String(localized: "Unused for 6 months")
        case 12: String(localized: "Unused for a year")
        default: String(localized: "Unused for 2 years")
        }
    }

    /// Settings changed what counts as large or unused: rebuild the lists and suggestions.
    func settingsChanged() {
        recomputeTotals()
    }

    func refreshList() {
        guard let root else { listItems = []; return }
        if isSearching {
            listItems = Self.search(searchQuery, in: root)
            return
        }
        switch sidebarSelection ?? .all {
        case .all:
            listItems = (focus ?? root).children
        case .group(let group):
            listItems = Self.groupItems(group, in: root)
        case .blocked, .notVisible:
            listItems = []
        case .suggestion:
            listItems = (shownSuggestion?.items ?? []).sorted { $0.size > $1.size }
        case .largeFiles:
            listItems = Self.files(in: root) { $0.size >= Self.largeFileThreshold }
        case .oldFiles:
            listItems = Self.oldFiles(in: root)
        case .worktrees:
            listItems = Self.worktrees(in: root)
        }
    }

    /// Files over `oldFileThreshold` not opened in a year, largest first.
    static func oldFiles(in root: ScanNode, now: Date = Date()) -> [ScanNode] {
        let cutoff = Calendar.current.date(byAdding: .month, value: -unusedMonths, to: now) ?? now
        return files(in: root) { $0.size >= oldFileThreshold && ($0.lastAccess ?? now) < cutoff }
    }

    /// Sidebar order: largest group first, groups with nothing in them last.
    var sortedGroups: [CleanupGroup] {
        guard root != nil else { return CleanupGroup.allCases }
        return CleanupGroup.allCases.enumerated().sorted { a, b in
            let sizeA = totals[.group(a.element)] ?? 0, sizeB = totals[.group(b.element)] ?? 0
            return sizeA != sizeB ? sizeA > sizeB : a.offset < b.offset
        }.map(\.element)
    }

    /// True when other accounts' folders were blocked, so their total means nothing.
    var otherAccountsUnreadable: Bool {
        blockedSections.contains { $0.reason == .otherAccounts }
    }

    /// What most of a folder's bytes are, by group and by safety. A folder's own label can
    /// differ: ~/Library is "Other files" but mostly Application data. Cached until the next scan.
    struct Makeup {
        let group: CleanupGroup
        let safety: Safety
    }

    @ObservationIgnored private var makeupCache: [ObjectIdentifier: Makeup] = [:]

    func makeup(of node: ScanNode) -> Makeup {
        guard node.isDirectory, !node.children.isEmpty else {
            return Makeup(group: node.group, safety: node.safety)
        }
        if let cached = makeupCache[ObjectIdentifier(node)] { return cached }
        let makeup = Self.makeup(of: node)
        makeupCache[ObjectIdentifier(node)] = makeup
        return makeup
    }

    static func makeup(of node: ScanNode) -> Makeup {
        var groups: [CleanupGroup: Int64] = [:]
        var safety: [Safety: Int64] = [:]
        node.walk { n in
            let own = n.size - n.children.reduce(0) { $0 + $1.size }
            if own > 0 {
                groups[n.group, default: 0] += own
                safety[n.safety, default: 0] += own
            }
            return true
        }
        return Makeup(group: groups.max { $0.value < $1.value }?.key ?? node.group,
                      safety: safety.max { $0.value < $1.value }?.key ?? node.safety)
    }

    private func recomputeTotals() {
        makeupCache = [:]
        guard let root else { totals = [:]; return }
        var result: [SidebarItem: Int64] = [.all: root.size]
        for (group, total) in Self.groupTotals(in: root) {
            result[.group(group)] = total
        }
        result[.largeFiles] = Self.files(in: root) { $0.size >= Self.largeFileThreshold }
            .reduce(0) { $0 + $1.size }
        result[.oldFiles] = Self.oldFiles(in: root).reduce(0) { $0 + $1.size }
        result[.worktrees] = Self.worktrees(in: root).reduce(0) { $0 + $1.size }
        totals = result
        suggestions = Suggestion.make(from: root, canSelect: canSelect)
        refreshList()
    }

    /// Bytes per group, each byte counted once: a node contributes only its own bytes
    /// (its size minus its children's), so a folder in one group that contains folders
    /// of other groups does not count them again. The totals add up to `root.size`.
    static func groupTotals(in root: ScanNode) -> [CleanupGroup: Int64] {
        var result: [CleanupGroup: Int64] = [:]
        root.walk { node in
            let own = node.size - node.children.reduce(0) { $0 + $1.size }
            if own != 0 { result[node.group, default: 0] += own }
            return true
        }
        return result
    }

    /// Topmost nodes of a group: where the group starts, without their descendants.
    static func groupRoots(_ group: CleanupGroup, in root: ScanNode) -> [ScanNode] {
        var result: [ScanNode] = []
        for child in root.children {
            child.walk { node in
                if node.group == group, node.parent?.group != group || node.parent === root {
                    result.append(node)
                    return false
                }
                return true
            }
        }
        return result
    }

    /// What a group holds, for its list: the things inside the folders where the group starts
    /// (each app, each app's cache folder, each download), largest first.
    /// A folder that also holds other groups is opened up and only this group's part is kept,
    /// so every item's size belongs to this group and nothing is counted twice.
    static func groupItems(_ group: CleanupGroup, in root: ScanNode) -> [ScanNode] {
        var result: [ScanNode] = []

        func isPure(_ node: ScanNode) -> Bool {
            var pure = true
            node.walk { n in
                if n.group != group { pure = false }
                return pure
            }
            return pure
        }

        func add(_ node: ScanNode) {
            guard node.group == group, node.size > 0 else { return }
            if node.isDirectory, !node.children.isEmpty, !isPure(node) {
                // Holds other groups too: list its own parts instead.
                node.children.forEach(add)
            } else {
                result.append(node)
            }
        }

        for start in groupRoots(group, in: root) {
            // Build output folders are the items themselves; elsewhere list what's inside.
            if group != .buildOutput, start.isDirectory, !start.children.isEmpty {
                start.children.forEach(add)
            } else {
                add(start)
            }
        }
        return result.sorted { $0.size > $1.size }
    }

    /// Linked git worktrees, largest first. A worktree inside another is counted with
    /// the outer one only, so the total doesn't count anything twice.
    static func worktrees(in root: ScanNode) -> [ScanNode] {
        var result: [ScanNode] = []
        root.walk { node in
            guard node.isGitWorktree else { return true }
            result.append(node)
            return false
        }
        return result.sorted { $0.size > $1.size }
    }

    static func files(in root: ScanNode, where match: (ScanNode) -> Bool) -> [ScanNode] {
        var result: [ScanNode] = []
        root.walk { node in
            if !node.isDirectory, !node.isAggregate, match(node) { result.append(node) }
            return true
        }
        return result.sorted { $0.size > $1.size }
    }

    // MARK: - Selection

    func canSelect(_ node: ScanNode) -> Bool {
        guard node.parent != nil, !node.isAggregate, !node.isUnreadable else { return false }
        switch node.safety {
        case .managed: return false
        case .safe, .review: break
        }
        return node.group != .otherUsers && node.group != .system
    }

    func isSelected(_ node: ScanNode) -> Bool {
        selection[ObjectIdentifier(node)] != nil
    }

    func setSelected(_ node: ScanNode, _ selected: Bool) {
        if selected, canSelect(node) {
            selection[ObjectIdentifier(node)] = node
        } else {
            selection[ObjectIdentifier(node)] = nil
        }
    }

    func clearSelection() { selection = [:] }

    func areAllSelected(_ nodes: [ScanNode]) -> Bool {
        !nodes.isEmpty && nodes.allSatisfy(isSelected)
    }

    /// Selects every node, or clears them all if they are already selected.
    func toggleSelection(_ nodes: [ScanNode]) {
        let select = !areAllSelected(nodes)
        for node in nodes { setSelected(node, select) }
    }

    /// Selected nodes, minus any whose ancestor is also selected (trashing the parent covers them).
    var effectiveSelection: [ScanNode] {
        let ids = Set(selection.keys)
        return selection.values.filter { node in
            !node.ancestors.contains { ids.contains(ObjectIdentifier($0)) }
        }.sorted { $0.size > $1.size }
    }

    var selectionSize: Int64 { effectiveSelection.reduce(0) { $0 + $1.size } }
    var selectionNeedsReview: Bool { effectiveSelection.contains { $0.safety == .review } }

    // MARK: - Actions

    /// Moves the selection to the Trash. Nothing is deleted permanently.
    /// False (and the "not found" message shown) when something selected is no longer on disk.
    func selectionStillExists() -> Bool {
        guard let missing = effectiveSelection.first(where: { isGone($0.url) }) else { return true }
        missingItemName = missing.name
        return false
    }

    func moveSelectionToTrash() {
        // Something selected may be gone already (saved scans can be old): say so and change nothing.
        guard selectionStillExists() else { return }
        let before = volume?.available ?? 0
        var moved: [ScanNode] = []
        var locked: [ScanNode] = []
        var failures: [String] = []

        for node in effectiveSelection {
            do {
                try FileManager.default.trashItem(at: node.url, resultingItemURL: nil)
                node.removeFromParent()
                moved.append(node)
            } catch {
                // Items owned by the system (root), e.g. what some installers put in
                // /Applications, need an administrator password. Finder can ask for it.
                if Self.needsAdministrator(error) { locked.append(node) } else { failures.append(node.name) }
            }
        }

        selection = [:]
        lockedItems = locked
        finishTrashing(moved: moved, before: before, failures: failures)
    }

    /// Items the last Move to Trash couldn't move without an administrator password.
    private(set) var lockedItems: [ScanNode] = []
    private(set) var isMovingWithFinder = false

    /// Asks Finder to move `lockedItems` to the Trash. Finder asks for an administrator
    /// password, as it would if they were dragged to the Trash.
    func moveLockedItemsWithFinder() {
        let items = lockedItems
        guard !items.isEmpty, !isMovingWithFinder else { return }
        isMovingWithFinder = true
        let before = volume?.available ?? 0
        let paths = items.map(\.url.path)
        Task.detached(priority: .userInitiated) {
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
            // Paths go in as arguments, never into the script text.
            process.arguments = [
                "-e", "on run argv",
                "-e", "set targets to {}",
                "-e", "repeat with p in argv",
                "-e", "set end of targets to (POSIX file (p as text))",
                "-e", "end repeat",
                "-e", "tell application \"Finder\" to delete targets",
                "-e", "end run",
            ] + paths
            process.standardOutput = FileHandle.nullDevice
            process.standardError = FileHandle.nullDevice
            try? process.run()
            process.waitUntilExit()
            await MainActor.run {
                self.isMovingWithFinder = false
                // Whatever is gone now was moved; the rest stays (password cancelled, or denied).
                var moved: [ScanNode] = []
                var left: [ScanNode] = []
                for node in items {
                    if Self.isMissing(node.url) { node.removeFromParent(); moved.append(node) } else { left.append(node) }
                }
                self.lockedItems = left
                self.finishTrashing(moved: moved, before: before, failures: [])
            }
        }
    }

    private func finishTrashing(moved nodes: [ScanNode], before: Int64, failures: [String]) {
        let moved = nodes.count
        refreshVolume()
        if moved > 0, let root {
            if let focus, focus !== root, focus.ancestors.last !== root { self.focus = root }
            pruneHistory()
            recomputeTotals()
            saveCurrentScan()
            // The Trash grew, and running apps may already have made their caches again.
            rescan(nodes.filter(\.isDirectory).map(\.url)
                   + Self.groupRoots(.trash, in: root).filter(\.isDirectory).map(\.url))
        }
        var parts: [String] = []
        if moved > 0 {
            parts.append(String(localized: "Moved \(moved) items to the Trash."))
            let freed = max(0, (volume?.available ?? 0) - before)
            if freed > 0 { parts.append(String(localized: "\(freed.formattedBytes) freed now.")) }
            parts.append(String(localized: "Empty the Trash to free the rest."))
        }
        if !lockedItems.isEmpty {
            parts.append(String(localized: "\(lockedItems.count) items belong to the system, so macOS needs an administrator password to move them."))
        }
        if !failures.isEmpty {
            let names = failures.prefix(3).formatted(.list(type: .and))
            parts.append(String(localized: "Couldn't move: \(names)."))
        }
        statusMessage = parts.isEmpty ? nil : parts.joined(separator: " ")
    }

    /// A permission error: the item or its folder belongs to another user (usually root).
    nonisolated static func needsAdministrator(_ error: Error) -> Bool {
        let error = error as NSError
        if error.domain == NSCocoaErrorDomain, error.code == NSFileWriteNoPermissionError { return true }
        let posix = (error.userInfo[NSUnderlyingErrorKey] as? NSError) ?? error
        return posix.domain == NSPOSIXErrorDomain && (posix.code == Int(EACCES) || posix.code == Int(EPERM))
    }

    func revealInFinder(_ node: ScanNode) {
        guard checkStillExists(node) else { return }
        NSWorkspace.shared.activateFileViewerSelecting([node.url])
    }
}
