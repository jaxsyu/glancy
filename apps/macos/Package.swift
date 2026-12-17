// swift-tools-version: 5.8
import PackageDescription

let package = Package(
    name: "Glancy",
    platforms: [.macOS(.v13)],
    dependencies: [
        .package(url: "https://github.com/swiftlang/swift-markdown.git", exact: "0.3.0")
    ],
    targets: [
        .target(name: "ReaderCore", dependencies: [
            .product(name: "Markdown", package: "swift-markdown")
        ]),
        .executableTarget(name: "Glancy", dependencies: ["ReaderCore"]),
        .executableTarget(name: "Checks", dependencies: ["ReaderCore"], path: "Tests/Checks")
    ]
)
