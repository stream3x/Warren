import AppKit
import SwiftUI

struct TreemapView: View {
    @Environment(AppModel.self) private var model
    @State private var hovered: ScanNode?

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            BreadcrumbView()
            GeometryReader { geo in
                let bounds = CGRect(origin: .zero, size: geo.size)
                let tiles = TreemapLayout.tiles(for: model.focus, in: bounds)
                let highlight = model.highlightedGroup

                Canvas { context, _ in
                    for tile in tiles {
                        draw(tile, highlight: highlight, in: &context)
                    }
                }
                .contentShape(Rectangle())
                .onContinuousHover { phase in
                    switch phase {
                    case .active(let point):
                        hovered = tiles.last { $0.rect.contains(point) }?.node
                    case .ended:
                        hovered = nil
                    }
                }
                .gesture(
                    SpatialTapGesture().onEnded { value in
                        guard let tile = tiles.last(where: { $0.rect.contains(value.location) }) else { return }
                        handleTap(tile)
                    }
                )
            }
            hoverLine
        }
        .padding([.horizontal, .top])
        .padding(.bottom, 6)
    }

    // Click a folder to zoom in. Command-click anything to add it to the selection.
    private func handleTap(_ tile: TreemapTile) {
        if NSEvent.modifierFlags.contains(.command) {
            let node = tile.node
            model.setSelected(node, !model.isSelected(node))
        } else {
            model.zoom(into: tile.top)
        }
    }

    private func draw(_ tile: TreemapTile, highlight: CleanupGroup?, in context: inout GraphicsContext) {
        let rect = tile.rect.insetBy(dx: 1, dy: 1)
        guard rect.width > 0, rect.height > 0 else { return }
        let dimmed = highlight != nil && tile.node.group != highlight
        var color = TreemapPalette.color(for: tile.node)
        if tile.node.isAggregate { color = color.opacity(0.55) }
        if dimmed { color = Color.gray.opacity(0.25) }
        if tile.depth == 1, tile.node.isDirectory, !tile.node.children.isEmpty {
            color = color.opacity(dimmed ? 1 : 0.35)
        }

        let path = Path(roundedRect: rect, cornerRadius: 3)
        context.fill(path, with: .color(color))

        if model.isSelected(tile.node) {
            context.stroke(path, with: .color(.accentColor), lineWidth: 3)
        } else if hovered === tile.node {
            context.stroke(path, with: .color(.primary.opacity(0.8)), lineWidth: 1.5)
        }

        // Labels: folder headers on level 1, names inside tiles big enough to read.
        let labelRect = CGRect(x: rect.minX + 4, y: rect.minY + 1, width: rect.width - 8, height: 14)
        if tile.depth == 1, rect.width > 60, rect.height > 18 {
            let label = Text("\(tile.node.name)  \(tile.node.size.formattedBytes)")
                .font(.system(size: 11, weight: .medium))
                .foregroundStyle(.primary)
            context.draw(label, in: labelRect)
        } else if tile.depth == 2, rect.width > 70, rect.height > 28 {
            let label = Text(tile.node.name)
                .font(.system(size: 10))
                .foregroundStyle(.white)
            context.draw(label, in: labelRect)
        }
    }

    @ViewBuilder
    private var hoverLine: some View {
        if let node = hovered {
            HStack(spacing: 8) {
                Text(node.path).lineLimit(1).truncationMode(.middle)
                Text(node.size.formattedBytes).monospacedDigit()
                SafetyBadge(safety: node.safety)
                Text(node.group.rawValue).foregroundStyle(.secondary)
            }
            .font(.callout)
        } else {
            Text("Click a folder to zoom in · ⌘-click to select")
                .font(.callout)
                .foregroundStyle(.secondary)
        }
    }
}

struct BreadcrumbView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        HStack(spacing: 4) {
            Button {
                model.zoomOut()
            } label: {
                Image(systemName: "chevron.backward")
            }
            .buttonStyle(.borderless)
            .disabled(model.focus?.parent == nil)

