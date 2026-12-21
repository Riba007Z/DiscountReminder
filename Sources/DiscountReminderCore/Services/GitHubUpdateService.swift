import Foundation

public struct UpdateCheckResult: Sendable {
    public let isUpdateAvailable: Bool
    public let latestTag: String
    public let releaseURL: String
    public let downloadURL: String?
    public let assetFileName: String?
    /// Timestamp of the selected downloadable asset (`asset.updated_at`), falling back to `release.published_at`.
    public let publishedAt: Date?
    /// Optional CI build number extracted from release notes (`build:<N>`) or tag suffix.
    public let buildNumber: Int?
    /// Optional semantic version extracted from `tag_name` or release `name` (`vX.Y.Z`).
    public let releaseVersion: String?

    public init(
        isUpdateAvailable: Bool,
        latestTag: String,
        releaseURL: String,
        downloadURL: String? = nil,
        assetFileName: String? = nil,
        publishedAt: Date? = nil,
        buildNumber: Int? = nil,
        releaseVersion: String? = nil
    ) {
        self.isUpdateAvailable = isUpdateAvailable
        self.latestTag = latestTag
        self.releaseURL = releaseURL
        self.downloadURL = downloadURL
        self.assetFileName = assetFileName
        self.publishedAt = publishedAt
        self.buildNumber = buildNumber
        self.releaseVersion = releaseVersion
    }

    public var displayLabel: String {
        if let ver = releaseVersion, !ver.isEmpty {
            if let build = buildNumber {
                return "v\(ver) (build \(build))"
            }
            return "v\(ver)"
        }
        if let build = buildNumber {
            return "\(latestTag) (build \(build))"
        }
        return latestTag
    }
}

public final class GitHubUpdateService: @unchecked Sendable {
    private static let defaultReleaseAPIs: [URL] = [
        URL(string: "https://api.github.com/repos/po6431/DiscountReminder/releases/latest")!,
        URL(string: "https://api.github.com/repos/Riba007Z/WishPal/releases/latest")!
    ]

    private let session: URLSession
    private let releaseAPIs: [URL]

    public init(session: URLSession = .shared, releaseAPIs: [URL]? = nil) {
        self.session = session
        self.releaseAPIs = releaseAPIs ?? Self.defaultReleaseAPIs
    }

    public func checkForUpdate(currentVersion: String) async -> UpdateCheckResult? {
        for apiURL in releaseAPIs {
            var req = URLRequest(url: apiURL, timeoutInterval: 8)
            req.cachePolicy = .reloadIgnoringLocalCacheData
            req.setValue("WishPal-macOS", forHTTPHeaderField: "User-Agent")
            req.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")

            do {
                let (data, response) = try await session.data(for: req)
                if let http = response as? HTTPURLResponse, !(200...299).contains(http.statusCode) {
                    continue
                }
                if let parsed = Self.parseLatestReleaseJSON(data, currentVersion: currentVersion) {
                    return parsed
                }
            } catch {
                continue
            }
        }
        return nil
    }

    /// Checks whether a newer commit exists on the fork's `apple` branch.
    public func checkLatestBranchCommit(
        repo: String = "po6431/DiscountReminder",
        branch: String = "apple"
    ) async -> (sha: String, message: String, htmlURL: String)? {
        guard let url = URL(string: "https://api.github.com/repos/\(repo)/commits/\(branch)") else {
            return nil
        }
        var req = URLRequest(url: url, timeoutInterval: 8)
        req.cachePolicy = .reloadIgnoringLocalCacheData
        req.setValue("WishPal-macOS", forHTTPHeaderField: "User-Agent")
        req.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")

        do {
            let (data, response) = try await session.data(for: req)
            if let http = response as? HTTPURLResponse, !(200...299).contains(http.statusCode) {
                return nil
            }
            guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
                  let sha = root["sha"] as? String,
                  let htmlURL = root["html_url"] as? String else {
                return nil
            }
            let commitDict = root["commit"] as? [String: Any]
            let fullMsg = (commitDict?["message"] as? String) ?? ""
            let firstLine = fullMsg.split(separator: "\n", maxSplits: 1).first.map(String.init) ?? ""
            return (sha: sha, message: firstLine, htmlURL: htmlURL)
        } catch {
            return nil
        }
    }

