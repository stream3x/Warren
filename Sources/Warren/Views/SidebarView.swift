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
                        Label("\(model.unreadable.count) folders blocked", systemImage: "lock")
                            .help(model.unreadable.prefix(20).joined(separator: "\n"))
                    }
                    if model.root != nil, model.unaccountedBytes > 0 {
                        Label("\(model.unaccountedBytes.formattedBytes) not visible to scan", systemImage: "eye.slash")
                            .help("macOS system volume, local snapshots, and folders macOS blocked.")
                    }
                }
            }
        }
        .listStyle(.sidebar)
    }

    private func row(_ item: SidebarItem) -> some View {
        HStack {
            Label(item.title, systemImage: item.symbol)
            Spacer()
            if let total = model.totals[item], total > 0 {
                Text(total.formattedBytes)
                    .monospacedDigit()
                    .foregroundStyle(.secondary)
                    .font(.callout)
            }
        }
        .tag(Optional(item))
    }
}
