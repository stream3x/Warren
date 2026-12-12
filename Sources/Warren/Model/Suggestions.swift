import Foundation

/// One cleanup idea shown in the Suggestions panel, built from a finished scan.
struct Suggestion: Identifiable {
    enum Kind {
        /// The items can be selected and moved to the Trash from Warren.
        case select
        /// Warren shouldn't remove these itself; the text says how to do it instead.
        case instructions(String)

        var isSelectable: Bool {
            if case .select = self { return true }
            return false
        }
    }

    let id: String
    let title: String
    let detail: String
    let symbol: String
    let safety: Safety
    let group: CleanupGroup?
    let items: [ScanNode]
    let kind: Kind

    var size: Int64 { items.reduce(0) { $0 + $1.size } }

    /// Combined size of several suggestions, counting an item only once when it sits
    /// inside another suggestion's item (e.g. a Homebrew cache inside ~/Library/Caches).
    static func combinedSize(of suggestions: [Suggestion]) -> Int64 {
        let all = suggestions.flatMap(\.items)
        let ids = Set(all.map(ObjectIdentifier.init))
        var seen = Set<ObjectIdentifier>()
        return all.reduce(0) { total, node in
            let id = ObjectIdentifier(node)
            guard !seen.contains(id),
                  !node.ancestors.contains(where: { ids.contains(ObjectIdentifier($0)) })
            else { return total }
            seen.insert(id)
            return total + node.size
        }
    }
}

extension Suggestion {
    /// Suggestions smaller than this aren't worth a card.
    static let minimumSize: Int64 = 50_000_000
    static let staleDownloadAge: TimeInterval = 90 * 24 * 3600

    /// Builds suggestions from a scanned tree, biggest first within each safety level
    /// (Safe, then Review, then Managed).
    @MainActor
    static func make(from root: ScanNode, canSelect: (ScanNode) -> Bool, now: Date = Date()) -> [Suggestion] {
        var result: [Suggestion] = []

        func roots(_ group: CleanupGroup) -> [ScanNode] {
            AppModel.groupRoots(group, in: root).filter(canSelect).sorted { $0.size > $1.size }
        }

        /// What's inside the group, one entry per app cache, tool cache or project folder,
        /// as the sidebar lists it. Suggestions built from these never overlap.
        func safeItems(_ group: CleanupGroup) -> [ScanNode] {
            AppModel.groupItems(group, in: root).filter { canSelect($0) && $0.safety == .safe }
        }

        result.append(Suggestion(
            id: "developerCaches", title: "Clear developer caches",
            detail: "Package manager and tool caches. They are downloaded again when a tool needs them.",
            symbol: CleanupGroup.developerCaches.symbol, safety: .safe, group: .developerCaches,
            items: safeItems(.developerCaches), kind: .select))

        result.append(Suggestion(
            id: "buildOutput", title: "Remove project build output",
            detail: "node_modules, build and target folders. Rebuild or reinstall the project to get them back.",
            symbol: CleanupGroup.buildOutput.symbol, safety: .safe, group: .buildOutput,
            items: safeItems(.buildOutput), kind: .select))

        result.append(Suggestion(
            id: "appCaches", title: "Clear app caches",
            detail: "Apps rebuild these caches as they run. Quit the apps first for the best result.",
            symbol: CleanupGroup.appCaches.symbol, safety: .safe, group: .appCaches,
            items: safeItems(.appCaches), kind: .select))

        let trash = AppModel.groupItems(.trash, in: root)
        result.append(Suggestion(
            id: "trash", title: "Empty the Trash",
            detail: "Items already in the Trash still take up space until it is emptied.",
            symbol: CleanupGroup.trash.symbol, safety: .safe, group: .trash,
            items: trash, kind: .instructions("In Finder choose Finder › Empty Trash.")))

        let staleDownloads = roots(.downloads).flatMap { $0.children }.filter { node in
            !node.isAggregate && canSelect(node)
                && (node.lastAccess.map { now.timeIntervalSince($0) > staleDownloadAge } ?? false)
        }
        result.append(Suggestion(
            id: "downloads", title: "Old downloads",
            detail: "Files in Downloads you haven't opened in 90 days.",
            symbol: CleanupGroup.downloads.symbol, safety: .review, group: .downloads,
            items: staleDownloads.sorted { $0.size > $1.size }, kind: .select))

        let cutoff = now.addingTimeInterval(-365 * 24 * 3600)
        let oldLarge = AppModel.files(in: root) {
            $0.size >= AppModel.largeFileThreshold && ($0.lastAccess ?? now) < cutoff
        }.filter(canSelect)
        result.append(Suggestion(
            id: "oldLargeFiles", title: "Large files not opened in a year",
            detail: "Files over 500 MB you haven't opened in a year. Check each one before removing it.",
            symbol: "clock.arrow.circlepath", safety: .review, group: nil,
            items: oldLarge, kind: .select))

        for group in [CleanupGroup.xcode, .docker] {
            let items = AppModel.groupItems(group, in: root)
            guard let hint = group.managedHint else { continue }
            result.append(Suggestion(
                id: group.rawValue, title: "Clean up \(group.rawValue)",
                detail: "Managed by its own tools, so Warren won't move it to the Trash.",
                symbol: group.symbol, safety: .managed, group: group,
                items: items, kind: .instructions(hint)))
        }

        let order: [Safety] = [.safe, .review, .managed]
        return result
            .filter { $0.size >= minimumSize }
            .sorted {
                let a = order.firstIndex(of: $0.safety)!, b = order.firstIndex(of: $1.safety)!
                return a != b ? a < b : $0.size > $1.size
            }
    }
}
