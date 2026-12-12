// swift-tools-version:6.0
import PackageDescription

let package = Package(
    name: "Warren",
    platforms: [.macOS(.v15)],
    targets: [
        .executableTarget(
            name: "Warren",
            path: "Sources/Warren"
        ),
        .testTarget(
            name: "WarrenTests",
            dependencies: ["Warren"],
            path: "Tests/WarrenTests"
        ),
    ],
    // Swift 5 language mode for now; strict Swift 6 concurrency checking is a later cleanup.
    swiftLanguageModes: [.v5]
)
