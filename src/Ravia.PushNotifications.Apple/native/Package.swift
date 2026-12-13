// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "RaviaPushNotificationsApple",
    platforms: [
        .macOS(.v13),
        .iOS(.v16),
    ],
    products: [
        .library(
            name: "RaviaPushNotificationsApple",
            type: .dynamic,
            targets: ["RaviaPushNotificationsApple"]
        ),
    ],
    targets: [
        .target(
            name: "RaviaPushNotificationsApple",
            path: "Sources/RaviaPushNotificationsApple"
        ),
    ]
)
