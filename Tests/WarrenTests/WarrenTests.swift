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
    func testCommandIsPulledOutForCopying() {
        let parts = InstructionsView.split("Run `xcrun simctl delete unavailable`, or delete simulators in Xcode › Devices.")
        XCTAssertEqual(parts.command, "xcrun simctl delete unavailable")
        XCTAssertEqual(parts.rest, "Or delete simulators in Xcode › Devices.")
    }

    func testTextWithoutCommandIsKept() {
        let parts = InstructionsView.split("In Finder choose Finder › Empty Trash.")
        XCTAssertNil(parts.command)
        XCTAssertEqual(parts.rest, "In Finder choose Finder › Empty Trash.")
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