            ForEach(Array(model.breadcrumb.enumerated()), id: \.offset) { index, node in
                if index > 0 {
                    Image(systemName: "chevron.right").font(.caption2).foregroundStyle(.tertiary)
                }
                Button(node.name) { model.focus = node }
                    .buttonStyle(.borderless)
            }
            Spacer()
        }
        .font(.callout)
    }
}

struct SafetyBadge: View {
    let safety: Safety

    var body: some View {
        Text(safety.rawValue)
            .font(.caption.weight(.medium))
            .padding(.horizontal, 6)
            .padding(.vertical, 1)
            .background(color.opacity(0.18), in: Capsule())
            .foregroundStyle(color)
            .help(safety.explanation)
    }

    private var color: Color {
        switch safety {
        case .safe: .green
        case .review: .orange
        case .managed: .purple
        }
    }
}

extension CleanupGroup {
    var color: Color {
        switch self {
        case .applications: .blue
        case .appData: .indigo
        case .appCaches: .teal
        case .developerCaches: .orange
        case .buildOutput: .yellow
        case .xcode: .cyan
        case .docker: .purple
        case .downloads: .green
        case .media: .pink
        case .trash: .red
        case .otherUsers: .brown
        case .system: .gray
        case .other: Color(nsColor: .systemGray)
        }
    }
}

/// Treemap colors. Well-known macOS folders always get the same color; every other
/// folder gets its own color derived from its path, so it stays put across rescans and zooms.
enum TreemapPalette {
    static let systemSlate = Color(hue: 0.60, saturation: 0.12, brightness: 0.52)

    /// Fixed colors for folders macOS owns or that every Mac has.
    static let fixed: [String: Color] = [
        "/System": systemSlate,
        "/Library": Color(hue: 0.08, saturation: 0.30, brightness: 0.55),
        "/private": Color(hue: 0.62, saturation: 0.18, brightness: 0.42),
        "/usr": Color(hue: 0.55, saturation: 0.15, brightness: 0.48),
        "/bin": Color(hue: 0.55, saturation: 0.15, brightness: 0.48),
        "/sbin": Color(hue: 0.55, saturation: 0.15, brightness: 0.48),
        "/opt": Color(hue: 0.13, saturation: 0.35, brightness: 0.55),
        "/cores": Color(hue: 0.0, saturation: 0.30, brightness: 0.50),
        "/Applications": Color(hue: 0.60, saturation: 0.65, brightness: 0.85),
        "/Users": Color(hue: 0.50, saturation: 0.25, brightness: 0.55),
        "/Users/Shared": Color(hue: 0.50, saturation: 0.20, brightness: 0.45),
    ]

    /// `~/Library`, `~/.Trash` and friends in any home folder.
    static let fixedInHome: [String: Color] = [
        "Library": Color(hue: 0.08, saturation: 0.30, brightness: 0.62),
        ".Trash": Color(hue: 0.0, saturation: 0.55, brightness: 0.70),
    ]

    static func color(for node: ScanNode) -> Color {
        if let color = fixed[node.path] { return color }
        let parts = node.path.split(separator: "/")
        if parts.count == 3, parts[0] == "Users", let color = fixedInHome[String(parts[2])] {
            return color
        }
        let hash = stableHash(node.path)
        if node.group == .system {
            // Constant slate, with a little brightness change so neighbours stay apart.
            let shift = Double(hash % 5) * 0.04
            return Color(hue: 0.60, saturation: 0.12, brightness: 0.44 + shift)
        }
        // Spread hues over the whole wheel, with a few saturation/brightness steps.
        let hue = Double(hash % 360) / 360
        let saturation = [0.55, 0.70, 0.45][Int((hash / 360) % 3)]
        let brightness = [0.80, 0.68, 0.90][Int((hash / 1080) % 3)]
        return Color(hue: hue, saturation: saturation, brightness: brightness)
    }

    /// FNV-1a: unlike `hashValue`, it gives the same number on every launch.
    static func stableHash(_ string: String) -> UInt64 {
        var hash: UInt64 = 0xcbf2_9ce4_8422_2325
        for byte in string.utf8 {
            hash ^= UInt64(byte)
            hash = hash &* 0x0000_0100_0000_01b3
        }
        return hash
    }
}
