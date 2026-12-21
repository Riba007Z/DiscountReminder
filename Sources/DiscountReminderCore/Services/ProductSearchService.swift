import Foundation

public final class ProductSearchService: @unchecked Sendable {
    private static let accessoryMarkers: [String] = [
        "für ", "fuer ", "for ", "compatible", "kompatibel",
        "tasche", "skitasche", "bag", "case", "cover", "hülle", "huelle",
        "kabel", "cable", "ersatz", "replacement", "adapter",
        "protector", "schutz", "folie", "sleeve", "pouch", "etui", "zubehör", "accessory"
    ]

    private static let nonShopDomains: [String] = [
        "youtube.com", "youtu.be", "reddit.com", "wikipedia.org", "facebook.com",
        "instagram.com", "tiktok.com", "twitter.com", "x.com", "pinterest.com",
        "quora.com", "medium.com", "head-fi.org", "audiosciencereview.com",
        "skiessentials.com/chairlift-chat", "blisterreview.com", "switchbacktravel.com"
    ]

    private static let queryNoiseWords: Set<String> = [
        "official", "original", "neu", "new", "sale", "free", "shipping",
        "kostenloser", "versand", "inkl", "mwst", "ovp", "garantie",
        "warranty", "online", "shop", "buy", "kaufen", "price", "preis",
        "deal", "discount", "rabatt"
    ]

    private static let shippingMarkers: [String] = [
        "dostav", "poštnin", "postnin", "versand", "shipping"
    ]

    private static let urlQueryValueAllowed: CharacterSet = {
        CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")
    }()

