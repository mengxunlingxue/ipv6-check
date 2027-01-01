// swift-tools-version: 5.9
import PackageDescription
let package = Package(name: "IPv6Check", platforms: [.macOS(.v13)], targets: [
    .executableTarget(name: "IPv6Check"),
    .testTarget(name: "IPv6CheckTests", dependencies: ["IPv6Check"])
])
