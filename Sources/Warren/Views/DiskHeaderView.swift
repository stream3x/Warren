import SwiftUI

struct DiskHeaderView: View {
    @Environment(AppModel.self) private var model

    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var showsBanner: Bool { model.isShowingSavedScan && !model.isScanning }

    var body: some View {
        content
            // The saved-scan banner fades while its space closes, so the map doesn't jump up.
            .animation(reduceMotion ? nil : Motion.easeOut(duration: 0.2), value: showsBanner)
    }

    private var content: some View {
        VStack(alignment: .leading, spacing: 10) {
            if let volume = model.volume {
                HStack(spacing: 16) {
                    stat("Disk", volume.total.formattedBytes)
                    stat("Used", volume.used.formattedBytes)
                    stat("Free", volume.available.formattedBytes)
                    if volume.purgeable > 0 {
                        stat("Purgeable", volume.purgeable.formattedBytes)
                    }
                    Spacer()
                }
                UsageBar(used: volume.used, total: volume.total)
                    .frame(height: 8)
            }
            if model.isShowingSavedScan, !model.isScanning, let scannedAt = model.scannedAt {
                SavedScanBanner(date: scannedAt)
                    .transition(.opacity)
            }
            if model.isScanning {
                HStack(spacing: 8) {
                    ProgressView().controlSize(.small)
                    Text("\(model.progress.files) files · \(model.progress.bytes.formattedBytes)")
                        .monospacedDigit()
                    Text(model.progress.currentPath)
                        .lineLimit(1)
                        .truncationMode(.middle)
                        .foregroundStyle(.secondary)
                }
                .font(.callout)
            }
        }
    }

    private func stat(_ label: LocalizedStringKey, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(label).font(.caption).foregroundStyle(Theme.secondaryText)
                .lineLimit(1)
                .fixedSize()
            Text(value).font(.title3.weight(.semibold)).monospacedDigit().foregroundStyle(Theme.text)
                .lineLimit(1)
                .fixedSize()
        }
    }
}

private struct UsageBar: View {
    let used: Int64
    let total: Int64

    var body: some View {
        GeometryReader { geo in
            let fraction = total > 0 ? min(1, Double(used) / Double(total)) : 0
            ZStack(alignment: .leading) {
                Capsule().fill(Theme.text.opacity(0.10))
                Capsule()
                    .fill(fraction > 0.9 ? Theme.danger : Theme.accent)
                    .frame(width: geo.size.width * fraction)
            }
        }
    }
}

/// Says the numbers come from an earlier scan, so things may have changed since.
private struct SavedScanBanner: View {
    @Environment(AppModel.self) private var model
    let date: Date

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: "clock.arrow.circlepath").foregroundStyle(Theme.accent)
            Text("Showing a saved scan from \(date.formatted(date: .abbreviated, time: .shortened)). Files may have changed since.")
                .lineLimit(2)
                .foregroundStyle(Theme.text)
            Spacer(minLength: 8)
            Button("Rescan") { model.startScan() }
                .controlSize(.small)
        }
        .font(.callout)
        .padding(.horizontal, 10)
        .padding(.vertical, 6)
        .background(Theme.accent.opacity(0.12), in: RoundedRectangle(cornerRadius: 8))
    }
}
