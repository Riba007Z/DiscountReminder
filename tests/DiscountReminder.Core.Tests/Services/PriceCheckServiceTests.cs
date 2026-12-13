using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using DiscountReminder.Core.Services;
using DiscountReminder.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DiscountReminder.Core.Tests.Services;

public sealed class PriceCheckServiceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly DiscountRepository _repo;
    private readonly FakeShopProvider _shop = new();
    private readonly FakeToastNotifier _toast = new();
    private readonly MutableTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero));
    private readonly PriceCheckService _service;

    public PriceCheckServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"discount_reminder_svc_{Guid.NewGuid():N}.db");
        var cs = $"Data Source={_dbPath}";
        DatabaseInitializer.Initialize(cs);
        _repo = new DiscountRepository(cs);
        _service = new PriceCheckService(_repo, new ShopRegistry([_shop]), _toast, _clock);
    }

    [Fact]
    public async Task AddItem_NormalizesUrlStoresItemAndFirstDailyPoint_NoNotificationFired()
    {
        _shop.NextResult = ProductFetchResult.Success("Sony WH-1000XM5", "https://img/sony.jpg", 34900);

        var res = await _service.AddItemAsync("amazon.de", "https://www.amazon.de/Sony-Headphones/dp/B09XS7JWHH/ref=sr_1_1");

        Assert.True(res.IsSuccess);
        Assert.False(res.IsDuplicate);
        Assert.NotNull(res.Item);
        Assert.Equal("https://www.amazon.de/dp/B09XS7JWHH", res.Item!.Url);
        Assert.Equal(34900, res.Item.LowestPriceCents);

        var history = await _repo.GetPriceHistoryAsync(res.Item.Id);
        Assert.Single(history);
        Assert.Equal(34900, history[0].PriceCents);
        Assert.Empty(_toast.Sent);
        Assert.Equal(0, await _repo.GetUnreadNotificationCountAsync());
    }

    [Fact]
    public async Task AddItem_DuplicateAsinDifferentUrlFormat_ReturnsIsDuplicateWithoutError()
    {
        _shop.NextResult = ProductFetchResult.Success("Sony WH-1000XM5", null, 34900);
        var first = await _service.AddItemAsync("amazon.de", "https://www.amazon.de/dp/B09XS7JWHH");

        var second = await _service.AddItemAsync("amazon.de", "https://amazon.de/gp/product/B09XS7JWHH?th=1");

        Assert.True(first.IsSuccess);
        Assert.False(second.IsSuccess);
        Assert.True(second.IsDuplicate);
        Assert.Equal(first.Item!.Id, second.Item!.Id);
    }

    [Fact]
    public async Task CheckItem_NewHistoricalLow_UpdatesLowestPriceAndFiresHistoricalLowAlert()
    {
        _shop.NextResult = ProductFetchResult.Success("Sony WH-1000XM5", null, 34900);
        var added = await _service.AddItemAsync("amazon.de", "https://www.amazon.de/dp/B09XS7JWHH");

        _clock.Advance(TimeSpan.FromDays(1));
        _shop.NextResult = ProductFetchResult.Success("Sony WH-1000XM5", null, 27900, 34900, 20);

        var ok = await _service.CheckItemAsync(added.Item!.Id);

        Assert.True(ok);
        var updated = await _repo.GetItemByIdAsync(added.Item.Id);
        Assert.Equal(27900, updated!.CurrentPriceCents);
        Assert.Equal(27900, updated.LowestPriceCents);
        Assert.Single(_toast.Sent);
        Assert.Equal(NotificationKind.HistoricalLow, _toast.Sent[0].Kind);
        Assert.Equal(1, await _repo.GetUnreadNotificationCountAsync());
    }

    [Fact]
    public async Task CheckItem_PriceDropNotHistoricalLow_FiresPriceDropAlert()
    {
        _shop.NextResult = ProductFetchResult.Success("Sony", null, 25000);
        var added = await _service.AddItemAsync("amazon.de", "https://www.amazon.de/dp/B09XS7JWHH");

        _clock.Advance(TimeSpan.FromDays(1));
        _shop.NextResult = ProductFetchResult.Success("Sony", null, 30000);
        await _service.CheckItemAsync(added.Item!.Id);
        Assert.Empty(_toast.Sent);

        _clock.Advance(TimeSpan.FromDays(1));
        _shop.NextResult = ProductFetchResult.Success("Sony", null, 27000, 30000, 10);
        await _service.CheckItemAsync(added.Item.Id);

        Assert.Single(_toast.Sent);
        Assert.Equal(NotificationKind.PriceDrop, _toast.Sent[0].Kind);
        Assert.Equal(30000, _toast.Sent[0].OldPriceCents);
        Assert.Equal(27000, _toast.Sent[0].NewPriceCents);
    }

    [Fact]
    public async Task CheckItem_SameSalePriceAgain_SuppressesDuplicateAlert_ThenResetsAfterPriceRises()
    {
        _shop.NextResult = ProductFetchResult.Success("Sony", null, 34900);
        var added = await _service.AddItemAsync("amazon.de", "https://www.amazon.de/dp/B09XS7JWHH");

        _clock.Advance(TimeSpan.FromDays(1));
        _shop.NextResult = ProductFetchResult.Success("Sony", null, 29900);
        await _service.CheckItemAsync(added.Item!.Id);
        Assert.Single(_toast.Sent);

        // Same sale price next day -> suppressed
        _clock.Advance(TimeSpan.FromDays(1));
        _shop.NextResult = ProductFetchResult.Success("Sony", null, 29900);
        await _service.CheckItemAsync(added.Item.Id);
        Assert.Single(_toast.Sent);

        // Price rises -> clears suppression
        _clock.Advance(TimeSpan.FromDays(1));
        _shop.NextResult = ProductFetchResult.Success("Sony", null, 32900);
        await _service.CheckItemAsync(added.Item.Id);
        Assert.Single(_toast.Sent);

        // Drops back to 29900 -> notifies again (PriceDrop since lowest is already 29900)
        _clock.Advance(TimeSpan.FromDays(1));
        _shop.NextResult = ProductFetchResult.Success("Sony", null, 29900);
        await _service.CheckItemAsync(added.Item.Id);
        Assert.Equal(2, _toast.Sent.Count);
        Assert.Equal(NotificationKind.PriceDrop, _toast.Sent[1].Kind);
    }

    [Fact]
    public async Task CheckItem_HistoricalLowOnlySetting_SuppressesRegularDropButAlertsOnNewLow()
    {
        await _repo.SaveSettingsAsync(new AppSettings(24, AppThemePreference.System, HistoricalLowOnly: true));

        _shop.NextResult = ProductFetchResult.Success("Sony", null, 25000);
        var added = await _service.AddItemAsync("amazon.de", "https://www.amazon.de/dp/B09XS7JWHH");

        _clock.Advance(TimeSpan.FromDays(1));
        _shop.NextResult = ProductFetchResult.Success("Sony", null, 30000);
        await _service.CheckItemAsync(added.Item!.Id);

        // Regular drop (300 -> 270, above historical low 250) -> suppressed
        _clock.Advance(TimeSpan.FromDays(1));
        _shop.NextResult = ProductFetchResult.Success("Sony", null, 27000);
        await _service.CheckItemAsync(added.Item.Id);
        Assert.Empty(_toast.Sent);

        // New historical low (240 < 250) -> alerts!
        _clock.Advance(TimeSpan.FromDays(1));
        _shop.NextResult = ProductFetchResult.Success("Sony", null, 24000);
        await _service.CheckItemAsync(added.Item.Id);
        Assert.Single(_toast.Sent);
        Assert.Equal(NotificationKind.HistoricalLow, _toast.Sent[0].Kind);
    }

    [Fact]
    public async Task CheckItem_ScrapeBlockedOrFails_PreservesPreviousPriceAndRecordsLastError()
    {
        _shop.NextResult = ProductFetchResult.Success("Sony", "https://img/sony.jpg", 34900);
        var added = await _service.AddItemAsync("amazon.de", "https://www.amazon.de/dp/B09XS7JWHH");

        _clock.Advance(TimeSpan.FromDays(1));
        _shop.NextResult = ProductFetchResult.Failure(FetchErrorKind.RateLimitedOrBlocked, "Amazon.de returned a bot-check page.");

        var ok = await _service.CheckItemAsync(added.Item!.Id);

        Assert.False(ok);
        var updated = await _repo.GetItemByIdAsync(added.Item.Id);
        Assert.Equal(34900, updated!.CurrentPriceCents);
        Assert.Equal(34900, updated.LowestPriceCents);
        Assert.Contains("bot-check", updated.LastError);
        Assert.Single(await _repo.GetPriceHistoryAsync(added.Item.Id));
        Assert.Empty(_toast.Sent);
    }

    [Fact]
    public async Task CheckDueItems_OnlyChecksItemsOlderThanConfiguredInterval()
    {
        _shop.NextResult = ProductFetchResult.Success("Item Old", null, 10000);
        var oldItem = await _service.AddItemAsync("amazon.de", "https://www.amazon.de/dp/B000000001");

        // Advance 25 hours, then add a fresh item
        _clock.Advance(TimeSpan.FromHours(25));
        _shop.NextResult = ProductFetchResult.Success("Item Fresh", null, 20000);
        var freshItem = await _service.AddItemAsync("amazon.de", "https://www.amazon.de/dp/B000000002");

        _shop.FetchedUrls.Clear();
        _shop.NextResult = ProductFetchResult.Success("Item Old", null, 9500);

        await _service.CheckDueItemsAsync(forceAll: false, delayBetweenItems: TimeSpan.Zero);

        Assert.Single(_shop.FetchedUrls);
        Assert.Contains("B000000001", _shop.FetchedUrls[0]);
        Assert.NotNull(await _repo.GetItemByIdAsync(freshItem.Item!.Id));
        Assert.Equal(9500, (await _repo.GetItemByIdAsync(oldItem.Item!.Id))!.CurrentPriceCents);
    }

    [Fact]
    public async Task CheckItem_ConcurrentChecksOnSameDrop_OnlyNotifiesOnce()
    {
        _shop.NextResult = ProductFetchResult.Success("Sony", null, 34900);
        var added = await _service.AddItemAsync("amazon.de", "https://www.amazon.de/dp/B09XS7JWHH");

        _clock.Advance(TimeSpan.FromDays(1));
        _shop.SimulatedDelay = TimeSpan.FromMilliseconds(80);
        _shop.NextResult = ProductFetchResult.Success("Sony", null, 27900, 34900, 20);

        await Task.WhenAll(
            _service.CheckItemAsync(added.Item!.Id),
            _service.CheckItemAsync(added.Item.Id));

        Assert.Single(_toast.Sent);
        Assert.Equal(1, await _repo.GetUnreadNotificationCountAsync());
    }

    [Fact]
    public async Task CheckDueItems_UnexpectedProviderException_RecordsErrorAndContinuesRemainingItems()
    {
        _shop.NextResult = ProductFetchResult.Success("Item 1", null, 10000);
        var item1 = await _service.AddItemAsync("amazon.de", "https://www.amazon.de/dp/B000000001");
        _shop.NextResult = ProductFetchResult.Success("Item 2", null, 20000);
        var item2 = await _service.AddItemAsync("amazon.de", "https://www.amazon.de/dp/B000000002");

        _clock.Advance(TimeSpan.FromDays(2));
        _shop.ThrowOnUrlSubstring = "B000000002";
        _shop.NextResult = ProductFetchResult.Success("Item 1", null, 9000);

        await _service.CheckDueItemsAsync(forceAll: true, delayBetweenItems: TimeSpan.Zero);

        var updated1 = await _repo.GetItemByIdAsync(item1.Item!.Id);
        var updated2 = await _repo.GetItemByIdAsync(item2.Item!.Id);
        Assert.Equal(9000, updated1!.CurrentPriceCents);
        Assert.NotNull(updated2!.LastError);
        Assert.Equal(20000, updated2.CurrentPriceCents);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
            File.Delete(_dbPath);
    }

    private sealed class FakeShopProvider : IShopProvider
    {
        public string ShopId => "amazon.de";
        public string DisplayName => "Amazon.de";
        public ProductFetchResult NextResult { get; set; } = ProductFetchResult.Failure(FetchErrorKind.NetworkOrParseError, "unset");
        public List<string> FetchedUrls { get; } = [];
        public TimeSpan SimulatedDelay { get; set; } = TimeSpan.Zero;
        public string? ThrowOnUrlSubstring { get; set; }

        public bool CanHandleUrl(Uri uri) => uri.Host.Contains("amazon.de", StringComparison.OrdinalIgnoreCase);

        public string? TryExtractExternalId(Uri uri)
        {
            var inner = new AmazonDeShopProvider(new HttpClient());
            return inner.TryExtractExternalId(uri);
        }

        public string BuildCanonicalUrl(string externalId) => $"https://www.amazon.de/dp/{externalId}";

        public async Task<ProductFetchResult> FetchProductAsync(string url, CancellationToken ct = default)
        {
            FetchedUrls.Add(url);
            if (SimulatedDelay > TimeSpan.Zero)
            {
                await Task.Delay(SimulatedDelay, ct);
            }

            if (!string.IsNullOrEmpty(ThrowOnUrlSubstring) && url.Contains(ThrowOnUrlSubstring, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("Simulated stream reset");
            }

            return NextResult;
        }
    }

    private sealed class FakeToastNotifier : IToastNotifier
    {
        public List<(TrackedItem Item, NotificationKind Kind, int OldPriceCents, int NewPriceCents, int? DiscountPercent)> Sent { get; } = [];

        public void ShowPriceAlert(TrackedItem item, NotificationKind kind, int oldPriceCents, int newPriceCents, int? discountPercent)
        {
            Sent.Add((item, kind, oldPriceCents, newPriceCents, discountPercent));
        }
    }

    private sealed class MutableTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }
}
