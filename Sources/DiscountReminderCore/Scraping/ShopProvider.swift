import Foundation

public protocol ShopProvider: Sendable {
    var shopId: String { get }
    var displayName: String { get }
    func getStoreId(for url: URL) -> String
    func canHandle(url: URL) -> Bool
    func resolveFinalURL(_ url: URL) async -> URL
    func extractExternalId(from url: URL) -> String?
    func buildCanonicalURL(resolvedURL: URL, externalId: String) -> String
    func fetchProduct(url: URL) async -> ProductFetchResult
    func parseHTML(_ html: String, pageURL: URL) -> ProductFetchResult
}

public extension ShopProvider {
    func resolveFinalURL(_ url: URL) async -> URL { url }
}

// MARK: - Helpers

private enum HTMLQueryHelper {
    static func firstMatch(pattern: String, in text: String, options: NSRegularExpression.Options = [.caseInsensitive, .dotMatchesLineSeparators], group: Int = 1) -> String? {
        guard let regex = try? NSRegularExpression(pattern: pattern, options: options),
              let match = regex.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)),
              match.numberOfRanges > group,
              let range = Range(match.range(at: group), in: text) else {
            return nil
        }
        return String(text[range])
    }

    static func allMatches(pattern: String, in text: String, options: NSRegularExpression.Options = [.caseInsensitive, .dotMatchesLineSeparators], group: Int = 1) -> [String] {
        guard let regex = try? NSRegularExpression(pattern: pattern, options: options) else { return [] }
        return regex.matches(in: text, range: NSRange(text.startIndex..., in: text)).compactMap { match in
            guard match.numberOfRanges > group,
                  let range = Range(match.range(at: group), in: text) else { return nil }
            return String(text[range])
        }
    }

    static func metaContent(named name: String, in html: String) -> String? {
        let escaped = NSRegularExpression.escapedPattern(for: name)
        let patterns = [
            "<meta[^>]+(?:property|name|itemprop)\\s*=\\s*[\"']\(escaped)[\"'][^>]+content\\s*=\\s*[\"']([^\"']+)[\"']",
            "<meta[^>]+content\\s*=\\s*[\"']([^\"']+)[\"'][^>]+(?:property|name|itemprop)\\s*=\\s*[\"']\(escaped)[\"']"
        ]
        for p in patterns {
            if let value = firstMatch(pattern: p, in: html) {
                let decoded = HtmlEntityDecoder.decode(value).trimmingCharacters(in: .whitespacesAndNewlines)
                if !decoded.isEmpty { return decoded }
            }
        }
        return nil
    }

    static func isAntiBotChallenge(html: String, pageTitle: String? = nil) -> Bool {
        if let pageTitle {
            let lowerTitle = pageTitle.lowercased()
            if lowerTitle.contains("just a moment")
                || lowerTitle.contains("attention required")
                || lowerTitle.contains("verify you are human")
                || lowerTitle.contains("robot check") {
                return true
            }
        }
        let lower = html.lowercased()
        return lower.contains("challenges.cloudflare.com")
            || lower.contains("cf-turnstile")
            || lower.contains("cf-challenge")
            || lower.contains("/errors/validatecaptcha")
            || lower.contains("captchacharacters")
            || lower.contains("g-recaptcha")
            || lower.contains("h-captcha")
    }

    static func extractEAN(from html: String) -> String? {
        let patterns = [
            "\"gtin13\"\\s*:\\s*\"(\\d{13})\"",
            "\"gtin12\"\\s*:\\s*\"(\\d{12})\"",
            "\"gtin8\"\\s*:\\s*\"(\\d{8})\"",
            "\"gtin\"\\s*:\\s*\"(\\d{8,14})\"",
            "\"ean\"\\s*:\\s*\"(\\d{8,14})\"",
            "EAN[^0-9]{0,24}(\\d{13})"
        ]
        for p in patterns {
            if let candidate = firstMatch(pattern: p, in: html), candidate.count >= 8 {
                return candidate
            }
        }
        return nil
    }
}

