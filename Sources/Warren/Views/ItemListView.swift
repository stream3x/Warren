import SwiftUI

struct ItemListView: View {
    @Environment(AppModel.self) private var model
    @State private var tableSelection = Set<ScanNode.ID>()

    var body: some View {
        Table(model.listItems, selection: $tableSelection) {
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

            TableColumn("Name") { node in
                Label(node.name, systemImage: node.isDirectory ? "folder" : "doc")
                    .help(node.path)
            }
            .width(min: 160, ideal: 260)

            TableColumn("Location") { node in
                Text(node.path)
                    .lineLimit(1)
                    .truncationMode(.middle)
                    .foregroundStyle(.secondary)
            }
            .width(min: 120, ideal: 240)

            TableColumn("Group") { node in
                Text(node.group.rawValue)
            }
            .width(min: 90, ideal: 130)

            TableColumn("Safety") { node in
                SafetyBadge(safety: node.safety)
            }
            .width(70)

            TableColumn("Size") { node in
                Text(node.size.formattedBytes)
                    .monospacedDigit()
                    .frame(maxWidth: .infinity, alignment: .trailing)
            }
            .width(80)

            TableColumn("Last opened") { node in
                Text(node.lastAccess?.formatted(date: .abbreviated, time: .omitted) ?? "–")
                    .foregroundStyle(.secondary)
            }
            .width(100)
        }
        .contextMenu(forSelectionType: ScanNode.ID.self) { ids in
            if let node = node(for: ids.first) {
                Button("Reveal in Finder") { model.revealInFinder(node) }
                if node.isDirectory, !node.children.isEmpty {
                    Button("Show in Map") { model.zoom(into: node) }
                }
                if model.canSelect(node) {
                    Button(model.isSelected(node) ? "Deselect" : "Select") {
                        model.setSelected(node, !model.isSelected(node))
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
            if model.listItems.isEmpty, model.root != nil {
                ContentUnavailableView("Nothing here", systemImage: "checkmark.circle",
                                       description: Text("No items in this group."))
            }
        }
    }

    private func node(for id: ScanNode.ID?) -> ScanNode? {
        guard let id else { return nil }
        return model.listItems.first { $0.id == id }
    }
}
