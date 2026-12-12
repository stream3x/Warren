import AppKit
import SwiftUI

/// The right-side panel: cleanup ideas built from the last scan.
struct SuggestionsView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        Group {
            if model.root == nil {
                placeholder(model.isScanning ? "Suggestions appear when the scan finishes."
                                             : "Scan your disk to see suggestions.")
            } else if model.suggestions.isEmpty {
                placeholder("Nothing worth cleaning right now.")
            } else {
                ScrollView {
                    VStack(alignment: .leading, spacing: 12) {
                        summary
                        ForEach(model.suggestions) { SuggestionCard(suggestion: $0) }
                    }
                    .padding()
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private var summary: some View {
        let safe = Suggestion.combinedSize(of: model.suggestions.filter { $0.safety == .safe })
        return VStack(alignment: .leading, spacing: 2) {
            Text(safe.formattedBytes)
                .font(.largeTitle.weight(.bold))
                .monospacedDigit()
                .foregroundStyle(Theme.teal)
            Text("can be freed safely")
                .foregroundStyle(Theme.secondaryText)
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

private struct SuggestionCard: View {
    @Environment(AppModel.self) private var model
    let suggestion: Suggestion

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(alignment: .firstTextBaseline) {
                Label {
                    Text(suggestion.title).foregroundStyle(Theme.text)
                } icon: {
                    Image(systemName: suggestion.symbol)
                        .foregroundStyle(suggestion.group?.color ?? Theme.orange)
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
            HStack(spacing: 8) {
                SafetyBadge(safety: suggestion.safety)
                Text("\(suggestion.items.count) item\(suggestion.items.count == 1 ? "" : "s")")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Spacer()
                if let group = suggestion.group {
                    Button("Show") { model.sidebarSelection = .group(group) }
                        .controlSize(.small)
                }
            }
            action
        }
        .card()
    }

    @ViewBuilder
    private var action: some View {
        switch suggestion.kind {
        case .select:
            let allSelected = model.areAllSelected(suggestion.items)
            Button(allSelected ? "Deselect" : "Select \(suggestion.items.count == 1 ? "it" : "all")") {
                model.toggleSelection(suggestion.items)
            }
            .buttonStyle(.borderedProminent)
            .tint(allSelected ? Theme.cream.opacity(0.25) : Theme.accent)
            .frame(maxWidth: .infinity, alignment: .trailing)
        case .instructions(let text):
            Text(LocalizedStringKey(text))
                .font(.caption)
                .foregroundStyle(.secondary)
                .textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true)
        }
    }
}
