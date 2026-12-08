// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "RaviaCameraApple",
    platforms: [
        .macOS(.v13),
        .iOS(.v16),
    ],
    products: [
        .library(
            name: "RaviaCameraApple",
            type: .dynamic,
            targets: ["RaviaCameraApple"]
        ),
    ],
    targets: [
        .target(
            name: "RaviaCameraApple",
            path: "Sources/RaviaCameraApple"
        ),
    ]
)
