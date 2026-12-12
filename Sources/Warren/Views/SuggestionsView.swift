import AppKit
import SwiftUI

/// The right-side panel: cleanup ideas built from the last scan, grouped by how safe they are.
struct SuggestionsView: View {
    @Environment(AppModel.self) private var model
    @AppStorage("showsManagedSuggestions") private var showsManaged = true
    @State private var showsHidden = false

    var body: some View {
        Group {
            if model.root == nil {
                placeholder(model.isScanning ? "Suggestions appear when the scan finishes."
                                             : "Scan your disk to see suggestions.")
            } else if model.suggestions.isEmpty {
                placeholder("Nothing worth cleaning right now.")
            } else {
                GeometryReader { geo in
                    ScrollView {
                        VStack(alignment: .leading, spacing: 12) {
                            Text("Suggestions")
                                .font(.headline)
                                .foregroundStyle(Theme.secondaryText)
                            summary
                            ForEach(Safety.allCases, id: \.self) { safety in
                                section(safety)
                            }
                            hiddenFooter
                        }
                        .padding(.horizontal)
                        .padding(.vertical, 12)
                        .padding(.top, geo.safeAreaInsets.top)
                    }
                    // In the inspector the scroll view adds its own toolbar inset on top of the
                    // safe area, leaving an empty band. Ignore both and pad by the toolbar once.
                    .ignoresSafeArea(.container, edges: .top)
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    // MARK: - Sections

    @ViewBuilder
    private func section(_ safety: Safety) -> some View {
        let cards = model.visibleSuggestions.filter { $0.safety == safety }
        if !cards.isEmpty {
            VStack(alignment: .leading, spacing: 8) {
                SectionHeader(safety: safety, total: Suggestion.combinedSize(of: cards),
                              isFolded: safety == .managed && !showsManaged) {
                    if safety == .managed { withAnimation(.snappy) { showsManaged.toggle() } }
                }
                if safety != .managed || showsManaged {
                    ForEach(cards) { SuggestionCard(suggestion: $0) }
                }
            }
            .padding(.top, 4)
        }
    }

    @ViewBuilder
    private var hiddenFooter: some View {
        let hidden = model.hiddenSuggestions
        if !hidden.isEmpty {
            VStack(alignment: .leading, spacing: 6) {
                Button {
                    withAnimation(.snappy) { showsHidden.toggle() }
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "chevron.right")
                            .font(.caption2.weight(.semibold))
                            .rotationEffect(.degrees(showsHidden ? 90 : 0))
                        Text("Hidden suggestions (\(hidden.count))")
                    }
                }
                .help(showsHidden ? "Fold the hidden suggestions away" : "See the suggestions you hid")
                .buttonStyle(.borderless)
                .foregroundStyle(Theme.secondaryText)
                if showsHidden {
                    ForEach(hidden) { suggestion in
                        HStack {
                            Text(suggestion.title).foregroundStyle(Theme.secondaryText)
                            Spacer()
                            Text(suggestion.size.formattedBytes)
                                .monospacedDigit()
                                .foregroundStyle(Theme.secondaryText)
                            Button("Restore") { model.hiddenSuggestionIDs.remove(suggestion.id) }
                                .buttonStyle(.bordered)
                                .controlSize(.small)
                        }
                        .font(.callout)
                    }
                }
            }
            .padding(.top, 4)
        }
    }

    // MARK: - Summary

    /// Everything the Safe suggestions shown would remove.
    private var safeItems: [ScanNode] {
        model.visibleSuggestions
            .filter { $0.safety == .safe && $0.kind.isSelectable }
            .flatMap(\.items)
    }

    private var summary: some View {
        let safe = Suggestion.combinedSize(of: model.visibleSuggestions.filter { $0.safety == .safe })
        let items = safeItems
        let allSelected = model.areAllSelected(items)
        return VStack(alignment: .leading, spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                Text(safe.formattedBytes)
                    .font(.largeTitle.weight(.bold))
                    .monospacedDigit()
                    .foregroundStyle(Theme.teal)
                Text("can be freed safely")
                    .foregroundStyle(Theme.secondaryText)
            }
            if !items.isEmpty {
                Button {
                    model.toggleSelection(items)
                } label: {
                    Text(allSelected ? "Deselect all safe" : "Select all safe")
                        .frame(maxWidth: .infinity)
                }
                .buttonStyle(.borderedProminent)
                .controlSize(.large)
                .tint(allSelected ? Theme.cream.opacity(0.25) : Theme.accent)
            }
            if model.selectionSize > 0 {
                Label("\(model.selectionSize.formattedBytes) selected", systemImage: "checkmark.circle.fill")
                    .font(.callout)
                    .foregroundStyle(Theme.text)
            }
        }
        .padding(.bottom, 4)
    }

    private func placeholder(_ text: String) -> some View {
        VStack(spacing: 10) {
            Image(systemName: "lightbulb")
                .font(.system(size: 28))
                .foregroundStyle(.secondary)
            Text(text)
                .multilineTextAlignment(.center)
                .foregroundStyle(.secondary)
        }
        .padding()
    }
}

/// "Safe to remove  12 GB" with a line on what that means.
private struct SectionHeader: View {
    let safety: Safety
    let total: Int64
    let isFolded: Bool
    let toggle: () -> Void

