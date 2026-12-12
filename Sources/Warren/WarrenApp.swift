import AppKit
import SwiftUI

@main
struct WarrenApp: App {
    @State private var model = AppModel()

    init() {
        // Needed when run with `swift run` (no .app bundle) so the window and Dock icon appear.
        NSApplication.shared.setActivationPolicy(.regular)
        NSApplication.shared.activate(ignoringOtherApps: true)
    }

    var body: some Scene {
        WindowGroup("Warren") {
            ContentView()
                .environment(model)
                .frame(minWidth: 1000, minHeight: 680)
                .preferredColorScheme(.dark)
                .tint(Theme.accent)
        }
        .commands {
            CommandGroup(after: .newItem) {
                Button("Scan Disk") { model.startScan() }
                    .keyboardShortcut("r")
                    .disabled(model.isScanning)
            }
        }
    }
}
