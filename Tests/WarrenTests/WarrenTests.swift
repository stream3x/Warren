import CoreGraphics
import XCTest
@testable import Warren

final class TreemapLayoutTests: XCTestCase {
    func testAreasAreProportionalAndInsideBounds() {
        let bounds = CGRect(x: 0, y: 0, width: 600, height: 400)
        let values: [Double] = [60, 25, 10, 4, 1]
        let rects = TreemapLayout.squarify(values, in: bounds)

        XCTAssertEqual(rects.count, values.count)
        let total = values.reduce(0, +)
        for (value, rect) in zip(values, rects) {
            let expected = Double(bounds.width * bounds.height) * value / total
            XCTAssertEqual(Double(rect.width * rect.height), expected, accuracy: 1)
            XCTAssertTrue(bounds.insetBy(dx: -0.5, dy: -0.5).contains(rect))
        }
    }

    func testZeroValuesGetEmptyRects() {
        let rects = TreemapLayout.squarify([10, 0, 5], in: CGRect(x: 0, y: 0, width: 100, height: 100))
        XCTAssertEqual(rects[1], .zero)
        XCTAssertGreaterThan(rects[2].width, 0)
    }

    private func folder(_ name: String, size: Int64, _ children: [ScanNode] = []) -> ScanNode {
        let n = ScanNode(name: name, path: "/\(name)", url: URL(fileURLWithPath: "/\(name)"),
                         isDirectory: true, classification: .unclassified)
        n.size = size
        n.children = children
        children.forEach { $0.parent = n }
        return n
    }

    func testFolderThatIsMostlyOneSubfolderShowsItsContents() {
        // /Users is 95% /Users/alex: draw what's in alex, keeping Shared beside it.
        let docs = folder("Documents", size: 60), library = folder("Library", size: 35)
        let alex = folder("alex", size: 95, [docs, library])
        let shared = folder("Shared", size: 5, [folder("x", size: 5)])
        let users = folder("Users", size: 100, [alex, shared])

        let (items, through) = TreemapLayout.contents(of: users)
        XCTAssertEqual(through.map(\.name), ["alex"])
        XCTAssertEqual(items.map(\.name), ["Documents", "Library", "Shared"])
        XCTAssertEqual(items.reduce(0) { $0 + $1.size }, users.size)
    }

    func testBalancedFolderIsNotSeenThrough() {
        let a = folder("a", size: 60, [folder("a1", size: 60)])
        let b = folder("b", size: 40, [folder("b1", size: 40)])
        let (items, through) = TreemapLayout.contents(of: folder("top", size: 100, [a, b]))
        XCTAssertTrue(through.isEmpty)
        XCTAssertEqual(items.map(\.name), ["a", "b"])
    }

    func testGroupColorsAreDistinct() {
        let colors = CleanupGroup.allCases.map(\.mapRGB)
        XCTAssertEqual(Set(colors).count, colors.count)
    }
}

final class ClassifierTests: XCTestCase {
    let classifier = Classifier(currentUser: "alex")

    private func classify(_ path: String, siblings: Set<String> = [],
                          inherited: Classification = .unclassified) -> Classification {
        let name = String(path.split(separator: "/").last ?? "")
        return classifier.classify(path: path, name: name, isDirectory: true,
                                   siblings: siblings, inherited: inherited)
    }

    func testHomeRules() {
        XCTAssertEqual(classify("/Users/alex/Library/Caches").group, .appCaches)
        XCTAssertEqual(classify("/Users/alex/Library/Caches/Homebrew").group, .developerCaches)
        XCTAssertEqual(classify("/Users/alex/Library/Containers/com.docker.docker").safety, .managed)
        XCTAssertEqual(classify("/Users/alex/.Trash").group, .trash)
    }

    func testOtherUsersAreSizedNotCleaned() {
        let result = classify("/Users/sam")
        XCTAssertEqual(result.group, .otherUsers)
        XCTAssertEqual(result.safety, .review)
    }

    func testBuildOutputNeedsProjectMarker() {
        XCTAssertEqual(classify("/Users/alex/code/app/node_modules", siblings: ["package.json"]).group,
                       .buildOutput)
        XCTAssertEqual(classify("/Users/alex/code/app/build", siblings: ["notes.txt"]).group, .other)
    }

    func testBuildOutputIgnoredInsideCaches() {
        let cache = Classification(group: .developerCaches, safety: .safe)
        XCTAssertEqual(classify("/Users/alex/.npm/_cacache/node_modules",
                                siblings: ["package.json"], inherited: cache).group,
                       .developerCaches)
    }

    /// npm, editor extensions and apps come with a package.json beside their node_modules and dist,
    /// just like a project, but nothing can build them again.
    func testInstalledToolsAreNotBuildOutput() {
        for path in [
            "/opt/homebrew/lib/node_modules/npm/node_modules",
            "/opt/homebrew/Cellar/tool/1.0/libexec/node_modules",
            "/Users/alex/.nvm/versions/node/v22.1.0/lib/node_modules/npm/node_modules",
            "/Users/alex/actions-runner/externals/node20/lib/node_modules/npm/node_modules",
            "/Users/alex/tools/node/lib/node_modules/corepack/dist",
            "/Users/alex/.vscode/extensions/some.extension-1.0/node_modules",
            "/Users/alex/.vscode/extensions/some.extension-1.0/dist",
            "/Users/alex/.bun/install/global/node_modules",
            "/Users/alex/Library/pnpm/global/5/node_modules",
            "/Users/alex/Desktop/Editor.app/Contents/Resources/app/node_modules",
        ] {
            let result = classify(path, siblings: ["package.json"])
            XCTAssertEqual(result.group, .other, path)
            XCTAssertEqual(result.safety, .review, path)
        }
    }

