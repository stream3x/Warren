import SwiftUI

struct SelectionTrayView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var confirming = false

    private var isShown: Bool { !model.effectiveSelection.isEmpty || model.statusMessage != nil }

    var body: some View {
        Group { tray }
            // Slides up from the bottom edge it belongs to, and leaves a little faster.
            .animation(Motion.easeOut(duration: isShown ? 0.2 : 0.16), value: isShown)
    }

    @ViewBuilder private var tray: some View {
        let items = model.effectiveSelection
        if isShown {
            VStack(spacing: 0) {
                Divider()
                HStack(spacing: 12) {
                    if items.isEmpty, let message = model.statusMessage {
                        Label(message, systemImage: "checkmark.circle")
                            .foregroundStyle(.secondary)
                        Spacer()
                        if !model.lockedItems.isEmpty {
                            Button(model.isMovingWithFinder ? "Waiting for Finder…" : "Move with Finder…") {
                                model.moveLockedItemsWithFinder()
                            }
                            .disabled(model.isMovingWithFinder)
                            .help("Finder asks for an administrator password, then moves them to the Trash")
                        }
                        Button("Dismiss") { model.statusMessage = nil }
                    } else {
                        Text("\(items.count) selected")
                            .font(.headline)
                        Text(model.selectionSize.formattedBytes)
                            .monospacedDigit()
                            .foregroundStyle(.secondary)
                        Spacer()
                        Button("Clear") { model.clearSelection() }
                        Button("Move to Trash…", role: .destructive) {
                            // Say so before asking, if something selected is already gone.
                            if model.selectionStillExists() { confirming = true }
                        }
                            .buttonStyle(.borderedProminent)
                            .tint(Theme.danger)
                    }
                }
                .padding(.horizontal)
                .padding(.vertical, 10)
            }
            .background(Theme.panel)
            .transition(reduceMotion ? .opacity : .move(edge: .bottom).combined(with: .opacity))
            .confirmationDialog(
                "Move \(items.count) items (\(model.selectionSize.formattedBytes)) to the Trash?",
                isPresented: $confirming
            ) {
                Button("Move to Trash", role: .destructive) { model.moveSelectionToTrash() }
                Button("Cancel", role: .cancel) {}
            } message: {
                Text(confirmationMessage(items))
            }
        }
    }

    private func confirmationMessage(_ items: [ScanNode]) -> String {
        let review = items.filter { $0.safety == .review }
        var lines = items.prefix(8).map { "• \($0.name) — \($0.size.formattedBytes) (\($0.safety.title))" }
        if items.count > 8 { lines.append(String(localized: "…and \(items.count - 8) more")) }
        if !review.isEmpty {
            lines.append("")
            lines.append(String(localized: "\(review.count) items are marked Review and may be your own data."))
        }
        lines.append(String(localized: "You can restore anything from the Trash until you empty it."))
        return lines.joined(separator: "\n")
    }
}
