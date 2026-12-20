import AppKit
import SwiftUI

/// Which of the map and the list the main area shows.
enum DetailLayout: String, CaseIterable, Identifiable {
    case map, both, list

    var id: String { rawValue }

    var title: String {
        switch self {
        case .map: String(localized: "Map Only")
        case .both: String(localized: "Map and List")
        case .list: String(localized: "List Only")
        }
    }

    var symbol: String {
        switch self {
        case .map: "square.grid.2x2"
        case .both: "rectangle.split.1x2"
        case .list: "list.bullet"
        }
    }
}

struct ContentView: View {
    @Environment(AppModel.self) private var model
    @Environment(UpdateChecker.self) private var updates
    @AppStorage("detailLayout") private var layout: DetailLayout = .both
    @FocusState private var searchFocused: Bool

    var body: some View {
        @Bindable var model = model
        NavigationSplitView {
            SidebarView()
                .navigationSplitViewColumnWidth(min: 220, ideal: Self.sidebarWidth)
        } detail: {
            VStack(spacing: 0) {
                DiskHeaderView()
                    .padding()
                Divider()
                if model.root == nil, model.isOpeningScan {
                    ProgressView("Opening the last scan…")
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if model.root == nil {
                    WelcomeView()
                } else if model.isSearching {
                    // Search results are a list, whatever the layout.
                    ItemListView()
                } else if model.sidebarSelection == .blocked || model.sidebarSelection == .notVisible {
                    BlockedFoldersView()
                } else {
                    switch layout {
                    case .map:
                        TreemapView()
                    case .list:
                        ItemListView()
                    case .both:
                        VSplitView {
                            TreemapView()
                                .frame(minHeight: 260)
                            ItemListView()
                                .frame(minHeight: 180)
                        }
                    }
                }
                SelectionTrayView()
            }
            .background(Theme.background)
            .inspector(isPresented: $model.showsSuggestions) {
                SuggestionsView()
                    .background(Theme.panel)
                    .inspectorColumnWidth(min: 260, ideal: 300, max: 400)
            }
        }
        .navigationTitle(Text(verbatim: AppInfo.name))
        .navigationSubtitle(subtitle)
        .searchable(text: $model.searchQuery, placement: .toolbar, prompt: "Search the whole disk")
        .searchFocused($searchFocused)
        .onChange(of: model.searchFocusRequest) { searchFocused = true }
        .toolbar {
            ToolbarItemGroup(placement: .navigation) {
                ControlGroup {
                    Button("Back", systemImage: "chevron.backward") { model.goBack() }
                        .disabled(!model.canGoBack)
                        .help("Back (⌘[)")
                    Button("Forward", systemImage: "chevron.forward") { model.goForward() }
                        .disabled(!model.canGoForward)
                        .help("Forward (⌘])")
                }
                .controlGroupStyle(.navigation)
                Button("Enclosing Folder", systemImage: "arrow.up") { model.zoomOut() }
                    .disabled(!model.canGoUp)
                    .help("Enclosing folder (⌘↑)")
            }
            ToolbarItem(placement: .primaryAction) {
                Picker("Layout", selection: $layout) {
                    ForEach(DetailLayout.allCases) { option in
                        Label(option.title, systemImage: option.symbol).tag(option)
                    }
                }
                .pickerStyle(.segmented)
                .tint(Theme.controlTint)  // a light tint hides which segment is picked
                .labelStyle(.iconOnly)
                .help("Show the map, the list, or both (⌘1, ⌘2, ⌘3)")
                .disabled(model.root == nil)
            }
            ToolbarItem(placement: .primaryAction) {
                Button("Suggestions", systemImage: "sidebar.right") {
                    model.showsSuggestions.toggle()
                }
                .help(model.showsSuggestions ? "Hide Suggestions (⌥⌘S)" : "Show Suggestions (⌥⌘S)")
            }
            ToolbarItem(placement: .primaryAction) {
                if model.isScanning {
                    Button("Stop", systemImage: "stop.fill") { model.stopScan() }
                        .help("Stop scanning")
                } else {
                    Button(model.root == nil ? "Scan" : "Rescan", systemImage: "arrow.clockwise") {
                        model.startScan()
                    }
                    .help(rescanHelp)
                }
            }
        }
        .toolbarBackground(Theme.toolbar, for: .windowToolbar)
        .toolbarBackgroundVisibility(.visible, for: .windowToolbar)
        .task {
            // Settings › General: show the last saved scan, and scan again if asked to.
            model.openLatestSavedScan()
            updates.checkIfDue()
            if UserDefaults.standard.bool(forKey: SettingsKey.scanOnLaunch), !model.isScanning {
                model.startScan()
            }
        }
        .confirmationDialog("Delete all saved scans?", isPresented: $model.confirmingDeleteScans) {
            Button("Delete Saved Scans", role: .destructive) { model.deleteAllSavedScans() }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("This removes Warren's saved copies of earlier scans. Nothing on your disk is touched.")
        }
        .alert("This file or folder was not found",
               isPresented: Binding(get: { model.missingItemName != nil },
                                    set: { if !$0 { model.missingItemName = nil } })) {
            Button("Rescan") { model.startScan() }
            Button("OK", role: .cancel) {}
        } message: {
            Text("“\(model.missingItemName ?? "")” was moved or deleted since the scan. Rescan your system to see what's there now.")
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            // The user may have just granted Full Disk Access in System Settings.
            model.refreshPermissions()
            // Or emptied the Trash, or cleaned up in another app.
            model.refreshAfterReturning()
        }
    }

    /// Under the title: live progress while scanning, otherwise when the scan ran and what it found.
    private var subtitle: String {
        if model.isScanning {
            return String(localized: "Scanning… \(model.progress.files) files · \(model.progress.bytes.formattedBytes)")
        }
        guard let root = model.root, let scannedAt = model.scannedAt else { return String(localized: "Not scanned yet") }
        let time = Calendar.current.isDateInToday(scannedAt)
            ? scannedAt.formatted(date: .omitted, time: .shortened)
            : scannedAt.formatted(date: .abbreviated, time: .shortened)
        return String(localized: "Scanned \(time) · \(root.size.formattedBytes) in \(root.fileCount) files")
    }

    private var rescanHelp: String {
        guard let scannedAt = model.scannedAt else { return String(localized: "Scan the startup disk (⌘R)") }
        let ago = scannedAt.formatted(.relative(presentation: .named))
        return String(localized: "Scan again: last scan was \(ago) (⌘R)")
    }
}

struct WelcomeView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        VStack(spacing: 20) {
            Spacer()
            Image(nsImage: NSApplication.shared.applicationIconImage)
                .resizable()
                .frame(width: 128, height: 128)
                .accessibilityHidden(true)
            Text("See what's using your disk")
                .font(.title.weight(.semibold))
                .foregroundStyle(Theme.text)
            Text("Warren scans the whole startup disk, groups what it finds, and tells you what's safe to remove.")
                .multilineTextAlignment(.center)
                .foregroundStyle(Theme.secondaryText)
                .frame(maxWidth: 420)
            if !model.hasFullDiskAccess {
                PermissionsView()
                    .frame(maxWidth: 480)
            }
            Button("Scan Disk") { model.startScan() }
                .accentButton()
                .controlSize(.large)
                .disabled(model.isScanning)
            Spacer()
        }
        .padding()
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

struct PermissionsView: View {
    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Label("Full Disk Access is off", systemImage: "lock.shield")
                .font(.headline)
                .foregroundStyle(Theme.yellow)
            Text("Without it, macOS hides Application Support, Mail, Messages, Photos and other protected folders, so the scan will miss some space. Warren only reads sizes; it never uploads anything.")
                .font(.callout)
                .foregroundStyle(Theme.secondaryText)
                .fixedSize(horizontal: false, vertical: true)
            Button("Open Privacy Settings") { Permissions.openFullDiskAccessSettings() }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .card()
    }
}

extension ContentView {
    /// Wide enough for the longest sidebar label in the app's language, so Russian or German
    /// labels aren't cut off; English keeps the usual 250 points.
    static let sidebarWidth: CGFloat = {
        let titles = [SidebarItem.all, .largeFiles, .oldFiles, .worktrees].map(\.title)
            + CleanupGroup.allCases.map(\.title)
        let font = NSFont.systemFont(ofSize: NSFont.systemFontSize)
        let widest = titles.map { ($0 as NSString).size(withAttributes: [.font: font]).width }.max() ?? 0
        // Icon, size column and padding around the label.
        return min(330, max(250, ceil(widest) + 150))
    }()
}

