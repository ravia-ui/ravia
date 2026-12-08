// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "PluginIdentApple",
    platforms: [
        .macOS(.v13),
        .iOS(.v16),
    ],
    products: [
        .library(
            name: "PluginIdentApple",
            type: .dynamic,
            targets: ["PluginIdentApple"]
        ),
    ],
    targets: [
        .target(
            name: "PluginIdentApple",
            path: "Sources/PluginIdentApple"
        ),
    ]
)
