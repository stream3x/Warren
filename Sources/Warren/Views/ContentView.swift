import AppKit
import SwiftUI

struct ContentView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var model = model
        NavigationSplitView {
            SidebarView()
                .navigationSplitViewColumnWidth(min: 220, ideal: 250)
        } detail: {
            VStack(spacing: 0) {
                DiskHeaderView()
                    .padding()
                Divider()
                if model.root == nil {
                    WelcomeView()
                } else if model.sidebarSelection == .blocked || model.sidebarSelection == .notVisible {
                    BlockedFoldersView()
                } else {
                    VSplitView {
                        TreemapView()
                            .frame(minHeight: 260)
                        ItemListView()
                            .frame(minHeight: 180)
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
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                Button("Suggestions", systemImage: "sidebar.right") {
                    model.showsSuggestions.toggle()
                }
                .help(model.showsSuggestions ? "Hide Suggestions" : "Show Suggestions")
            }
            ToolbarItem(placement: .primaryAction) {
                if model.isScanning {
                    Button("Stop", systemImage: "stop.fill") { model.stopScan() }
                } else {
                    Button(model.root == nil ? "Scan" : "Rescan", systemImage: "arrow.clockwise") {
                        model.startScan()
                    }
                }
            }
        }
        .toolbarBackground(Theme.navy, for: .windowToolbar)
        .toolbarBackgroundVisibility(.visible, for: .windowToolbar)
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            // The user may have just granted Full Disk Access in System Settings.
            model.refreshPermissions()
        }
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
                .buttonStyle(.borderedProminent)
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