// MARK: - Amazon Shop Provider

public final class AmazonShopProvider: ShopProvider, @unchecked Sendable {
    public static let supportedDomains: [String: (currency: String, acceptLanguage: String)] = [
        "amazon.de": ("EUR", "de-DE,de;q=0.9,en;q=0.8"),
        "amazon.com": ("USD", "en-US,en;q=0.9"),
        "amazon.co.uk": ("GBP", "en-GB,en;q=0.9"),
        "amazon.fr": ("EUR", "fr-FR,fr;q=0.9,en;q=0.8"),
        "amazon.it": ("EUR", "it-IT,it;q=0.9,en;q=0.8"),
        "amazon.es": ("EUR", "es-ES,es;q=0.9,en;q=0.8"),
        "amazon.nl": ("EUR", "nl-NL,nl;q=0.9,en;q=0.8"),
        "amazon.com.be": ("EUR", "nl-BE,fr-BE;q=0.9,en;q=0.8"),
        "amazon.pl": ("PLN", "pl-PL,pl;q=0.9,en;q=0.8"),
        "amazon.se": ("SEK", "sv-SE,sv;q=0.9,en;q=0.8"),
        "amazon.ca": ("CAD", "en-CA,en;q=0.9"),
        "amazon.com.au": ("AUD", "en-AU,en;q=0.9"),
        "amazon.co.jp": ("JPY", "ja-JP,ja;q=0.9,en;q=0.8")
    ]

    private let session: URLSession

    public init(session: URLSession = .shared) {
        self.session = session
    }

    public var shopId: String { "amazon.de" }
    public var displayName: String { "Amazon" }

    private func normalizeHost(_ host: String) -> String {
        var h = host.lowercased()
        if h.hasPrefix("www.") { h.removeFirst(4) }
        if h.hasPrefix("smile.") { h.removeFirst(6) }
        if h.hasPrefix("m.") { h.removeFirst(2) }
        return h
    }

    public func getStoreId(for url: URL) -> String {
        let normalized = normalizeHost(url.host ?? "")
        return Self.supportedDomains[normalized] != nil ? normalized : "amazon.de"
    }

    public func canHandle(url: URL) -> Bool {
        guard let scheme = url.scheme?.lowercased(), scheme == "http" || scheme == "https",
              let rawHost = url.host?.lowercased() else { return false }
        if rawHost == "amzn.eu" || rawHost == "amzn.to" || rawHost == "a.co" {
            return true
        }
        return Self.supportedDomains[normalizeHost(rawHost)] != nil
    }

    public func resolveFinalURL(_ url: URL) async -> URL {
        guard let rawHost = url.host?.lowercased(),
              rawHost == "amzn.eu" || rawHost == "amzn.to" || rawHost == "a.co" else {
            return url
        }
        var req = URLRequest(url: url, timeoutInterval: 15)
        req.httpMethod = "GET"
        req.setValue("Mozilla/5.0 (Macintosh; Intel Mac OS X 14_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15", forHTTPHeaderField: "User-Agent")
        do {
            let (_, response) = try await session.data(for: req)
            return response.url ?? url
        } catch {
            return url
        }
    }

    public func extractExternalId(from url: URL) -> String? {
        let path = url.path
        let pattern = "(?:/dp/|/gp/product/|/gp/aw/d/|/product/)([A-Z0-9]{10})(?:[/?#]|$)"
        if let asin = HTMLQueryHelper.firstMatch(pattern: pattern, in: path, options: [.caseInsensitive]) {
            return asin.uppercased()
        }
        return nil
    }

    public func buildCanonicalURL(resolvedURL: URL, externalId: String) -> String {
        let domain = getStoreId(for: resolvedURL)
        return "https://www.\(domain)/dp/\(externalId.uppercased())"
    }

