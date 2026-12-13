import AppKit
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
            if model.isSearching { searchBanner }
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
                Text(selectedCount > 0 ? "\(selectedCount) of \(removable.count) selected"
                                       : "Select all shown")
                    .foregroundStyle(Theme.secondaryText)
            }
            .toggleStyle(.checkbox)
            .tint(Theme.controlTint)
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
            .background(Theme.text.opacity(0.07), in: RoundedRectangle(cornerRadius: 6))
            .frame(maxWidth: 260)
        }
        .font(.callout)
        .padding(.horizontal, 12)
        .padding(.vertical, 6)
    }

    /// Says the list is showing search results from the whole scan, with a way out.
    private var searchBanner: some View {
        let count = model.listItems.count
        let capped = count >= AppModel.maxSearchResults
        return HStack(spacing: 8) {
            Image(systemName: "magnifyingglass").foregroundStyle(Theme.accent)
            Group {
                if count == 0 {
                    Text("Nothing named “\(model.searchQuery)” in the scan")
                } else if capped {
                    Text("Largest \(count) results for “\(model.searchQuery)” across the whole scan")
                } else {
                    Text("\(count) results for “\(model.searchQuery)” across the whole scan")
                }
            }
                .lineLimit(1)
                .truncationMode(.middle)
            Spacer()
            Button("Clear Search") { model.searchQuery = "" }
                .buttonStyle(.borderless)
        }
        .font(.callout)
        .foregroundStyle(Theme.text)
        .padding(.horizontal, 12)
        .padding(.vertical, 6)
        .background(Theme.accent.opacity(0.12))
    }

    private func smallItemsBar(_ rows: ItemListRows) -> some View {
        HStack(spacing: 6) {
            Image(systemName: "line.3.horizontal.decrease").foregroundStyle(Theme.secondaryText)
            if showsSmallItems {
                Text("Showing \(rows.smallCount) items under 1 MB")
            } else {
                Text(rows.hiddenSmallBytes < 1_000
                     ? "\(rows.hiddenSmallCount) empty or tiny items hidden"
                     : "\(rows.hiddenSmallCount) items under 1 MB hidden (\(rows.hiddenSmallBytes.formattedBytes) in all)")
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
        let safetyWidth = Self.columnWidth("Safety", atLeast: 72)
        let sizeWidth = Self.columnWidth("Size", atLeast: 84)
        let dateWidth = Self.columnWidth("Last opened", atLeast: 100)
        let fixed: CGFloat = (compact ? (24 + safetyWidth + sizeWidth)
                                      : (24 + 120 + safetyWidth + sizeWidth + dateWidth)) + columns * 17 + 16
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
                .tint(Theme.controlTint)
                .disabled(!model.canSelect(node))
                .help(model.canSelect(node) ? String(localized: "Select to remove")
                      : (node.group.managedHint ?? String(localized: "Can't be removed from here")))
            }
            .width(24)

            TableColumn("Name", value: \ScanNode.name) { node in
                if compact {
                    VStack(alignment: .leading, spacing: 1) {
                        Label(node.name, systemImage: node.isDirectory ? "folder" : "doc")
                        Text(verbatim: "\(node.group.title) · \(node.path.isolatedLeftToRight)")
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
                    Text(verbatim: node.path.isolatedLeftToRight)
                        .lineLimit(1)
                        .truncationMode(.middle)
                        .foregroundStyle(.secondary)
                        .help(node.path)
                }
                .width(min: 100, ideal: locationWidth)

                TableColumn("Group", value: \ScanNode.group.title) { node in
                    Text(node.group.title).lineLimit(1)
                }
                .width(min: 80, ideal: 120)
            }

            TableColumn("Safety", value: \ScanNode.safety.sortRank) { node in
                SafetyBadge(safety: node.safety)
            }
            .width(safetyWidth)

            TableColumn("Size", value: \ScanNode.size) { node in
                Text(node.size.formattedBytes)
                    .monospacedDigit()
                    .frame(maxWidth: .infinity, alignment: .trailing)
            }
            .width(sizeWidth)

            if !compact {
                TableColumn("Last opened", value: \ScanNode.lastAccessForSorting) { node in
                    Text(node.lastAccess?.formatted(date: .abbreviated, time: .omitted) ?? "–")
                        .foregroundStyle(.secondary)
                        .help(node.isDirectory ? "When anything in this folder was last opened" : "When this file was last opened")
                }
                .width(dateWidth)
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

    /// Wide enough for the column's header in the current language, and never below `minimum`.
    private static func columnWidth(_ title: String.LocalizationValue, atLeast minimum: CGFloat) -> CGFloat {
        let font = NSFont.systemFont(ofSize: NSFont.systemFontSize, weight: .semibold)
        let text = String(localized: title) as NSString
        // Room for the sort arrow and the header's padding.
        return max(minimum, ceil(text.size(withAttributes: [.font: font]).width) + 30)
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
