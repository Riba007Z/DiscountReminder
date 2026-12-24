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

    [Fact]
    public async Task FavoritesAndGroups_PersistAndDeleteGroupKeepsItems()
    {
        var now = DateTimeOffset.UtcNow;
        var itemId = await _repo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "B09FAVGRP1", "https://www.amazon.de/dp/B09FAVGRP1",
            "Ski Boots", null, "EUR", 25000, null, null, 25000, null, now, null, now));

        var group = await _repo.CreateGroupAsync("Winter Gear");
        await _repo.SetItemFavoriteAsync(itemId, true);
        await _repo.SetItemGroupAsync(itemId, group.Id);

        var loaded = await _repo.GetItemByIdAsync(itemId);
        Assert.NotNull(loaded);
        Assert.True(loaded.IsFavorite);
        Assert.Equal(group.Id, loaded.GroupId);

        await _repo.DeleteGroupAsync(group.Id);
        var afterDelete = await _repo.GetItemByIdAsync(itemId);
        Assert.NotNull(afterDelete);
        Assert.Null(afterDelete.GroupId);
        Assert.True(afterDelete.IsFavorite);
    }

    [Fact]
    public async Task GroupMemberships_AllowSingleItemInMultipleGroupsAndFavorites()
    {
        var now = DateTimeOffset.UtcNow;
        var itemId = await _repo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "B09MULTIG1", "https://www.amazon.de/dp/B09MULTIG1",
            "Gaming Mouse", null, "EUR", 7900, null, null, 7900, null, now, null, now));

        var g1 = await _repo.CreateGroupAsync("Desk Setup");
        var g2 = await _repo.CreateGroupAsync("Gift Ideas");

        await _repo.SetItemGroupMembershipAsync(itemId, g1.Id, true);
        await _repo.SetItemGroupMembershipAsync(itemId, g2.Id, true);
        await _repo.SetItemFavoriteAsync(itemId, true);

        var map = await _repo.GetAllGroupMembershipsAsync();
        Assert.True(map.TryGetValue(itemId, out var groups));
        Assert.Contains(g1.Id, groups);
        Assert.Contains(g2.Id, groups);

        await _repo.DeleteGroupAsync(g1.Id);
        var mapAfter = await _repo.GetAllGroupMembershipsAsync();
        Assert.DoesNotContain(g1.Id, mapAfter[itemId]);
        Assert.Contains(g2.Id, mapAfter[itemId]);
    }

    [Fact]
    public async Task ItemSources_PersistColorAndDailyHistory()
    {
        var now = DateTimeOffset.UtcNow;
        var itemId = await _repo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "B09SRC0001", "https://www.amazon.de/dp/B09SRC0001",
            "Headphones", null, "EUR", 9900, null, null, 9900, null, now, null, now));

        var src = await _repo.AddOrUpdateItemSourceAsync(
            itemId, "Thomann.de", "https://www.thomann.de/intl/test.htm", "#3B82F6", "EUR", 8900, now);

        await _repo.UpsertSourceDailyPriceAsync(src.Id, new DateOnly(2026, 12, 16), 9200, now.AddDays(-1));
        await _repo.UpsertSourceDailyPriceAsync(src.Id, new DateOnly(2026, 12, 17), 8900, now);

        var sources = await _repo.GetItemSourcesAsync(itemId);
        Assert.Single(sources);
        Assert.Equal("#3B82F6", sources[0].ColorHex);
        Assert.Equal(8900, sources[0].CurrentPriceCents);

        var history = await _repo.GetSourcePriceHistoryAsync(src.Id);
        Assert.Equal(2, history.Count);
        Assert.Equal(9200, history[0].PriceCents);
        Assert.Equal(8900, history[1].PriceCents);

        await _repo.DeleteItemSourceAsync(src.Id);
        Assert.Empty(await _repo.GetItemSourcesAsync(itemId));
    }

    [Fact]
    public async Task SaveSettings_And_GetSettings_PersistsSearchVerifiedStoresOnly()
    {
        var defaults = await _repo.GetSettingsAsync();
        Assert.False(defaults.SearchVerifiedStoresOnly);

        var updated = defaults with { SearchVerifiedStoresOnly = true };
        await _repo.SaveSettingsAsync(updated);

        var reloaded = await _repo.GetSettingsAsync();
        Assert.True(reloaded.SearchVerifiedStoresOnly);

        await _repo.SaveSettingsAsync(reloaded with { SearchVerifiedStoresOnly = false });
        var reverted = await _repo.GetSettingsAsync();
        Assert.False(reverted.SearchVerifiedStoresOnly);
    }

    [Fact]
    public async Task SaveOrder_PersistsCustomItemAndGroupOrdering()
    {
        var now = DateTimeOffset.UtcNow;
        var a = await _repo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "B09ORD0001", "https://www.amazon.de/dp/B09ORD0001",
            "Item A", null, "EUR", 1000, null, null, 1000, null, now, null, now));
        var b = await _repo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "B09ORD0002", "https://www.amazon.de/dp/B09ORD0002",
            "Item B", null, "EUR", 2000, null, null, 2000, null, now, null, now));
        var c = await _repo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "B09ORD0003", "https://www.amazon.de/dp/B09ORD0003",
            "Item C", null, "EUR", 3000, null, null, 3000, null, now, null, now));

        await _repo.SaveItemsOrderAsync([c, a, b]);
        var items = (await _repo.GetAllItemsAsync()).OrderBy(i => i.SortOrder).Select(i => i.Id).ToList();
        Assert.Equal([c, a, b], items);

        var gAlpha = await _repo.CreateGroupAsync("Alpha");
        var gBeta = await _repo.CreateGroupAsync("Beta");
        var gGamma = await _repo.CreateGroupAsync("Gamma");

        await _repo.SaveGroupsOrderAsync([gGamma.Id, gAlpha.Id, gBeta.Id]);
        var groups = (await _repo.GetAllGroupsAsync()).Select(g => g.Id).ToList();
        Assert.Equal([gGamma.Id, gAlpha.Id, gBeta.Id], groups);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
            File.Delete(_dbPath);
    }
}
