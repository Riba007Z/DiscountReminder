import Foundation

public final class DiscountRepository: @unchecked Sendable {
    public let db: SQLiteDatabase

    public static var defaultDatabaseURL: URL {
        let appSupport = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? URL(fileURLWithPath: NSHomeDirectory()).appendingPathComponent("Library/Application Support")
        return appSupport
            .appendingPathComponent("DiscountReminder", isDirectory: true)
            .appendingPathComponent("prices.db")
    }

    public static var defaultDataDirectoryURL: URL {
        defaultDatabaseURL.deletingLastPathComponent()
    }

    public init(databasePath: String? = nil) throws {
        let path = databasePath ?? Self.defaultDatabaseURL.path
        self.db = try SQLiteDatabase(path: path)
        try initializeSchema()
    }

    private func initializeSchema() throws {
        try db.execute("""
            PRAGMA journal_mode = WAL;
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS tracked_items (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                shop_id TEXT NOT NULL,
                external_id TEXT NOT NULL,
                url TEXT NOT NULL,
                title TEXT NOT NULL,
                image_url TEXT NULL,
                currency TEXT NOT NULL DEFAULT 'EUR',
                current_price_cents INTEGER NULL,
                original_price_cents INTEGER NULL,
                discount_percent INTEGER NULL,
                lowest_price_cents INTEGER NULL,
                last_notified_price_cents INTEGER NULL,
                last_checked_utc TEXT NULL,
                last_error TEXT NULL,
                created_utc TEXT NOT NULL,
                category TEXT NOT NULL DEFAULT 'All',
                UNIQUE(shop_id, external_id)
            );

            CREATE TABLE IF NOT EXISTS price_history (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                item_id INTEGER NOT NULL,
                recorded_date TEXT NOT NULL,
                price_cents INTEGER NOT NULL,
                original_price_cents INTEGER NULL,
                recorded_utc TEXT NOT NULL,
                UNIQUE(item_id, recorded_date),
                FOREIGN KEY (item_id) REFERENCES tracked_items(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS notifications (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                item_id INTEGER NOT NULL,
                kind TEXT NOT NULL,
                old_price_cents INTEGER NOT NULL,
                new_price_cents INTEGER NOT NULL,
                discount_percent INTEGER NULL,
                is_read INTEGER NOT NULL DEFAULT 0,
                created_utc TEXT NOT NULL,
                FOREIGN KEY (item_id) REFERENCES tracked_items(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS item_groups (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL UNIQUE,
                created_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS item_group_memberships (
                item_id INTEGER NOT NULL,
                group_id INTEGER NOT NULL,
                PRIMARY KEY (item_id, group_id),
                FOREIGN KEY (item_id) REFERENCES tracked_items(id) ON DELETE CASCADE,
                FOREIGN KEY (group_id) REFERENCES item_groups(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS tracked_item_sources (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                item_id INTEGER NOT NULL,
                source_name TEXT NOT NULL,
                url TEXT NOT NULL,
                color_hex TEXT NOT NULL,
                currency TEXT NOT NULL DEFAULT 'EUR',
                current_price_cents INTEGER NULL,
                last_checked_utc TEXT NULL,
                created_utc TEXT NOT NULL,
                UNIQUE(item_id, url),
                FOREIGN KEY (item_id) REFERENCES tracked_items(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS source_price_history (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                source_id INTEGER NOT NULL,
                recorded_date TEXT NOT NULL,
                price_cents INTEGER NOT NULL,
                recorded_utc TEXT NOT NULL,
                UNIQUE(source_id, recorded_date),
                FOREIGN KEY (source_id) REFERENCES tracked_item_sources(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS app_settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );

            INSERT OR IGNORE INTO app_settings (key, value) VALUES ('check_interval_hours', '24');
            INSERT OR IGNORE INTO app_settings (key, value) VALUES ('theme', 'System');
            INSERT OR IGNORE INTO app_settings (key, value) VALUES ('historical_low_only', 'false');
            """)

        try ensureColumnExists(table: "tracked_items", column: "category", definition: "TEXT NOT NULL DEFAULT 'All'")
        try ensureColumnExists(table: "tracked_items", column: "is_favorite", definition: "INTEGER NOT NULL DEFAULT 0")
        try ensureColumnExists(table: "tracked_items", column: "group_id", definition: "INTEGER NULL")
        try ensureColumnExists(table: "tracked_items", column: "target_price_cents", definition: "INTEGER NULL")
        try ensureColumnExists(table: "tracked_items", column: "priority", definition: "INTEGER NOT NULL DEFAULT 0")
        try ensureColumnExists(table: "tracked_items", column: "notes", definition: "TEXT NULL")
        try ensureColumnExists(table: "tracked_items", column: "ean", definition: "TEXT NULL")
        try ensureColumnExists(table: "tracked_items", column: "is_muted", definition: "INTEGER NOT NULL DEFAULT 0")
        try ensureColumnExists(table: "tracked_items", column: "is_in_stock", definition: "INTEGER NOT NULL DEFAULT 1")
        try ensureColumnExists(table: "item_groups", column: "exclude_from_total", definition: "INTEGER NOT NULL DEFAULT 0")
        try ensureColumnExists(table: "item_groups", column: "color_hex", definition: "TEXT NOT NULL DEFAULT '#60A5FA'")

        try db.execute("""
            INSERT OR IGNORE INTO item_group_memberships (item_id, group_id)
            SELECT id, group_id FROM tracked_items WHERE group_id IS NOT NULL;
            """)
    }

