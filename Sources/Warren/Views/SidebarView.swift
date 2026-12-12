import SwiftUI

struct SidebarView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var model = model
        List(selection: $model.sidebarSelection) {
            Section("Overview") {
                row(.all)
            }
            Section("Find") {
                row(.largeFiles)
                row(.oldFiles)
            }
            Section("Groups") {
                ForEach(CleanupGroup.allCases) { group in
                    row(.group(group))
                }
            }
            if !model.unreadable.isEmpty || !model.hasFullDiskAccess {
                Section("Not scanned") {
                    if !model.unreadable.isEmpty {
                        Label {
                            Text("\(model.unreadable.count) folders blocked").foregroundStyle(Theme.text)
                        } icon: {
                            Image(systemName: "lock").foregroundStyle(Theme.yellow)
                        }
                        .help("Show which folders the scan couldn't read, and why")
                        .tag(SidebarItem.blocked)
                    }
                    if model.root != nil, model.unaccountedBytes > 0 {
                        Label("\(model.unaccountedBytes.formattedBytes) not visible to scan", systemImage: "eye.slash")
                            .help("macOS system volume, local snapshots, and folders macOS blocked.")
                    }
                }
            }
        }
        .listStyle(.sidebar)
        .scrollContentBackground(.hidden)
        .background(Theme.sidebar)
    }

    private func row(_ item: SidebarItem) -> some View {
        HStack {
            Label {
                Text(item.title).foregroundStyle(Theme.text)
            } icon: {
                Image(systemName: item.symbol).foregroundStyle(iconColor(item))
            }
            Spacer()
            if let total = model.totals[item], total > 0 {
                Text(total.formattedBytes)
                    .monospacedDigit()
                    .foregroundStyle(Theme.secondaryText)
                    .font(.callout)
            }
        }
        // The list's selection value is SidebarItem, so the tag must be one too:
        // an Optional tag never matches and the row can't be selected.
        .tag(item)
    }

    private func iconColor(_ item: SidebarItem) -> Color {
        switch item {
        case .all: Theme.cream
        case .largeFiles: Theme.orange
        case .oldFiles: Theme.tan
        case .group(let group): group.color
        case .blocked: Theme.yellow
        case .suggestion: Theme.teal
        }
    }
}
