// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "Teleport",
    platforms: [.macOS(.v13)],
    products: [
        .executable(name: "Teleport", targets: ["Teleport"])
    ],
    targets: [
        .executableTarget(
            name: "Teleport",
            path: "Sources/Teleport"
        )
    ]
)