    private func ensureColumnExists(table: String, column: String, definition: String) throws {
        let cols = try db.query("PRAGMA table_info(\(table));") { row in
            row.text(1).lowercased()
        }
        if !cols.contains(column.lowercased()) {
            try db.execute("ALTER TABLE \(table) ADD COLUMN \(column) \(definition);")
        }
    }

    // MARK: - Tracked Items

    private static let itemColumns = """
        id, shop_id, external_id, url, title, image_url, currency,
        current_price_cents, original_price_cents, discount_percent,
        lowest_price_cents, last_notified_price_cents, last_checked_utc,
        last_error, created_utc, category, is_favorite, group_id,
        target_price_cents, priority, notes, ean, is_muted, is_in_stock
        """

    private func mapItem(_ row: SQLiteRow) -> TrackedItem {
        TrackedItem(
            id: row.int64(0),
            shopId: row.text(1),
            externalId: row.text(2),
            url: row.text(3),
            title: row.text(4),
            imageUrl: row.optionalText(5),
            currency: row.text(6),
            currentPriceCents: row.optionalInt(7),
            originalPriceCents: row.optionalInt(8),
            discountPercent: row.optionalInt(9),
            lowestPriceCents: row.optionalInt(10),
            lastNotifiedPriceCents: row.optionalInt(11),
            lastCheckedUtc: DateFormatting.date(fromISO8601: row.optionalText(12)),
            lastError: row.optionalText(13),
            createdUtc: DateFormatting.date(fromISO8601: row.optionalText(14)) ?? Date(),
            category: ProductCategory.parse(row.optionalText(15)),
            isFavorite: row.bool(16),
            groupId: row.optionalInt64(17),
            targetPriceCents: row.optionalInt(18),
            priority: row.int(19),
            notes: row.optionalText(20),
            ean: row.optionalText(21),
            isMuted: row.bool(22),
            isInStock: row.isNull(23) ? true : row.bool(23)
        )
    }

    public func getAllItems() throws -> [TrackedItem] {
        try db.query(
            "SELECT \(Self.itemColumns) FROM tracked_items ORDER BY created_utc DESC, id DESC;",
            map: mapItem
        )
    }

    public func getItemById(_ id: Int64) throws -> TrackedItem? {
        try db.queryOne(
            "SELECT \(Self.itemColumns) FROM tracked_items WHERE id = ? LIMIT 1;",
            [.integer(id)],
            map: mapItem
        )
    }

    public func getItemByExternalId(shopId: String, externalId: String) throws -> TrackedItem? {
        try db.queryOne(
            "SELECT \(Self.itemColumns) FROM tracked_items WHERE lower(shop_id) = lower(?) AND lower(external_id) = lower(?) LIMIT 1;",
            [.text(shopId), .text(externalId)],
            map: mapItem
        )
    }

    public func getItemByEan(_ ean: String) throws -> TrackedItem? {
        let trimmed = ean.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        return try db.queryOne(
            "SELECT \(Self.itemColumns) FROM tracked_items WHERE ean = ? LIMIT 1;",
            [.text(trimmed)],
            map: mapItem
        )
    }

