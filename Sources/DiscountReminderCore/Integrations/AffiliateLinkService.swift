import Foundation

public struct AffiliateConfig: Codable, Sendable {
    public var enabled: Bool
    public var amazonTagsByHost: [String: String]
    public var deepLinkRules: [AffiliateDeepLinkRule]

    public init(
        enabled: Bool = false,
        amazonTagsByHost: [String: String] = [:],
        deepLinkRules: [AffiliateDeepLinkRule] = []
    ) {
        self.enabled = enabled
        self.amazonTagsByHost = amazonTagsByHost
        self.deepLinkRules = deepLinkRules
    }
}

public struct AffiliateDeepLinkRule: Codable, Sendable {
    public var hostContains: String
    public var networkName: String
    /// Template supporting `{encodedUrl}` or `{rawUrl}`.
    /// Example (CJ / BigBang): `"https://www.anrdoezrs.net/links/12345/type/dlg/{rawUrl}"`
    /// Example (Awin / Dognet): `"https://www.awin1.com/cread.php?awinmid=123&awinaffid=456&ued={encodedUrl}"`
    public var urlTemplate: String

    public init(
        hostContains: String = "",
        networkName: String = "",
        urlTemplate: String = ""
    ) {
        self.hostContains = hostContains
        self.networkName = networkName
        self.urlTemplate = urlTemplate
    }
}

/// Pluggable, opt-in affiliate URL builder ready for Amazon Associates, CJ Affiliate (BigBang.si),
/// Dognet, Awin, and TradeDoubler. Returns URLs untouched unless explicitly configured and enabled.
public final class AffiliateLinkService: @unchecked Sendable {
    private let config: AffiliateConfig
    private let normalizedAmazonTags: [String: String]

    public var isEnabled: Bool { config.enabled }

    public init(config: AffiliateConfig = AffiliateConfig()) {
        self.config = config
        var tags: [String: String] = [:]
        for (rawHost, rawTag) in config.amazonTagsByHost {
            let host = Self.normalizeHost(rawHost)
            let tag = rawTag.trimmingCharacters(in: .whitespacesAndNewlines)
            if !host.isEmpty && !tag.isEmpty {
                tags[host] = tag
            }
        }
        self.normalizedAmazonTags = tags
    }

    public static func loadFromFileOrDefault(path: String) -> AffiliateLinkService {
        let url = URL(fileURLWithPath: path)
        guard FileManager.default.fileExists(atPath: url.path),
              let data = try? Data(contentsOf: url),
              let cfg = try? JSONDecoder().decode(AffiliateConfig.self, from: data) else {
            return AffiliateLinkService()
        }
        return AffiliateLinkService(config: cfg)
    }

    public func decorateOutboundURL(_ originalURL: String) -> String {
        guard config.enabled else { return originalURL }
        let trimmed = originalURL.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty,
              let url = URL(string: trimmed),
              let scheme = url.scheme?.lowercased(),
              scheme == "http" || scheme == "https",
              let rawHost = url.host else {
            return originalURL
        }

        let host = Self.normalizeHost(rawHost)

        // 1. Amazon Associates tag
        if host.hasPrefix("amazon."), let tag = normalizedAmazonTags[host] {
            return Self.appendOrReplaceQueryParam(url: url, key: "tag", value: tag)
        }

        // 2. Affiliate Network deep-link wrappers (CJ, Dognet, Awin, TradeDoubler)
        for rule in config.deepLinkRules {
            let matcher = rule.hostContains.trimmingCharacters(in: .whitespacesAndNewlines)
            let template = rule.urlTemplate.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !matcher.isEmpty, !template.isEmpty else { continue }

            if host.range(of: matcher, options: .caseInsensitive) != nil {
                let encoded = Self.encodeQueryValue(url.absoluteString)
                return template
                    .replacingOccurrences(of: "{encodedUrl}", with: encoded)
                    .replacingOccurrences(of: "{rawUrl}", with: url.absoluteString)
            }
        }

        return originalURL
    }

    private static func normalizeHost(_ rawHost: String) -> String {
        let lower = rawHost.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        return lower.hasPrefix("www.") ? String(lower.dropFirst(4)) : lower
    }

    private static func appendOrReplaceQueryParam(url: URL, key: String, value: String) -> String {
        guard var components = URLComponents(url: url, resolvingAgainstBaseURL: false) else {
            return url.absoluteString
        }
        var items = (components.queryItems ?? []).filter {
            $0.name.caseInsensitiveCompare(key) != .orderedSame
        }
        items.append(URLQueryItem(name: key, value: value))
        components.queryItems = items
        return components.url?.absoluteString ?? url.absoluteString
    }

    private static func encodeQueryValue(_ value: String) -> String {
        var allowed = CharacterSet.alphanumerics
        allowed.insert(charactersIn: "-._~")
        return value.addingPercentEncoding(withAllowedCharacters: allowed) ?? value
    }
}
