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
        var color = tile.node.group.color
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
