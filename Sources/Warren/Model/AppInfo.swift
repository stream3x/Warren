import Foundation

/// The app's name, version and website, as shown in About and used by the update check.
enum AppInfo {
    static let name = "DutyDesk Warren"
    static let website = URL(string: "https://dutydesk.pro/")!
    /// Where the update check reads the newest version. Served by the dutydesk.pro website.
    static let updateFeed = URL(string: "https://dutydesk.pro/downloads/warren/latest.json")!

    /// e.g. "0.2.0". "dev" when run without the app bundle (swift run, tests).
    static var version: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "dev"
    }

    static var build: Int {
        Int(Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "") ?? 0
    }
}

extension String {
    /// Keeps a file path left to right inside right-to-left text (Hebrew, Arabic), so
    /// "/Users/admin" doesn't turn into "Users/admin/".
    var isolatedLeftToRight: String { "\u{2066}" + self + "\u{2069}" }
}