    @discardableResult
    public func insertItem(_ item: TrackedItem) throws -> Int64 {
        try db.run("""
            INSERT INTO tracked_items (
                shop_id, external_id, url, title, image_url, currency,
                current_price_cents, original_price_cents, discount_percent,
                lowest_price_cents, last_notified_price_cents, last_checked_utc,
                last_error, created_utc, category, is_favorite, group_id,
                target_price_cents, priority, notes, ean, is_muted, is_in_stock
            ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);
            """, [
            .text(item.shopId),
            .text(item.externalId),
            .text(item.url),
            .text(item.title),
            .optionalText(item.imageUrl),
            .text(item.currency),
            .optionalInt(item.currentPriceCents),
            .optionalInt(item.originalPriceCents),
            .optionalInt(item.discountPercent),
            .optionalInt(item.lowestPriceCents),
            .optionalInt(item.lastNotifiedPriceCents),
            .optionalText(item.lastCheckedUtc.map { DateFormatting.iso8601String(from: $0) }),
            .optionalText(item.lastError),
            .text(DateFormatting.iso8601String(from: item.createdUtc)),
            .text(item.category.rawValue),
            .bool(item.isFavorite),
            .optionalInt64(item.groupId),
            .optionalInt(item.targetPriceCents),
            .int(item.priority),
            .optionalText(item.notes),
            .optionalText(item.ean),
            .bool(item.isMuted),
            .bool(item.isInStock)
        ])
    }

    public func updateItemAfterCheck(
        id: Int64,
        title: String,
        imageUrl: String?,
        currency: String,
        currentPriceCents: Int,
        originalPriceCents: Int?,
        discountPercent: Int?,
        lowestPriceCents: Int,
        lastNotifiedPriceCents: Int?,
        lastCheckedUtc: Date,
        ean: String? = nil,
        isInStock: Bool = true
    ) throws {
        try db.run("""
            UPDATE tracked_items
            SET title = ?,
                image_url = COALESCE(?, image_url),
                currency = ?,
                current_price_cents = ?,
                original_price_cents = ?,
                discount_percent = ?,
                lowest_price_cents = ?,
                last_notified_price_cents = ?,
                last_checked_utc = ?,
                last_error = NULL,
                ean = COALESCE(?, ean),
                is_in_stock = ?
            WHERE id = ?;
            """, [
            .text(title),
            .optionalText(imageUrl),
            .text(currency),
            .int(currentPriceCents),
            .optionalInt(originalPriceCents),
            .optionalInt(discountPercent),
            .int(lowestPriceCents),
            .optionalInt(lastNotifiedPriceCents),
            .text(DateFormatting.iso8601String(from: lastCheckedUtc)),
            .optionalText(ean),
            .bool(isInStock),
            .integer(id)
        ])
    }

    public func updateItemError(id: Int64, error: String, checkedUtc: Date) throws {
        try db.run(
            "UPDATE tracked_items SET last_error = ?, last_checked_utc = ? WHERE id = ?;",
            [.text(error), .text(DateFormatting.iso8601String(from: checkedUtc)), .integer(id)]
        )
    }

    public func updateItemStockStatus(id: Int64, isInStock: Bool, checkedUtc: Date) throws {
        try db.run(
            "UPDATE tracked_items SET is_in_stock = ?, last_checked_utc = ? WHERE id = ?;",
            [.bool(isInStock), .text(DateFormatting.iso8601String(from: checkedUtc)), .integer(id)]
        )
    }

    public func setItemTitle(id: Int64, title: String) throws {
        try db.run("UPDATE tracked_items SET title = ? WHERE id = ?;", [.text(title), .integer(id)])
    }

    public func setItemFavorite(id: Int64, isFavorite: Bool) throws {
        try db.run("UPDATE tracked_items SET is_favorite = ? WHERE id = ?;", [.bool(isFavorite), .integer(id)])
    }

    public func setItemCategory(id: Int64, category: ProductCategory) throws {
        try db.run("UPDATE tracked_items SET category = ? WHERE id = ?;", [.text(category.rawValue), .integer(id)])
    }

