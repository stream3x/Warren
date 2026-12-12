import SwiftUI

struct ItemListView: View {
    @Environment(AppModel.self) private var model
    @State private var tableSelection = Set<ScanNode.ID>()
    @State private var sortOrder = [KeyPathComparator(\ScanNode.size, order: .reverse)]
    @State private var filter = ""
    @State private var showsSmallItems = false

    /// Items under this size are folded away unless the person asks to see them.
    static let smallItemSize: Int64 = 1_000_000

    var body: some View {
        let rows = ItemListRows(items: model.listItems, filter: filter,
                                showsSmall: showsSmallItems, sortOrder: sortOrder)
        VStack(spacing: 0) {
            controls(rows)
            GeometryReader { geo in
                let compact = geo.size.width < Self.compactWidth
                table(rows.shown, compact: compact, width: geo.size.width)
                    // A fresh table per layout, so column widths from one don't carry into the other.
                    .id(compact)
            }
            if rows.hiddenSmallCount > 0 || (showsSmallItems && rows.smallCount > 0) {
                smallItemsBar(rows)
            }
        }
    }

    /// Below this width the full set of columns doesn't fit, so Location and Group move
    /// under the name and Last opened is hidden.
    static let compactWidth: CGFloat = 820

    // MARK: - Controls

    private func controls(_ rows: ItemListRows) -> some View {
        let removable = rows.shown.filter(model.canSelect)
        let selectedCount = removable.filter(model.isSelected).count
        return HStack(spacing: 10) {
            Toggle(isOn: Binding(
                get: { !removable.isEmpty && selectedCount == removable.count },
                set: { select in removable.forEach { model.setSelected($0, select) } }
            )) {
                Text(selectedCount > 0 ? "\(selectedCount.formatted()) of \(removable.count.formatted()) selected"
                                       : "Select all shown")
                    .foregroundStyle(Theme.secondaryText)
            }
            .toggleStyle(.checkbox)
            .disabled(removable.isEmpty)
            .help("Select every removable item in this list")
            Spacer()
            HStack(spacing: 4) {
                Image(systemName: "magnifyingglass").foregroundStyle(Theme.secondaryText)
                TextField("Filter by name or path", text: $filter)
                    .textFieldStyle(.plain)
                if !filter.isEmpty {
                    Button {
                        filter = ""
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                    }
                    .buttonStyle(.borderless)
                    .foregroundStyle(Theme.secondaryText)
                    .help("Clear the filter")
                }
            }
            .padding(.horizontal, 8)
            .padding(.vertical, 4)
            .background(Theme.cream.opacity(0.07), in: RoundedRectangle(cornerRadius: 6))
            .frame(maxWidth: 260)
        }
        .font(.callout)
        .padding(.horizontal, 12)
        .padding(.vertical, 6)
    }

    private func smallItemsBar(_ rows: ItemListRows) -> some View {
        HStack(spacing: 6) {
            Image(systemName: "line.3.horizontal.decrease").foregroundStyle(Theme.secondaryText)
            if showsSmallItems {
                Text("Showing \(rows.smallCount.formatted()) items under 1 MB")
            } else {
                Text(rows.hiddenSmallBytes < 1_000
                     ? "\(rows.hiddenSmallCount.formatted()) empty or tiny items hidden"
                     : "\(rows.hiddenSmallCount.formatted()) items under 1 MB hidden (\(rows.hiddenSmallBytes.formattedBytes) in all)")
            }
            Button(showsSmallItems ? "Hide" : "Show") { showsSmallItems.toggle() }
                .buttonStyle(.borderless)
            Spacer()
        }
        .font(.caption)
        .foregroundStyle(Theme.secondaryText)
        .padding(.horizontal, 12)
        .padding(.vertical, 5)
        .background(Theme.panel)
    }

    // MARK: - Table

