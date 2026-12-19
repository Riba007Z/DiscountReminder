import Foundation

public final class MultiSourceComparisonService: @unchecked Sendable {
    public typealias RawOffer = (seller: String, priceCents: Int, currency: String, url: String)

    private static let globalAmazonStores: [(domain: String, displayName: String, currency: String)] = [
        ("amazon.de", "Amazon.de", "EUR"),
        ("amazon.fr", "Amazon.fr", "EUR"),
        ("amazon.it", "Amazon.it", "EUR"),
        ("amazon.es", "Amazon.es", "EUR"),
        ("amazon.nl", "Amazon.nl", "EUR"),
        ("amazon.co.uk", "Amazon.co.uk", "GBP"),
        ("amazon.com", "Amazon.com", "USD")
    ]

    private static let userAgent = "Mozilla/5.0 (Macintosh; Intel Mac OS X 14_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15"

    private let billiger: BilligerComparisonService
    private let shops: ShopRegistry
    private let searchService: ProductSearchService
    private let repo: DiscountRepository
    private let session: URLSession
    private let feedService: ProductFeedService?

    public init(
        billiger: BilligerComparisonService,
        shops: ShopRegistry,
        searchService: ProductSearchService,
        repo: DiscountRepository,
        session: URLSession = .shared,
        feedService: ProductFeedService? = nil
    ) {
        self.billiger = billiger
        self.shops = shops
        self.searchService = searchService
        self.repo = repo
        self.session = session
        self.feedService = feedService
    }

    public func findTopOffers(for item: TrackedItem) async -> ComparisonSearchResult {
        let isAmazon = item.shopId.lowercased().hasPrefix("amazon.") && Self.isValidAsin(item.externalId)
        return await findTopOffers(
            productTitle: item.title,
            referencePriceCents: item.currentPriceCents,
            referenceCurrency: item.currency,
            amazonAsin: isAmazon ? item.externalId.uppercased() : nil,
            currentStoreId: item.shopId,
            category: item.category,
            ean: item.ean
        )
    }

    public func findTopOffers(
        productTitle: String,
        referencePriceCents: Int?,
        referenceCurrency: String,
        amazonAsin: String?,
        currentStoreId: String?,
        category: ProductCategory = .all,
        ean: String? = nil
    ) async -> ComparisonSearchResult {
        let settings = (try? repo.getSettings()) ?? .default
        let region = RegionalComparisonCatalog.resolveEffectiveRegion(settings.regionCode)

        let query = BilligerComparisonService.buildSearchQuery(productTitle)
        let quickLinks = RegionalComparisonCatalog.getQuickSearchLinks(
            regionCode: region,
            query: query,
            category: category
        )

        let shouldSearchCategory = category == .sports || category == .audio || category == .fashion
        let shouldSearchAlternate = category == .all || category == .tech || category == .gaming
        let includeSloveniaLive = (region == "SI" || region == "HR")
            && (category == .all || category == .tech || category == .gaming || category == .home)

        let trimmedAsin = amazonAsin?.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
        let amazonTargets: [(domain: String, displayName: String, currency: String)]
        if let asin = trimmedAsin, !asin.isEmpty {
            amazonTargets = Self.globalAmazonStores.filter {
                $0.domain.caseInsensitiveCompare(currentStoreId ?? "") != .orderedSame
            }
        } else {
            amazonTargets = []
        }

        var billigerResult = ComparisonSearchResult(
            isSuccess: false,
            matchedProductName: nil,
            totalOffersFound: 0,
            topOffers: [],
            comparisonPageUrl: "https://www.billiger.de/search?searchstring=\(Self.encodeQueryComponent(query))"
        )
        var rawOffers: [RawOffer] = []

        // Run billiger concurrently with category search, regional retailers, affiliate feeds, and Amazon EU/US/UK
        let billigerTask = Task {
            await self.billiger.findTopOffers(productTitle: productTitle, referencePriceCents: referencePriceCents)
        }

        let secondaryOffers = await withTaskGroup(of: [RawOffer].self, returning: [RawOffer].self) { group in
            if shouldSearchCategory && !query.isEmpty {
                let maxResults = settings.maxResultsCount
                group.addTask {
                    let candidates = await self.searchService.searchByName(
                        query: query,
                        category: category,
                        maxResults: maxResults
                    )
                    return candidates.compactMap { cand in
                        guard let price = cand.priceCents, price > 0, cand.relevanceScore >= 0.70 else {
                            return nil
                        }
                        return (seller: cand.storeName, priceCents: price, currency: cand.currency, url: cand.url)
                    }
                }
            }

            if let feedService {
                let normalizedEan = ean?.trimmingCharacters(in: .whitespacesAndNewlines)
                let hasEan = (normalizedEan?.isEmpty == false)
                if !query.isEmpty || hasEan {
                    let feedQuery = query.isEmpty ? productTitle : query
                    let feedEan = hasEan ? normalizedEan : nil
                    group.addTask {
                        let feedOffers = await feedService.queryOffers(ean: feedEan, queryTitle: feedQuery)
                        return feedOffers.compactMap { offer in
                            guard offer.inStock,
                                  offer.priceCents > 0,
                                  !offer.productUrl.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                                return nil
                            }
                            return (seller: offer.storeName, priceCents: offer.priceCents, currency: offer.currency, url: offer.productUrl)
                        }
                    }
                }
            }

            if shouldSearchAlternate && !query.isEmpty {
                group.addTask {
                    if let offer = await self.fetchAlternateOffer(query: query) {
                        return [offer]
                    }
                    return []
                }
            }

            if includeSloveniaLive && !query.isEmpty {
                group.addTask {
                    if let offer = await self.fetchAnniSiOffer(query: query) {
                        return [offer]
                    }
                    return []
                }
                group.addTask {
                    if let offer = await self.fetchHarveyNormanSiOffer(query: query) {
                        return [offer]
                    }
                    return []
                }
            }

            if let asin = trimmedAsin, !asin.isEmpty {
                for store in amazonTargets {
                    group.addTask {
                        if let offer = await self.fetchAmazonStoreOffer(
                            domain: store.domain,
                            displayName: store.displayName,
                            asin: asin
                        ) {
                            return [offer]
                        }
                        return []
                    }
                }
            }

            var collected: [RawOffer] = []
            for await batch in group {
                collected.append(contentsOf: batch)
            }
            return collected
        }

