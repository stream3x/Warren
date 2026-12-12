import Foundation

/// Why the scanner couldn't read a folder, and what (if anything) the user can do about it.
enum BlockedReason: Int, CaseIterable, Identifiable, Sendable {
    /// In the user's own home folder: macOS privacy protection, lifted by Full Disk Access.
    case privacy
    /// In the user's own home folder even with Full Disk Access: macOS keeps it to itself.
    case protectedInHome
    /// Another account's files: private to that account.
    case otherAccounts
    /// System internals that only macOS itself (root) can read.
    case system

    var id: Int { rawValue }

    var title: String {
        switch self {
        case .privacy: String(localized: "Needs Full Disk Access")
        case .protectedInHome: String(localized: "Protected by macOS")
        case .otherAccounts: String(localized: "Other accounts on this Mac")
        case .system: String(localized: "macOS system folders")
        }
    }

    var symbol: String {
        switch self {
        case .privacy: "lock.shield"
        case .protectedInHome: "lock"
        case .otherAccounts: "person.2"
        case .system: "gearshape.2"
        }
    }

    var explanation: String {
        switch self {
        case .privacy:
            String(localized: "macOS hides these from apps until you turn on Full Disk Access for Warren.")
        case .protectedInHome:
            String(localized: "macOS keeps these to itself even with Full Disk Access. Nothing to do.")
        case .otherAccounts:
            String(localized: "Each account's files are private. Sign in as that user to see how much space they use.")
        case .system:
            String(localized: "Only macOS can read these: caches, logs, databases and temporary files it manages itself. Nothing to do.")
        }
    }
}

struct BlockedSection: Identifiable, Equatable {
    let reason: BlockedReason
    let paths: [String]
    var id: BlockedReason { reason }
}

enum BlockedFolders {
    /// Sorts blocked folder paths (as the user sees them, e.g. /Users/alex/Library/Mail) by reason.
    /// Sections come in the order of `BlockedReason`, so anything the user can fix is first.
    static func sections(for paths: [String], currentUser: String = NSUserName(),
                         hasFullDiskAccess: Bool) -> [BlockedSection] {
        var byReason: [BlockedReason: [String]] = [:]
        for path in paths {
            byReason[reason(for: path, currentUser: currentUser, hasFullDiskAccess: hasFullDiskAccess),
                     default: []].append(path)
        }
        return BlockedReason.allCases.compactMap { reason in
            guard let paths = byReason[reason], !paths.isEmpty else { return nil }
            return BlockedSection(reason: reason, paths: paths.sorted {
                $0.localizedStandardCompare($1) == .orderedAscending
            })
        }
    }

    static func reason(for path: String, currentUser: String, hasFullDiskAccess: Bool) -> BlockedReason {
        let components = path.split(separator: "/").map(String.init)
        guard components.count >= 2, components[0] == "Users", components[1] != "Shared" else {
            return .system
        }
        if components[1] != currentUser { return .otherAccounts }
        return hasFullDiskAccess ? .protectedInHome : .privacy
    }
}
