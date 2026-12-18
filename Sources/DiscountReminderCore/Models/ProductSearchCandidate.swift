import Foundation

public enum SearchSortOption: String, CaseIterable, Codable, Sendable, Identifiable {
    case relevance = "Relevance"
    case priceLowToHigh = "Price (Low → High)"
    case priceHighToLow = "Price (High → Low)"
    case nameAsc = "Name (A → Z)"
    case nameDesc = "Name (Z → A)"

    public var id: String { rawValue }

    public var displayName: String { rawValue }
}

public struct ProductSearchCandidate: Identifiable, Codable, Hashable, Sendable {
    public var id: String { url }
    public let title: String
    public let url: String
    public let storeName: String
    public let imageUrl: String?
    public let priceCents: Int?
    public let currency: String
    public let relevanceScore: Double
    public let isUsed: Bool

    public init(
        title: String,
        url: String,
        storeName: String,
        imageUrl: String? = nil,
        priceCents: Int? = nil,
        currency: String = "EUR",
        relevanceScore: Double = 0.0,
        isUsed: Bool = false
    ) {
        self.title = title
        self.url = url
        self.storeName = storeName
        self.imageUrl = imageUrl
        self.priceCents = priceCents
        self.currency = currency
        self.relevanceScore = relevanceScore
        self.isUsed = isUsed
    }

    public var formattedPrice: String {
        CurrencyFormatter.formatCents(priceCents, currency: currency)
    }
}
