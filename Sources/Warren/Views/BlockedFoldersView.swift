import AppKit
import SwiftUI

/// The folders the scan couldn't read, grouped by why, with what (if anything) to do about each.
struct BlockedFoldersView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        let sections = model.blockedSections
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                VStack(alignment: .leading, spacing: 4) {
                    Text("\(model.unreadable.count.formatted()) folders couldn't be read")
                        .font(.title2.weight(.semibold))
                        .foregroundStyle(Theme.text)
                    Text("macOS didn't let Warren look inside them, so their size isn't in any total.")
                        .foregroundStyle(Theme.secondaryText)
                    if model.unreadable.count >= Scanner.maxUnreadableListed {
                        Text("Only the first \(Scanner.maxUnreadableListed.formatted()) are listed.")
                            .font(.caption)
                            .foregroundStyle(Theme.secondaryText)
                    }
                }
                ForEach(sections) { section in
                    BlockedSectionCard(section: section)
                }
            }
            .padding()
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }
}

private struct BlockedSectionCard: View {
    @Environment(AppModel.self) private var model
    let section: BlockedSection
    @State private var expanded: Bool

    init(section: BlockedSection) {
        self.section = section
        // Short lists start open; long system lists stay folded until asked for.
        _expanded = State(initialValue: section.paths.count <= 20)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 8) {
                Image(systemName: section.reason.symbol)
                    .foregroundStyle(section.reason.color)
                Text(section.reason.title)
                    .font(.headline)
                    .foregroundStyle(Theme.text)
                Spacer()
                Text("\(section.paths.count.formatted()) \(section.paths.count == 1 ? "folder" : "folders")")
                    .monospacedDigit()
                    .foregroundStyle(Theme.secondaryText)
            }
            Text(section.reason.explanation)
                .font(.callout)
                .foregroundStyle(Theme.secondaryText)
                .fixedSize(horizontal: false, vertical: true)
            if section.reason == .privacy {
                Button("Open Privacy Settings") { Permissions.openFullDiskAccessSettings() }
                    .buttonStyle(.borderedProminent)
            }
            DisclosureGroup(isExpanded: $expanded) {
                LazyVStack(alignment: .leading, spacing: 2) {
                    ForEach(section.paths, id: \.self) { path in
                        PathRow(path: path)
                    }
                }
                .padding(.top, 4)
            } label: {
                Text(expanded ? "Hide folders" : "Show folders")
                    .font(.callout)
                    .foregroundStyle(Theme.text)
            }
        }
        .card()
    }
}

private struct PathRow: View {
    let path: String

    var body: some View {
        Text(path)
            .font(.system(.callout, design: .monospaced))
            .foregroundStyle(Theme.secondaryText)
            .lineLimit(1)
            .truncationMode(.middle)
            .textSelection(.enabled)
            .help(path)
            .contextMenu {
                Button("Reveal in Finder") {
                    NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: path)])
                }
                Button("Copy Path") {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(path, forType: .string)
                }
            }
    }
}

extension BlockedReason {
    var color: Color {
        switch self {
        case .privacy: Theme.yellow
        case .protectedInHome: Theme.tan
        case .otherAccounts: Theme.blue
        case .system: Theme.purple
        }
    }
}
