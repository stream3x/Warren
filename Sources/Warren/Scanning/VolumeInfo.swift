import AppKit
import Foundation

/// Totals for the startup volume, as macOS reports them.
struct VolumeInfo: Sendable {
    let total: Int64
    let available: Int64
    /// Available space including purgeable data macOS can free on demand.
    let availableForImportantUsage: Int64

    var used: Int64 { total - available }
    var purgeable: Int64 { max(0, availableForImportantUsage - available) }

    static func current(for url: URL = URL(fileURLWithPath: "/")) -> VolumeInfo? {
        let keys: Set<URLResourceKey> = [
            .volumeTotalCapacityKey,
            .volumeAvailableCapacityKey,
            .volumeAvailableCapacityForImportantUsageKey,
        ]
        guard let values = try? url.resourceValues(forKeys: keys),
              let total = values.volumeTotalCapacity,
              let available = values.volumeAvailableCapacity else { return nil }
        return VolumeInfo(
            total: Int64(total),
            available: Int64(available),
            availableForImportantUsage: values.volumeAvailableCapacityForImportantUsage ?? Int64(available)
        )
    }
}

enum Permissions {
    /// macOS gives no API to ask "do I have Full Disk Access?", so probe a folder it protects.
    static var hasFullDiskAccess: Bool {
        let probes = ["Library/Safari", "Library/Mail", "Library/Messages"]
        let home = FileManager.default.homeDirectoryForCurrentUser
        return probes.contains { probe in
            (try? FileManager.default.contentsOfDirectory(
                atPath: home.appendingPathComponent(probe).path)) != nil
        }
    }

    static func openFullDiskAccessSettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_AllFiles") {
            NSWorkspace.shared.open(url)
        }
    }
}
