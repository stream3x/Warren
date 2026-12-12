import Foundation

/// UserDefaults keys for Settings, in one place so views and the model agree.
enum SettingsKey {
    static let scanOnLaunch = "scanOnLaunch"
    static let largeFileSize = "largeFileSize"
    static let unusedMonths = "unusedMonths"
    static let theme = "theme"
    static let openLastScan = "openLastScan"
    static let keptScans = "keptScans"
    static let checkForUpdates = "checkForUpdates"
    static let lastUpdateCheck = "lastUpdateCheck"
}
