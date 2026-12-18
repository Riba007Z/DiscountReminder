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
    public static let appVersion = "0.8.0"

    // MARK: - Core dependencies
    public let repo: DiscountRepository
    public let priceCheckService: PriceCheckService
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

    // MARK: - Add bar state
    @Published public var isAddBarVisible: Bool = false
    @Published public var newItemURL: String = ""
    @Published public var newItemCategory: ProductCategory = .all
    @Published public var isAddingItem: Bool = false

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
    @Published public var updateInfo: UpdateCheckResult?
    @Published public var lastDeletedItem: TrackedItem?
    @Published public var lastDeletedHistory: [PricePoint] = []
    @Published public var lastDeletedGroups: Set<Int64> = []
    @Published public var isUndoBannerVisible: Bool = false
    private var undoDismissTask: Task<Void, Never>?
    private var statusDismissTask: Task<Void, Never>?

    // MARK: - Initialization

    public init() {
        let database: DiscountRepository
        do {
            database = try DiscountRepository()
        } catch {
            // Fallback to in-memory DB so UI stays usable if disk path is locked
            database = try! DiscountRepository(databasePath: ":memory:")
        }
        self.repo = database
        let shops = ShopRegistry.makeDefault()
        self.priceCheckService = PriceCheckService(repo: database, shops: shops, notifier: notificationManager)

        let checkSvc = self.priceCheckService
        let weakBox = WeakDashboardBox(self)
        self.scheduler = DailyCheckScheduler {
            _ = await checkSvc.refreshAll()
            await MainActor.run {
                weakBox.value?.reloadAll()
            }
        }

        self.extensionBridge = LocalExtensionBridge(
            repo: database,
            priceCheckService: checkSvc,
            onItemTracked: { [weak self] itemId in
                self?.reloadAll()
                self?.selectedItemId = itemId
                self?.showStatus("Added from browser extension")
            }
        )

        reloadAll()
        if let first = filteredItems.first {
            selectedItemId = first.id
        }
        notificationManager.requestAuthorizationIfPossible()
        extensionBridge?.start()
        scheduler?.start(intervalHours: settings.checkIntervalHours)

        Task {
            await checkForUpdates(silent: true)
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
        allItems = (try? repo.getAllItems()) ?? []
        groups = (try? repo.getAllGroups()) ?? []
        groupMemberships = (try? repo.getAllGroupMemberships()) ?? [:]
        notifications = (try? repo.getNotifications(limit: 50)) ?? []
        unreadCount = (try? repo.getUnreadNotificationCount()) ?? 0
        settings = (try? repo.getSettings()) ?? .default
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
        let url = newItemURL.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !url.isEmpty else {
            showStatus("Please paste a product URL.", isError: true)
            return
        }

        if settings.manualBrowserCapture {
            openBrowserCapture(url: url)
            return
        }

        isAddingItem = true
        let category = newItemCategory
        Task {
            let result = await priceCheckService.addItem(rawURL: url, category: category)
            self.isAddingItem = false
            if result.isSuccess, let item = result.item {
                self.newItemURL = ""
                self.reloadAll()
                self.selectedItemId = item.id
                self.isAddBarVisible = false
                self.showStatus("Tracking \(item.title) at \(item.formattedCurrentPrice)")
            } else if result.isDuplicate, let existing = result.item {
                self.selectedItemId = existing.id
                self.showStatus(result.errorMessage ?? "Already tracking this item.", isError: false)
            } else {
                self.showStatus(result.errorMessage ?? "Failed to add item. Try Browser Capture.", isError: true)
            }
        }
    }

    public func openBrowserCapture(url: String? = nil) {
        let candidate = (url ?? newItemURL).trimmingCharacters(in: .whitespacesAndNewlines)
        if !candidate.isEmpty {
            if candidate.lowercased().hasPrefix("http://") || candidate.lowercased().hasPrefix("https://") {
                browserCaptureInitialURL = candidate
            } else {
                browserCaptureInitialURL = "https://" + candidate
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
            reloadAll()
            selectedItemId = item.id
            showStatus("Captured \(item.title) at \(item.formattedCurrentPrice)")
        } else {
            showStatus(saved.errorMessage ?? "Could not save captured product.", isError: true)
        }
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

    public func toggleFavorite(_ item: TrackedItem) {
        try? repo.setItemFavorite(id: item.id, isFavorite: !item.isFavorite)
        reloadAll()
    }

    public func toggleMute(_ item: TrackedItem) {
        try? repo.setItemMuted(id: item.id, isMuted: !item.isMuted)
        reloadAll()
        showStatus(item.isMuted ? "Alerts unmuted" : "Alerts muted for this item")
    }

    public func updateTitle(_ item: TrackedItem, newTitle: String) {
        let trimmed = newTitle.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        try? repo.setItemTitle(id: item.id, title: trimmed)
        reloadAll()
    }

    public func updatePriority(_ item: TrackedItem, priority: Int) {
        let next = (item.priority == priority) ? 0 : priority
        try? repo.setItemPriority(id: item.id, priority: next)
        reloadAll()
    }

    public func updateCategory(_ item: TrackedItem, category: ProductCategory) {
        try? repo.setItemCategory(id: item.id, category: category)
        reloadAll()
    }

    public func updateTargetPrice(_ item: TrackedItem, rawInput: String) {
        let trimmed = rawInput.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.isEmpty {
            try? repo.setItemTargetPrice(id: item.id, targetPriceCents: nil)
            reloadAll()
            showStatus("Target price cleared")
            return
        }
        guard let cents = PriceParser.tryParseToCents(trimmed) else {
            showStatus("Enter a valid target price (e.g. 199.99).", isError: true)
            return
        }
        try? repo.setItemTargetPrice(id: item.id, targetPriceCents: cents)
        reloadAll()
        showStatus("Target alert set to \(CurrencyFormatter.formatCents(cents, currency: item.currency))")
    }

    public func updateNotes(_ item: TrackedItem, notes: String) {
        try? repo.setItemNotes(id: item.id, notes: notes)
        reloadAll()
    }

    public func toggleGroupMembership(itemId: Int64, groupId: Int64) {
        let isMember = groupMemberships[itemId]?.contains(groupId) == true
        try? repo.setItemGroupMembership(itemId: itemId, groupId: groupId, isMember: !isMember)
        reloadAll()
    }

    public func deleteItem(_ item: TrackedItem) {
        let history = (try? repo.getPriceHistory(itemId: item.id)) ?? []
        let membership = groupMemberships[item.id] ?? []
        try? repo.deleteItem(id: item.id)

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
    }

    public func undoLastDelete() {
        guard let deleted = lastDeletedItem else { return }
        undoDismissTask?.cancel()
        do {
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
        for id in selectedBulkIds {
            try? repo.deleteItem(id: id)
        }
        let count = selectedBulkIds.count
        selectedBulkIds.removeAll()
        isMultiSelectMode = false
        reloadAll()
        showStatus("Deleted \(count) item(s)")
    }

    public func bulkAssignGroup(_ groupId: Int64) {
        for id in selectedBulkIds {
            try? repo.setItemGroupMembership(itemId: id, groupId: groupId, isMember: true)
        }
        let count = selectedBulkIds.count
        selectedBulkIds.removeAll()
        isMultiSelectMode = false
        reloadAll()
        showStatus("Added \(count) item(s) to group")
    }

    public func bulkSetCategory(_ category: ProductCategory) {
        for id in selectedBulkIds {
            try? repo.setItemCategory(id: id, category: category)
        }
        let count = selectedBulkIds.count
        selectedBulkIds.removeAll()
        isMultiSelectMode = false
        reloadAll()
        showStatus("Updated category for \(count) item(s)")
    }

    // MARK: - Groups

    public func createGroup(name: String, colorHex: String, excludeFromTotal: Bool) {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        _ = try? repo.createGroup(name: trimmed, colorHex: colorHex, excludeFromTotal: excludeFromTotal)
        reloadAll()
    }

    public func updateGroup(_ group: ItemGroup, name: String, colorHex: String, excludeFromTotal: Bool) {
        try? repo.updateGroup(id: group.id, name: name, colorHex: colorHex, excludeFromTotal: excludeFromTotal)
        reloadAll()
    }

    public func deleteGroup(_ group: ItemGroup) {
        try? repo.deleteGroup(id: group.id)
        if case .group(let id) = filterMode, id == group.id {
            filterMode = .all
        }
        reloadAll()
    }

    // MARK: - Comparison Sources

    public func addComparisonSource(url: String, customName: String?) async {
        guard let item = selectedItem else { return }
        let res = await priceCheckService.addItemSource(itemId: item.id, rawURL: url, customName: customName)
        loadSelectedItemDetails()
        if res.source != nil {
            if let err = res.error {
                showStatus("Source added (price pending: \(err))")
            } else {
                showStatus("Added comparison source")
            }
        } else {
            showStatus(res.error ?? "Could not add source.", isError: true)
        }
    }

    public func deleteComparisonSource(_ source: TrackedItemSource) {
        try? repo.deleteItemSource(sourceId: source.id)
        loadSelectedItemDetails()
    }

    // MARK: - Notifications

    public func openNotification(_ note: DealNotification) {
        try? repo.markNotificationRead(id: note.id)
        isNotificationsOpen = false
        selectedItemId = note.itemId
        reloadAll()
    }

    public func markAllNotificationsRead() {
        try? repo.markAllNotificationsRead()
        reloadAll()
    }

    public func clearNotifications() {
        try? repo.clearNotifications()
        reloadAll()
    }

    // MARK: - Settings & View Layout

    public func updateSettings(_ mutate: (inout AppSettings) -> Void) {
        var copy = settings
        let oldInterval = copy.checkIntervalHours
        mutate(&copy)
        settings = copy
        try? repo.saveSettings(copy)
        if copy.checkIntervalHours != oldInterval {
            scheduler?.reschedule(intervalHours: copy.checkIntervalHours)
        }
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

    public func applyLayoutPreset(_ preset: ViewLayoutPreferences) {
        updateSettings { $0.viewLayout = preset }
    }

    // MARK: - Backup / CSV / System Actions

    public func exportJSONBackup(onlyGroupId: Int64? = nil, suggestedName: String = "DiscountReminder-Backup.json") {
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
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.commaSeparatedText]
        panel.nameFieldStringValue = "DiscountReminder-Wishlist.csv"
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
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        NSWorkspace.shared.open(dir)
    }

    public func openInBrowser(_ urlString: String) {
        guard let url = URL(string: urlString) else { return }
        NSWorkspace.shared.open(url)
    }

    public func copyToClipboard(_ text: String, label: String = "Copied to clipboard") {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
        showStatus(label)
    }

    public func checkForUpdates(silent: Bool = false) async {
        let info = await updateService.checkForUpdate(currentVersion: Self.appVersion)
        if let info, info.isUpdateAvailable {
            updateInfo = info
            if !silent {
                showStatus("Update available: \(info.latestTag)")
            }
        } else if !silent {
            showStatus("You're on the latest version (v\(Self.appVersion))")
        }
    }

    // MARK: - Helpers

    public func showStatus(_ message: String, isError: Bool = false) {
        statusMessage = message
        statusIsError = isError
        statusDismissTask?.cancel()
        statusDismissTask = Task {
            try? await Task.sleep(nanoseconds: 4_500_000_000)
            if !Task.isCancelled {
                self.statusMessage = nil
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