    public func setItemTargetPrice(id: Int64, targetPriceCents: Int?) throws {
        try db.run("UPDATE tracked_items SET target_price_cents = ? WHERE id = ?;", [.optionalInt(targetPriceCents), .integer(id)])
    }

    public func setItemPriority(id: Int64, priority: Int) throws {
        let clamped = min(5, max(0, priority))
        try db.run("UPDATE tracked_items SET priority = ? WHERE id = ?;", [.int(clamped), .integer(id)])
    }

    public func setItemNotes(id: Int64, notes: String?) throws {
        let trimmed = notes?.trimmingCharacters(in: .whitespacesAndNewlines)
        try db.run(
            "UPDATE tracked_items SET notes = ? WHERE id = ?;",
            [.optionalText((trimmed?.isEmpty ?? true) ? nil : trimmed), .integer(id)]
        )
    }

    public func setItemEan(id: Int64, ean: String?) throws {
        try db.run("UPDATE tracked_items SET ean = ? WHERE id = ?;", [.optionalText(ean), .integer(id)])
    }

    public func setItemMuted(id: Int64, isMuted: Bool) throws {
        try db.run("UPDATE tracked_items SET is_muted = ? WHERE id = ?;", [.bool(isMuted), .integer(id)])
    }

    public func deleteItem(id: Int64) throws {
        try db.execute("BEGIN IMMEDIATE;")
        do {
            try db.run(
                "DELETE FROM source_price_history WHERE source_id IN (SELECT id FROM tracked_item_sources WHERE item_id = ?);",
                [.integer(id)]
            )
            try db.run("DELETE FROM tracked_item_sources WHERE item_id = ?;", [.integer(id)])
            try db.run("DELETE FROM item_group_memberships WHERE item_id = ?;", [.integer(id)])
            try db.run("DELETE FROM notifications WHERE item_id = ?;", [.integer(id)])
            try db.run("DELETE FROM price_history WHERE item_id = ?;", [.integer(id)])
            try db.run("DELETE FROM tracked_items WHERE id = ?;", [.integer(id)])
            try db.execute("COMMIT;")
        } catch {
            try? db.execute("ROLLBACK;")
            throw error
        }
    }

    // MARK: - Price History

    public func upsertDailyPrice(
        itemId: Int64,
        recordedDate: String,
        priceCents: Int,
        originalPriceCents: Int?,
        recordedUtc: Date
    ) throws {
        try db.run("""
            INSERT INTO price_history (item_id, recorded_date, price_cents, original_price_cents, recorded_utc)
            VALUES (?, ?, ?, ?, ?)
            ON CONFLICT(item_id, recorded_date) DO UPDATE SET
                price_cents = excluded.price_cents,
                original_price_cents = excluded.original_price_cents,
                recorded_utc = excluded.recorded_utc;
            """, [
            .integer(itemId),
            .text(recordedDate),
            .int(priceCents),
            .optionalInt(originalPriceCents),
            .text(DateFormatting.iso8601String(from: recordedUtc))
        ])
    }

    public func getPriceHistory(itemId: Int64) throws -> [PricePoint] {
        try db.query("""
            SELECT id, item_id, recorded_date, price_cents, original_price_cents, recorded_utc
            FROM price_history
            WHERE item_id = ?
            ORDER BY recorded_date ASC;
            """, [.integer(itemId)]) { row in
            PricePoint(
                id: row.int64(0),
                itemId: row.int64(1),
                recordedDate: row.text(2),
                priceCents: row.int(3),
                originalPriceCents: row.optionalInt(4),
                recordedUtc: DateFormatting.date(fromISO8601: row.optionalText(5)) ?? Date()
            )
        }
    }

    // MARK: - Notifications

    @discardableResult
    public func insertNotification(
        itemId: Int64,
        kind: DealNotificationKind,
        oldPriceCents: Int,
        newPriceCents: Int,
        discountPercent: Int?,
        createdUtc: Date
    ) throws -> Int64 {
        try db.run("""
            INSERT INTO notifications (item_id, kind, old_price_cents, new_price_cents, discount_percent, is_read, created_utc)
            VALUES (?, ?, ?, ?, ?, 0, ?);
            """, [
            .integer(itemId),
            .text(kind.rawValue),
            .int(oldPriceCents),
            .int(newPriceCents),
            .optionalInt(discountPercent),
            .text(DateFormatting.iso8601String(from: createdUtc))
        ])
    }

