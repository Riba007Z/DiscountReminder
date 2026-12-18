import Foundation

public struct ComparisonOffer: Identifiable, Codable, Hashable, Sendable {
    public var id: String { "\(rank)-\(offerPageUrl)" }
    public let rank: Int
    public let sellerName: String
    public let priceCents: Int
    public let currency: String
    public let savingsPercentVsTracked: Int?
    public let savingsCentsVsTracked: Int?
    public let offerPageUrl: String

    public init(
        rank: Int,
        sellerName: String,
        priceCents: Int,
        currency: String = "EUR",
        savingsPercentVsTracked: Int? = nil,
        savingsCentsVsTracked: Int? = nil,
        offerPageUrl: String
    ) {
        self.rank = rank
        self.sellerName = sellerName
        self.priceCents = priceCents
        self.currency = currency
        self.savingsPercentVsTracked = savingsPercentVsTracked
        self.savingsCentsVsTracked = savingsCentsVsTracked
        self.offerPageUrl = offerPageUrl
    }

    public var isCheaperThanTracked: Bool {
        (savingsCentsVsTracked ?? 0) > 0
    }

    public var formattedPrice: String {
        CurrencyFormatter.formatCents(priceCents, currency: currency)
    }
}

public struct QuickSearchLink: Identifiable, Codable, Hashable, Sendable {
    public var id: String { "\(label)|\(url)" }
    public let label: String
    public let url: String

    public init(label: String, url: String) {
        self.label = label
        self.url = url
    }
}

public struct ComparisonSearchResult: Sendable {
    public let isSuccess: Bool
    public let matchedProductName: String?
    public let totalOffersFound: Int
    public let topOffers: [ComparisonOffer]
    public let comparisonPageUrl: String
    public let errorMessage: String?
    public let quickSearchLinks: [QuickSearchLink]

    public init(
        isSuccess: Bool,
        matchedProductName: String? = nil,
        totalOffersFound: Int = 0,
        topOffers: [ComparisonOffer] = [],
        comparisonPageUrl: String = "",
        errorMessage: String? = nil,
        quickSearchLinks: [QuickSearchLink] = []
    ) {
        self.isSuccess = isSuccess
        self.matchedProductName = matchedProductName
        self.totalOffersFound = totalOffersFound
        self.topOffers = topOffers
        self.comparisonPageUrl = comparisonPageUrl
        self.errorMessage = errorMessage
        self.quickSearchLinks = quickSearchLinks
    }
}
