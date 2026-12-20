import Foundation

/// A finished scan saved to disk, so Warren can show it at launch and go back to earlier scans.
///
/// The tree is stored flat, one entry per node in depth-first order with the index of its parent,
/// which keeps files small and quick to read. Paths aren't stored: each node's path is its
/// parent's path plus its name. Saved under ~/Library/Application Support/Warren/Scans.
struct ScanArchive: Codable {
    static let currentVersion = 1

    var version = ScanArchive.currentVersion
    var date: Date
    /// Where the scan started on disk (e.g. /System/Volumes/Data).
    var rootURL: String
    var unreadable: [String]

    var names: [String] = []
    var parents: [Int32] = []
    var sizes: [Int64] = []
    var fileCounts: [Int32] = []
    /// Seconds since 1970, or 0 when unknown.
    var lastAccess: [Double] = []
    var groups: [UInt8] = []
    var safeties: [UInt8] = []
    var flags: [UInt8] = []

    private enum Flag {
        static let directory: UInt8 = 1
        static let aggregate: UInt8 = 2
        static let unreadable: UInt8 = 4
        static let ruleMatch: UInt8 = 8
        static let gitWorktree: UInt8 = 16
    }

    /// Basic facts shown in the Saved Scans menu without loading the whole tree.
    struct Summary: Codable, Equatable {
        var date: Date
        var size: Int64
        var fileCount: Int
    }

    var summary: Summary {
        Summary(date: date, size: sizes.first ?? 0, fileCount: Int(fileCounts.first ?? 0))
    }

    // MARK: - Tree to archive

    init(root: ScanNode, date: Date, unreadable: [String]) {
        self.date = date
        self.rootURL = root.url.path
        self.unreadable = unreadable
        let groupIndex = Dictionary(uniqueKeysWithValues: CleanupGroup.allCases.enumerated().map { ($1, UInt8($0)) })
        let safetyIndex = Dictionary(uniqueKeysWithValues: Safety.allCases.enumerated().map { ($1, UInt8($0)) })

        var stack: [(ScanNode, Int32)] = [(root, -1)]
        while let (node, parent) = stack.popLast() {
            let index = Int32(names.count)
            names.append(node.isAggregate ? "" : node.name)
            parents.append(parent)
            sizes.append(node.size)
            fileCounts.append(Int32(clamping: node.fileCount))
            lastAccess.append(node.lastAccess?.timeIntervalSince1970 ?? 0)
            groups.append(groupIndex[node.group] ?? 0)
            safeties.append(safetyIndex[node.safety] ?? 0)
            var flag: UInt8 = 0
            if node.isDirectory { flag |= Flag.directory }
            if node.isAggregate { flag |= Flag.aggregate }
            if node.isUnreadable { flag |= Flag.unreadable }
            if node.isRuleMatch { flag |= Flag.ruleMatch }
            if node.isGitWorktree { flag |= Flag.gitWorktree }
            flags.append(flag)
            // Reversed so children come out of the stack in their original order.
            for child in node.children.reversed() { stack.append((child, index)) }
        }
    }

    // MARK: - Archive to tree

