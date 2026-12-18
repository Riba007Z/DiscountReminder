import Foundation

public enum ComparisonPageOfferParser {
    private static let shippingKeywords = ["dostav", "poštnin", "postnin", "versand", "shipping"]
    private static let embeddedPricePattern = #"(\d{1,3}(?:[.\s\u00A0\u202F]\d{3})*,\d{2}|\d{1,3}(?:,\d{3})*\.\d{2}|\d+[.,]\d{2})"#

    public static func parseOffers(
        html: String,
        pageURL: String
    ) -> [(seller: String, priceCents: Int, currency: String, url: String)] {
        guard !html.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return []
        }

        let pageUri = URL(string: pageURL)
        var results: [(seller: String, priceCents: Int, currency: String, url: String)] = []

        // 1. JSON-LD AggregateOffer / Offer list (ceneje.si, billiger.de, idealo, jeftinije.hr, etc.)
        extractJsonLdOffers(in: html, pageURL: pageURL, results: &results)

        // 2. Known HTML Offer rows
        if results.isEmpty {
            extractHtmlOfferRows(in: html, pageUri: pageUri, pageURL: pageURL, results: &results)
        }

        // 3. Heuristic DOM scanner for hashed/Tailwind comparison pages (e.g. ceneje.si store rows)
        if results.isEmpty {
            extractHeuristicStoreRows(in: html, pageUri: pageUri, pageURL: pageURL, results: &results)
        }

        // 4. Search-page "od XX,XX €" / "ab XX,XX €" card fallback
        if results.isEmpty {
            extractSearchPageLowestOffer(in: html, pageUri: pageUri, pageURL: pageURL, results: &results)
        }

        // 5. Single-store product page fallback
        if results.isEmpty, let pageUri {
            let universal = UniversalShopProvider()
            let single = universal.parseHTML(html, pageURL: pageUri)
            if single.isSuccess, let priceCents = single.currentPriceCents {
                let storeName = universal.getStoreId(for: pageUri)
                results.append((seller: storeName, priceCents: priceCents, currency: single.currency, url: pageURL))
            }
        }