    public func fetchProduct(url: URL) async -> ProductFetchResult {
        guard canHandle(url: url) else {
            return .failure(.invalidUrl, "Please enter a valid Amazon product URL.")
        }
        let domain = getStoreId(for: url)
        let info = Self.supportedDomains[domain] ?? ("EUR", "de-DE,de;q=0.9,en;q=0.8")

        var req = URLRequest(url: url, timeoutInterval: 20)
        req.setValue("Mozilla/5.0 (Macintosh; Intel Mac OS X 14_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15", forHTTPHeaderField: "User-Agent")
        req.setValue("text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8", forHTTPHeaderField: "Accept")
        req.setValue(info.acceptLanguage, forHTTPHeaderField: "Accept-Language")

        do {
            let (data, response) = try await session.data(for: req)
            if let http = response as? HTTPURLResponse {
                if http.statusCode == 429 || http.statusCode == 503 {
                    return .failure(.rateLimitedOrBlocked, "\(domain) temporarily throttled the request (HTTP \(http.statusCode)).")
                }
                guard (200...299).contains(http.statusCode) else {
                    return .failure(.networkOrParseError, "\(domain) returned HTTP \(http.statusCode).")
                }
            }
            guard let html = String(data: data, encoding: .utf8) ?? String(data: data, encoding: .isoLatin1) else {
                return .failure(.networkOrParseError, "Could not decode response from \(domain).")
            }
            return parseHTML(html, pageURL: response.url ?? url)
        } catch {
            return .failure(.networkOrParseError, "Request to \(domain) failed: \(error.localizedDescription)")
        }
    }