    private static let domainLikeRegex = makeRegex(
        #"^[a-z0-9\-]+(\.[a-z0-9\-]+)+(/.*)?$"#,
        options: [.caseInsensitive]
    )
    private static let tokenRegex = makeRegex(#"[a-z0-9]+"#, options: [.caseInsensitive])
    private static let whitespaceRegex = makeRegex(#"\s+"#)
    private static let wholeEuroPriceRegex = makeRegex(#"(\d{1,3}(?:\.\d{3})*|\d{1,5})\s*€"#)
    private static let embeddedPriceRegex = makeRegex(
        #"(?:(?:€|\$|£|EUR|USD|GBP)\s*(\d{1,3}(?:[.,\u00A0\u202F]\d{3})*(?:[.,]\d{1,2})?|\d+(?:[.,]\d{1,2})?)|(?<!\d)(\d{1,3}(?:[.,\u00A0\u202F]\d{3})*(?:[.,]\d{1,2})?|\d+(?:[.,]\d{1,2})?)\s*(?:€|\$|£|EUR|USD|GBP))"#,
        options: [.caseInsensitive]
    )
    private static let purePriceRegex = makeRegex(
        #"^\s*(?:€|\$|£|EUR|USD|GBP)?\s*\d{1,3}(?:[.,\s\u00A0\u202F]\d{3})*(?:[.,]\d{1,2})?\s*(?:€|\$|£|EUR|USD|GBP)?\s*$|^\s*(?:€|\$|£|EUR|USD|GBP)?\s*\d+(?:[.,]\d{1,2})?\s*(?:€|\$|£|EUR|USD|GBP)?\s*$"#,
        options: [.caseInsensitive]
    )
    private static let uddgRegex = makeRegex(#"uddg=([^&]+)"#, options: [.caseInsensitive])

    private static let amazonCardStartRegex = makeRegex(
        #"<div\b[^>]*>"#,
        options: [.caseInsensitive]
    )
    private static let dataAsinRegex = makeRegex(
        #"data-asin\s*=\s*["']([A-Za-z0-9]{10})["']"#,
        options: [.caseInsensitive]
    )
    private static let amazonTitleSpanRegex = makeRegex(
        #"<h2\b[^>]*>[\s\S]*?<span\b[^>]*>([\s\S]*?)</span>"#,
        options: [.caseInsensitive]
    )
    private static let amazonTitleH2Regex = makeRegex(
        #"<h2\b[^>]*>([\s\S]*?)</h2>"#,
        options: [.caseInsensitive]
    )
    private static let amazonOffscreenPriceRegex = makeRegex(
        #"class\s*=\s*["'][^"']*\ba-offscreen\b[^"']*["'][^>]*>([\s\S]*?)</span"#,
        options: [.caseInsensitive]
    )
    private static let amazonWholePriceRegex = makeRegex(
        #"class\s*=\s*["'][^"']*\ba-price-whole\b[^"']*["'][^>]*>([\s\S]*?)</span"#,
        options: [.caseInsensitive]
    )
    private static let amazonFracPriceRegex = makeRegex(
        #"class\s*=\s*["'][^"']*\ba-price-fraction\b[^"']*["'][^>]*>([\s\S]*?)</span"#,
        options: [.caseInsensitive]
    )
    private static let imgTagRegex = makeRegex(#"<img\b[^>]*>"#, options: [.caseInsensitive])
    private static let anchorTagRegex = makeRegex(
        #"<a\b([^>]*)>([\s\S]*?)</a>"#,
        options: [.caseInsensitive]
    )
    private static let scriptNextDataRegex = makeRegex(
        #"<script\b[^>]*id\s*=\s*["']__NEXT_DATA__["'][^>]*>([\s\S]*?)</script>"#,
        options: [.caseInsensitive]
    )
    private static let scriptLdJsonRegex = makeRegex(
        #"<script\b[^>]*type\s*=\s*["']application/ld\+json["'][^>]*>([\s\S]*?)</script>"#,
        options: [.caseInsensitive]
    )
    private static let articleTagRegex = makeRegex(
        #"<article\b([^>]*)>([\s\S]*?)</article>"#,
        options: [.caseInsensitive]
    )
    private static let headingOrTitleRegex = makeRegex(
        #"<(?:h2|h3)\b[^>]*>([\s\S]*?)</(?:h2|h3)>"#,
        options: [.caseInsensitive]
    )
    private static let classTitleElementRegex = makeRegex(
        #"<[a-z0-9]+\b[^>]*class\s*=\s*["'][^"']*(?:product--title|product-title|product-name|ellipsis|\btitle\b)[^"']*["'][^>]*>([\s\S]*?)</[a-z0-9]+>"#,
        options: [.caseInsensitive]
    )
    private static let classPriceElementRegex = makeRegex(
        #"<[a-z0-9]+\b[^>]*class\s*=\s*["'][^"']*\bprice\b[^"']*["'][^>]*>([\s\S]*?)</[a-z0-9]+>"#,
        options: [.caseInsensitive]
    )
    private static let dataPriceAmountRegex = makeRegex(
        #"data-price-amount\s*=\s*["']([^"']+)["']"#,
        options: [.caseInsensitive]
    )

    private let session: URLSession

    public init(session: URLSession = .shared) {
        self.session = session
    }

    // MARK: - Public Utility API

    public static func isLikelyURL(_ input: String?) -> Bool {
        guard let input else { return false }
        let trimmed = input.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.isEmpty || trimmed.contains(" ") {
            return false
        }

        let lower = trimmed.lowercased()
        if lower.hasPrefix("http://") || lower.hasPrefix("https://") || lower.hasPrefix("www.") {
            return true
        }

        return matches(domainLikeRegex, in: trimmed)
    }

    public static func scoreTitleMatch(query: String, candidateTitle: String) -> Double {
        let trimmedQuery = query.trimmingCharacters(in: .whitespacesAndNewlines)
        let trimmedTitle = candidateTitle.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmedQuery.isEmpty || trimmedTitle.isEmpty {
            return 0.0
        }

        let queryTokens = tokenize(trimmedQuery)
        if queryTokens.isEmpty {
            return 0.0
        }

        let queryLower = trimmedQuery.lowercased()
        let titleLower = trimmedTitle.lowercased()
        let titleTokens = tokenize(trimmedTitle)
        let titleSet = Set(titleTokens)

        var matched = 0.0
        for token in queryTokens {
            if titleSet.contains(token) {
                matched += 1.0
            } else if titleLower.contains(token) {
                matched += 0.80
            } else if token.count >= 5 && titleTokens.contains(where: {
                $0.count >= 4 && levenshteinDistance(token, $0) <= maxFuzzyDistance(token.count)
            }) {
                // Typo tolerance (e.g. "tuether" -> "truthear", "plalymaker" -> "playmaker")
                matched += 0.85
            }
        }

        var score = matched / Double(queryTokens.count)

        // Strong relevancy bonus when the product title starts with the searched brand/model
        if let firstTitleToken = titleTokens.first, let firstQueryToken = queryTokens.first {
            let startsExact = firstTitleToken == firstQueryToken
            let startsFuzzy = firstQueryToken.count >= 5
                && levenshteinDistance(firstQueryToken, firstTitleToken) <= maxFuzzyDistance(firstQueryToken.count)
            if startsExact || startsFuzzy {
                score += 0.25
            }
        }

        // Penalize accessories (bags, cases, cables, covers, "für <item>") unless the user asked for one
        let isAccessory = accessoryMarkers.contains { marker in
            let trimmedMarker = marker.trimmingCharacters(in: .whitespaces)
            return titleLower.contains(marker) && !queryLower.contains(trimmedMarker)
        }

        if isAccessory {
            score -= 0.65
        }

        return score
    }

    public static func buildSearchQuery(from title: String) -> String {
        let trimmed = title.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return "" }

        // Stop at typical spec separators (",", "|", "–", "—", " - ")
        var head = trimmed
        for separator in [",", "|", "–", "—", " - "] {
            if let range = head.range(of: separator) {
                let prefix = String(head[..<range.lowerBound]).trimmingCharacters(in: .whitespacesAndNewlines)
                if !prefix.isEmpty {
                    head = prefix
                }
            }
        }

        let collapsed = collapseWhitespace(head)
        let rawWords = collapsed.split(separator: " ").map(String.init).filter { !$0.isEmpty }
        guard !rawWords.isEmpty else { return "" }

        let cleanedWords = rawWords.filter { word in
            let normalized = word.lowercased().trimmingCharacters(in: CharacterSet.alphanumerics.inverted)
            return !normalized.isEmpty && !queryNoiseWords.contains(normalized)
        }

        let chosen = cleanedWords.isEmpty ? rawWords : cleanedWords
        return chosen.prefix(6).joined(separator: " ")
    }

    public static func buildUsedMarketplaceLinks(query: String) -> [QuickSearchLink] {
        let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines)
        let encoded = encodeQueryValue(trimmed)
        let tokenSlug = tokenize(trimmed).joined(separator: "-")
        let slug = tokenSlug.isEmpty ? encoded : tokenSlug

        return [
            QuickSearchLink(label: "Bolha.com", url: "https://www.bolha.com/?ctl=search_ads&keywords=\(encoded)"),
            QuickSearchLink(label: "eBay Used (DE)", url: "https://www.ebay.de/sch/i.html?_nkw=\(encoded)&LH_ItemCondition=3000"),
            QuickSearchLink(label: "eBay Used (.com)", url: "https://www.ebay.com/sch/i.html?_nkw=\(encoded)&LH_ItemCondition=3000"),
            QuickSearchLink(label: "Vinted", url: "https://www.vinted.si/catalog?search_text=\(encoded)"),
            QuickSearchLink(label: "Willhaben.at", url: "https://www.willhaben.at/iad/kaufen-und-verkaufen/marktplatz?keyword=\(encoded)"),
            QuickSearchLink(label: "Kleinanzeigen.de", url: "https://www.kleinanzeigen.de/s-\(slug)/k0")
        ]
    }

    public static func sort(_ candidates: [ProductSearchCandidate], by option: SearchSortOption) -> [ProductSearchCandidate] {
        switch option {
        case .relevance:
            return candidates.sorted { lhs, rhs in
                let lhsTier = lhs.relevanceScore >= 0.70 ? 0 : 1
                let rhsTier = rhs.relevanceScore >= 0.70 ? 0 : 1
                if lhsTier != rhsTier { return lhsTier < rhsTier }

                let lhsPrice = effectiveSortPrice(lhs)
                let rhsPrice = effectiveSortPrice(rhs)
                if lhsPrice != rhsPrice { return lhsPrice < rhsPrice }

                let lhsRounded = (lhs.relevanceScore * 100.0).rounded() / 100.0
                let rhsRounded = (rhs.relevanceScore * 100.0).rounded() / 100.0
                if lhsRounded != rhsRounded { return lhsRounded > rhsRounded }

                return lhs.title.localizedCaseInsensitiveCompare(rhs.title) == .orderedAscending
            }

        case .priceLowToHigh:
            return candidates.sorted { lhs, rhs in
                switch (lhs.priceCents, rhs.priceCents) {
                case let (lp?, rp?):
                    let lEur = CurrencyFormatter.toApproxEurCents(lp, currency: lhs.currency)
                    let rEur = CurrencyFormatter.toApproxEurCents(rp, currency: rhs.currency)
                    if lEur != rEur { return lEur < rEur }
                    return lhs.relevanceScore > rhs.relevanceScore
                case (_?, nil):
                    return true
                case (nil, _?):
                    return false
                case (nil, nil):
                    return lhs.relevanceScore > rhs.relevanceScore
                }
            }

        case .priceHighToLow:
            return candidates.sorted { lhs, rhs in
                switch (lhs.priceCents, rhs.priceCents) {
                case let (lp?, rp?):
                    let lEur = CurrencyFormatter.toApproxEurCents(lp, currency: lhs.currency)
                    let rEur = CurrencyFormatter.toApproxEurCents(rp, currency: rhs.currency)
                    if lEur != rEur { return lEur > rEur }
                    return lhs.relevanceScore > rhs.relevanceScore
                case (_?, nil):
                    return true
                case (nil, _?):
                    return false
                case (nil, nil):
                    return lhs.relevanceScore > rhs.relevanceScore
                }
            }

        case .nameAsc:
            return candidates.sorted {
                $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending
            }

        case .nameDesc:
            return candidates.sorted {
                $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedDescending
            }
        }
    }

    // MARK: - Live Search

    public func searchByName(
        query: String,
        category: ProductCategory = .all,
        maxResults: Int = 5,
        verifiedStoresOnly: Bool = false
    ) async -> [ProductSearchCandidate] {
        let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return [] }

        let merged = await withTaskGroup(of: [ProductSearchCandidate].self, returning: [ProductSearchCandidate].self) { group in
            switch category {
            case .sports:
                group.addTask { await self.searchXspo(query: trimmed) }
                group.addTask { await self.searchBergzeit(query: trimmed) }
                group.addTask { await self.searchBlueTomato(query: trimmed) }
                group.addTask {
                    await self.searchShopifySuggest(
                        host: "www.skiessentials.com",
                        storeName: "skiessentials.com",
                        currency: "USD",
                        query: trimmed
                    )
                }
                group.addTask { await self.searchBilliger(query: trimmed) }
                if !verifiedStoresOnly {
                    group.addTask { await self.searchDuckDuckGo(searchQuery: "\(trimmed) buy", originalQuery: trimmed) }
                }

            case .audio:
                group.addTask {
                    await self.searchAmazonStore(
                        domain: "amazon.de",
                        currency: "EUR",
                        acceptLanguage: "de-DE,de;q=0.9,en;q=0.8",
                        query: trimmed
                    )
                }
                group.addTask {
                    await self.searchAmazonStore(
                        domain: "amazon.com",
                        currency: "USD",
                        acceptLanguage: "en-US,en;q=0.9",
                        query: trimmed
                    )
                }
                group.addTask {
                    await self.searchShopifySuggest(
                        host: "shenzhenaudio.com",
                        storeName: "shenzhenaudio.com",
                        currency: "USD",
                        query: trimmed
                    )
                }
                group.addTask {
                    await self.searchShopifySuggest(
                        host: "www.linsoul.com",
                        storeName: "linsoul.com",
                        currency: "USD",
                        query: trimmed
                    )
                }
                group.addTask { await self.searchThomann(query: trimmed) }
                group.addTask { await self.searchBilliger(query: trimmed) }
                if !verifiedStoresOnly {
                    group.addTask { await self.searchDuckDuckGo(searchQuery: "\(trimmed) buy", originalQuery: trimmed) }
                }

            case .tech, .gaming:
                group.addTask {
                    await self.searchAmazonStore(
                        domain: "amazon.de",
                        currency: "EUR",
                        acceptLanguage: "de-DE,de;q=0.9,en;q=0.8",
                        query: trimmed
                    )
                }
                group.addTask {
                    await self.searchAmazonStore(
                        domain: "amazon.com",
                        currency: "USD",
                        acceptLanguage: "en-US,en;q=0.9",
                        query: trimmed
                    )
                }
                group.addTask { await self.searchAlternate(query: trimmed) }
                group.addTask { await self.searchBilliger(query: trimmed) }
                group.addTask { await self.searchHarveyNorman(query: trimmed) }
                if !verifiedStoresOnly {
                    group.addTask { await self.searchDuckDuckGo(searchQuery: "\(trimmed) buy", originalQuery: trimmed) }
                }

            case .home:
                group.addTask {
                    await self.searchAmazonStore(
                        domain: "amazon.de",
                        currency: "EUR",
                        acceptLanguage: "de-DE,de;q=0.9,en;q=0.8",
                        query: trimmed
                    )
                }
                group.addTask {
                    await self.searchAmazonStore(
                        domain: "amazon.com",
                        currency: "USD",
                        acceptLanguage: "en-US,en;q=0.9",
                        query: trimmed
                    )
                }
                group.addTask { await self.searchBilliger(query: trimmed) }
                group.addTask { await self.searchHarveyNorman(query: trimmed) }
                if !verifiedStoresOnly {
                    group.addTask { await self.searchDuckDuckGo(searchQuery: "\(trimmed) buy", originalQuery: trimmed) }
                }

            case .fashion:
                group.addTask {
                    await self.searchAmazonStore(
                        domain: "amazon.de",
                        currency: "EUR",
                        acceptLanguage: "de-DE,de;q=0.9,en;q=0.8",
                        query: trimmed
                    )
                }
                group.addTask {
                    await self.searchAmazonStore(
                        domain: "amazon.com",
                        currency: "USD",
                        acceptLanguage: "en-US,en;q=0.9",
                        query: trimmed
                    )
                }
                group.addTask { await self.searchBlueTomato(query: trimmed) }
                group.addTask { await self.searchBilliger(query: trimmed) }
                if !verifiedStoresOnly {
                    group.addTask { await self.searchDuckDuckGo(searchQuery: "\(trimmed) buy", originalQuery: trimmed) }
                }

            case .all:
                group.addTask {
                    await self.searchAmazonStore(
                        domain: "amazon.de",
                        currency: "EUR",
                        acceptLanguage: "de-DE,de;q=0.9,en;q=0.8",
                        query: trimmed
                    )
                }
                group.addTask {
                    await self.searchAmazonStore(
                        domain: "amazon.com",
                        currency: "USD",
                        acceptLanguage: "en-US,en;q=0.9",
                        query: trimmed
                    )
                }
                group.addTask { await self.searchBilliger(query: trimmed) }
                group.addTask { await self.searchAlternate(query: trimmed) }
                if !verifiedStoresOnly {
                    group.addTask { await self.searchDuckDuckGo(searchQuery: "\(trimmed) buy", originalQuery: trimmed) }
                }
            }

            var collected: [ProductSearchCandidate] = []
            for await batch in group {
                collected.append(contentsOf: batch)
            }
            return collected
        }

        return Self.deduplicateAndRank(merged, maxResults: maxResults)
    }

    public func searchUsedByName(query: String, maxResults: Int = 6) async -> [ProductSearchCandidate] {
        let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return [] }

        let merged = await withTaskGroup(of: [ProductSearchCandidate].self, returning: [ProductSearchCandidate].self) { group in
            group.addTask { await self.searchWillhaben(query: trimmed) }
            group.addTask { await self.searchKleinanzeigen(query: trimmed) }

            var collected: [ProductSearchCandidate] = []
            for await batch in group {
                collected.append(contentsOf: batch)
            }
            return collected
        }

        return Self.deduplicateAndRank(merged, maxResults: maxResults)
    }

    // MARK: - Store Fetchers

    private func searchWillhaben(query: String) async -> [ProductSearchCandidate] {
        let encoded = Self.encodeQueryValue(query)
        let urlString = "https://www.willhaben.at/iad/kaufen-und-verkaufen/marktplatz?keyword=\(encoded)"
        guard let html = await fetchText(urlString: urlString, acceptLanguage: "de-AT,de;q=0.9,en;q=0.8", timeout: 7) else {
            return []
        }
        return Self.parseWillhabenSearchHtml(html, query: query)
    }

    private func searchKleinanzeigen(query: String) async -> [ProductSearchCandidate] {
        let slug = Self.tokenize(query).joined(separator: "-")
        guard !slug.isEmpty else { return [] }
        let urlString = "https://www.kleinanzeigen.de/s-\(slug)/k0"
        guard let html = await fetchText(urlString: urlString, acceptLanguage: "de-DE,de;q=0.9,en;q=0.8", timeout: 7) else {
            return []
        }
        return Self.parseKleinanzeigenSearchHtml(html, query: query)
    }

    private func searchAmazonStore(
        domain: String,
        currency: String,
        acceptLanguage: String,
        query: String
    ) async -> [ProductSearchCandidate] {
        let encoded = Self.encodeQueryValue(query)
        let urlString = "https://www.\(domain)/s?k=\(encoded)"
        guard let html = await fetchText(urlString: urlString, acceptLanguage: acceptLanguage, timeout: 7) else {
            return []
        }
        return Self.parseAmazonSearchHtml(html, query: query, domain: domain, currency: currency)
    }

    private func searchShopifySuggest(
        host: String,
        storeName: String,
        currency: String,
        query: String
    ) async -> [ProductSearchCandidate] {
        let encoded = Self.encodeQueryValue(query)
        let urlString = "https://\(host)/search/suggest.json?q=\(encoded)&resources[type]=product&resources[limit]=10"
        guard let jsonText = await fetchText(urlString: urlString, acceptLanguage: "en-US,en;q=0.9", timeout: 6) else {
            return []
        }
        return Self.parseShopifySuggestJson(
            jsonText,
            host: host,
            storeName: storeName,
            currency: currency,
            query: query
        )
    }

    private func searchBilliger(query: String) async -> [ProductSearchCandidate] {
        let encoded = Self.encodeQueryValue(query)
        let urlString = "https://www.billiger.de/search?searchstring=\(encoded)"
        guard let html = await fetchText(urlString: urlString, acceptLanguage: "de-DE,de;q=0.9,en;q=0.8", timeout: 7) else {
            return []
        }
        return Self.parseBilligerSearchHtml(html, query: query)
    }

    private func searchAlternate(query: String) async -> [ProductSearchCandidate] {
        let encoded = Self.encodeQueryValue(query)
        let urlString = "https://www.alternate.de/listing.xhtml?q=\(encoded)"
        guard let html = await fetchText(urlString: urlString, acceptLanguage: "de-DE,de;q=0.9,en;q=0.8", timeout: 6) else {
            return []
        }
        return Self.parseAlternateSearchHtml(html, query: query)
    }

    private func searchHarveyNorman(query: String) async -> [ProductSearchCandidate] {
        let encoded = Self.encodeQueryValue(query)
        let urlString = "https://www.harveynorman.si/catalogsearch/result/?q=\(encoded)"
        guard let html = await fetchText(urlString: urlString, acceptLanguage: "sl-SI,sl;q=0.9,en;q=0.8", timeout: 6) else {
            return []
        }
        return Self.parseHarveyNormanSearchHtml(html, query: query)
    }

    private func searchXspo(query: String) async -> [ProductSearchCandidate] {
        let encoded = Self.encodeQueryValue(query)
        let urlString = "https://www.xspo.de/search?sSearch=\(encoded)"
        guard let html = await fetchText(urlString: urlString, acceptLanguage: "de-DE,de;q=0.9,en;q=0.8", timeout: 7),
              let baseURL = URL(string: "https://www.xspo.de") else {
            return []
        }
        return Self.parseGenericProductCards(
            html,
            baseURL: baseURL,
            storeName: "xspo.de",
            query: query,
            cardClassMarkers: ["product--box", "product-box"]
        )
    }

    private func searchBergzeit(query: String) async -> [ProductSearchCandidate] {
        let encoded = Self.encodeQueryValue(query)
        let urlString = "https://www.bergzeit.de/search/?q=\(encoded)"
        guard let html = await fetchText(urlString: urlString, acceptLanguage: "de-DE,de;q=0.9,en;q=0.8", timeout: 7),
              let baseURL = URL(string: "https://www.bergzeit.de") else {
            return []
        }
        return Self.parseGenericProductCards(
            html,
            baseURL: baseURL,
            storeName: "bergzeit.de",
            query: query,
            cardClassMarkers: ["product-tile", "product"]
        )
    }

    private func searchBlueTomato(query: String) async -> [ProductSearchCandidate] {
        let encoded = Self.encodeQueryValue(query)
        let urlString = "https://www.blue-tomato.com/en-GB/products/?q=\(encoded)"
        guard let html = await fetchText(urlString: urlString, acceptLanguage: "en-GB,en;q=0.9,de;q=0.8", timeout: 7),
              let baseURL = URL(string: "https://www.blue-tomato.com") else {
            return []
        }
        return Self.parseGenericProductCards(
            html,
            baseURL: baseURL,
            storeName: "blue-tomato.com",
            query: query,
            cardClassMarkers: ["productcell", "product-item"]
        )
    }

    private func searchThomann(query: String) async -> [ProductSearchCandidate] {
        let encoded = Self.encodeQueryValue(query)
        let urlString = "https://www.thomann.de/intl/search_dir.html?sw=\(encoded)"
        guard let html = await fetchText(urlString: urlString, acceptLanguage: "en-US,en;q=0.9,de;q=0.8", timeout: 7),
              let baseURL = URL(string: "https://www.thomann.de") else {
            return []
        }
        return Self.parseGenericProductCards(
            html,
            baseURL: baseURL,
            storeName: "thomann.de",
            query: query,
            cardClassMarkers: ["fx-product-list-entry", "product"]
        )
    }

    private func searchDuckDuckGo(searchQuery: String, originalQuery: String) async -> [ProductSearchCandidate] {
        let encoded = Self.encodeQueryValue(searchQuery)
        let urlString = "https://html.duckduckgo.com/html/?q=\(encoded)"
        guard let html = await fetchText(urlString: urlString, acceptLanguage: "en-US,en;q=0.9,de;q=0.8", timeout: 7) else {
            return []
        }
        return Self.parseDuckDuckGoHtml(html, originalQuery: originalQuery)
    }

    private func fetchText(urlString: String, acceptLanguage: String, timeout: TimeInterval) async -> String? {
        guard let url = URL(string: urlString) else { return nil }
        var request = URLRequest(url: url, timeoutInterval: timeout)
        request.httpMethod = "GET"
        request.setValue(
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
            forHTTPHeaderField: "User-Agent"
        )
        request.setValue(
            "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
            forHTTPHeaderField: "Accept"
        )
        request.setValue(acceptLanguage, forHTTPHeaderField: "Accept-Language")

        do {
            let (data, response) = try await session.data(for: request)
            guard let http = response as? HTTPURLResponse, (200...299).contains(http.statusCode) else {
                return nil
            }
            return String(data: data, encoding: .utf8)
                ?? String(data: data, encoding: .isoLatin1)
        } catch {
            return nil
        }
    }

    // MARK: - Parsers

    public static func parseAmazonSearchHtml(
        _ html: String,
        query: String,
        domain: String = "amazon.de",
        currency: String = "EUR"
    ) -> [ProductSearchCandidate] {
        guard !html.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return [] }
        let lower = html.lowercased()
        if lower.contains("/errors/validatecaptcha") || lower.contains("captchacharacters") {
            return []
        }

        let cardRanges = matchRanges(amazonCardStartRegex, in: html).filter { range in
            let tag = String(html[range]).lowercased()
            return tag.contains("s-search-result") && tag.contains("data-asin")
        }
        guard !cardRanges.isEmpty else { return [] }

        var candidates: [ProductSearchCandidate] = []
        var seenAsins: Set<String> = []

        for (index, startRange) in cardRanges.enumerated() {
            let openingTag = String(html[startRange])
            guard let asin = firstCaptureGroup(dataAsinRegex, in: openingTag)?.trimmingCharacters(in: .whitespacesAndNewlines),
                  asin.count == 10 else {
                continue
            }

            let asinUpper = asin.uppercased()
            guard seenAsins.insert(asinUpper).inserted else { continue }

            let endBound: String.Index
            if index + 1 < cardRanges.count {
                endBound = cardRanges[index + 1].lowerBound
            } else {
                endBound = html.endIndex
            }
            let cardHtml = String(html[startRange.lowerBound..<endBound])

            let rawTitle = firstCaptureGroup(amazonTitleSpanRegex, in: cardHtml)
                ?? firstCaptureGroup(amazonTitleH2Regex, in: cardHtml)
            guard let rawTitle else { continue }
            let title = HtmlEntityDecoder.stripTags(rawTitle)
            guard !title.isEmpty else { continue }

            var priceCents: Int?
            for offscreen in allCaptureGroups(amazonOffscreenPriceRegex, in: cardHtml) {
                let decoded = HtmlEntityDecoder.stripTags(offscreen)
                if let parsed = tryParseFlexiblePriceToCents(decoded) {
                    priceCents = parsed
                    break
                }
            }

            if priceCents == nil {
                if let wholeRaw = firstCaptureGroup(amazonWholePriceRegex, in: cardHtml) {
                    let whole = HtmlEntityDecoder.stripTags(wholeRaw)
                        .trimmingCharacters(in: CharacterSet(charactersIn: ",. "))
                    if !whole.isEmpty {
                        let fracRaw = firstCaptureGroup(amazonFracPriceRegex, in: cardHtml)
                        let frac = fracRaw.map { HtmlEntityDecoder.stripTags($0) } ?? ""
                        let combined = frac.isEmpty ? whole : "\(whole).\(frac)"
                        priceCents = tryParseFlexiblePriceToCents(combined)
                    }
                }
            }

            guard let priceCents else { continue }

            let imageUrl = extractImageURL(from: cardHtml, preferredClassMarker: "s-image")
            let score = scoreTitleMatch(query: query, candidateTitle: title)

            candidates.append(ProductSearchCandidate(
                title: title,
                url: "https://www.\(domain)/dp/\(asinUpper)",
                storeName: domain,
                imageUrl: imageUrl,
                priceCents: priceCents,
                currency: currency,
                relevanceScore: score,
                isUsed: false
            ))
        }

        return deduplicateAndRank(candidates, maxResults: 100)
    }

