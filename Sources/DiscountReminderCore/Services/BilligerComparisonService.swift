import Foundation

public final class BilligerComparisonService: @unchecked Sendable {
    private static let baseURL = "https://www.billiger.de"
    private static let userAgent = "Mozilla/5.0 (Macintosh; Intel Mac OS X 14_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15"

    private let session: URLSession

    public init(session: URLSession = .shared) {
        self.session = session
    }

    public func findTopOffers(for item: TrackedItem) async -> ComparisonSearchResult {
        await findTopOffers(productTitle: item.title, referencePriceCents: item.currentPriceCents)
    }

    public func findTopOffers(
        productTitle: String,
        referencePriceCents: Int?
    ) async -> ComparisonSearchResult {
        let query = Self.buildSearchQuery(productTitle)
        let encodedQuery = Self.encodeQueryComponent(query)
        let fallbackSearchUrl = "\(Self.baseURL)/search?searchstring=\(encodedQuery)"

        guard !query.isEmpty else {
            return ComparisonSearchResult(
                isSuccess: false,
                matchedProductName: nil,
                totalOffersFound: 0,
                topOffers: [],
                comparisonPageUrl: fallbackSearchUrl,
                errorMessage: "Product title is empty."
            )
        }

        do {
            var pricelistPath = try await searchForPricelistPath(query: query)

            // If 6-word query didn't match, try a shorter 4-word core query
            if pricelistPath == nil {
                let shorter = Self.buildSearchQuery(productTitle, maxWords: 4)
                if !shorter.isEmpty && shorter.caseInsensitiveCompare(query) != .orderedSame {
                    pricelistPath = try await searchForPricelistPath(query: shorter)
                }
            }

            guard let matchedPath = pricelistPath else {
                return ComparisonSearchResult(
                    isSuccess: false,
                    matchedProductName: nil,
                    totalOffersFound: 0,
                    topOffers: [],
                    comparisonPageUrl: fallbackSearchUrl,
                    errorMessage: "No matching comparison listing found automatically. You can search directly on billiger.de."
                )
            }

            let pricelistUrl = "\(Self.baseURL)\(matchedPath)"
            guard let pricelistHtml = try await getHtml(urlString: pricelistUrl),
                  !pricelistHtml.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                return ComparisonSearchResult(
                    isSuccess: false,
                    matchedProductName: nil,
                    totalOffersFound: 0,
                    topOffers: [],
                    comparisonPageUrl: pricelistUrl,
                    errorMessage: "Could not load offers from billiger.de."
                )
            }

            return Self.parseOffersFromPricelistHtml(
                pricelistHtml,
                pricelistUrl: pricelistUrl,
                referencePriceCents: referencePriceCents
            )
        } catch is CancellationError {
            return ComparisonSearchResult(
                isSuccess: false,
                matchedProductName: nil,
                totalOffersFound: 0,
                topOffers: [],
                comparisonPageUrl: fallbackSearchUrl,
                errorMessage: "Comparison search was cancelled."
            )
        } catch {
            return ComparisonSearchResult(
                isSuccess: false,
                matchedProductName: nil,
                totalOffersFound: 0,
                topOffers: [],
                comparisonPageUrl: fallbackSearchUrl,
                errorMessage: "Could not load comparison offers: \(error.localizedDescription)"
            )
        }
    }

    public static func buildSearchQuery(_ productTitle: String) -> String {
        buildSearchQuery(productTitle, maxWords: 6)
    }

    public static func buildSearchQuery(_ productTitle: String, maxWords: Int) -> String {
        let trimmed = productTitle.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, maxWords > 0 else { return "" }

        // Stop at typical spec separators (",", "|", "–", "—")
        let separators = CharacterSet(charactersIn: ",|–—")
        let head = trimmed.components(separatedBy: separators).first { !$0.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty } ?? trimmed

        let words = head
            .components(separatedBy: .whitespacesAndNewlines)
            .filter { !$0.isEmpty }
            .prefix(maxWords)

        return words.joined(separator: " ")
    }

    public static func extractTopPricelistPath(from searchHtml: String) -> String? {
        guard !searchHtml.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return nil
        }

        let pattern = #"href="(/pricelist/[^"?#]+)"#
        guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]),
              let match = regex.firstMatch(in: searchHtml, range: NSRange(searchHtml.startIndex..., in: searchHtml)),
              match.numberOfRanges > 1,
              let range = Range(match.range(at: 1), in: searchHtml) else {
            return nil
        }

        return String(searchHtml[range])
    }

    public static func parseOffersFromPricelistHtml(
        _ html: String,
        pricelistUrl: String,
        referencePriceCents: Int?
    ) -> ComparisonSearchResult {
        var productName: String?
        var totalOffersFound = 0
        var rawOffers: [(seller: String, priceCents: Int, currency: String)] = []

        let scriptPattern = #"<script[^>]+type\s*=\s*["']application/ld\+json["'][^>]*>(.*?)</script>"#
        if let scriptRegex = try? NSRegularExpression(pattern: scriptPattern, options: [.caseInsensitive, .dotMatchesLineSeparators]) {
            let matches = scriptRegex.matches(in: html, range: NSRange(html.startIndex..., in: html))
            for match in matches {
                guard match.numberOfRanges > 1,
                      let range = Range(match.range(at: 1), in: html) else {
                    continue
                }
                let rawJson = String(html[range]).trimmingCharacters(in: .whitespacesAndNewlines)
                guard !rawJson.isEmpty,
                      let data = rawJson.data(using: .utf8),
                      let parsed = try? JSONSerialization.jsonObject(with: data) else {
                    continue
                }

                let roots: [[String: Any]]
                if let dict = parsed as? [String: Any] {
                    roots = [dict]
                } else if let arr = parsed as? [[String: Any]] {
                    roots = arr
                } else {
                    continue
                }

                for root in roots {
                    guard let offersObj = root["offers"] as? [String: Any],
                          let offersArray = offersObj["offers"] as? [[String: Any]] else {
                        continue
                    }

                    if let name = root["name"] as? String {
                        let cleanName = HtmlEntityDecoder.decode(name).trimmingCharacters(in: .whitespacesAndNewlines)
                        if !cleanName.isEmpty {
                            productName = cleanName
                        }
                    }

                    if let count = offersObj["offerCount"] as? NSNumber {
                        totalOffersFound = count.intValue
                    } else if let countStr = offersObj["offerCount"] as? String, let count = Int(countStr) {
                        totalOffersFound = count
                    }

                    for offer in offersArray {
                        if let avail = offer["availability"] as? String,
                           avail.range(of: "OutOfStock", options: .caseInsensitive) != nil {
                            continue
                        }

                        guard let priceCents = parseJsonPriceCents(offer["price"]), priceCents > 0 else {
                            continue
                        }

                        let currency: String
                        if let cur = offer["priceCurrency"] as? String {
                            let cleanCur = cur.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
                            currency = cleanCur.isEmpty ? "EUR" : cleanCur
                        } else {
                            currency = "EUR"
                        }

                        var seller = "Store"
                        if let sellerObj = offer["seller"] as? [String: Any],
                           let sellerName = sellerObj["name"] as? String {
                            let cleanSeller = HtmlEntityDecoder.decode(sellerName).trimmingCharacters(in: .whitespacesAndNewlines)
                            if !cleanSeller.isEmpty {
                                seller = cleanSeller
                            }
                        }

                        rawOffers.append((seller: seller, priceCents: priceCents, currency: currency))
                    }

                    if !rawOffers.isEmpty {
                        break
                    }
                }

                if !rawOffers.isEmpty {
                    break
                }
            }
        }

        guard !rawOffers.isEmpty else {
            return ComparisonSearchResult(
                isSuccess: false,
                matchedProductName: productName,
                totalOffersFound: 0,
                topOffers: [],
                comparisonPageUrl: pricelistUrl,
                errorMessage: "No in-stock offers found on billiger.de."
            )
        }

        // Deduplicate by seller (case-insensitive), keeping the cheapest offer per seller
        var bestBySeller: [String: (seller: String, priceCents: Int, currency: String)] = [:]
        for offer in rawOffers {
            let key = offer.seller.lowercased()
            if let existing = bestBySeller[key] {
                if offer.priceCents < existing.priceCents {
                    bestBySeller[key] = offer
                }
            } else {
                bestBySeller[key] = offer
            }
        }

        let sorted = bestBySeller.values.sorted { $0.priceCents < $1.priceCents }.prefix(5)
        let top5: [ComparisonOffer] = sorted.enumerated().map { idx, offer in
            var savingsCents: Int?
            var savingsPct: Int?
            if let ref = referencePriceCents, ref > 0 {
                let diff = ref - offer.priceCents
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
                offerPageUrl: pricelistUrl
            )
        }

        return ComparisonSearchResult(
            isSuccess: true,
            matchedProductName: productName,
            totalOffersFound: totalOffersFound > 0 ? totalOffersFound : rawOffers.count,
            topOffers: top5,
            comparisonPageUrl: pricelistUrl,
            errorMessage: nil
        )
    }

    private func searchForPricelistPath(query: String) async throws -> String? {
        let encoded = Self.encodeQueryComponent(query)
        let searchUrl = "\(Self.baseURL)/search?searchstring=\(encoded)"
        guard let html = try await getHtml(urlString: searchUrl) else {
            return nil
        }
        return Self.extractTopPricelistPath(from: html)
    }

    private func getHtml(urlString: String) async throws -> String? {
        guard let url = URL(string: urlString) else { return nil }
        var req = URLRequest(url: url, timeoutInterval: 15)
        req.httpMethod = "GET"
        req.setValue(Self.userAgent, forHTTPHeaderField: "User-Agent")
        req.setValue("text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8", forHTTPHeaderField: "Accept")
        req.setValue("de-DE,de;q=0.9,en;q=0.8", forHTTPHeaderField: "Accept-Language")

        let (data, response) = try await session.data(for: req)
        if let http = response as? HTTPURLResponse, !(200...299).contains(http.statusCode) {
            return nil
        }
        return String(data: data, encoding: .utf8) ?? String(data: data, encoding: .isoLatin1)
    }

    private static func parseJsonPriceCents(_ raw: Any?) -> Int? {
        if let num = raw as? NSNumber {
            let val = num.doubleValue
            guard val > 0 else { return nil }
            return Int((val * 100.0).rounded())
        }
        if let str = raw as? String {
            return PriceParser.tryParseToCents(str)
        }
        return nil
    }

    private static func encodeQueryComponent(_ value: String) -> String {
        var allowed = CharacterSet.alphanumerics
        allowed.insert(charactersIn: "-._~")
        return value.addingPercentEncoding(withAllowedCharacters: allowed) ?? value
    }
}
