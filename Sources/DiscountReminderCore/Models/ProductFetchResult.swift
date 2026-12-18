import Foundation

public enum FetchErrorKind: String, Codable, Sendable {
    case none
    case invalidUrl
    case rateLimitedOrBlocked
    case productUnavailable
    case networkOrParseError
}

public struct ProductFetchResult: Sendable {
    public let isSuccess: Bool
    public let title: String?
    public let imageUrl: String?
    public let currentPriceCents: Int?
    public let originalPriceCents: Int?
    public let discountPercent: Int?
    public let currency: String
    public let errorKind: FetchErrorKind
    public let errorMessage: String?
    public let ean: String?
    public let isInStock: Bool

    public init(
        isSuccess: Bool,
        title: String? = nil,
        imageUrl: String? = nil,
        currentPriceCents: Int? = nil,
        originalPriceCents: Int? = nil,
        discountPercent: Int? = nil,
        currency: String = "EUR",
        errorKind: FetchErrorKind = .none,
        errorMessage: String? = nil,
        ean: String? = nil,
        isInStock: Bool = true
    ) {
        self.isSuccess = isSuccess
        self.title = title
        self.imageUrl = imageUrl
        self.currentPriceCents = currentPriceCents
        self.originalPriceCents = originalPriceCents
        self.discountPercent = discountPercent
        self.currency = currency
        self.errorKind = errorKind
        self.errorMessage = errorMessage
        self.ean = ean
        self.isInStock = isInStock
    }

    public static func success(
        title: String,
        imageUrl: String? = nil,
        currentPriceCents: Int,
        originalPriceCents: Int? = nil,
        discountPercent: Int? = nil,
        currency: String = "EUR",
        ean: String? = nil,
        isInStock: Bool = true
    ) -> ProductFetchResult {
        var computedDiscount = discountPercent
        if computedDiscount == nil, let orig = originalPriceCents, orig > currentPriceCents, orig > 0 {
            computedDiscount = Int(((Double(orig - currentPriceCents) * 100.0) / Double(orig)).rounded())
        }
        return ProductFetchResult(
            isSuccess: true,
            title: title,
            imageUrl: imageUrl,
            currentPriceCents: currentPriceCents,
            originalPriceCents: originalPriceCents,
            discountPercent: computedDiscount,
            currency: currency.uppercased(),
            errorKind: .none,
            errorMessage: nil,
            ean: ean,
            isInStock: isInStock
        )
    }

    public static func failure(_ kind: FetchErrorKind, _ message: String) -> ProductFetchResult {
        ProductFetchResult(
            isSuccess: false,
            errorKind: kind,
            errorMessage: message
        )
    }
}