    public static func parseShopifySuggestJson(
        _ jsonText: String,
        host: String,
        storeName: String,
        currency: String,
        query: String
    ) -> [ProductSearchCandidate] {
        guard let data = jsonText.data(using: .utf8),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let resources = root["resources"] as? [String: Any],
              let results = resources["results"] as? [String: Any],
              let products = results["products"] as? [[String: Any]] else {
            return []
        }

        let baseURL = URL(string: "https://\(host)")
        var candidates: [ProductSearchCandidate] = []

        for product in products {
            guard let title = (product["title"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines),
                  !title.isEmpty,
                  let relURL = (product["url"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines),
                  !relURL.isEmpty else {
                continue
            }

            let priceRaw: String?
            if let str = product["price"] as? String {
                priceRaw = str
            } else if let num = product["price"] as? NSNumber {
                priceRaw = num.stringValue
            } else {
                priceRaw = nil
            }

            guard let priceCents = tryParseFlexiblePriceToCents(priceRaw) else { continue }

            let absURL: String
            if let baseURL, let resolved = URL(string: relURL, relativeTo: baseURL)?.absoluteString {
                absURL = resolved
            } else if relURL.lowercased().hasPrefix("http") {
                absURL = relURL
            } else {
                absURL = "https://\(host)\(relURL)"
            }

            let imageRaw = (product["image"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines)
            let imageUrl = (imageRaw?.isEmpty == false) ? imageRaw : nil

            candidates.append(ProductSearchCandidate(
                title: title,
                url: absURL,
                storeName: storeName,
                imageUrl: imageUrl,
                priceCents: priceCents,
                currency: currency,
                relevanceScore: scoreTitleMatch(query: query, candidateTitle: title),
                isUsed: false
            ))
        }

        return candidates
    }

    public static func parseBilligerSearchHtml(_ html: String, query: String) -> [ProductSearchCandidate] {
        guard !html.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return [] }
        let matches = regexMatches(anchorTagRegex, in: html)
        guard !matches.isEmpty else { return [] }

        var candidates: [ProductSearchCandidate] = []
        var seenPaths: Set<String> = []

        for (index, match) in matches.enumerated() {
            guard match.numberOfRanges >= 3,
                  let fullRange = Range(match.range, in: html),
                  let attrRange = Range(match.range(at: 1), in: html),
                  let innerRange = Range(match.range(at: 2), in: html) else {
                continue
            }

            let attrs = String(html[attrRange])
            guard let href = extractAttribute("href", from: attrs),
                  href.lowercased().contains("/pricelist/") else {
                continue
            }

            let path = stripQueryAndFragment(from: href)
            guard path.lowercased().hasPrefix("/pricelist/") else { continue }
            guard seenPaths.insert(path.lowercased()).inserted else { continue }

            let titleAttr = extractAttribute("title", from: attrs).map { HtmlEntityDecoder.decode($0).trimmingCharacters(in: .whitespacesAndNewlines) }
            let anchorText = HtmlEntityDecoder.stripTags(String(html[innerRange]))

            var title = (titleAttr?.isEmpty == false) ? (titleAttr ?? "") : anchorText
            if title.isEmpty || title.count < 4 || title.contains("€") {
                title = formatTitleFromBilligerSlug(path)
            }
            guard !title.isEmpty else { continue }

            let containerHtml = surroundingContainerSlice(
                in: html,
                around: fullRange,
                previousBoundary: index > 0 ? Range(matches[index - 1].range, in: html)?.upperBound : nil,
                nextBoundary: index + 1 < matches.count ? Range(matches[index + 1].range, in: html)?.lowerBound : nil
            )
            let containerText = HtmlEntityDecoder.stripTags(containerHtml)
            let priceCents = extractEmbeddedPriceCents(in: containerText)

            let rawImg = extractImageURL(from: containerHtml, preferredClassMarker: nil)
            let imageUrl = (rawImg?.lowercased().hasPrefix("http") == true) ? rawImg : nil

            candidates.append(ProductSearchCandidate(
                title: title,
                url: "https://www.billiger.de\(path)",
                storeName: "billiger.de",
                imageUrl: imageUrl,
                priceCents: priceCents,
                currency: "EUR",
                relevanceScore: scoreTitleMatch(query: query, candidateTitle: title),
                isUsed: false
            ))
        }

        return deduplicateAndRank(candidates, maxResults: 100)
    }

    public static func parseAlternateSearchHtml(_ html: String, query: String) -> [ProductSearchCandidate] {
        guard !html.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              let baseURL = URL(string: "https://www.alternate.de") else {
            return []
        }

        var results: [ProductSearchCandidate] = []
        for match in regexMatches(anchorTagRegex, in: html) {
            guard results.count < 6,
                  match.numberOfRanges >= 3,
                  let attrRange = Range(match.range(at: 1), in: html),
                  let innerRange = Range(match.range(at: 2), in: html) else {
                continue
            }

            let attrs = String(html[attrRange])
            guard hasClassToken("productbox", in: attrs) else { continue }

            let cardHtml = String(html[innerRange])
            guard let href = extractAttribute("href", from: attrs), !href.isEmpty else { continue }

            let rawTitle = firstCaptureGroup(classTitleElementRegex, in: cardHtml).map { HtmlEntityDecoder.stripTags($0) }
                ?? extractAttribute("title", from: attrs).map { HtmlEntityDecoder.decode($0).trimmingCharacters(in: .whitespacesAndNewlines) }
            guard let title = rawTitle, !title.isEmpty else { continue }

            let rawPrice = firstCaptureGroup(classPriceElementRegex, in: cardHtml).map { HtmlEntityDecoder.stripTags($0) }
            guard let priceCents = PriceParser.tryParseToCents(rawPrice) else { continue }

            let absURL = resolveURL(href, baseURL: baseURL)
            let imageUrl = extractImageURL(from: cardHtml, preferredClassMarker: nil)
                .map { resolveURL($0, baseURL: baseURL) }

            results.append(ProductSearchCandidate(
                title: title,
                url: absURL,
                storeName: "alternate.de",
                imageUrl: imageUrl,
                priceCents: priceCents,
                currency: "EUR",
                relevanceScore: scoreTitleMatch(query: query, candidateTitle: title),
                isUsed: false
            ))
        }

        return results
    }

    public static func parseHarveyNormanSearchHtml(_ html: String, query: String) -> [ProductSearchCandidate] {
        guard !html.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              let baseURL = URL(string: "https://www.harveynorman.si") else {
            return []
        }

        let cardBlocks = extractClassBlocks(in: html, classMarkers: ["product-item"], maxCount: 16)
        guard !cardBlocks.isEmpty else { return [] }

        var results: [ProductSearchCandidate] = []
        for cardHtml in cardBlocks {
            guard results.count < 6 else { break }

            var title: String?
            var href: String?
            for match in regexMatches(anchorTagRegex, in: cardHtml) {
                guard match.numberOfRanges >= 3,
                      let attrRange = Range(match.range(at: 1), in: cardHtml),
                      let innerRange = Range(match.range(at: 2), in: cardHtml) else {
                    continue
                }
                let attrs = String(cardHtml[attrRange])
                if hasClassToken("product-item-link", in: attrs) {
                    href = extractAttribute("href", from: attrs)
                    title = HtmlEntityDecoder.stripTags(String(cardHtml[innerRange]))
                    break
                }
            }

            guard let finalTitle = title, !finalTitle.isEmpty,
                  let finalHref = href, !finalHref.isEmpty else {
                continue
            }

            let priceRaw = firstCaptureGroup(dataPriceAmountRegex, in: cardHtml)
                ?? firstCaptureGroup(classPriceElementRegex, in: cardHtml).map { HtmlEntityDecoder.stripTags($0) }
            guard let priceCents = tryParseFlexiblePriceToCents(priceRaw) else { continue }

            let imageUrl = (extractImageURL(from: cardHtml, preferredClassMarker: "product-image-photo")
                ?? extractImageURL(from: cardHtml, preferredClassMarker: nil))
                .map { resolveURL($0, baseURL: baseURL) }

            results.append(ProductSearchCandidate(
                title: finalTitle,
                url: resolveURL(finalHref, baseURL: baseURL),
                storeName: "harveynorman.si",
                imageUrl: imageUrl,
                priceCents: priceCents,
                currency: "EUR",
                relevanceScore: scoreTitleMatch(query: query, candidateTitle: finalTitle),
                isUsed: false
            ))
        }

        return results
    }

    public static func parseGenericProductCards(
        _ html: String,
        baseURL: URL,
        storeName: String,
        query: String,
        cardClassMarkers: [String] = []
    ) -> [ProductSearchCandidate] {
        guard !html.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return [] }

        var cards: [String] = []
        if !cardClassMarkers.isEmpty {
            cards = extractClassBlocks(in: html, classMarkers: cardClassMarkers, maxCount: 20)
        }
        if cards.isEmpty {
            for match in regexMatches(articleTagRegex, in: html).prefix(20) {
                if let range = Range(match.range, in: html) {
                    cards.append(String(html[range]))
                }
            }
        }

        var results: [ProductSearchCandidate] = []
        for cardHtml in cards.prefix(20) {
            guard let firstAnchor = regexMatches(anchorTagRegex, in: cardHtml).first,
                  firstAnchor.numberOfRanges >= 3,
                  let attrRange = Range(firstAnchor.range(at: 1), in: cardHtml),
                  let innerRange = Range(firstAnchor.range(at: 2), in: cardHtml) else {
                continue
            }

            let attrs = String(cardHtml[attrRange])
            guard let href = extractAttribute("href", from: attrs), !href.isEmpty else { continue }
            let absURL = resolveURL(href, baseURL: baseURL)

            let titleCandidate = firstCaptureGroup(headingOrTitleRegex, in: cardHtml).map { HtmlEntityDecoder.stripTags($0) }
                ?? firstCaptureGroup(classTitleElementRegex, in: cardHtml).map { HtmlEntityDecoder.stripTags($0) }
                ?? extractAttribute("title", from: attrs).map { HtmlEntityDecoder.decode($0).trimmingCharacters(in: .whitespacesAndNewlines) }
                ?? HtmlEntityDecoder.stripTags(String(cardHtml[innerRange]))

            let title = titleCandidate
            guard title.count >= 4 else { continue }

            let plainText = HtmlEntityDecoder.stripTags(cardHtml)
            guard let priceCents = extractEmbeddedPriceCents(in: plainText) else { continue }

            let imageUrl = extractImageURL(from: cardHtml, preferredClassMarker: nil)
                .map { resolveURL($0, baseURL: baseURL) }

            results.append(ProductSearchCandidate(
                title: title,
                url: absURL,
                storeName: storeName,
                imageUrl: imageUrl,
                priceCents: priceCents,
                currency: "EUR",
                relevanceScore: scoreTitleMatch(query: query, candidateTitle: title),
                isUsed: false
            ))
        }

        return results
    }

    public static func parseDuckDuckGoHtml(_ html: String, originalQuery: String) -> [ProductSearchCandidate] {
        guard !html.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return [] }
        let matches = regexMatches(anchorTagRegex, in: html)
        guard !matches.isEmpty else { return [] }

        var results: [ProductSearchCandidate] = []
        var takenCount = 0

        for (index, match) in matches.enumerated() {
            guard takenCount < 10,
                  match.numberOfRanges >= 3,
                  let fullRange = Range(match.range, in: html),
                  let attrRange = Range(match.range(at: 1), in: html),
                  let innerRange = Range(match.range(at: 2), in: html) else {
                continue
            }

            let attrs = String(html[attrRange])
            let classVal = extractAttribute("class", from: attrs)?.lowercased() ?? ""
            guard classVal.contains("result__a") else { continue }
            takenCount += 1

            guard let rawHref = extractAttribute("href", from: attrs), !rawHref.isEmpty else { continue }
            let title = HtmlEntityDecoder.stripTags(String(html[innerRange]))
            guard !title.isEmpty else { continue }

            guard let targetURLString = unwrapDuckDuckGoURL(rawHref),
                  let targetURL = URL(string: targetURLString),
                  let rawHost = targetURL.host else {
                continue
            }

            let host = rawHost.lowercased().replacingOccurrences(of: "www.", with: "")
            let targetLower = targetURLString.lowercased()
            let isNonShop = nonShopDomains.contains { domain in
                let dLower = domain.lowercased()
                return host.contains(dLower) || targetLower.contains(dLower)
            }
            if isNonShop { continue }

            let snippetEnd: String.Index
            if index + 1 < matches.count, let nextRange = Range(matches[index + 1].range, in: html) {
                snippetEnd = min(nextRange.lowerBound, html.index(fullRange.upperBound, offsetBy: 900, limitedBy: html.endIndex) ?? html.endIndex)
            } else {
                snippetEnd = html.index(fullRange.upperBound, offsetBy: 900, limitedBy: html.endIndex) ?? html.endIndex
            }
            let snippetText = HtmlEntityDecoder.stripTags(String(html[fullRange.upperBound..<snippetEnd]))

            let priceCents = extractEmbeddedPriceCents(in: snippetText)
            let currency: String
            if snippetText.contains("$") && !snippetText.contains("€") {
                currency = "USD"
            } else if snippetText.contains("£") && !snippetText.contains("€") {
                currency = "GBP"
            } else {
                currency = "EUR"
            }

            var score = scoreTitleMatch(query: originalQuery, candidateTitle: title)
            let pathLower = targetURL.path.lowercased()
            if pathLower.contains("/products/") || pathLower.contains("/dp/") {
                score += 0.15
            }

            results.append(ProductSearchCandidate(
                title: title,
                url: targetURLString,
                storeName: host,
                imageUrl: nil,
                priceCents: priceCents,
                currency: currency,
                relevanceScore: score,
                isUsed: false
            ))
        }

        return results
    }