    func testProjectsInUnusualPlacesAreStillBuildOutput() {
        for path in [
            "/Users/alex/code/app/.claude/worktrees/fix/node_modules",
            "/Users/alex/actions-runner/_work/app/app/node_modules",
            "/Users/alex/Library/Mobile Documents/com~apple~CloudDocs/app/node_modules",
            "/Users/alex/code/todo.app/dist",
        ] {
            XCTAssertEqual(classify(path, siblings: ["package.json"]).safety, .safe, path)
        }
    }

    func testCachesInsideInstalledToolsAreStillSafe() {
        XCTAssertEqual(classify("/opt/homebrew/lib/python3.14/__pycache__").safety, .safe)
        XCTAssertEqual(classify("/Users/alex/.npm/_npx").group, .developerCaches)
    }

    func testRootRules() {
        XCTAssertEqual(classify("/Applications").group, .applications)
        XCTAssertEqual(classify("/private").group, .system)
    }
}

@MainActor
final class GroupTotalsTests: XCTestCase {
    private func node(_ path: String, _ group: CleanupGroup, size: Int64,
                      children: [ScanNode] = []) -> ScanNode {
        let n = ScanNode(name: String(path.split(separator: "/").last ?? ""), path: path,
                         url: URL(fileURLWithPath: path), isDirectory: true,
                         classification: Classification(group: group, safety: .review))
        n.size = size
        n.children = children
        for child in children { child.parent = n }
        return n
    }

    func testNestedGroupsAreCountedOnce() {
        // /Users/alex (other, 100) contains Library (appData, 70) which contains Caches (appCaches, 20).
        let caches = node("/Users/alex/Library/Caches", .appCaches, size: 20)
        let library = node("/Users/alex/Library", .appData, size: 70, children: [caches])
        let home = node("/Users/alex", .other, size: 100, children: [library])
        let root = node("/", .other, size: 100, children: [home])

        let totals = AppModel.groupTotals(in: root)
        XCTAssertEqual(totals[.appCaches], 20)
        XCTAssertEqual(totals[.appData], 50)
        XCTAssertEqual(totals[.other], 30)
        XCTAssertEqual(totals.values.reduce(0, +), root.size)
    }

    func testGroupListsWhatIsInsideItsFolders() {
        // ~/Library/Caches (appCaches) holds one folder per app.
        let chrome = node("/Users/alex/Library/Caches/Chrome", .appCaches, size: 30)
        let slack = node("/Users/alex/Library/Caches/Slack", .appCaches, size: 50)
        let caches = node("/Users/alex/Library/Caches", .appCaches, size: 80, children: [chrome, slack])
        let library = node("/Users/alex/Library", .other, size: 80, children: [caches])
        let home = node("/Users/alex", .other, size: 80, children: [library])
        let root = node("/", .other, size: 80, children: [home])

        XCTAssertEqual(AppModel.groupItems(.appCaches, in: root).map(\.name), ["Slack", "Chrome"])
    }

    func testGroupItemsLeaveOutOtherGroups() {
        // Other files: /Users/alex holds Documents (other, 40) and Library/Caches (appCaches, 60).
        let docs = node("/Users/alex/Documents", .other, size: 40)
        let caches = node("/Users/alex/Library/Caches", .appCaches, size: 60)
        let library = node("/Users/alex/Library", .other, size: 60, children: [caches])
        let home = node("/Users/alex", .other, size: 100, children: [docs, library])
        let users = node("/Users", .other, size: 100, children: [home])
        let root = node("/", .other, size: 100, children: [users])

        let items = AppModel.groupItems(.other, in: root)
        XCTAssertEqual(items.map(\.name), ["Documents"])
        XCTAssertEqual(items.reduce(0) { $0 + $1.size }, 40)
    }

    @MainActor
    func testBackFromAGroupItemReturnsToTheGroupMap() {
        let chrome = node("/Users/alex/Library/Caches/Chrome", .appCaches, size: 30,
                          children: [node("/Users/alex/Library/Caches/Chrome/Default", .appCaches, size: 30)])
        let caches = node("/Users/alex/Library/Caches", .appCaches, size: 30, children: [chrome])
        let library = node("/Users/alex/Library", .other, size: 30, children: [caches])
        let home = node("/Users/alex", .other, size: 30, children: [library])
        let root = node("/", .other, size: 30, children: [home])

        let model = AppModel()
        model.isGone = { _ in false }
        model.root = root
        model.sidebarSelection = .group(.appCaches)
        XCTAssertEqual(model.mapScope?.title, "App caches")

        model.zoom(into: chrome)
        XCTAssertNil(model.mapScope)
        model.zoomOut()
        XCTAssertTrue(model.focus === root)
        XCTAssertEqual(model.mapScope?.title, "App caches")
    }

    func testOldFilesAreLargeAndUnopenedForAYear() {
        let now = Date(timeIntervalSince1970: 2_000_000_000)
        func file(_ name: String, size: Int64, daysAgo: Double) -> ScanNode {
            let n = ScanNode(name: name, path: "/Users/alex/\(name)", url: URL(fileURLWithPath: "/Users/alex/\(name)"),
                             isDirectory: false, classification: Classification(group: .other, safety: .review))
            n.size = size
            n.lastAccess = now.addingTimeInterval(-daysAgo * 24 * 3600)
            return n
        }
        let old = file("old.mov", size: 300_000_000, daysAgo: 400)
        let recent = file("recent.mov", size: 300_000_000, daysAgo: 30)
        let small = file("small.txt", size: 1_000, daysAgo: 400)
        let root = node("/", .other, size: 600_001_000, children: [old, recent, small])

        XCTAssertEqual(AppModel.oldFiles(in: root, now: now).map(\.name), ["old.mov"])
    }

