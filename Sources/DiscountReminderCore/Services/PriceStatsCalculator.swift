import Foundation

public enum DealVerdictKind: String, Sendable {
    case insufficientData
    case bestPriceEver
    case greatDeal
    case fairPrice
    case aboveAverage
}

public struct PriceStatsSummary: Sendable {
    public let lowCents: Int?
    public let avgCents: Int?
    public let highCents: Int?
    public let percentVsAvg: Int?
    public let verdict: DealVerdictKind
    public let verdictLabel: String
    public let verdictColorHex: String
    public let currency: String

    public init(
        lowCents: Int?,
        avgCents: Int?,
        highCents: Int?,
        percentVsAvg: Int?,
        verdict: DealVerdictKind,
        verdictLabel: String,
        verdictColorHex: String,
        currency: String
    ) {
        self.lowCents = lowCents
        self.avgCents = avgCents
        self.highCents = highCents
        self.percentVsAvg = percentVsAvg
        self.verdict = verdict
        self.verdictLabel = verdictLabel
        self.verdictColorHex = verdictColorHex
        self.currency = currency
    }

    public var formattedLow: String { CurrencyFormatter.formatCents(lowCents, currency: currency) }
    public var formattedAvg: String { CurrencyFormatter.formatCents(avgCents, currency: currency) }
    public var formattedHigh: String { CurrencyFormatter.formatCents(highCents, currency: currency) }
}

public enum PriceStatsCalculator {
    public static func calculate(
        history: [PricePoint],
        currentPriceCents: Int?,
        currency: String = "EUR"
    ) -> PriceStatsSummary {
        var values = history.map(\.priceCents).filter { $0 > 0 }
        if values.isEmpty, let current = currentPriceCents, current > 0 {
            values.append(current)
        }
        guard !values.isEmpty else {
            return PriceStatsSummary(
                lowCents: nil,
                avgCents: nil,
                highCents: nil,
                percentVsAvg: nil,
                verdict: .insufficientData,
                verdictLabel: "No Data",
                verdictColorHex: "#8E8E93",
                currency: currency
            )
        }

        let low = values.min()!
        let high = values.max()!
        let avg = Int((Double(values.reduce(0, +)) / Double(values.count)).rounded())

        guard let current = currentPriceCents, current > 0, values.count >= 2, avg > 0 else {
            return PriceStatsSummary(
                lowCents: low,
                avgCents: avg,
                highCents: high,
                percentVsAvg: 0,
                verdict: .insufficientData,
                verdictLabel: "Tracking…",
                verdictColorHex: "#8E8E93",
                currency: currency
            )
        }

        let pctVsAvg = Int(((Double(current - avg) / Double(avg)) * 100.0).rounded())

        if current <= low && high > low {
            return PriceStatsSummary(
                lowCents: low,
                avgCents: avg,
                highCents: high,
                percentVsAvg: pctVsAvg,
                verdict: .bestPriceEver,
                verdictLabel: "Best Price Ever",
                verdictColorHex: "#30D158",
                currency: currency
            )
        }

        if pctVsAvg <= -6 {
            return PriceStatsSummary(
                lowCents: low,
                avgCents: avg,
                highCents: high,
                percentVsAvg: pctVsAvg,
                verdict: .greatDeal,
                verdictLabel: "Great Deal (\(pctVsAvg)% vs avg)",
                verdictColorHex: "#30D158",
                currency: currency
            )
        }

        if pctVsAvg >= 6 {
            return PriceStatsSummary(
                lowCents: low,
                avgCents: avg,
                highCents: high,
                percentVsAvg: pctVsAvg,
                verdict: .aboveAverage,
                verdictLabel: "Above Avg (+\(pctVsAvg)%)",
                verdictColorHex: "#FF9F0A",
                currency: currency
            )
        }

        return PriceStatsSummary(
            lowCents: low,
            avgCents: avg,
            highCents: high,
            percentVsAvg: pctVsAvg,
            verdict: .fairPrice,
            verdictLabel: "Fair Price",
            verdictColorHex: "#0A84FF",
            currency: currency
        )
    }
}
