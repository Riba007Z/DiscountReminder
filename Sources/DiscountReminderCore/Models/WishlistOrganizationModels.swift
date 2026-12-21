import Foundation

public struct ItemGroup: Identifiable, Codable, Hashable, Sendable {
    public var id: Int64
    public var name: String
    public var createdUtc: Date
    public var excludeFromTotal: Bool
    public var colorHex: String

    public init(
        id: Int64 = 0,
        name: String,
        createdUtc: Date = Date(),
        excludeFromTotal: Bool = false,
        colorHex: String = "#0A84FF"
    ) {
        self.id = id
        self.name = name
        self.createdUtc = createdUtc
        self.excludeFromTotal = excludeFromTotal
        self.colorHex = colorHex
    }

    public static let paletteHexes: [String] = [
        "#0A84FF", "#30D158", "#FF9F0A", "#FF453A",
        "#BF5AF2", "#64D2FF", "#FF375F", "#FFD60A"
    ]
}

public struct TrackedItemSource: Identifiable, Codable, Hashable, Sendable {
    public var id: Int64
    public var itemId: Int64
    public var sourceName: String
    public var url: String
    public var colorHex: String
    public var currency: String
    public var currentPriceCents: Int?
    public var lastCheckedUtc: Date?
    public var createdUtc: Date

    public init(
        id: Int64 = 0,
        itemId: Int64,
        sourceName: String,
        url: String,
        colorHex: String = "#0A84FF",
        currency: String = "EUR",
        currentPriceCents: Int? = nil,
        lastCheckedUtc: Date? = nil,
        createdUtc: Date = Date()
    ) {
        self.id = id
        self.itemId = itemId
        self.sourceName = sourceName
        self.url = url
        self.colorHex = colorHex
        self.currency = currency
        self.currentPriceCents = currentPriceCents
        self.lastCheckedUtc = lastCheckedUtc
        self.createdUtc = createdUtc
    }

    public var formattedCurrentPrice: String {
        CurrencyFormatter.formatCents(currentPriceCents, currency: currency)
    }

    public static let sourcePaletteHexes: [String] = [
        "#BF5AF2", "#FF375F", "#64D2FF", "#0A84FF", "#F97316", "#EC4899"
    ]

    public static func nextColorHex(excluding usedHexes: [String]) -> String {
        let normalizedUsed = Set(usedHexes.map { $0.uppercased() })
        if let unused = sourcePaletteHexes.first(where: { !normalizedUsed.contains($0.uppercased()) }) {
            return unused
        }
        return sourcePaletteHexes[usedHexes.count % sourcePaletteHexes.count]
    }

    public func displayColorHex(primaryHex: String) -> String {
        let upper = colorHex.uppercased()
        let isLegacyGreen = upper == "#30D158"
        let collidesWithPrimary = upper == primaryHex.uppercased()
        if isLegacyGreen || collidesWithPrimary {
            let idx = Int(abs(id)) % Self.sourcePaletteHexes.count
            let candidate = Self.sourcePaletteHexes[idx]
            if candidate.uppercased() != primaryHex.uppercased() {
                return candidate
            }
            return Self.sourcePaletteHexes[(idx + 1) % Self.sourcePaletteHexes.count]
        }
        return colorHex
    }
}

public struct SourcePricePoint: Identifiable, Codable, Hashable, Sendable {
    public var id: Int64
    public var sourceId: Int64
    public var recordedDate: String
    public var priceCents: Int
    public var recordedUtc: Date

    public init(
        id: Int64 = 0,
        sourceId: Int64,
        recordedDate: String,
        priceCents: Int,
        recordedUtc: Date = Date()
    ) {
        self.id = id
        self.sourceId = sourceId
        self.recordedDate = recordedDate
        self.priceCents = priceCents
        self.recordedUtc = recordedUtc
    }

    public var date: Date {
        DateFormatting.dateOnly(from: recordedDate) ?? recordedUtc
    }
}

public enum WishlistSortOption: String, CaseIterable, Codable, Sendable, Identifiable {
    case recentlyAdded = "RecentlyAdded"
    case priorityHighToLow = "PriorityHighToLow"
    case priorityLowToHigh = "PriorityLowToHigh"
    case nameAsc = "NameAsc"
    case nameDesc = "NameDesc"
    case priceLowToHigh = "PriceLowToHigh"
    case priceHighToLow = "PriceHighToLow"
    case biggestDiscount = "BiggestDiscount"

    public var id: String { rawValue }

    public var displayName: String {
        switch self {
        case .recentlyAdded: return "Recently Added"
        case .priorityHighToLow: return "Priority (High → Low)"
        case .priorityLowToHigh: return "Priority (Low → High)"
        case .nameAsc: return "Name (A → Z)"
        case .nameDesc: return "Name (Z → A)"
        case .priceLowToHigh: return "Price (Low → High)"
        case .priceHighToLow: return "Price (High → Low)"
        case .biggestDiscount: return "Biggest Discount"
        }
    }

    public static func parse(_ raw: String?) -> WishlistSortOption {
        guard let raw, let found = allCases.first(where: { $0.rawValue.caseInsensitiveCompare(raw) == .orderedSame }) else {
            return .recentlyAdded
        }
        return found
    }
}