        return results
    }

    public static func extractEmbeddedPriceCents(_ raw: String?) -> Int? {
        guard let raw else { return nil }
        let trimmed = raw
            .replacingOccurrences(of: "\u{00A0}", with: " ")
            .replacingOccurrences(of: "\u{202F}", with: " ")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }

        let lower = trimmed.lowercased()
        for keyword in shippingKeywords where lower.contains(keyword) {
            return nil
        }

        // Check clean standalone price strings first (e.g. "279,99 €", "1.299,00", "49.90")
        let stripped = trimmed
            .replacingOccurrences(of: "EUR", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "USD", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "GBP", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "€", with: "")
            .replacingOccurrences(of: "$", with: "")
            .replacingOccurrences(of: "£", with: "")
            .trimmingCharacters(in: .whitespacesAndNewlines)

        if stripped.hasPrefix("-") {
            return nil
        }

        if let exactRegex = try? NSRegularExpression(pattern: #"^\d{1,3}(?:[.,\s]\d{3})*(?:[.,]\d{1,2})?$|^\d+(?:[.,]\d{1,2})?$"#),
           exactRegex.firstMatch(in: stripped, range: NSRange(stripped.startIndex..., in: stripped)) != nil {
            return PriceParser.tryParseToCents(stripped)
        }

        // Extract embedded decimal price token from longer text (avoids matching IDs/quantities)
        if let regex = try? NSRegularExpression(pattern: embeddedPricePattern),
           let match = regex.firstMatch(in: trimmed, range: NSRange(trimmed.startIndex..., in: trimmed)),
           match.numberOfRanges > 1,
           let range = Range(match.range(at: 1), in: trimmed) {
            return PriceParser.tryParseToCents(String(trimmed[range]))
        }

        return PriceParser.tryParseToCents(trimmed)
    }

    // MARK: - 1. JSON-LD

    private static func extractJsonLdOffers(
        in html: String,
        pageURL: String,
        results: inout [(seller: String, priceCents: Int, currency: String, url: String)]
    ) {
        let pattern = #"<script[^>]+type\s*=\s*["']application/ld\+json["'][^>]*>(.*?)</script>"#
        guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive, .dotMatchesLineSeparators]) else {
            return
        }

        let matches = regex.matches(in: html, range: NSRange(html.startIndex..., in: html))
        for match in matches {
            guard match.numberOfRanges > 1,
                  let range = Range(match.range(at: 1), in: html) else {
                continue
            }
            let raw = String(html[range]).trimmingCharacters(in: .whitespacesAndNewlines)
            guard !raw.isEmpty,
                  let data = raw.data(using: .utf8),
                  let json = try? JSONSerialization.jsonObject(with: data) else {
                continue
            }
            visitJsonElement(json, pageURL: pageURL, results: &results)
        }
    }

    private static func visitJsonElement(
        _ element: Any,
        pageURL: String,
        results: inout [(seller: String, priceCents: Int, currency: String, url: String)]
    ) {
        if let array = element as? [Any] {
            for item in array {
                visitJsonElement(item, pageURL: pageURL, results: &results)
            }
            return
        }

        guard let dict = element as? [String: Any] else { return }

        if let graph = dict["@graph"] {
            visitJsonElement(graph, pageURL: pageURL, results: &results)
        }

        if let offers = dict["offers"] {
            extractOfferElement(offers, pageURL: pageURL, results: &results)
        }
    }

    private static func extractOfferElement(
        _ element: Any,
        pageURL: String,
        results: inout [(seller: String, priceCents: Int, currency: String, url: String)]
    ) {
        if let array = element as? [Any] {
            for item in array {
                extractOfferElement(item, pageURL: pageURL, results: &results)
            }
            return
        }

        guard let dict = element as? [String: Any] else { return }

        if let nested = dict["offers"] {
            extractOfferElement(nested, pageURL: pageURL, results: &results)
        }

        if let avail = dict["availability"] as? String,
           avail.range(of: "OutOfStock", options: .caseInsensitive) != nil {
            return
        }

        guard let priceCents = parseOfferPriceCents(dict["price"]), priceCents > 0 else {
            return
        }

        guard let sellerDict = dict["seller"] as? [String: Any],
              let rawSeller = sellerDict["name"] as? String else {
            return
        }
        let seller = HtmlEntityDecoder.decode(rawSeller).trimmingCharacters(in: .whitespacesAndNewlines)
        guard !seller.isEmpty else { return }

        let currency: String
        if let cur = dict["priceCurrency"] as? String {
            let trimmedCur = cur.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
            currency = trimmedCur.isEmpty ? "EUR" : trimmedCur
        } else {
            currency = "EUR"
        }

        var offerURL = pageURL
        if let rawURL = dict["url"] as? String {
            let trimmedURL = rawURL.trimmingCharacters(in: .whitespacesAndNewlines)
            if let parsed = URL(string: trimmedURL),
               let scheme = parsed.scheme?.lowercased(),
               scheme == "http" || scheme == "https" {
                offerURL = parsed.absoluteString
            }
        }

        results.append((seller: seller, priceCents: priceCents, currency: currency, url: offerURL))
    }

    private static func parseOfferPriceCents(_ raw: Any?) -> Int? {
        if let num = raw as? NSNumber {
            let val = num.doubleValue
            guard val > 0 else { return nil }
            return Int((val * 100.0).rounded())
        }
        if let str = raw as? String {
            return extractEmbeddedPriceCents(str)
        }
        return nil
    }

    // MARK: - 2. Known HTML offer rows

    private static func extractHtmlOfferRows(
        in html: String,
        pageUri: URL?,
        pageURL: String,
        results: inout [(seller: String, priceCents: Int, currency: String, url: String)]
    ) {
        let rowPatterns = [
            #"<(?:div|li|article|section)[^>]+class\s*=\s*["'][^"']*\b(?:offer-item|offer-row|c-offer|product-offer)\b[^"']*["'][^>]*>(.*?)</(?:div|li|article|section)>"#,
            #"<(?:div|li|article|tr)[^>]+data-testid\s*=\s*["'][^"']*offer[^"']*["'][^>]*>(.*?)</(?:div|li|article|tr)>"#,
            #"<tr[^>]+class\s*=\s*["'][^"']*offer[^"']*["'][^>]*>(.*?)</tr>"#,
            #"<ul[^>]+class\s*=\s*["'][^"']*offers-list[^"']*["'][^>]*>(.*?)</ul>"#
        ]

        for (index, pattern) in rowPatterns.enumerated() {
            guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive, .dotMatchesLineSeparators]) else {
                continue
            }

            let matches = regex.matches(in: html, range: NSRange(html.startIndex..., in: html))
            if matches.isEmpty { continue }

            var chunks: [String] = []
            if index == 3 {
                // Split <ul> into <li> entries
                for match in matches {
                    if match.numberOfRanges > 1, let range = Range(match.range(at: 1), in: html) {
                        chunks.append(contentsOf: allMatches(pattern: #"<li[^>]*>(.*?)</li>"#, in: String(html[range])))
                    }
                }
            } else {
                chunks = matches.compactMap { match in
                    guard match.numberOfRanges > 1, let range = Range(match.range(at: 1), in: html) else { return nil }
                    return String(html[range])
                }
            }

            for rowHtml in chunks {
                guard let seller = extractSellerName(fromRow: rowHtml),
                      let price = extractPrice(fromRow: rowHtml) else {
                    continue
                }
                let offerURL = resolveRowURL(fromRow: rowHtml, pageUri: pageUri, fallbackURL: pageURL)
                results.append((seller: seller, priceCents: price.cents, currency: price.currency, url: offerURL))
            }

            if !results.isEmpty {
                return
            }
        }
    }

    private static func extractSellerName(fromRow rowHtml: String) -> String? {
        let sellerClassPattern = #"<[^>]+(?:class\s*=\s*["'][^"']*(?:merchant-name|shop-name|seller-name|store-name)[^"']*["']|data-testid\s*=\s*["'][^"']*(?:shop|merchant)[^"']*["'])[^>]*>(.*?)</[^>]+>"#
        if let raw = firstMatch(pattern: sellerClassPattern, in: rowHtml) {
            let clean = HtmlEntityDecoder.stripTags(raw)
            if !clean.isEmpty {
                return clean
            }
        }

        if let alt = firstMatch(pattern: #"<img[^>]+alt\s*=\s*["']([^"']+)["']"#, in: rowHtml) {
            let clean = HtmlEntityDecoder.decode(alt).trimmingCharacters(in: .whitespacesAndNewlines)
            if !clean.isEmpty && clean.count <= 50 {
                return clean
            }
        }

        return nil
    }

    private static func extractPrice(fromRow rowHtml: String) -> (cents: Int, currency: String)? {
        if let attr = firstMatch(pattern: #"data-price-amount\s*=\s*["']([^"']+)["']"#, in: rowHtml),
           let cents = extractEmbeddedPriceCents(attr) {
            let currency = PriceParser.detectCurrency(in: attr, fallback: "EUR")
            return (cents, currency)
        }

        let priceMatches = allMatches(
            pattern: #"<[^>]+class\s*=\s*["'][^"']*(?:offer-price|price)[^"']*["'][^>]*>(.*?)</[^>]+>"#,
            in: rowHtml
        )
        for raw in priceMatches {
            let clean = HtmlEntityDecoder.stripTags(raw)
            if let cents = extractEmbeddedPriceCents(clean) {
                let currency = PriceParser.detectCurrency(in: clean, fallback: "EUR")
                return (cents, currency)
            }
        }

        return nil
    }

    // MARK: - 3. Heuristic store rows

    private static func extractHeuristicStoreRows(
        in html: String,
        pageUri: URL?,
        pageURL: String,
        results: inout [(seller: String, priceCents: Int, currency: String, url: String)]
    ) {
        let imgPattern = #"<img[^>]+alt\s*=\s*["']([^"']{2,45})["'][^>]*>"#
        guard let imgRegex = try? NSRegularExpression(pattern: imgPattern, options: [.caseInsensitive]) else {
            return
        }

        let matches = imgRegex.matches(in: html, range: NSRange(html.startIndex..., in: html))
        var seenSignatures = Set<String>()

        for match in matches {
            guard match.numberOfRanges > 1,
                  let fullRange = Range(match.range, in: html),
                  let altRange = Range(match.range(at: 1), in: html) else {
                continue
            }

            let alt = HtmlEntityDecoder.decode(String(html[altRange])).trimmingCharacters(in: .whitespacesAndNewlines)
            guard alt.count >= 2 && alt.count <= 45 else { continue }

            // Inspect a bounded container window around the merchant logo
            let startIdx = html.index(fullRange.lowerBound, offsetBy: -250, limitedBy: html.startIndex) ?? html.startIndex
            let endIdx = html.index(fullRange.upperBound, offsetBy: 900, limitedBy: html.endIndex) ?? html.endIndex
            let window = String(html[startIdx..<endIdx])

            guard let container = extractCompactRowContainer(around: window, containing: alt) else {
                continue
            }

            let plainText = HtmlEntityDecoder.stripTags(container)
            guard plainText.count <= 450 else { continue }
            guard let found = findFirstCurrencyPrice(inHtml: container), found.cents >= 200 else {
                continue
            }

            let signature = "\(alt.lowercased())|\(found.cents)"
            guard seenSignatures.insert(signature).inserted else { continue }

            let offerURL = resolveRowURL(fromRow: container, pageUri: pageUri, fallbackURL: pageURL)
            results.append((seller: alt, priceCents: found.cents, currency: found.currency, url: offerURL))
        }
    }

    private static func extractCompactRowContainer(around window: String, containing alt: String) -> String? {
        let escapedAlt = NSRegularExpression.escapedPattern(for: alt)
        let rowPattern = #"<(?:div|li|tr|article)[^>]*>(?:(?!</(?:div|li|tr|article)>).)*?"# + escapedAlt + #".*?</(?:div|li|tr|article)>"#
        if let matched = firstMatch(pattern: rowPattern, in: window, group: 0) {
            return matched
        }
        return window
    }

    // MARK: - 4. Search-page lowest offer fallback

    private static func extractSearchPageLowestOffer(
        in html: String,
        pageUri: URL?,
        pageURL: String,
        results: inout [(seller: String, priceCents: Int, currency: String, url: String)]
    ) {
        let rawHost = (pageUri?.host ?? "comparison").lowercased()
        let host = rawHost.hasPrefix("www.") ? String(rawHost.dropFirst(4)) : rawHost

        let cardPattern = #"<(a|article|li|div)\b([^>]*)>(.*?)</\1>"#
        guard let regex = try? NSRegularExpression(pattern: cardPattern, options: [.caseInsensitive, .dotMatchesLineSeparators]) else {
            return
        }

        var candidates: [(priceCents: Int, currency: String, url: String)] = []
        let matches = regex.matches(in: html, range: NSRange(html.startIndex..., in: html))
        for match in matches {
            guard match.numberOfRanges > 3,
                  let tagRange = Range(match.range(at: 1), in: html),
                  let attrsRange = Range(match.range(at: 2), in: html),
                  let bodyRange = Range(match.range(at: 3), in: html) else {
                continue
            }

            let body = String(html[bodyRange])
            let plain = HtmlEntityDecoder.stripTags(body)
            guard plain.count <= 300 else { continue }
            guard plain.contains("€") || plain.contains("$") || plain.contains("£") else { continue }

            let lower = plain.lowercased()
            guard lower.contains("od ") || lower.contains("ab ") || lower.contains("trgovin") else {
                continue
            }

            if let found = findFirstCurrencyPrice(inHtml: body), found.cents >= 200 {
                let tag = String(html[tagRange]).lowercased()
                let attrs = String(html[attrsRange])
                var offerURL = pageURL
                if tag == "a",
                   let href = firstMatch(pattern: #"href\s*=\s*["']([^"']+)["']"#, in: attrs),
                   let resolved = resolveAbsoluteURL(href: href, base: pageUri) {
                    offerURL = resolved
                } else {
                    offerURL = resolveRowURL(fromRow: body, pageUri: pageUri, fallbackURL: pageURL)
                }
                candidates.append((priceCents: found.cents, currency: found.currency, url: offerURL))
            }
        }

        if let best = candidates.min(by: { $0.priceCents < $1.priceCents }) {
            results.append((seller: "\(host) (best)", priceCents: best.priceCents, currency: best.currency, url: best.url))
        }
    }

    // MARK: - Helpers

    private static func findFirstCurrencyPrice(inHtml html: String) -> (cents: Int, currency: String)? {
        let leafPattern = #"<(?:span|div|p|strong|b|a)[^>]*>([^<]{1,80})</(?:span|div|p|strong|b|a)>"#
        let leaves = allMatches(pattern: leafPattern, in: html)
        for leaf in leaves {
            let text = HtmlEntityDecoder.decode(leaf).trimmingCharacters(in: .whitespacesAndNewlines)
            guard !text.isEmpty, text.contains("€") || text.contains("$") || text.contains("£") else {
                continue
            }
            if let cents = extractEmbeddedPriceCents(text) {
                let currency = PriceParser.detectCurrency(in: text, fallback: "EUR")
                return (cents, currency)
            }
        }

        // Fallback directly on stripped text if price spans inline tags
        let plain = HtmlEntityDecoder.stripTags(html)
        if plain.contains("€") || plain.contains("$") || plain.contains("£"),
           let cents = extractEmbeddedPriceCents(plain) {
            let currency = PriceParser.detectCurrency(in: plain, fallback: "EUR")
            return (cents, currency)
        }

        return nil
    }

    private static func resolveRowURL(fromRow rowHtml: String, pageUri: URL?, fallbackURL: String) -> String {
        guard let href = firstMatch(pattern: #"<a[^>]+href\s*=\s*["']([^"']+)["']"#, in: rowHtml),
              let resolved = resolveAbsoluteURL(href: href, base: pageUri) else {
            return fallbackURL
        }
        return resolved
    }

    private static func resolveAbsoluteURL(href: String, base: URL?) -> String? {
        let decoded = HtmlEntityDecoder.decode(href).trimmingCharacters(in: .whitespacesAndNewlines)
        guard !decoded.isEmpty else { return nil }
        if let abs = URL(string: decoded), let scheme = abs.scheme?.lowercased(), scheme == "http" || scheme == "https" {
            return abs.absoluteString
        }
        if let base, let resolved = URL(string: decoded, relativeTo: base)?.absoluteURL {
            return resolved.absoluteString
        }
        return nil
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
