// swift-tools-version: 5.10
import PackageDescription

let package = Package(
    name: "DiscountReminder",
    platforms: [
        .macOS(.v14)
    ],
    products: [
        .executable(name: "DiscountReminder", targets: ["DiscountReminderApp"]),
        .library(name: "DiscountReminderCore", targets: ["DiscountReminderCore"])
    ],
    targets: [
        .target(
            name: "DiscountReminderCore",
            path: "Sources/DiscountReminderCore",
            linkerSettings: [
                .linkedLibrary("sqlite3")
            ]
        ),
        .executableTarget(
            name: "DiscountReminderApp",
            dependencies: ["DiscountReminderCore"],
            path: "Sources/DiscountReminderApp",
            resources: [
                .copy("Resources/Themes")
            ]
        ),
        .testTarget(
            name: "DiscountReminderCoreTests",
            dependencies: ["DiscountReminderCore"],
            path: "Tests/DiscountReminderCoreTests"
        )
    ]
)
