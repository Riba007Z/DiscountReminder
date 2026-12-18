import Foundation

public struct FeedOffer: Codable, Sendable, Identifiable {
    public var id: String { "\(storeName)|\(productUrl)" }
    public let storeName: String
    public let title: String
    public let ean: String?
    public let priceCents: Int
    public let currency: String
    public let productUrl: String
    public let inStock: Bool

    public init(
        storeName: String,
        title: String,
        ean: String? = nil,
        priceCents: Int,
        currency: String = "EUR",
        productUrl: String,
        inStock: Bool = true
    ) {
        self.storeName = storeName
        self.title = title
        self.ean = ean
        self.priceCents = priceCents
        self.currency = currency
        self.productUrl = productUrl
        self.inStock = inStock
    }
}

public struct FeedIntegrationConfig: Codable, Sendable {
    public var remoteFeedApiBaseUrl: String?
    public var remoteFeedApiKey: String?
    public var localFeedFiles: [String]

    public init(
        remoteFeedApiBaseUrl: String? = nil,
        remoteFeedApiKey: String? = nil,
        localFeedFiles: [String] = []
    ) {
        self.remoteFeedApiBaseUrl = remoteFeedApiBaseUrl
        self.remoteFeedApiKey = remoteFeedApiKey
        self.localFeedFiles = localFeedFiles
    }
}

/// Parses official XML/CSV affiliate product feeds (CJ/BigBang, Dognet, Awin, Google Shopping, Heureka/Ceneje)
/// and optionally queries a remote backend Feed API by EAN/GTIN or title.
public final class ProductFeedService: @unchecked Sendable {
    private let session: URLSession
    private let config: FeedIntegrationConfig

    public init(session: URLSession = .shared, config: FeedIntegrationConfig = FeedIntegrationConfig()) {
        self.session = session
        self.config = config
    }

    public static func loadFromFileOrDefault(
        path: String,
        session: URLSession = .shared
    ) -> ProductFeedService {
        let url = URL(fileURLWithPath: path)
        guard FileManager.default.fileExists(atPath: url.path),
              let data = try? Data(contentsOf: url),
              let cfg = try? JSONDecoder().decode(FeedIntegrationConfig.self, from: data) else {
            return ProductFeedService(session: session)
        }
        return ProductFeedService(session: session, config: cfg)
    }

    public func queryOffers(ean: String?, queryTitle: String) async -> [FeedOffer] {
        var results: [FeedOffer] = []

        // 1. Optional Remote Feed API
        if let base = config.remoteFeedApiBaseUrl, !base.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            let remote = await fetchRemoteApiOffers(baseURL: base, ean: ean, queryTitle: queryTitle)
            results.append(contentsOf: remote)
        }

        // 2. Local XML/CSV affiliate feeds
        for path in config.localFeedFiles {
            let trimmedPath = path.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !trimmedPath.isEmpty, FileManager.default.fileExists(atPath: trimmedPath) else {
                continue
            }
            let fileURL = URL(fileURLWithPath: trimmedPath)
            guard let content = try? String(contentsOf: fileURL, encoding: .utf8) else {
                continue
            }
            let storeFallback = fileURL.deletingPathExtension().lastPathComponent
            let parsed: [FeedOffer]
            if trimmedPath.lowercased().hasSuffix(".csv") {
                parsed = Self.parseCsvFeed(content, defaultStoreName: storeFallback)
            } else {
                parsed = Self.parseXmlFeed(content, defaultStoreName: storeFallback)
            }
            results.append(contentsOf: Self.matchOffers(parsed, ean: ean, queryTitle: queryTitle))
        }

        return results
            .filter { $0.priceCents > 0 && !$0.productUrl.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
            .sorted { $0.priceCents < $1.priceCents }
    }

    public static func parseXmlFeed(_ xmlContent: String, defaultStoreName: String = "Partner Feed") -> [FeedOffer] {
        guard !xmlContent.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              let data = xmlContent.data(using: .utf8) else {
            return []
        }

        let delegate = FeedXMLParserDelegate(defaultStoreName: defaultStoreName)
        let parser = XMLParser(data: data)
        parser.shouldProcessNamespaces = false
        parser.delegate = delegate
        guard parser.parse() else {
            return delegate.offers
        }
        return delegate.offers
    }

    public static func parseCsvFeed(_ csvContent: String, defaultStoreName: String = "Partner Feed") -> [FeedOffer] {
        guard !csvContent.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return []
        }

        let lines = csvContent
            .replacingOccurrences(of: "\r\n", with: "\n")
            .components(separatedBy: "\n")
            .filter { !$0.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }

        guard lines.count >= 2 else { return [] }

