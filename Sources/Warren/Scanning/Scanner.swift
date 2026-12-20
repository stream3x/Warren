import Foundation
import Darwin

struct ScanProgress: Sendable {
    var files: Int = 0
    var bytes: Int64 = 0
    var currentPath: String = ""
}

/// Walks a volume and builds a ScanNode tree.
///
/// - Sizes are allocated sizes (what the file really takes on disk), so sparse files such as
///   Docker.raw count at their real size, not their logical size.
/// - Hard-linked files are counted once (pnpm stores rely on hard links).
/// - The walk stays on one volume and never follows symbolic links.
/// - Files under 1 MB are folded into one "Smaller files" node per folder to keep memory low.
///
/// TODO (phase 1.1): switch the inner loop to getattrlistbulk for roughly 3x faster scans,
/// and count APFS clones once using ATTR_CMNEXT_PRIVATESIZE.
final class Scanner: @unchecked Sendable {
    static let keepFileThreshold: Int64 = 1_000_000
    static let maxConcurrentFolders = 4
    /// How many blocked folders the scan keeps for the "Folders blocked" list.
    static let maxUnreadableListed = 1_000
    static let resourceKeys: [URLResourceKey] = [
        .isDirectoryKey, .isSymbolicLinkKey, .totalFileAllocatedSizeKey,
        .fileAllocatedSizeKey, .linkCountKey, .contentAccessDateKey,
    ]

    private struct InodeKey: Hashable { let device: Int32; let inode: UInt64 }

    private let classifier: Classifier
    private let onProgress: @Sendable (ScanProgress) -> Void
    private let lock = NSLock()
    private var seenInodes = Set<InodeKey>()
    private var progress = ScanProgress()
    private var unreadable: [String] = []

    /// On APFS the user's data lives on the Data volume; scanning it covers every user folder,
    /// /Applications, /Library and /private without double-counting the read-only system volume.
    static var defaultRoot: URL {
        let data = URL(fileURLWithPath: "/System/Volumes/Data")
        return FileManager.default.fileExists(atPath: data.appendingPathComponent("Users").path)
            ? data : URL(fileURLWithPath: "/")
    }

    private let displayPrefix: String

    init(classifier: Classifier = Classifier(), root: URL = Scanner.defaultRoot,
         onProgress: @escaping @Sendable (ScanProgress) -> Void) {
        self.classifier = classifier
        self.onProgress = onProgress
        self.displayPrefix = root.path == "/" ? "" : root.path
    }

    /// Scans `root` and returns the tree plus the folders that could not be read.
    func scan(root: URL = Scanner.defaultRoot) async -> (ScanNode, [String]) {
        let rootNode = ScanNode(name: "Macintosh HD", path: "/", url: root,
                                isDirectory: true, classification: .unclassified)
        guard let rootDevice = Self.statInfo(root.path)?.device,
              let contents = list(root, into: rootNode) else {
            return (rootNode, unreadable)
        }

        let siblings = Set(contents.map(\.lastPathComponent))
        var folders: [(URL, Classification)] = []
        var smallBytes: Int64 = 0
        var smallCount = 0

        for url in contents {
            guard let values = try? url.resourceValues(forKeys: Set(Self.resourceKeys)),
                  values.isSymbolicLink != true else { continue }
            if values.isDirectory == true {
                guard Self.statInfo(url.path)?.device == rootDevice else { continue }
                let cls = classifier.classify(path: display(url.path), name: url.lastPathComponent,
                                              isDirectory: true, siblings: siblings,
                                              inherited: rootNode.classification)
                folders.append((url, cls))
            } else {
                addFile(url, values: values, to: rootNode, smallBytes: &smallBytes, smallCount: &smallCount)
            }
        }

        // Scan top-level folders in parallel; each subtree is walked depth-first on its own task.
        await withTaskGroup(of: ScanNode.self) { group in
            var pending = folders[...]
            func startNext() {
                guard let next = pending.popFirst() else { return }
                let (url, cls) = next
                group.addTask { [self] in
                    scanFolder(url, classification: cls, parent: rootNode, device: rootDevice)
                }
            }
            for _ in 0..<Self.maxConcurrentFolders { startNext() }
            for await child in group {
                rootNode.children.append(child)
                rootNode.size += child.size
                rootNode.fileCount += child.fileCount
                rootNode.noteAccess(child.lastAccess)
                startNext()
            }
        }

        addAggregate(to: rootNode, bytes: smallBytes, count: smallCount)
        rootNode.sortChildren()
        report(force: true)
        return (rootNode, unreadable)
    }

    /// Scans one folder again, on its own. The result has no parent yet; the caller puts it in
    /// the tree. Nil when the folder is gone, or sits on another disk than `root`.
    /// Hard links to files outside this folder can't be seen here, so those count in full
    /// until the next full scan.
    func rescan(_ url: URL, inheriting inherited: Classification,
                root: URL = Scanner.defaultRoot) -> (ScanNode, [String])? {
        guard let device = Self.statInfo(root.path)?.device,
              Self.statInfo(url.path)?.device == device,
              let values = try? url.resourceValues(forKeys: [.isDirectoryKey, .isSymbolicLinkKey]),
              values.isDirectory == true, values.isSymbolicLink != true else { return nil }
        let names = (try? FileManager.default.contentsOfDirectory(
            atPath: url.deletingLastPathComponent().path)) ?? []
        let cls = classifier.classify(path: display(url.path), name: url.lastPathComponent,
                                      isDirectory: true, siblings: Set(names), inherited: inherited)
        return (scanFolder(url, classification: cls, parent: nil, device: device), unreadable)
    }