        billigerResult = await billigerTask.value
        if billigerResult.isSuccess {
            for offer in billigerResult.topOffers {
                rawOffers.append((
                    seller: offer.sellerName,
                    priceCents: offer.priceCents,
                    currency: offer.currency,
                    url: offer.offerPageUrl
                ))
            }
        }
        rawOffers.append(contentsOf: secondaryOffers)

        let referenceEurCents = referencePriceCents.map {
            CurrencyFormatter.toApproxEurCents($0, currency: referenceCurrency)
        }

        let topOffers = Self.aggregateTopOffers(
            rawOffers,
            referenceEurCents: referenceEurCents,
            maxResults: settings.maxResultsCount
        )
        let totalCount = max(rawOffers.count, billigerResult.totalOffersFound)

        guard !topOffers.isEmpty else {
            return ComparisonSearchResult(
                isSuccess: false,
                matchedProductName: billigerResult.matchedProductName ?? (query.isEmpty ? nil : query),
                totalOffersFound: 0,
                topOffers: [],
                comparisonPageUrl: billigerResult.comparisonPageUrl,
                errorMessage: "No live offers matched automatically. Try the global search buttons below.",
                quickSearchLinks: quickLinks
            )
        }

        return ComparisonSearchResult(
            isSuccess: true,
            matchedProductName: billigerResult.matchedProductName ?? (query.isEmpty ? nil : query),
            totalOffersFound: totalCount,
            topOffers: topOffers,
            comparisonPageUrl: billigerResult.comparisonPageUrl,
            errorMessage: nil,
            quickSearchLinks: quickLinks
        )
    }

    public static func aggregateTopOffers(
        _ rawOffers: [RawOffer],
        referenceEurCents: Int?,
        maxResults: Int = 5
    ) -> [ComparisonOffer] {
        let limit = min(max(maxResults, 1), 100)

        var bestBySeller: [String: RawOffer] = [:]
        for offer in rawOffers {
            let cleanSeller = offer.seller.trimmingCharacters(in: .whitespacesAndNewlines)
            guard offer.priceCents > 0, !cleanSeller.isEmpty else { continue }
            let key = cleanSeller.lowercased()
            let candidateEur = CurrencyFormatter.toApproxEurCents(offer.priceCents, currency: offer.currency)
            if let existing = bestBySeller[key] {
                let existingEur = CurrencyFormatter.toApproxEurCents(existing.priceCents, currency: existing.currency)
                if candidateEur < existingEur {
                    bestBySeller[key] = (seller: cleanSeller, priceCents: offer.priceCents, currency: offer.currency, url: offer.url)
                }
            } else {
                bestBySeller[key] = (seller: cleanSeller, priceCents: offer.priceCents, currency: offer.currency, url: offer.url)
            }
        }

        let sorted = bestBySeller.values
            .sorted {
                CurrencyFormatter.toApproxEurCents($0.priceCents, currency: $0.currency)
                    < CurrencyFormatter.toApproxEurCents($1.priceCents, currency: $1.currency)
            }
            .prefix(limit)

        return sorted.enumerated().map { idx, offer in
            let offerEurCents = CurrencyFormatter.toApproxEurCents(offer.priceCents, currency: offer.currency)
            var savingsCents: Int?
            var savingsPct: Int?
            if let ref = referenceEurCents, ref > 0 {
                let diff = ref - offerEurCents
                savingsCents = diff
                if diff > 0 {
                    savingsPct = Int((Double(diff) * 100.0 / Double(ref)).rounded())
                }
            }

            return ComparisonOffer(
                rank: idx + 1,
                sellerName: offer.seller,
                priceCents: offer.priceCents,
                currency: offer.currency,
                savingsPercentVsTracked: savingsPct,
                savingsCentsVsTracked: savingsCents,
                offerPageUrl: offer.url
            )
        }
    }

    // MARK: - Individual Retailer Fetchers

    private func fetchAmazonStoreOffer(
        domain: String,
        displayName: String,
        asin: String
    ) async -> RawOffer? {
        let urlString = "https://www.\(domain)/dp/\(asin)"
        guard let url = URL(string: urlString) else { return nil }
        let provider = shops.resolve(for: url)
        let res = await provider.fetchProduct(url: url)
        guard res.isSuccess, let price = res.currentPriceCents, price > 0 else {
            return nil
        }
        return (seller: displayName, priceCents: price, currency: res.currency, url: urlString)
    }

    private func fetchAlternateOffer(query: String) async -> RawOffer? {
        let encoded = Self.encodeQueryComponent(query)
        let searchUrl = "https://www.alternate.de/listing.xhtml?q=\(encoded)"
        guard let html = await getHtml(urlString: searchUrl, acceptLanguage: "de-DE,de;q=0.9,en;q=0.8") else {
            return nil
        }

        // Match first productBox anchor card
        guard let cardMatch = Self.firstMatch(
            pattern: #"<a[^>]+class\s*=\s*["'][^"']*productBox[^"']*["'][^>]*>(.*?)</a>"#,
            in: html,
            group: 0
        ) else {
            return nil
        }

        guard let priceRaw = Self.firstMatch(
            pattern: #"class\s*=\s*["'][^"']*\bprice\b[^"']*["'][^>]*>(.*?)</"#,
            in: cardMatch
        ),
        let priceCents = PriceParser.tryParseToCents(HtmlEntityDecoder.stripTags(priceRaw)),
        priceCents > 0 else {
            return nil
        }

        var offerUrl = searchUrl
        if let href = Self.firstMatch(pattern: #"href\s*=\s*["']([^"']+)["']"#, in: cardMatch) {
            let decodedHref = HtmlEntityDecoder.decode(href).trimmingCharacters(in: .whitespacesAndNewlines)
            if let base = URL(string: "https://www.alternate.de"),
               let abs = URL(string: decodedHref, relativeTo: base)?.absoluteURL {
                offerUrl = abs.absoluteString
            }
        }

        return (seller: "Alternate.de", priceCents: priceCents, currency: "EUR", url: offerUrl)
    }

    private func fetchAnniSiOffer(query: String) async -> RawOffer? {
        let encoded = Self.encodeQueryComponent(query)
        let searchUrl = "https://www.anni.si/iskanje?s=\(encoded)"
        guard let html = await getHtml(urlString: searchUrl, acceptLanguage: "sl-SI,sl;q=0.9,en;q=0.8") else {
            return nil
        }

        var productUrlString: String?
        let scripts = Self.allMatches(
            pattern: #"<script[^>]+type\s*=\s*["']application/ld\+json["'][^>]*>(.*?)</script>"#,
            in: html
        )
        for rawScript in scripts {
            let trimmed = rawScript.trimmingCharacters(in: .whitespacesAndNewlines)
            guard trimmed.range(of: "ItemList", options: .caseInsensitive) != nil,
                  let data = trimmed.data(using: .utf8),
                  let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
                  let items = json["itemListElement"] as? [[String: Any]] else {
                continue
            }
            for item in items {
                if let urlStr = item["url"] as? String {
                    let clean = urlStr.trimmingCharacters(in: .whitespacesAndNewlines)
                    if !clean.isEmpty {
                        productUrlString = clean
                        break
                    }
                }
            }
            if productUrlString != nil { break }
        }

        guard let finalUrlString = productUrlString,
              let productURL = URL(string: finalUrlString) else {
            return nil
        }

        let fetched = await shops.fallback.fetchProduct(url: productURL)
        guard fetched.isSuccess, let price = fetched.currentPriceCents, price > 0 else {
            return nil
        }
        return (seller: "Anni.si", priceCents: price, currency: fetched.currency, url: finalUrlString)
    }

    private func fetchHarveyNormanSiOffer(query: String) async -> RawOffer? {
        let encoded = Self.encodeQueryComponent(query)
        let searchUrl = "https://www.harveynorman.si/catalogsearch/result/?q=\(encoded)"
        guard let html = await getHtml(urlString: searchUrl, acceptLanguage: "sl-SI,sl;q=0.9,en;q=0.8") else {
            return nil
        }

        guard let card = Self.firstMatch(
            pattern: #"<(?:li|div|article)[^>]+class\s*=\s*["'][^"']*\bproduct-item\b[^"']*["'][^>]*>(.*?)</(?:li|div|article)>"#,
            in: html
        ) else {
            return nil
        }

        let priceRaw = Self.firstMatch(pattern: #"data-price-amount\s*=\s*["']([^"']+)["']"#, in: card)
            ?? Self.firstMatch(pattern: #"class\s*=\s*["'][^"']*\bprice\b[^"']*["'][^>]*>(.*?)</"#, in: card).map { HtmlEntityDecoder.stripTags($0) }

        guard let priceCents = PriceParser.tryParseToCents(priceRaw), priceCents > 0 else {
            return nil
        }

        let offerUrl = Self.firstMatch(
            pattern: #"<a[^>]+class\s*=\s*["'][^"']*product-item-link[^"']*["'][^>]+href\s*=\s*["']([^"']+)["']"#,
            in: card
        ).map { HtmlEntityDecoder.decode($0).trimmingCharacters(in: .whitespacesAndNewlines) } ?? searchUrl

        return (seller: "HarveyNorman.si", priceCents: priceCents, currency: "EUR", url: offerUrl)
    }

    // MARK: - Helpers

    private func getHtml(urlString: String, acceptLanguage: String) async -> String? {
        guard let url = URL(string: urlString) else { return nil }
        var req = URLRequest(url: url, timeoutInterval: 8)
        req.httpMethod = "GET"
        req.setValue(Self.userAgent, forHTTPHeaderField: "User-Agent")
        req.setValue("text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8", forHTTPHeaderField: "Accept")
        req.setValue(acceptLanguage, forHTTPHeaderField: "Accept-Language")

        do {
            let (data, response) = try await session.data(for: req)
            if let http = response as? HTTPURLResponse, !(200...299).contains(http.statusCode) {
                return nil
            }
            return String(data: data, encoding: .utf8) ?? String(data: data, encoding: .isoLatin1)
        } catch {
            return nil
        }
    }

    private static func isValidAsin(_ raw: String) -> Bool {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.count == 10 else { return false }
        return trimmed.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber) }
    }

    private static func encodeQueryComponent(_ value: String) -> String {
        var allowed = CharacterSet.alphanumerics
        allowed.insert(charactersIn: "-._~")
        return value.addingPercentEncoding(withAllowedCharacters: allowed) ?? value
    }

    private static func firstMatch(
        pattern: String,
        in text: String,
        options: NSRegularExpression.Options = [.caseInsensitive, .dotMatchesLineSeparators],
        group: Int = 1
    ) -> String? {
        guard let regex = try? NSRegularExpression(pattern: pattern, options: options),
              let match = regex.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)),
              match.numberOfRanges > group,
              let range = Range(match.range(at: group), in: text) else {
            return nil
        }
        return String(text[range])
    }

    private static func allMatches(
        pattern: String,
        in text: String,
        options: NSRegularExpression.Options = [.caseInsensitive, .dotMatchesLineSeparators],
        group: Int = 1
    ) -> [String] {
        guard let regex = try? NSRegularExpression(pattern: pattern, options: options) else {
            return []
        }
        return regex.matches(in: text, range: NSRange(text.startIndex..., in: text)).compactMap { match in
            guard match.numberOfRanges > group,
                  let range = Range(match.range(at: group), in: text) else {
                return nil
            }
            return String(text[range])
        }
    }
}
