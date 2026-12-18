import Foundation

public struct TrackedItem: Identifiable, Codable, Hashable, Sendable {
    public var id: Int64
    public var shopId: String
    public var externalId: String
    public var url: String
    public var title: String
    public var imageUrl: String?
    public var currency: String
    public var currentPriceCents: Int?
    public var originalPriceCents: Int?
    public var discountPercent: Int?
    public var lowestPriceCents: Int?
    public var lastNotifiedPriceCents: Int?
    public var lastCheckedUtc: Date?
    public var lastError: String?
    public var createdUtc: Date
    public var category: ProductCategory
    public var isFavorite: Bool
    public var groupId: Int64?
    public var targetPriceCents: Int?
    public var priority: Int
    public var notes: String?
    public var ean: String?
    public var isMuted: Bool
    public var isInStock: Bool

    public init(
        id: Int64 = 0,
        shopId: String,
        externalId: String,
        url: String,
        title: String,
        imageUrl: String? = nil,
        currency: String = "EUR",
        currentPriceCents: Int? = nil,
        originalPriceCents: Int? = nil,
        discountPercent: Int? = nil,
        lowestPriceCents: Int? = nil,
        lastNotifiedPriceCents: Int? = nil,
        lastCheckedUtc: Date? = nil,
        lastError: String? = nil,
        createdUtc: Date = Date(),
        category: ProductCategory = .all,
        isFavorite: Bool = false,
        groupId: Int64? = nil,
        targetPriceCents: Int? = nil,
        priority: Int = 0,
        notes: String? = nil,
        ean: String? = nil,
        isMuted: Bool = false,
        isInStock: Bool = true
    ) {
        self.id = id
        self.shopId = shopId
        self.externalId = externalId
        self.url = url
        self.title = title
        self.imageUrl = imageUrl
        self.currency = currency
        self.currentPriceCents = currentPriceCents
        self.originalPriceCents = originalPriceCents
        self.discountPercent = discountPercent
        self.lowestPriceCents = lowestPriceCents
        self.lastNotifiedPriceCents = lastNotifiedPriceCents
        self.lastCheckedUtc = lastCheckedUtc
        self.lastError = lastError
        self.createdUtc = createdUtc
        self.category = category
        self.isFavorite = isFavorite
        self.groupId = groupId
        self.targetPriceCents = targetPriceCents
        self.priority = priority
        self.notes = notes
        self.ean = ean
        self.isMuted = isMuted
        self.isInStock = isInStock
    }

    public var isOutOfStock: Bool { !isInStock }

    public var isAtHistoricalLow: Bool {
        guard let current = currentPriceCents, let lowest = lowestPriceCents else { return false }
        return current <= lowest
    }

    public var isDiscounted: Bool {
        guard let original = originalPriceCents, let current = currentPriceCents else { return false }
        return original > current
    }

    public var savingsCents: Int {
        guard let original = originalPriceCents, let current = currentPriceCents, original > current else { return 0 }
        return original - current
    }

    public var hasTargetPrice: Bool {
        guard let target = targetPriceCents else { return false }
        return target > 0
    }

    public var isTargetHit: Bool {
        guard let target = targetPriceCents, target > 0, let current = currentPriceCents else { return false }
        return current <= target
    }

    public var targetProgressPercent: Double {
        guard let target = targetPriceCents, target > 0, let current = currentPriceCents, current > 0 else {
            return 0
        }
        if current <= target { return 100 }
        let ratio = (Double(target) / Double(current)) * 100.0
        return min(99, max(5, (ratio * 10).rounded() / 10))
    }

    public var targetProgressText: String {
        guard let target = targetPriceCents, target > 0, let current = currentPriceCents else {
            return ""
        }
        let diff = current - target
        if diff <= 0 {
            return "Target hit!"
        }
        return "\(CurrencyFormatter.formatCents(diff, currency: currency)) above target"
    }

    public var hasPriority: Bool { priority >= 1 && priority <= 5 }
    public var hasNotes: Bool { !(notes?.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ?? true) }
    public var hasEan: Bool { !(ean?.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ?? true) }

    public var priorityColorHex: String {
        switch priority {
        case 1: return "#30D158"
        case 2: return "#84CC16"
        case 3: return "#FFD60A"
        case 4: return "#FF9F0A"
        case 5: return "#FF453A"
        default: return "#636366"
        }
    }

    public var priorityTooltip: String {
        switch priority {
        case 1: return "Priority 1/5 (Low)"
        case 2: return "Priority 2/5 (Normal)"
        case 3: return "Priority 3/5 (Medium)"
        case 4: return "Priority 4/5 (High)"
        case 5: return "Priority 5/5 (Urgent)"
        default: return "No priority set"
        }
    }

    public var formattedCurrentPrice: String {
        CurrencyFormatter.formatCents(currentPriceCents, currency: currency)
    }

    public var formattedOriginalPrice: String {
        CurrencyFormatter.formatCents(originalPriceCents, currency: currency)
    }

    public var formattedLowestPrice: String {
        CurrencyFormatter.formatCents(lowestPriceCents, currency: currency)
    }

    public var formattedTargetPrice: String {
        CurrencyFormatter.formatCents(targetPriceCents, currency: currency)
    }
}
