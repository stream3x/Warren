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
