import AppKit
import SwiftUI

/// What the map's colors mean.
enum TreemapColorMode: String, CaseIterable, Identifiable {
    case folders, groups, safety

    var id: String { rawValue }

    var title: String {
        switch self {
        case .folders: String(localized: "Folders")
        case .groups: String(localized: "Groups")
        case .safety: String(localized: "Safety")
        }
    }
}

struct TreemapView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @AppStorage("treemapColorMode") private var colorMode: TreemapColorMode = .folders
    @State private var hovered: ScanNode?
    @State private var bounds: CGRect = .zero
    /// Set for one frame when the map zooms, then animated back to nil.
    @State private var zoom: ZoomTransition?
    /// The focus before the latest change, to know where a zoom starts.
    @State private var previousFocus: ScanNode?

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                BreadcrumbView()
                Picker("Color by", selection: $colorMode) {
                    ForEach(TreemapColorMode.allCases) { Text($0.title).tag($0) }
                }
                .pickerStyle(.segmented)
                .tint(Theme.controlTint)  // a light tint hides which segment is picked
                .labelsHidden()
                .controlSize(.small)
                .fixedSize()
                .help("Color the map by folder, by group, or by how safe it is to remove")
            }
            GeometryReader { geo in
                let bounds = CGRect(origin: .zero, size: geo.size)
                let tiles = layout(focus: model.focus, in: bounds)
                let highlight = model.highlightedGroup

                Canvas { context, _ in
                    for tile in tiles {
                        draw(tile, highlight: highlight, in: &context)
                    }
                }
                .modifier(ZoomEffect(transition: zoom, bounds: bounds))
                .clipped()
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
                .contextMenu { if let node = hovered { menu(for: node) } }
                .onAppear { self.bounds = bounds }
                .onChange(of: geo.size) { _, size in self.bounds = CGRect(origin: .zero, size: size) }
            }
            // The map is a picture, not text: in right-to-left languages SwiftUI would flip the
            // canvas, mirroring its labels and moving clicks off their tiles.
            .environment(\.layoutDirection, .leftToRight)
            footer
        }
        .padding([.horizontal, .top])
        .padding(.bottom, 6)
        .onAppear { previousFocus = model.focus }
        .onChange(of: model.focus?.id) {
            // Only clicks on the map zoom. Keyboard and menu navigation (⌘[, ⌘], ⌘↑) is
            // repeated often, so it jumps straight to the new folder.
            if model.animatesNextZoom { animateZoom(from: previousFocus, to: model.focus) }
            model.animatesNextZoom = false
            previousFocus = model.focus
            hovered = nil  // the old tile under the pointer is gone
        }
    }

    /// The tiles for a given focus: a picked group's or suggestion's items at the top level,
    /// otherwise the focused folder.
    private func layout(focus: ScanNode?, in bounds: CGRect) -> [TreemapTile] {
        let scoped = model.highlightedGroup != nil || model.shownSuggestion != nil
        if scoped, focus == nil || focus === model.root {
            return TreemapLayout.tiles(for: model.listItems, in: bounds)
        }
        return TreemapLayout.tiles(for: focus, in: bounds)
    }

    // MARK: - Interaction

    // Click a folder to zoom into it. Command-click anything to add it to the selection.
    private func handleTap(_ tile: TreemapTile) {
        if NSEvent.modifierFlags.contains(.command) {
            let node = tile.node
            model.setSelected(node, !model.isSelected(node))
        } else if tile.node.isDirectory, !tile.node.children.isEmpty {
            model.animatesNextZoom = true
            model.zoom(into: tile.node)
        } else {
            model.animatesNextZoom = true
            model.zoom(into: tile.top)
        }
    }

    @ViewBuilder
    private func menu(for node: ScanNode) -> some View {
        if node.isDirectory, !node.children.isEmpty {
            Button("Zoom In") {
            model.animatesNextZoom = true
            model.zoom(into: node)
        }
        }
        Button("Show in List") { model.showInList(node) }
        Button("Reveal in Finder") { model.revealInFinder(node) }
        Button("Copy Path") {
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(node.path, forType: .string)
        }
        if model.canSelect(node) {
            Divider()
            Button(model.isSelected(node) ? "Deselect" : "Select for Removal") {
                model.setSelected(node, !model.isSelected(node))
            }
        }
    }

    /// Zooming in grows the tile that was clicked to fill the map; zooming out shrinks the
    /// old view back into its tile.
    private func animateZoom(from oldNode: ScanNode?, to newNode: ScanNode?) {
        guard !reduceMotion, bounds.width > 0, let oldNode, let newNode else { return }
        var transition: ZoomTransition?
        if newNode.ancestors.contains(where: { $0 === oldNode }) {
            // In: find where the new focus (or the tile containing it) sat in the old map.
            let oldTiles = layout(focus: oldNode, in: bounds)
            let path = [newNode] + newNode.ancestors
            if let tile = oldTiles.first(where: { tile in path.contains { $0 === tile.node } }) {
                transition = ZoomTransition(rect: tile.rect, inward: true)
            }
        } else if oldNode.ancestors.contains(where: { $0 === newNode }) {
            // Out: find where the old focus sits in the new map.
            let newTiles = layout(focus: newNode, in: bounds)
            let path = [oldNode] + oldNode.ancestors
            if let tile = newTiles.first(where: { tile in path.contains { $0 === tile.node } }) {
                transition = ZoomTransition(rect: tile.rect, inward: false)
            }
        }
        guard let transition else { return }
        zoom = transition
        // A strong ease-out starts moving at once; going back out is quicker than going in.
        let animation = Motion.easeOut(duration: transition.inward ? 0.26 : 0.2)
        DispatchQueue.main.async {
            withAnimation(animation) { zoom = nil }
        }
    }

    // MARK: - Drawing

    private func rgb(for node: ScanNode) -> RGB {
        switch colorMode {
        case .folders: TreemapPalette.rgb(for: node)
        case .groups: model.makeup(of: node).group.mapRGB
        case .safety: model.makeup(of: node).safety.rgb
        }
    }

    private func draw(_ tile: TreemapTile, highlight: CleanupGroup?, in context: inout GraphicsContext) {
        let rect = tile.rect.insetBy(dx: 1, dy: 1)
        guard rect.width > 0, rect.height > 0 else { return }
        let dimmed = highlight != nil && tile.node.group != highlight
        let rgb = rgb(for: tile.node)
        var color = rgb.color
        if tile.node.isAggregate { color = color.opacity(0.55) }
        if dimmed { color = Theme.text.opacity(0.06) }
        let isHeader = tile.depth == 1 && tile.node.isDirectory && !tile.node.children.isEmpty
        if isHeader { color = color.opacity(dimmed ? 1 : 0.35) }

        let path = Path(roundedRect: rect, cornerRadius: 3)
        context.fill(path, with: .color(color))

        if model.isSelected(tile.node) {
            context.stroke(path, with: .color(Theme.text), lineWidth: 3)
        } else if hovered === tile.node {
            context.stroke(path, with: .color(Theme.text.opacity(0.85)), lineWidth: 1.5)
        }

        let textColor = dimmed ? Theme.secondaryText
            : (isHeader ? Theme.text : TreemapPalette.labelColor(on: rgb))
        let width = rect.width - 8
        let size = tile.node.size.formattedBytes

        if tile.depth == 1 {
            guard rect.height > 18 else { return }
            // Header: the folder (and any folders seen through), with its size if it fits.
            // Shorter forms keep the tile's own folder name; showing only the deepest folder
            // would pass "Group Containers › … › Media" off as "Media".
            let names = ([tile.node] + tile.through).map(\.name)
            let full = names.joined(separator: " › ")
            let first = tile.node.name
            var candidates = ["\(full)  \(size)", full]
            if names.count > 2, let last = names.last {
                candidates += ["\(first) › … › \(last)  \(size)", "\(first) › … › \(last)"]
            }
            if names.count > 1 {
                candidates += ["\(first) › …  \(size)", "\(first) › …"]
            }
            candidates += ["\(first)  \(size)", first]
            if let label = fitting(candidates, width: width, font: .system(size: 11, weight: .medium),
                                   color: isHeader ? Theme.text : textColor, in: context) {
                context.draw(label, at: CGPoint(x: rect.minX + 4, y: rect.minY + 1), anchor: .topLeading)
            }
            if !isHeader, rect.height > 34,
               let sizeLabel = fitting([size], width: width, font: .system(size: 10),
                                       color: textColor.opacity(0.8), in: context) {
                // A leaf at the top level (a big file): size under the name.
                context.draw(sizeLabel, at: CGPoint(x: rect.minX + 4, y: rect.minY + 15), anchor: .topLeading)
            }
        } else if rect.height > 16 {
            // Inside a folder: the name, and the size underneath when there's room for both.
            guard let name = fitting([tile.node.name], width: width, font: .system(size: 10, weight: .medium),
                                     color: textColor, in: context) else { return }
            context.draw(name, at: CGPoint(x: rect.minX + 4, y: rect.minY + 2), anchor: .topLeading)
            if rect.height > 32, let sizeLabel = fitting([size], width: width, font: .system(size: 10),
                                                         color: textColor.opacity(0.8), in: context) {
                context.draw(sizeLabel, at: CGPoint(x: rect.minX + 4, y: rect.minY + 15), anchor: .topLeading)
            }
        }
    }

    /// The first candidate that fits the width, or nil: a label is shown whole or not at all.
    private func fitting(_ candidates: [String], width: CGFloat, font: Font, color: Color,
                         in context: GraphicsContext) -> GraphicsContext.ResolvedText? {
        guard width > 8 else { return nil }
        for candidate in candidates {
            let resolved = context.resolve(Text(candidate).font(font).foregroundStyle(color))
            if resolved.measure(in: CGSize(width: CGFloat.greatestFiniteMagnitude, height: 20)).width <= width {
                return resolved
            }
        }
        return nil
    }

    // MARK: - Footer

    @ViewBuilder
    private var footer: some View {
        if let node = hovered {
            HStack(spacing: 8) {
                Text(verbatim: node.path.isolatedLeftToRight).lineLimit(1).truncationMode(.middle)
                Text(node.size.formattedBytes).monospacedDigit()
                SafetyBadge(safety: node.safety)
                Text(node.group.title).foregroundStyle(.secondary)
            }
            .font(.callout)
        } else if colorMode != .folders {
            legend
        } else {
            Text("Click a folder to zoom in · Right-click for more · ⌘-click to select")
                .font(.callout)
                .foregroundStyle(.secondary)
                .lineLimit(1)
        }
    }

    /// What the colors mean, for what's on the map now, biggest first.
    private var legend: some View {
        let entries: [(String, RGB)] = {
            switch colorMode {
            case .folders:
                return []
            case .safety:
                return Safety.allCases.map { ($0.title, $0.rgb) }
            case .groups:
                let tiles = layout(focus: model.focus, in: bounds)
                var area: [CleanupGroup: CGFloat] = [:]
                for tile in tiles where tile.depth == 2 || tile.node.children.isEmpty || !tile.node.isDirectory {
                    area[model.makeup(of: tile.node).group, default: 0] += tile.rect.width * tile.rect.height
                }
                return area.sorted { $0.value > $1.value }.map { ($0.key.title, $0.key.mapRGB) }
            }
        }()
        return HStack(spacing: 12) {
            ForEach(entries, id: \.0) { name, rgb in
                HStack(spacing: 4) {
                    RoundedRectangle(cornerRadius: 2).fill(rgb.color).frame(width: 10, height: 10)
                    Text(name).foregroundStyle(Theme.secondaryText)
                }
                .fixedSize()
            }
        }
        .font(.caption)
        .frame(maxWidth: .infinity, alignment: .leading)
        .clipped()
    }
}

