import Foundation

public protocol DealNotifier: Sendable {
    func notify(item: TrackedItem, kind: DealNotificationKind, oldPriceCents: Int, newPriceCents: Int, discountPercent: Int?)
}

public struct NoOpDealNotifier: DealNotifier {
    public init() {}
    public func notify(item: TrackedItem, kind: DealNotificationKind, oldPriceCents: Int, newPriceCents: Int, discountPercent: Int?) {}
}

public protocol BrowserFallbackFetcher: Sendable {
    func fetchViaHiddenBrowser(url: URL) async -> ProductFetchResult?
}

public struct AddItemResult: Sendable {
    public let isSuccess: Bool
    public let isDuplicate: Bool
    public let item: TrackedItem?
    public let errorMessage: String?

    public init(isSuccess: Bool, isDuplicate: Bool, item: TrackedItem?, errorMessage: String?) {
        self.isSuccess = isSuccess
        self.isDuplicate = isDuplicate
        self.item = item
        self.errorMessage = errorMessage
    }
}

public struct RefreshItemResult: Sendable {
    public let isSuccess: Bool
    public let item: TrackedItem?
    public let triggeredAlert: DealNotificationKind?
    public let errorMessage: String?

    public init(isSuccess: Bool, item: TrackedItem?, triggeredAlert: DealNotificationKind? = nil, errorMessage: String? = nil) {
        self.isSuccess = isSuccess
        self.item = item
        self.triggeredAlert = triggeredAlert
        self.errorMessage = errorMessage
    }
}

public struct RefreshProgress: Sendable {
    public let completed: Int
    public let total: Int
    public let currentTitle: String

    public init(completed: Int, total: Int, currentTitle: String) {
        self.completed = completed
        self.total = total
        self.currentTitle = currentTitle
    }
}

public final class PriceCheckService: @unchecked Sendable {
    private let repo: DiscountRepository
    private let shops: ShopRegistry
    private let notifier: DealNotifier
    private let nowProvider: @Sendable () -> Date
    private let browserFallback: BrowserFallbackFetcher?

    public init(
        repo: DiscountRepository,
        shops: ShopRegistry,
        notifier: DealNotifier = NoOpDealNotifier(),
        nowProvider: @escaping @Sendable () -> Date = { Date() },
        browserFallback: BrowserFallbackFetcher? = nil
    ) {
        self.repo = repo
        self.shops = shops
        self.notifier = notifier
        self.nowProvider = nowProvider
        self.browserFallback = browserFallback
    }

    public func addItem(rawURL: String, category: ProductCategory = .all) async -> AddItemResult {
        var trimmed = rawURL.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            return AddItemResult(isSuccess: false, isDuplicate: false, item: nil, errorMessage: "Please paste a product URL.")
        }
        if !trimmed.lowercased().hasPrefix("http://") && !trimmed.lowercased().hasPrefix("https://") {
            trimmed = "https://" + trimmed
        }
        guard let url = URL(string: trimmed), url.host != nil else {
            return AddItemResult(isSuccess: false, isDuplicate: false, item: nil, errorMessage: "That does not look like a valid URL.")
        }

        let provider = shops.resolve(for: url)
        guard provider.canHandle(url: url) else {
            return AddItemResult(isSuccess: false, isDuplicate: false, item: nil, errorMessage: "Please enter a valid \(provider.displayName) product URL.")
        }

        let resolvedURL = await provider.resolveFinalURL(url)
        guard let externalId = provider.extractExternalId(from: resolvedURL), !externalId.isEmpty else {
            return AddItemResult(isSuccess: false, isDuplicate: false, item: nil, errorMessage: "Could not identify a product ID in that URL.")
        }

        let storeId = provider.getStoreId(for: resolvedURL)
        if let existing = try? repo.getItemByExternalId(shopId: storeId, externalId: externalId) {
            return AddItemResult(isSuccess: false, isDuplicate: true, item: existing, errorMessage: "This item is already in your wishlist.")
        }

        let canonicalString = provider.buildCanonicalURL(resolvedURL: resolvedURL, externalId: externalId)
        guard let canonicalURL = URL(string: canonicalString) else {
            return AddItemResult(isSuccess: false, isDuplicate: false, item: nil, errorMessage: "Could not build canonical product URL.")
        }

        let fetched = await provider.fetchProduct(url: canonicalURL)
        guard fetched.isSuccess, let price = fetched.currentPriceCents, let title = fetched.title, !title.isEmpty else {
            return AddItemResult(isSuccess: false, isDuplicate: false, item: nil, errorMessage: fetched.errorMessage ?? "Could not fetch product details.")
        }

