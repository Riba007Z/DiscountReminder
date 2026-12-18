import Foundation

public enum HtmlEntityDecoder {
    private static let namedEntities: [String: String] = [
        "&amp;": "&",
        "&lt;": "<",
        "&gt;": ">",
        "&quot;": "\"",
        "&apos;": "'",
        "&#39;": "'",
        "&nbsp;": " ",
        "&euro;": "€",
        "&pound;": "£",
        "&yen;": "¥",
        "&ndash;": "–",
        "&mdash;": "—",
        "&hellip;": "…"
    ]

    public static func decode(_ input: String) -> String {
        var result = input
        for (entity, replacement) in namedEntities {
            result = result.replacingOccurrences(of: entity, with: replacement)
        }

        // Numeric decimal entities &#123;
        if let decimalRegex = try? NSRegularExpression(pattern: "&#(\\d+);") {
            let matches = decimalRegex.matches(
                in: result,
                range: NSRange(result.startIndex..., in: result)
            ).reversed()
            for match in matches {
                if let wholeRange = Range(match.range, in: result),
                   let numRange = Range(match.range(at: 1), in: result),
                   let code = UInt32(result[numRange]),
                   let scalar = UnicodeScalar(code) {
                    result.replaceSubrange(wholeRange, with: String(scalar))
                }
            }
        }

        // Numeric hex entities &#x1F;
        if let hexRegex = try? NSRegularExpression(pattern: "&#[xX]([0-9a-fA-F]+);") {
            let matches = hexRegex.matches(
                in: result,
                range: NSRange(result.startIndex..., in: result)
            ).reversed()
            for match in matches {
                if let wholeRange = Range(match.range, in: result),
                   let numRange = Range(match.range(at: 1), in: result),
                   let code = UInt32(result[numRange], radix: 16),
                   let scalar = UnicodeScalar(code) {
                    result.replaceSubrange(wholeRange, with: String(scalar))
                }
            }
        }

        return result
    }

    public static func stripTags(_ html: String) -> String {
        var text = html
        if let tagRegex = try? NSRegularExpression(pattern: "<[^>]+>") {
            text = tagRegex.stringByReplacingMatches(
                in: text,
                range: NSRange(text.startIndex..., in: text),
                withTemplate: " "
            )
        }
        text = decode(text)
        if let wsRegex = try? NSRegularExpression(pattern: "\\s+") {
            text = wsRegex.stringByReplacingMatches(
                in: text,
                range: NSRange(text.startIndex..., in: text),
                withTemplate: " "
            )
        }
        return text.trimmingCharacters(in: .whitespacesAndNewlines)
    }
}