/// Where a zoom starts: the tile that grows to fill the map (in) or that the old map shrinks into (out).
struct ZoomTransition: Equatable {
    let rect: CGRect
    let inward: Bool
}

/// Scales the map from a tile's rectangle to the full bounds; animating `transition` to nil
/// plays the zoom.
private struct ZoomEffect: ViewModifier {
    let transition: ZoomTransition?
    let bounds: CGRect

    func body(content: Content) -> some View {
        let (scale, offset) = transform
        content
            .scaleEffect(x: scale.width, y: scale.height, anchor: .topLeading)
            .offset(x: offset.x, y: offset.y)
            .opacity(transition == nil ? 1 : 0.4)
    }

    private var transform: (CGSize, CGPoint) {
        guard let transition, bounds.width > 0, bounds.height > 0,
              transition.rect.width > 0, transition.rect.height > 0 else {
            return (CGSize(width: 1, height: 1), .zero)
        }
        let r = transition.rect
        if transition.inward {
            // New map starts squeezed into the clicked tile.
            return (CGSize(width: r.width / bounds.width, height: r.height / bounds.height),
                    CGPoint(x: r.minX, y: r.minY))
        }
        // New map starts blown up so the old focus's tile fills the view.
        let sx = bounds.width / r.width, sy = bounds.height / r.height
        return (CGSize(width: sx, height: sy), CGPoint(x: -r.minX * sx, y: -r.minY * sy))
    }
}

