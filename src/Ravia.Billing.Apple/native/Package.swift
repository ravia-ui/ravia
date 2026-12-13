// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "RaviaBillingApple",
    platforms: [
        .macOS(.v13),
        .iOS(.v16),
    ],
    products: [
        .library(
            name: "RaviaBillingApple",
            type: .dynamic,
            targets: ["RaviaBillingApple"]
        ),
    ],
    targets: [
        .target(
            name: "RaviaBillingApple",
            path: "Sources/RaviaBillingApple"
        ),
    ]
)
