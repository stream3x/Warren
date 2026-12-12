import AppKit
import Foundation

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
    static func script(for command: String) -> String {
        """
        #!/bin/zsh
        # Written by Warren to run one cleanup command. It deletes itself when done.
        rm -f -- "$0"
        clear
        print -P '%B$ \(escapedForPrint(command))%b'
        echo
        \(command)
        code=$?
        echo
        if [ $code -eq 0 ]; then
          echo \(quoted(String(localized: "Done. Rescan in Warren to see the space you got back.")))
        else
          echo \(statusLine)
        fi
        echo \(quoted(String(localized: "You can close this window.")))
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
    static func run(_ command: String) throws {
        guard let terminal = NSWorkspace.shared.urlForApplication(withBundleIdentifier: terminalBundleID) else {
            throw Failure.terminalNotFound
        }
        let url = FileManager.default.temporaryDirectory
            .appendingPathComponent("Warren-\(UUID().uuidString).command")
        try script(for: command).write(to: url, atomically: true, encoding: .utf8)
        try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: url.path)
        NSWorkspace.shared.open([url], withApplicationAt: terminal,
                                configuration: NSWorkspace.OpenConfiguration())
    }

    /// For showing the command inside single quotes with `print -P`: % is a prompt escape there,
    /// so double it, and close-escape-reopen any single quote.
    private static func escapedForPrint(_ command: String) -> String {
        command.replacingOccurrences(of: "%", with: "%%")
            .replacingOccurrences(of: "'", with: "'\\''")
    }
}