struct BreadcrumbView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        HStack(spacing: 4) {
            Button {
                model.animatesNextZoom = true
                model.zoomOut()
            } label: {
                Image(systemName: "chevron.backward")
            }
            .buttonStyle(.borderless)
            .disabled(model.focus?.parent == nil)

            if let scope = model.mapScope {
                Text(scope.title).foregroundStyle(Theme.text)
                Text(scope.size.formattedBytes)
                    .monospacedDigit()
                    .foregroundStyle(Theme.secondaryText)
            } else {
                // The whole path if it fits; otherwise the start and the last folders, then just the last.
                let crumbs = model.breadcrumb
                ViewThatFits(in: .horizontal) {
                    trail(crumbs.map(Optional.some))
                    if crumbs.count > 3 {
                        trail([crumbs.first, nil] + crumbs.suffix(2))
                    }
                    if crumbs.count > 2 {
                        trail([crumbs.first, nil, crumbs.last])
                    }
                    trail([crumbs.last])
                }
            }
            Spacer(minLength: 0)
        }
        .font(.callout)
    }

    /// Breadcrumb buttons; nil stands for folders left out ("…").
    private func trail(_ nodes: [ScanNode?]) -> some View {
        HStack(spacing: 4) {
            ForEach(Array(nodes.enumerated()), id: \.offset) { index, node in
                if index > 0 {
                    Image(systemName: "chevron.right").font(.caption2).foregroundStyle(.tertiary)
                }
                if let node {
                    Button(node.name) {
                        model.animatesNextZoom = true
                        model.focus = node
                    }
                        .buttonStyle(.borderless)
                        .lineLimit(1)
                        .fixedSize()
                } else {
                    Text("…").foregroundStyle(Theme.secondaryText)
                }
            }
        }
    }
}

