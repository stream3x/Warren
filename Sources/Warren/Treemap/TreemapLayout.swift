import CoreGraphics

/// Squarified treemap layout (Bruls, Huizing, van Wijk 2000).
/// Returns one rectangle per value, in the same order. Values should be sorted largest first.
enum TreemapLayout {
    static func squarify(_ values: [Double], in rect: CGRect) -> [CGRect] {
        var result = Array(repeating: CGRect.zero, count: values.count)
        let total = values.reduce(0) { $0 + max(0, $1) }
        guard total > 0, rect.width > 0, rect.height > 0 else { return result }

        let scale = Double(rect.width * rect.height) / total
        let areas = values.map { max(0, $0) * scale }
        var remaining = rect
        var start = 0

        while start < areas.count {
            if areas[start] <= 0 { start += 1; continue }
            let side = Double(min(remaining.width, remaining.height))
            var row = [areas[start]]
            var rowSum = areas[start]
            var end = start + 1

            while end < areas.count, areas[end] > 0 {
                let candidate = row + [areas[end]]
                let candidateSum = rowSum + areas[end]
                if worstRatio(candidate, sum: candidateSum, side: side)
                    <= worstRatio(row, sum: rowSum, side: side) {
                    row = candidate
                    rowSum = candidateSum
                    end += 1
                } else {
                    break
                }
            }

            if remaining.width >= remaining.height {
                // Lay the row out as a column on the left.
                let width = rowSum / Double(remaining.height)
                var y = Double(remaining.minY)
                for index in start..<end where areas[index] > 0 {
                    let height = areas[index] / width
                    result[index] = CGRect(x: Double(remaining.minX), y: y, width: width, height: height)
                    y += height
                }
                remaining = CGRect(x: Double(remaining.minX) + width, y: Double(remaining.minY),
                                   width: max(0, Double(remaining.width) - width),
                                   height: Double(remaining.height))
            } else {
                // Lay the row out across the top.
                let height = rowSum / Double(remaining.width)
                var x = Double(remaining.minX)
                for index in start..<end where areas[index] > 0 {
                    let width = areas[index] / height
                    result[index] = CGRect(x: x, y: Double(remaining.minY), width: width, height: height)
                    x += width
                }
                remaining = CGRect(x: Double(remaining.minX), y: Double(remaining.minY) + height,
                                   width: Double(remaining.width),
                                   height: max(0, Double(remaining.height) - height))
            }
            start = end
        }
        return result
    }

    /// The worst aspect ratio in a row; lower is squarer.
    private static func worstRatio(_ row: [Double], sum: Double, side: Double) -> Double {
        guard sum > 0, side > 0, let largest = row.max(), let smallest = row.min(), smallest > 0 else {
            return .infinity
        }
        let side2 = side * side
        let sum2 = sum * sum
        return max(side2 * largest / sum2, sum2 / (side2 * smallest))
    }
}

/// One drawn rectangle. `top` is the child of the focused folder that the tile belongs to.
struct TreemapTile {
    let node: ScanNode
    let rect: CGRect
    let depth: Int
    let top: ScanNode
}

extension TreemapLayout {
    static let headerHeight: CGFloat = 16
    static let maxTilesPerLevel = 400

    /// Two levels: the focused folder's children, and inside large ones, their children.
    static func tiles(for focus: ScanNode?, in rect: CGRect) -> [TreemapTile] {
        guard let focus else { return [] }
        return tiles(for: focus.children, in: rect)
    }

    /// Two levels for any list of nodes sorted largest first, such as a group's items.
    static func tiles(for nodes: [ScanNode], in rect: CGRect) -> [TreemapTile] {
        var tiles: [TreemapTile] = []
        let children = Array(nodes.prefix(maxTilesPerLevel))
        let rects = squarify(children.map { Double($0.size) }, in: rect)

        for (child, childRect) in zip(children, rects) where childRect.width >= 1 && childRect.height >= 1 {
            tiles.append(TreemapTile(node: child, rect: childRect, depth: 1, top: child))
            guard child.isDirectory, !child.children.isEmpty,
                  childRect.width > 80, childRect.height > 50 else { continue }
            let inner = CGRect(x: childRect.minX + 2, y: childRect.minY + headerHeight,
                               width: childRect.width - 4, height: childRect.height - headerHeight - 2)
            let grandchildren = Array(child.children.prefix(maxTilesPerLevel))
            let innerRects = squarify(grandchildren.map { Double($0.size) }, in: inner)
            for (grandchild, r) in zip(grandchildren, innerRects) where r.width >= 1 && r.height >= 1 {
                tiles.append(TreemapTile(node: grandchild, rect: r, depth: 2, top: child))
            }
        }
        return tiles
    }
}