    public func parseHTML(_ html: String, pageURL: URL) -> ProductFetchResult {
        let domain = getStoreId(for: pageURL)
        let defaultCurrency = Self.supportedDomains[domain]?.currency ?? "EUR"

        let pageTitle = HTMLQueryHelper.firstMatch(pattern: "<title[^>]*>(.*?)</title>", in: html)
            .map { HtmlEntityDecoder.stripTags($0) }

        if HTMLQueryHelper.isAntiBotChallenge(html: html, pageTitle: pageTitle) {
            return .failure(.rateLimitedOrBlocked, "\(domain) returned a bot-check challenge. Try Browser Capture instead.")
        }

        // Title
        var title: String?
        let titlePatterns = [
            "id\\s*=\\s*[\"']productTitle[\"'][^>]*>(.*?)</span>",
            "id\\s*=\\s*[\"']title[\"'][^>]*>(.*?)</"
        ]
        for p in titlePatterns {
            if let raw = HTMLQueryHelper.firstMatch(pattern: p, in: html) {
                let clean = HtmlEntityDecoder.stripTags(raw)
                if !clean.isEmpty { title = clean; break }
            }
        }
        if title == nil {
            title = HTMLQueryHelper.metaContent(named: "og:title", in: html) ?? pageTitle
        }

        // Image
        var imageUrl: String?
        let imagePatterns = [
            "id\\s*=\\s*[\"']landingImage[\"'][^>]+data-old-hires\\s*=\\s*[\"']([^\"']+)[\"']",
            "id\\s*=\\s*[\"']landingImage[\"'][^>]+src\\s*=\\s*[\"'](https?://[^\"']+)[\"']",
            "\"hiRes\"\\s*:\\s*\"(https?://[^\"]+)\""
        ]
        for p in imagePatterns {
            if let found = HTMLQueryHelper.firstMatch(pattern: p, in: html) {
                imageUrl = HtmlEntityDecoder.decode(found)
                break
            }
        }
        if imageUrl == nil {
            imageUrl = HTMLQueryHelper.metaContent(named: "og:image", in: html)
        }

        // Stock status
        let lowerHTML = html.lowercased()
        let isOutOfStock = lowerHTML.contains("currently unavailable")
            || lowerHTML.contains("derzeit nicht verfügbar")
            || lowerHTML.contains("actuellement indisponible")
            || lowerHTML.contains("non disponibile")
            || lowerHTML.contains("no disponible")
            || lowerHTML.contains("temporarily out of stock")

        // Current price
        var currentPriceCents: Int?
        var currency = defaultCurrency
        let currentPricePatterns = [
            "class\\s*=\\s*[\"'][^\"']*priceToPay[^\"']*[\"'][^>]*>.*?class\\s*=\\s*[\"']a-offscreen[\"'][^>]*>([^<]+)</span>",
            "id\\s*=\\s*[\"']corePriceDisplay_desktop_feature_div[\"'][^>]*>.*?class\\s*=\\s*[\"']a-offscreen[\"'][^>]*>([^<]+)</span>",
            "id\\s*=\\s*[\"']corePrice_feature_div[\"'][^>]*>.*?class\\s*=\\s*[\"']a-offscreen[\"'][^>]*>([^<]+)</span>",
            "id\\s*=\\s*[\"']priceblock_dealprice[\"'][^>]*>([^<]+)</span>",
            "id\\s*=\\s*[\"']priceblock_ourprice[\"'][^>]*>([^<]+)</span>",
            "\"priceAmount\"\\s*:\\s*([0-9]+(?:\\.[0-9]{1,2})?)"
        ]
        for p in currentPricePatterns {
            if let raw = HTMLQueryHelper.firstMatch(pattern: p, in: html) {
                let decoded = HtmlEntityDecoder.stripTags(raw)
                if let cents = PriceParser.tryParseToCents(decoded) {
                    currentPriceCents = cents
                    currency = PriceParser.detectCurrency(in: decoded, fallback: defaultCurrency)
                    break
                }
            }
        }

        // Original / list price
        var originalPriceCents: Int?
        let originalPricePatterns = [
            "class\\s*=\\s*[\"'][^\"']*basisPrice[^\"']*[\"'][^>]*>.*?class\\s*=\\s*[\"']a-offscreen[\"'][^>]*>([^<]+)</span>",
            "data-a-strike\\s*=\\s*[\"']true[\"'][^>]*>.*?class\\s*=\\s*[\"']a-offscreen[\"'][^>]*>([^<]+)</span>",
            "class\\s*=\\s*[\"'][^\"']*a-text-price[^\"']*[\"'][^>]*>.*?class\\s*=\\s*[\"']a-offscreen[\"'][^>]*>([^<]+)</span>"
        ]
        for p in originalPricePatterns {
            if let raw = HTMLQueryHelper.firstMatch(pattern: p, in: html) {
                let decoded = HtmlEntityDecoder.stripTags(raw)
                if let cents = PriceParser.tryParseToCents(decoded) {
                    originalPriceCents = cents
                    break
                }
            }
        }

        let ean = HTMLQueryHelper.extractEAN(from: html)

        guard let finalTitle = title, !finalTitle.isEmpty else {
            return .failure(.networkOrParseError, "Could not extract product title from \(domain).")
        }

        guard let finalPrice = currentPriceCents else {
            if isOutOfStock {
                return .failure(.productUnavailable, "This item appears to be out of stock on \(domain).")
            }
            return .failure(.networkOrParseError, "Could not extract price from \(domain). Try Browser Capture.")
        }

        let validOriginal = (originalPriceCents ?? 0) > finalPrice ? originalPriceCents : nil
        return .success(
            title: finalTitle,
            imageUrl: imageUrl,
            currentPriceCents: finalPrice,
            originalPriceCents: validOriginal,
            currency: currency,
            ean: ean,
            isInStock: !isOutOfStock
        )
    }
}

// MARK: - Universal Shop Provider

public final class UniversalShopProvider: ShopProvider, @unchecked Sendable {
    public static let universalId = "universal"
    private let session: URLSession

    public init(session: URLSession = .shared) {
        self.session = session
    }

