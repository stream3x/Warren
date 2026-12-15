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
                row(.worktrees)
            }
            Section("Groups") {
                ForEach(model.sortedGroups) { group in
                    row(.group(group))
                }
            }
            if !model.unreadable.isEmpty || !model.hasFullDiskAccess {
                Section("Not scanned") {
                    if !model.unreadable.isEmpty {
                        SidebarRow(title: String(localized: "\(model.unreadable.count) folders blocked"),
                                   symbol: "lock", color: Theme.yellow)
                            .help("Show which folders the scan couldn't read, and why")
                            .tag(SidebarItem.blocked)
                    }
                    if model.root != nil, model.unaccountedBytes > 0 {
                        SidebarRow(title: String(localized: "\(model.unaccountedBytes.formattedBytes) not visible to scan"),
                                   symbol: "eye.slash", color: Theme.secondaryText)
                            .help("Show why some used space isn't in the scan")
                            .tag(SidebarItem.notVisible)
                    }
                }
            }
        }
        .listStyle(.sidebar)
        .scrollContentBackground(.hidden)
        .background(Theme.sidebar)
    }

    private func row(_ item: SidebarItem) -> some View {
        let scanned = model.root != nil
        let total = model.totals[item] ?? 0
        let isEmpty = scanned && total == 0
        let unreadable = item == .group(.otherUsers) && model.otherAccountsUnreadable

        return SidebarRow(
            title: item.title,
            symbol: item.symbol,
            color: iconColor(item),
            value: unreadable ? String(localized: "not readable") : (total > 0 ? total.formattedBytes : nil),
            // Share of everything scanned; Everything itself needs no bar.
            share: scanned && item != .all ? Double(total) / Double(max(1, model.totals[.all] ?? 0)) : nil
        )
        .opacity(isEmpty && !unreadable ? 0.45 : 1)
        .help(unreadable ? String(localized: "Other accounts' folders are private, so their size can't be measured.")
                         : item == .worktrees ? String(localized: "Linked git worktrees. After moving one to the Trash, run git worktree prune in its project.")
                         : item.title)
        // The list's selection value is SidebarItem, so the tag must be one too:
        // an Optional tag never matches and the row can't be selected.
        .tag(item)
    }

    private func iconColor(_ item: SidebarItem) -> Color {
        switch item {
        case .all: Theme.text
        case .largeFiles: Theme.orange
        case .oldFiles: Theme.neutralIcon
        case .worktrees: Theme.purple
        case .group(let group): group.color
        case .blocked: Theme.yellow
        case .notVisible: Theme.secondaryText
        case .suggestion: Theme.teal
        }
    }
}

/// One sidebar row: a fixed-width icon so every label lines up, an optional value on the
/// right, and an optional bar showing the row's share of the scanned total.
private struct SidebarRow: View {
    static let iconWidth: CGFloat = 20
    static let iconSpacing: CGFloat = 8

    let title: String
    let symbol: String
    let color: Color
    var value: String? = nil
    var share: Double? = nil

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            HStack(spacing: Self.iconSpacing) {
                Image(systemName: symbol)
                    .foregroundStyle(color)
                    .frame(width: Self.iconWidth, alignment: .center)
                Text(title)
                    .foregroundStyle(Theme.text)
                    .lineLimit(1)
                    .layoutPriority(1)
                Spacer(minLength: 4)
                if let value {
                    Text(value)
                        .monospacedDigit()
                        .font(.caption)
                        .foregroundStyle(Theme.secondaryText)
                        .lineLimit(1)
                        .fixedSize()
                }
            }
            if let share {
                ShareBar(fraction: share, color: color)
                    .frame(height: 3)
                    .padding(.leading, Self.iconWidth + Self.iconSpacing)
            }
        }
        .padding(.vertical, share == nil ? 0 : 1)
    }
}

private struct ShareBar: View {
    let fraction: Double
    let color: Color

    var body: some View {
        GeometryReader { geo in
            ZStack(alignment: .leading) {
                Capsule().fill(Theme.text.opacity(0.07))
                if fraction > 0 {
                    // At least a dot, so a tiny group still shows it has something.
                    Capsule()
                        .fill(color.opacity(0.85))
                        .frame(width: max(3, geo.size.width * min(1, fraction)))
                }
            }
        }
        .accessibilityHidden(true)
    }
}
