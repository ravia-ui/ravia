// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "RaviaWebViewApple",
    platforms: [
        .macOS(.v13),
        .iOS(.v16),
    ],
    products: [
        .library(
            name: "RaviaWebViewApple",
            type: .dynamic,
            targets: ["RaviaWebViewApple"]
        ),
    ],
    targets: [
        .target(
            name: "RaviaWebViewApple",
            path: "Sources/RaviaWebViewApple"
        ),
    ]
)
