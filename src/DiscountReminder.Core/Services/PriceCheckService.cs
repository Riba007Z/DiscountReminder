using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using DiscountReminder.Core.Storage;

namespace DiscountReminder.Core.Services;

public sealed record AddItemResult(
    bool IsSuccess,
    bool IsDuplicate,
    TrackedItem? Item,
    string? ErrorMessage);

public sealed record RefreshProgress(int Completed, int Total, string CurrentTitle);

public sealed class PriceCheckService
{
    private readonly DiscountRepository _repo;
    private readonly ShopRegistry _shops;
    private readonly IToastNotifier _toastNotifier;
    private readonly TimeProvider _timeProvider;
    private readonly IBrowserFallbackFetcher? _browserFallback;
    private readonly SemaphoreSlim _checkGate = new(1, 1);

    public PriceCheckService(
        DiscountRepository repo,
        ShopRegistry shops,
        IToastNotifier toastNotifier,
        TimeProvider? timeProvider = null,
        IBrowserFallbackFetcher? browserFallback = null)
    {
        _repo = repo;
        _shops = shops;
        _toastNotifier = toastNotifier;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _browserFallback = browserFallback;
    }

    public event Action? StateChanged;

    public Task<AddItemResult> AddItemAsync(string rawUrl, ProductCategory category = ProductCategory.All, CancellationToken ct = default) =>
        AddItemInternalAsync(explicitShopId: null, rawUrl, category, ct);

    public Task<AddItemResult> AddItemAsync(string shopId, string rawUrl, CancellationToken ct = default) =>
        AddItemInternalAsync(explicitShopId: shopId, rawUrl, ProductCategory.All, ct);

    private async Task<AddItemResult> AddItemInternalAsync(string? explicitShopId, string rawUrl, ProductCategory category, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return new AddItemResult(false, false, null, "Please paste a product URL.");
        }