    func testBuildOutputFoldersAreTheItems() {
        let modules = node("/Users/alex/app/node_modules", .buildOutput, size: 70,
                           children: [node("/Users/alex/app/node_modules/react", .buildOutput, size: 70)])
        let app = node("/Users/alex/app", .other, size: 70, children: [modules])
        let root = node("/", .other, size: 70, children: [app])

        XCTAssertEqual(AppModel.groupItems(.buildOutput, in: root).map(\.name), ["node_modules"])
    }
}

@MainActor
final class SuggestionTests: XCTestCase {
    private func node(_ path: String, _ group: CleanupGroup, _ safety: Safety, size: Int64,
                      isDirectory: Bool = true, children: [ScanNode] = []) -> ScanNode {
        let n = ScanNode(name: String(path.split(separator: "/").last ?? ""), path: path,
                         url: URL(fileURLWithPath: path), isDirectory: isDirectory,
                         classification: Classification(group: group, safety: safety))
        n.size = size
        n.children = children
        for child in children { child.parent = n }
        return n
    }

    func testSafeSuggestionsComeFirstAndSmallOnesAreDropped() {
        let gb: Int64 = 1_000_000_000
        let npm = node("/Users/alex/.npm", .developerCaches, .safe, size: 2 * gb)
        let tiny = node("/Users/alex/Library/Caches", .appCaches, .safe, size: 1_000)
        let docker = node("/Users/alex/Library/Containers/com.docker.docker", .docker, .managed, size: 10 * gb)
        let home = node("/Users/alex", .other, .review, size: 12 * gb + 1_000,
                        children: [npm, tiny, docker])
        let root = node("/", .other, .review, size: home.size, children: [home])

        let model = AppModel()
        model.isGone = { _ in false }
        let suggestions = Suggestion.make(from: root, canSelect: model.canSelect)

        XCTAssertEqual(suggestions.map(\.id), ["developerCaches", CleanupGroup.docker.rawValue])
        XCTAssertEqual(suggestions.first?.size, 2 * gb)
        XCTAssertTrue(suggestions[0].items.allSatisfy(model.canSelect))
    }

    func testCombinedSizeCountsNestedItemsOnce() {
        let brew = node("/Users/alex/Library/Caches/Homebrew", .developerCaches, .safe, size: 2)
        let caches = node("/Users/alex/Library/Caches", .appCaches, .safe, size: 10, children: [brew])
        let a = Suggestion(id: "a", title: "", detail: "", symbol: "", safety: .safe, group: nil,
                           items: [caches], kind: .select)
        let b = Suggestion(id: "b", title: "", detail: "", symbol: "", safety: .safe, group: nil,
                           items: [brew], kind: .select)
        XCTAssertEqual(Suggestion.combinedSize(of: [a, b]), 10)
    }

    func testInstallersBackupsAndEmulatorsGetTheirOwnCards() {
        let gb: Int64 = 1_000_000_000
        let dmg = node("/Users/alex/Downloads/Tool.dmg", .downloads, .review, size: gb, isDirectory: false)
        let appDmg = node("/Users/alex/Library/Application Support/X/disk.dmg", .appData, .review,
                          size: gb, isDirectory: false)
        let downloads = node("/Users/alex/Downloads", .downloads, .review, size: gb, children: [dmg])
        let phone = node("/Users/alex/Library/Application Support/MobileSync/Backup/00008", .appData, .review, size: 3 * gb)
        let backup = node("/Users/alex/Library/Application Support/MobileSync/Backup", .appData, .review,
                          size: 3 * gb, children: [phone])
        let sync = node("/Users/alex/Library/Application Support/MobileSync", .appData, .review,
                        size: 3 * gb, children: [backup])
        let x = node("/Users/alex/Library/Application Support/X", .appData, .review, size: gb, children: [appDmg])
        let support = node("/Users/alex/Library/Application Support", .appData, .review,
                           size: 4 * gb, children: [sync, x])
        let library = node("/Users/alex/Library", .other, .review, size: 4 * gb, children: [support])
        let pixel = node("/Users/alex/.android/avd/Pixel.avd", .other, .review, size: 8 * gb)
        let avd = node("/Users/alex/.android/avd", .other, .review, size: 8 * gb, children: [pixel])
        let android = node("/Users/alex/.android", .other, .review, size: 8 * gb, children: [avd])
        let home = node("/Users/alex", .other, .review, size: 13 * gb, children: [downloads, library, android])
        let users = node("/Users", .other, .review, size: home.size, children: [home])
        let root = node("/", .other, .review, size: home.size, children: [users])

        XCTAssertTrue(Suggestion.find("/Users/alex/.android/avd", in: root) === avd)
        XCTAssertNil(Suggestion.find("/Users/alex/missing", in: root))

        let model = AppModel()
        model.isGone = { _ in false }
        let byID = Dictionary(uniqueKeysWithValues: Suggestion.make(from: root, canSelect: model.canSelect,
                                                                    home: "/Users/alex").map { ($0.id, $0) })
        // Installers in your own folders only, not ones apps keep in Library.
        XCTAssertEqual(byID["installers"]?.items.map(\.name), ["Tool.dmg"])
        XCTAssertEqual(byID["deviceBackups"]?.items.map(\.name), ["00008"])
        XCTAssertEqual(byID["androidEmulators"]?.items.map(\.name), ["Pixel.avd"])
        XCTAssertFalse(byID["androidEmulators"]?.kind.isSelectable ?? true)
    }
}

