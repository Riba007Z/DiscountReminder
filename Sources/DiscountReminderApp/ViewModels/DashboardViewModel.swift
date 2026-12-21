import AppKit
import DiscountReminderCore
import Foundation
import SwiftUI
import UniformTypeIdentifiers

public enum ChartRange: String, CaseIterable, Identifiable {
    case sevenDays = "7D"
    case thirtyDays = "30D"
    case ninetyDays = "90D"
    case all = "All"

    public var id: String { rawValue }
}

public enum SidebarFilterMode: Hashable {
    case all
    case favorites
    case onSale
    case category(ProductCategory)
    case group(Int64)
}

private final class WeakDashboardBox: @unchecked Sendable {
    weak var value: DashboardViewModel?
    init(_ value: DashboardViewModel) { self.value = value }
}

@MainActor
public final class DashboardViewModel: ObservableObject {
    public static let appVersion = "0.7.7"
    public static var appBuildNumber: Int {
        Int((Bundle.main.infoDictionary?["CFBundleVersion"] as? String) ?? "") ?? 0
    }
    public static var appVersionDisplay: String {
        let build = appBuildNumber
        return build > 1 ? "v\(appVersion) (build \(build))" : "v\(appVersion)"
    }
    private var lastAppliedDockPalette: AccentPalette?
    private var lastAppliedTheme: AppThemePreference?
    private weak var mainWindow: NSWindow?
    private weak var popoverWindow: NSWindow?
    private var launchObserver: NSObjectProtocol?

    // MARK: - Core dependencies
    public let repo: DiscountRepository
    public let shopRegistry: ShopRegistry
    public let priceCheckService: PriceCheckService
    public let searchService: ProductSearchService
    public let billigerService: BilligerComparisonService
    public let comparisonService: MultiSourceComparisonService
    public let affiliateLinkService: AffiliateLinkService
    public let notificationManager = MacNotificationManager()
    private var scheduler: DailyCheckScheduler?
    private let updateService = GitHubUpdateService()
    private var extensionBridge: LocalExtensionBridge?

    // MARK: - Persisted data state
    @Published public var allItems: [TrackedItem] = []
    @Published public var groups: [ItemGroup] = []
    @Published public var groupMemberships: [Int64: Set<Int64>] = [:]
    @Published public var notifications: [DealNotification] = []
    @Published public var unreadCount: Int = 0
    @Published public var settings: AppSettings = .default

    // MARK: - Selection & detail state
    @Published public var selectedItemId: Int64? {
        didSet {
            if selectedItemId != oldValue {
                loadSelectedItemDetails()
            }
        }
    }
    @Published public var selectedHistory: [PricePoint] = []
    @Published public var selectedSources: [TrackedItemSource] = []
    @Published public var selectedSourceHistory: [Int64: [SourcePricePoint]] = [:]
    @Published public var chartRange: ChartRange = .all
    @Published public var isHistoryLogExpanded: Bool = false

    // MARK: - Sidebar filter / sort / multi-select
    @Published public var searchQuery: String = ""
    @Published public var filterMode: SidebarFilterMode = .all
    @Published public var isMultiSelectMode: Bool = false
    @Published public var selectedBulkIds: Set<Int64> = []

    // MARK: - Add bar & product search state
    @Published public var isAddBarVisible: Bool = false
    @Published public var newItemURL: String = ""
    @Published public var newItemCategory: ProductCategory = .all
    @Published public var isAddingItem: Bool = false
    @Published public var trackingCandidateURLs: Set<String> = []
    @Published public var searchCandidates: [ProductSearchCandidate] = []
    @Published public var usedSearchCandidates: [ProductSearchCandidate] = []
    @Published public var usedMarketplaceLinks: [QuickSearchLink] = []
    @Published public var lastProductSearchQuery: String = ""
    @Published public var isSearchingProducts: Bool = false
    @Published public var isSearchingUsed: Bool = false
    @Published public var isSearchResultsExpanded: Bool = true
    @Published public var isUsedResultsExpanded: Bool = false
    @Published public var searchSortOption: SearchSortOption = .relevance
    @Published public var hasCompletedProductSearch: Bool = false
    private var productSearchTask: Task<Void, Never>?
    private var usedSearchTask: Task<Void, Never>?

    // MARK: - Live comparison state
    @Published public var isFindingCheaperOffers: Bool = false
    @Published public var comparisonResult: ComparisonSearchResult?
    @Published public var comparisonResultItemId: Int64?
    @Published public var comparisonErrorMessage: String?
    @Published public var isComparisonCaptureOpen: Bool = false
    @Published public var comparisonCaptureInitialURL: String = "https://www.ceneje.si"
    private var comparisonTask: Task<Void, Never>?

    // MARK: - Refresh state
    @Published public var isRefreshingAll: Bool = false
    @Published public var isRefreshingSelected: Bool = false
    @Published public var refreshCompleted: Int = 0
    @Published public var refreshTotal: Int = 0
    @Published public var refreshCurrentTitle: String = ""
    private var refreshTask: Task<Void, Never>?

    // MARK: - Popovers & sheets
    @Published public var isNotificationsOpen: Bool = false
    @Published public var isCustomizeViewOpen: Bool = false
    @Published public var isSettingsOpen: Bool = false
    @Published public var isGroupEditorOpen: Bool = false
    @Published public var isCompareStoresOpen: Bool = false
    @Published public var isBrowserCaptureOpen: Bool = false
    @Published public var browserCaptureInitialURL: String = "https://www.amazon.de"
    @Published public var shouldFocusSearchTrigger: Int = 0

    // MARK: - Banners & Undo
    @Published public var statusMessage: String?
    @Published public var statusIsError: Bool = false
    @Published public var lastFailedURL: String?
    @Published public var updateInfo: UpdateCheckResult?
    @Published public var isCheckingUpdates: Bool = false
    @Published public var isDownloadingUpdate: Bool = false
    @Published public var updateDownloadProgress: Double = 0
    @Published public var updateStatusText: String?
    @Published public var lastDeletedItem: TrackedItem?
    @Published public var lastDeletedHistory: [PricePoint] = []
    @Published public var lastDeletedGroups: Set<Int64> = []
    @Published public var isUndoBannerVisible: Bool = false
    @Published public var duplicateMatchItem: TrackedItem?
    @Published public var duplicateCandidateURL: String?
    @Published public var duplicateBannerMessage: String?
    @Published public var isUsingInMemoryDatabase: Bool = false
    private var undoDismissTask: Task<Void, Never>?
    private var statusDismissTask: Task<Void, Never>?

    // MARK: - Initialization

    public init() {
        let database: DiscountRepository
        let usedInMemory: Bool
        let dbOpenError: String?
        do {
            database = try DiscountRepository()
            usedInMemory = false
            dbOpenError = nil
        } catch {
            // Fallback to in-memory DB so UI stays usable if disk path is locked
            AppLogger.error("Failed to open SQLite DB, falling back to in-memory: \(error.localizedDescription)")
            database = try! DiscountRepository(databasePath: ":memory:")
            usedInMemory = true
            dbOpenError = error.localizedDescription
        }
        self.repo = database
        self.isUsingInMemoryDatabase = usedInMemory
        let shops = ShopRegistry.makeDefault()
        self.shopRegistry = shops
        self.priceCheckService = PriceCheckService(
            repo: database,
            shops: shops,
            notifier: notificationManager,
            browserFallback: MacBrowserFallbackFetcher()
        )
        let searchSvc = ProductSearchService()
        let billigerSvc = BilligerComparisonService()
        let feedsConfigURL = DiscountRepository.defaultDataDirectoryURL
            .appendingPathComponent("feeds.json")
        let feedSvc = ProductFeedService.loadFromFileOrDefault(path: feedsConfigURL.path)
        self.searchService = searchSvc
        self.billigerService = billigerSvc
        self.comparisonService = MultiSourceComparisonService(
            billiger: billigerSvc,
            shops: shops,
            searchService: searchSvc,
            repo: database,
            feedService: feedSvc
        )
        let affiliatePath = DiscountRepository.defaultDataDirectoryURL
            .appendingPathComponent("affiliate.json")
            .path
        self.affiliateLinkService = AffiliateLinkService.loadFromFileOrDefault(path: affiliatePath)

        let checkSvc = self.priceCheckService
        let weakBox = WeakDashboardBox(self)
        self.scheduler = DailyCheckScheduler {
            let intervalHours = await MainActor.run {
                weakBox.value?.settings.checkIntervalHours ?? 24
            }
            _ = await checkSvc.refreshDueItems(intervalHours: intervalHours)
            await MainActor.run {
                weakBox.value?.reloadAll()
            }
        }

        self.extensionBridge = LocalExtensionBridge(
            repo: database,
            priceCheckService: checkSvc,
            onItemTracked: { itemId in
                weakBox.value?.reloadAll()
                weakBox.value?.selectedItemId = itemId
                weakBox.value?.showStatus("Added from browser extension")
            }
        )

        reloadAll()
        if usedInMemory {
            statusMessage = "Database could not be opened (\(dbOpenError ?? "unknown error")). Changes won't persist."
            statusIsError = true
        }
        applyDockIcon(for: settings.accentPalette)
        applyTheme(settings.theme)
        launchObserver = NotificationCenter.default.addObserver(
            forName: .wishPalAppDidFinishLaunching,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor in
                guard let self else { return }
                self.applyTheme(self.settings.theme)
                self.applyDockIcon(for: self.settings.accentPalette)
            }
        }
        if let first = filteredItems.first {
            selectedItemId = first.id
        }
        notificationManager.requestAuthorizationIfPossible()
        extensionBridge?.start()
        scheduler?.start(intervalHours: settings.checkIntervalHours)
        AppLogger.info("WishPal v\(Self.appVersion) launched with \(allItems.count) tracked item(s) [palette: \(settings.accentPalette.rawValue)]")