    public static func parseWillhabenSearchHtml(_ html: String, query: String) -> [ProductSearchCandidate] {
        guard !html.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              let nextData = firstCaptureGroup(scriptNextDataRegex, in: html),
              let data = nextData.data(using: .utf8),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let props = root["props"] as? [String: Any],
              let pageProps = props["pageProps"] as? [String: Any],
              let searchResult = pageProps["searchResult"] as? [String: Any],
              let listObj = searchResult["advertSummaryList"] as? [String: Any],
              let ads = listObj["advertSummary"] as? [[String: Any]] else {
            return []
        }

        var results: [ProductSearchCandidate] = []
        for ad in ads {
            var title = (ad["description"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines)
            let id = (ad["id"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines)
                ?? (ad["id"] as? NSNumber)?.stringValue

            var seoURL: String?
            var priceCents: Int?
            var location: String?

            if let attrsObj = ad["attributes"] as? [String: Any],
               let attrArr = attrsObj["attribute"] as? [[String: Any]] {
                for attr in attrArr {
                    guard let name = attr["name"] as? String,
                          let vals = attr["values"] as? [Any],
                          let firstAny = vals.first else {
                        continue
                    }

                    let firstVal: String?
                    if let s = firstAny as? String {
                        firstVal = s
                    } else if let n = firstAny as? NSNumber {
                        firstVal = n.stringValue
                    } else {
                        firstVal = nil
                    }
                    guard let firstVal, !firstVal.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                        continue
                    }

                    switch name.uppercased() {
                    case "SEO_URL":
                        seoURL = firstVal
                    case "PRICE/AMOUNT":
                        priceCents = tryParseFlexiblePriceToCents(firstVal)
                    case "LOCATION":
                        location = firstVal
                    case "HEADING":
                        if title == nil || title?.isEmpty == true {
                            title = firstVal.trimmingCharacters(in: .whitespacesAndNewlines)
                        }
                    default:
                        break
                    }
                }
            }

            guard let finalTitle = title, !finalTitle.isEmpty,
                  let finalPrice = priceCents, finalPrice > 0 else {
                continue
            }

            let adURL: String?
            if let seoURL, !seoURL.isEmpty {
                if seoURL.lowercased().hasPrefix("http") {
                    adURL = seoURL
                } else {
                    let trimmedPath = seoURL.drop(while: { $0 == "/" })
                    adURL = "https://www.willhaben.at/iad/\(trimmedPath)"
                }
            } else if let id, !id.isEmpty {
                adURL = "https://www.willhaben.at/iad/object?adId=\(id)"
            } else {
                adURL = nil
            }
            guard let finalURL = adURL else { continue }

            var imageUrl: String?
            if let imgListObj = ad["advertImageList"] as? [String: Any],
               let imgArr = imgListObj["advertImage"] as? [[String: Any]],
               let firstImg = imgArr.first {
                if let mainImg = firstImg["mainImageUrl"] as? String, !mainImg.isEmpty {
                    imageUrl = mainImg
                } else if let thumbImg = firstImg["thumbnailImageUrl"] as? String, !thumbImg.isEmpty {
                    imageUrl = thumbImg
                }
            }

            let storeLabel: String
            if let location, !location.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                storeLabel = "willhaben.at · \(location.trimmingCharacters(in: .whitespacesAndNewlines))"
            } else {
                storeLabel = "willhaben.at (used)"
            }

            results.append(ProductSearchCandidate(
                title: finalTitle,
                url: finalURL,
                storeName: storeLabel,
                imageUrl: imageUrl,
                priceCents: finalPrice,
                currency: "EUR",
                relevanceScore: scoreTitleMatch(query: query, candidateTitle: finalTitle),
                isUsed: true
            ))
        }

        return results
    }

