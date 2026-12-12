import AppKit
import Observation

/// What the website says about the newest version (`latest.json`).
struct ReleaseInfo: Codable, Equatable, Sendable {
    var version: String
    var build: Int?
    /// The page to get the new version from.
    var url: URL
    var notes: String?
}

/// Checks dutydesk.pro for a newer version: once a day at launch when allowed, or when asked.
@MainActor @Observable
final class UpdateChecker {
    enum State: Equatable {
        case idle
        case checking
        case upToDate
        case available(ReleaseInfo)
        case failed
    }

    private(set) var state: State = .idle
    private(set) var lastChecked: Date? = UserDefaults.standard.object(forKey: SettingsKey.lastUpdateCheck) as? Date

    nonisolated static var checksAutomatically: Bool {
        UserDefaults.standard.object(forKey: SettingsKey.checkForUpdates) as? Bool ?? true
    }

    /// At launch: checks quietly if allowed and the last check was more than a day ago.
    func checkIfDue() {
        guard Self.checksAutomatically else { return }
        if let lastChecked, Date().timeIntervalSince(lastChecked) < 24 * 3600 { return }
        Task { await check(quietly: true) }
    }

    /// `quietly`: only speak up when there is a newer version (the launch check).
    /// `announcingResult`: also say so when there's nothing new or the check failed (the menu item).
    func check(quietly: Bool = false, announcingResult: Bool = false) async {
        guard state != .checking else { return }
        state = .checking
        do {
            var request = URLRequest(url: AppInfo.updateFeed, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 15)
            request.setValue("DutyDesk-Warren/\(AppInfo.version)", forHTTPHeaderField: "User-Agent")
            let (data, response) = try await URLSession.shared.data(for: request)
            guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
            let release = try JSONDecoder().decode(ReleaseInfo.self, from: data)
            lastChecked = Date()
            UserDefaults.standard.set(lastChecked, forKey: SettingsKey.lastUpdateCheck)
            if Self.isNewer(release, thanVersion: AppInfo.version, build: AppInfo.build) {
                state = .available(release)
                Self.announce(release)
            } else {
                state = .upToDate
                if announcingResult {
                    Self.tell(String(localized: "You have the latest version"),
                              String(localized: "\(AppInfo.name) \(AppInfo.version) is the newest version."))
                }
            }
        } catch {
            state = quietly ? .idle : .failed
            if announcingResult {
                Self.tell(String(localized: "Couldn't check for updates"),
                          String(localized: "dutydesk.pro couldn't be reached. Check your connection and try again."))
            }
        }
    }

    // App-wide alerts, so they show whichever window is in front (or none).

    private static func announce(_ release: ReleaseInfo) {
        let alert = NSAlert()
        alert.messageText = String(localized: "A new version of \(AppInfo.name) is available")
        alert.informativeText = String(localized: "You have version \(AppInfo.version).\(release.notes.map { "\n\n" + $0 } ?? "")")
        alert.addButton(withTitle: String(localized: "Get Version \(release.version)"))
        alert.addButton(withTitle: String(localized: "Later"))
        NSApp.activate()
        if alert.runModal() == .alertFirstButtonReturn { NSWorkspace.shared.open(release.url) }
    }

    private static func tell(_ title: String, _ message: String) {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = message
        NSApp.activate()
        alert.runModal()
    }

    /// Compares "1.2.10" with "1.2.9" part by part; the build number breaks ties.
    nonisolated static func isNewer(_ release: ReleaseInfo, thanVersion version: String, build: Int) -> Bool {
        guard version != "dev" else { return false }
        let new = release.version.split(separator: ".").map { Int($0) ?? 0 }
        let old = version.split(separator: ".").map { Int($0) ?? 0 }
        for i in 0..<max(new.count, old.count) {
            let a = i < new.count ? new[i] : 0, b = i < old.count ? old[i] : 0
            if a != b { return a > b }
        }
        return (release.build ?? 0) > build
    }
}