        Task {
            let refreshed = await LiveCurrencyService.refreshRates()
            if refreshed {
                AppLogger.info("Live currency exchange rates refreshed")
            }
        }

        Task {
            await weakBox.value?.checkForUpdates(silent: true)
        }
    }

    deinit {
        if let launchObserver {
            NotificationCenter.default.removeObserver(launchObserver)
        }
    }

    // MARK: - Computed Properties

    public var selectedItem: TrackedItem? {
        guard let id = selectedItemId else { return nil }
        return allItems.first { $0.id == id }
    }

    public var viewLayout: ViewLayoutPreferences {
        settings.viewLayout
    }

    public var preferredColorScheme: ColorScheme? {
        switch settings.theme {
        case .dark: return .dark
        case .light: return .light
        case .system: return nil
        }
    }

    public var nsAppearance: NSAppearance? {
        switch settings.theme {
        case .dark: return NSAppearance(named: .darkAqua)
        case .light: return NSAppearance(named: .aqua)
        case .system: return nil
        }
    }

    public var activeAccent: AccentPaletteInfo {
        AccentPaletteCatalog.get(settings.accentPalette)
    }

    public var uiScaleLabel: String {
        switch settings.uiScaleLevel {
        case 1: return "XS (85%)"
        case 2: return "Small (92%)"
        case 4: return "Large (108%)"
        case 5: return "XL (116%)"
        default: return "Normal (100%)"
        }
    }

    public var isAddBarInputURL: Bool {
        ProductSearchService.isLikelyURL(newItemURL)
    }

    public var sortedSearchCandidates: [ProductSearchCandidate] {
        ProductSearchService.sort(searchCandidates, by: searchSortOption)
    }

    public var shouldShowSearchResultsPanel: Bool {
        isAddBarVisible && (
            isSearchingProducts
            || isSearchingUsed
            || hasCompletedProductSearch
            || !searchCandidates.isEmpty
            || !usedSearchCandidates.isEmpty
            || !usedMarketplaceLinks.isEmpty
        )
    }

    public var filteredItems: [TrackedItem] {
        let query = searchQuery.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()

        let filtered = allItems.filter { item in
            if !query.isEmpty {
                let haystack = "\(item.title) \(item.shopId) \(item.notes ?? "") \(item.ean ?? "")".lowercased()
                if !haystack.contains(query) { return false }
            }

            switch filterMode {
            case .all:
                return true
            case .favorites:
                return item.isFavorite
            case .onSale:
                return item.isDiscounted || item.isAtHistoricalLow || item.isTargetHit
            case .category(let cat):
                return cat == .all || item.category == cat
            case .group(let groupId):
                return groupMemberships[item.id]?.contains(groupId) == true
            }
        }

        return sortItems(filtered, by: settings.sortOption)
    }

    private func sortItems(_ items: [TrackedItem], by option: WishlistSortOption) -> [TrackedItem] {
        switch option {
        case .recentlyAdded:
            return items.sorted { $0.createdUtc > $1.createdUtc }
        case .priorityHighToLow:
            return items.sorted {
                if $0.priority != $1.priority { return $0.priority > $1.priority }
                return $0.createdUtc > $1.createdUtc
            }
        case .priorityLowToHigh:
            return items.sorted {
                if $0.priority != $1.priority { return $0.priority < $1.priority }
                return $0.createdUtc > $1.createdUtc
            }
        case .nameAsc:
            return items.sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
        case .nameDesc:
            return items.sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedDescending }
        case .priceLowToHigh:
            return items.sorted {
                let p0 = normalizedDisplayCents($0) ?? Int.max
                let p1 = normalizedDisplayCents($1) ?? Int.max
                return p0 < p1
            }
        case .priceHighToLow:
            return items.sorted {
                let p0 = normalizedDisplayCents($0) ?? -1
                let p1 = normalizedDisplayCents($1) ?? -1
                return p0 > p1
            }
        case .biggestDiscount:
            return items.sorted { ($0.discountPercent ?? 0) > ($1.discountPercent ?? 0) }
        }
    }

    public func normalizedDisplayCents(_ item: TrackedItem) -> Int? {
        guard let cents = item.currentPriceCents else { return nil }
        return CurrencyFormatter.convertCents(cents, from: item.currency, to: settings.displayCurrency)
    }

    public var totalWishlistValueFormatted: String {
        let excludedGroupIds = Set(groups.filter(\.excludeFromTotal).map(\.id))
        var totalCents = 0
        for item in filteredItems {
            let memberGroups = groupMemberships[item.id] ?? []
            if !excludedGroupIds.isEmpty && !memberGroups.isDisjoint(with: excludedGroupIds) {
                continue
            }
            if let converted = normalizedDisplayCents(item) {
                totalCents += converted
            }
        }
        return CurrencyFormatter.formatCents(totalCents, currency: settings.displayCurrency)
    }

    public var selectedItemStats: PriceStatsSummary {
        guard let item = selectedItem else {
            return PriceStatsCalculator.calculate(history: [], currentPriceCents: nil, currency: settings.displayCurrency)
        }
        return PriceStatsCalculator.calculate(
            history: selectedHistory,
            currentPriceCents: item.currentPriceCents,
            currency: item.currency
        )
    }

    public var isSelectedItemTrueHistoricalLow: Bool {
        selectedItemStats.verdict == .bestPriceEver
    }

    public func isEffectiveGraphDark(systemColorScheme: ColorScheme) -> Bool {
        switch ViewLayoutPreferences.normalizeGraphTheme(settings.viewLayout.graphTheme) {
        case "Dark": return true
        case "Light": return false
        default:
            switch settings.theme {
            case .dark: return true
            case .light: return false
            case .system: return systemColorScheme == .dark
            }
        }
    }

    public func selectGraphTheme(_ theme: String) {
        let normalized = ViewLayoutPreferences.normalizeGraphTheme(theme)
        updateSettings { $0.viewLayout.graphTheme = normalized }
    }

    public var filteredChartHistory: [PricePoint] {
        guard !selectedHistory.isEmpty else { return [] }
        let daysBack: Int?
        switch chartRange {
        case .sevenDays: daysBack = 7
        case .thirtyDays: daysBack = 30
        case .ninetyDays: daysBack = 90
        case .all: daysBack = nil
        }
        guard let days = daysBack,
              let cutoff = Calendar.current.date(byAdding: .day, value: -days, to: Date()) else {
            return selectedHistory
        }
        let filtered = selectedHistory.filter { $0.date >= cutoff }
        return filtered.isEmpty ? selectedHistory : filtered
    }

    public func groups(for itemId: Int64) -> [ItemGroup] {
        let ids = groupMemberships[itemId] ?? []
        return groups.filter { ids.contains($0.id) }
    }

    public func itemCount(for groupId: Int64) -> Int {
        allItems.filter { groupMemberships[$0.id]?.contains(groupId) == true }.count
    }

    // MARK: - Reloading

    public func reloadAll() {
        do {
            allItems = try repo.getAllItems()
            groups = try repo.getAllGroups()
            groupMemberships = try repo.getAllGroupMemberships()
            notifications = try repo.getNotifications(limit: 50)
            unreadCount = try repo.getUnreadNotificationCount()
            settings = try repo.getSettings()
        } catch {
            AppLogger.error("Database reload failed: \(error.localizedDescription)")
            showStatus("Could not reload database: \(error.localizedDescription)", isError: true)
            return
        }
        if lastAppliedDockPalette != settings.accentPalette {
            applyDockIcon(for: settings.accentPalette)
        }
        if lastAppliedTheme != settings.theme {
            applyTheme(settings.theme)
        }
        if selectedItemId != nil && !allItems.contains(where: { $0.id == selectedItemId }) {
            selectedItemId = filteredItems.first?.id
        } else {
            loadSelectedItemDetails()
        }
    }

    public func loadSelectedItemDetails() {
        guard let id = selectedItemId else {
            selectedHistory = []
            selectedSources = []
            selectedSourceHistory = [:]
            return
        }
        selectedHistory = (try? repo.getPriceHistory(itemId: id)) ?? []
        let srcs = (try? repo.getItemSources(itemId: id)) ?? []
        selectedSources = srcs
        var map: [Int64: [SourcePricePoint]] = [:]
        for src in srcs {
            map[src.id] = (try? repo.getSourcePriceHistory(sourceId: src.id)) ?? []
        }
        selectedSourceHistory = map
    }

    // MARK: - Add & Browser Capture

    public func toggleAddBar() {
        withAnimation(.spring(response: 0.28, dampingFraction: 0.85)) {
            isAddBarVisible.toggle()
        }
    }

    public func addItemFromBar() {
        searchByNameOrTrack()
    }

    public func searchByNameOrTrack() {
        let input = newItemURL.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !input.isEmpty else {
            showStatus("Enter a product name or paste a URL.", isError: true)
            return
        }

        if ProductSearchService.isLikelyURL(input) {
            addItemByURL(input)
        } else {
            performProductSearch(query: input)
        }
    }

    private func addItemByURL(_ url: String) {
        if settings.manualBrowserCapture {
            openBrowserCapture(url: url)
            return
        }

        lastFailedURL = nil
        isAddingItem = true
        let category = newItemCategory
        let checkSvc = priceCheckService
        let weakBox = WeakDashboardBox(self)
        AppLogger.info("Tracking URL: \(url)")
        Task {
            let result = await checkSvc.addItem(rawURL: url, category: category)
            guard let vm = weakBox.value else { return }
            vm.isAddingItem = false
            if result.isSuccess, let item = result.item {
                vm.newItemURL = ""
                vm.lastFailedURL = nil
                vm.clearProductSearch()
                vm.dismissDuplicateBanner()
                vm.reloadAll()
                vm.selectedItemId = item.id
                vm.isAddBarVisible = false
                AppLogger.info("Added item '\(item.title)' at \(item.formattedCurrentPrice)")
                vm.showStatus("Tracking \(item.title) at \(item.formattedCurrentPrice)")
            } else if result.isDuplicate, let existing = result.item {
                vm.lastFailedURL = nil
                vm.selectedItemId = existing.id
                vm.presentDuplicateBanner(
                    item: existing,
                    candidateURL: url,
                    message: result.errorMessage
                )
            } else {
                AppLogger.error("Failed to add URL '\(url)': \(result.errorMessage ?? "unknown error")")
                vm.lastFailedURL = url
                vm.showStatus(result.errorMessage ?? "Failed to add item. Try Browser Capture.", isError: true)
            }
        }
    }

    public func performProductSearch(query: String) {
        let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }

        productSearchTask?.cancel()
        usedSearchTask?.cancel()

        lastProductSearchQuery = trimmed
        isSearchingProducts = true
        hasCompletedProductSearch = false
        isSearchResultsExpanded = true
        searchCandidates = []
        usedSearchCandidates = []
        usedMarketplaceLinks = ProductSearchService.buildUsedMarketplaceLinks(query: trimmed)

        let maxResults = max(3, min(12, settings.maxResultsCount))
        let category = newItemCategory
        let verifiedOnly = settings.searchVerifiedStoresOnly
        let svc = searchService
        let weakBox = WeakDashboardBox(self)
        AppLogger.info("Searching products for '\(trimmed)' (category: \(category.rawValue), max: \(maxResults), verifiedOnly: \(verifiedOnly))")

        productSearchTask = Task {
            let candidates = await svc.searchByName(
                query: trimmed,
                category: category,
                maxResults: maxResults,
                verifiedStoresOnly: verifiedOnly
            )
            if Task.isCancelled { return }
            guard let vm = weakBox.value else { return }
            vm.searchCandidates = candidates
            vm.isSearchingProducts = false
            vm.hasCompletedProductSearch = true
            AppLogger.info("Found \(candidates.count) retail candidate(s) for '\(trimmed)'")
        }

        if isUsedResultsExpanded {
            fetchUsedListings(for: trimmed)
        }
    }

    public func toggleUsedResultsSection() {
        isUsedResultsExpanded.toggle()
        if isUsedResultsExpanded && !lastProductSearchQuery.isEmpty && usedSearchCandidates.isEmpty && !isSearchingUsed {
            fetchUsedListings(for: lastProductSearchQuery)
        }
    }

    public func fetchUsedListings(for query: String) {
        let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }

        usedSearchTask?.cancel()
        isSearchingUsed = true
        let maxUsed = max(4, settings.maxResultsCount)
        let svc = searchService
        let weakBox = WeakDashboardBox(self)

        usedSearchTask = Task {
            let used = await svc.searchUsedByName(query: trimmed, maxResults: maxUsed)
            if Task.isCancelled { return }
            guard let vm = weakBox.value else { return }
            vm.usedSearchCandidates = used
            vm.isSearchingUsed = false
            AppLogger.info("Found \(used.count) used listing(s) for '\(trimmed)'")
        }
    }

    public func clearProductSearch() {
        productSearchTask?.cancel()
        usedSearchTask?.cancel()
        productSearchTask = nil
        usedSearchTask = nil
        searchCandidates = []
        usedSearchCandidates = []
        usedMarketplaceLinks = []
        lastProductSearchQuery = ""
        isSearchingProducts = false
        isSearchingUsed = false
        hasCompletedProductSearch = false
    }

    public func trackSearchCandidate(_ candidate: ProductSearchCandidate) {
        let cleanTitle = candidate.title.trimmingCharacters(in: .whitespacesAndNewlines)
        if let price = candidate.priceCents, price > 0, !cleanTitle.isEmpty {
            let captured = ProductFetchResult.success(
                title: cleanTitle,
                imageUrl: candidate.imageUrl,
                currentPriceCents: price,
                currency: candidate.currency
            )
            let saved = priceCheckService.saveCapturedItem(
                rawURL: candidate.url,
                captured: captured,
                category: newItemCategory
            )
            if saved.isSuccess, let item = saved.item {
                reloadAll()
                selectedItemId = item.id
                AppLogger.info("Tracked search candidate '\(item.title)' at \(item.formattedCurrentPrice)")
                if saved.isDuplicate {
                    presentDuplicateBanner(
                        item: item,
                        candidateURL: candidate.url,
                        message: saved.errorMessage ?? "Already tracking \"\(item.title)\" — updated to \(item.formattedCurrentPrice)."
                    )
                } else {
                    dismissDuplicateBanner()
                    showStatus("Tracking \(item.title) at \(item.formattedCurrentPrice)")
                }
            } else if saved.isDuplicate, let existing = saved.item {
                selectedItemId = existing.id
                presentDuplicateBanner(
                    item: existing,
                    candidateURL: candidate.url,
                    message: saved.errorMessage
                )
            } else {
                AppLogger.error("Could not track candidate '\(candidate.url)': \(saved.errorMessage ?? "unknown")")
                showStatus(saved.errorMessage ?? "Could not track selected product.", isError: true)
            }
            return
        }

        guard !trackingCandidateURLs.contains(candidate.url) else { return }
        trackingCandidateURLs.insert(candidate.url)
        let category = newItemCategory
        let checkSvc = priceCheckService
        let weakBox = WeakDashboardBox(self)
        Task {
            let result = await checkSvc.addItem(rawURL: candidate.url, category: category)
            guard let vm = weakBox.value else { return }
            vm.trackingCandidateURLs.remove(candidate.url)
            if result.isSuccess, let item = result.item {
                vm.reloadAll()
                vm.selectedItemId = item.id
                vm.dismissDuplicateBanner()
                AppLogger.info("Tracked candidate URL '\(item.title)' at \(item.formattedCurrentPrice)")
                vm.showStatus("Tracking \(item.title) at \(item.formattedCurrentPrice)")
            } else if result.isDuplicate, let existing = result.item {
                vm.selectedItemId = existing.id
                vm.presentDuplicateBanner(
                    item: existing,
                    candidateURL: candidate.url,
                    message: result.errorMessage
                )
            } else {
                AppLogger.error("Candidate fetch failed '\(candidate.url)': \(result.errorMessage ?? "unknown")")
                vm.showStatus(result.errorMessage ?? "Could not fetch price. Opening browser capture…", isError: true)
                vm.openBrowserCapture(url: candidate.url)
            }
        }
    }

    public func openBrowserCapture(url: String? = nil) {
        let candidate = (url ?? newItemURL).trimmingCharacters(in: .whitespacesAndNewlines)
        if !candidate.isEmpty {
            if candidate.lowercased().hasPrefix("http://") || candidate.lowercased().hasPrefix("https://") {
                browserCaptureInitialURL = candidate
            } else if ProductSearchService.isLikelyURL(candidate) {
                browserCaptureInitialURL = "https://" + candidate
            } else {
                let encoded = candidate.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? candidate
                browserCaptureInitialURL = "https://www.amazon.de/s?k=\(encoded)"
            }
        } else {
            browserCaptureInitialURL = "https://www.amazon.de"
        }
        isBrowserCaptureOpen = true
    }

    public func handleCapturedProduct(url: String, result: ProductFetchResult) {
        let saved = priceCheckService.saveCapturedItem(rawURL: url, captured: result, category: newItemCategory)
        if saved.isSuccess, let item = saved.item {
            newItemURL = ""
            isBrowserCaptureOpen = false
            isAddBarVisible = false
            clearProductSearch()
            dismissDuplicateBanner()
            reloadAll()
            selectedItemId = item.id
            AppLogger.info("Captured product '\(item.title)' at \(item.formattedCurrentPrice)")
            showStatus("Captured \(item.title) at \(item.formattedCurrentPrice)")
        } else {
            AppLogger.error("Capture save failed for '\(url)': \(saved.errorMessage ?? "unknown")")
            showStatus(saved.errorMessage ?? "Could not save captured product.", isError: true)
        }
    }

    // MARK: - Duplicate Match Banner

    private func presentDuplicateBanner(
        item: TrackedItem,
        candidateURL: String?,
        message: String?
    ) {
        let trimmedCandidate = candidateURL?.trimmingCharacters(in: .whitespacesAndNewlines)
        let isDifferentURL: Bool
        if let cand = trimmedCandidate, !cand.isEmpty {
            isDifferentURL = cand.caseInsensitiveCompare(item.url) != .orderedSame
        } else {
            isDifferentURL = false
        }
        duplicateMatchItem = item
        duplicateCandidateURL = isDifferentURL ? trimmedCandidate : nil
        duplicateBannerMessage = message ?? "Already tracking \"\(item.title)\" from \(item.shopId)."
    }

    public func addDuplicateToGraph() {
        guard let match = duplicateMatchItem,
              let rawURL = duplicateCandidateURL?.trimmingCharacters(in: .whitespacesAndNewlines),
              !rawURL.isEmpty else {
            dismissDuplicateBanner()
            return
        }
        dismissDuplicateBanner()
        selectedItemId = match.id
        let checkSvc = priceCheckService
        let weakBox = WeakDashboardBox(self)
        Task {
            let res = await checkSvc.addItemSource(itemId: match.id, rawURL: rawURL, customName: nil)
            guard let vm = weakBox.value else { return }
            vm.reloadAll()
            vm.selectedItemId = match.id
            if res.source != nil {
                if let err = res.error {
                    vm.showStatus("Added store to graph (price pending: \(err))")
                } else {
                    vm.showStatus("Added store to \(match.title) price graph")
                }
            } else {
                vm.showStatus(res.error ?? "Could not add store to graph.", isError: true)
            }
        }
    }

    public func openDuplicateItem() {
        guard let match = duplicateMatchItem else { return }
        selectedItemId = match.id
        dismissDuplicateBanner()
    }

    public func dismissDuplicateBanner() {
        duplicateMatchItem = nil
        duplicateCandidateURL = nil
        duplicateBannerMessage = nil
    }

    // MARK: - Refresh

    public func refreshSelected() {
        guard let item = selectedItem, !isRefreshingSelected else { return }
        isRefreshingSelected = true
        Task {
            let res = await priceCheckService.refreshItem(item)
            self.isRefreshingSelected = false
            self.reloadAll()
            if res.isSuccess {
                if let alert = res.triggeredAlert {
                    self.showStatus("\(alert.displayTitle): \(res.item?.formattedCurrentPrice ?? "")")
                } else {
                    self.showStatus("Updated price for \(item.title)")
                }
            } else {
                self.showStatus(res.errorMessage ?? "Could not refresh item.", isError: true)
            }
        }
    }

    public func refreshItem(_ item: TrackedItem) {
        Task {
            let res = await priceCheckService.refreshItem(item)
            self.reloadAll()
            if res.isSuccess {
                self.showStatus("Refreshed \(item.title)")
            } else {
                self.showStatus(res.errorMessage ?? "Refresh failed", isError: true)
            }
        }
    }

    public func refreshAll() {
        guard !isRefreshingAll else { return }
        isRefreshingAll = true
        refreshCompleted = 0
        refreshTotal = allItems.count
        refreshCurrentTitle = "Starting…"

        let checkSvc = priceCheckService
        let weakBox = WeakDashboardBox(self)
        refreshTask = Task {
            let stats = await checkSvc.refreshAll { progress in
                Task { @MainActor in
                    weakBox.value?.refreshCompleted = progress.completed
                    weakBox.value?.refreshTotal = progress.total
                    weakBox.value?.refreshCurrentTitle = progress.currentTitle
                }
            }
            weakBox.value?.isRefreshingAll = false
            weakBox.value?.refreshTask = nil
            weakBox.value?.reloadAll()
            weakBox.value?.showStatus("Checked \(stats.succeeded) item(s)\(stats.failed > 0 ? ", \(stats.failed) failed" : "")")
        }
    }

    public func cancelRefreshAll() {
        refreshTask?.cancel()
        refreshTask = nil
        isRefreshingAll = false
        showStatus("Refresh cancelled")
    }

    // MARK: - Item Mutations

    @discardableResult
    private func runDB(_ operation: String, _ work: () throws -> Void) -> Bool {
        do {
            try work()
            return true
        } catch {
            AppLogger.error("\(operation) failed: \(error.localizedDescription)")
            showStatus("\(operation) failed: \(error.localizedDescription)", isError: true)
            return false
        }
    }

    public func toggleFavorite(_ item: TrackedItem) {
        if runDB("Update favorite", { try repo.setItemFavorite(id: item.id, isFavorite: !item.isFavorite) }) {
            reloadAll()
        }
    }

    public func toggleMute(_ item: TrackedItem) {
        let willMute = !item.isMuted
        if runDB("Update alert mute", { try repo.setItemMuted(id: item.id, isMuted: willMute) }) {
            reloadAll()
            showStatus(willMute ? "Alerts muted for this item" : "Alerts unmuted")
        }
    }

    @discardableResult
    public func updateTitle(_ item: TrackedItem, newTitle: String) -> Bool {
        let trimmed = newTitle.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            showStatus("Title cannot be empty.", isError: true)
            return false
        }
        guard runDB("Update title", { try repo.setItemTitle(id: item.id, title: trimmed) }) else {
            return false
        }
        reloadAll()
        showStatus("Title updated")
        return true
    }

    public func updatePriority(_ item: TrackedItem, priority: Int) {
        let next = (item.priority == priority) ? 0 : priority
        if runDB("Update priority", { try repo.setItemPriority(id: item.id, priority: next) }) {
            reloadAll()
        }
    }

    public func updateCategory(_ item: TrackedItem, category: ProductCategory) {
        if runDB("Update category", { try repo.setItemCategory(id: item.id, category: category) }) {
            reloadAll()
        }
    }

    @discardableResult
    public func updateTargetPrice(_ item: TrackedItem, rawInput: String) -> Bool {
        let trimmed = rawInput.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.isEmpty {
            guard runDB("Clear target price", { try repo.setItemTargetPrice(id: item.id, targetPriceCents: nil) }) else {
                return false
            }
            reloadAll()
            showStatus("Target price cleared")
            return true
        }
        guard let cents = PriceParser.tryParseToCents(trimmed), cents > 0 else {
            showStatus("Enter a valid target price greater than 0 (e.g. 199.99).", isError: true)
            return false
        }
        guard runDB("Set target price", { try repo.setItemTargetPrice(id: item.id, targetPriceCents: cents) }) else {
            return false
        }
        reloadAll()
        showStatus("Target alert set to \(CurrencyFormatter.formatCents(cents, currency: item.currency))")
        return true
    }

    @discardableResult
    public func updateTargetPriceCents(_ item: TrackedItem, cents: Int?) -> Bool {
        if let cents, cents > 0 {
            guard runDB("Set target price", { try repo.setItemTargetPrice(id: item.id, targetPriceCents: cents) }) else {
                return false
            }
            reloadAll()
            showStatus("Target alert set to \(CurrencyFormatter.formatCents(cents, currency: item.currency))")
            return true
        } else {
            guard runDB("Clear target price", { try repo.setItemTargetPrice(id: item.id, targetPriceCents: nil) }) else {
                return false
            }
            reloadAll()
            showStatus("Target price cleared")
            return true
        }
    }

    public func navigateSidebar(delta: Int) {
        let items = filteredItems
        guard !items.isEmpty else { return }
        guard let currentId = selectedItemId,
              let currentIndex = items.firstIndex(where: { $0.id == currentId }) else {
            selectedItemId = delta >= 0 ? items.first?.id : items.last?.id
            return
        }
        let nextIndex = max(0, min(items.count - 1, currentIndex + delta))
        if nextIndex != currentIndex {
            selectedItemId = items[nextIndex].id
        }
    }

    public func deleteSelectedItem() {
        guard let item = selectedItem else { return }
        deleteItem(item)
    }

    @discardableResult
    public func updateNotes(_ item: TrackedItem, notes: String) -> Bool {
        guard runDB("Save notes", { try repo.setItemNotes(id: item.id, notes: notes) }) else {
            return false
        }
        reloadAll()
        showStatus("Notes saved")
        return true
    }

    public func toggleGroupMembership(itemId: Int64, groupId: Int64) {
        let isMember = groupMemberships[itemId]?.contains(groupId) == true
        if runDB("Update group membership", {
            try repo.setItemGroupMembership(itemId: itemId, groupId: groupId, isMember: !isMember)
        }) {
            reloadAll()
        }
    }

    public func deleteItem(_ item: TrackedItem) {
        let history = (try? repo.getPriceHistory(itemId: item.id)) ?? []
        let membership = groupMemberships[item.id] ?? []
        guard runDB("Delete item", { try repo.deleteItem(id: item.id) }) else {
            return
        }

        if duplicateMatchItem?.id == item.id {
            dismissDuplicateBanner()
        }
        if comparisonResultItemId == item.id {
            comparisonTask?.cancel()
            comparisonResult = nil
            comparisonResultItemId = nil
            comparisonErrorMessage = nil
        }

        lastDeletedItem = item
        lastDeletedHistory = history
        lastDeletedGroups = membership
        withAnimation { isUndoBannerVisible = true }

        undoDismissTask?.cancel()
        undoDismissTask = Task {
            try? await Task.sleep(nanoseconds: 8_000_000_000)
            if !Task.isCancelled {
                withAnimation { self.isUndoBannerVisible = false }
            }
        }

        selectedBulkIds.remove(item.id)
        reloadAll()
        AppLogger.info("Deleted item #\(item.id) '\(item.title)'")
    }

    public func undoLastDelete() {
        guard let deleted = lastDeletedItem else { return }
        undoDismissTask?.cancel()
        do {
            if let existing = try repo.getItemByExternalId(shopId: deleted.shopId, externalId: deleted.externalId) {
                lastDeletedItem = nil
                lastDeletedHistory = []
                lastDeletedGroups = []
                withAnimation { isUndoBannerVisible = false }
                reloadAll()
                selectedItemId = existing.id
                showStatus("Item is already tracked: \(existing.title)")
                return
            }

            let restoredId = try repo.insertItem(deleted)
            for pt in lastDeletedHistory {
                try repo.upsertDailyPrice(
                    itemId: restoredId,
                    recordedDate: pt.recordedDate,
                    priceCents: pt.priceCents,
                    originalPriceCents: pt.originalPriceCents,
                    recordedUtc: pt.recordedUtc
                )
            }
            for gid in lastDeletedGroups {
                try repo.setItemGroupMembership(itemId: restoredId, groupId: gid, isMember: true)
            }
            lastDeletedItem = nil
            lastDeletedHistory = []
            lastDeletedGroups = []
            withAnimation { isUndoBannerVisible = false }
            reloadAll()
            selectedItemId = restoredId
            showStatus("Restored \(deleted.title)")
        } catch {
            AppLogger.error("Could not restore item: \(error.localizedDescription)")
            showStatus("Could not restore item: \(error.localizedDescription)", isError: true)
        }
    }

    // MARK: - Bulk Actions

    public func toggleBulkSelection(_ itemId: Int64) {
        if selectedBulkIds.contains(itemId) {
            selectedBulkIds.remove(itemId)
        } else {
            selectedBulkIds.insert(itemId)
        }
    }

    public func bulkDeleteSelected() {
        let ids = selectedBulkIds
        guard !ids.isEmpty else { return }
        var succeeded = 0
        var failed = 0
        for id in ids {
            do {
                try repo.deleteItem(id: id)
                succeeded += 1
            } catch {
                failed += 1
                AppLogger.error("Bulk delete failed for item #\(id): \(error.localizedDescription)")
            }
        }
        selectedBulkIds.removeAll()
        isMultiSelectMode = false
        reloadAll()
        if failed > 0 {
            showStatus("Deleted \(succeeded) item(s), \(failed) failed", isError: true)
        } else {
            showStatus("Deleted \(succeeded) item(s)")
        }
    }

    public func bulkAssignGroup(_ groupId: Int64) {
        let ids = selectedBulkIds
        guard !ids.isEmpty else { return }
        var succeeded = 0
        var failed = 0
        for id in ids {
            do {
                try repo.setItemGroupMembership(itemId: id, groupId: groupId, isMember: true)
                succeeded += 1
            } catch {
                failed += 1
                AppLogger.error("Bulk group assign failed for item #\(id): \(error.localizedDescription)")
            }
        }
        selectedBulkIds.removeAll()
        isMultiSelectMode = false
        reloadAll()
        if failed > 0 {
            showStatus("Added \(succeeded) item(s) to group, \(failed) failed", isError: true)
        } else {
            showStatus("Added \(succeeded) item(s) to group")
        }
    }

    public func bulkSetCategory(_ category: ProductCategory) {
        let ids = selectedBulkIds
        guard !ids.isEmpty else { return }
        var succeeded = 0
        var failed = 0
        for id in ids {
            do {
                try repo.setItemCategory(id: id, category: category)
                succeeded += 1
            } catch {
                failed += 1
                AppLogger.error("Bulk category update failed for item #\(id): \(error.localizedDescription)")
            }
        }
        selectedBulkIds.removeAll()
        isMultiSelectMode = false
        reloadAll()
        if failed > 0 {
            showStatus("Updated category for \(succeeded) item(s), \(failed) failed", isError: true)
        } else {
            showStatus("Updated category for \(succeeded) item(s)")
        }
    }

    public func selectAllVisible() {
        let visibleIds = filteredItems.map(\.id)
        selectedBulkIds.formUnion(visibleIds)
        if !isMultiSelectMode && !visibleIds.isEmpty {
            isMultiSelectMode = true
        }
    }

    public func clearBulkSelection() {
        selectedBulkIds.removeAll()
        isMultiSelectMode = false
    }

    public func bulkSetPriority(_ priority: Int) {
        let clamped = max(0, min(5, priority))
        let ids = selectedBulkIds
        guard !ids.isEmpty else { return }
        var succeeded = 0
        var failed = 0
        for id in ids {
            do {
                try repo.setItemPriority(id: id, priority: clamped)
                succeeded += 1
            } catch {
                failed += 1
                AppLogger.error("Bulk priority update failed for item #\(id): \(error.localizedDescription)")
            }
        }
        selectedBulkIds.removeAll()
        isMultiSelectMode = false
        reloadAll()
        if failed > 0 {
            showStatus("Updated priority for \(succeeded) item(s), \(failed) failed", isError: true)
        } else if clamped == 0 {
            showStatus("Cleared priority for \(succeeded) item(s)")
        } else {
            showStatus("Set priority \(clamped) for \(succeeded) item(s)")
        }
    }

    public func bulkToggleMute() {
        let ids = selectedBulkIds
        guard !ids.isEmpty else { return }
        let selectedItems = allItems.filter { ids.contains($0.id) }
        let shouldMute = selectedItems.contains { !$0.isMuted }
        var succeeded = 0
        var failed = 0
        for id in ids {
            do {
                try repo.setItemMuted(id: id, isMuted: shouldMute)
                succeeded += 1
            } catch {
                failed += 1
                AppLogger.error("Bulk mute update failed for item #\(id): \(error.localizedDescription)")
            }
        }
        selectedBulkIds.removeAll()
        isMultiSelectMode = false
        reloadAll()
        if failed > 0 {
            showStatus("Updated mute for \(succeeded) item(s), \(failed) failed", isError: true)
        } else {
            showStatus(shouldMute ? "Muted alerts for \(succeeded) item(s)" : "Unmuted alerts for \(succeeded) item(s)")
        }
    }

    // MARK: - Groups

    public func createGroup(name: String, colorHex: String, excludeFromTotal: Bool) {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        do {
            let group = try repo.createGroup(name: trimmed, colorHex: colorHex, excludeFromTotal: excludeFromTotal)
            reloadAll()
            showStatus("Group \"\(group.name)\" ready")
        } catch {
            AppLogger.error("Create group failed: \(error.localizedDescription)")
            showStatus("Could not create group: \(error.localizedDescription)", isError: true)
        }
    }

    public func updateGroup(_ group: ItemGroup, name: String, colorHex: String, excludeFromTotal: Bool) {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        if runDB("Update group", {
            try repo.updateGroup(id: group.id, name: trimmed, colorHex: colorHex, excludeFromTotal: excludeFromTotal)
        }) {
            reloadAll()
        }
    }

    public func cycleGroupColor(_ group: ItemGroup) {
        let palette = ItemGroup.paletteHexes
        guard !palette.isEmpty else { return }
        let currentIndex = palette.firstIndex { $0.caseInsensitiveCompare(group.colorHex) == .orderedSame } ?? -1
        let nextColor = palette[(currentIndex + 1) % palette.count]
        if runDB("Update group color", {
            try repo.updateGroup(id: group.id, name: group.name, colorHex: nextColor, excludeFromTotal: group.excludeFromTotal)
        }) {
            reloadAll()
        }
    }

    public func assignItemByDrop(itemId: Int64, toGroupId groupId: Int64) {
        guard let group = groups.first(where: { $0.id == groupId }),
              let item = allItems.first(where: { $0.id == itemId }) else { return }
        if runDB("Add item to group", {
            try repo.setItemGroupMembership(itemId: itemId, groupId: groupId, isMember: true)
        }) {
            reloadAll()
            showStatus("Added \"\(item.title)\" to \(group.name)")
        }
    }

    public func favoriteItemByDrop(itemId: Int64) {
        guard let item = allItems.first(where: { $0.id == itemId }) else { return }
        if runDB("Favorite item", { try repo.setItemFavorite(id: itemId, isFavorite: true) }) {
            reloadAll()
            showStatus("Added \"\(item.title)\" to Favorites")
        }
    }

    public func deleteGroup(_ group: ItemGroup) {
        guard runDB("Delete group", { try repo.deleteGroup(id: group.id) }) else {
            return
        }
        if case .group(let id) = filterMode, id == group.id {
            filterMode = .all
        }
        reloadAll()
        showStatus("Deleted group \"\(group.name)\"")
    }

    // MARK: - Comparison Sources

    @discardableResult
    public func addComparisonSource(url: String, customName: String?) async -> Bool {
        guard let item = selectedItem else { return false }
        let res = await priceCheckService.addItemSource(itemId: item.id, rawURL: url, customName: customName)
        loadSelectedItemDetails()
        if res.source != nil {
            if let err = res.error {
                showStatus("Source added (price pending: \(err))")
            } else {
                showStatus("Added comparison source")
            }
            return true
        } else {
            showStatus(res.error ?? "Could not add source.", isError: true)
            return false
        }
    }

    public func deleteComparisonSource(_ source: TrackedItemSource) {
        if runDB("Remove comparison source", { try repo.deleteItemSource(sourceId: source.id) }) {
            loadSelectedItemDetails()
        }
    }

    public func findCheaperOffers(for item: TrackedItem, force: Bool = false) {
        if !force && comparisonResultItemId == item.id && comparisonResult != nil && !isFindingCheaperOffers {
            return
        }

        comparisonTask?.cancel()
        if force || comparisonResultItemId != item.id {
            comparisonResult = nil
        }
        comparisonResultItemId = item.id
        isFindingCheaperOffers = true
        comparisonErrorMessage = nil

        let svc = comparisonService
        let weakBox = WeakDashboardBox(self)
        AppLogger.info("Finding cheaper offers for '\(item.title)'")

        comparisonTask = Task {
            let result = await svc.findTopOffers(for: item)
            if Task.isCancelled { return }
            guard let vm = weakBox.value else { return }
            vm.isFindingCheaperOffers = false
            vm.comparisonResultItemId = item.id
            vm.comparisonResult = result
            vm.comparisonErrorMessage = result.isSuccess ? nil : result.errorMessage
            AppLogger.info("Comparison scan finished for '\(item.title)': \(result.topOffers.count) offer(s)")
        }
    }

    public func openComparisonCapture(url: String) {
        var trimmed = url.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.isEmpty && !trimmed.lowercased().hasPrefix("http://") && !trimmed.lowercased().hasPrefix("https://") {
            trimmed = "https://" + trimmed
        }
        comparisonCaptureInitialURL = trimmed.isEmpty ? "https://www.ceneje.si" : trimmed
        isComparisonCaptureOpen = true
    }

    public func importCapturedComparisonOffers(
        _ offers: [(seller: String, priceCents: Int, currency: String, url: String)],
        for item: TrackedItem,
        pageURL: String
    ) {
        guard !offers.isEmpty else {
            showStatus("No offers selected to import.", isError: true)
            return
        }

        let trackedCents = item.currentPriceCents
        var merged: [ComparisonOffer] = (comparisonResultItemId == item.id) ? (comparisonResult?.topOffers ?? []) : []
        var seen = Set(merged.map { "\($0.sellerName.lowercased())|\($0.priceCents)" })

        for raw in offers {
            let seller = raw.seller.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !seller.isEmpty, raw.priceCents > 0 else { continue }
            let key = "\(seller.lowercased())|\(raw.priceCents)"
            guard seen.insert(key).inserted else { continue }

            let convertedPrice = CurrencyFormatter.convertCents(raw.priceCents, from: raw.currency, to: item.currency)
            var savingsCents: Int?
            var savingsPct: Int?
            if let ref = trackedCents, ref > 0 {
                savingsCents = ref - convertedPrice
                savingsPct = Int(((Double(ref - convertedPrice) * 100.0) / Double(ref)).rounded())
            }

            merged.append(
                ComparisonOffer(
                    rank: 0,
                    sellerName: seller,
                    priceCents: raw.priceCents,
                    currency: raw.currency,
                    savingsPercentVsTracked: savingsPct,
                    savingsCentsVsTracked: savingsCents,
                    offerPageUrl: raw.url.isEmpty ? pageURL : raw.url
                )
            )
        }

        let sorted = merged.sorted { lhs, rhs in
            let l = CurrencyFormatter.convertCents(lhs.priceCents, from: lhs.currency, to: item.currency)
            let r = CurrencyFormatter.convertCents(rhs.priceCents, from: rhs.currency, to: item.currency)
            return l < r
        }
        let reranked = sorted.enumerated().map { idx, offer in
            ComparisonOffer(
                rank: idx + 1,
                sellerName: offer.sellerName,
                priceCents: offer.priceCents,
                currency: offer.currency,
                savingsPercentVsTracked: offer.savingsPercentVsTracked,
                savingsCentsVsTracked: offer.savingsCentsVsTracked,
                offerPageUrl: offer.offerPageUrl
            )
        }

        comparisonResult = ComparisonSearchResult(
            isSuccess: true,
            matchedProductName: item.title,
            totalOffersFound: reranked.count,
            topOffers: reranked,
            comparisonPageUrl: pageURL,
            errorMessage: nil,
            quickSearchLinks: comparisonResult?.quickSearchLinks ?? []
        )
        comparisonResultItemId = item.id
        comparisonErrorMessage = nil
        isComparisonCaptureOpen = false
        AppLogger.info("Imported \(offers.count) captured offer(s) for '\(item.title)' from \(pageURL)")
        showStatus("Captured \(offers.count) offer(s) into Compare Stores")
    }

    public func trackComparisonOfferOnGraph(_ offer: ComparisonOffer, for item: TrackedItem) {
        let existingSources = (try? repo.getItemSources(itemId: item.id)) ?? []
        let colorHex = TrackedItemSource.nextColorHex(excluding: existingSources.map(\.colorHex))
        let now = Date()
        do {
            let saved = try repo.addOrUpdateItemSource(
                itemId: item.id,
                sourceName: offer.sellerName,
                url: offer.offerPageUrl,
                colorHex: colorHex,
                currency: offer.currency,
                currentPriceCents: offer.priceCents,
                checkedUtc: now
            )
            try repo.upsertSourceDailyPrice(
                sourceId: saved.id,
                recordedDate: DateFormatting.dateOnlyString(from: now),
                priceCents: offer.priceCents,
                recordedUtc: now
            )
            loadSelectedItemDetails()
            AppLogger.info("Added comparison source '\(offer.sellerName)' (\(offer.formattedPrice)) to item #\(item.id)")
            showStatus("Added \(offer.sellerName) (\(offer.formattedPrice)) to price graph")
        } catch {
            AppLogger.error("Failed to save comparison offer on graph: \(error.localizedDescription)")
            showStatus("Could not add offer to graph: \(error.localizedDescription)", isError: true)
        }
    }

    // MARK: - Notifications

    public func openNotification(_ note: DealNotification) {
        _ = runDB("Mark notification read", { try repo.markNotificationRead(id: note.id) })
        isNotificationsOpen = false
        selectedItemId = note.itemId
        reloadAll()
    }

    public func markAllNotificationsRead() {
        if runDB("Mark notifications read", { try repo.markAllNotificationsRead() }) {
            reloadAll()
        }
    }

    public func clearNotifications() {
        if runDB("Clear notifications", { try repo.clearNotifications() }) {
            reloadAll()
        }
    }

    // MARK: - Settings & View Layout

    public func updateSettings(_ mutate: (inout AppSettings) -> Void) {
        var copy = settings
        let oldInterval = copy.checkIntervalHours
        let oldTheme = copy.theme
        mutate(&copy)
        settings = copy
        _ = runDB("Save settings", { try repo.saveSettings(copy) })
        if copy.checkIntervalHours != oldInterval {
            scheduler?.reschedule(intervalHours: copy.checkIntervalHours)
        }
        if copy.theme != oldTheme {
            applyTheme(copy.theme)
        }
    }

    public func applyTheme(_ preference: AppThemePreference) {
        let appearance: NSAppearance?
        switch preference {
        case .dark: appearance = NSAppearance(named: .darkAqua)
        case .light: appearance = NSAppearance(named: .aqua)
        case .system: appearance = nil
        }
        NSApp?.appearance = appearance
        NSApp?.windows.forEach { $0.appearance = appearance }
        popoverWindow?.appearance = appearance
        mainWindow?.appearance = appearance
        lastAppliedTheme = preference
        AppLogger.info("Theme applied app-wide: \(preference.rawValue)")
    }

    public func registerWindow(_ window: NSWindow, isMenuBarPopover: Bool) {
        if isMenuBarPopover {
            popoverWindow = window
        } else {
            mainWindow = window
            window.identifier = NSUserInterfaceItemIdentifier("main-window")
        }
        let target = nsAppearance
        if window.appearance?.name != target?.name {
            window.appearance = target
        }
    }

    public func resolveMainWindow() -> NSWindow? {
        if let mainWindow {
            return mainWindow
        }
        return NSApp?.windows.first { window in
            if window === popoverWindow { return false }
            if window.identifier?.rawValue == "main-window" { return true }
            return window.title == "WishPal" && window.canBecomeMain && window.level == .normal
        }
    }

    public func expandToMainWindow(openWindowAction: () -> Void) {
        // Dismiss the menu bar popover cleanly so two live views don't coexist
        if let popover = popoverWindow, popover.isVisible {
            popover.orderOut(nil)
        }
        let wasVisibleMain = resolveMainWindow()?.isVisible ?? false
        NSApp.setActivationPolicy(.regular)
        openWindowAction()

        DispatchQueue.main.asyncAfter(deadline: .now() + 0.08) { [weak self] in
            guard let self else { return }
            self.applyTheme(self.settings.theme)
            if let window = self.resolveMainWindow() {
                if window.isMiniaturized {
                    window.deminiaturize(nil)
                }
                if !wasVisibleMain && !window.styleMask.contains(.fullScreen) {
                    let visible = (window.screen ?? NSScreen.main)?.visibleFrame
                    let maxW = visible.map { Int($0.width) - 40 } ?? 1280
                    let maxH = visible.map { Int($0.height) - 40 } ?? 800
                    let targetW = min(maxW, max(960, max(1080, self.settings.widgetWidth)))
                    let targetH = min(maxH, max(600, max(680, self.settings.widgetHeight)))
                    window.setContentSize(NSSize(width: targetW, height: targetH))
                    window.center()
                }
                window.makeKeyAndOrderFront(nil)
                if self.settings.permanentFullScreen && !window.styleMask.contains(.fullScreen) {
                    window.toggleFullScreen(nil)
                }
            }
            NSApp.activate(ignoringOtherApps: true)
        }
    }

    public func setAccentPalette(_ palette: AccentPalette) {
        settings.accentPalette = palette
        _ = runDB("Save accent palette", { try repo.saveAccentPalette(palette) })
        applyDockIcon(for: palette)
        AppLogger.info("Accent palette switched to \(palette.rawValue)")
    }

    private func applyDockIcon(for palette: AccentPalette) {
        guard let image = AccentPaletteCatalog.logoImage(for: palette) else { return }
        NSApp?.applicationIconImage = image
        lastAppliedDockPalette = palette
    }

    public func setLaunchAtLogin(_ enabled: Bool) {
        let result = LaunchAtLoginService.setEnabled(enabled)
        switch result {
        case .success:
            updateSettings { $0.launchAtLogin = enabled }
            showStatus(enabled ? "Launch at Login enabled" : "Launch at Login disabled")
        case .failure(let error):
            showStatus(error.localizedDescription, isError: true)
        }
    }

    public func setPermanentFullScreen(_ enabled: Bool) {
        updateSettings { $0.permanentFullScreen = enabled }
        applyPermanentFullScreen(enabled)
        AppLogger.info("Permanent full screen set to \(enabled)")
    }

    public func applyPermanentFullScreen(_ enabled: Bool) {
        guard let window = resolveMainWindow(), window.isVisible else { return }
        let isCurrentlyFullScreen = window.styleMask.contains(.fullScreen)
        if enabled != isCurrentlyFullScreen {
            window.toggleFullScreen(nil)
        }
    }

    public func applyLayoutPreset(_ preset: ViewLayoutPreferences) {
        updateSettings { $0.viewLayout = preset }
    }

    public func adjustUiScale(delta: Int) {
        let next = max(1, min(5, settings.uiScaleLevel + delta))
        guard next != settings.uiScaleLevel else {
            showStatus("UI Scale: \(uiScaleLabel)")
            return
        }
        updateSettings { $0.uiScaleLevel = next }
        showStatus("UI Scale: \(uiScaleLabel)")
    }

    public func resetUiScale() {
        updateSettings { $0.uiScaleLevel = 3 }
        showStatus("UI Scale: \(uiScaleLabel)")
    }

    public func applyWindowSizePreset(_ preset: String) {
        let targetSize: (width: Int, height: Int)
        switch preset {
        case "Compact":
            targetSize = (780, 520)
        case "Wide":
            targetSize = (1240, 760)
        default:
            targetSize = (960, 640)
        }
        updateSettings {
            $0.widgetWidth = targetSize.width
            $0.widgetHeight = targetSize.height
        }
        if let window = resolveMainWindow(), window.isVisible,
           !window.styleMask.contains(.fullScreen) {
            var frame = window.frame
            let newWidth = CGFloat(targetSize.width)
            let newHeight = CGFloat(targetSize.height)
            let topY = frame.maxY
            frame.size = NSSize(width: newWidth, height: newHeight)
            frame.origin.y = topY - newHeight
            window.setFrame(frame, display: true, animate: true)
        }
        showStatus("Window size: \(preset) (\(targetSize.width)×\(targetSize.height))")
    }

    // MARK: - Backup / CSV / System Actions

    public func exportJSONBackup(onlyGroupId: Int64? = nil, suggestedName: String = "WishPal-Backup.json") {
        NSApp.activate(ignoringOtherApps: true)
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.json]
        panel.nameFieldStringValue = suggestedName
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            let json = try BackupService.exportJSON(repo: repo, onlyGroupId: onlyGroupId)
            try json.write(to: url, atomically: true, encoding: .utf8)
            showStatus("Backup exported to \(url.lastPathComponent)")
        } catch {
            showStatus("Export failed: \(error.localizedDescription)", isError: true)
        }
    }

    public func importJSONBackup() {
        NSApp.activate(ignoringOtherApps: true)
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.json]
        panel.allowsMultipleSelection = false
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            let json = try String(contentsOf: url, encoding: .utf8)
            let res = try BackupService.importJSON(json, into: repo)
            reloadAll()
            showStatus("Imported \(res.importedItems) item(s), \(res.importedGroups) group(s)")
        } catch {
            showStatus("Import failed: \(error.localizedDescription)", isError: true)
        }
    }

    public func exportWishlistCSV() {
        NSApp.activate(ignoringOtherApps: true)
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.commaSeparatedText]
        panel.nameFieldStringValue = "WishPal-Wishlist.csv"
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            let csv = try BackupService.exportWishlistCSV(repo: repo)
            try csv.write(to: url, atomically: true, encoding: .utf8)
            showStatus("CSV exported to \(url.lastPathComponent)")
        } catch {
            showStatus("CSV export failed: \(error.localizedDescription)", isError: true)
        }
    }

    public func exportSelectedHistoryCSV() {
        guard let item = selectedItem else { return }
        NSApp.activate(ignoringOtherApps: true)
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.commaSeparatedText]
        let safeTitle = item.title.prefix(32).replacingOccurrences(of: "/", with: "-")
        panel.nameFieldStringValue = "\(safeTitle)-history.csv"
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            let csv = BackupService.exportItemHistoryCSV(item: item, history: selectedHistory)
            try csv.write(to: url, atomically: true, encoding: .utf8)
            showStatus("Exported price history CSV")
        } catch {
            showStatus("Export failed: \(error.localizedDescription)", isError: true)
        }
    }

    public func openDataFolder() {
        let dir = DiscountRepository.defaultDataDirectoryURL
        _ = try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        NSWorkspace.shared.open(dir)
    }

    public func openLogsFolder() {
        let dir = AppLogger.logsDirectoryURL
        _ = try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        NSWorkspace.shared.open(dir)
    }

    public func reportUnsupportedStore(urlOverride: String? = nil) {
        var domain = ""
        let rawCandidate: String? = {
            if let override = urlOverride?.trimmingCharacters(in: .whitespacesAndNewlines), !override.isEmpty {
                return override
            }
            if let failed = lastFailedURL?.trimmingCharacters(in: .whitespacesAndNewlines), !failed.isEmpty {
                return failed
            }
            if isAddBarInputURL {
                return newItemURL.trimmingCharacters(in: .whitespacesAndNewlines)
            }
            return selectedItem?.url.trimmingCharacters(in: .whitespacesAndNewlines)
        }()

        if let candidate = rawCandidate, !candidate.isEmpty {
            let lower = candidate.lowercased()
            let normalized = (lower.hasPrefix("http://") || lower.hasPrefix("https://"))
                ? candidate
                : "https://\(candidate)"
            if let host = URL(string: normalized)?.host, !host.isEmpty {
                domain = host
            }
        }

        let title = domain.isEmpty
            ? "Unsupported store request"
            : "Unsupported store: \(domain)"
        let body = "Domain: \(domain.isEmpty ? "(enter store domain)" : domain)\nWishPal version: \(Self.appVersionDisplay)"
        let allowed = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")
        let encodedTitle = title.addingPercentEncoding(withAllowedCharacters: allowed) ?? ""
        let encodedBody = body.addingPercentEncoding(withAllowedCharacters: allowed) ?? ""
        let issueURLString = "https://github.com/Riba007Z/WishPal/issues/new?title=\(encodedTitle)&body=\(encodedBody)"
        if let issueURL = URL(string: issueURLString) {
            NSWorkspace.shared.open(issueURL)
        }
    }

    public func openInBrowser(_ urlString: String) {
        let decorated = affiliateLinkService.decorateOutboundURL(urlString)
        guard let url = URL(string: decorated) else { return }
        NSWorkspace.shared.open(url)
    }

    public func copyToClipboard(_ text: String, label: String = "Copied to clipboard") {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
        showStatus(label)
    }

    private static let lastReleaseDateKey = "dr_last_installed_asset_ts"
    private static let lastBuildNumberKey = "dr_last_installed_build_num"

    public func checkForUpdates(silent: Bool = false) async {
        guard !isCheckingUpdates else { return }
        isCheckingUpdates = true
        defer { isCheckingUpdates = false }

        if !silent {
            updateStatusText = "Checking GitHub Releases…"
        }

        if let info = await updateService.checkForUpdate(currentVersion: Self.appVersion) {
            let localBuild = Self.appBuildNumber

            let isBuildNewer: Bool
            if let remoteBuild = info.buildNumber, remoteBuild > 0 {
                isBuildNewer = remoteBuild > localBuild
            } else {
                isBuildNewer = false
            }

            let isAssetNewer: Bool
            if info.latestTag == "macos-latest", let assetDate = info.publishedAt, info.buildNumber == nil {
                let storedTs = UserDefaults.standard.double(forKey: Self.lastReleaseDateKey)
                let exeURL = Bundle.main.executableURL ?? Bundle.main.bundleURL
                let localDate = (try? FileManager.default.attributesOfItem(atPath: exeURL.path)[.modificationDate] as? Date) ?? .distantPast
                let baseline = storedTs > 0 ? Date(timeIntervalSince1970: storedTs) : localDate
                isAssetNewer = assetDate.timeIntervalSince(baseline) > 30
            } else {
                isAssetNewer = false
            }

            AppLogger.info("Update check: local=\(Self.appVersion) (build \(localBuild)), remote=\(info.displayLabel), versionNewer=\(info.isUpdateAvailable), buildNewer=\(isBuildNewer), assetNewer=\(isAssetNewer)")

            if info.isUpdateAvailable || isBuildNewer || isAssetNewer {
                let effective = UpdateCheckResult(
                    isUpdateAvailable: true,
                    latestTag: info.latestTag,
                    releaseURL: info.releaseURL,
                    downloadURL: info.downloadURL,
                    assetFileName: info.assetFileName,
                    publishedAt: info.publishedAt,
                    buildNumber: info.buildNumber,
                    releaseVersion: info.releaseVersion
                )
                updateInfo = effective
                updateStatusText = "Update ready: \(effective.displayLabel)"
                if !silent {
                    showStatus("Update available: \(effective.displayLabel)")
                }
                return
            } else {
                updateInfo = nil
                updateStatusText = "Up to date (\(Self.appVersionDisplay))"
                if !silent {
                    showStatus("You're on the latest version (\(Self.appVersionDisplay))")
                }
                return
            }
        }

        if !silent {
            if let latest = await updateService.checkLatestBranchCommit() {
                updateStatusText = "Latest commit: \(String(latest.sha.prefix(7))) — \(latest.message)"
                showStatus("No prebuilt release yet. Latest commit: \(String(latest.sha.prefix(7)))")
            } else {
                updateStatusText = "Could not reach GitHub Releases."
                showStatus("Could not check for updates right now.", isError: true)
            }
        }
    }

    public func installAvailableUpdate(_ info: UpdateCheckResult) {
        guard !isDownloadingUpdate, let downloadURL = info.downloadURL else { return }
        isDownloadingUpdate = true
        updateDownloadProgress = 0
        updateStatusText = "Downloading \(info.displayLabel)…"
        AppLogger.info("Starting update download from \(downloadURL)")

        let updater = updateService
        let weakBox = WeakDashboardBox(self)
        Task {
            do {
                let archiveURL = try await updater.downloadAsset(
                    from: downloadURL,
                    suggestedFileName: info.assetFileName
                ) { progress in
                    Task { @MainActor in
                        weakBox.value?.updateDownloadProgress = progress
                    }
                }
                weakBox.value?.updateStatusText = "Installing and relaunching…"
                try await Task.detached(priority: .userInitiated) {
                    try MacAutoUpdater.installArchiveAndRelaunch(archiveURL: archiveURL)
                }.value
                if let assetDate = info.publishedAt {
                    UserDefaults.standard.set(assetDate.timeIntervalSince1970, forKey: Self.lastReleaseDateKey)
                }
                if let build = info.buildNumber {
                    UserDefaults.standard.set(build, forKey: Self.lastBuildNumberKey)
                }
            } catch {
                AppLogger.error("Update failed: \(error.localizedDescription)")
                weakBox.value?.isDownloadingUpdate = false
                weakBox.value?.updateStatusText = "Update failed: \(error.localizedDescription)"
                weakBox.value?.showStatus("Update failed: \(error.localizedDescription)", isError: true)
            }
        }
    }

    // MARK: - Helpers

    public func showStatus(_ message: String, isError: Bool = false) {
        statusMessage = message
        statusIsError = isError
        statusDismissTask?.cancel()
        let timeout: UInt64 = isError ? 10_000_000_000 : 4_500_000_000
        statusDismissTask = Task {
            try? await Task.sleep(nanoseconds: timeout)
            if !Task.isCancelled {
                self.statusMessage = nil
                self.lastFailedURL = nil
            }
        }
    }

    public func closeAllPopovers() {
        isNotificationsOpen = false
        isCustomizeViewOpen = false
        isSettingsOpen = false
    }

    public func triggerSearchFocus() {
        shouldFocusSearchTrigger += 1
    }
}
