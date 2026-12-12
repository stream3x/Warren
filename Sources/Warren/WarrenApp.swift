import AppKit
import SwiftUI

struct WarrenApp: App {
    @State private var model = AppModel()
    @State private var updates = UpdateChecker()

    init() {
        // Needed when run with `swift run` (no .app bundle) so the window and Dock icon appear.
        NSApplication.shared.setActivationPolicy(.regular)
        NSApplication.shared.activate(ignoringOtherApps: true)
    }

    var body: some Scene {
        WindowGroup(AppInfo.name) {
            ThemedRoot {
                ContentView()
                    .environment(model)
                    .environment(updates)
                    .frame(minWidth: 1000, minHeight: 680)
                    .tint(Theme.accent)
            }
        }
        .commands {
            WarrenCommands(model: model)
            CommandGroup(replacing: .appInfo) {
                Button("About \(AppInfo.name)") { AboutPanel.show() }
                Button("Check for Updates…") {
                    Task { await updates.check(announcingResult: true) }
                }
            }
        }

        Settings {
            SettingsView()
                .environment(model)
                .environment(updates)
        }
    }
}

/// Menu bar commands: scanning, search, the View menu's layout and colors, and the Go menu.
struct WarrenCommands: Commands {
    let model: AppModel
    @AppStorage("detailLayout") private var layout: DetailLayout = .both
    @AppStorage("treemapColorMode") private var colorMode: TreemapColorMode = .folders

    var body: some Commands {
        CommandGroup(after: .newItem) {
            Button("Scan Disk") { model.startScan() }
                .keyboardShortcut("r")
                .disabled(model.isScanning)
            Button("Stop Scan") { model.stopScan() }
                .keyboardShortcut(".")
                .disabled(!model.isScanning)
            Menu("Saved Scans") {
                if model.savedScans.isEmpty {
                    Text("No saved scans yet")
                }
                ForEach(model.savedScans) { entry in
                    Toggle(isOn: Binding(get: { model.currentScanURL == entry.url },
                                         set: { if $0 { model.openSavedScan(entry) } })) {
                        Text("\(entry.summary.date.formatted(date: .abbreviated, time: .shortened)) — \(entry.summary.size.formattedBytes)")
                    }
                }
                if !model.savedScans.isEmpty {
                    Divider()
                    Button("Delete Saved Scans…") { model.confirmingDeleteScans = true }
                }
            }
            .disabled(model.isScanning)
        }
        CommandGroup(replacing: .textEditing) {
            Button("Search Disk…") { model.searchFocusRequest += 1 }
                .keyboardShortcut("f")
        }
        CommandGroup(after: .sidebar) {
            Button(model.showsSuggestions ? "Hide Suggestions" : "Show Suggestions") {
                model.showsSuggestions.toggle()
            }
            .keyboardShortcut("s", modifiers: [.command, .option])
            Divider()
            Picker("Layout", selection: $layout) {
                ForEach(Array(DetailLayout.allCases.enumerated()), id: \.element) { index, option in
                    Text(option.title)
                        .tag(option)
                        .keyboardShortcut(KeyEquivalent(Character("\(index + 1)")))
                }
            }
            .pickerStyle(.inline)
            Divider()
            Picker("Color Map By", selection: $colorMode) {
                ForEach(Array(TreemapColorMode.allCases.enumerated()), id: \.element) { index, mode in
                    Text(mode.title)
                        .tag(mode)
                        .keyboardShortcut(KeyEquivalent(Character("\(index + 1)")), modifiers: [.command, .option])
                }
            }
            Divider()
        }
        CommandMenu("Go") {
            Button("Back") { model.goBack() }
                .keyboardShortcut("[")
                .disabled(!model.canGoBack)
            Button("Forward") { model.goForward() }
                .keyboardShortcut("]")
                .disabled(!model.canGoForward)
            Button("Enclosing Folder") { model.zoomOut() }
                .keyboardShortcut(.upArrow)
                .disabled(!model.canGoUp)
            Divider()
            Button("Top of Disk") { model.sidebarSelection = .all; model.focus = model.root }
                .keyboardShortcut(.upArrow, modifiers: [.command, .shift])
                .disabled(model.root == nil || model.focus === model.root)
        }
    }
}

/// Applies the theme chosen in Settings › Appearance to everything inside it.
struct ThemedRoot<Content: View>: View {
    @AppStorage(SettingsKey.theme) private var theme: AppTheme = .warren
    /// The Mac's own light or dark mode. Read from the system, not the environment: once the
    /// window has been forced light, its environment no longer says what the Mac is set to.
    @State private var systemScheme = SystemAppearance.current
    @ViewBuilder let content: () -> Content

    var body: some View {
        let palette = theme.palette(systemScheme: systemScheme)
        // Theme's colors are read while views draw, so set the palette before building them,
        // and rebuild the window's views when it changes.
        Theme.current = palette
        return content()
            .id(palette.id)
            // Always explicit: going back to "no preference" doesn't undo a forced light window.
            .preferredColorScheme(palette.colorScheme)
            .onReceive(DistributedNotificationCenter.default().publisher(
                for: Notification.Name("AppleInterfaceThemeChangedNotification"))) { _ in
                // The setting can land a moment after the notification.
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) { systemScheme = SystemAppearance.current }
            }
    }
}

/// Whether macOS itself is in light or dark mode, whatever this app's windows are forced to.
enum SystemAppearance {
    static var current: ColorScheme {
        // Set to "Dark" in the global domain while the Mac is in dark mode (Auto included).
        UserDefaults.standard.persistentDomain(forName: UserDefaults.globalDomain)?["AppleInterfaceStyle"]
            as? String == "Dark" ? .dark : .light
    }
}
