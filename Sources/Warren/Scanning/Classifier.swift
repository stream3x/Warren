import Foundation

/// Decides which group and safety label a folder gets.
/// Rules are plain data so new tools can be added without touching the scanner.
/// A rule is checked when the scanner reaches that exact folder; everything below inherits it
/// unless a deeper rule matches (for example Library/Caches/Homebrew inside Library/Caches).
struct Classifier: Sendable {
    let currentUser: String

    init(currentUser: String = NSUserName()) {
        self.currentUser = currentUser
    }

    /// Paths relative to the current user's home folder.
    static let homeRules: [String: (CleanupGroup, Safety)] = [
        ".Trash": (.trash, .safe),
        "Downloads": (.downloads, .review),
        "Movies": (.media, .review),
        "Music": (.media, .review),
        "Pictures": (.media, .review),

        "Library/Caches": (.appCaches, .safe),
        "Library/Caches/org.swift.swiftpm": (.developerCaches, .safe),
        "Library/Caches/Homebrew": (.developerCaches, .safe),
        "Library/Caches/CocoaPods": (.developerCaches, .safe),
        "Library/Caches/ms-playwright": (.developerCaches, .safe),
        "Library/Caches/pip": (.developerCaches, .safe),
        "Library/Caches/Yarn": (.developerCaches, .safe),
        "Library/pnpm/store": (.developerCaches, .safe),
        ".gradle/caches": (.developerCaches, .safe),
        ".gradle/wrapper/dists": (.developerCaches, .safe),
        ".npm/_cacache": (.developerCaches, .safe),
        ".npm/_npx": (.developerCaches, .safe),
        ".konan": (.developerCaches, .safe),
        ".cocoapods": (.developerCaches, .safe),
        ".cargo/registry": (.developerCaches, .safe),
        ".cache": (.developerCaches, .safe),
        "go/pkg/mod": (.developerCaches, .safe),

        "Library/Developer/Xcode/DerivedData": (.xcode, .safe),
        "Library/Developer/Xcode/iOS DeviceSupport": (.xcode, .safe),
        "Library/Developer/Xcode/Archives": (.xcode, .review),
        "Library/Developer/CoreSimulator": (.xcode, .managed),

        "Library/Containers/com.docker.docker": (.docker, .managed),
        ".orbstack": (.docker, .managed),
        "Library/Containers/com.utmapp.UTM": (.docker, .managed),
        "Parallels": (.docker, .managed),

        "Library/Application Support": (.appData, .review),
        "Library/Application Support/Steam/steamapps": (.appData, .managed),
        "Library/Containers": (.appData, .review),
        "Library/Group Containers": (.appData, .review),
    ]

    /// Absolute paths (as the user sees them) outside home folders.
    static let rootRules: [String: (CleanupGroup, Safety)] = [
        "/Applications": (.applications, .review),
        "/Library": (.system, .managed),
        "/Library/Developer/CoreSimulator": (.xcode, .managed),
        "/private": (.system, .managed),
        "/usr": (.system, .managed),
        "/System": (.system, .managed),
        "/.Spotlight-V100": (.system, .managed),
        "/.fseventsd": (.system, .managed),
        "/.DocumentRevisions-V100": (.system, .managed),
        "/Users/Shared": (.other, .review),
    ]

    /// Build-output folder names and the project files that must sit next to them.
    /// An empty list means the name alone is enough: those are caches, remade wherever they are.
    static let buildDirectories: [String: [String]] = [
        "node_modules": ["package.json"],
        ".next": ["package.json"],
        ".nuxt": ["package.json"],
        ".angular": ["angular.json"],
        ".turbo": ["package.json"],
        "dist": ["package.json"],
        "build": ["build.gradle", "build.gradle.kts", "package.json", "CMakeLists.txt"],
        ".gradle": ["build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts"],
        "Pods": ["Podfile"],
        "DerivedData": [],
        ".build": ["Package.swift"],
        "target": ["Cargo.toml", "pom.xml"],
        "__pycache__": [],
        ".venv": ["pyproject.toml", "requirements.txt", "setup.py"],
    ]

    func classify(path: String, name: String, isDirectory: Bool,
                  siblings: Set<String>, inherited: Classification) -> Classification {
        guard isDirectory else { return inherited }

        let components = path.split(separator: "/").map(String.init)

        if components.count >= 2, components[0] == "Users", components[1] != "Shared" {
            let user = components[1]
            if user != currentUser {
                // Other accounts: sized only, never cleaned from here.
                return components.count == 2
                    ? Classification(group: .otherUsers, safety: .review, isRuleMatch: true)
                    : inherited
            }
            let relative = components.dropFirst(2).joined(separator: "/")
            if let rule = Self.homeRules[relative] {
                return Classification(group: rule.0, safety: rule.1, isRuleMatch: true)
            }
        } else if let rule = Self.rootRules[path] {
            return Classification(group: rule.0, safety: rule.1, isRuleMatch: true)
        }

        // Project build output, only inside ordinary folders (not inside caches or app data).
        if inherited.group == .other || inherited.group == .downloads,
           let markers = Self.buildDirectories[name],
           markers.isEmpty || markers.contains(where: { siblings.contains($0) })
               && !Self.isInsideInstalledTool(path) {
            return Classification(group: .buildOutput, safety: .safe, isRuleMatch: true)
        }

        return Classification(group: inherited.group, safety: inherited.safety, isRuleMatch: false)
    }

    /// Whether a folder is part of a tool or app that was installed, not a project you can build
    /// again. npm, editor extensions and desktop apps come with their own package.json, node_modules
    /// and dist: without those the tool stops working, and no build brings them back.
    static func isInsideInstalledTool(_ path: String) -> Bool {
        let folders = path.split(separator: "/").dropLast()

        // Packages inside node_modules were installed. A project's own node_modules is already
        // labelled by the time the scanner goes inside it, so only tools' packages get here.
        if folders.contains("node_modules") { return true }
        if zip(folders, folders.dropFirst()).contains(where: { $0.hasSuffix(".app") && $1 == "Contents" }) {
            return true
        }
        // Homebrew and MacPorts.
        if folders.first == "opt" { return true }

        // Tools keep themselves in hidden folders in your home (.nvm, .vscode, .bun), and pnpm in Library.
        guard folders.count > 2, folders[0] == "Users" else { return false }
        return folders[2].hasPrefix(".") || folders.dropFirst(2).starts(with: ["Library", "pnpm"])
    }
}
