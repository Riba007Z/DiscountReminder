import AppKit
import DiscountReminderCore
import Foundation

public enum MacAutoUpdaterError: LocalizedError {
    case notBundledApp
    case extractionFailed(String)
    case appBundleNotFound

    public var errorDescription: String? {
        switch self {
        case .notBundledApp:
            return "Auto-update requires running the packaged WishPal.app bundle."
        case .extractionFailed(let msg):
            return "Could not extract update archive: \(msg)"
        case .appBundleNotFound:
            return "WishPal.app was not found inside the downloaded update."
        }
    }
}

public enum MacAutoUpdater {
    public static var isRunningFromAppBundle: Bool {
        Bundle.main.bundleURL.pathExtension == "app"
    }

    /// Extracts a downloaded `.zip` or `.dmg`, replaces the currently running `.app` bundle
    /// (migrating `DiscountReminder.app` to `WishPal.app`) after this process exits, and relaunches.
    public static func installArchiveAndRelaunch(archiveURL: URL) throws {
        guard isRunningFromAppBundle else {
            throw MacAutoUpdaterError.notBundledApp
        }

        let currentAppURL = Bundle.main.bundleURL
        let currentPath = currentAppURL.path
        if currentPath.hasPrefix("/Volumes/") || currentPath.contains("/AppTranslocation/") {
            throw MacAutoUpdaterError.extractionFailed("Please move WishPal.app to /Applications first before auto-updating.")
        }
        let parentDir = currentAppURL.deletingLastPathComponent()
        guard FileManager.default.isWritableFile(atPath: parentDir.path) else {
            throw MacAutoUpdaterError.extractionFailed("Cannot write to \(parentDir.path). Move WishPal.app to /Applications or your ~/Applications folder.")
        }

        let targetAppURL: URL
        if currentAppURL.lastPathComponent == "DiscountReminder.app" {
            targetAppURL = parentDir.appendingPathComponent("WishPal.app", isDirectory: true)
        } else {
            targetAppURL = currentAppURL
        }

        let fm = FileManager.default
        let extractDir = fm.temporaryDirectory
            .appendingPathComponent("WishPalExtract-\(UUID().uuidString)", isDirectory: true)
        try fm.createDirectory(at: extractDir, withIntermediateDirectories: true)

        let ext = archiveURL.pathExtension.lowercased()
        let sourceAppURL: URL

        if ext == "zip" {
            let status = runProcess("/usr/bin/ditto", ["-xk", archiveURL.path, extractDir.path])
            guard status == 0 else {
                throw MacAutoUpdaterError.extractionFailed("ditto exited with code \(status)")
            }
            guard let found = findAppBundle(in: extractDir) else {
                throw MacAutoUpdaterError.appBundleNotFound
            }
            sourceAppURL = found
        } else if ext == "dmg" {
            let mountDir = extractDir.appendingPathComponent("mnt", isDirectory: true)
            try fm.createDirectory(at: mountDir, withIntermediateDirectories: true)
            let attachStatus = runProcess("/usr/bin/hdiutil", ["attach", archiveURL.path, "-mountpoint", mountDir.path, "-nobrowse", "-quiet"])
            guard attachStatus == 0 else {
                throw MacAutoUpdaterError.extractionFailed("hdiutil attach failed (\(attachStatus))")
            }
            defer {
                _ = runProcess("/usr/bin/hdiutil", ["detach", mountDir.path, "-quiet"])
            }
            guard let found = findAppBundle(in: mountDir) else {
                throw MacAutoUpdaterError.appBundleNotFound
            }
            let copied = extractDir.appendingPathComponent("WishPal.app", isDirectory: true)
            let copyStatus = runProcess("/usr/bin/ditto", [found.path, copied.path])
            guard copyStatus == 0 else {
                throw MacAutoUpdaterError.extractionFailed("ditto copy from dmg failed (\(copyStatus))")
            }
            sourceAppURL = copied
        } else {
            throw MacAutoUpdaterError.extractionFailed("Unsupported update format: .\(ext)")
        }

        // Write a tiny detached shell script to wait for exit, swap/migrate the .app, and relaunch.
        let pid = ProcessInfo.processInfo.processIdentifier
        let scriptURL = fm.temporaryDirectory.appendingPathComponent("wishpal-update-\(pid).sh")
        let escapedSource = shellQuote(sourceAppURL.path)
        let escapedCurrent = shellQuote(currentAppURL.path)
        let escapedTarget = shellQuote(targetAppURL.path)
        let escapedBackup = shellQuote(targetAppURL.path + ".bak")
        let escapedTemp = shellQuote(extractDir.path)
        let escapedArchive = shellQuote(archiveURL.deletingLastPathComponent().path)

        let script = """
        #!/usr/bin/env bash
        set -e
        while kill -0 \(pid) 2>/dev/null; do
            sleep 0.2
        done
        rm -rf \(escapedBackup)
        if [ -d \(escapedTarget) ]; then
            mv \(escapedTarget) \(escapedBackup)
        fi
        ditto \(escapedSource) \(escapedTarget)
        if [ \(escapedCurrent) != \(escapedTarget) ] && [ -d \(escapedCurrent) ]; then
            rm -rf \(escapedCurrent)
        fi
        rm -rf \(escapedBackup) \(escapedTemp) \(escapedArchive)
        /usr/bin/xattr -dr com.apple.quarantine \(escapedTarget) 2>/dev/null || true
        /usr/bin/open \(escapedTarget)
        rm -f "$0"
        """
        try script.write(to: scriptURL, atomically: true, encoding: .utf8)
        _ = runProcess("/bin/chmod", ["+x", scriptURL.path])

        AppLogger.info("Launching auto-updater script: \(currentAppURL.path) -> \(targetAppURL.path)")
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/bin/bash")
        proc.arguments = [scriptURL.path]
        try proc.run()

        DispatchQueue.main.asyncAfter(deadline: .now() + 0.15) {
            NSApp.terminate(nil)
        }
    }

    private static func findAppBundle(in directory: URL) -> URL? {
        let fm = FileManager.default
        if let items = try? fm.contentsOfDirectory(at: directory, includingPropertiesForKeys: nil) {
            if let wishPal = items.first(where: { $0.lastPathComponent == "WishPal.app" }) {
                return wishPal
            }
            if let legacy = items.first(where: { $0.lastPathComponent == "DiscountReminder.app" }) {
                return legacy
            }
            if let anyApp = items.first(where: { $0.pathExtension == "app" }) {
                return anyApp
            }
            for item in items where item.hasDirectoryPath {
                if let nested = findAppBundle(in: item) {
                    return nested
                }
            }
        }
        return nil
    }

    private static func runProcess(_ executable: String, _ arguments: [String]) -> Int32 {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: executable)
        proc.arguments = arguments
        do {
            try proc.run()
            proc.waitUntilExit()
            return proc.terminationStatus
        } catch {
            return -1
        }
    }

    private static func shellQuote(_ path: String) -> String {
        "'" + path.replacingOccurrences(of: "'", with: "'\\''") + "'"
    }
}
