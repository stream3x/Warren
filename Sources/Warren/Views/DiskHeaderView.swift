import SwiftUI

struct DiskHeaderView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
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
                    if let scannedAt = model.scannedAt {
                        Text("Scanned \(scannedAt.formatted(date: .omitted, time: .shortened))")
                            .font(.caption)
                            .lineLimit(1)
                            .foregroundStyle(.secondary)
                    }
                }
                UsageBar(used: volume.used, total: volume.total)
                    .frame(height: 8)
            }
            if model.isScanning {
                HStack(spacing: 8) {
                    ProgressView().controlSize(.small)
                    Text("\(model.progress.files.formatted()) files · \(model.progress.bytes.formattedBytes)")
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

    private func stat(_ label: String, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(label).font(.caption).foregroundStyle(.secondary)
            Text(value).font(.title3.weight(.medium)).monospacedDigit()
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
                Capsule().fill(.quaternary)
                Capsule()
                    .fill(fraction > 0.9 ? Color.red : Color.accentColor)
                    .frame(width: geo.size.width * fraction)
            }
        }
    }
}