    public static func parseKleinanzeigenSearchHtml(_ html: String, query: String) -> [ProductSearchCandidate] {
        guard !html.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              let baseURL = URL(string: "https://www.kleinanzeigen.de") else {
            return []
        }

        var results: [ProductSearchCandidate] = []
        var seenURLs: Set<String> = []

        for match in regexMatches(articleTagRegex, in: html) {
            guard match.numberOfRanges >= 3,
                  let attrRange = Range(match.range(at: 1), in: html),
                  let innerRange = Range(match.range(at: 2), in: html) else {
                continue
            }

            let attrs = String(html[attrRange])
            guard attrs.lowercased().contains("data-adid") else { continue }
            let cardHtml = String(html[innerRange])

            var href = extractAttribute("data-href", from: attrs)
            if href == nil || href?.isEmpty == true {
                for anchor in regexMatches(anchorTagRegex, in: cardHtml) {
                    if anchor.numberOfRanges >= 2,
                       let aAttrRange = Range(anchor.range(at: 1), in: cardHtml),
                       let aHref = extractAttribute("href", from: String(cardHtml[aAttrRange])),
                       aHref.contains("/s-anzeige/") {
                        href = aHref
                        break
                    }
                }
            }

            guard let finalHref = href, !finalHref.isEmpty else { continue }
            let absURL = resolveURL(finalHref, baseURL: baseURL)
            guard seenURLs.insert(absURL.lowercased()).inserted else { continue }

            var title: String?
            var imageUrl: String?

            if let ldJson = firstCaptureGroup(scriptLdJsonRegex, in: cardHtml),
               let jsonData = ldJson.data(using: .utf8),
               let obj = try? JSONSerialization.jsonObject(with: jsonData) as? [String: Any] {
                if let t = (obj["title"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines), !t.isEmpty {
                    title = t
                }
                if let img = (obj["contentUrl"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines), !img.isEmpty {
                    imageUrl = img
                }
            }

            if title == nil {
                title = firstCaptureGroup(headingOrTitleRegex, in: cardHtml).map { HtmlEntityDecoder.stripTags($0) }
                    ?? firstCaptureGroup(classTitleElementRegex, in: cardHtml).map { HtmlEntityDecoder.stripTags($0) }
            }
            if title == nil {
                for anchor in regexMatches(anchorTagRegex, in: cardHtml) {
                    if anchor.numberOfRanges >= 3,
                       let aAttrRange = Range(anchor.range(at: 1), in: cardHtml),
                       let aInnerRange = Range(anchor.range(at: 2), in: cardHtml),
                       let aHref = extractAttribute("href", from: String(cardHtml[aAttrRange])),
                       aHref.contains("/s-anzeige/") {
                        let candidate = HtmlEntityDecoder.stripTags(String(cardHtml[aInnerRange]))
                        if !candidate.isEmpty {
                            title = candidate
                            break
                        }
                    }
                }
            }

            if imageUrl == nil {
                imageUrl = extractImageURL(from: cardHtml, preferredClassMarker: nil)
            }

            guard let finalTitle = title, finalTitle.count >= 3 else { continue }

            let plainText = HtmlEntityDecoder.stripTags(cardHtml)
            let priceCents = extractEmbeddedPriceCents(in: plainText) ?? extractWholeEuroPriceCents(in: plainText)
            guard let finalPrice = priceCents, finalPrice > 0 else { continue }

            results.append(ProductSearchCandidate(
                title: finalTitle,
                url: absURL,
                storeName: "kleinanzeigen.de (used)",
                imageUrl: imageUrl,
                priceCents: finalPrice,
                currency: "EUR",
                relevanceScore: scoreTitleMatch(query: query, candidateTitle: finalTitle),
                isUsed: true
            ))
        }

        return results
    }

    // MARK: - Deduplication & Ranking

    public static func deduplicateAndRank(
        _ candidates: [ProductSearchCandidate],
        maxResults: Int = 6
    ) -> [ProductSearchCandidate] {
        let limit = max(1, min(100, maxResults))

        var groups: [String: [ProductSearchCandidate]] = [:]
        var keyOrder: [String] = []
        for candidate in candidates {
            let key = normalizeTitleKey(candidate.title)
            if groups[key] == nil {
                keyOrder.append(key)
                groups[key] = [candidate]
            } else {
                groups[key]?.append(candidate)
            }
        }

        var deduped: [ProductSearchCandidate] = []
        deduped.reserveCapacity(keyOrder.count)
        for key in keyOrder {
            guard let group = groups[key] else { continue }
            let best = group.min { lhs, rhs in
                let lp = effectiveSortPrice(lhs)
                let rp = effectiveSortPrice(rhs)
                if lp != rp { return lp < rp }
                return lhs.relevanceScore > rhs.relevanceScore
            }
            if let best {
                deduped.append(best)
            }
        }

        if deduped.contains(where: { $0.relevanceScore >= 0.50 }) {
            deduped = deduped.filter { $0.relevanceScore > 0.15 }
        }

        let ordered = sort(deduped, by: .relevance)
        let distinctSources = Set(ordered.map { $0.storeName.lowercased() }).count
        if distinctSources <= 1 || ordered.count <= limit {
            return Array(ordered.prefix(limit))
        }

        let perSourceCap = max(2, Int(ceil(Double(limit) / 2.5)))
        var mixed: [ProductSearchCandidate] = []
        mixed.reserveCapacity(limit)
        var perSourceCount: [String: Int] = [:]
        var overflow: [ProductSearchCandidate] = []

        for item in ordered {
            let key = item.storeName.lowercased()
            let count = perSourceCount[key, default: 0]
            if count < perSourceCap && mixed.count < limit {
                mixed.append(item)
                perSourceCount[key] = count + 1
            } else {
                overflow.append(item)
            }
        }

        for item in overflow {
            if mixed.count >= limit { break }
            mixed.append(item)
        }

        return mixed
    }

    // MARK: - Private Helpers

    private static func makeRegex(_ pattern: String, options: NSRegularExpression.Options = []) -> NSRegularExpression? {
        do {
            return try NSRegularExpression(pattern: pattern, options: options)
        } catch {
            return nil
        }
    }

    private static func effectiveSortPrice(_ candidate: ProductSearchCandidate) -> Double {
        guard let priceCents = candidate.priceCents else {
            // Keep high-relevancy official brand/web links visible right after priced matches
            return candidate.relevanceScore >= 0.90
                ? 9_000_000.0 - (candidate.relevanceScore * 1000.0)
                : Double.greatestFiniteMagnitude
        }

        let eurCents = Double(CurrencyFormatter.toApproxEurCents(priceCents, currency: candidate.currency))
        let isAmazon = candidate.storeName.lowercased().hasPrefix("amazon.")
        return isAmazon ? eurCents * 0.95 : eurCents
    }

    private static func maxFuzzyDistance(_ tokenLength: Int) -> Int {
        tokenLength >= 7 ? 3 : 2
    }

    private static func levenshteinDistance(_ a: String, _ b: String) -> Int {
        let aChars = Array(a.lowercased())
        let bChars = Array(b.lowercased())
        let n = aChars.count
        let m = bChars.count
        if abs(n - m) > 3 { return 4 }
        if n == 0 { return m }
        if m == 0 { return n }

        var dp = Array(repeating: Array(repeating: 0, count: m + 1), count: n + 1)
        for i in 0...n { dp[i][0] = i }
        for j in 0...m { dp[0][j] = j }

        for i in 1...n {
            for j in 1...m {
                let cost = aChars[i - 1] == bChars[j - 1] ? 0 : 1
                dp[i][j] = min(
                    min(dp[i - 1][j] + 1, dp[i][j - 1] + 1),
                    dp[i - 1][j - 1] + cost
                )
            }
        }

        return dp[n][m]
    }

    private static func normalizeTitleKey(_ title: String) -> String {
        collapseWhitespace(title.trimmingCharacters(in: .whitespacesAndNewlines).lowercased())
    }

    private static func collapseWhitespace(_ text: String) -> String {
        guard let whitespaceRegex else { return text }
        let range = NSRange(text.startIndex..., in: text)
        return whitespaceRegex.stringByReplacingMatches(in: text, range: range, withTemplate: " ")
    }

    private static func formatTitleFromBilligerSlug(_ path: String) -> String {
        var slug = path
        if let prefixRange = slug.range(of: "/pricelist/", options: [.caseInsensitive]) {
            slug.removeSubrange(prefixRange)
        }
        if let dashIndex = slug.firstIndex(of: "-") {
            let afterDash = slug.index(after: dashIndex)
            if dashIndex > slug.startIndex && afterDash < slug.endIndex {
                slug = String(slug[afterDash...])
            }
        }

        return slug
            .split(separator: "-")
            .filter { !$0.isEmpty }
            .map { word -> String in
                let lower = String(word)
                return lower.prefix(1).uppercased() + lower.dropFirst()
            }
            .joined(separator: " ")
    }

    private static func tokenize(_ text: String) -> [String] {
        guard let tokenRegex else { return [] }
        let lower = text.lowercased()
        let range = NSRange(lower.startIndex..., in: lower)
        var seen: Set<String> = []
        var tokens: [String] = []
        for match in tokenRegex.matches(in: lower, range: range) {
            guard let r = Range(match.range, in: lower) else { continue }
            let token = String(lower[r])
            let keep = token.count >= 2 || (token.first?.isNumber == true)
            if keep && seen.insert(token).inserted {
                tokens.append(token)
            }
        }
        return tokens
    }

    private static func encodeQueryValue(_ value: String) -> String {
        value.addingPercentEncoding(withAllowedCharacters: urlQueryValueAllowed) ?? value
    }

    private static func tryParseFlexiblePriceToCents(_ raw: String?) -> Int? {
        guard let raw else { return nil }
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        return PriceParser.tryParseToCents(trimmed)
    }

    private static func extractEmbeddedPriceCents(in raw: String) -> Int? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }

        let lower = trimmed.lowercased()
        if shippingMarkers.contains(where: { lower.contains($0) }) {
            return nil
        }

        // Only delegate directly to PriceParser when the string is purely a price expression.
        // Multi-word titles like "Elan Playmaker 101 Ski 499,00 €" must match the currency-tagged regex first.
        if matches(purePriceRegex, in: trimmed), let direct = tryParseFlexiblePriceToCents(trimmed) {
            return direct
        }

        guard let embeddedPriceRegex else { return nil }
        let nsRange = NSRange(trimmed.startIndex..., in: trimmed)
        guard let match = embeddedPriceRegex.firstMatch(in: trimmed, range: nsRange) else {
            return nil
        }

        if match.numberOfRanges >= 2,
           match.range(at: 1).location != NSNotFound,
           let r = Range(match.range(at: 1), in: trimmed) {
            return tryParseFlexiblePriceToCents(String(trimmed[r]))
        }
        if match.numberOfRanges >= 3,
           match.range(at: 2).location != NSNotFound,
           let r = Range(match.range(at: 2), in: trimmed) {
            return tryParseFlexiblePriceToCents(String(trimmed[r]))
        }

        return nil
    }

