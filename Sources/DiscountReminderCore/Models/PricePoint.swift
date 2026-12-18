import Foundation

public struct PricePoint: Identifiable, Codable, Hashable, Sendable {
    public var id: Int64
    public var itemId: Int64
    /// Stored as "yyyy-MM-dd" for SQLite compatibility with the Windows app.
    public var recordedDate: String
    public var priceCents: Int
    public var originalPriceCents: Int?
    public var recordedUtc: Date

    public init(
        id: Int64 = 0,
        itemId: Int64,
        recordedDate: String,
        priceCents: Int,
        originalPriceCents: Int? = nil,
        recordedUtc: Date = Date()
    ) {
        self.id = id
        self.itemId = itemId
        self.recordedDate = recordedDate
        self.priceCents = priceCents
        self.originalPriceCents = originalPriceCents
        self.recordedUtc = recordedUtc
    }

    public var date: Date {
        DateFormatting.dateOnly(from: recordedDate) ?? recordedUtc
    }
}

public enum DateFormatting {
    public static func dateOnlyString(from date: Date, calendar: Calendar = .current) -> String {
        let comps = calendar.dateComponents([.year, .month, .day], from: date)
        let y = comps.year ?? 1970
        let m = comps.month ?? 1
        let d = comps.day ?? 1
        return String(format: "%04d-%02d-%02d", y, m, d)
    }

    public static func dateOnly(from string: String) -> Date? {
        let df = DateFormatter()
        df.locale = Locale(identifier: "en_US_POSIX")
        df.calendar = Calendar(identifier: .gregorian)
        df.timeZone = TimeZone.current
        df.dateFormat = "yyyy-MM-dd"
        return df.date(from: string)
    }

    public static func iso8601String(from date: Date) -> String {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return f.string(from: date)
    }

    public static func date(fromISO8601 string: String?) -> Date? {
        guard let string, !string.isEmpty else { return nil }
        let f1 = ISO8601DateFormatter()
        f1.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let d = f1.date(from: string) { return d }

        let f2 = ISO8601DateFormatter()
        f2.formatOptions = [.withInternetDateTime]
        if let d = f2.date(from: string) { return d }

        // Handle .NET DateTimeOffset strings with extra fractional digits
        let df = DateFormatter()
        df.locale = Locale(identifier: "en_US_POSIX")
        df.dateFormat = "yyyy-MM-dd'T'HH:mm:ss.SSSSSSSXXXXX"
        if let d = df.date(from: string) { return d }
        df.dateFormat = "yyyy-MM-dd'T'HH:mm:ss.SSSSSSXXXXX"
        if let d = df.date(from: string) { return d }
        df.dateFormat = "yyyy-MM-dd'T'HH:mm:ssXXXXX"
        return df.date(from: string)
    }
}