        let headers = splitCsvLine(lines[0]).map { $0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }
        let titleIdx = findColumn(in: headers, names: ["title", "product_name", "name"])
        let priceIdx = findColumn(in: headers, names: ["sale_price", "search_price", "price"])
        let urlIdx = findColumn(in: headers, names: ["aw_deep_link", "deep_link", "url", "link", "product_url"])
        let eanIdx = findColumn(in: headers, names: ["ean", "gtin", "gtin13", "product_gtin"])
        let storeIdx = findColumn(in: headers, names: ["merchant_name", "store", "advertiser", "shop"])
        let curIdx = findColumn(in: headers, names: ["currency", "price_currency"])

        guard titleIdx >= 0, priceIdx >= 0, urlIdx >= 0 else { return [] }

        let requiredMax = max(titleIdx, max(priceIdx, urlIdx))
        var offers: [FeedOffer] = []

        for line in lines.dropFirst() {
            let cols = splitCsvLine(line)
            guard cols.count > requiredMax else { continue }

            let title = cols[titleIdx].trimmingCharacters(in: .whitespacesAndNewlines)
            let priceRaw = cols[priceIdx].trimmingCharacters(in: .whitespacesAndNewlines)
            let url = cols[urlIdx].trimmingCharacters(in: .whitespacesAndNewlines)
            let ean = (eanIdx >= 0 && eanIdx < cols.count) ? normalizeDigits(cols[eanIdx]) : nil

            let store: String
            if storeIdx >= 0 && storeIdx < cols.count {
                let s = cols[storeIdx].trimmingCharacters(in: .whitespacesAndNewlines)
                store = s.isEmpty ? defaultStoreName : s
            } else {
                store = defaultStoreName
            }

            let currency: String
            if curIdx >= 0 && curIdx < cols.count {
                let c = cols[curIdx].trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
                currency = c.isEmpty ? PriceParser.detectCurrency(in: priceRaw, fallback: "EUR") : c
            } else {
                currency = PriceParser.detectCurrency(in: priceRaw, fallback: "EUR")
            }

            guard !title.isEmpty,
                  !url.isEmpty,
                  let priceCents = PriceParser.tryParseToCents(priceRaw),
                  priceCents > 0 else {
                continue
            }

            offers.append(FeedOffer(
                storeName: store,
                title: title,
                ean: ean,
                priceCents: priceCents,
                currency: currency,
                productUrl: url,
                inStock: true
            ))
        }

        return offers
    }

    public static func matchOffers(_ offers: [FeedOffer], ean: String?, queryTitle: String) -> [FeedOffer] {
        if let normalizedEan = normalizeDigits(ean) {
            let exact = offers.filter { $0.ean == normalizedEan }
            if !exact.isEmpty {
                return exact
            }
        }

        let trimmedQuery = queryTitle.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmedQuery.isEmpty else { return [] }

        let separators = CharacterSet(charactersIn: " -_/,")
        var seen = Set<String>()
        var tokens: [String] = []
        for rawToken in trimmedQuery.components(separatedBy: separators) {
            guard rawToken.count >= 2 else { continue }
            let key = rawToken.lowercased()
            if seen.insert(key).inserted {
                tokens.append(key)
            }
        }

        guard !tokens.isEmpty else { return [] }
        let threshold = Int(ceil(Double(tokens.count) * 0.6))

        return offers.filter { offer in
            let lowerTitle = offer.title.lowercased()
            let hits = tokens.reduce(0) { count, token in
                count + (lowerTitle.contains(token) ? 1 : 0)
            }
            return hits >= threshold
        }
    }

    private func fetchRemoteApiOffers(baseURL: String, ean: String?, queryTitle: String) async -> [FeedOffer] {
        let trimmedBase = baseURL.trimmingCharacters(in: .whitespacesAndNewlines).trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        let encodedEan = Self.encodeQueryValue(ean ?? "")
        let encodedQuery = Self.encodeQueryValue(queryTitle)
        guard let url = URL(string: "\(trimmedBase)/offers?ean=\(encodedEan)&q=\(encodedQuery)") else {
            return []
        }

        var req = URLRequest(url: url, timeoutInterval: 6)
        req.httpMethod = "GET"
        if let apiKey = config.remoteFeedApiKey, !apiKey.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            req.setValue(apiKey, forHTTPHeaderField: "X-API-Key")
        }

        do {
            let (data, response) = try await session.data(for: req)
            if let http = response as? HTTPURLResponse, !(200...299).contains(http.statusCode) {
                return []
            }
            return (try? JSONDecoder().decode([FeedOffer].self, from: data)) ?? []
        } catch {
            return []
        }
    }

    fileprivate static func normalizeDigits(_ raw: String?) -> String? {
        guard let raw else { return nil }
        let digits = raw.filter { $0.isNumber }
        guard digits.count >= 8 && digits.count <= 14 else { return nil }
        return digits
    }

    private static func findColumn(in headers: [String], names: [String]) -> Int {
        for name in names {
            if let idx = headers.firstIndex(of: name) {
                return idx
            }
        }
        return -1
    }

    private static func splitCsvLine(_ line: String) -> [String] {
        var cols: [String] = []
        var current = ""
        var inQuotes = false
        var idx = line.startIndex

        while idx < line.endIndex {
            let ch = line[idx]
            if ch == "\"" {
                let nextIdx = line.index(after: idx)
                if inQuotes && nextIdx < line.endIndex && line[nextIdx] == "\"" {
                    current.append("\"")
                    idx = line.index(after: nextIdx)
                    continue
                } else {
                    inQuotes.toggle()
                }
            } else if ch == "," && !inQuotes {
                cols.append(current)
                current = ""
            } else {
                current.append(ch)
            }
            idx = line.index(after: idx)
        }

        cols.append(current)
        return cols
    }

    private static func encodeQueryValue(_ value: String) -> String {
        var allowed = CharacterSet.alphanumerics
        allowed.insert(charactersIn: "-._~")
        return value.addingPercentEncoding(withAllowedCharacters: allowed) ?? value
    }
}

