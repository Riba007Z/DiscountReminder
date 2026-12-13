using DiscountReminder.Core.Models;
using DiscountReminder.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DiscountReminder.Core.Tests.Storage;

public sealed class DiscountRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _connectionString;
    private readonly DiscountRepository _repo;

    public DiscountRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"discount_reminder_test_{Guid.NewGuid():N}.db");
        _connectionString = $"Data Source={_dbPath}";
        DatabaseInitializer.Initialize(_connectionString);
        _repo = new DiscountRepository(_connectionString);
    }

    [Fact]
    public async Task Initialize_CreatesAllFourTablesAndDefaultSettings()
    {
        var settings = await _repo.GetSettingsAsync();

        Assert.Equal(24, settings.CheckIntervalHours);
        Assert.Equal(AppThemePreference.System, settings.Theme);
        Assert.False(settings.HistoricalLowOnly);
    }

    [Fact]
    public async Task InsertAndFetchItem_PreventsDuplicateShopExternalId()
    {
        var now = DateTimeOffset.UtcNow;
        var item = new TrackedItem(
            0, "amazon.de", "B09XS7JWHH", "https://www.amazon.de/dp/B09XS7JWHH",
            "Sony WH-1000XM5", "https://img/sony.jpg", "EUR",
            27900, 34900, 20, 27900, null, now, null, now);

        var id = await _repo.InsertItemAsync(item);
        var loaded = await _repo.GetItemByExternalIdAsync("amazon.de", "B09XS7JWHH");

        Assert.True(id > 0);
        Assert.NotNull(loaded);
        Assert.Equal("Sony WH-1000XM5", loaded!.Title);
        Assert.Equal(27900, loaded.CurrentPriceCents);

        await Assert.ThrowsAsync<SqliteException>(() => _repo.InsertItemAsync(item));
    }

    [Fact]
    public async Task UpsertDailyPrice_SameDayUpdatesExistingPoint_DifferentDaysAppend()
    {
        var now = DateTimeOffset.UtcNow;
        var itemId = await _repo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "B000000001", "https://www.amazon.de/dp/B000000001",
            "Keyboard", null, "EUR", 10000, null, null, 10000, null, now, null, now));

        var day1 = new DateOnly(2026, 12, 12);
        var day2 = new DateOnly(2026, 12, 13);

        await _repo.UpsertDailyPriceAsync(itemId, day1, 10000, null, now);
        await _repo.UpsertDailyPriceAsync(itemId, day1, 9500, 10000, now.AddHours(2));
        await _repo.UpsertDailyPriceAsync(itemId, day2, 8999, 10000, now.AddDays(1));

        var history = await _repo.GetPriceHistoryAsync(itemId);

        Assert.Equal(2, history.Count);
        Assert.Equal(day1, history[0].RecordedDate);
        Assert.Equal(9500, history[0].PriceCents);
        Assert.Equal(day2, history[1].RecordedDate);
        Assert.Equal(8999, history[1].PriceCents);
    }

    [Fact]
    public async Task DeleteItem_CascadesPriceHistoryAndNotifications()
    {
        var now = DateTimeOffset.UtcNow;
        var itemId = await _repo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "B000000002", "https://www.amazon.de/dp/B000000002",
            "Mouse", null, "EUR", 5000, null, null, 5000, null, now, null, now));

        await _repo.UpsertDailyPriceAsync(itemId, new DateOnly(2026, 12, 13), 5000, null, now);
        await _repo.InsertNotificationAsync(itemId, NotificationKind.HistoricalLow, 6000, 5000, 17, now);

        await _repo.DeleteItemAsync(itemId);

        Assert.Null(await _repo.GetItemByIdAsync(itemId));
        Assert.Empty(await _repo.GetPriceHistoryAsync(itemId));
        Assert.Equal(0, await _repo.GetUnreadNotificationCountAsync());
    }

    [Fact]
    public async Task Notifications_InsertCountMarkReadAndMarkAllRead()
    {
        var now = DateTimeOffset.UtcNow;
        var itemId = await _repo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "B000000003", "https://www.amazon.de/dp/B000000003",
            "Monitor", null, "EUR", 30000, null, null, 30000, null, now, null, now));

        var n1 = await _repo.InsertNotificationAsync(itemId, NotificationKind.PriceDrop, 35000, 32000, 9, now);
        var n2 = await _repo.InsertNotificationAsync(itemId, NotificationKind.HistoricalLow, 32000, 30000, 14, now.AddMinutes(5));

        Assert.Equal(2, await _repo.GetUnreadNotificationCountAsync());

        var list = await _repo.GetNotificationsAsync();
        Assert.Equal(2, list.Count);
        Assert.Equal(n2, list[0].Id);
        Assert.Equal(NotificationKind.HistoricalLow, list[0].Kind);
        Assert.Equal("Monitor", list[0].ItemTitle);

        await _repo.MarkNotificationReadAsync(n1);
        Assert.Equal(1, await _repo.GetUnreadNotificationCountAsync());

        await _repo.MarkAllNotificationsReadAsync();
        Assert.Equal(0, await _repo.GetUnreadNotificationCountAsync());
    }

    [Fact]
    public async Task Settings_ReturnsDefaultsAndPersistsUpdates()
    {
        var updated = new AppSettings(12, AppThemePreference.Dark, true);
        await _repo.SaveSettingsAsync(updated);

        var loaded = await _repo.GetSettingsAsync();

        Assert.Equal(12, loaded.CheckIntervalHours);
        Assert.Equal(AppThemePreference.Dark, loaded.Theme);
        Assert.True(loaded.HistoricalLowOnly);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
            File.Delete(_dbPath);
    }
}