    /// Rebuilds the tree. Returns nil if the archive is damaged.
    func makeTree() -> ScanNode? {
        let count = names.count
        guard count > 0, [parents.count, sizes.count, fileCounts.count, lastAccess.count,
                          groups.count, safeties.count, flags.count].allSatisfy({ $0 == count })
        else { return nil }
        let allGroups = CleanupGroup.allCases, allSafeties = Safety.allCases
        var nodes: [ScanNode] = []
        nodes.reserveCapacity(count)

        for i in 0..<count {
            let flag = flags[i]
            let parentIndex = Int(parents[i])
            let parent: ScanNode? = parentIndex >= 0 && parentIndex < i ? nodes[parentIndex] : nil
            guard parent != nil || i == 0 else { return nil }
            let isAggregate = flag & Flag.aggregate != 0
            let name: String, path: String, url: URL
            if let parent {
                if isAggregate {
                    // Named in the language Warren runs in now, not the one it was saved in.
                    name = String(localized: "Smaller files (\(Int(fileCounts[i])))")
                    path = parent.path
                    url = parent.url
                } else {
                    name = names[i]
                    path = parent.path == "/" ? "/" + name : parent.path + "/" + name
                    url = parent.url.appendingPathComponent(name, isDirectory: flag & Flag.directory != 0)
                }
            } else {
                name = "Macintosh HD"
                path = "/"
                url = URL(fileURLWithPath: rootURL, isDirectory: true)
            }
            let group = Int(groups[i]) < allGroups.count ? allGroups[Int(groups[i])] : .other
            let safety = Int(safeties[i]) < allSafeties.count ? allSafeties[Int(safeties[i])] : .review
            var classification = Classification(group: group, safety: safety,
                                                isRuleMatch: flag & Flag.ruleMatch != 0)
            // Warren up to 0.4.1 took installed tools, npm among them, for build output and saved them as Safe.
            if group == .buildOutput, let parent, parent.group != .buildOutput,
               Classifier.buildDirectories[name]?.isEmpty != true, Classifier.isInsideInstalledTool(path) {
                classification = Classification(group: parent.group, safety: parent.safety, isRuleMatch: false)
            }
            let node = ScanNode(name: name, path: path, url: url, isDirectory: flag & Flag.directory != 0,
                                classification: classification)
            node.size = sizes[i]
            node.fileCount = Int(fileCounts[i])
            node.lastAccess = lastAccess[i] > 0 ? Date(timeIntervalSince1970: lastAccess[i]) : nil
            node.isAggregate = isAggregate
            node.isUnreadable = flag & Flag.unreadable != 0
            node.isGitWorktree = flag & Flag.gitWorktree != 0
            node.parent = parent
            parent?.children.append(node)
            nodes.append(node)
        }
        return nodes.first
    }
}

/// Reads and writes saved scans.
enum ScanStore {
    static var folder: URL {
        let support = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        return support.appendingPathComponent("Warren/Scans", isDirectory: true)
    }

    static let fileExtension = "warrenscan"

    /// A saved scan on disk.
    struct Entry: Identifiable, Equatable {
        let url: URL
        let summary: ScanArchive.Summary
        var id: URL { url }
    }

    static func url(for date: Date) -> URL {
        let stamp = Int(date.timeIntervalSince1970)
        return folder.appendingPathComponent("scan-\(stamp).\(fileExtension)")
    }

    /// Saves the archive (JSON, LZFSE-compressed) and its small summary file next to it.
    static func save(_ archive: ScanArchive) throws -> URL {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let url = url(for: archive.date)
        let data = try JSONEncoder().encode(archive)
        try (data as NSData).compressed(using: .lzfse).write(to: url, options: .atomic)
        try JSONEncoder().encode(archive.summary).write(to: summaryURL(for: url), options: .atomic)
        return url
    }

    static func load(_ url: URL) throws -> ScanArchive {
        let data = try (Data(contentsOf: url) as NSData).decompressed(using: .lzfse) as Data
        let archive = try JSONDecoder().decode(ScanArchive.self, from: data)
        guard archive.version <= ScanArchive.currentVersion else { throw CocoaError(.fileReadCorruptFile) }
        return archive
    }

    /// Saved scans, newest first.
    static func entries() -> [Entry] {
        let files = (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)) ?? []
        return files.filter { $0.pathExtension == fileExtension }.compactMap { url in
            guard let data = try? Data(contentsOf: summaryURL(for: url)),
                  let summary = try? JSONDecoder().decode(ScanArchive.Summary.self, from: data) else { return nil }
            return Entry(url: url, summary: summary)
        }
        .sorted { $0.summary.date > $1.summary.date }
    }

    /// Keeps the newest `count` scans and deletes the rest.
    static func prune(keeping count: Int) {
        for entry in entries().dropFirst(max(0, count)) { delete(entry.url) }
    }

    static func delete(_ url: URL) {
        try? FileManager.default.removeItem(at: url)
        try? FileManager.default.removeItem(at: summaryURL(for: url))
    }

    static func deleteAll() {
        for entry in entries() { delete(entry.url) }
    }

    private static func summaryURL(for url: URL) -> URL {
        url.deletingPathExtension().appendingPathExtension("summary.json")
    }
}
