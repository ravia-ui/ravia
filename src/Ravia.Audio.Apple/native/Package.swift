// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "RaviaAudioApple",
    platforms: [
        .macOS(.v13),
        .iOS(.v16),
    ],
    products: [
        .library(
            name: "RaviaAudioApple",
            type: .dynamic,
            targets: ["RaviaAudioApple"]
        ),
    ],
    targets: [
        .target(
            name: "RaviaAudioApple",
            path: "Sources/RaviaAudioApple"
        ),
    ]
)
