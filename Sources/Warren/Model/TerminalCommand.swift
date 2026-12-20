import AppKit
import Foundation
import notify

/// Runs a cleanup command in a new Terminal window.
///
/// The command goes into a small `.command` script that Terminal opens and runs. This needs no
/// Automation permission (unlike scripting Terminal with Apple Events), and the person sees the
/// command and its output, and answers any prompt it asks (`docker system prune` asks y/N).
enum TerminalCommand {
    enum Failure: LocalizedError {
        case terminalNotFound

        var errorDescription: String? {
            switch self {
            case .terminalNotFound: String(localized: "Terminal couldn't be found on this Mac.")
            }
        }
    }

    static let terminalBundleID = "com.apple.Terminal"

    /// The script Terminal runs: show the command, run it, report how it ended, then delete itself.
    /// With `notification`, the script posts it on exit, however the command ended.
    static func script(for command: String, notification: String? = nil) -> String {
        """
        #!/bin/zsh
        # Written by Warren to run one cleanup command. It deletes itself when done.
        rm -f -- "$0"
        \(notification.map(exitTrap) ?? "")
        clear
        print -P '%B$ \(escapedForPrint(command))%b'
        echo
        \(command)
        code=$?
        echo
        if [ $code -eq 0 ]; then
          echo \(quoted(String(localized: "Done. Warren is updating to show the space you got back.")))
        else
          echo \(statusLine)
        fi
        echo \(quoted(String(localized: "You can close this window.")))
        """
    }

    /// Closing the window or pressing Control-C also ends the script, so turn those into an exit.
    private static func exitTrap(_ notification: String) -> String {
        """
        trap \(quoted("/usr/bin/notifyutil -p " + notification)) EXIT
        trap 'exit 130' INT HUP TERM
        """
    }

    /// "The command ended with status N." with N filled in by the shell from $code.
    private static var statusLine: String {
        let marker = "\u{1}"
        let text = String(localized: "The command ended with status \(marker).")
        return text.components(separatedBy: marker).map(quoted).joined(separator: "\"$code\"")
    }

    /// Single-quotes text for the shell, so a translation can't run anything.
    static func quoted(_ text: String) -> String {
        "'" + text.replacingOccurrences(of: "'", with: "'\\''") + "'"
    }

    /// Writes the script to a temporary file and opens it in Terminal.
    /// `onFinish` runs on the main queue once the script ends.
    static func run(_ command: String, onFinish: @escaping @MainActor () -> Void = {}) throws {
        guard let terminal = NSWorkspace.shared.urlForApplication(withBundleIdentifier: terminalBundleID) else {
            throw Failure.terminalNotFound
        }
        let id = UUID().uuidString
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("Warren-\(id).command")
        let notification = "pro.dutydesk.warren.command-finished.\(id)"
        try script(for: command, notification: notification).write(to: url, atomically: true, encoding: .utf8)
        try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: url.path)
        observeOnce(notification, onFinish)
        NSWorkspace.shared.open([url], withApplicationAt: terminal,
                                configuration: NSWorkspace.OpenConfiguration())
    }

    /// Calls `action` the first time a Darwin notification is posted.
    static func observeOnce(_ notification: String, _ action: @escaping @MainActor () -> Void) {
        var token: Int32 = 0
        notify_register_dispatch(notification, &token, .main) { token in
            notify_cancel(token)
            MainActor.assumeIsolated { action() }
        }
    }

    /// For showing the command inside single quotes with `print -P`: % is a prompt escape there,
    /// so double it, and close-escape-reopen any single quote.
    private static func escapedForPrint(_ command: String) -> String {
        command.replacingOccurrences(of: "%", with: "%%")
            .replacingOccurrences(of: "'", with: "'\\''")
    }
}
