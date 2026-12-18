import Foundation

public enum CurrencyFormatter {
    private static let lock = NSLock()
    private static var _eurToUsd: Double = 1.08
    private static var _eurToGbp: Double = 0.85

    public static let supportedCurrencies: [String] = [
        "EUR", "USD", "GBP", "CAD", "AUD", "PLN", "SEK", "JPY"
    ]

    public static func updateLiveRates(eurToUsd: Double, eurToGbp: Double) {
        lock.lock()
        defer { lock.unlock() }
        if eurToUsd > 0.5 && eurToUsd < 2.5 {
            _eurToUsd = eurToUsd
        }
        if eurToGbp > 0.4 && eurToGbp < 2.0 {
            _eurToGbp = eurToGbp
        }
    }

    private static func currentRates() -> (eurToUsd: Double, eurToGbp: Double) {
        lock.lock()
        defer { lock.unlock() }
        return (_eurToUsd, _eurToGbp)
    }

    public static func formatCents(_ cents: Int?, currency: String? = "EUR") -> String {
        guard let cents else { return "—" }
        let amount = Double(cents) / 100.0
        let code = (currency ?? "EUR").trimmingCharacters(in: .whitespacesAndNewlines).uppercased()

        let formatter = NumberFormatter()
        formatter.numberStyle = .currency

        switch code {
        case "USD":
            formatter.locale = Locale(identifier: "en_US")
            formatter.currencyCode = "USD"
            formatter.minimumFractionDigits = 2
            formatter.maximumFractionDigits = 2
            return formatter.string(from: NSNumber(value: amount)) ?? String(format: "$%.2f", amount)
        case "GBP":
            formatter.locale = Locale(identifier: "en_GB")
            formatter.currencyCode = "GBP"
            formatter.minimumFractionDigits = 2
            formatter.maximumFractionDigits = 2
            return formatter.string(from: NSNumber(value: amount)) ?? String(format: "£%.2f", amount)
        case "CAD":
            return String(format: "CA$%.2f", amount)
        case "AUD":
            return String(format: "A$%.2f", amount)
        case "PLN":
            return formatPlain(amount, suffix: " zł")
        case "SEK":
            return formatPlain(amount, suffix: " kr")
        case "JPY":
            let rounded = Int(amount.rounded())
            let nf = NumberFormatter()
            nf.numberStyle = .decimal
            nf.maximumFractionDigits = 0
            nf.locale = Locale(identifier: "en_US")
            return "¥" + (nf.string(from: NSNumber(value: rounded)) ?? "\(rounded)")
        default:
            formatter.locale = Locale(identifier: "de_DE")
            formatter.currencyCode = "EUR"
            formatter.minimumFractionDigits = 2
            formatter.maximumFractionDigits = 2
            return formatter.string(from: NSNumber(value: amount)) ?? String(format: "%.2f €", amount)
        }
    }

    private static func formatPlain(_ amount: Double, suffix: String) -> String {
        let nf = NumberFormatter()
        nf.numberStyle = .decimal
        nf.locale = Locale(identifier: "en_US")
        nf.minimumFractionDigits = 2
        nf.maximumFractionDigits = 2
        return (nf.string(from: NSNumber(value: amount)) ?? String(format: "%.2f", amount)) + suffix
    }

    public static func toApproxEurCents(_ cents: Int, currency: String?) -> Int {
        let rates = currentRates()
        let code = (currency ?? "EUR").trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
        let factor: Double
        switch code {
        case "USD": factor = 1.0 / rates.eurToUsd
        case "GBP": factor = 1.0 / rates.eurToGbp
        case "CAD": factor = 0.68
        case "AUD": factor = 0.61
        case "PLN": factor = 0.23
        case "SEK": factor = 0.088
        case "JPY": factor = 0.0062
        default: factor = 1.0
        }
        return Int((Double(cents) * factor).rounded())
    }

    public static func convertCents(_ cents: Int, from fromCurrency: String?, to toCurrency: String?) -> Int {
        let from = (fromCurrency?.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty == false)
            ? fromCurrency!.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
            : "EUR"
        let to = (toCurrency?.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty == false)
            ? toCurrency!.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
            : "EUR"

        if from == to { return cents }

        let rates = currentRates()
        let eurCents = toApproxEurCents(cents, currency: from)
        switch to {
        case "USD": return Int((Double(eurCents) * rates.eurToUsd).rounded())
        case "GBP": return Int((Double(eurCents) * rates.eurToGbp).rounded())
        case "CAD": return Int((Double(eurCents) / 0.68).rounded())
        case "AUD": return Int((Double(eurCents) / 0.61).rounded())
        case "PLN": return Int((Double(eurCents) / 0.23).rounded())
        case "SEK": return Int((Double(eurCents) / 0.088).rounded())
        case "JPY": return Int((Double(eurCents) / 0.0062).rounded())
        default: return eurCents
        }
    }
}
