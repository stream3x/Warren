import Foundation

/// One cleanup idea shown in the Suggestions panel, built from a finished scan.
struct Suggestion: Identifiable {
    enum Kind {
        /// The items can be selected and moved to the Trash from Warren.
        case select
        /// Warren shouldn't remove these itself; the text says how to do it instead, with a
        /// shell command to copy or run when there is one.
        case instructions(String, command: String? = nil)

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
    static func oldLargeTitle(months: Int) -> String {
        switch months {
        case ..<12: String(localized: "Large files not opened in 6 months")
        case 12: String(localized: "Large files not opened in a year")
        default: String(localized: "Large files not opened in 2 years")
        }
    }

    static func oldLargeDetail(months: Int, size: String) -> String {
        switch months {
        case ..<12: String(localized: "Files over \(size) you haven't opened in 6 months. Check each one before removing it.")
        case 12: String(localized: "Files over \(size) you haven't opened in a year. Check each one before removing it.")
        default: String(localized: "Files over \(size) you haven't opened in 2 years. Check each one before removing it.")
        }
    }

    static let installerExtensions: Set<String> = ["dmg", "pkg", "mpkg", "xip"]

    /// The scanned node at an absolute path, or nil if the scan didn't reach it.
    static func find(_ path: String, in root: ScanNode) -> ScanNode? {
        let base = root.path == "/" ? "" : root.path
        guard path.hasPrefix(base + "/") else { return path == root.path ? root : nil }
        var node = root
        for name in path.dropFirst(base.count + 1).split(separator: "/") {
            guard let next = node.children.first(where: { $0.name == name && $0.isDirectory }) else { return nil }
            node = next
        }
        return node
    }

    /// Builds suggestions from a scanned tree, biggest first within each safety level
    /// (Safe, then Review, then Managed).
    @MainActor
    static func make(from root: ScanNode, canSelect: (ScanNode) -> Bool, now: Date = Date(),
                     home: String = NSHomeDirectory()) -> [Suggestion] {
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
            id: "developerCaches", title: String(localized: "Clear developer caches"),
            detail: String(localized: "Package manager and tool caches. They are downloaded again when a tool needs them."),
            symbol: CleanupGroup.developerCaches.symbol, safety: .safe, group: .developerCaches,
            items: safeItems(.developerCaches), kind: .select))

        result.append(Suggestion(
            id: "buildOutput", title: String(localized: "Remove project build output"),
            detail: String(localized: "node_modules, build and target folders. Rebuild or reinstall the project to get them back."),
            symbol: CleanupGroup.buildOutput.symbol, safety: .safe, group: .buildOutput,
            items: safeItems(.buildOutput), kind: .select))

        result.append(Suggestion(
            id: "appCaches", title: String(localized: "Clear app caches"),
            detail: String(localized: "Apps rebuild these caches as they run. Quit the apps first for the best result."),
            symbol: CleanupGroup.appCaches.symbol, safety: .safe, group: .appCaches,
            items: safeItems(.appCaches), kind: .select))

        let trash = AppModel.groupItems(.trash, in: root)
        result.append(Suggestion(
            id: "trash", title: String(localized: "Empty the Trash"),
            detail: String(localized: "Items already in the Trash still take up space until it is emptied."),
            symbol: CleanupGroup.trash.symbol, safety: .safe, group: .trash,
            items: trash, kind: .instructions(String(localized: "In Finder choose Finder › Empty Trash."))))

        let staleDownloads = roots(.downloads).flatMap { $0.children }.filter { node in
            !node.isAggregate && canSelect(node)
                && (node.lastAccess.map { now.timeIntervalSince($0) > staleDownloadAge } ?? false)
        }
        result.append(Suggestion(
            id: "downloads", title: String(localized: "Old downloads"),
            detail: String(localized: "Files in Downloads you haven't opened in 90 days."),
            symbol: CleanupGroup.downloads.symbol, safety: .review, group: .downloads,
            items: staleDownloads.sorted { $0.size > $1.size }, kind: .select))

        let months = AppModel.unusedMonths
        let cutoff = Calendar.current.date(byAdding: .month, value: -months, to: now) ?? now
        let largeSize = AppModel.largeFileThreshold.formattedBytes
        let oldLarge = AppModel.files(in: root) {
            $0.size >= AppModel.largeFileThreshold && ($0.lastAccess ?? now) < cutoff
        }.filter(canSelect)
        result.append(Suggestion(
            id: "oldLargeFiles", title: Self.oldLargeTitle(months: months),
            detail: Self.oldLargeDetail(months: months, size: largeSize),
            symbol: "clock.arrow.circlepath", safety: .review, group: nil,
            items: oldLarge, kind: .select))

        // Disk images and installer packages in your own folders. Apps they installed stay put.
        let installers = AppModel.files(in: root) { node in
            Self.installerExtensions.contains((node.name as NSString).pathExtension.lowercased())
                && node.group != .trash && !node.path.contains("/Library/")
        }.filter(canSelect).sorted { $0.size > $1.size }
        result.append(Suggestion(
            id: "installers", title: String(localized: "Old installers"),
            detail: String(localized: "Disk images and installer packages. Apps you installed from them keep working."),
            symbol: "shippingbox", safety: .review, group: nil,
            items: installers, kind: .select))

        // iPhone and iPad backups: deleting the folders by hand can confuse Finder, so say where
        // to manage them.
        if let backups = find("\(home)/Library/Application Support/MobileSync/Backup", in: root) {
            result.append(Suggestion(
                id: "deviceBackups", title: String(localized: "iPhone and iPad backups"),
                detail: String(localized: "Local backups of your devices. Keep the newest backup of each device you still use."),
                symbol: "iphone", safety: .review, group: nil,
                items: backups.children.filter { !$0.isAggregate }.sorted { $0.size > $1.size },
                kind: .instructions(String(localized: "In Finder, select the device in the sidebar, click Manage Backups, and delete the ones you don't need."))))
        }

        // Android emulators: removing the folders leaves broken entries behind in Android Studio.
        if let avd = find("\(home)/.android/avd", in: root) {
            result.append(Suggestion(
                id: "androidEmulators", title: String(localized: "Android emulators"),
                detail: String(localized: "Virtual devices from Android Studio. Each holds a full system image and its data."),
                symbol: "cpu", safety: .managed, group: nil,
                items: avd.children.filter { !$0.isAggregate }.sorted { $0.size > $1.size },
                kind: .instructions(String(localized: "In Android Studio open Device Manager and delete the emulators you don't use, or wipe their data to keep them."))))
        }

        for group in [CleanupGroup.xcode, .docker] {
            let items = AppModel.groupItems(group, in: root)
            guard let hint = group.managedHint else { continue }
            result.append(Suggestion(
                id: group.rawValue, title: String(localized: "Clean up \(group.title)"),
                detail: String(localized: "Managed by its own tools, so Warren won't move it to the Trash."),
                symbol: group.symbol, safety: .managed, group: group,
                items: items, kind: .instructions(group.managedAlternative ?? hint, command: group.managedCommand)))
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
