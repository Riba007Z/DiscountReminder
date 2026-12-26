using System.Globalization;
using DiscountReminder.Core.Models;
using Microsoft.Data.Sqlite;

namespace DiscountReminder.Core.Storage;

public sealed class DiscountRepository
{
    private readonly string _connectionString;

    public DiscountRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken ct)
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        await pragma.ExecuteNonQueryAsync(ct);
        return conn;
    }

    public async Task<TrackedItem?> GetItemByExternalIdAsync(string shopId, string externalId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM tracked_items WHERE shop_id = $shop_id AND external_id = $external_id;";
        cmd.Parameters.AddWithValue("$shop_id", shopId);
        cmd.Parameters.AddWithValue("$external_id", externalId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadTrackedItem(reader) : null;
    }

    public async Task<TrackedItem?> GetItemByIdAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM tracked_items WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadTrackedItem(reader) : null;
    }

    public async Task<TrackedItem?> GetItemByEanAsync(string ean, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ean)) return null;
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM tracked_items WHERE ean = $ean LIMIT 1;";
        cmd.Parameters.AddWithValue("$ean", ean.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadTrackedItem(reader) : null;
    }

    public async Task<IReadOnlyList<TrackedItem>> GetAllItemsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM tracked_items ORDER BY id DESC;";

        var list = new List<TrackedItem>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(ReadTrackedItem(reader));
        }

        return list;
    }

    public async Task<long> InsertItemAsync(TrackedItem item, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO tracked_items (
                shop_id, external_id, url, title, image_url, currency,
                current_price_cents, original_price_cents, discount_percent,
                lowest_price_cents, last_notified_price_cents, last_checked_utc,
                last_error, created_utc, category
            ) VALUES (
                $shop_id, $external_id, $url, $title, $image_url, $currency,
                $current_price_cents, $original_price_cents, $discount_percent,
                $lowest_price_cents, $last_notified_price_cents, $last_checked_utc,
                $last_error, $created_utc, $category
            );
            SELECT last_insert_rowid();
            """;

        cmd.Parameters.AddWithValue("$shop_id", item.ShopId);
        cmd.Parameters.AddWithValue("$external_id", item.ExternalId);
        cmd.Parameters.AddWithValue("$url", item.Url);
        cmd.Parameters.AddWithValue("$title", item.Title);
        cmd.Parameters.AddWithValue("$image_url", (object?)item.ImageUrl ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$currency", item.Currency);
        cmd.Parameters.AddWithValue("$current_price_cents", (object?)item.CurrentPriceCents ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$original_price_cents", (object?)item.OriginalPriceCents ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$discount_percent", (object?)item.DiscountPercent ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lowest_price_cents", (object?)item.LowestPriceCents ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$last_notified_price_cents", (object?)item.LastNotifiedPriceCents ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$last_checked_utc", (object?)item.LastCheckedUtc?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$last_error", (object?)item.LastError ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$created_utc", item.CreatedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$category", item.Category.ToString());

        var result = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    public async Task UpdateItemPriceStateAsync(
        long itemId,
        string title,
        string? imageUrl,
        int? currentPriceCents,
        int? originalPriceCents,
        int? discountPercent,
        int? lowestPriceCents,
        int? lastNotifiedPriceCents,
        DateTimeOffset checkedUtc,
        string? lastError,
        CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE tracked_items
            SET title = $title,
                image_url = $image_url,
                current_price_cents = $current_price_cents,
                original_price_cents = $original_price_cents,
                discount_percent = $discount_percent,
                lowest_price_cents = $lowest_price_cents,
                last_notified_price_cents = $last_notified_price_cents,
                last_checked_utc = $last_checked_utc,
                last_error = $last_error
            WHERE id = $id;
            """;

        cmd.Parameters.AddWithValue("$id", itemId);
        cmd.Parameters.AddWithValue("$title", title);
        cmd.Parameters.AddWithValue("$image_url", (object?)imageUrl ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$current_price_cents", (object?)currentPriceCents ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$original_price_cents", (object?)originalPriceCents ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$discount_percent", (object?)discountPercent ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lowest_price_cents", (object?)lowestPriceCents ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$last_notified_price_cents", (object?)lastNotifiedPriceCents ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$last_checked_utc", checkedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$last_error", (object?)lastError ?? DBNull.Value);

        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task RecordCheckErrorAsync(long itemId, DateTimeOffset checkedUtc, string errorMessage, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE tracked_items
            SET last_checked_utc = $last_checked_utc,
                last_error = $last_error
            WHERE id = $id;
            """;

        cmd.Parameters.AddWithValue("$id", itemId);
        cmd.Parameters.AddWithValue("$last_checked_utc", checkedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$last_error", errorMessage);

        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task DeleteItemAsync(long itemId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM tracked_items WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", itemId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task UpsertDailyPriceAsync(
        long itemId,
        DateOnly localDate,
        int priceCents,
        int? originalPriceCents,
        DateTimeOffset recordedUtc,
        CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO price_history (item_id, recorded_date, price_cents, original_price_cents, recorded_utc)
            VALUES ($item_id, $recorded_date, $price_cents, $original_price_cents, $recorded_utc)
            ON CONFLICT(item_id, recorded_date) DO UPDATE SET
                price_cents = excluded.price_cents,
                original_price_cents = excluded.original_price_cents,
                recorded_utc = excluded.recorded_utc;
            """;

        cmd.Parameters.AddWithValue("$item_id", itemId);
        cmd.Parameters.AddWithValue("$recorded_date", localDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$price_cents", priceCents);
        cmd.Parameters.AddWithValue("$original_price_cents", (object?)originalPriceCents ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$recorded_utc", recordedUtc.ToString("O"));

        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<PricePoint>> GetPriceHistoryAsync(long itemId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, item_id, recorded_date, price_cents, original_price_cents, recorded_utc
            FROM price_history
            WHERE item_id = $item_id
            ORDER BY recorded_date ASC;
            """;
        cmd.Parameters.AddWithValue("$item_id", itemId);

        var list = new List<PricePoint>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new PricePoint(
                reader.GetInt64(0),
                reader.GetInt64(1),
                DateOnly.ParseExact(reader.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                reader.GetInt32(3),
                reader.IsDBNull(4) ? null : reader.GetInt32(4),
                DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture)));
        }

        return list;
    }

    public async Task<long> InsertNotificationAsync(
        long itemId,
        NotificationKind kind,
        int oldPriceCents,
        int newPriceCents,
        int? discountPercent,
        DateTimeOffset createdUtc,
        CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO notifications (item_id, kind, old_price_cents, new_price_cents, discount_percent, is_read, created_utc)
            VALUES ($item_id, $kind, $old_price_cents, $new_price_cents, $discount_percent, 0, $created_utc);
            SELECT last_insert_rowid();
            """;

        cmd.Parameters.AddWithValue("$item_id", itemId);
        cmd.Parameters.AddWithValue("$kind", kind switch
        {
            NotificationKind.HistoricalLow => "historical_low",
            NotificationKind.TargetPriceReached => "target_price_reached",
            _ => "price_drop"
        });
        cmd.Parameters.AddWithValue("$old_price_cents", oldPriceCents);
        cmd.Parameters.AddWithValue("$new_price_cents", newPriceCents);
        cmd.Parameters.AddWithValue("$discount_percent", (object?)discountPercent ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$created_utc", createdUtc.ToString("O"));

        var result = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    public async Task<IReadOnlyList<DealNotification>> GetNotificationsAsync(int limit = 50, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT n.id, n.item_id, t.title, t.url, n.kind, n.old_price_cents, n.new_price_cents, n.discount_percent, n.is_read, n.created_utc
            FROM notifications n
            INNER JOIN tracked_items t ON t.id = n.item_id
            ORDER BY n.id DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);

        var list = new List<DealNotification>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var kind = reader.GetString(4) switch
            {
                "historical_low" => NotificationKind.HistoricalLow,
                "target_price_reached" => NotificationKind.TargetPriceReached,
                _ => NotificationKind.PriceDrop
            };

            list.Add(new DealNotification(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetString(3),
                kind,
                reader.GetInt32(5),
                reader.GetInt32(6),
                reader.IsDBNull(7) ? null : reader.GetInt32(7),
                reader.GetInt32(8) != 0,
                DateTimeOffset.Parse(reader.GetString(9), CultureInfo.InvariantCulture)));
        }

        return list;
    }

    public async Task<int> GetUnreadNotificationCountAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM notifications WHERE is_read = 0;";
        var result = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    public async Task MarkNotificationReadAsync(long notificationId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE notifications SET is_read = 1 WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", notificationId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task MarkAllNotificationsReadAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE notifications SET is_read = 1 WHERE is_read = 0;";
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<AppSettings> GetSettingsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT key, value FROM app_settings;";

        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            dict[reader.GetString(0)] = reader.GetString(1);
        }

        var interval = dict.TryGetValue("check_interval_hours", out var iv) && int.TryParse(iv, out var parsedIv) && parsedIv > 0
            ? parsedIv
            : 24;

        var theme = dict.TryGetValue("theme", out var tv) && Enum.TryParse<AppThemePreference>(tv, true, out var parsedTheme)
            ? parsedTheme
            : AppThemePreference.System;

        var historicalLowOnly = dict.TryGetValue("historical_low_only", out var hlv) && bool.TryParse(hlv, out var parsedHl) && parsedHl;
        var regionCode = dict.TryGetValue("region_code", out var rv) && !string.IsNullOrWhiteSpace(rv)
            ? rv.Trim()
            : "Auto";
        var manualBrowser = dict.TryGetValue("manual_browser_capture", out var mbv) && bool.TryParse(mbv, out var parsedMb) && parsedMb;
        var maxResults = dict.TryGetValue("max_results_count", out var mrv) && int.TryParse(mrv, CultureInfo.InvariantCulture, out var parsedMr) && parsedMr is >= 5 and <= 100
            ? parsedMr
            : 5;
        var sortOption = dict.TryGetValue("sort_option", out var sv) && Enum.TryParse<WishlistSortOption>(sv, true, out var parsedSort)
            ? parsedSort
            : WishlistSortOption.RecentlyAdded;
        var minDrop = dict.TryGetValue("min_drop_percent", out var mdv) && int.TryParse(mdv, CultureInfo.InvariantCulture, out var parsedMd) && parsedMd is >= 0 and <= 90
            ? parsedMd
            : 0;
        var widgetWidth = dict.TryGetValue("widget_width", out var ww) && int.TryParse(ww, CultureInfo.InvariantCulture, out var parsedW) && parsedW is >= 680 and <= 1800
            ? parsedW
            : 820;
        var widgetHeight = dict.TryGetValue("widget_height", out var wh) && int.TryParse(wh, CultureInfo.InvariantCulture, out var parsedH) && parsedH is >= 460 and <= 1200
            ? parsedH
            : 560;
        var permanentFullScreen = dict.TryGetValue("permanent_fullscreen", out var pfs) && bool.TryParse(pfs, out var parsedPfs) && parsedPfs;
        var displayCurrency = dict.TryGetValue("display_currency", out var dc) && !string.IsNullOrWhiteSpace(dc)
            ? dc.Trim().ToUpperInvariant()
            : "EUR";
        var uiScaleLevel = dict.TryGetValue("ui_scale_level", out var usl) && int.TryParse(usl, out var parsedUsl)
            ? Math.Clamp(parsedUsl, 1, 5)
            : 3;
        var chartHeight = dict.TryGetValue("chart_height", out var ch) && int.TryParse(ch, out var parsedCh)
            ? Math.Clamp(parsedCh, 140, 680)
            : 210;
        var sidebarWidth = dict.TryGetValue("sidebar_width", out var sw) && int.TryParse(sw, out var parsedSw)
            ? Math.Clamp(parsedSw, 190, 460)
            : 240;
        var viewLayout = dict.TryGetValue("view_layout_json", out var vl)
            ? ViewLayoutPreferences.FromJson(vl)
            : ViewLayoutPreferences.Advanced;
        var accentPalette = dict.TryGetValue("accent_palette", out var ap)
            && Enum.TryParse<AccentPalette>(ap, ignoreCase: true, out var parsedAp)
            ? parsedAp
            : AccentPalette.EmeraldTeal;
        var searchVerifiedStoresOnly = dict.TryGetValue("search_verified_stores_only", out var svso)
            && bool.TryParse(svso, out var parsedSvso)
            && parsedSvso;
        var storePagePreviewExpanded = dict.TryGetValue("store_page_preview_expanded", out var sppe)
            && bool.TryParse(sppe, out var parsedSppe)
            && parsedSppe;
        var storePagePreviewHeight = dict.TryGetValue("store_page_preview_height", out var spph)
            && int.TryParse(spph, out var parsedSpph)
            ? Math.Clamp(parsedSpph, 220, 1100)
            : 420;
        var storePagePreviewAspectRatio = dict.TryGetValue("store_page_preview_aspect_ratio", out var sppar)
            && sppar is "16:10" or "16:9" or "4:3" or "Full"
            ? sppar
            : "16:10";
        var storePagePreviewZoomPercent = dict.TryGetValue("store_page_preview_zoom_percent", out var sppz)
            && int.TryParse(sppz, out var parsedSppz)
            ? Math.Clamp(parsedSppz, 50, 150)
            : 100;
        var storePagePreviewIdleMinutes = dict.TryGetValue("store_page_preview_idle_minutes", out var sppi)
            && int.TryParse(sppi, out var parsedSppi)
            ? Math.Clamp(parsedSppi, 0, 60)
            : 2;
        var storePagePreviewMuted = !dict.TryGetValue("store_page_preview_muted", out var sppm)
            || !bool.TryParse(sppm, out var parsedSppm)
            || parsedSppm;

        return new AppSettings(interval, theme, historicalLowOnly, regionCode, manualBrowser, maxResults, sortOption, minDrop, widgetWidth, widgetHeight, permanentFullScreen, displayCurrency, uiScaleLevel, chartHeight, sidebarWidth, viewLayout, accentPalette, searchVerifiedStoresOnly, storePagePreviewExpanded, storePagePreviewHeight, storePagePreviewAspectRatio, storePagePreviewZoomPercent, storePagePreviewIdleMinutes, storePagePreviewMuted);
    }

    public async Task SaveWindowSizeAsync(int width, int height, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await UpsertSettingAsync(conn, tx, "widget_width", Math.Clamp(width, 680, 1800).ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "widget_height", Math.Clamp(height, 460, 1200).ToString(CultureInfo.InvariantCulture), ct);
        await tx.CommitAsync(ct);
    }

    public async Task SaveLayoutSizesAsync(int chartHeight, int sidebarWidth, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await UpsertSettingAsync(conn, tx, "chart_height", Math.Clamp(chartHeight, 140, 680).ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "sidebar_width", Math.Clamp(sidebarWidth, 190, 460).ToString(CultureInfo.InvariantCulture), ct);
        await tx.CommitAsync(ct);
    }

    public async Task SaveStorePagePreviewStateAsync(bool expanded, int height, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await UpsertSettingAsync(conn, tx, "store_page_preview_expanded", expanded ? "true" : "false", ct);
        await UpsertSettingAsync(conn, tx, "store_page_preview_height", Math.Clamp(height, 220, 1100).ToString(CultureInfo.InvariantCulture), ct);
        await tx.CommitAsync(ct);
    }

    public async Task SaveStorePagePreviewOptionsAsync(
        string aspectRatio,
        int zoomPercent,
        int idleMinutes,
        bool muted,
        CancellationToken ct = default)
    {
        var normalizedRatio = aspectRatio is "16:10" or "16:9" or "4:3" or "Full" ? aspectRatio : "16:10";
        await using var conn = await OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await UpsertSettingAsync(conn, tx, "store_page_preview_aspect_ratio", normalizedRatio, ct);
        await UpsertSettingAsync(conn, tx, "store_page_preview_zoom_percent", Math.Clamp(zoomPercent, 50, 150).ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "store_page_preview_idle_minutes", Math.Clamp(idleMinutes, 0, 60).ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "store_page_preview_muted", muted ? "true" : "false", ct);
        await tx.CommitAsync(ct);
    }

    public async Task SaveViewLayoutAsync(ViewLayoutPreferences layout, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await UpsertSettingAsync(conn, tx, "view_layout_json", layout.ToJson(), ct);
        await tx.CommitAsync(ct);
    }

    public async Task SaveAccentPaletteAsync(AccentPalette palette, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await UpsertSettingAsync(conn, tx, "accent_palette", palette.ToString(), ct);
        await tx.CommitAsync(ct);
    }

    public async Task SaveSortOptionAsync(WishlistSortOption sortOption, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO app_settings (key, value) VALUES ('sort_option', $value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        cmd.Parameters.AddWithValue("$value", sortOption.ToString());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await UpsertSettingAsync(conn, tx, "check_interval_hours", settings.CheckIntervalHours.ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "theme", settings.Theme.ToString(), ct);
        await UpsertSettingAsync(conn, tx, "historical_low_only", settings.HistoricalLowOnly ? "true" : "false", ct);
        await UpsertSettingAsync(conn, tx, "region_code", string.IsNullOrWhiteSpace(settings.RegionCode) ? "Auto" : settings.RegionCode.Trim(), ct);
        await UpsertSettingAsync(conn, tx, "manual_browser_capture", settings.ManualBrowserCapture ? "true" : "false", ct);
        await UpsertSettingAsync(conn, tx, "max_results_count", Math.Clamp(settings.MaxResultsCount, 5, 100).ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "sort_option", settings.SortOption.ToString(), ct);
        await UpsertSettingAsync(conn, tx, "min_drop_percent", Math.Clamp(settings.MinDropPercent, 0, 90).ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "widget_width", Math.Clamp(settings.WidgetWidth, 680, 1800).ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "widget_height", Math.Clamp(settings.WidgetHeight, 460, 1200).ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "permanent_fullscreen", settings.PermanentFullScreen ? "true" : "false", ct);
        await UpsertSettingAsync(conn, tx, "display_currency", string.IsNullOrWhiteSpace(settings.DisplayCurrency) ? "EUR" : settings.DisplayCurrency.Trim().ToUpperInvariant(), ct);
        await UpsertSettingAsync(conn, tx, "ui_scale_level", Math.Clamp(settings.UiScaleLevel, 1, 5).ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "chart_height", Math.Clamp(settings.ChartHeight, 140, 680).ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "sidebar_width", Math.Clamp(settings.SidebarWidth, 190, 460).ToString(CultureInfo.InvariantCulture), ct);
        if (settings.ViewLayout is not null)
        {
            await UpsertSettingAsync(conn, tx, "view_layout_json", settings.ViewLayout.ToJson(), ct);
        }
        await UpsertSettingAsync(conn, tx, "accent_palette", settings.AccentPalette.ToString(), ct);
        await UpsertSettingAsync(conn, tx, "search_verified_stores_only", settings.SearchVerifiedStoresOnly ? "true" : "false", ct);
        await UpsertSettingAsync(conn, tx, "store_page_preview_expanded", settings.StorePagePreviewExpanded ? "true" : "false", ct);
        await UpsertSettingAsync(conn, tx, "store_page_preview_height", Math.Clamp(settings.StorePagePreviewHeight, 220, 1100).ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "store_page_preview_aspect_ratio", settings.StorePagePreviewAspectRatio is "16:10" or "16:9" or "4:3" or "Full" ? settings.StorePagePreviewAspectRatio : "16:10", ct);
        await UpsertSettingAsync(conn, tx, "store_page_preview_zoom_percent", Math.Clamp(settings.StorePagePreviewZoomPercent, 50, 150).ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "store_page_preview_idle_minutes", Math.Clamp(settings.StorePagePreviewIdleMinutes, 0, 60).ToString(CultureInfo.InvariantCulture), ct);
        await UpsertSettingAsync(conn, tx, "store_page_preview_muted", settings.StorePagePreviewMuted ? "true" : "false", ct);

        await tx.CommitAsync(ct);
    }

    private static async Task UpsertSettingAsync(
        SqliteConnection conn,
        System.Data.Common.DbTransaction tx,
        string key,
        string value,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = (SqliteTransaction)tx;
        cmd.CommandText = """
            INSERT INTO app_settings (key, value) VALUES ($key, $value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$value", value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SetItemFavoriteAsync(long itemId, bool isFavorite, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE tracked_items SET is_favorite = $fav WHERE id = $id;";
        cmd.Parameters.AddWithValue("$fav", isFavorite ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", itemId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SetItemTargetPriceAsync(long itemId, int? targetPriceCents, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE tracked_items SET target_price_cents = $target WHERE id = $id;";
        cmd.Parameters.AddWithValue("$target", (object?)targetPriceCents ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$id", itemId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SetItemPriorityAsync(long itemId, int priority, CancellationToken ct = default)
    {
        var clamped = Math.Clamp(priority, 0, 5);
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE tracked_items SET priority = $priority WHERE id = $id;";
        cmd.Parameters.AddWithValue("$priority", clamped);
        cmd.Parameters.AddWithValue("$id", itemId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SetItemNotesAsync(long itemId, string? notes, CancellationToken ct = default)
    {
        var cleaned = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE tracked_items SET notes = $notes WHERE id = $id;";
        cmd.Parameters.AddWithValue("$notes", (object?)cleaned ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$id", itemId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SetItemTitleAsync(long itemId, string title, CancellationToken ct = default)
    {
        var cleaned = title.Trim();
        if (string.IsNullOrWhiteSpace(cleaned)) return;
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE tracked_items SET title = $title WHERE id = $id;";
        cmd.Parameters.AddWithValue("$title", cleaned);
        cmd.Parameters.AddWithValue("$id", itemId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SetItemMutedAsync(long itemId, bool isMuted, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE tracked_items SET is_muted = $muted WHERE id = $id;";
        cmd.Parameters.AddWithValue("$muted", isMuted ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", itemId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SetItemStockStateAsync(long itemId, bool isInStock, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE tracked_items SET is_in_stock = $stock WHERE id = $id;";
        cmd.Parameters.AddWithValue("$stock", isInStock ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", itemId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SetItemEanAsync(long itemId, string? ean, CancellationToken ct = default)
    {
        var cleaned = string.IsNullOrWhiteSpace(ean) ? null : ean.Trim();
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE tracked_items SET ean = $ean WHERE id = $id;";
        cmd.Parameters.AddWithValue("$ean", (object?)cleaned ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$id", itemId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public sealed record DashboardSnapshot(
        IReadOnlyList<TrackedItem> Items,
        IReadOnlyList<ItemGroup> Groups,
        IReadOnlyDictionary<long, HashSet<long>> Memberships,
        AppSettings Settings,
        IReadOnlyList<DealNotification> Notifications,
        int UnreadCount);

    public async Task<DashboardSnapshot> GetDashboardSnapshotAsync(CancellationToken ct = default)
    {
        // Fast single-connection batch load to minimize SQLite open/pragma overhead on UI refreshes
        var itemsTask = GetAllItemsAsync(ct);
        var groupsTask = GetAllGroupsAsync(ct);
        var membershipsTask = GetAllGroupMembershipsAsync(ct);
        var settingsTask = GetSettingsAsync(ct);
        var notificationsTask = GetNotificationsAsync(30, ct);
        var unreadTask = GetUnreadNotificationCountAsync(ct);

        await Task.WhenAll(itemsTask, groupsTask, membershipsTask, settingsTask, notificationsTask, unreadTask);
        return new DashboardSnapshot(
            await itemsTask,
            await groupsTask,
            await membershipsTask,
            await settingsTask,
            await notificationsTask,
            await unreadTask);
    }

    public async Task SetItemGroupAsync(long itemId, long? groupId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await using (var upd = conn.CreateCommand())
        {
            upd.Transaction = (SqliteTransaction)tx;
            upd.CommandText = "UPDATE tracked_items SET group_id = $gid WHERE id = $id;";
            upd.Parameters.AddWithValue("$gid", (object?)groupId ?? DBNull.Value);
            upd.Parameters.AddWithValue("$id", itemId);
            await upd.ExecuteNonQueryAsync(ct);
        }

        await using (var del = conn.CreateCommand())
        {
            del.Transaction = (SqliteTransaction)tx;
            del.CommandText = "DELETE FROM item_group_memberships WHERE item_id = $id;";
            del.Parameters.AddWithValue("$id", itemId);
            await del.ExecuteNonQueryAsync(ct);
        }

        if (groupId.HasValue)
        {
            await using var ins = conn.CreateCommand();
            ins.Transaction = (SqliteTransaction)tx;
            ins.CommandText = "INSERT OR IGNORE INTO item_group_memberships (item_id, group_id) VALUES ($id, $gid);";
            ins.Parameters.AddWithValue("$id", itemId);
            ins.Parameters.AddWithValue("$gid", groupId.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    public async Task SetItemGroupMembershipAsync(long itemId, long groupId, bool isMember, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = isMember
            ? "INSERT OR IGNORE INTO item_group_memberships (item_id, group_id) VALUES ($item_id, $group_id);"
            : "DELETE FROM item_group_memberships WHERE item_id = $item_id AND group_id = $group_id;";
        cmd.Parameters.AddWithValue("$item_id", itemId);
        cmd.Parameters.AddWithValue("$group_id", groupId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyDictionary<long, HashSet<long>>> GetAllGroupMembershipsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT item_id, group_id FROM item_group_memberships;";

        var map = new Dictionary<long, HashSet<long>>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var itemId = reader.GetInt64(0);
            var groupId = reader.GetInt64(1);
            if (!map.TryGetValue(itemId, out var set))
            {
                set = [];
                map[itemId] = set;
            }
            set.Add(groupId);
        }

        return map;
    }

    public async Task<IReadOnlyList<ItemGroup>> GetAllGroupsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, created_utc, exclude_from_total, color_hex, sort_order FROM item_groups ORDER BY sort_order ASC, name COLLATE NOCASE ASC;";

        var list = new List<ItemGroup>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var color = reader.FieldCount > 4 && !reader.IsDBNull(4) && !string.IsNullOrWhiteSpace(reader.GetString(4))
                ? reader.GetString(4)
                : "#60A5FA";
            var sortOrder = reader.FieldCount > 5 && !reader.IsDBNull(5) ? reader.GetInt32(5) : 0;
            list.Add(new ItemGroup(
                reader.GetInt64(0),
                reader.GetString(1),
                DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture),
                reader.FieldCount > 3 && !reader.IsDBNull(3) && reader.GetInt32(3) != 0,
                color,
                sortOrder));
        }

        return list;
    }

    public async Task SaveItemsOrderAsync(IReadOnlyList<long> orderedItemIds, CancellationToken ct = default)
    {
        if (orderedItemIds.Count == 0) return;
        await using var conn = await OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = (SqliteTransaction)tx;
        cmd.CommandText = "UPDATE tracked_items SET sort_order = $order WHERE id = $id;";
        var orderParam = cmd.Parameters.Add("$order", SqliteType.Integer);
        var idParam = cmd.Parameters.Add("$id", SqliteType.Integer);
        for (var i = 0; i < orderedItemIds.Count; i++)
        {
            orderParam.Value = i;
            idParam.Value = orderedItemIds[i];
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public async Task SaveGroupsOrderAsync(IReadOnlyList<long> orderedGroupIds, CancellationToken ct = default)
    {
        if (orderedGroupIds.Count == 0) return;
        await using var conn = await OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = (SqliteTransaction)tx;
        cmd.CommandText = "UPDATE item_groups SET sort_order = $order WHERE id = $id;";
        var orderParam = cmd.Parameters.Add("$order", SqliteType.Integer);
        var idParam = cmd.Parameters.Add("$id", SqliteType.Integer);
        for (var i = 0; i < orderedGroupIds.Count; i++)
        {
            orderParam.Value = i;
            idParam.Value = orderedGroupIds[i];
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public async Task SetGroupExcludeFromTotalAsync(long groupId, bool excludeFromTotal, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE item_groups SET exclude_from_total = $ex WHERE id = $id;";
        cmd.Parameters.AddWithValue("$ex", excludeFromTotal ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", groupId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SetGroupColorAsync(long groupId, string colorHex, CancellationToken ct = default)
    {
        var safeColor = string.IsNullOrWhiteSpace(colorHex) ? "#60A5FA" : colorHex.Trim();
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE item_groups SET color_hex = $color WHERE id = $id;";
        cmd.Parameters.AddWithValue("$color", safeColor);
        cmd.Parameters.AddWithValue("$id", groupId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<ItemGroup> CreateGroupAsync(string name, CancellationToken ct = default)
    {
        var trimmed = name.Trim();
        var now = DateTimeOffset.UtcNow;
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO item_groups (name, created_utc, sort_order)
            VALUES ($name, $created, COALESCE((SELECT MAX(sort_order) + 1 FROM item_groups), 0));
            SELECT id, name, created_utc, exclude_from_total, color_hex, sort_order FROM item_groups WHERE name = $name;
            """;
        cmd.Parameters.AddWithValue("$name", trimmed);
        cmd.Parameters.AddWithValue("$created", now.ToString("O"));

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        var color = reader.FieldCount > 4 && !reader.IsDBNull(4) && !string.IsNullOrWhiteSpace(reader.GetString(4))
            ? reader.GetString(4)
            : "#60A5FA";
        var sortOrder = reader.FieldCount > 5 && !reader.IsDBNull(5) ? reader.GetInt32(5) : 0;
        return new ItemGroup(
            reader.GetInt64(0),
            reader.GetString(1),
            DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture),
            reader.FieldCount > 3 && !reader.IsDBNull(3) && reader.GetInt32(3) != 0,
            color,
            sortOrder);
    }

    public async Task RenameGroupAsync(long groupId, string newName, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE item_groups SET name = $name WHERE id = $id;";
        cmd.Parameters.AddWithValue("$name", newName.Trim());
        cmd.Parameters.AddWithValue("$id", groupId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task DeleteGroupAsync(long groupId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await using (var clear = conn.CreateCommand())
        {
            clear.Transaction = (SqliteTransaction)tx;
            clear.CommandText = "UPDATE tracked_items SET group_id = NULL WHERE group_id = $id;";
            clear.Parameters.AddWithValue("$id", groupId);
            await clear.ExecuteNonQueryAsync(ct);
        }

        await using (var del = conn.CreateCommand())
        {
            del.Transaction = (SqliteTransaction)tx;
            del.CommandText = "DELETE FROM item_groups WHERE id = $id;";
            del.Parameters.AddWithValue("$id", groupId);
            await del.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<TrackedItemSource>> GetItemSourcesAsync(long itemId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, item_id, source_name, url, color_hex, currency, current_price_cents, last_checked_utc, created_utc
            FROM tracked_item_sources
            WHERE item_id = $item_id
            ORDER BY id ASC;
            """;
        cmd.Parameters.AddWithValue("$item_id", itemId);

        var list = new List<TrackedItemSource>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new TrackedItemSource(
                Id: reader.GetInt64(0),
                ItemId: reader.GetInt64(1),
                SourceName: reader.GetString(2),
                Url: reader.GetString(3),
                ColorHex: reader.GetString(4),
                Currency: reader.GetString(5),
                CurrentPriceCents: reader.IsDBNull(6) ? null : reader.GetInt32(6),
                LastCheckedUtc: reader.IsDBNull(7) ? null : DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
                CreatedUtc: DateTimeOffset.Parse(reader.GetString(8), CultureInfo.InvariantCulture)));
        }

        return list;
    }

    public async Task<TrackedItemSource> AddOrUpdateItemSourceAsync(
        long itemId,
        string sourceName,
        string url,
        string colorHex,
        string currency,
        int? currentPriceCents,
        DateTimeOffset checkedUtc,
        CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO tracked_item_sources (item_id, source_name, url, color_hex, currency, current_price_cents, last_checked_utc, created_utc)
            VALUES ($item_id, $source_name, $url, $color_hex, $currency, $price, $checked, $created)
            ON CONFLICT(item_id, url) DO UPDATE SET
                source_name = excluded.source_name,
                currency = excluded.currency,
                current_price_cents = COALESCE(excluded.current_price_cents, tracked_item_sources.current_price_cents),
                last_checked_utc = excluded.last_checked_utc;
            SELECT id, item_id, source_name, url, color_hex, currency, current_price_cents, last_checked_utc, created_utc
            FROM tracked_item_sources
            WHERE item_id = $item_id AND url = $url;
            """;
        cmd.Parameters.AddWithValue("$item_id", itemId);
        cmd.Parameters.AddWithValue("$source_name", sourceName.Trim());
        cmd.Parameters.AddWithValue("$url", url.Trim());
        cmd.Parameters.AddWithValue("$color_hex", colorHex);
        cmd.Parameters.AddWithValue("$currency", string.IsNullOrWhiteSpace(currency) ? "EUR" : currency.Trim().ToUpperInvariant());
        cmd.Parameters.AddWithValue("$price", (object?)currentPriceCents ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$checked", checkedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$created", checkedUtc.ToString("O"));

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new TrackedItemSource(
            Id: reader.GetInt64(0),
            ItemId: reader.GetInt64(1),
            SourceName: reader.GetString(2),
            Url: reader.GetString(3),
            ColorHex: reader.GetString(4),
            Currency: reader.GetString(5),
            CurrentPriceCents: reader.IsDBNull(6) ? null : reader.GetInt32(6),
            LastCheckedUtc: reader.IsDBNull(7) ? null : DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
            CreatedUtc: DateTimeOffset.Parse(reader.GetString(8), CultureInfo.InvariantCulture));
    }

    public async Task DeleteItemSourceAsync(long sourceId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM tracked_item_sources WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", sourceId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task UpsertSourceDailyPriceAsync(
        long sourceId,
        DateOnly recordedDate,
        int priceCents,
        DateTimeOffset recordedUtc,
        CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO source_price_history (source_id, recorded_date, price_cents, recorded_utc)
            VALUES ($source_id, $date, $price, $utc)
            ON CONFLICT(source_id, recorded_date) DO UPDATE SET
                price_cents = excluded.price_cents,
                recorded_utc = excluded.recorded_utc;
            """;
        cmd.Parameters.AddWithValue("$source_id", sourceId);
        cmd.Parameters.AddWithValue("$date", recordedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$price", priceCents);
        cmd.Parameters.AddWithValue("$utc", recordedUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<SourcePricePoint>> GetSourcePriceHistoryAsync(long sourceId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, source_id, recorded_date, price_cents, recorded_utc
            FROM source_price_history
            WHERE source_id = $source_id
            ORDER BY recorded_date ASC;
            """;
        cmd.Parameters.AddWithValue("$source_id", sourceId);

        var list = new List<SourcePricePoint>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new SourcePricePoint(
                Id: reader.GetInt64(0),
                SourceId: reader.GetInt64(1),
                RecordedDate: DateOnly.ParseExact(reader.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                PriceCents: reader.GetInt32(3),
                RecordedUtc: DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture)));
        }

        return list;
    }

    private static TrackedItem ReadTrackedItem(SqliteDataReader reader)
    {
        var isFav = false;
        long? groupId = null;
        int? targetPriceCents = null;
        var priority = 0;
        string? notes = null;
        string? ean = null;
        var isMuted = false;
        var isInStock = true;
        var sortOrder = 0;

        for (var i = 15; i < reader.FieldCount; i++)
        {
            var col = reader.GetName(i);
            if (string.Equals(col, "is_favorite", StringComparison.OrdinalIgnoreCase) && !reader.IsDBNull(i))
            {
                isFav = reader.GetInt32(i) != 0;
            }
            else if (string.Equals(col, "group_id", StringComparison.OrdinalIgnoreCase) && !reader.IsDBNull(i))
            {
                groupId = reader.GetInt64(i);
            }
            else if (string.Equals(col, "target_price_cents", StringComparison.OrdinalIgnoreCase) && !reader.IsDBNull(i))
            {
                targetPriceCents = reader.GetInt32(i);
            }
            else if (string.Equals(col, "priority", StringComparison.OrdinalIgnoreCase) && !reader.IsDBNull(i))
            {
                priority = Math.Clamp(reader.GetInt32(i), 0, 5);
            }
            else if (string.Equals(col, "notes", StringComparison.OrdinalIgnoreCase) && !reader.IsDBNull(i))
            {
                notes = reader.GetString(i);
            }
            else if (string.Equals(col, "ean", StringComparison.OrdinalIgnoreCase) && !reader.IsDBNull(i))
            {
                ean = reader.GetString(i);
            }
            else if (string.Equals(col, "is_muted", StringComparison.OrdinalIgnoreCase) && !reader.IsDBNull(i))
            {
                isMuted = reader.GetInt32(i) != 0;
            }
            else if (string.Equals(col, "is_in_stock", StringComparison.OrdinalIgnoreCase) && !reader.IsDBNull(i))
            {
                isInStock = reader.GetInt32(i) != 0;
            }
            else if (string.Equals(col, "sort_order", StringComparison.OrdinalIgnoreCase) && !reader.IsDBNull(i))
            {
                sortOrder = reader.GetInt32(i);
            }
        }

        return new TrackedItem(
            Id: reader.GetInt64(0),
            ShopId: reader.GetString(1),
            ExternalId: reader.GetString(2),
            Url: reader.GetString(3),
            Title: reader.GetString(4),
            ImageUrl: reader.IsDBNull(5) ? null : reader.GetString(5),
            Currency: reader.GetString(6),
            CurrentPriceCents: reader.IsDBNull(7) ? null : reader.GetInt32(7),
            OriginalPriceCents: reader.IsDBNull(8) ? null : reader.GetInt32(8),
            DiscountPercent: reader.IsDBNull(9) ? null : reader.GetInt32(9),
            LowestPriceCents: reader.IsDBNull(10) ? null : reader.GetInt32(10),
            LastNotifiedPriceCents: reader.IsDBNull(11) ? null : reader.GetInt32(11),
            LastCheckedUtc: reader.IsDBNull(12) ? null : DateTimeOffset.Parse(reader.GetString(12), CultureInfo.InvariantCulture),
            LastError: reader.IsDBNull(13) ? null : reader.GetString(13),
            CreatedUtc: DateTimeOffset.Parse(reader.GetString(14), CultureInfo.InvariantCulture),
            Category: reader.FieldCount > 15 && !reader.IsDBNull(15) && Enum.TryParse<ProductCategory>(reader.GetString(15), true, out var cat)
                ? cat
                : ProductCategory.All,
            IsFavorite: isFav,
            GroupId: groupId,
            TargetPriceCents: targetPriceCents,
            Priority: priority,
            Notes: notes,
            Ean: ean,
            IsMuted: isMuted,
            IsInStock: isInStock,
            SortOrder: sortOrder);
    }
}