    // MARK: - Walking

    private func scanFolder(_ url: URL, classification: Classification,
                            parent: ScanNode?, device: Int32) -> ScanNode {
        let node = ScanNode(name: url.lastPathComponent, path: display(url.path), url: url,
                            isDirectory: true, classification: classification)
        node.parent = parent
        guard !Task.isCancelled, let contents = list(url, into: node) else { return node }

        let siblings = Set(contents.map(\.lastPathComponent))
        var smallBytes: Int64 = 0
        var smallCount = 0

        for child in contents {
            guard let values = try? child.resourceValues(forKeys: Set(Self.resourceKeys)),
                  values.isSymbolicLink != true else { continue }
            if values.isDirectory == true {
                // Stay on this volume: skip mount points of other disks.
                guard Self.statInfo(child.path)?.device == device else { continue }
                let cls = classifier.classify(path: display(child.path), name: child.lastPathComponent,
                                              isDirectory: true, siblings: siblings,
                                              inherited: node.classification)
                let sub = scanFolder(child, classification: cls, parent: node, device: device)
                node.children.append(sub)
                node.size += sub.size
                node.fileCount += sub.fileCount
                node.noteAccess(sub.lastAccess)
            } else {
                if child.lastPathComponent == ".git", Self.isWorktreeLink(child) { node.isGitWorktree = true }
                addFile(child, values: values, to: node, smallBytes: &smallBytes, smallCount: &smallCount)
            }
        }

        addAggregate(to: node, bytes: smallBytes, count: smallCount)
        node.sortChildren()
        return node
    }

    private func list(_ url: URL, into node: ScanNode) -> [URL]? {
        do {
            return try FileManager.default.contentsOfDirectory(
                at: url, includingPropertiesForKeys: Self.resourceKeys, options: [])
        } catch {
            node.isUnreadable = true
            lock.lock()
            if unreadable.count < Self.maxUnreadableListed { unreadable.append(node.path) }
            lock.unlock()
            return nil
        }
    }

    private func addFile(_ url: URL, values: URLResourceValues, to node: ScanNode,
                         smallBytes: inout Int64, smallCount: inout Int) {
        var size = Int64(values.totalFileAllocatedSize ?? values.fileAllocatedSize ?? 0)
        if (values.linkCount ?? 1) > 1, let info = Self.statInfo(url.path) {
            lock.lock()
            let isNew = seenInodes.insert(InodeKey(device: info.device, inode: info.inode)).inserted
            lock.unlock()
            if !isNew { size = 0 }
        }

        node.size += size
        node.fileCount += 1
        // A folder was last opened when anything in it was.
        node.noteAccess(values.contentAccessDate)
        count(bytes: size, path: url.path)

        if size >= Self.keepFileThreshold {
            let file = ScanNode(name: url.lastPathComponent, path: display(url.path), url: url,
                                isDirectory: false, classification: node.classification)
            file.size = size
            file.fileCount = 1
            file.lastAccess = values.contentAccessDate
            file.parent = node
            node.children.append(file)
        } else {
            smallBytes += size
            smallCount += 1
        }
    }

    private func addAggregate(to node: ScanNode, bytes: Int64, count: Int) {
        guard bytes > 0 else { return }
        let aggregate = ScanNode(name: String(localized: "Smaller files (\(count))"), path: node.path, url: node.url,
                                 isDirectory: false, classification: node.classification)
        aggregate.size = bytes
        aggregate.fileCount = count
        aggregate.isAggregate = true
        aggregate.parent = node
        node.children.append(aggregate)
    }

    // MARK: - Progress

    private func count(bytes: Int64, path: String) {
        lock.lock()
        progress.files += 1
        progress.bytes += bytes
        let shouldReport = progress.files % 5_000 == 0
        if shouldReport { progress.currentPath = display(path) }
        let snapshot = progress
        lock.unlock()
        if shouldReport { onProgress(snapshot) }
    }

    private func report(force: Bool) {
        lock.lock()
        let snapshot = progress
        lock.unlock()
        onProgress(snapshot)
    }

    // MARK: - Helpers

    /// True for the `.git` file of a linked worktree ("gitdir: /repo/.git/worktrees/name").
    /// Submodules also have a `.git` file, but theirs points into `.git/modules`.
    static func isWorktreeLink(_ url: URL) -> Bool {
        guard let handle = try? FileHandle(forReadingFrom: url) else { return false }
        defer { try? handle.close() }
        guard let data = try? handle.read(upToCount: 4096),
              let text = String(data: data, encoding: .utf8),
              text.hasPrefix("gitdir:") else { return false }
        return text.contains("/worktrees/")
    }

    private func display(_ path: String) -> String {
        guard !displayPrefix.isEmpty, path.hasPrefix(displayPrefix) else { return path }
        let stripped = String(path.dropFirst(displayPrefix.count))
        return stripped.isEmpty ? "/" : stripped
    }

    private static func statInfo(_ path: String) -> (device: Int32, inode: UInt64)? {
        var info = stat()
        guard lstat(path, &info) == 0 else { return nil }
        return (info.st_dev, info.st_ino)
    }
}