    public var shopId: String { Self.universalId }
    public var displayName: String { "Any Webshop" }

    private func normalizeHost(_ host: String) -> String {
        let lower = host.lowercased()
        return lower.hasPrefix("www.") ? String(lower.dropFirst(4)) : lower
    }

    public func getStoreId(for url: URL) -> String {
        normalizeHost(url.host ?? "webshop")
    }

    public func canHandle(url: URL) -> Bool {
        guard let scheme = url.scheme?.lowercased() else { return false }
        return scheme == "http" || scheme == "https"
    }

    public func extractExternalId(from url: URL) -> String? {
        let host = normalizeHost(url.host ?? "")
        guard !host.isEmpty else { return nil }
        var path = url.path
        while path.hasSuffix("/") && path.count > 1 { path.removeLast() }
        if path == "/" || path.isEmpty { return host }
        return "\(host)\(path)"
    }

    public func buildCanonicalURL(resolvedURL: URL, externalId: String) -> String {
        resolvedURL.absoluteString
    }

    public func fetchProduct(url: URL) async -> ProductFetchResult {
        guard canHandle(url: url) else {
            return .failure(.invalidUrl, "Please enter a valid http/https product URL.")
        }
        let host = getStoreId(for: url)
        var req = URLRequest(url: url, timeoutInterval: 20)
        req.setValue("Mozilla/5.0 (Macintosh; Intel Mac OS X 14_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15", forHTTPHeaderField: "User-Agent")
        req.setValue("text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8", forHTTPHeaderField: "Accept")
        req.setValue("de-DE,de;q=0.9,en-US;q=0.8,en;q=0.7", forHTTPHeaderField: "Accept-Language")

        do {
            let (data, response) = try await session.data(for: req)
            if let http = response as? HTTPURLResponse {
                if http.statusCode == 403 || http.statusCode == 429 || http.statusCode == 503 {
                    return .failure(.rateLimitedOrBlocked, "\(host) blocked automated access (HTTP \(http.statusCode)). Try Browser Capture.")
                }
                guard (200...299).contains(http.statusCode) else {
                    return .failure(.networkOrParseError, "\(host) returned HTTP \(http.statusCode).")
                }
            }
            guard let html = String(data: data, encoding: .utf8) ?? String(data: data, encoding: .isoLatin1) else {
                return .failure(.networkOrParseError, "Could not decode response from \(host).")
            }
            return parseHTML(html, pageURL: response.url ?? url)
        } catch {
            return .failure(.networkOrParseError, "Could not reach \(host): \(error.localizedDescription)")
        }
    }

    public func parseHTML(_ html: String, pageURL: URL) -> ProductFetchResult {
        guard !html.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return .failure(.networkOrParseError, "Received empty response from store.")
        }

        let host = getStoreId(for: pageURL)
        let pageTitle = HTMLQueryHelper.firstMatch(pattern: "<title[^>]*>(.*?)</title>", in: html)
            .map { HtmlEntityDecoder.stripTags($0) }

        if HTMLQueryHelper.isAntiBotChallenge(html: html, pageTitle: pageTitle) {
            return .failure(.rateLimitedOrBlocked, "\(host) requires browser verification. Try Browser Capture.")
        }

        var title: String?
        var imageUrl: String?
        var currentPriceCents: Int?
        var originalPriceCents: Int?
        var currency = "EUR"
        var ean: String?
        var isInStock = true

