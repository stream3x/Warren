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
                let tiles = model.mappedGroup != nil
                    ? TreemapLayout.tiles(for: model.listItems, in: bounds)
                    : TreemapLayout.tiles(for: model.focus, in: bounds)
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
        let rgb = TreemapPalette.rgb(for: tile.node)
        var color = rgb.color
        if tile.node.isAggregate { color = color.opacity(0.55) }
        if dimmed { color = Theme.cream.opacity(0.06) }
        if tile.depth == 1, tile.node.isDirectory, !tile.node.children.isEmpty {
            color = color.opacity(dimmed ? 1 : 0.35)
        }

        let path = Path(roundedRect: rect, cornerRadius: 3)
        context.fill(path, with: .color(color))

        if model.isSelected(tile.node) {
            context.stroke(path, with: .color(Theme.cream), lineWidth: 3)
        } else if hovered === tile.node {
            context.stroke(path, with: .color(Theme.cream.opacity(0.85)), lineWidth: 1.5)
        }

        // Labels: folder headers on level 1, names inside tiles big enough to read.
        let labelRect = CGRect(x: rect.minX + 4, y: rect.minY + 1, width: rect.width - 8, height: 14)
        if tile.depth == 1, rect.width > 60, rect.height > 18 {
            let label = Text("\(tile.node.name)  \(tile.node.size.formattedBytes)")
                .font(.system(size: 11, weight: .medium))
                .foregroundStyle(Theme.text)
            context.draw(label, in: labelRect)
        } else if tile.depth == 2, rect.width > 70, rect.height > 28 {
            let label = Text(tile.node.name)
                .font(.system(size: 10, weight: .medium))
                .foregroundStyle(dimmed ? Theme.secondaryText : TreemapPalette.labelColor(on: rgb))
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

            if let group = model.mappedGroup {
                Text(group.rawValue).foregroundStyle(Theme.text)
                Text(model.totals[.group(group)]?.formattedBytes ?? "")
                    .monospacedDigit()
                    .foregroundStyle(Theme.secondaryText)
            } else {
                ForEach(Array(model.breadcrumb.enumerated()), id: \.offset) { index, node in
                    if index > 0 {
                        Image(systemName: "chevron.right").font(.caption2).foregroundStyle(.tertiary)
                    }
                    Button(node.name) { model.focus = node }
                        .buttonStyle(.borderless)
                }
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

    private var color: Color { safety.color }
}

/// Treemap colors, built from the icon palette. Well-known macOS folders always get the same
/// color; every other folder gets one picked from its path, so it stays put across rescans and zooms.
enum TreemapPalette {
    /// Each brand color, plus a darker and a lighter version of it.
    static let variants: [RGB] = {
        let bases = [Theme.tealRGB, Theme.coralRGB, Theme.yellowRGB, Theme.blueRGB, Theme.purpleRGB, Theme.orangeRGB]
        return bases.flatMap { base in
            [base, base.mixed(with: Theme.navyRGB, 0.35), base.mixed(with: Theme.creamRGB, 0.30)]
        }
    }()

    static let systemSlate = RGB(0x3B4A68)

    /// Fixed colors for folders macOS owns or that every Mac has.
    static let fixed: [String: RGB] = [
        "/System": systemSlate,
        "/Library": RGB(0x8C7A5E),
        "/private": RGB(0x2F3D5C),
        "/usr": RGB(0x4A5A7C),
        "/bin": RGB(0x4A5A7C),
        "/sbin": RGB(0x4A5A7C),
        "/opt": RGB(0x6E6250),
        "/cores": RGB(0x5C3A40),
        "/Applications": Theme.blueRGB,
        "/Users": Theme.tealRGB.mixed(with: Theme.navyRGB, 0.45),
        "/Users/Shared": RGB(0x3F5872),
    ]

    /// `~/Library`, `~/.Trash` and friends in any home folder.
    static let fixedInHome: [String: RGB] = [
        "Library": Theme.tanRGB.mixed(with: Theme.navyRGB, 0.35),
        ".Trash": Theme.coralRGB.mixed(with: Theme.navyRGB, 0.30),
    ]

    static func rgb(for node: ScanNode) -> RGB {
        if let color = fixed[node.path] { return color }
        let parts = node.path.split(separator: "/")
        if parts.count == 3, parts[0] == "Users", let color = fixedInHome[String(parts[2])] {
            return color
        }
        let hash = stableHash(node.path)
        if node.group == .system {
            // Constant slate, a little lighter or darker so neighbours stay apart.
            return systemSlate.mixed(with: Theme.creamRGB, Double(hash % 4) * 0.05)
        }
        return variants[Int(hash % UInt64(variants.count))]
    }

    static func color(for node: ScanNode) -> Color { rgb(for: node).color }

    /// Navy text on light tiles, cream on dark ones.
    /// Navy or cream, whichever contrasts more with the tile (WCAG contrast ratio).
    static func labelColor(on rgb: RGB) -> Color {
        let tile = rgb.luminance + 0.05
        let onNavy = tile / (Theme.navyRGB.luminance + 0.05)
        let onCream = (Theme.creamRGB.luminance + 0.05) / tile
        return onNavy > onCream ? Theme.navy : Theme.cream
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
