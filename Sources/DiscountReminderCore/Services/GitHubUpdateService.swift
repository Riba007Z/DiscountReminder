import Foundation

public struct UpdateCheckResult: Sendable {
    public let isUpdateAvailable: Bool
    public let latestTag: String
    public let releaseURL: String
    public let downloadURL: String?
    public let assetFileName: String?

    public init(
        isUpdateAvailable: Bool,
        latestTag: String,
        releaseURL: String,
        downloadURL: String? = nil,
        assetFileName: String? = nil
    ) {
        self.isUpdateAvailable = isUpdateAvailable
        self.latestTag = latestTag
        self.releaseURL = releaseURL
        self.downloadURL = downloadURL
        self.assetFileName = assetFileName
    }
}

public final class GitHubUpdateService: @unchecked Sendable {
    private static let latestReleaseAPI = URL(string: "https://api.github.com/repos/Riba007Z/DiscountReminder/releases/latest")!
    private let session: URLSession

    public init(session: URLSession = .shared) {
        self.session = session
    }

    public func checkForUpdate(currentVersion: String) async -> UpdateCheckResult? {
        var req = URLRequest(url: Self.latestReleaseAPI, timeoutInterval: 8)
        req.setValue("DiscountReminder-macOS", forHTTPHeaderField: "User-Agent")
        req.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")

        do {
            let (data, response) = try await session.data(for: req)
            if let http = response as? HTTPURLResponse, !(200...299).contains(http.statusCode) {
                return nil
            }
            return Self.parseLatestReleaseJSON(data, currentVersion: currentVersion)
        } catch {
            return nil
        }
    }

    public static func parseLatestReleaseJSON(_ data: Data, currentVersion: String) -> UpdateCheckResult? {
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let tag = (root["tag_name"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines),
              let htmlURL = (root["html_url"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines),
              !tag.isEmpty, !htmlURL.isEmpty,
              let latest = parseVersionTuple(tag),
              let current = parseVersionTuple(currentVersion) else {
            return nil
        }

        let isNewer = latest > current
        var downloadURL: String?
        var assetName: String?
        if let assets = root["assets"] as? [[String: Any]] {
            for asset in assets {
                guard let name = asset["name"] as? String,
                      let dl = asset["browser_download_url"] as? String else { continue }
                let lower = name.lowercased()
                if lower.hasSuffix(".dmg") || (lower.contains("macos") && lower.hasSuffix(".zip")) {
                    downloadURL = dl
                    assetName = name
                    break
                }
            }
        }

        return UpdateCheckResult(
            isUpdateAvailable: isNewer,
            latestTag: tag,
            releaseURL: htmlURL,
            downloadURL: downloadURL,
            assetFileName: assetName
        )
    }

    private static func parseVersionTuple(_ raw: String) -> (Int, Int, Int)? {
        var cleaned = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if cleaned.lowercased().hasPrefix("v") { cleaned.removeFirst() }
        if let dash = cleaned.firstIndex(of: "-") {
            cleaned = String(cleaned[..<dash])
        }
        let parts = cleaned.split(separator: ".").compactMap { Int($0) }
        guard parts.count >= 2 else { return nil }
        return (parts[0], parts[1], parts.count >= 3 ? parts[2] : 0)
    }
}
