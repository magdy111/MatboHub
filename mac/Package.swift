// swift-tools-version:5.7
import PackageDescription

let package = Package(
    name: "MatboHub",
    platforms: [ .macOS(.v13) ],
    targets: [
        .executableTarget(name: "MatboHub", path: "Sources/MatboHub")
    ]
)