final class TreemapPaletteTests: XCTestCase {
    private func node(_ path: String, _ group: CleanupGroup = .other) -> ScanNode {
        ScanNode(name: String(path.split(separator: "/").last ?? ""), path: path,
                 url: URL(fileURLWithPath: path), isDirectory: true,
                 classification: Classification(group: group, safety: .review))
    }

    func testSystemFoldersHaveFixedColors() {
        XCTAssertEqual(TreemapPalette.rgb(for: node("/System", .system)), TreemapPalette.fixed["/System"])
        XCTAssertEqual(TreemapPalette.rgb(for: node("/Users/alex/Library", .appData)),
                       TreemapPalette.rgb(for: node("/Users/sam/Library", .appData)))
    }

    func testOtherFoldersAreStableAndVaried() {
        XCTAssertEqual(TreemapPalette.stableHash("/Users/alex/code"), TreemapPalette.stableHash("/Users/alex/code"))
        let colors = Set(["code", "Movies", "Music", "Documents", "Desktop", "Pictures"]
            .map { TreemapPalette.rgb(for: node("/Users/alex/\($0)")) })
        XCTAssertGreaterThanOrEqual(colors.count, 5)
    }

    func testFolderColorsComeFromTheIconPalette() {
        let rgb = TreemapPalette.rgb(for: node("/Users/alex/code"))
        XCTAssertTrue(TreemapPalette.variants.contains(rgb))
    }

    func testLabelsContrastWithTiles() {
        XCTAssertEqual(TreemapPalette.labelColor(on: Theme.yellowRGB), Theme.navy)
        XCTAssertEqual(TreemapPalette.labelColor(on: Theme.navyRGB), Theme.cream)
        // Light purple: cream on it is only about 2:1, navy is about 7:1.
        XCTAssertEqual(TreemapPalette.labelColor(on: Theme.purpleRGB.mixed(with: Theme.creamRGB, 0.3)), Theme.navy)
    }
}

final class BlockedFoldersTests: XCTestCase {
    private let paths = [
        "/private/var/db/diagnostics",
        "/Users/alex/Library/Mail",
        "/Users/sam/Documents",
        "/.Spotlight-V100",
        "/Users/Shared/locked",
    ]

    func testFoldersAreSortedByReasonWithFixableFirst() {
        let sections = BlockedFolders.sections(for: paths, currentUser: "alex", hasFullDiskAccess: false)
        XCTAssertEqual(sections.map(\.reason), [.privacy, .otherAccounts, .system])
        XCTAssertEqual(sections[0].paths, ["/Users/alex/Library/Mail"])
        XCTAssertEqual(sections[1].paths, ["/Users/sam/Documents"])
        XCTAssertEqual(sections[2].paths, ["/.Spotlight-V100", "/private/var/db/diagnostics", "/Users/Shared/locked"])
    }

    func testOwnFoldersStillBlockedWithFullDiskAccessAreMacOSOnly() {
        let sections = BlockedFolders.sections(for: paths, currentUser: "alex", hasFullDiskAccess: true)
        XCTAssertEqual(sections.first?.reason, .protectedInHome)
        XCTAssertFalse(sections.contains { $0.reason == .privacy })
    }
}

final class InstructionsTests: XCTestCase {
    func testManagedGroupsCarryTheirCommandApartFromTheText() {
        // The command is kept out of the translated text, so it is never translated.
        XCTAssertEqual(CleanupGroup.xcode.managedCommand, "xcrun simctl delete unavailable")
        XCTAssertEqual(CleanupGroup.docker.managedCommand, "docker system prune -a")
        XCTAssertFalse(CleanupGroup.xcode.managedAlternative?.contains("xcrun") ?? true)
        XCTAssertNil(CleanupGroup.appData.managedCommand)
    }
}

final class TerminalCommandTests: XCTestCase {
    func testScriptRunsTheCommandAndShowsIt() {
        let script = TerminalCommand.script(for: "docker system prune -a")
        XCTAssertTrue(script.hasPrefix("#!/bin/zsh\n"))
        XCTAssertTrue(script.contains("\ndocker system prune -a\n"))
        XCTAssertTrue(script.contains("print -P '%B$ docker system prune -a%b'"))
    }

    func testShownCommandIsEscaped() {
        let script = TerminalCommand.script(for: "echo 50% 'done'")
        XCTAssertTrue(script.contains("print -P '%B$ echo 50%% '\\''done'\\''%b'"))
    }

    func testScriptIsValidZsh() throws {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("warren-test-\(UUID()).zsh")
        try TerminalCommand.script(for: "echo hi").write(to: url, atomically: true, encoding: .utf8)
        defer { try? FileManager.default.removeItem(at: url) }
        let check = Process()
        check.executableURL = URL(fileURLWithPath: "/bin/zsh")
        check.arguments = ["-n", url.path]
        try check.run()
        check.waitUntilExit()
        XCTAssertEqual(check.terminationStatus, 0)
    }

    /// Runs the real script and waits for the notification that starts the rescan.
    @MainActor private func runToEnd(_ command: String) async throws {
        let id = UUID().uuidString
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("warren-test-\(id).zsh")
        let script = TerminalCommand.script(for: command, notification: "warren-test.\(id)")
        try script.write(to: url, atomically: true, encoding: .utf8)
        let finished = expectation(description: "finished")
        TerminalCommand.observeOnce("warren-test.\(id)") { finished.fulfill() }
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/zsh")
        process.arguments = [url.path]
        process.standardOutput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        try process.run()
        await fulfillment(of: [finished], timeout: 10)
    }

