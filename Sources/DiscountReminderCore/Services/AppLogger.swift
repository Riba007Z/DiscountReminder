import Foundation

public enum AppLogger {
    private static let lock = NSLock()
    private static let maxLogBytes: UInt64 = 1_000_000

    public static var logsDirectoryURL: URL {
        let appSupport = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? URL(fileURLWithPath: NSHomeDirectory()).appendingPathComponent("Library/Application Support", isDirectory: true)
        return appSupport
            .appendingPathComponent("DiscountReminder", isDirectory: true)
            .appendingPathComponent("logs", isDirectory: true)
    }

    public static var logFileURL: URL {
        logsDirectoryURL.appendingPathComponent("app.log")
    }

    public static func info(_ message: String) {
        write(level: "INFO", message: message)
    }

    public static func error(_ message: String) {
        write(level: "ERROR", message: message)
    }

    private static func write(level: String, message: String) {
        lock.lock()
        defer { lock.unlock() }

        let fm = FileManager.default
        let dirURL = logsDirectoryURL
        let fileURL = logFileURL

        do {
            try fm.createDirectory(at: dirURL, withIntermediateDirectories: true)

            if fm.fileExists(atPath: fileURL.path),
               let attrs = try? fm.attributesOfItem(atPath: fileURL.path),
               let size = attrs[.size] as? UInt64,
               size > maxLogBytes {
                let prevURL = dirURL.appendingPathComponent("app.prev.log")
                if fm.fileExists(atPath: prevURL.path) {
                    try fm.removeItem(at: prevURL)
                }
                try fm.moveItem(at: fileURL, to: prevURL)
            }

            let formatter = DateFormatter()
            formatter.locale = Locale(identifier: "en_US_POSIX")
            formatter.dateFormat = "yyyy-MM-dd HH:mm:ss"
            let timestamp = formatter.string(from: Date())
            let line = "[\(timestamp)] [\(level)] \(message)\n"

            guard let data = line.data(using: .utf8) else { return }

            if fm.fileExists(atPath: fileURL.path) {
                let handle = try FileHandle(forWritingTo: fileURL)
                defer { _ = try? handle.close() }
                try handle.seekToEnd()
                try handle.write(contentsOf: data)
            } else {
                try data.write(to: fileURL, options: .atomic)
            }
        } catch {
            // Never throw from logger
        }
    }
}
