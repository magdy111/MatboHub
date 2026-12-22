// swift-tools-version:5.9
import PackageDescription

// Video Assets for the Mac.
// One executable target, no dependencies: everything here is SwiftUI, AppKit,
// QuickLook and AVFoundation, which ship with the system.
let package = Package(
    name: "VideoAssets",
    platforms: [ .macOS(.v13) ],
    targets: [
        .executableTarget(
            name: "VideoAssets",
            path: "Sources/VideoAssets"
        )
    ]
)