    public func getNotifications(limit: Int = 50) throws -> [DealNotification] {
        try db.query("""
            SELECT n.id, n.item_id, t.title, t.currency, n.kind, n.old_price_cents,
                   n.new_price_cents, n.discount_percent, n.is_read, n.created_utc
            FROM notifications n
            INNER JOIN tracked_items t ON t.id = n.item_id
            ORDER BY n.created_utc DESC, n.id DESC
            LIMIT ?;
            """, [.int(limit)]) { row in
            DealNotification(
                id: row.int64(0),
                itemId: row.int64(1),
                itemTitle: row.text(2),
                currency: row.text(3),
                kind: DealNotificationKind.parse(row.text(4)),
                oldPriceCents: row.int(5),
                newPriceCents: row.int(6),
                discountPercent: row.optionalInt(7),
                isRead: row.bool(8),
                createdUtc: DateFormatting.date(fromISO8601: row.optionalText(9)) ?? Date()
            )
        }
    }

    public func getUnreadNotificationCount() throws -> Int {
        try db.queryOne("SELECT COUNT(*) FROM notifications WHERE is_read = 0;") { row in
            row.int(0)
        } ?? 0
    }

    public func markNotificationRead(id: Int64) throws {
        try db.run("UPDATE notifications SET is_read = 1 WHERE id = ?;", [.integer(id)])
    }

    public func markAllNotificationsRead() throws {
        try db.run("UPDATE notifications SET is_read = 1 WHERE is_read = 0;")
    }

    public func clearNotifications() throws {
        try db.run("DELETE FROM notifications;")
    }

    // MARK: - Groups & Memberships

    public func getAllGroups() throws -> [ItemGroup] {
        try db.query(
            "SELECT id, name, created_utc, exclude_from_total, color_hex FROM item_groups ORDER BY lower(name) ASC;"
        ) { row in
            ItemGroup(
                id: row.int64(0),
                name: row.text(1),
                createdUtc: DateFormatting.date(fromISO8601: row.optionalText(2)) ?? Date(),
                excludeFromTotal: row.bool(3),
                colorHex: row.optionalText(4) ?? "#0A84FF"
            )
        }
    }

    public func createGroup(name: String, colorHex: String = "#0A84FF", excludeFromTotal: Bool = false) throws -> ItemGroup {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        if let existing = try getAllGroups().first(where: { $0.name.caseInsensitiveCompare(trimmed) == .orderedSame }) {
            return existing
        }
        let now = Date()
        let id = try db.run(
            "INSERT INTO item_groups (name, created_utc, exclude_from_total, color_hex) VALUES (?, ?, ?, ?);",
            [.text(trimmed), .text(DateFormatting.iso8601String(from: now)), .bool(excludeFromTotal), .text(colorHex)]
        )
        return ItemGroup(id: id, name: trimmed, createdUtc: now, excludeFromTotal: excludeFromTotal, colorHex: colorHex)
    }

    public func updateGroup(id: Int64, name: String, colorHex: String, excludeFromTotal: Bool) throws {
        try db.run(
            "UPDATE item_groups SET name = ?, color_hex = ?, exclude_from_total = ? WHERE id = ?;",
            [.text(name.trimmingCharacters(in: .whitespacesAndNewlines)), .text(colorHex), .bool(excludeFromTotal), .integer(id)]
        )
    }

    public func deleteGroup(id: Int64) throws {
        try db.execute("BEGIN IMMEDIATE;")
        do {
            try db.run("UPDATE tracked_items SET group_id = NULL WHERE group_id = ?;", [.integer(id)])
            try db.run("DELETE FROM item_group_memberships WHERE group_id = ?;", [.integer(id)])
            try db.run("DELETE FROM item_groups WHERE id = ?;", [.integer(id)])
            try db.execute("COMMIT;")
        } catch {
            try? db.execute("ROLLBACK;")
            throw error
        }
    }

    public func getAllGroupMemberships() throws -> [Int64: Set<Int64>] {
        let rows = try db.query("SELECT item_id, group_id FROM item_group_memberships;") { row in
            (row.int64(0), row.int64(1))
        }
        var map: [Int64: Set<Int64>] = [:]
        for (itemId, groupId) in rows {
            map[itemId, default: []].insert(groupId)
        }
        return map
    }