    private static func extractWholeEuroPriceCents(in text: String) -> Int? {
        guard let match = firstCaptureGroup(wholeEuroPriceRegex, in: text) else { return nil }
        let digits = match
            .replacingOccurrences(of: ".", with: "")
            .replacingOccurrences(of: " ", with: "")
        if let euros = Int(digits), euros > 0 {
            return euros * 100
        }
        return nil
    }

    private static func unwrapDuckDuckGoURL(_ rawHref: String) -> String? {
        if let encoded = firstCaptureGroup(uddgRegex, in: rawHref) {
            let decoded = encoded.removingPercentEncoding ?? encoded
            return decoded.isEmpty ? nil : decoded
        }
        return rawHref.lowercased().hasPrefix("http") ? rawHref : nil
    }

    private static func stripQueryAndFragment(from href: String) -> String {
        var result = href
        if let qIdx = result.firstIndex(of: "?") {
            result = String(result[..<qIdx])
        }
        if let hashIdx = result.firstIndex(of: "#") {
            result = String(result[..<hashIdx])
        }
        return result
    }

    private static func resolveURL(_ raw: String, baseURL: URL) -> String {
        if raw.lowercased().hasPrefix("http://") || raw.lowercased().hasPrefix("https://") {
            return raw
        }
        if raw.hasPrefix("//") {
            return "https:\(raw)"
        }
        return URL(string: raw, relativeTo: baseURL)?.absoluteURL.absoluteString ?? raw
    }