    @MainActor func testScriptReportsWhenItEnds() async throws {
        try await runToEnd("true")
    }

    @MainActor func testScriptReportsWhenItIsInterrupted() async throws {
        try await runToEnd("kill -INT $$")
    }

    @MainActor func testScriptReportsWhenItsWindowIsClosed() async throws {
        try await runToEnd("kill -HUP $$")
    }
}

@MainActor
final class RescanTests: XCTestCase {
    private var base: URL!

    override func setUpWithError() throws {
        // Listing a folder gives /private/var paths, so start from one.
        let temporary = FileManager.default.temporaryDirectory.path
        base = URL(fileURLWithPath: temporary.hasPrefix("/var/") ? "/private" + temporary : temporary)
            .appendingPathComponent("warren-rescan-\(UUID())")
        try write("cache/sub/big", 4_000_000)
        try write("cache/other", 2_000_000)
        try write("keep/file", 3_000_000)
    }

    override func tearDown() { try? FileManager.default.removeItem(at: base) }

    private func write(_ path: String, _ size: Int) throws {
        let url = base.appendingPathComponent(path)
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data(repeating: 1, count: size).write(to: url)
    }

    /// `scannedAt` stays nil, so nothing is written to the saved scans.
    private func scannedModel() async -> AppModel {
        let model = AppModel()
        model.root = await Scanner(root: base) { _ in }.scan(root: base).0
        model.focus = model.root
        return model
    }

    private func rescan(_ model: AppModel, _ paths: String...) async throws {
        model.rescan(paths.map { base.appendingPathComponent($0) })
        XCTAssertFalse(model.rescanningPaths.isEmpty)
        for _ in 0..<500 where !model.rescanningPaths.isEmpty { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertTrue(model.rescanningPaths.isEmpty)
    }

    private func node(_ path: String, in model: AppModel) -> ScanNode? {
        AppModel.folder(at: base.appendingPathComponent(path), in: model.root!)
    }

    func testOnlyTheGivenFolderIsScannedAgain() async throws {
        let model = await scannedModel()
        let root = model.root!, keep = node("keep", in: model)!
        let before = root.size, sub = node("cache/sub", in: model)!.size
        try FileManager.default.removeItem(at: base.appendingPathComponent("cache/sub"))
        try write("keep/new", 5_000_000)

        try await rescan(model, "cache", "cache/sub")
        XCTAssertEqual(root.size, before - sub)
        XCTAssertEqual(root.size, root.children.reduce(0) { $0 + $1.size })
        XCTAssertTrue(node("keep", in: model) === keep, "other folders are left alone")
        XCTAssertEqual(model.totals[.all], root.size)
    }

    func testGoneFolderIsTakenOutAndARecreatedOneComesBack() async throws {
        let model = await scannedModel()
        let before = model.root!.size
        try FileManager.default.removeItem(at: base.appendingPathComponent("cache"))
        try await rescan(model, "cache")
        XCTAssertNil(node("cache", in: model))

        try write("cache/other", 2_000_000)
        try await rescan(model, "cache")
        XCTAssertNotNil(node("cache", in: model))
        XCTAssertLessThan(model.root!.size, before)
    }

    /// The real root is /System/Volumes/Data, but macOS lists its folders as /Users, /private…
    func testWorksUnderTheDataVolume() async throws {
        let data = URL(fileURLWithPath: "/System/Volumes/Data")
        try XCTSkipUnless(FileManager.default.fileExists(atPath: data.path + base.path))
        for prefix in ["", data.path] {  // a fresh scan's paths, then a saved scan's
            let model = AppModel()
            let root = ScanNode(name: "Macintosh HD", path: "/", url: data,
                                isDirectory: true, classification: .unclassified)
            var parent = root, path = ""
            for name in base.pathComponents.dropFirst() {
                path += "/" + name
                let child = ScanNode(name: name, path: path, url: URL(fileURLWithPath: prefix + path),
                                     isDirectory: true, classification: .unclassified)
                parent.attach(child)
                parent = child
            }
            model.root = root
            model.focus = parent
            model.rescan([parent.url])
            XCTAssertFalse(model.rescanningPaths.isEmpty)
            for _ in 0..<500 where !model.rescanningPaths.isEmpty { try await Task.sleep(for: .milliseconds(10)) }
            XCTAssertGreaterThanOrEqual(root.size, 9_000_000)
            XCTAssertEqual(model.focus?.path, base.path)
            XCTAssertFalse(model.focus === parent)
        }
    }

    func testMapAndSelectionFollowTheRescannedFolder() async throws {
        let model = await scannedModel()
        let sub = node("cache/sub", in: model)!
        model.focus = sub
        model.setSelected(sub, true)
        try await rescan(model, "cache")
        let new = node("cache/sub", in: model)!
        XCTAssertFalse(new === sub)
        XCTAssertTrue(model.focus === new)
        XCTAssertEqual(model.effectiveSelection.map(ObjectIdentifier.init), [ObjectIdentifier(new)])

        try FileManager.default.removeItem(at: base.appendingPathComponent("cache/sub"))
        try await rescan(model, "cache")
        XCTAssertTrue(model.focus === node("cache", in: model), "goes to the nearest folder still there")
        XCTAssertTrue(model.effectiveSelection.isEmpty)
    }
}

@MainActor
final class MakeupTests: XCTestCase {
    func testFolderTakesTheGroupOfMostOfItsBytes() {
        func node(_ path: String, _ group: CleanupGroup, _ safety: Safety, size: Int64, _ children: [ScanNode] = []) -> ScanNode {
            let n = ScanNode(name: path, path: path, url: URL(fileURLWithPath: path), isDirectory: true,
                             classification: Classification(group: group, safety: safety))
            n.size = size
            n.children = children
            children.forEach { $0.parent = n }
            return n
        }
        // ~/Library is "Other files" but 80 of its 100 bytes are Application data.
        let support = node("/L/Application Support", .appData, .review, size: 80)
        let caches = node("/L/Caches", .appCaches, .safe, size: 15)
        let library = node("/L", .other, .review, size: 100, [support, caches])

        let makeup = AppModel.makeup(of: library)
        XCTAssertEqual(makeup.group, .appData)
        XCTAssertEqual(makeup.safety, .review)
    }
}

final class ItemListRowsTests: XCTestCase {
    private func file(_ name: String, size: Int64, accessed: Date? = nil) -> ScanNode {
        let n = ScanNode(name: name, path: "/data/\(name)", url: URL(fileURLWithPath: "/data/\(name)"),
                         isDirectory: false, classification: .unclassified)
        n.size = size
        n.lastAccess = accessed
        return n
    }