    public func setItemGroupMembership(itemId: Int64, groupId: Int64, isMember: Bool) throws {
        if isMember {
            try db.run(
                "INSERT OR IGNORE INTO item_group_memberships (item_id, group_id) VALUES (?, ?);",
                [.integer(itemId), .integer(groupId)]
            )
        } else {
            try db.run(
                "DELETE FROM item_group_memberships WHERE item_id = ? AND group_id = ?;",
                [.integer(itemId), .integer(groupId)]
            )
        }
    }

    // MARK: - Extra Comparison Sources

    public func getItemSources(itemId: Int64) throws -> [TrackedItemSource] {
        try db.query("""
            SELECT id, item_id, source_name, url, color_hex, currency, current_price_cents, last_checked_utc, created_utc
            FROM tracked_item_sources
            WHERE item_id = ?
            ORDER BY id ASC;
            """, [.integer(itemId)]) { row in
            TrackedItemSource(
                id: row.int64(0),
                itemId: row.int64(1),
                sourceName: row.text(2),
                url: row.text(3),
                colorHex: row.text(4),
                currency: row.text(5),
                currentPriceCents: row.optionalInt(6),
                lastCheckedUtc: DateFormatting.date(fromISO8601: row.optionalText(7)),
                createdUtc: DateFormatting.date(fromISO8601: row.optionalText(8)) ?? Date()
            )
        }
    }

    public func addOrUpdateItemSource(
        itemId: Int64,
        sourceName: String,
        url: String,
        colorHex: String,
        currency: String,
        currentPriceCents: Int?,
        checkedUtc: Date
    ) throws -> TrackedItemSource {
        let iso = DateFormatting.iso8601String(from: checkedUtc)
        try db.run("""
            INSERT INTO tracked_item_sources (item_id, source_name, url, color_hex, currency, current_price_cents, last_checked_utc, created_utc)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?)
            ON CONFLICT(item_id, url) DO UPDATE SET
                source_name = excluded.source_name,
                currency = excluded.currency,
                current_price_cents = COALESCE(excluded.current_price_cents, tracked_item_sources.current_price_cents),
                last_checked_utc = excluded.last_checked_utc;
            """, [
            .integer(itemId),
            .text(sourceName),
            .text(url),
            .text(colorHex),
            .text(currency),
            .optionalInt(currentPriceCents),
            .text(iso),
            .text(iso)
        ])

        if let saved = try db.queryOne("""
            SELECT id, item_id, source_name, url, color_hex, currency, current_price_cents, last_checked_utc, created_utc
            FROM tracked_item_sources
            WHERE item_id = ? AND url = ? LIMIT 1;
            """, [.integer(itemId), .text(url)], map: { row in
                TrackedItemSource(
                    id: row.int64(0),
                    itemId: row.int64(1),
                    sourceName: row.text(2),
                    url: row.text(3),
                    colorHex: row.text(4),
                    currency: row.text(5),
                    currentPriceCents: row.optionalInt(6),
                    lastCheckedUtc: DateFormatting.date(fromISO8601: row.optionalText(7)),
                    createdUtc: DateFormatting.date(fromISO8601: row.optionalText(8)) ?? Date()
                )
            }) {
            return saved
        }
        throw SQLiteError.stepFailed("Could not reload saved source.")
    }

    public func deleteItemSource(sourceId: Int64) throws {
        try db.run("DELETE FROM tracked_item_sources WHERE id = ?;", [.integer(sourceId)])
    }

    public func upsertSourceDailyPrice(
        sourceId: Int64,
        recordedDate: String,
        priceCents: Int,
        recordedUtc: Date
    ) throws {
        try db.run("""
            INSERT INTO source_price_history (source_id, recorded_date, price_cents, recorded_utc)
            VALUES (?, ?, ?, ?)
            ON CONFLICT(source_id, recorded_date) DO UPDATE SET
                price_cents = excluded.price_cents,
                recorded_utc = excluded.recorded_utc;
            """, [
            .integer(sourceId),
            .text(recordedDate),
            .int(priceCents),
            .text(DateFormatting.iso8601String(from: recordedUtc))
        ])
    }