    private var title: String {
        switch safety {
        case .safe: "Safe to remove"
        case .review: "Check first"
        case .managed: "Handled by other tools"
        }
    }

    private var meaning: String {
        switch safety {
        case .safe: "Apps and tools recreate these when needed."
        case .review: "Your own files and app data. Look before removing."
        case .managed: "Warren shows how to clean these up instead of removing them."
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 6) {
                Circle().fill(safety.color).frame(width: 7, height: 7)
                Text(title.uppercased())
                    .font(.caption.weight(.semibold))
                    .tracking(0.6)
                    .foregroundStyle(Theme.text)
                Text(total.formattedBytes)
                    .font(.caption)
                    .monospacedDigit()
                    .foregroundStyle(Theme.secondaryText)
                Spacer()
                if safety == .managed {
                    Button(action: toggle) {
                        Image(systemName: "chevron.right")
                            .rotationEffect(.degrees(isFolded ? 0 : 90))
                    }
                    .buttonStyle(.borderless)
                    .foregroundStyle(Theme.secondaryText)
                    .help(isFolded ? "Show these suggestions" : "Fold these suggestions away")
                }
            }
            if !isFolded {
                Text(meaning)
                    .font(.caption)
                    .foregroundStyle(Theme.secondaryText)
            }
        }
        .contentShape(Rectangle())
        .onTapGesture { if safety == .managed { toggle() } }
    }
}

private struct SuggestionCard: View {
    @Environment(AppModel.self) private var model
    @State private var showsContents = false
    let suggestion: Suggestion

    /// How many of the biggest items "What's inside" lists.
    static let peekCount = 5

    private var isShown: Bool { model.sidebarSelection == .suggestion(suggestion.id) }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(alignment: .firstTextBaseline) {
                Label {
                    Text(suggestion.title).foregroundStyle(Theme.text)
                } icon: {
                    Image(systemName: suggestion.symbol)
                        .foregroundStyle(suggestion.group?.color ?? suggestion.safety.color)
                }
                .font(.headline)
                Spacer(minLength: 8)
                Text(suggestion.size.formattedBytes)
                    .monospacedDigit()
                    .fontWeight(.semibold)
                    .foregroundStyle(Theme.text)
            }
            Text(suggestion.detail)
                .font(.callout)
                .foregroundStyle(Theme.secondaryText)
                .fixedSize(horizontal: false, vertical: true)
            if case .instructions(let text) = suggestion.kind {
                InstructionsView(text: text)
            }
            contents
            HStack(spacing: 8) {
                Text("\(suggestion.items.count.formatted()) item\(suggestion.items.count == 1 ? "" : "s")")
                    .font(.caption)
                    .foregroundStyle(Theme.secondaryText)
                Spacer(minLength: 4)
                Menu {
                    Button("Hide This Suggestion") {
                        withAnimation(.snappy) { model.hideSuggestion(suggestion.id) }
                    }
                } label: {
                    Image(systemName: "ellipsis")
                }
                .menuStyle(.borderlessButton)
                .menuIndicator(.hidden)
                .fixedSize()
                .foregroundStyle(Theme.secondaryText)
                .help("More options")
                Button("Show", action: show)
                    .buttonStyle(.bordered)
                    .help("Show these items in the map and list")
                if suggestion.kind.isSelectable {
                    let allSelected = model.areAllSelected(suggestion.items)
                    Button(allSelected ? "Deselect" : "Select") {
                        model.toggleSelection(suggestion.items)
                    }
                    .buttonStyle(.borderedProminent)
                    .tint(allSelected ? Theme.cream.opacity(0.25) : Theme.accent)
                    .help(allSelected ? "Remove these from the selection" : "Add these to the selection")
                }
            }
            .controlSize(.small)
        }
        .card()
        .overlay {
            // The card being shown in the map and list gets an accent outline.
            RoundedRectangle(cornerRadius: 10)
                .strokeBorder(Theme.accent, lineWidth: isShown ? 2 : 0)
        }
        .contentShape(Rectangle())
        .onTapGesture(perform: show)
        .contextMenu {
            Button("Show in Map and List", action: show)
            Button("Hide This Suggestion") { withAnimation(.snappy) { model.hideSuggestion(suggestion.id) } }
        }
    }

    /// The biggest items, one line each, behind a "What's inside" disclosure.
    @ViewBuilder
    private var contents: some View {
        let items = suggestion.items.sorted { $0.size > $1.size }
        if !items.isEmpty {
            VStack(alignment: .leading, spacing: 4) {
                Button {
                    withAnimation(.snappy) { showsContents.toggle() }
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "chevron.right")
                            .font(.caption2.weight(.semibold))
                            .rotationEffect(.degrees(showsContents ? 90 : 0))
                        Text("What's inside")
                    }
                }
                .buttonStyle(.borderless)
                .font(.caption)
                .foregroundStyle(Theme.accent)
                if showsContents {
                    ForEach(items.prefix(Self.peekCount)) { node in
                        ItemPeekRow(node: node)
                    }
                    if items.count > Self.peekCount {
                        Button("and \((items.count - Self.peekCount).formatted()) more…", action: show)
                            .buttonStyle(.borderless)
                            .font(.caption)
                            .foregroundStyle(Theme.secondaryText)
                            .help("Show them all in the list")
                    }
                }
            }
        }
    }

    private func show() {
        model.sidebarSelection = .suggestion(suggestion.id)
    }
}