    private let bySize = [KeyPathComparator(\ScanNode.size, order: .reverse)]

    func testSmallItemsAreFoldedUntilShown() {
        let items = [file("big", size: 5_000_000), file("tiny", size: 10), file("small", size: 900_000)]
        let folded = ItemListRows(items: items, filter: "", showsSmall: false, sortOrder: bySize)
        XCTAssertEqual(folded.shown.map(\.name), ["big"])
        XCTAssertEqual(folded.hiddenSmallCount, 2)
        XCTAssertEqual(folded.hiddenSmallBytes, 900_010)

        let all = ItemListRows(items: items, filter: "", showsSmall: true, sortOrder: bySize)
        XCTAssertEqual(all.shown.map(\.name), ["big", "small", "tiny"])
        XCTAssertEqual(all.hiddenSmallCount, 0)
    }

    func testFilterMatchesNameOrPathIgnoringCase() {
        let items = [file("Movie.mov", size: 5_000_000), file("notes.txt", size: 2_000_000)]
        let rows = ItemListRows(items: items, filter: "MOV", showsSmall: false, sortOrder: bySize)
        XCTAssertEqual(rows.shown.map(\.name), ["Movie.mov"])
        let byPath = ItemListRows(items: items, filter: "/data/", showsSmall: false, sortOrder: bySize)
        XCTAssertEqual(byPath.shown.count, 2)
    }

    func testSortsByLastOpenedWithUnknownOldest() {
        let items = [file("never", size: 3_000_000),
                     file("new", size: 2_000_000, accessed: Date(timeIntervalSince1970: 2_000)),
                     file("old", size: 4_000_000, accessed: Date(timeIntervalSince1970: 1_000))]
        let rows = ItemListRows(items: items, filter: "", showsSmall: false,
                                sortOrder: [KeyPathComparator(\ScanNode.lastAccessForSorting)])
        XCTAssertEqual(rows.shown.map(\.name), ["never", "old", "new"])
    }

    func testFolderKeepsNewestAccessDate() {
        let folder = ScanNode(name: "f", path: "/f", url: URL(fileURLWithPath: "/f"),
                              isDirectory: true, classification: .unclassified)
        folder.noteAccess(Date(timeIntervalSince1970: 100))
        folder.noteAccess(nil)
        folder.noteAccess(Date(timeIntervalSince1970: 50))
        XCTAssertEqual(folder.lastAccess, Date(timeIntervalSince1970: 100))
    }
}

@MainActor
final class NavigationAndSearchTests: XCTestCase {
    private func folder(_ path: String, size: Int64, _ children: [ScanNode] = []) -> ScanNode {
        let n = ScanNode(name: String(path.split(separator: "/").last ?? "/"), path: path,
                         url: URL(fileURLWithPath: path), isDirectory: true, classification: .unclassified)
        n.size = size
        n.children = children
        children.forEach { $0.parent = n }
        return n
    }

    func testBackForwardRemembersFolders() {
        let deep = folder("/a/b/c", size: 1, [folder("/a/b/c/d", size: 1)])
        let b = folder("/a/b", size: 1, [deep])
        let a = folder("/a", size: 1, [b])
        let root = folder("/", size: 1, [a])
        let model = AppModel()
        model.isGone = { _ in false }
        model.root = root
        model.focus = root

        model.zoom(into: a)
        model.zoom(into: b)
        XCTAssertTrue(model.canGoBack)
        XCTAssertFalse(model.canGoForward)

        model.goBack()
        XCTAssertTrue(model.focus === a)
        model.goBack()
        XCTAssertTrue(model.focus === root)
        XCTAssertFalse(model.canGoBack)
        model.goForward()
        XCTAssertTrue(model.focus === a)

        // Going somewhere new clears Forward, like a browser.
        model.zoom(into: b)
        model.zoom(into: deep)
        model.goBack()
        model.zoom(into: b.children[0])
        XCTAssertFalse(model.canGoForward)
    }

