import AppKit
import SwiftUI

/// The Settings window (DutyDesk Warren › Settings…, ⌘,).
struct SettingsView: View {
    var body: some View {
        TabView {
            GeneralSettings()
                .tabItem { Label("General", systemImage: "gearshape") }
            AppearanceSettings()
                .tabItem { Label("Appearance", systemImage: "paintpalette") }
            LanguageSettings()
                .tabItem { Label("Language", systemImage: "globe") }
            AboutSettings()
                .tabItem { Label("About", systemImage: "info.circle") }
        }
        .frame(width: 480)
        .fixedSize(horizontal: false, vertical: true)
    }
}

private struct GeneralSettings: View {
    @Environment(AppModel.self) private var model
    @AppStorage(SettingsKey.scanOnLaunch) private var scanOnLaunch = false
    @AppStorage(SettingsKey.largeFileSize) private var largeFileSize = 500_000_000
    @AppStorage(SettingsKey.unusedMonths) private var unusedMonths = 12
    @AppStorage(SettingsKey.openLastScan) private var openLastScan = true
    @AppStorage(SettingsKey.keptScans) private var keptScans = 10

    static let largeSizes = [100_000_000, 500_000_000, 1_000_000_000, 5_000_000_000]

    var body: some View {
        Form {
            Section {
                Toggle("Show the last scan when Warren opens", isOn: $openLastScan)
                Toggle("Scan the disk when Warren opens", isOn: $scanOnLaunch)
                Picker("Keep saved scans", selection: $keptScans) {
                    Text("Don't save").tag(0)
                    Text("Last 5").tag(5)
                    Text("Last 10").tag(10)
                    Text("Last 20").tag(20)
                }
                LabeledContent("Saved scans") {
                    Button("Delete All…") { model.confirmingDeleteScans = true }
                        .disabled(model.savedScans.isEmpty)
                }
            } footer: {
                Text("Saved scans open from File › Saved Scans. Each is a few megabytes.")
                    .foregroundStyle(.secondary)
            }
            Section {
                Picker("Large files are at least", selection: $largeFileSize) {
                    ForEach(Self.largeSizes, id: \.self) { size in
                        Text(Int64(size).formattedBytes).tag(size)
                    }
                }
                Picker("Files count as unused after", selection: $unusedMonths) {
                    Text("6 months").tag(6)
                    Text("1 year").tag(12)
                    Text("2 years").tag(24)
                }
            } footer: {
                Text("Used by Large files, Unused, and the matching suggestion.")
                    .foregroundStyle(.secondary)
            }
            Section {
                LabeledContent("Hidden suggestions") {
                    Button("Show All Again") { model.hiddenSuggestionIDs = [] }
                        .disabled(model.hiddenSuggestionIDs.isEmpty)
                }
            } footer: {
                Text(model.hiddenSuggestionIDs.isEmpty ? "You haven't hidden any suggestions."
                                                       : "\(model.hiddenSuggestionIDs.count) suggestions hidden.")
                    .foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
        .onChange(of: keptScans) { _, count in
            ScanStore.prune(keeping: count)
            model.refreshSavedScans()
        }
        .onAppear { model.refreshSavedScans() }
        .onChange(of: largeFileSize) { model.settingsChanged() }
        .onChange(of: unusedMonths) { model.settingsChanged() }
    }
}

private struct AppearanceSettings: View {
    @AppStorage(SettingsKey.theme) private var theme: AppTheme = .warren

    var body: some View {
        Form {
            Section {
                Picker("Theme", selection: $theme) {
                    ForEach(AppTheme.allCases) { option in
                        ThemeSwatchLabel(theme: option).tag(option)
                    }
                }
                .pickerStyle(.inline)
            } footer: {
                Text("Match System uses Light when macOS is in light mode and Warren when it's in dark mode.")
                    .foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }
}

/// A theme's name with a small preview of its colors.
private struct ThemeSwatchLabel: View {
    let theme: AppTheme

    var body: some View {
        HStack(spacing: 10) {
            if theme == .system {
                HStack(spacing: 0) {
                    swatch(.light)
                    swatch(.warren)
                }
                .clipShape(RoundedRectangle(cornerRadius: 4))
            } else {
                swatch(theme.palette(systemScheme: .dark))
                    .clipShape(RoundedRectangle(cornerRadius: 4))
            }
            Text(theme.title)
        }
    }

    private func swatch(_ palette: Palette) -> some View {
        ZStack(alignment: .bottomTrailing) {
            palette.background.color
            Circle().fill(palette.accent.color).frame(width: 7, height: 7).padding(3)
        }
        .frame(width: theme == .system ? 14 : 28, height: 18)
        .overlay(alignment: .topLeading) {
            Capsule().fill(palette.text.color.opacity(0.8)).frame(width: 10, height: 2).padding(4)
        }
    }
}

private struct LanguageSettings: View {
    /// The language this launch runs in.
    private let running = Bundle.main.preferredLocalizations.first ?? "en"
    /// The choice saved for Warren; nil follows the Mac's language.
    @State private var chosen: String? = LanguageSettings.savedLanguage

    var body: some View {
        Form {
            Section {
                Picker("Language", selection: $chosen) {
                    Text("Same as the Mac").tag(String?.none)
                    Divider()
                    ForEach(Self.languages, id: \.self) { code in
                        Text(Self.name(of: code)).tag(Optional(code))
                    }
                }
                .onChange(of: chosen) { _, code in Self.save(code) }
            } footer: {
                if needsRestart {
                    HStack {
                        Text("Warren uses the new language after it restarts.")
                            .foregroundStyle(.secondary)
                        Spacer()
                        Button("Restart Warren") { Self.relaunch() }
                            .buttonStyle(.borderedProminent)
                    }
                } else {
                    Text("You can also pick Warren's language in System Settings › General › Language & Region.")
                        .foregroundStyle(.secondary)
                }
            }
        }
        .formStyle(.grouped)
    }

    /// Languages Warren is translated into, in the bundle.
    static let languages: [String] = {
        // The bundle lists each language twice: once from Info.plist, once from its .lproj folder.
        let codes = Set(Bundle.main.localizations).subtracting(["Base"])
        return (codes.isEmpty ? ["en"] : Array(codes)).sorted { name(of: $0) < name(of: $1) }
    }()

    /// The language's own name for itself, e.g. "Deutsch", "עברית".
    static func name(of code: String) -> String {
        let locale = Locale(identifier: code)
        return locale.localizedString(forIdentifier: code)?.localizedCapitalized ?? code
    }

    /// True when the saved choice would start Warren in a different language than this launch.
    private var needsRestart: Bool {
        let preferences = chosen.map { [$0] } ?? Self.macLanguages
        let target = Bundle.preferredLocalizations(from: Bundle.main.localizations, forPreferences: preferences).first
        return (target ?? "en") != running
    }

    /// The Mac's own language order, ignoring Warren's override.
    static var macLanguages: [String] {
        CFPreferencesCopyValue("AppleLanguages" as CFString, kCFPreferencesAnyApplication,
                               kCFPreferencesCurrentUser, kCFPreferencesAnyHost) as? [String] ?? ["en"]
    }

    /// Warren's own language list, which macOS reads at launch ("AppleLanguages" in its defaults).
    static var savedLanguage: String? {
        (UserDefaults.standard.persistentDomain(forName: Bundle.main.bundleIdentifier ?? "")?["AppleLanguages"] as? [String])?.first
    }

    static func save(_ code: String?) {
        if let code {
            UserDefaults.standard.set([code], forKey: "AppleLanguages")
        } else {
            UserDefaults.standard.removeObject(forKey: "AppleLanguages")
        }
    }

    /// Opens a new copy of Warren once this one has quit, then quits.
    static func relaunch() {
        let path = Bundle.main.bundlePath
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/bin/sh")
        task.arguments = ["-c", "while kill -0 \(ProcessInfo.processInfo.processIdentifier) 2>/dev/null; do sleep 0.2; done; /usr/bin/open \"$0\"", path]
        try? task.run()
        NSApp.terminate(nil)
    }
}

/// Settings › About: what the app is, its version, the website and the update check.
private struct AboutSettings: View {
    @Environment(UpdateChecker.self) private var updates
    @AppStorage(SettingsKey.checkForUpdates) private var checkAutomatically = true

    var body: some View {
        VStack(spacing: 14) {
            HStack(alignment: .top, spacing: 16) {
                Image(nsImage: NSApp.applicationIconImage)
                    .resizable()
                    .frame(width: 72, height: 72)
                VStack(alignment: .leading, spacing: 6) {
                    Text(verbatim: AppInfo.name)
                        .font(.title2.weight(.semibold))
                    Text("Version \(AppInfo.version) (\(AppInfo.build))")
                        .foregroundStyle(.secondary)
                        .textSelection(.enabled)
                    Text(AboutPanel.intro)
                        .fixedSize(horizontal: false, vertical: true)
                        .padding(.top, 4)
                    Link(destination: AppInfo.website) {
                        Label("dutydesk.pro", systemImage: "safari")
                    }
                    .padding(.top, 2)
                }
                Spacer(minLength: 0)
            }

            Form {
                Section {
                    Toggle("Check for updates automatically", isOn: $checkAutomatically)
                    LabeledContent {
                        Button("Check Now") { Task { await updates.check() } }
                            .disabled(updates.state == .checking)
                    } label: {
                        updateStatus
                    }
                }
            }
            .formStyle(.grouped)
            .scrollDisabled(true)
            .frame(height: 110)

            Text(verbatim: "© DutyDesk")
                .font(.footnote)
                .foregroundStyle(.secondary)
        }
        .padding(20)
    }

    @ViewBuilder private var updateStatus: some View {
        switch updates.state {
        case .checking:
            HStack(spacing: 6) {
                ProgressView().controlSize(.small)
                Text("Checking…")
            }
        case .upToDate:
            Label("You have the latest version.", systemImage: "checkmark.circle.fill")
                .foregroundStyle(.green)
        case .available(let release):
            HStack(spacing: 8) {
                Text("Version \(release.version) is available.")
                Link("Get It", destination: release.url)
            }
        case .failed:
            Label("Couldn't reach dutydesk.pro. Try again later.", systemImage: "exclamationmark.triangle")
                .foregroundStyle(.orange)
        case .idle:
            if let last = updates.lastChecked {
                Text("Last checked \(last.formatted(.relative(presentation: .named)))")
            } else {
                Text("Not checked yet")
            }
        }
    }
}

/// The standard About window, with the app's intro and website added.
enum AboutPanel {
    static var intro: String {
        String(localized: "See what's using your disk and what's safe to remove. DutyDesk Warren scans the whole startup disk, groups what it finds, labels each item Safe, Review or Managed, and only ever moves things to the Trash after you confirm.")
    }

    @MainActor static func show() {
        let credits = NSMutableAttributedString(string: intro + "\n\n", attributes: [
            .font: NSFont.systemFont(ofSize: NSFont.smallSystemFontSize),
            .foregroundColor: NSColor.labelColor,
        ])
        credits.append(NSAttributedString(string: "dutydesk.pro", attributes: [
            .font: NSFont.systemFont(ofSize: NSFont.smallSystemFontSize),
            .link: AppInfo.website,
        ]))
        let centered = NSMutableParagraphStyle()
        centered.alignment = .center
        credits.addAttribute(.paragraphStyle, value: centered, range: NSRange(location: 0, length: credits.length))
        NSApp.orderFrontStandardAboutPanel(options: [
            .applicationName: AppInfo.name,
            .credits: credits,
        ])
        NSApp.activate()
    }
}