    private func table(_ rows: [ScanNode], compact: Bool, width: CGFloat) -> some View {
        // Fixed columns take what they need; Name and Location share the rest, so nothing is
        // pushed past the right edge.
        // Each column also takes about 17 pt of spacing and padding, plus the scroll bar.
        let columns: CGFloat = compact ? 4 : 7
        let fixed: CGFloat = (compact ? (24 + 72 + 84) : (24 + 120 + 72 + 84 + 100)) + columns * 17 + 16
        let flexible = max(160, width - fixed)
        let nameWidth = compact ? flexible : flexible * 0.5
        let locationWidth = flexible - nameWidth

        return Table(rows, selection: $tableSelection, sortOrder: $sortOrder) {
            TableColumn("") { node in
                Toggle("", isOn: Binding(
                    get: { model.isSelected(node) },
                    set: { model.setSelected(node, $0) }
                ))
                .labelsHidden()
                .disabled(!model.canSelect(node))
                .help(model.canSelect(node) ? "Select to remove" : (node.group.managedHint ?? "Can't be removed from here"))
            }
            .width(24)

            TableColumn("Name", value: \ScanNode.name) { node in
                if compact {
                    VStack(alignment: .leading, spacing: 1) {
                        Label(node.name, systemImage: node.isDirectory ? "folder" : "doc")
                        Text("\(node.group.rawValue) · \(node.path)")
                            .font(.caption)
                            .lineLimit(1)
                            .truncationMode(.middle)
                            .foregroundStyle(.secondary)
                            .padding(.leading, 22)
                    }
                    .help(node.path)
                } else {
                    Label(node.name, systemImage: node.isDirectory ? "folder" : "doc")
                        .help(node.path)
                }
            }
            .width(min: 120, ideal: nameWidth)

            if !compact {
                TableColumn("Location", value: \ScanNode.path) { node in
                    Text(node.path)
                        .lineLimit(1)
                        .truncationMode(.middle)
                        .foregroundStyle(.secondary)
                        .help(node.path)
                }
                .width(min: 100, ideal: locationWidth)

                TableColumn("Group", value: \ScanNode.group.rawValue) { node in
                    Text(node.group.rawValue).lineLimit(1)
                }
                .width(min: 80, ideal: 120)
            }

            TableColumn("Safety", value: \ScanNode.safety.sortRank) { node in
                SafetyBadge(safety: node.safety)
            }
            .width(72)

            TableColumn("Size", value: \ScanNode.size) { node in
                Text(node.size.formattedBytes)
                    .monospacedDigit()
                    .frame(maxWidth: .infinity, alignment: .trailing)
            }
            .width(84)

            if !compact {
                TableColumn("Last opened", value: \ScanNode.lastAccessForSorting) { node in
                    Text(node.lastAccess?.formatted(date: .abbreviated, time: .omitted) ?? "–")
                        .foregroundStyle(.secondary)
                        .help(node.isDirectory ? "When anything in this folder was last opened" : "When this file was last opened")
                }
                .width(100)
            }
        }
        .onChange(of: model.revealedNode?.id) { _, id in
            if let id {
                tableSelection = [id]
                // The revealed item must be visible even if it is small or filtered out.
                filter = ""
                if let node = model.revealedNode, node.size < Self.smallItemSize { showsSmallItems = true }
            }
        }
        .onKeyPress(.space) {
            toggleHighlighted()
            return .handled
        }
        .scrollContentBackground(.hidden)
        .background(Theme.background)
        .alternatingRowBackgrounds(.disabled)
        .contextMenu(forSelectionType: ScanNode.ID.self) { ids in
            if let node = node(for: ids.first) {
                Button("Reveal in Finder") { model.revealInFinder(node) }
                if node.isDirectory, !node.children.isEmpty {
                    Button("Show in Map") { model.zoom(into: node) }
                }
                let removable = nodes(for: ids).filter(model.canSelect)
                if !removable.isEmpty {
                    let allSelected = removable.allSatisfy(model.isSelected)
                    Button(allSelected ? "Deselect" : "Select") {
                        removable.forEach { model.setSelected($0, !allSelected) }
                    }
                }
                if let hint = node.group.managedHint, node.safety == .managed {
                    Divider()
                    Text(hint)
                }
            }
        } primaryAction: { ids in
            if let node = node(for: ids.first) {
                if node.isDirectory { model.zoom(into: node) } else { model.revealInFinder(node) }
            }
        }
        .overlay {
            if model.root != nil, rows.isEmpty {
                if !filter.isEmpty {
                    ContentUnavailableView.search(text: filter)
                } else if model.listItems.isEmpty {
                    ContentUnavailableView("Nothing here", systemImage: "checkmark.circle",
                                           description: Text("No items in this group."))
                }
            }
        }
    }

    /// Space ticks the highlighted rows, or unticks them if they are all ticked already.
    private func toggleHighlighted() {
        let removable = nodes(for: tableSelection).filter(model.canSelect)
        guard !removable.isEmpty else { return }
        let select = !removable.allSatisfy(model.isSelected)
        removable.forEach { model.setSelected($0, select) }
    }

    private func node(for id: ScanNode.ID?) -> ScanNode? {
        guard let id else { return nil }
        return model.listItems.first { $0.id == id }
    }

    private func nodes(for ids: Set<ScanNode.ID>) -> [ScanNode] {
        model.listItems.filter { ids.contains($0.id) }
    }
}

/// The rows the list shows: filtered by name or path, small items folded away, then sorted.
struct ItemListRows {
    let shown: [ScanNode]
    let smallCount: Int
    let hiddenSmallCount: Int
    let hiddenSmallBytes: Int64

    init(items: [ScanNode], filter: String, showsSmall: Bool,
         sortOrder: [KeyPathComparator<ScanNode>]) {
        let query = filter.trimmingCharacters(in: .whitespaces)
        let matching = query.isEmpty ? items : items.filter {
            $0.name.localizedCaseInsensitiveContains(query) || $0.path.localizedCaseInsensitiveContains(query)
        }
        let small = matching.filter { $0.size < ItemListView.smallItemSize }
        smallCount = small.count
        hiddenSmallCount = showsSmall ? 0 : small.count
        hiddenSmallBytes = showsSmall ? 0 : small.reduce(0) { $0 + $1.size }
        let kept = showsSmall ? matching : matching.filter { $0.size >= ItemListView.smallItemSize }
        shown = kept.sorted(using: sortOrder)
    }
}