    func testSearchFindsNamesAnywhereAndSkipsNestedMatches() {
        let inner = folder("/p/node_modules/x/node_modules", size: 10)
        let x = folder("/p/node_modules/x", size: 10, [inner])
        let outer = folder("/p/node_modules", size: 30, [x])
        let other = folder("/q/Node_Modules", size: 50)
        let root = folder("/", size: 80, [folder("/p", size: 30, [outer]), folder("/q", size: 50, [other])])

        let results = AppModel.search("node_mod", in: root)
        XCTAssertEqual(results.map(\.path), ["/q/Node_Modules", "/p/node_modules"])
        XCTAssertTrue(AppModel.search("   ", in: root).isEmpty)
    }
}

final class ScanArchiveTests: XCTestCase {
    private func node(_ name: String, in parent: ScanNode?, size: Int64, isDirectory: Bool = true,
                      group: CleanupGroup = .other, safety: Safety = .review) -> ScanNode {
        let path = parent.map { $0.path == "/" ? "/" + name : $0.path + "/" + name } ?? "/"
        let url = parent.map { $0.url.appendingPathComponent(name) } ?? URL(fileURLWithPath: "/System/Volumes/Data")
        let n = ScanNode(name: parent == nil ? "Macintosh HD" : name, path: path, url: url,
                         isDirectory: isDirectory, classification: Classification(group: group, safety: safety))
        n.size = size
        n.parent = parent
        parent?.children.append(n)
        return n
    }

    func testSavedScanRoundTrips() throws {
        let root = node("", in: nil, size: 100)
        let users = node("Users", in: root, size: 90)
        let caches = node("Caches", in: users, size: 60, group: .appCaches, safety: .safe)
        let movie = node("film.mov", in: users, size: 25, isDirectory: false, group: .media)
        movie.lastAccess = Date(timeIntervalSince1970: 1_700_000_000)
        let small = node("", in: users, size: 5, isDirectory: false)
        small.isAggregate = true
        small.fileCount = 12
        caches.isRuleMatch = true
        root.fileCount = 14

        let archive = ScanArchive(root: root, date: Date(timeIntervalSince1970: 1_800_000_000), unreadable: ["/x"])
        let data = try JSONEncoder().encode(archive)
        let tree = try XCTUnwrap(try JSONDecoder().decode(ScanArchive.self, from: data).makeTree())

        XCTAssertEqual(tree.url.path, "/System/Volumes/Data")
        XCTAssertEqual(tree.children.map(\.name), ["Users"])
        let restoredUsers = tree.children[0]
        XCTAssertEqual(restoredUsers.children.map(\.path), ["/Users/Caches", "/Users/film.mov", "/Users"])
        XCTAssertEqual(restoredUsers.children[0].group, .appCaches)
        XCTAssertEqual(restoredUsers.children[0].safety, .safe)
        XCTAssertTrue(restoredUsers.children[0].isRuleMatch)
        XCTAssertEqual(restoredUsers.children[1].lastAccess, movie.lastAccess)
        XCTAssertFalse(restoredUsers.children[1].isDirectory)
        XCTAssertEqual(restoredUsers.children[1].url.path, "/System/Volumes/Data/Users/film.mov")
        XCTAssertTrue(restoredUsers.children[2].isAggregate)
        XCTAssertEqual(restoredUsers.children[2].fileCount, 12)
        XCTAssertTrue(restoredUsers.children[2].parent === restoredUsers)
        XCTAssertEqual(archive.summary.size, 100)
    }

    /// Scans saved by 0.4.1 and earlier call npm's own files Safe.
    func testOldSavedScansLoseTheWrongSafeLabel() throws {
        func add(_ path: String, to root: ScanNode, buildOutputFrom label: String) -> ScanNode {
            var node = root, inside = false
            for name in path.split(separator: "/").map(String.init) {
                if let next = node.children.first(where: { $0.name == name }) { node = next; continue }
                inside = inside || node.path + "/" + name == label
                node = self.node(name, in: node, size: 10, group: inside ? .buildOutput : .other,
                                 safety: inside ? .safe : .review)
            }
            return node
        }
        let root = node("", in: nil, size: 100)
        let npm = "/opt/homebrew/lib/node_modules/npm/node_modules"
        let small = node("", in: add(npm + "/semver", to: root, buildOutputFrom: npm), size: 5,
                         isDirectory: false, group: .buildOutput, safety: .safe)
        small.isAggregate = true
        let python = "/opt/homebrew/lib/python/__pycache__"
        _ = add(python, to: root, buildOutputFrom: python)
        let app = "/code/app/node_modules"
        _ = add(app + "/react/node_modules/x", to: root, buildOutputFrom: app)

        let tree = try XCTUnwrap(ScanArchive(root: root, date: Date(), unreadable: []).makeTree())
        tree.walk { node in
            let isSafe = node.path.hasPrefix(app) || node.path == python
            XCTAssertEqual(node.group, isSafe ? .buildOutput : .other, node.path)
            XCTAssertEqual(node.safety, isSafe ? .safe : .review, node.path)
            return true
        }
    }

    @MainActor func testWorktreeFlagIsSavedAndListedOnce() throws {
        let root = node("", in: nil, size: 100)
        let code = node("code", in: root, size: 100)
        let feature = node("feature", in: code, size: 70)
        let nested = node("nested", in: feature, size: 20)
        let fix = node("fix", in: code, size: 30)
        [feature, nested, fix].forEach { $0.isGitWorktree = true }

        // A worktree inside another is counted with the outer one only.
        XCTAssertEqual(AppModel.worktrees(in: root).map(\.name), ["feature", "fix"])

        let tree = try XCTUnwrap(ScanArchive(root: root, date: Date(), unreadable: []).makeTree())
        XCTAssertEqual(AppModel.worktrees(in: tree).map(\.path), ["/code/feature", "/code/fix"])
        XCTAssertFalse(tree.children[0].isGitWorktree)
    }