struct SafetyBadge: View {
    let safety: Safety

    var body: some View {
        Text(safety.title)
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

extension CleanupGroup {
    /// Map colors when coloring by group: one distinct color per group, from the icon palette.
    var mapRGB: RGB {
        switch self {
        case .applications: Theme.blueRGB
        case .appData: Theme.purpleRGB
        case .appCaches: Theme.tealRGB
        case .developerCaches: Theme.orangeRGB
        case .buildOutput: Theme.yellowRGB
        case .xcode: Theme.blueRGB.mixed(with: Theme.creamRGB, 0.35)
        case .docker: Theme.purpleRGB.mixed(with: Theme.navyRGB, 0.40)
        case .downloads: Theme.tealRGB.mixed(with: Theme.creamRGB, 0.40)
        case .media: Theme.coralRGB
        case .trash: Theme.coralRGB.mixed(with: Theme.navyRGB, 0.40)
        case .otherUsers: Theme.tanRGB.mixed(with: Theme.navyRGB, 0.45)
        case .system: TreemapPalette.systemSlate
        case .other: Theme.tanRGB
        }
    }
}

extension Safety {
    var rgb: RGB {
        switch self {
        case .safe: Theme.tealRGB
        case .review: Theme.yellowRGB
        case .managed: Theme.purpleRGB
        }
    }
}