    /// Downloads a release asset (.zip or .dmg) to a temporary file URL with progress callbacks (0.0...1.0).
    public func downloadAsset(
        from urlString: String,
        suggestedFileName: String?,
        onProgress: @escaping @Sendable (Double) -> Void
    ) async throws -> URL {
        guard let url = URL(string: urlString) else {
            throw NSError(domain: "GitHubUpdateService", code: 1, userInfo: [NSLocalizedDescriptionKey: "Invalid download URL."])
        }

        var req = URLRequest(url: url, timeoutInterval: 180)
        req.cachePolicy = .reloadIgnoringLocalCacheData
        req.setValue("WishPal-macOS", forHTTPHeaderField: "User-Agent")

        let (bytes, response) = try await session.bytes(for: req)
        if let http = response as? HTTPURLResponse, !(200...299).contains(http.statusCode) {
            throw NSError(
                domain: "GitHubUpdateService",
                code: http.statusCode,
                userInfo: [NSLocalizedDescriptionKey: "Download failed with HTTP \(http.statusCode)."]
            )
        }

        let expectedLength = response.expectedContentLength
        let fileName = (suggestedFileName?.isEmpty == false) ? suggestedFileName! : url.lastPathComponent
        let destDir = FileManager.default.temporaryDirectory
            .appendingPathComponent("WishPalUpdate-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: destDir, withIntermediateDirectories: true)
        let destURL = destDir.appendingPathComponent(fileName.isEmpty ? "WishPal-macOS.zip" : fileName)

        FileManager.default.createFile(atPath: destURL.path, contents: nil)
        let handle = try FileHandle(forWritingTo: destURL)
        defer { try? handle.close() }

        var buffer = Data()
        buffer.reserveCapacity(65536)
        var received: Int64 = 0
        var lastReported: Double = -1

        for try await byte in bytes {
            buffer.append(byte)
            received += 1
            if buffer.count >= 65536 {
                try handle.write(contentsOf: buffer)
                buffer.removeAll(keepingCapacity: true)
                if expectedLength > 0 {
                    let progress = min(1.0, Double(received) / Double(expectedLength))
                    if progress - lastReported >= 0.02 {
                        lastReported = progress
                        onProgress(progress)
                    }
                }
            }
        }
        if !buffer.isEmpty {
            try handle.write(contentsOf: buffer)
        }
        onProgress(1.0)
        return destURL
    }

    public static func parseLatestReleaseJSON(_ data: Data, currentVersion: String) -> UpdateCheckResult? {
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let tag = (root["tag_name"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines),
              let htmlURL = (root["html_url"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines),
              !tag.isEmpty, !htmlURL.isEmpty else {
            return nil
        }

        let releaseName = (root["name"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let releaseBody = (root["body"] as? String) ?? ""

        let extractedVersion = extractVersionString(from: tag) ?? extractVersionString(from: releaseName)
        var isNewer = false
        if let latest = extractedVersion.flatMap(parseVersionTuple),
           let current = parseVersionTuple(currentVersion) {
            isNewer = latest > current
        }

        let buildNumber = extractBuildNumber(from: releaseBody)

        var downloadURL: String?
        var assetName: String?
        var assetUpdatedAt: Date?

        if let assets = root["assets"] as? [[String: Any]] {
            // Prefer .zip for fastest extraction & replacement, fallback to .dmg
            var dmgFallback: (name: String, dl: String, updated: Date?)?
            for asset in assets {
                guard let name = asset["name"] as? String,
                      let dl = asset["browser_download_url"] as? String else { continue }
                let updated = (asset["updated_at"] as? String).flatMap(DateFormatting.date(fromISO8601:))
                let lower = name.lowercased()
                if lower.contains("macos") && lower.hasSuffix(".zip") {
                    downloadURL = dl
                    assetName = name
                    assetUpdatedAt = updated
                    break
                } else if lower.hasSuffix(".dmg") && dmgFallback == nil {
                    dmgFallback = (name, dl, updated)
                }
            }
            if downloadURL == nil, let fallback = dmgFallback {
                downloadURL = fallback.dl
                assetName = fallback.name
                assetUpdatedAt = fallback.updated
            }
        }

        // CRITICAL: For rolling releases (like `macos-latest`), `release.published_at` stays frozen
        // at initial tag creation; `asset.updated_at` accurately reflects the latest uploaded build.
        let releasePublishedAt = (root["published_at"] as? String).flatMap(DateFormatting.date(fromISO8601:))
        let effectiveDate = assetUpdatedAt ?? releasePublishedAt

        return UpdateCheckResult(
            isUpdateAvailable: isNewer,
            latestTag: tag,
            releaseURL: htmlURL,
            downloadURL: downloadURL,
            assetFileName: assetName,
            publishedAt: effectiveDate,
            buildNumber: buildNumber,
            releaseVersion: extractedVersion
        )
    }

    private static func extractVersionString(from raw: String) -> String? {
        guard let regex = try? NSRegularExpression(pattern: "v?(\\d+\\.\\d+(?:\\.\\d+){0,2})"),
              let match = regex.firstMatch(in: raw, range: NSRange(raw.startIndex..., in: raw)),
              let range = Range(match.range(at: 1), in: raw) else {
            return nil
        }
        return String(raw[range])
    }

    private static func extractBuildNumber(from body: String) -> Int? {
        guard let regex = try? NSRegularExpression(pattern: "\\bbuild[:\\s#]+(\\d+)\\b", options: [.caseInsensitive]),
              let match = regex.firstMatch(in: body, range: NSRange(body.startIndex..., in: body)),
              let range = Range(match.range(at: 1), in: body) else {
            return nil
        }
        return Int(body[range])
    }

    private static func parseVersionTuple(_ raw: String) -> (Int, Int, Int, Int)? {
        var cleaned = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if cleaned.lowercased().hasPrefix("v") { cleaned.removeFirst() }
        if let dash = cleaned.firstIndex(of: "-") {
            cleaned = String(cleaned[..<dash])
        }
        let parts = cleaned.split(separator: ".").compactMap { Int($0) }
        guard parts.count >= 2 else { return nil }
        return (
            parts[0],
            parts[1],
            parts.count >= 3 ? parts[2] : 0,
            parts.count >= 4 ? parts[3] : 0
        )
    }
}