    func testWorktreeLinkIsToldApartFromSubmodule() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let worktree = folder.appendingPathComponent("worktree.git")
        try "gitdir: /repo/.git/worktrees/feature\n".write(to: worktree, atomically: true, encoding: .utf8)
        let submodule = folder.appendingPathComponent("submodule.git")
        try "gitdir: ../.git/modules/lib\n".write(to: submodule, atomically: true, encoding: .utf8)

        XCTAssertTrue(Scanner.isWorktreeLink(worktree))
        XCTAssertFalse(Scanner.isWorktreeLink(submodule))
        XCTAssertFalse(Scanner.isWorktreeLink(folder.appendingPathComponent("missing")))
    }

    func testDamagedArchiveIsRefused() {
        var archive = ScanArchive(root: node("", in: nil, size: 1), date: Date(), unreadable: [])
        archive.sizes = []
        XCTAssertNil(archive.makeTree())
    }

    func testOnlyAbsentItemsCountAsMissing() {
        XCTAssertFalse(AppModel.isMissing(URL(fileURLWithPath: NSTemporaryDirectory())))
        XCTAssertTrue(AppModel.isMissing(URL(fileURLWithPath: "/tmp/warren-\(UUID().uuidString)")))
    }
}

@MainActor
final class MissingItemTests: XCTestCase {
    func testActingOnAGoneItemShowsTheMessageAndChangesNothing() {
        let folder = ScanNode(name: "old", path: "/old", url: URL(fileURLWithPath: "/old"),
                              isDirectory: true, classification: Classification(group: .appCaches, safety: .safe))
        let file = ScanNode(name: "f", path: "/old/f", url: URL(fileURLWithPath: "/old/f"),
                            isDirectory: false, classification: Classification(group: .appCaches, safety: .safe))
        folder.children = [file]; file.parent = folder
        let root = ScanNode(name: "Macintosh HD", path: "/", url: URL(fileURLWithPath: "/"),
                            isDirectory: true, classification: .unclassified)
        root.children = [folder]; folder.parent = root
        let model = AppModel()
        model.root = root
        model.focus = root
        model.isGone = { $0.path.hasPrefix("/old") }

        model.zoom(into: folder)
        XCTAssertTrue(model.focus === root)
        XCTAssertEqual(model.missingItemName, "old")

        model.missingItemName = nil
        model.setSelected(file, true)
        model.moveSelectionToTrash()
        XCTAssertEqual(model.missingItemName, "f")
        XCTAssertTrue(root.children.first === folder, "nothing is removed from the scan")
    }
}

final class UpdateCheckTests: XCTestCase {
    private func release(_ v: String, build: Int? = nil) -> ReleaseInfo {
        ReleaseInfo(version: v, build: build, url: URL(string: "https://dutydesk.pro/")!, notes: nil)
    }

    func testComparesVersionsPartByPart() {
        XCTAssertTrue(UpdateChecker.isNewer(release("0.10.0"), thanVersion: "0.9.3", build: 9))
        XCTAssertTrue(UpdateChecker.isNewer(release("1.0"), thanVersion: "0.9.9", build: 1))
        XCTAssertFalse(UpdateChecker.isNewer(release("0.2.0"), thanVersion: "0.2", build: 2))
        XCTAssertFalse(UpdateChecker.isNewer(release("0.1.9"), thanVersion: "0.2.0", build: 1))
        XCTAssertTrue(UpdateChecker.isNewer(release("0.2.0", build: 3), thanVersion: "0.2.0", build: 2))
        XCTAssertFalse(UpdateChecker.isNewer(release("9.9.9"), thanVersion: "dev", build: 0))
    }

    func testReadsTheWebsiteFeed() throws {
        let json = #"{"version":"0.2.0","build":2,"url":"https://dutydesk.pro/warren","notes":"First public version."}"#
        let info = try JSONDecoder().decode(ReleaseInfo.self, from: Data(json.utf8))
        XCTAssertEqual(info.version, "0.2.0")
        XCTAssertEqual(info.url.absoluteString, "https://dutydesk.pro/warren")
    }
}

@MainActor
final class ZoomClickTests: XCTestCase {
    func testAClickZoomLapsesOnItsOwn() async throws {
        let model = AppModel()
        XCTAssertFalse(model.animatesNextZoom, "keyboard and menu navigation don't zoom")
        model.animatesNextZoom = true
        XCTAssertTrue(model.animatesNextZoom)
        try await Task.sleep(for: .milliseconds(600))
        XCTAssertFalse(model.animatesNextZoom, "a click that changed nothing can't make a later jump zoom")
        model.animatesNextZoom = true
        model.animatesNextZoom = false
        XCTAssertFalse(model.animatesNextZoom)
    }
}

final class TrashPermissionTests: XCTestCase {
    func testPermissionErrorsNeedAnAdministrator() {
        // What FileManager.trashItem throws for a file owned by root.
        let noPermission = NSError(domain: NSCocoaErrorDomain, code: NSFileWriteNoPermissionError,
                                   userInfo: [NSUnderlyingErrorKey: NSError(domain: NSOSStatusErrorDomain, code: -5000)])
        XCTAssertTrue(AppModel.needsAdministrator(noPermission))
        XCTAssertTrue(AppModel.needsAdministrator(NSError(domain: NSPOSIXErrorDomain, code: Int(EACCES))))
        XCTAssertFalse(AppModel.needsAdministrator(NSError(domain: NSCocoaErrorDomain, code: NSFileNoSuchFileError)))
    }
}
