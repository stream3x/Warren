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
