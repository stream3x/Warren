import AppKit
import Foundation
import Observation

enum SidebarItem: Hashable {
    case all
    case largeFiles
    case oldFiles
    case group(CleanupGroup)
    case blocked
    /// Used space the scan couldn't account for, and why.
    case notVisible
    /// One card from the Suggestions panel: exactly the items it would clean up.
    case suggestion(String)

    var title: String {
        switch self {
        case .all: "Everything"
        case .largeFiles: "Large files"
        case .oldFiles: "Unused for a year"
        case .group(let group): group.rawValue
        case .blocked: "Folders blocked"
        case .notVisible: "Not visible to scan"
        case .suggestion: "Suggestion"
        }
    }

    var symbol: String {
        switch self {
        case .all: "internaldrive"
        case .largeFiles: "doc.badge.arrow.up"
        case .oldFiles: "clock.arrow.circlepath"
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
    static let largeFileThreshold: Int64 = 500_000_000
    static let oldFileThreshold: Int64 = 100_000_000

    var root: ScanNode?
    var focus: ScanNode? { didSet { refreshList() } }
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
        progress = ScanProgress()
        selection = [:]
        refreshPermissions()

        let scanner = Scanner { [weak self] update in
            Task { @MainActor in self?.progress = update }
        }
        scanTask = Task {
            let (tree, unreadable) = await scanner.scan()
            guard !Task.isCancelled else { self.isScanning = false; return }
            self.root = tree
            self.unreadable = unreadable
            self.scannedAt = Date()
            self.isScanning = false
            self.volume = VolumeInfo.current()
            self.focus = tree
            self.recomputeTotals()
        }
    }

    func stopScan() {
        scanTask?.cancel()
        isScanning = false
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
        guard node.isDirectory, !node.children.isEmpty else { return }
        focus = node
    }

    /// A node for the item list to select, set by the map's "Show in List".
    var revealedNode: ScanNode?

    /// Lists the node's folder and selects the node in the list.
    func showInList(_ node: ScanNode) {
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
            return MapScope(title: group.rawValue, size: totals[.group(group)] ?? 0)
        }
        if let suggestion = shownSuggestion {
            return MapScope(title: suggestion.title, size: suggestion.size)
        }
        return nil
    }

    // MARK: - Lists

    func refreshList() {
        guard let root else { listItems = []; return }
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
        }
    }

    /// Files over `oldFileThreshold` not opened in a year, largest first.
    static func oldFiles(in root: ScanNode, now: Date = Date()) -> [ScanNode] {
        let cutoff = Calendar.current.date(byAdding: .year, value: -1, to: now) ?? now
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
    func moveSelectionToTrash() {
        let before = volume?.available ?? 0
        var moved = 0
        var failures: [String] = []

        for node in effectiveSelection {
            do {
                try FileManager.default.trashItem(at: node.url, resultingItemURL: nil)
                node.removeFromParent()
                moved += 1
            } catch {
                failures.append(node.name)
            }
        }

        selection = [:]
        volume = VolumeInfo.current()
        recomputeTotals()
        let freed = max(0, (volume?.available ?? 0) - before)
        var message = "Moved \(moved) item\(moved == 1 ? "" : "s") to the Trash."
        if freed > 0 { message += " \(freed.formattedBytes) freed now." }
        message += " Empty the Trash to free the rest."
        if !failures.isEmpty { message += " Couldn't move: \(failures.prefix(3).joined(separator: ", "))." }
        statusMessage = message
    }

    func revealInFinder(_ node: ScanNode) {
        NSWorkspace.shared.activateFileViewerSelecting([node.url])
    }
}