    public func getSourcePriceHistory(sourceId: Int64) throws -> [SourcePricePoint] {
        try db.query("""
            SELECT id, source_id, recorded_date, price_cents, recorded_utc
            FROM source_price_history
            WHERE source_id = ?
            ORDER BY recorded_date ASC;
            """, [.integer(sourceId)]) { row in
            SourcePricePoint(
                id: row.int64(0),
                sourceId: row.int64(1),
                recordedDate: row.text(2),
                priceCents: row.int(3),
                recordedUtc: DateFormatting.date(fromISO8601: row.optionalText(4)) ?? Date()
            )
        }
    }

    // MARK: - Settings

    public func getSettings() throws -> AppSettings {
        let pairs = try db.query("SELECT key, value FROM app_settings;") { row in
            (row.text(0), row.text(1))
        }
        var dict: [String: String] = [:]
        for (k, v) in pairs { dict[k] = v }

        return AppSettings(
            checkIntervalHours: Int(dict["check_interval_hours"] ?? "") ?? 24,
            theme: AppThemePreference.parse(dict["theme"]),
            historicalLowOnly: (dict["historical_low_only"] ?? "false").lowercased() == "true",
            regionCode: dict["region_code"] ?? "Auto",
            manualBrowserCapture: (dict["manual_browser_capture"] ?? "false").lowercased() == "true",
            maxResultsCount: Int(dict["max_results_count"] ?? "") ?? 5,
            sortOption: WishlistSortOption.parse(dict["sort_option"]),
            minDropPercent: Int(dict["min_drop_percent"] ?? "") ?? 0,
            widgetWidth: Int(dict["widget_width"] ?? "") ?? 900,
            widgetHeight: Int(dict["widget_height"] ?? "") ?? 600,
            permanentFullScreen: (dict["permanent_full_screen"] ?? "false").lowercased() == "true",
            displayCurrency: dict["display_currency"] ?? "EUR",
            uiScaleLevel: Int(dict["ui_scale_level"] ?? "") ?? 3,
            chartHeight: Int(dict["chart_height"] ?? "") ?? 220,
            sidebarWidth: Int(dict["sidebar_width"] ?? "") ?? 250,
            viewLayout: ViewLayoutPreferences.fromJSON(dict["view_layout_json"]),
            launchAtLogin: (dict["launch_at_login"] ?? "false").lowercased() == "true",
            accentPalette: AccentPalette.parse(dict["accent_palette"])
        )
    }

    public func saveAccentPalette(_ palette: AccentPalette) throws {
        try db.run("""
            INSERT INTO app_settings (key, value) VALUES (?, ?)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """, [.text("accent_palette"), .text(palette.rawValue)])
    }

    public func saveSettings(_ settings: AppSettings) throws {
        let entries: [(String, String)] = [
            ("check_interval_hours", "\(settings.checkIntervalHours)"),
            ("theme", settings.theme.rawValue),
            ("historical_low_only", settings.historicalLowOnly ? "true" : "false"),
            ("region_code", settings.regionCode),
            ("manual_browser_capture", settings.manualBrowserCapture ? "true" : "false"),
            ("max_results_count", "\(settings.maxResultsCount)"),
            ("sort_option", settings.sortOption.rawValue),
            ("min_drop_percent", "\(settings.minDropPercent)"),
            ("widget_width", "\(settings.widgetWidth)"),
            ("widget_height", "\(settings.widgetHeight)"),
            ("permanent_full_screen", settings.permanentFullScreen ? "true" : "false"),
            ("display_currency", settings.displayCurrency),
            ("ui_scale_level", "\(settings.uiScaleLevel)"),
            ("chart_height", "\(settings.chartHeight)"),
            ("sidebar_width", "\(settings.sidebarWidth)"),
            ("view_layout_json", settings.viewLayout.toJSON()),
            ("launch_at_login", settings.launchAtLogin ? "true" : "false"),
            ("accent_palette", settings.accentPalette.rawValue)
        ]
        for (key, value) in entries {
            try db.run("""
                INSERT INTO app_settings (key, value) VALUES (?, ?)
                ON CONFLICT(key) DO UPDATE SET value = excluded.value;
                """, [.text(key), .text(value)])
        }
    }
}
