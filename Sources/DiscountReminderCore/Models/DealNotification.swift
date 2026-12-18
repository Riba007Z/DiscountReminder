import Foundation

public enum DealNotificationKind: String, CaseIterable, Codable, Sendable {
    case priceDrop = "PriceDrop"
    case historicalLow = "HistoricalLow"
    case targetHit = "TargetPriceReached"
    case backInStock = "BackInStock"

    public var displayTitle: String {
        switch self {
        case .priceDrop: return "Price Drop"
        case .historicalLow: return "New Historical Low"
        case .targetHit: return "Target Price Hit"
        case .backInStock: return "Back in Stock"
        }
    }

    public var sfSymbol: String {
        switch self {
        case .priceDrop: return "arrow.down.circle.fill"
        case .historicalLow: return "star.circle.fill"
        case .targetHit: return "target"
        case .backInStock: return "checkmark.circle.fill"
        }
    }

    public static func parse(_ raw: String) -> DealNotificationKind {
        switch raw.lowercased() {
        case "historicallow", "historical_low": return .historicalLow
        case "targetpricereached", "targethit", "target_hit": return .targetHit
        case "backinstock", "back_in_stock": return .backInStock
        default: return .priceDrop
        }
    }
}

public struct DealNotification: Identifiable, Codable, Hashable, Sendable {
    public var id: Int64
    public var itemId: Int64
    public var itemTitle: String
    public var currency: String
    public var kind: DealNotificationKind
    public var oldPriceCents: Int
    public var newPriceCents: Int
    public var discountPercent: Int?
    public var isRead: Bool
    public var createdUtc: Date

    public init(
        id: Int64 = 0,
        itemId: Int64,
        itemTitle: String = "",
        currency: String = "EUR",
        kind: DealNotificationKind,
        oldPriceCents: Int,
        newPriceCents: Int,
        discountPercent: Int? = nil,
        isRead: Bool = false,
        createdUtc: Date = Date()
    ) {
        self.id = id
        self.itemId = itemId
        self.itemTitle = itemTitle
        self.currency = currency
        self.kind = kind
        self.oldPriceCents = oldPriceCents
        self.newPriceCents = newPriceCents
        self.discountPercent = discountPercent
        self.isRead = isRead
        self.createdUtc = createdUtc
    }

    public var formattedOldPrice: String {
        CurrencyFormatter.formatCents(oldPriceCents, currency: currency)
    }

    public var formattedNewPrice: String {
        CurrencyFormatter.formatCents(newPriceCents, currency: currency)
    }
}