/// One item inside a suggestion: its name and size, with where it is on hover.
private struct ItemPeekRow: View {
    @Environment(AppModel.self) private var model
    let node: ScanNode

    var body: some View {
        HStack(spacing: 6) {
            Image(systemName: node.isDirectory ? "folder" : "doc")
                .foregroundStyle(Theme.secondaryText)
                .frame(width: 14)
            Text(node.name)
                .lineLimit(1)
                .truncationMode(.middle)
                .foregroundStyle(Theme.text)
            Spacer(minLength: 6)
            Text(node.size.formattedBytes)
                .monospacedDigit()
                .foregroundStyle(Theme.secondaryText)
        }
        .font(.caption)
        .help(node.path)
        .contentShape(Rectangle())
        .contextMenu {
            Button("Reveal in Finder") { model.revealInFinder(node) }
            Button("Show in List") { model.showInList(node) }
        }
    }
}

/// How to clean up something Warren leaves to its own tools. A `command` in backticks
/// is pulled out into a box with a Copy button.
struct InstructionsView: View {
    let text: String
    @State private var copied = false
    @State private var confirmingRun = false
    @State private var runError: String?

    var body: some View {
        let parts = Self.split(text)
        VStack(alignment: .leading, spacing: 6) {
            if let command = parts.command {
                VStack(alignment: .leading, spacing: 8) {
                    Text(command)
                        .font(.system(.callout, design: .monospaced))
                        .foregroundStyle(Theme.text)
                        .textSelection(.enabled)
                        .fixedSize(horizontal: false, vertical: true)
                    HStack(spacing: 6) {
                        Spacer(minLength: 0)
                        Button {
                            NSPasteboard.general.clearContents()
                            NSPasteboard.general.setString(command, forType: .string)
                            copied = true
                            Task {
                                try? await Task.sleep(for: .seconds(1.5))
                                copied = false
                            }
                        } label: {
                            Label(copied ? "Copied" : "Copy", systemImage: copied ? "checkmark" : "doc.on.doc")
                        }
                        .buttonStyle(.bordered)
                        .help("Copy the command")
                        Button {
                            confirmingRun = true
                        } label: {
                            Label("Run in Terminal", systemImage: "terminal")
                        }
                        .buttonStyle(.borderedProminent)
                        .tint(Theme.accent)
                        .help("Open Terminal and run this command")
                    }
                    .controlSize(.small)
                }
                .padding(8)
                .background(Theme.navy, in: RoundedRectangle(cornerRadius: 6))
                .confirmationDialog("Run this command in Terminal?", isPresented: $confirmingRun) {
                    Button("Run in Terminal") {
                        do {
                            try TerminalCommand.run(command)
                        } catch {
                            runError = error.localizedDescription
                        }
                    }
                    Button("Cancel", role: .cancel) {}
                } message: {
                    Text("\(command)\n\nTerminal opens and runs it. It removes data, and you'll see its output and answer any question it asks.")
                }
                .alert("Couldn't open Terminal", isPresented: Binding(
                    get: { runError != nil }, set: { if !$0 { runError = nil } }
                )) {
                    Button("OK", role: .cancel) {}
                } message: {
                    Text(runError ?? "")
                }
            }
            if !parts.rest.isEmpty {
                Text(parts.rest)
                    .font(.caption)
                    .foregroundStyle(Theme.secondaryText)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
    }

    /// "Run `cmd`, or do X." → command "cmd", rest "Or do X."
    static func split(_ text: String) -> (command: String?, rest: String) {
        let pieces = text.components(separatedBy: "`")
        guard pieces.count >= 3 else { return (nil, text) }
        let command = pieces[1]
        var rest = pieces.dropFirst(2).joined(separator: "`")
            .trimmingCharacters(in: CharacterSet(charactersIn: " ,"))
        if rest.hasPrefix("or ") { rest = "Or " + rest.dropFirst(3) }
        let before = pieces[0].trimmingCharacters(in: .whitespaces)
        if !before.isEmpty, before != "Run" {
            rest = rest.isEmpty ? before : before + " " + rest
        }
        return (command, rest)
    }
}