private final class FeedXMLParserDelegate: NSObject, XMLParserDelegate {
    private static let itemElementNames: Set<String> = ["item", "shopitem", "product"]

    private let defaultStoreName: String
    private var currentItemDepth = 0
    private var currentFields: [String: String]?
    private var activeElementName: String?
    private var activeText = ""

    var offers: [FeedOffer] = []

    init(defaultStoreName: String) {
        self.defaultStoreName = defaultStoreName
    }

    func parser(
        _ parser: XMLParser,
        didStartElement elementName: String,
        namespaceURI: String?,
        qualifiedName qName: String?,
        attributes attributeDict: [String: String] = [:]
    ) {
        let localName = Self.stripNamespace(elementName).lowercased()
        if currentFields == nil {
            if Self.itemElementNames.contains(localName) {
                currentFields = [:]
                currentItemDepth = 1
            }
        } else {
            currentItemDepth += 1
            if currentItemDepth == 2 {
                activeElementName = localName
                activeText = ""
            }
        }
    }

    func parser(_ parser: XMLParser, foundCharacters string: String) {
        if activeElementName != nil {
            activeText.append(string)
        }
    }

    func parser(_ parser: XMLParser, foundCDATA CDATABlock: Data) {
        if activeElementName != nil, let text = String(data: CDATABlock, encoding: .utf8) {
            activeText.append(text)
        }
    }

    func parser(
        _ parser: XMLParser,
        didEndElement elementName: String,
        namespaceURI: String?,
        qualifiedName qName: String?
    ) {
        guard let fields = currentFields else { return }

        if currentItemDepth == 2, let name = activeElementName {
            let trimmed = activeText.trimmingCharacters(in: .whitespacesAndNewlines)
            if !trimmed.isEmpty, fields[name] == nil {
                currentFields?[name] = trimmed
            }
            activeElementName = nil
            activeText = ""
        }

        currentItemDepth -= 1
        if currentItemDepth == 0 {
            if let completed = currentFields {
                appendOffer(from: completed)
            }
            currentFields = nil
        }
    }

    private func appendOffer(from fields: [String: String]) {
        let title = firstValue(in: fields, keys: ["title", "productname", "name"])
        let url = firstValue(in: fields, keys: ["link", "url", "product_url", "buyurl"])
        let priceRaw = firstValue(in: fields, keys: ["sale_price", "price", "price_vat"])
        let ean = ProductFeedService.normalizeDigits(firstValue(in: fields, keys: ["gtin", "gtin13", "ean"]))
        let store = firstValue(in: fields, keys: ["store", "merchant", "advertiser", "shop"]) ?? defaultStoreName
        let currency = firstValue(in: fields, keys: ["currency", "price_currency"])?.uppercased()
            ?? PriceParser.detectCurrency(in: priceRaw ?? "", fallback: "EUR")
        let avail = firstValue(in: fields, keys: ["availability", "in_stock"])

        guard let finalTitle = title,
              let finalURL = url,
              let priceCents = PriceParser.tryParseToCents(priceRaw),
              priceCents > 0 else {
            return
        }

        let inStock = avail.map { $0.range(of: "out", options: .caseInsensitive) == nil } ?? true
        offers.append(FeedOffer(
            storeName: store,
            title: finalTitle,
            ean: ean,
            priceCents: priceCents,
            currency: currency,
            productUrl: finalURL,
            inStock: inStock
        ))
    }

    private func firstValue(in fields: [String: String], keys: [String]) -> String? {
        for key in keys {
            if let value = fields[key], !value.isEmpty {
                return value
            }
        }
        return nil
    }

    private static func stripNamespace(_ name: String) -> String {
        if let idx = name.firstIndex(of: ":") {
            return String(name[name.index(after: idx)...])
        }
        return name
    }
}
