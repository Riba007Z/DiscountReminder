import Foundation

public enum PriceParser {
    private static let numberPattern = "(\\d{1,3}(?:[.,\\s\\u00A0\\u202F']\\d{3})+|\\d+)(?:([.,])(\\d{1,2}))?"

    public static func tryParseToCents(_ raw: String?) -> Int? {
        guard let raw else { return nil }
        let trimmed = raw
            .replacingOccurrences(of: "\u{00A0}", with: " ")
            .replacingOccurrences(of: "\u{202F}", with: " ")
            .replacingOccurrences(of: "EUR", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "USD", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "GBP", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "CHF", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "PLN", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "SEK", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "CAD", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "AUD", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "JPY", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "CA$", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "A$", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "zł", with: "", options: .caseInsensitive)
            .replacingOccurrences(of: "€", with: "")
            .replacingOccurrences(of: "$", with: "")
            .replacingOccurrences(of: "£", with: "")
            .replacingOccurrences(of: "¥", with: "")
            .trimmingCharacters(in: .whitespacesAndNewlines)

        guard !trimmed.isEmpty, !trimmed.hasPrefix("-") else { return nil }

        // Handle clean numeric strings first (e.g. from JSON-LD: "279.99" or "279")
        let normalizedPlain = trimmed.replacingOccurrences(of: " ", with: "")
        if let regex = try? NSRegularExpression(pattern: "^\\d+(?:\\.\\d{1,2})?$"),
           regex.firstMatch(in: normalizedPlain, range: NSRange(normalizedPlain.startIndex..., in: normalizedPlain)) != nil,
           let val = Double(normalizedPlain), val > 0 {
            return Int((val * 100.0).rounded())
        }

        // German / European style with comma decimal (e.g. "1.299,99" or "279,00")
        if let regex = try? NSRegularExpression(pattern: "^(\\d{1,3}(?:[.\\s]\\d{3})*|\\d+),(\\d{1,2})$"),
           let match = regex.firstMatch(in: trimmed, range: NSRange(trimmed.startIndex..., in: trimmed)),
           let wholeRange = Range(match.range(at: 1), in: trimmed),
           let fracRange = Range(match.range(at: 2), in: trimmed) {
            let wholeStr = trimmed[wholeRange]
                .replacingOccurrences(of: ".", with: "")
                .replacingOccurrences(of: " ", with: "")
            var fracStr = String(trimmed[fracRange])
            if fracStr.count == 1 { fracStr += "0" }
            if let whole = Int(wholeStr), let frac = Int(fracStr) {
                let cents = whole * 100 + frac
                return cents > 0 ? cents : nil
            }
        }

        // US / UK style with dot decimal and comma thousands (e.g. "1,299.99")
        if let regex = try? NSRegularExpression(pattern: "^(\\d{1,3}(?:,\\d{3})+|\\d+)\\.(\\d{1,2})$"),
           let match = regex.firstMatch(in: trimmed, range: NSRange(trimmed.startIndex..., in: trimmed)),
           let wholeRange = Range(match.range(at: 1), in: trimmed),
           let fracRange = Range(match.range(at: 2), in: trimmed) {
            let wholeStr = trimmed[wholeRange].replacingOccurrences(of: ",", with: "")
            var fracStr = String(trimmed[fracRange])
            if fracStr.count == 1 { fracStr += "0" }
            if let whole = Int(wholeStr), let frac = Int(fracStr) {
                let cents = whole * 100 + frac
                return cents > 0 ? cents : nil
            }
        }

        // Whole thousands separated by dots or commas (e.g. "1.299" or "1,299")
        if let regex = try? NSRegularExpression(pattern: "^(\\d{1,3}(?:[.,\\s]\\d{3})+)$"),
           regex.firstMatch(in: trimmed, range: NSRange(trimmed.startIndex..., in: trimmed)) != nil {
            let digits = trimmed.filter { $0.isNumber }
            if let whole = Int(digits), whole > 0 {
                return whole * 100
            }
        }

        // Fallback: extract the first plausible monetary token embedded in text
        if let regex = try? NSRegularExpression(pattern: numberPattern),
           let match = regex.firstMatch(in: trimmed, range: NSRange(trimmed.startIndex..., in: trimmed)),
           let wholeRange = Range(match.range(at: 1), in: trimmed) {
            let wholeDigits = trimmed[wholeRange].filter { $0.isNumber }
            var fracVal = 0
            if match.range(at: 3).location != NSNotFound,
               let fracRange = Range(match.range(at: 3), in: trimmed) {
                var fracStr = String(trimmed[fracRange])
                if fracStr.count == 1 { fracStr += "0" }
                fracVal = Int(fracStr) ?? 0
            }
            if let whole = Int(wholeDigits) {
                let cents = whole * 100 + fracVal
                return cents > 0 ? cents : nil
            }
        }

        return nil
    }

    public static func detectCurrency(in text: String, fallback: String = "EUR") -> String {
        let lower = text.lowercased()
        if text.contains("€") || lower.contains("eur") { return "EUR" }
        if text.contains("£") || lower.contains("gbp") { return "GBP" }
        if lower.contains("ca$") || lower.contains("cad") { return "CAD" }
        if lower.contains("a$") || lower.contains("aud") { return "AUD" }
        if text.contains("$") || lower.contains("usd") { return "USD" }
        if lower.contains("zł") || lower.contains("pln") { return "PLN" }
        if lower.contains("sek") { return "SEK" }
        if text.contains("¥") || lower.contains("jpy") { return "JPY" }
        return fallback
    }
}