        // 1. JSON-LD schema.org/Product
        let ldScripts = HTMLQueryHelper.allMatches(
            pattern: "<script[^>]+type\\s*=\\s*[\"']application/ld\\+json[\"'][^>]*>(.*?)</script>",
            in: html
        )
        for rawScript in ldScripts {
            let trimmed = rawScript.trimmingCharacters(in: .whitespacesAndNewlines)
            guard let data = trimmed.data(using: .utf8),
                  let json = try? JSONSerialization.jsonObject(with: data) else { continue }
            var queue: [[String: Any]] = []
            if let dict = json as? [String: Any] {
                queue.append(dict)
            } else if let arr = json as? [[String: Any]] {
                queue.append(contentsOf: arr)
            }

            while !queue.isEmpty {
                let node = queue.removeFirst()
                if let graph = node["@graph"] as? [[String: Any]] {
                    queue.append(contentsOf: graph)
                }
                let typeString: String
                if let t = node["@type"] as? String {
                    typeString = t
                } else if let arr = node["@type"] as? [String] {
                    typeString = arr.joined(separator: ",")
                } else {
                    typeString = ""
                }
                guard typeString.lowercased().contains("product") else { continue }

                if title == nil, let n = node["name"] as? String, !n.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                    title = HtmlEntityDecoder.decode(n).trimmingCharacters(in: .whitespacesAndNewlines)
                }
                if imageUrl == nil {
                    if let img = node["image"] as? String {
                        imageUrl = img
                    } else if let imgs = node["image"] as? [String], let first = imgs.first {
                        imageUrl = first
                    } else if let imgDict = node["image"] as? [String: Any], let u = imgDict["url"] as? String {
                        imageUrl = u
                    }
                }
                if ean == nil {
                    for key in ["gtin13", "gtin12", "gtin", "gtin8", "ean"] {
                        if let val = node[key] as? String, !val.isEmpty {
                            ean = val
                            break
                        }
                    }
                }

                let offersList: [[String: Any]]
                if let dict = node["offers"] as? [String: Any] {
                    offersList = [dict]
                } else if let arr = node["offers"] as? [[String: Any]] {
                    offersList = arr
                } else {
                    offersList = []
                }

                for offer in offersList {
                    if let cur = offer["priceCurrency"] as? String, !cur.isEmpty {
                        currency = cur.uppercased()
                    }
                    if let avail = offer["availability"] as? String {
                        let lowerAvail = avail.lowercased()
                        if lowerAvail.contains("outofstock") || lowerAvail.contains("soldout") || lowerAvail.contains("discontinued") {
                            isInStock = false
                        }
                    }
                    let rawPrice: String?
                    if let p = offer["price"] as? String { rawPrice = p }
                    else if let p = offer["price"] as? NSNumber { rawPrice = p.stringValue }
                    else if let p = offer["lowPrice"] as? String { rawPrice = p }
                    else if let p = offer["lowPrice"] as? NSNumber { rawPrice = p.stringValue }
                    else if let spec = offer["priceSpecification"] as? [String: Any] {
                        if let sp = spec["price"] as? String { rawPrice = sp }
                        else if let sp = spec["price"] as? NSNumber { rawPrice = sp.stringValue }
                        else { rawPrice = nil }
                    } else {
                        rawPrice = nil
                    }
                    if currentPriceCents == nil, let cents = PriceParser.tryParseToCents(rawPrice) {
                        currentPriceCents = cents
                    }
                    if originalPriceCents == nil {
                        let highRaw: String?
                        if let hp = offer["highPrice"] as? String { highRaw = hp }
                        else if let hp = offer["highPrice"] as? NSNumber { highRaw = hp.stringValue }
                        else { highRaw = nil }
                        if let highCents = PriceParser.tryParseToCents(highRaw), let curCents = currentPriceCents, highCents > curCents {
                            originalPriceCents = highCents
                        }
                    }
                }
            }
        }

        // 2. OpenGraph / Meta tags
        if title == nil {
            title = HTMLQueryHelper.metaContent(named: "og:title", in: html)
                ?? HTMLQueryHelper.firstMatch(pattern: "<h1[^>]*>(.*?)</h1>", in: html).map { HtmlEntityDecoder.stripTags($0) }
                ?? pageTitle
        }
        if imageUrl == nil {
            imageUrl = HTMLQueryHelper.metaContent(named: "og:image", in: html)
                ?? HTMLQueryHelper.metaContent(named: "twitter:image", in: html)
        }
        if currentPriceCents == nil {
            let metaPrice = HTMLQueryHelper.metaContent(named: "product:price:amount", in: html)
                ?? HTMLQueryHelper.metaContent(named: "og:price:amount", in: html)
                ?? HTMLQueryHelper.metaContent(named: "price", in: html)
            if let cents = PriceParser.tryParseToCents(metaPrice) {
                currentPriceCents = cents
                if let metaCur = HTMLQueryHelper.metaContent(named: "product:price:currency", in: html)
                    ?? HTMLQueryHelper.metaContent(named: "og:price:currency", in: html)
                    ?? HTMLQueryHelper.metaContent(named: "priceCurrency", in: html) {
                    currency = metaCur.uppercased()
                }
            }
        }
        if ean == nil {
            ean = HTMLQueryHelper.extractEAN(from: html)
        }

        // 3. Common HTML microdata & CSS class fallbacks
        if currentPriceCents == nil {
            let fallbackPatterns = [
                "itemprop\\s*=\\s*[\"']price[\"'][^>]+content\\s*=\\s*[\"']([^\"']+)[\"']",
                "data-price-amount\\s*=\\s*[\"']([^\"']+)[\"']",
                "class\\s*=\\s*[\"'][^\"']*(?:product-price|price__current|price-current|current-price)[^\"']*[\"'][^>]*>(.*?)</"
            ]
            for p in fallbackPatterns {
                if let raw = HTMLQueryHelper.firstMatch(pattern: p, in: html) {
                    let clean = HtmlEntityDecoder.stripTags(raw)
                    if let cents = PriceParser.tryParseToCents(clean) {
                        currentPriceCents = cents
                        currency = PriceParser.detectCurrency(in: clean, fallback: currency)
                        break
                    }
                }
            }
        }

        if let rawImg = imageUrl, rawImg.hasPrefix("//") {
            imageUrl = "https:" + rawImg
        } else if let rawImg = imageUrl, rawImg.hasPrefix("/"),
                  let scheme = pageURL.scheme, let hostName = pageURL.host {
            imageUrl = "\(scheme)://\(hostName)\(rawImg)"
        }

        guard let finalTitle = title?.trimmingCharacters(in: .whitespacesAndNewlines), !finalTitle.isEmpty else {
            return .failure(.networkOrParseError, "Could not find a product title on \(host).")
        }
        guard let finalPrice = currentPriceCents else {
            return .failure(.networkOrParseError, "Could not extract price from \(host). Try Browser Capture.")
        }

        return .success(
            title: finalTitle,
            imageUrl: imageUrl,
            currentPriceCents: finalPrice,
            originalPriceCents: originalPriceCents,
            currency: currency,
            ean: ean,
            isInStock: isInStock
        )
    }
}

// MARK: - Shop Registry

public final class ShopRegistry: @unchecked Sendable {
    private let providers: [ShopProvider]
    public let fallback: ShopProvider

    public init(providers: [ShopProvider], fallback: ShopProvider) {
        self.providers = providers
        self.fallback = fallback
    }

    public static func makeDefault(session: URLSession = .shared) -> ShopRegistry {
        let amazon = AmazonShopProvider(session: session)
        let universal = UniversalShopProvider(session: session)
        return ShopRegistry(providers: [amazon], fallback: universal)
    }

    public func resolve(for url: URL) -> ShopProvider {
        for provider in providers where provider.canHandle(url: url) {
            return provider
        }
        return fallback
    }

    public func provider(forId id: String) -> ShopProvider? {
        if let exact = providers.first(where: { $0.shopId.caseInsensitiveCompare(id) == .orderedSame }) {
            return exact
        }
        if fallback.shopId.caseInsensitiveCompare(id) == .orderedSame {
            return fallback
        }
        return nil
    }
}
