import Foundation

/// How risky it is to remove an item.
enum Safety: String, Sendable, CaseIterable {
    /// Tools re-create it automatically (caches, build output).
    case safe = "Safe"
    /// User data, or hard to re-create. Needs a second look.
    case review = "Review"
    /// Remove only through the owning app or command (Docker, simulators, games, system).
    case managed = "Managed"

    /// For sorting: Safe first, then Review, then Managed.
    var sortRank: Int {
        switch self {
        case .safe: 0
        case .review: 1
        case .managed: 2
        }
    }

    var explanation: String {
        switch self {
        case .safe: "Re-created automatically when needed."
        case .review: "May be your data. Check before removing."
        case .managed: "Remove it through the app or tool that owns it."
        }
    }
}

/// The groups shown in the sidebar. Every scanned item belongs to exactly one.
enum CleanupGroup: String, CaseIterable, Identifiable, Sendable, Hashable {
    case applications = "Applications"
    case appData = "Application data"
    case appCaches = "App caches"
    case developerCaches = "Developer caches"
    case buildOutput = "Project build output"
    case xcode = "Xcode & simulators"
    case docker = "Docker and VMs"
    case downloads = "Downloads"
    case media = "Media"
    case trash = "Trash"
    case otherUsers = "Other users"
    case system = "System"
    case other = "Other files"

    var id: String { rawValue }

    var symbol: String {
        switch self {
        case .applications: "app.badge"
        case .appData: "shippingbox"
        case .appCaches: "archivebox"
        case .developerCaches: "hammer"
        case .buildOutput: "folder.badge.gearshape"
        case .xcode: "iphone"
        case .docker: "cube.box"
        case .downloads: "arrow.down.circle"
        case .media: "film"
        case .trash: "trash"
        case .otherUsers: "person.2"
        case .system: "gearshape.2"
        case .other: "doc"
        }
    }

    /// Shown for Managed items instead of a delete button.
    var managedHint: String? {
        switch self {
        case .docker: "Run `docker system prune -a`, or use Docker Desktop's cleanup. Volumes are kept."
        case .xcode: "Run `xcrun simctl delete unavailable`, or delete simulators in Xcode › Devices."
        case .appData: "Uninstall the game or app from its own launcher."
        case .system: "Managed by macOS."
        default: nil
        }
    }
}

struct Classification: Sendable, Equatable {
    var group: CleanupGroup
    var safety: Safety
    /// True where a rule matched this exact folder (the "root" of a group).
    var isRuleMatch: Bool = false

    static let unclassified = Classification(group: .other, safety: .review)
}

/// One folder or large file in the scanned tree.
/// Small files are folded into a single "Smaller files" node per folder to keep memory low.
final class ScanNode: Identifiable, @unchecked Sendable {
    let name: String
    /// Path as the user knows it (without the /System/Volumes/Data prefix).
    let path: String
    /// Real location on disk, used for actions.
    let url: URL
    let isDirectory: Bool
    var size: Int64 = 0
    var fileCount: Int = 0
    var lastAccess: Date?
    var group: CleanupGroup
    var safety: Safety
    var isRuleMatch: Bool
    var isUnreadable = false
    var isAggregate = false
    weak var parent: ScanNode?
    var children: [ScanNode] = []

    init(name: String, path: String, url: URL, isDirectory: Bool, classification: Classification) {
        self.name = name
        self.path = path
        self.url = url
        self.isDirectory = isDirectory
        self.group = classification.group
        self.safety = classification.safety
        self.isRuleMatch = classification.isRuleMatch
    }

    var classification: Classification {
        Classification(group: group, safety: safety, isRuleMatch: false)
    }

    var ancestors: [ScanNode] {
        var result: [ScanNode] = []
        var node = parent
        while let n = node { result.append(n); node = n.parent }
        return result
    }

    /// Keeps the newest date: for a folder, when anything inside it was last opened.
    func noteAccess(_ date: Date?) {
        guard let date else { return }
        if lastAccess.map({ date > $0 }) ?? true { lastAccess = date }
    }

    /// For sorting by date: never-opened (unknown) sorts as oldest.
    var lastAccessForSorting: Date { lastAccess ?? .distantPast }

    func sortChildren() {
        children.sort { $0.size > $1.size }
    }

    /// Detach from the tree and subtract this node's size from every ancestor.
    func removeFromParent() {
        guard let p = parent else { return }
        p.children.removeAll { $0 === self }
        var node: ScanNode? = p
        while let n = node {
            n.size -= size
            n.fileCount -= fileCount
            node = n.parent
        }
        parent = nil
    }

    /// Depth-first walk. Return false from `visit` to skip a node's children.
    func walk(_ visit: (ScanNode) -> Bool) {
        guard visit(self) else { return }
        for child in children { child.walk(visit) }
    }
}

extension Int64 {
    /// Decimal units (1 GB = 1,000,000,000 bytes), matching Finder and System Settings.
    var formattedBytes: String {
        ByteCountFormatter.string(fromByteCount: self, countStyle: .file)
    }
}