        var trimmed = rawUrl.Trim();
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "https://" + trimmed;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return new AddItemResult(false, false, null, "That does not look like a valid URL.");
        }

        var provider = string.IsNullOrWhiteSpace(explicitShopId)
            ? _shops.ResolveForUrl(uri)
            : _shops.GetById(explicitShopId);

        if (provider is null)
        {
            return new AddItemResult(false, false, null, "No shop handler is configured for that URL.");
        }

        if (!provider.CanHandleUrl(uri))
        {
            return new AddItemResult(false, false, null, $"Please enter a valid {provider.DisplayName} product URL.");
        }

        var resolvedUri = await provider.ResolveFinalUriAsync(uri, ct);
        var externalId = provider.TryExtractExternalId(resolvedUri);
        if (string.IsNullOrWhiteSpace(externalId))
        {
            return new AddItemResult(false, false, null, $"Could not find a product ID in that {provider.DisplayName} URL.");
        }

        var storeId = provider.GetStoreIdForUrl(resolvedUri);
        var existing = await _repo.GetItemByExternalIdAsync(storeId, externalId, ct);
        if (existing is not null)
        {
            return new AddItemResult(false, true, existing, "This item is already in your wishlist.");
        }

        var canonicalUrl = provider.BuildCanonicalUrl(resolvedUri, externalId);
        var fetched = await provider.FetchProductAsync(canonicalUrl, ct);
        if (!fetched.IsSuccess || !fetched.CurrentPriceCents.HasValue || string.IsNullOrWhiteSpace(fetched.Title))
        {
            return new AddItemResult(false, false, null, fetched.ErrorMessage ?? "Could not fetch product details.");
        }

        // Smart duplicate check across different stores via EAN/GTIN
        if (!string.IsNullOrWhiteSpace(fetched.Ean))
        {
            var eanMatch = await _repo.GetItemByEanAsync(fetched.Ean, ct);
            if (eanMatch is not null)
            {
                return new AddItemResult(false, true, eanMatch, $"Already tracking this product from {eanMatch.ShopId}. You can add this store to its price graph.");
            }
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var localDate = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

        var newItem = new TrackedItem(
            Id: 0,
            ShopId: storeId,
            ExternalId: externalId,
            Url: canonicalUrl,
            Title: fetched.Title,
            ImageUrl: fetched.ImageUrl,
            Currency: fetched.Currency,
            CurrentPriceCents: fetched.CurrentPriceCents,
            OriginalPriceCents: fetched.OriginalPriceCents,
            DiscountPercent: fetched.DiscountPercent,
            LowestPriceCents: fetched.CurrentPriceCents,
            LastNotifiedPriceCents: null,
            LastCheckedUtc: nowUtc,
            LastError: null,
            CreatedUtc: nowUtc,
            Category: category);

        var id = await _repo.InsertItemAsync(newItem, ct);
        if (!string.IsNullOrWhiteSpace(fetched.Ean))
        {
            await _repo.SetItemEanAsync(id, fetched.Ean, ct);
        }
        await _repo.UpsertDailyPriceAsync(id, localDate, fetched.CurrentPriceCents.Value, fetched.OriginalPriceCents, nowUtc, ct);

        var saved = newItem with { Id = id, Ean = fetched.Ean };
        StateChanged?.Invoke();
        return new AddItemResult(true, false, saved, null);
    }

    public async Task<AddItemResult> SaveCapturedItemAsync(
        string rawUrl,
        ProductFetchResult captured,
        ProductCategory category = ProductCategory.All,
        CancellationToken ct = default)
    {
        if (!captured.IsSuccess || !captured.CurrentPriceCents.HasValue || string.IsNullOrWhiteSpace(captured.Title))
        {
            return new AddItemResult(false, false, null, captured.ErrorMessage ?? "Captured product data is incomplete.");
        }

        var trimmed = rawUrl.Trim();
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "https://" + trimmed;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return new AddItemResult(false, false, null, "Invalid product URL.");
        }

        var provider = _shops.ResolveForUrl(uri);
        if (provider is null)
        {
            return new AddItemResult(false, false, null, "No shop handler is configured for that URL.");
        }

        var externalId = provider.TryExtractExternalId(uri) ?? $"{uri.Host.ToLowerInvariant()}{uri.AbsolutePath.TrimEnd('/')}";
        var storeId = provider.GetStoreIdForUrl(uri);
        var canonicalUrl = provider.BuildCanonicalUrl(uri, externalId);
        var nowUtc = _timeProvider.GetUtcNow();
        var localDate = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

        await _checkGate.WaitAsync(ct);
        try
        {
            var existing = await _repo.GetItemByExternalIdAsync(storeId, externalId, ct);
            if (existing is not null)
            {
                await ApplyFetchedResultToExistingItemAsync(existing, captured, nowUtc, localDate, ct);
                var refreshed = await _repo.GetItemByIdAsync(existing.Id, ct);
                StateChanged?.Invoke();
                return new AddItemResult(true, false, refreshed ?? existing, null);
            }

            var newItem = new TrackedItem(
                Id: 0,
                ShopId: storeId,
                ExternalId: externalId,
                Url: canonicalUrl,
                Title: captured.Title.Trim(),
                ImageUrl: captured.ImageUrl,
                Currency: captured.Currency,
                CurrentPriceCents: captured.CurrentPriceCents,
                OriginalPriceCents: captured.OriginalPriceCents,
                DiscountPercent: captured.DiscountPercent,
                LowestPriceCents: captured.CurrentPriceCents,
                LastNotifiedPriceCents: null,
                LastCheckedUtc: nowUtc,
                LastError: null,
                CreatedUtc: nowUtc,
                Category: category);

            var id = await _repo.InsertItemAsync(newItem, ct);
            await _repo.UpsertDailyPriceAsync(id, localDate, captured.CurrentPriceCents.Value, captured.OriginalPriceCents, nowUtc, ct);

            var saved = newItem with { Id = id };
            StateChanged?.Invoke();
            return new AddItemResult(true, false, saved, null);
        }
        finally
        {
            _checkGate.Release();
        }
    }

    private async Task ApplyFetchedResultToExistingItemAsync(
        TrackedItem item,
        ProductFetchResult fetched,
        DateTimeOffset nowUtc,
        DateOnly localDate,
        CancellationToken ct)
    {
        var newPrice = fetched.CurrentPriceCents!.Value;
        var previousPrice = item.CurrentPriceCents;
        var previousLowest = item.LowestPriceCents;
        var lastNotifiedPrice = item.LastNotifiedPriceCents;
        var settings = await _repo.GetSettingsAsync(ct);

        NotificationKind? alertKind = null;
        int alertOldPrice = 0;

        if (item.TargetPriceCents.HasValue
            && item.TargetPriceCents.Value > 0
            && newPrice <= item.TargetPriceCents.Value
            && newPrice != lastNotifiedPrice)
        {
            alertKind = NotificationKind.TargetPriceReached;
            alertOldPrice = item.TargetPriceCents.Value;
            lastNotifiedPrice = newPrice;
        }
        else if (previousLowest.HasValue && newPrice < previousLowest.Value)
        {
            alertKind = NotificationKind.HistoricalLow;
            alertOldPrice = previousLowest.Value;
            lastNotifiedPrice = newPrice;
        }
        else if (!settings.HistoricalLowOnly
                 && previousPrice.HasValue
                 && newPrice < previousPrice.Value
                 && newPrice != lastNotifiedPrice
                 && MeetsMinDropThreshold(previousPrice.Value, newPrice, settings.MinDropPercent))
        {
            alertKind = NotificationKind.PriceDrop;
            alertOldPrice = previousPrice.Value;
            lastNotifiedPrice = newPrice;
        }
        else if (lastNotifiedPrice.HasValue && newPrice > lastNotifiedPrice.Value)
        {
            lastNotifiedPrice = null;
        }

        var updatedLowest = previousLowest.HasValue
            ? Math.Min(previousLowest.Value, newPrice)
            : newPrice;

        var title = string.IsNullOrWhiteSpace(fetched.Title) ? item.Title : fetched.Title;
        var imageUrl = string.IsNullOrWhiteSpace(fetched.ImageUrl) ? item.ImageUrl : fetched.ImageUrl;

        await _repo.UpdateItemPriceStateAsync(
            itemId: item.Id,
            title: title,
            imageUrl: imageUrl,
            currentPriceCents: newPrice,
            originalPriceCents: fetched.OriginalPriceCents,
            discountPercent: fetched.DiscountPercent,
            lowestPriceCents: updatedLowest,
            lastNotifiedPriceCents: lastNotifiedPrice,
            checkedUtc: nowUtc,
            lastError: null,
            ct: ct);

        await _repo.UpsertDailyPriceAsync(item.Id, localDate, newPrice, fetched.OriginalPriceCents, nowUtc, ct);

        if (alertKind.HasValue && !item.IsMuted)
        {
            await _repo.InsertNotificationAsync(
                item.Id,
                alertKind.Value,
                alertOldPrice,
                newPrice,
                fetched.DiscountPercent,
                nowUtc,
                ct);

            var updatedItem = item with
            {
                Title = title,
                ImageUrl = imageUrl,
                CurrentPriceCents = newPrice,
                OriginalPriceCents = fetched.OriginalPriceCents,
                DiscountPercent = fetched.DiscountPercent,
                LowestPriceCents = updatedLowest,
                LastNotifiedPriceCents = lastNotifiedPrice,
                LastCheckedUtc = nowUtc,
                LastError = null
            };

            _toastNotifier.ShowPriceAlert(updatedItem, alertKind.Value, alertOldPrice, newPrice, fetched.DiscountPercent);
        }
    }

    private static readonly string[] SourceColorPalette =
    [
        "#3B82F6", // Blue
        "#F59E0B", // Amber
        "#EC4899", // Pink
        "#A855F7", // Purple
        "#06B6D4", // Cyan
        "#F97316", // Orange
        "#EF4444", // Red
        "#14B8A6"  // Teal
    ];

    public async Task<TrackedItemSource?> AddItemGraphSourceAsync(
        long itemId,
        string? sourceName,
        string rawUrl,
        int? knownPriceCents = null,
        string? knownCurrency = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return null;
        }

        var trimmed = rawUrl.Trim();
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "https://" + trimmed;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var existingSources = await _repo.GetItemSourcesAsync(itemId, ct);
        var usedColors = existingSources.Select(s => s.ColorHex).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var color = SourceColorPalette.FirstOrDefault(c => !usedColors.Contains(c))
            ?? SourceColorPalette[existingSources.Count % SourceColorPalette.Length];

        var resolvedName = string.IsNullOrWhiteSpace(sourceName)
            ? uri.Host.Replace("www.", "", StringComparison.OrdinalIgnoreCase)
            : sourceName.Trim();

        int? priceCents = knownPriceCents;
        var currency = string.IsNullOrWhiteSpace(knownCurrency) ? "EUR" : knownCurrency.Trim().ToUpperInvariant();

        if (!priceCents.HasValue)
        {
            var provider = _shops.ResolveForUrl(uri);
            if (provider is not null)
            {
                try
                {
                    var fetched = await provider.FetchProductAsync(uri.AbsoluteUri, ct);
                    if (fetched.IsSuccess && fetched.CurrentPriceCents.HasValue)
                    {
                        priceCents = fetched.CurrentPriceCents.Value;
                        if (!string.IsNullOrWhiteSpace(fetched.Currency))
                        {
                            currency = fetched.Currency;
                        }
                    }
                }
                catch
                {
                    // Keep source saved even if immediate fetch fails
                }
            }
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var localDate = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

        var saved = await _repo.AddOrUpdateItemSourceAsync(
            itemId,
            resolvedName,
            uri.AbsoluteUri,
            color,
            currency,
            priceCents,
            nowUtc,
            ct);

        if (priceCents.HasValue && priceCents.Value > 0)
        {
            await _repo.UpsertSourceDailyPriceAsync(saved.Id, localDate, priceCents.Value, nowUtc, ct);
        }

        StateChanged?.Invoke();
        return saved;
    }

    private async Task RefreshItemSourcesAsync(long itemId, DateTimeOffset nowUtc, DateOnly localDate, CancellationToken ct)
    {
        var sources = await _repo.GetItemSourcesAsync(itemId, ct);
        foreach (var src in sources)
        {
            if (ct.IsCancellationRequested) break;
            if (!Uri.TryCreate(src.Url, UriKind.Absolute, out var uri)) continue;

            var provider = _shops.ResolveForUrl(uri);
            if (provider is null) continue;

            try
            {
                var fetched = await provider.FetchProductAsync(src.Url, ct);
                if (fetched.IsSuccess && fetched.CurrentPriceCents.HasValue && fetched.CurrentPriceCents.Value > 0)
                {
                    await _repo.AddOrUpdateItemSourceAsync(
                        itemId,
                        src.SourceName,
                        src.Url,
                        src.ColorHex,
                        string.IsNullOrWhiteSpace(fetched.Currency) ? src.Currency : fetched.Currency,
                        fetched.CurrentPriceCents.Value,
                        nowUtc,
                        ct);
                    await _repo.UpsertSourceDailyPriceAsync(src.Id, localDate, fetched.CurrentPriceCents.Value, nowUtc, ct);
                }
            }
            catch
            {
                // Non-fatal: continue refreshing remaining sources
            }
        }
    }

    public async Task<bool> CheckItemAsync(long itemId, CancellationToken ct = default)
    {
        await _checkGate.WaitAsync(ct);
        try
        {
            return await CheckItemCoreAsync(itemId, ct);
        }
        finally
        {
            _checkGate.Release();
        }
    }

    private async Task<bool> CheckItemCoreAsync(long itemId, CancellationToken ct)
    {
        var item = await _repo.GetItemByIdAsync(itemId, ct);
        if (item is null)
        {
            return false;
        }

        var provider = _shops.GetById(item.ShopId);
        var nowUtc = _timeProvider.GetUtcNow();
        if (provider is null)
        {
            await _repo.RecordCheckErrorAsync(itemId, nowUtc, $"Shop provider '{item.ShopId}' is not available.", ct);
            StateChanged?.Invoke();
            return false;
        }

        ProductFetchResult fetched;
        try
        {
            fetched = await provider.FetchProductAsync(item.Url, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            fetched = ProductFetchResult.Failure(FetchErrorKind.NetworkOrParseError, $"Unexpected check error: {ex.Message}");
        }
        if (!fetched.IsSuccess || !fetched.CurrentPriceCents.HasValue)
        {
            var fallbackSettings = await _repo.GetSettingsAsync(ct);
            if (!fallbackSettings.ManualBrowserCapture
                && _browserFallback is not null
                && fetched.ErrorKind is FetchErrorKind.RateLimitedOrBlocked or FetchErrorKind.Unavailable)
            {
                var browserResult = await _browserFallback.FetchViaVisibleBrowserAsync(item, ct);
                if (browserResult is { IsSuccess: true, CurrentPriceCents: not null })
                {
                    fetched = browserResult;
                }
            }
        }

        if (!fetched.IsSuccess || !fetched.CurrentPriceCents.HasValue)
        {
            if (fetched.ErrorKind == FetchErrorKind.Unavailable)
            {
                await _repo.SetItemStockStateAsync(itemId, isInStock: false, ct);
            }

            await _repo.RecordCheckErrorAsync(itemId, nowUtc, fetched.ErrorMessage ?? "Check failed.", ct);
            StateChanged?.Invoke();
            return false;
        }

        var wasOutOfStock = !item.IsInStock;
        if (fetched.IsInStock != item.IsInStock)
        {
            await _repo.SetItemStockStateAsync(itemId, fetched.IsInStock, ct);
        }

        var newPrice = fetched.CurrentPriceCents.Value;
        var previousPrice = item.CurrentPriceCents;
        var previousLowest = item.LowestPriceCents;
        var lastNotifiedPrice = item.LastNotifiedPriceCents;
        var settings = await _repo.GetSettingsAsync(ct);

        NotificationKind? alertKind = null;
        int alertOldPrice = 0;

        if (wasOutOfStock && fetched.IsInStock)
        {
            alertKind = NotificationKind.BackInStock;
            alertOldPrice = previousPrice ?? newPrice;
        }
        else if (item.TargetPriceCents.HasValue
            && item.TargetPriceCents.Value > 0
            && newPrice <= item.TargetPriceCents.Value
            && newPrice != lastNotifiedPrice)
        {
            alertKind = NotificationKind.TargetPriceReached;
            alertOldPrice = item.TargetPriceCents.Value;
            lastNotifiedPrice = newPrice;
        }
        else if (previousLowest.HasValue && newPrice < previousLowest.Value)
        {
            alertKind = NotificationKind.HistoricalLow;
            alertOldPrice = previousLowest.Value;
            lastNotifiedPrice = newPrice;
        }
        else if (!settings.HistoricalLowOnly
                 && previousPrice.HasValue
                 && newPrice < previousPrice.Value
                 && newPrice != lastNotifiedPrice
                 && MeetsMinDropThreshold(previousPrice.Value, newPrice, settings.MinDropPercent))
        {
            alertKind = NotificationKind.PriceDrop;
            alertOldPrice = previousPrice.Value;
            lastNotifiedPrice = newPrice;
        }
        else if (lastNotifiedPrice.HasValue && newPrice > lastNotifiedPrice.Value)
        {
            lastNotifiedPrice = null;
        }

        var updatedLowest = previousLowest.HasValue
            ? Math.Min(previousLowest.Value, newPrice)
            : newPrice;

        var title = string.IsNullOrWhiteSpace(fetched.Title) ? item.Title : fetched.Title;
        var imageUrl = string.IsNullOrWhiteSpace(fetched.ImageUrl) ? item.ImageUrl : fetched.ImageUrl;

        await _repo.UpdateItemPriceStateAsync(
            itemId: item.Id,
            title: title,
            imageUrl: imageUrl,
            currentPriceCents: newPrice,
            originalPriceCents: fetched.OriginalPriceCents,
            discountPercent: fetched.DiscountPercent,
            lowestPriceCents: updatedLowest,
            lastNotifiedPriceCents: lastNotifiedPrice,
            checkedUtc: nowUtc,
            lastError: null,
            ct: ct);

        var localDate = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        await _repo.UpsertDailyPriceAsync(item.Id, localDate, newPrice, fetched.OriginalPriceCents, nowUtc, ct);
        await RefreshItemSourcesAsync(item.Id, nowUtc, localDate, ct);

        if (alertKind.HasValue && !item.IsMuted)
        {
            await _repo.InsertNotificationAsync(
                item.Id,
                alertKind.Value,
                alertOldPrice,
                newPrice,
                fetched.DiscountPercent,
                nowUtc,
                ct);

            var updatedItem = item with
            {
                Title = title,
                ImageUrl = imageUrl,
                CurrentPriceCents = newPrice,
                OriginalPriceCents = fetched.OriginalPriceCents,
                DiscountPercent = fetched.DiscountPercent,
                LowestPriceCents = updatedLowest,
                LastNotifiedPriceCents = lastNotifiedPrice,
                LastCheckedUtc = nowUtc,
                LastError = null
            };

            _toastNotifier.ShowPriceAlert(updatedItem, alertKind.Value, alertOldPrice, newPrice, fetched.DiscountPercent);
        }

        StateChanged?.Invoke();
        return true;
    }

    public async Task CheckDueItemsAsync(
        bool forceAll,
        TimeSpan? delayBetweenItems = null,
        CancellationToken ct = default,
        IProgress<RefreshProgress>? progress = null)
    {
        var items = await _repo.GetAllItemsAsync(ct);
        if (items.Count == 0)
        {
            return;
        }

        var settings = await _repo.GetSettingsAsync(ct);
        var interval = TimeSpan.FromHours(Math.Max(1, settings.CheckIntervalHours));
        var nowUtc = _timeProvider.GetUtcNow();

        var dueItems = forceAll
            ? items
            : items.Where(i => !i.LastCheckedUtc.HasValue || (nowUtc - i.LastCheckedUtc.Value) >= interval).ToList();

        if (dueItems.Count == 0) return;

        var total = dueItems.Count;
        var completed = 0;

        // Group by store host so different shops refresh in parallel (up to 3x faster),
        // while keeping polite spacing between requests to the same shop.
        var hostGroups = dueItems
            .GroupBy(i => i.ShopId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        using var concurrency = new SemaphoreSlim(3, 3);
        var groupTasks = hostGroups.Select(async group =>
        {
            await concurrency.WaitAsync(ct);
            try
            {
                var list = group.ToList();
                for (var i = 0; i < list.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var current = list[i];
                    progress?.Report(new RefreshProgress(Volatile.Read(ref completed), total, current.Title));
                    await CheckItemAsync(current.Id, ct);
                    var done = Interlocked.Increment(ref completed);
                    progress?.Report(new RefreshProgress(done, total, current.Title));

                    if (i < list.Count - 1)
                    {
                        var delay = delayBetweenItems ?? TimeSpan.FromSeconds(Random.Shared.Next(2, 5));
                        if (delay > TimeSpan.Zero)
                        {
                            await Task.Delay(delay, ct);
                        }
                    }
                }
            }
            finally
            {
                concurrency.Release();
            }
        });

        await Task.WhenAll(groupTasks);
    }

    public static bool MeetsMinDropThreshold(int previousPriceCents, int newPriceCents, int minDropPercent)
    {
        if (minDropPercent <= 0) return true;
        if (previousPriceCents <= 0 || newPriceCents >= previousPriceCents) return false;
        var dropPct = (previousPriceCents - newPriceCents) * 100.0 / previousPriceCents;
        return dropPct >= minDropPercent;
    }
}