    private static func extractAttribute(_ name: String, from attributes: String) -> String? {
        let escaped = NSRegularExpression.escapedPattern(for: name)
        guard let regex = makeRegex(
            #"(?:^|\s)\#(escaped)\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'=<>`]+))"#,
            options: [.caseInsensitive]
        ) else {
            return nil
        }
        let nsRange = NSRange(attributes.startIndex..., in: attributes)
        guard let match = regex.firstMatch(in: attributes, range: nsRange) else { return nil }
        for groupIndex in 1..<match.numberOfRanges {
            let gRange = match.range(at: groupIndex)
            if gRange.location != NSNotFound, let r = Range(gRange, in: attributes) {
                return HtmlEntityDecoder.decode(String(attributes[r]))
            }
        }
        return nil
    }

    private static func extractImageURL(from html: String, preferredClassMarker: String?) -> String? {
        let tags = matchRanges(imgTagRegex, in: html).map { String(html[$0]) }
        let orderedTags: [String]
        if let preferred = preferredClassMarker?.lowercased() {
            let matching = tags.filter { ($0.lowercased()).contains(preferred) }
            orderedTags = matching.isEmpty ? tags : matching
        } else {
            orderedTags = tags
        }

        for tag in orderedTags {
            if let src = extractAttribute("src", from: tag), !src.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                return src.trimmingCharacters(in: .whitespacesAndNewlines)
            }
            if let dataSrc = extractAttribute("data-src", from: tag), !dataSrc.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                return dataSrc.trimmingCharacters(in: .whitespacesAndNewlines)
            }
            if let srcset = extractAttribute("srcset", from: tag) {
                let parts = srcset.split { $0 == " " || $0 == "," }.map(String.init)
                if let firstHTTP = parts.first(where: { $0.lowercased().hasPrefix("http") }) {
                    return firstHTTP
                }
            }
        }

        return nil
    }

    private static func hasClassToken(_ token: String, in attributes: String) -> Bool {
        guard let classAttr = extractAttribute("class", from: attributes) else { return false }
        let target = token.lowercased()
        return classAttr
            .split(whereSeparator: { $0.isWhitespace })
            .contains { $0.lowercased() == target }
    }

    private static func extractClassBlocks(in html: String, classMarkers: [String], maxCount: Int) -> [String] {
        guard let openTagRegex = makeRegex(#"<(div|li|article)\b[^>]*class\s*=\s*["'][^"']*["'][^>]*>"#, options: [.caseInsensitive]) else {
            return []
        }

        let markerSet = Set(classMarkers.map { $0.lowercased() })
        let matches = matchRanges(openTagRegex, in: html).filter { range in
            let tag = String(html[range])
            guard let classAttr = extractAttribute("class", from: tag) else { return false }
            let tokens = classAttr.split(whereSeparator: { $0.isWhitespace }).map { $0.lowercased() }
            return tokens.contains { markerSet.contains($0) }
        }
        guard !matches.isEmpty else { return [] }

        var blocks: [String] = []
        blocks.reserveCapacity(min(maxCount, matches.count))

        for (index, startRange) in matches.prefix(maxCount).enumerated() {
            let endBound: String.Index
            if index + 1 < matches.count {
                endBound = matches[index + 1].lowerBound
            } else {
                endBound = html.index(startRange.lowerBound, offsetBy: 4000, limitedBy: html.endIndex) ?? html.endIndex
            }
            blocks.append(String(html[startRange.lowerBound..<endBound]))
        }

        return blocks
    }

    private static func surroundingContainerSlice(
        in html: String,
        around anchorRange: Range<String.Index>,
        previousBoundary: String.Index?,
        nextBoundary: String.Index?
    ) -> String {
        let lowerLimit = html.index(anchorRange.lowerBound, offsetBy: -500, limitedBy: html.startIndex) ?? html.startIndex
        let upperLimit = html.index(anchorRange.upperBound, offsetBy: 900, limitedBy: html.endIndex) ?? html.endIndex

        let start = previousBoundary.map { max($0, lowerLimit) } ?? lowerLimit
        let end = nextBoundary.map { min($0, upperLimit) } ?? upperLimit
        guard start <= end else { return String(html[anchorRange]) }
        return String(html[start..<end])
    }

    private static func matches(_ regex: NSRegularExpression?, in text: String) -> Bool {
        guard let regex else { return false }
        let range = NSRange(text.startIndex..., in: text)
        return regex.firstMatch(in: text, range: range) != nil
    }

    private static func regexMatches(_ regex: NSRegularExpression?, in text: String) -> [NSTextCheckingResult] {
        guard let regex else { return [] }
        let range = NSRange(text.startIndex..., in: text)
        return regex.matches(in: text, range: range)
    }

    private static func matchRanges(_ regex: NSRegularExpression?, in text: String) -> [Range<String.Index>] {
        regexMatches(regex, in: text).compactMap { Range($0.range, in: text) }
    }

    private static func firstCaptureGroup(_ regex: NSRegularExpression?, in text: String) -> String? {
        guard let regex else { return nil }
        let nsRange = NSRange(text.startIndex..., in: text)
        guard let match = regex.firstMatch(in: text, range: nsRange),
              match.numberOfRanges >= 2,
              let range = Range(match.range(at: 1), in: text) else {
            return nil
        }
        return String(text[range])
    }

    private static func allCaptureGroups(_ regex: NSRegularExpression?, in text: String) -> [String] {
        guard let regex else { return [] }
        let nsRange = NSRange(text.startIndex..., in: text)
        return regex.matches(in: text, range: nsRange).compactMap { match in
            guard match.numberOfRanges >= 2,
                  let range = Range(match.range(at: 1), in: text) else {
                return nil
            }
            return String(text[range])
        }
    }
}