        if let ean = fetched.ean, !ean.isEmpty, let eanMatch = try? repo.getItemByEan(ean) {
            return AddItemResult(
                isSuccess: false,
                isDuplicate: true,
                item: eanMatch,
                errorMessage: "Already tracking this product from \(eanMatch.shopId). Add this store as a comparison source instead."
            )
        }

        return persistNewItem(
            storeId: storeId,
            externalId: externalId,
            canonicalURL: canonicalString,
            title: title,
            fetched: fetched,
            price: price,
            category: category
        )
    }

    public func saveCapturedItem(
        rawURL: String,
        captured: ProductFetchResult,
        category: ProductCategory = .all
    ) -> AddItemResult {
        guard captured.isSuccess, let price = captured.currentPriceCents, let title = captured.title, !title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return AddItemResult(isSuccess: false, isDuplicate: false, item: nil, errorMessage: captured.errorMessage ?? "Captured product data is incomplete.")
        }

        var trimmed = rawURL.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.lowercased().hasPrefix("http://") && !trimmed.lowercased().hasPrefix("https://") {
            trimmed = "https://" + trimmed
        }
        guard let url = URL(string: trimmed), url.host != nil else {
            return AddItemResult(isSuccess: false, isDuplicate: false, item: nil, errorMessage: "Invalid product URL.")
        }

        let provider = shops.resolve(for: url)
        let externalId = provider.extractExternalId(from: url) ?? "\(url.host?.lowercased() ?? "shop")\(url.path)"
        let storeId = provider.getStoreId(for: url)
        let canonicalString = provider.buildCanonicalURL(resolvedURL: url, externalId: externalId)

        if let existing = try? repo.getItemByExternalId(shopId: storeId, externalId: externalId) {
            let result = applyFetchedResult(to: existing, fetched: captured)
            return AddItemResult(isSuccess: true, isDuplicate: true, item: result.item ?? existing, errorMessage: nil)
        }

        return persistNewItem(
            storeId: storeId,
            externalId: externalId,
            canonicalURL: canonicalString,
            title: title.trimmingCharacters(in: .whitespacesAndNewlines),
            fetched: captured,
            price: price,
            category: category
        )
    }

    private func persistNewItem(
        storeId: String,
        externalId: String,
        canonicalURL: String,
        title: String,
        fetched: ProductFetchResult,
        price: Int,
        category: ProductCategory
    ) -> AddItemResult {
        let now = nowProvider()
        let dateKey = DateFormatting.dateOnlyString(from: now)
        let newItem = TrackedItem(
            shopId: storeId,
            externalId: externalId,
            url: canonicalURL,
            title: title,
            imageUrl: fetched.imageUrl,
            currency: fetched.currency,
            currentPriceCents: price,
            originalPriceCents: fetched.originalPriceCents,
            discountPercent: fetched.discountPercent,
            lowestPriceCents: price,
            lastNotifiedPriceCents: nil,
            lastCheckedUtc: now,
            lastError: nil,
            createdUtc: now,
            category: category,
            ean: fetched.ean,
            isInStock: fetched.isInStock
        )

        do {
            let id = try repo.insertItem(newItem)
            try repo.upsertDailyPrice(
                itemId: id,
                recordedDate: dateKey,
                priceCents: price,
                originalPriceCents: fetched.originalPriceCents,
                recordedUtc: now
            )
            var saved = newItem
            saved.id = id
            return AddItemResult(isSuccess: true, isDuplicate: false, item: saved, errorMessage: nil)
        } catch {
            return AddItemResult(isSuccess: false, isDuplicate: false, item: nil, errorMessage: error.localizedDescription)
        }
    }

    public func refreshItem(_ item: TrackedItem) async -> RefreshItemResult {
        guard let url = URL(string: item.url) else {
            return RefreshItemResult(isSuccess: false, item: item, errorMessage: "Stored URL is invalid.")
        }
        let provider = shops.resolve(for: url)
        var fetched = await provider.fetchProduct(url: url)

        if !fetched.isSuccess,
           let browserFallback,
           (fetched.errorKind == .rateLimitedOrBlocked || fetched.errorKind == .networkOrParseError),
           let browserResult = await browserFallback.fetchViaHiddenBrowser(url: url),
           browserResult.isSuccess,
           browserResult.currentPriceCents != nil {
            fetched = browserResult
        }

        if !fetched.isSuccess {
            if fetched.errorKind == .productUnavailable {
                try? repo.updateItemStockStatus(id: item.id, isInStock: false, checkedUtc: nowProvider())
                let updated = try? repo.getItemById(item.id)
                return RefreshItemResult(isSuccess: false, item: updated ?? item, errorMessage: fetched.errorMessage)
            }
            let message = fetched.errorMessage ?? "Could not refresh price."
            try? repo.updateItemError(id: item.id, error: message, checkedUtc: nowProvider())
            let updated = try? repo.getItemById(item.id)
            return RefreshItemResult(isSuccess: false, item: updated ?? item, errorMessage: message)
        }

        let applied = applyFetchedResult(to: item, fetched: fetched)
        await refreshItemSources(itemId: item.id)
        return applied
    }

    @discardableResult
    public func applyFetchedResult(to item: TrackedItem, fetched: ProductFetchResult) -> RefreshItemResult {
        guard let newPrice = fetched.currentPriceCents else {
            return RefreshItemResult(isSuccess: false, item: item, errorMessage: "Missing price in fetched data.")
        }

        let now = nowProvider()
        let dateKey = DateFormatting.dateOnlyString(from: now)
        let settings = (try? repo.getSettings()) ?? .default

        let previousPrice = item.currentPriceCents
        let previousLowest = item.lowestPriceCents
        var lastNotifiedPrice = item.lastNotifiedPriceCents

        var alertKind: DealNotificationKind?
        var alertOldPrice = 0

        if !item.isMuted {
            if !item.isInStock && fetched.isInStock {
                alertKind = .backInStock
                alertOldPrice = previousPrice ?? newPrice
                lastNotifiedPrice = newPrice
            } else if let target = item.targetPriceCents, target > 0, newPrice <= target, newPrice != lastNotifiedPrice {
                alertKind = .targetHit
                alertOldPrice = target
                lastNotifiedPrice = newPrice
            } else if let prevLow = previousLowest, newPrice < prevLow {
                alertKind = .historicalLow
                alertOldPrice = prevLow
                lastNotifiedPrice = newPrice
            } else if !settings.historicalLowOnly,
                      let prev = previousPrice,
                      newPrice < prev,
                      newPrice != lastNotifiedPrice {
                let dropPct = prev > 0 ? Int(((Double(prev - newPrice) * 100.0) / Double(prev)).rounded()) : 0
                if dropPct >= settings.minDropPercent {
                    alertKind = .priceDrop
                    alertOldPrice = prev
                    lastNotifiedPrice = newPrice
                }
            }
        }

        let newLowest = min(previousLowest ?? newPrice, newPrice)
        let resolvedTitle = item.title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            ? (fetched.title ?? item.title)
            : item.title

        do {
            try repo.updateItemAfterCheck(
                id: item.id,
                title: resolvedTitle,
                imageUrl: fetched.imageUrl,
                currency: fetched.currency,
                currentPriceCents: newPrice,
                originalPriceCents: fetched.originalPriceCents,
                discountPercent: fetched.discountPercent,
                lowestPriceCents: newLowest,
                lastNotifiedPriceCents: lastNotifiedPrice,
                lastCheckedUtc: now,
                ean: fetched.ean,
                isInStock: fetched.isInStock
            )
            try repo.upsertDailyPrice(
                itemId: item.id,
                recordedDate: dateKey,
                priceCents: newPrice,
                originalPriceCents: fetched.originalPriceCents,
                recordedUtc: now
            )

            let updated = (try? repo.getItemById(item.id)) ?? item
            if let alertKind {
                let discountPct: Int?
                if alertOldPrice > newPrice && alertOldPrice > 0 {
                    discountPct = Int(((Double(alertOldPrice - newPrice) * 100.0) / Double(alertOldPrice)).rounded())
                } else {
                    discountPct = fetched.discountPercent
                }
                _ = try? repo.insertNotification(
                    itemId: item.id,
                    kind: alertKind,
                    oldPriceCents: alertOldPrice,
                    newPriceCents: newPrice,
                    discountPercent: discountPct,
                    createdUtc: now
                )
                notifier.notify(
                    item: updated,
                    kind: alertKind,
                    oldPriceCents: alertOldPrice,
                    newPriceCents: newPrice,
                    discountPercent: discountPct
                )
            }
            return RefreshItemResult(isSuccess: true, item: updated, triggeredAlert: alertKind)
        } catch {
            return RefreshItemResult(isSuccess: false, item: item, errorMessage: error.localizedDescription)
        }
    }

    public func refreshAll(onProgress: (@Sendable (RefreshProgress) -> Void)? = nil) async -> (succeeded: Int, failed: Int) {
        let items = (try? repo.getAllItems()) ?? []
        var succeeded = 0
        var failed = 0

        for (index, item) in items.enumerated() {
            if Task.isCancelled { break }
            onProgress?(RefreshProgress(completed: index, total: items.count, currentTitle: item.title))
            let result = await refreshItem(item)
            if result.isSuccess { succeeded += 1 } else { failed += 1 }
            if index < items.count - 1 && !Task.isCancelled {
                let jitterMs = UInt64.random(in: 350...950)
                try? await Task.sleep(nanoseconds: jitterMs * 1_000_000)
            }
        }
        onProgress?(RefreshProgress(completed: items.count, total: items.count, currentTitle: "Done"))
        return (succeeded, failed)
    }

    public func refreshDueItems(intervalHours: Int) async -> (succeeded: Int, failed: Int) {
        let items = (try? repo.getAllItems()) ?? []
        guard !items.isEmpty else { return (0, 0) }

        let now = nowProvider()
        let intervalSeconds = TimeInterval(max(1, intervalHours) * 3600)
        let dueItems = items.filter { item in
            guard let lastChecked = item.lastCheckedUtc else { return true }
            return now.timeIntervalSince(lastChecked) >= intervalSeconds
        }

        var succeeded = 0
        var failed = 0

        for (index, item) in dueItems.enumerated() {
            if Task.isCancelled { break }
            let result = await refreshItem(item)
            if result.isSuccess { succeeded += 1 } else { failed += 1 }
            if index < dueItems.count - 1 && !Task.isCancelled {
                let jitterMs = UInt64.random(in: 350...950)
                do {
                    try await Task.sleep(nanoseconds: jitterMs * 1_000_000)
                } catch {
                    break
                }
            }
        }
        return (succeeded, failed)
    }

    public func addItemSource(itemId: Int64, rawURL: String, customName: String? = nil) async -> (source: TrackedItemSource?, error: String?) {
        var trimmed = rawURL.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.lowercased().hasPrefix("http://") && !trimmed.lowercased().hasPrefix("https://") {
            trimmed = "https://" + trimmed
        }
        guard let url = URL(string: trimmed), url.host != nil else {
            return (nil, "Please enter a valid comparison store URL.")
        }

        let provider = shops.resolve(for: url)
        let fetched = await provider.fetchProduct(url: url)
        let existingSources = (try? repo.getItemSources(itemId: itemId)) ?? []
        let palette = TrackedItemSource.sourcePaletteHexes
        let colorHex = palette[existingSources.count % palette.count]
        let name = (customName?.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty == false)
            ? customName!.trimmingCharacters(in: .whitespacesAndNewlines)
            : provider.getStoreId(for: url)

        let now = nowProvider()
        do {
            let saved = try repo.addOrUpdateItemSource(
                itemId: itemId,
                sourceName: name,
                url: url.absoluteString,
                colorHex: colorHex,
                currency: fetched.isSuccess ? fetched.currency : "EUR",
                currentPriceCents: fetched.isSuccess ? fetched.currentPriceCents : nil,
                checkedUtc: now
            )
            if fetched.isSuccess, let price = fetched.currentPriceCents {
                try repo.upsertSourceDailyPrice(
                    sourceId: saved.id,
                    recordedDate: DateFormatting.dateOnlyString(from: now),
                    priceCents: price,
                    recordedUtc: now
                )
            }
            return (saved, fetched.isSuccess ? nil : fetched.errorMessage)
        } catch {
            return (nil, error.localizedDescription)
        }
    }

    public func refreshItemSources(itemId: Int64) async {
        let sources = (try? repo.getItemSources(itemId: itemId)) ?? []
        let now = nowProvider()
        let dateKey = DateFormatting.dateOnlyString(from: now)
        for src in sources {
            if Task.isCancelled { break }
            guard let url = URL(string: src.url) else { continue }
            let provider = shops.resolve(for: url)
            let fetched = await provider.fetchProduct(url: url)
            if fetched.isSuccess, let price = fetched.currentPriceCents {
                _ = try? repo.addOrUpdateItemSource(
                    itemId: itemId,
                    sourceName: src.sourceName,
                    url: src.url,
                    colorHex: src.colorHex,
                    currency: fetched.currency,
                    currentPriceCents: price,
                    checkedUtc: now
                )
                try? repo.upsertSourceDailyPrice(
                    sourceId: src.id,
                    recordedDate: dateKey,
                    priceCents: price,
                    recordedUtc: now
                )
            }
        }
    }
}
