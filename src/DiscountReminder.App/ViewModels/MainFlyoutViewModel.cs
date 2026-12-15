using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiscountReminder.App.Services;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using DiscountReminder.Core.Services;
using DiscountReminder.Core.Storage;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace DiscountReminder.App.ViewModels;

public sealed partial class MainFlyoutViewModel : ObservableObject
{
    private static readonly CultureInfo GermanCulture = CultureInfo.GetCultureInfo("de-DE");

    private readonly DiscountRepository _repo;
    private readonly PriceCheckService _priceCheckService;
    private readonly IPriceComparisonService _comparisonService;
    private readonly ProductSearchService _searchService;
    private readonly DailyCheckScheduler _scheduler;
    private readonly StartupRegistrationService _startupService;
    private readonly AmazonDeShopProvider _amazonProvider;
    private readonly UniversalShopProvider _universalProvider;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly List<(string Seller, int PriceCents, string Currency, string Url)> _rawComparisonOffers = [];
    private CancellationTokenSource? _historyCts;
    private CancellationTokenSource? _comparisonCts;
    private bool _reloadPending;

    public MainFlyoutViewModel(
        DiscountRepository repo,
        PriceCheckService priceCheckService,
        IPriceComparisonService comparisonService,
        ProductSearchService searchService,
        DailyCheckScheduler scheduler,
        StartupRegistrationService startupService,
        AmazonDeShopProvider amazonProvider,
        UniversalShopProvider universalProvider)
    {
        _repo = repo;
        _priceCheckService = priceCheckService;
        _comparisonService = comparisonService;
        _searchService = searchService;
        _scheduler = scheduler;
        _startupService = startupService;
        _amazonProvider = amazonProvider;
        _universalProvider = universalProvider;

        _priceCheckService.StateChanged += OnServiceStateChanged;
    }

    public event Action<int>? UnreadCountChanged;
    public event Action<AppThemePreference>? ThemeChanged;
    public event Action? RequestShowFlyout;

    public ObservableCollection<TrackedItem> Items { get; } = [];
    public ObservableCollection<DealNotification> Notifications { get; } = [];
    public ObservableCollection<ComparisonOffer> OtherShopOffers { get; } = [];
    public ObservableCollection<QuickSearchLink> QuickSearchLinks { get; } = [];
    public ObservableCollection<ProductSearchCandidate> SearchResults { get; } = [];
    public ObservableCollection<ProductSearchCandidate> UsedSearchResults { get; } = [];
    public ObservableCollection<QuickSearchLink> UsedMarketplaceLinks { get; } = [];

    public IReadOnlyList<int> AvailableIntervals { get; } = [24, 12, 6];
    public IReadOnlyList<string> AvailableRegions => RegionalComparisonCatalog.AvailableRegions;
    public IReadOnlyList<ProductCategory> AvailableCategories { get; } =
    [
        ProductCategory.All,
        ProductCategory.Tech,
        ProductCategory.Sports,
        ProductCategory.Audio,
        ProductCategory.Gaming,
        ProductCategory.Home,
        ProductCategory.Fashion
    ];
    public IReadOnlyList<AppThemePreference> AvailableThemes { get; } =
    [
        AppThemePreference.System,
        AppThemePreference.Dark,
        AppThemePreference.Light
    ];

    [ObservableProperty]
    private TrackedItem? _selectedItem;

    [ObservableProperty]
    private string _urlInput = string.Empty;

    [ObservableProperty]
    private ProductCategory _selectedCategory = ProductCategory.All;

    [ObservableProperty]
    private bool _isOtherOptionsOpen;

    [ObservableProperty]
    private bool _isLoadingOtherOptions;

    [ObservableProperty]
    private string? _otherOptionsStatus;

    [ObservableProperty]
    private string? _otherOptionsMatchedName;

    [ObservableProperty]
    private string? _otherOptionsFallbackUrl;

    [ObservableProperty]
    private bool _isAddBarOpen = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    private string? _statusError;

    [ObservableProperty]
    private bool _canOpenBrowserCapture;

    [ObservableProperty]
    private bool _hasSearchResults;

    [ObservableProperty]
    private bool _isRetailSectionExpanded = true;

    [ObservableProperty]
    private bool _isUsedSectionExpanded;

    [ObservableProperty]
    private bool _hasUsedSearchResults;

    [ObservableProperty]
    private int _retailResultsCount;

    [ObservableProperty]
    private int _usedResultsCount;

    [ObservableProperty]
    private string _busyStatusText = "Fetching current price...";

    [ObservableProperty]
    private int _unreadCount;

    [ObservableProperty]
    private bool _isNotificationsOpen;

    [ObservableProperty]
    private bool _isSettingsOpen;

    [ObservableProperty]
    private int _selectedIntervalHours = 24;

    [ObservableProperty]
    private int _selectedMaxResults = 5;

    [ObservableProperty]
    private string _selectedRegion = "Auto";

    [ObservableProperty]
    private AppThemePreference _selectedTheme = AppThemePreference.System;

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private bool _historicalLowOnly;

    [ObservableProperty]
    private bool _manualBrowserCapture;

    [ObservableProperty]
    private bool _hasItems;

    [ObservableProperty]
    private bool _hasMultipleHistoryPoints;

    [ObservableProperty]
    private string _selectedLastCheckedText = string.Empty;

    [ObservableProperty]
    private ISeries[] _priceSeries = [];

    [ObservableProperty]
    private Axis[] _xAxes = [];

    [ObservableProperty]
    private Axis[] _yAxes = [];

    public string UnreadBadgeText => UnreadCount > 9 ? "9+" : UnreadCount.ToString(CultureInfo.InvariantCulture);

    partial void OnUnreadCountChanged(int value)
    {
        OnPropertyChanged(nameof(UnreadBadgeText));
        UnreadCountChanged?.Invoke(value);
    }

    partial void OnSelectedItemChanged(TrackedItem? value)
    {
        UpdateSelectedLastCheckedText(value);
        _historyCts?.Cancel();
        _historyCts?.Dispose();
        _historyCts = new CancellationTokenSource();
        var ct = _historyCts.Token;
        _ = LoadPriceHistorySafeAsync(value, ct);
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (!await _loadGate.WaitAsync(0))
        {
            _reloadPending = true;
            return;
        }

        try
        {
            do
            {
                _reloadPending = false;
                await LoadCoreAsync();
            }
            while (_reloadPending);
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private async Task LoadCoreAsync()
    {
        var previousSelectedId = SelectedItem?.Id;

        var items = await _repo.GetAllItemsAsync();
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        HasItems = Items.Count > 0;
        if (!HasItems)
        {
            IsAddBarOpen = true;
            SelectedItem = null;
        }
        else
        {
            SelectedItem = Items.FirstOrDefault(i => i.Id == previousSelectedId) ?? Items[0];
        }

        await ReloadNotificationsAsync();

        if (!IsSettingsOpen)
        {
            var settings = await _repo.GetSettingsAsync();
            SelectedIntervalHours = settings.CheckIntervalHours;
            SelectedMaxResults = settings.MaxResultsCount;
            SelectedRegion = settings.RegionCode;
            SelectedTheme = settings.Theme;
            HistoricalLowOnly = settings.HistoricalLowOnly;
            ManualBrowserCapture = settings.ManualBrowserCapture;
            StartWithWindows = _startupService.IsEnabled();
        }
    }

    [RelayCommand]
    private void ToggleAddBar()
    {
        IsAddBarOpen = !IsAddBarOpen;
        StatusError = null;
        CanOpenBrowserCapture = false;
        SearchResults.Clear();
        HasSearchResults = false;
    }

    [RelayCommand]
    private async Task AddItemAsync()
    {
        var input = UrlInput.Trim();
        if (string.IsNullOrWhiteSpace(input))
        {
            StatusError = "Please paste a product URL or type a product name.";
            return;
        }

        StatusError = null;
        CanOpenBrowserCapture = false;
        SearchResults.Clear();
        UsedSearchResults.Clear();
        UsedMarketplaceLinks.Clear();
        RetailResultsCount = 0;
        UsedResultsCount = 0;
        HasUsedSearchResults = false;
        HasSearchResults = false;
        IsBusy = true;

        try
        {
            if (ProductSearchService.IsLikelyUrl(input))
            {
                BusyStatusText = "Fetching current price...";
                await TrackUrlCoreAsync(input);
            }
            else
            {
                BusyStatusText = SelectedCategory == ProductCategory.All
                    ? $"Searching new & used stores for \"{input}\"..."
                    : $"Searching {SelectedCategory} & used stores for \"{input}\"...";

                var retailTask = _searchService.SearchByNameAsync(input, SelectedCategory, SelectedMaxResults);
                var usedTask = _searchService.SearchUsedByNameAsync(input, SelectedMaxResults);
                await Task.WhenAll(retailTask, usedTask);

                var matches = await retailTask;
                var usedMatches = await usedTask;

                foreach (var m in matches)
                {
                    SearchResults.Add(m);
                }

                foreach (var u in usedMatches)
                {
                    UsedSearchResults.Add(u);
                }

                foreach (var link in ProductSearchService.BuildUsedMarketplaceLinks(input))
                {
                    UsedMarketplaceLinks.Add(link);
                }

                RetailResultsCount = SearchResults.Count;
                UsedResultsCount = UsedSearchResults.Count;
                HasUsedSearchResults = UsedSearchResults.Count > 0;

                // CS2-style accordion: open Retail by default; if Retail is empty, open Used
                IsRetailSectionExpanded = SearchResults.Count > 0;
                IsUsedSectionExpanded = SearchResults.Count == 0;
                HasSearchResults = true;

                if (SearchResults.Count == 0 && UsedSearchResults.Count == 0)
                {
                    StatusError = $"No live listings matched \"{input}\" automatically. Expand Used & Second-Hand below to browse Bolha/eBay/Vinted, or paste a direct URL.";
                }
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ToggleRetailSection()
    {
        if (IsRetailSectionExpanded)
        {
            IsRetailSectionExpanded = false;
        }
        else
        {
            IsRetailSectionExpanded = true;
            IsUsedSectionExpanded = false;
        }
    }

    [RelayCommand]
    private void ToggleUsedSection()
    {
        if (IsUsedSectionExpanded)
        {
            IsUsedSectionExpanded = false;
        }
        else
        {
            IsUsedSectionExpanded = true;
            IsRetailSectionExpanded = false;
        }
    }

    [RelayCommand]
    private async Task OpenUsedMarketplaceAsync(QuickSearchLink? link)
    {
        if (link is null || string.IsNullOrWhiteSpace(link.Url))
        {
            return;
        }

        // Open in interactive browser window so the user can browse Bolha/eBay/Vinted,
        // click the listing they want, and capture it into their wishlist.
        var captureWindow = new Views.BrowserCaptureWindow(
            link.Url,
            _amazonProvider,
            _universalProvider,
            existingItem: null,
            autoCapture: false);

        if (captureWindow.ShowDialog() == true && captureWindow.CapturedResult is not null)
        {
            var saveResult = await _priceCheckService.SaveCapturedItemAsync(
                captureWindow.CapturedUrl,
                captureWindow.CapturedResult,
                SelectedCategory);
            if (saveResult.IsSuccess && saveResult.Item is not null)
            {
                StatusError = null;
                SearchResults.Clear();
                UsedSearchResults.Clear();
                UsedMarketplaceLinks.Clear();
                HasSearchResults = false;
                UrlInput = string.Empty;
                IsAddBarOpen = false;
                await LoadAsync();
                SelectedItem = Items.FirstOrDefault(i => i.Id == saveResult.Item.Id) ?? SelectedItem;
            }
            else if (!string.IsNullOrWhiteSpace(saveResult.ErrorMessage))
            {
                StatusError = saveResult.ErrorMessage;
            }
        }

        RequestShowFlyout?.Invoke();
    }

    [RelayCommand]
    private async Task SelectSearchResultAsync(ProductSearchCandidate? candidate)
    {
        if (candidate is null || IsBusy)
        {
            return;
        }

        StatusError = null;
        CanOpenBrowserCapture = false;
        IsBusy = true;
        BusyStatusText = "Adding selected product...";
        try
        {
            SearchResults.Clear();
            UsedSearchResults.Clear();
            UsedMarketplaceLinks.Clear();
            HasSearchResults = false;
            UrlInput = candidate.Url;
            await TrackUrlCoreAsync(candidate.Url);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task TrackUrlCoreAsync(string url)
    {
        var result = await _priceCheckService.AddItemAsync(url, SelectedCategory);
        if (result.IsDuplicate && result.Item is not null)
        {
            StatusError = result.ErrorMessage;
            SelectedItem = Items.FirstOrDefault(i => i.Id == result.Item.Id) ?? SelectedItem;
            return;
        }

        if (!result.IsSuccess || result.Item is null)
        {
            StatusError = result.ErrorMessage ?? "Could not add item.";
            CanOpenBrowserCapture = true;
            return;
        }

        UrlInput = string.Empty;
        IsAddBarOpen = false;
        await LoadAsync();
        SelectedItem = Items.FirstOrDefault(i => i.Id == result.Item.Id) ?? SelectedItem;
    }

    [RelayCommand]
    private async Task OpenBrowserCaptureAsync(string? explicitUrl)
    {
        var targetUrl = string.IsNullOrWhiteSpace(explicitUrl) ? UrlInput : explicitUrl;
        if (string.IsNullOrWhiteSpace(targetUrl))
        {
            return;
        }

        var existingItem = !string.IsNullOrWhiteSpace(explicitUrl)
            && SelectedItem is not null
            && string.Equals(SelectedItem.Url, explicitUrl, StringComparison.OrdinalIgnoreCase)
                ? SelectedItem
                : null;

        var captureWindow = new Views.BrowserCaptureWindow(
            targetUrl,
            _amazonProvider,
            _universalProvider,
            existingItem,
            autoCapture: !ManualBrowserCapture);
        var saved = captureWindow.ShowDialog() == true;

        if (saved && captureWindow.CapturedResult is not null)
        {
            var categoryToSave = existingItem?.Category ?? SelectedCategory;
            var result = await _priceCheckService.SaveCapturedItemAsync(
                captureWindow.CapturedUrl,
                captureWindow.CapturedResult,
                categoryToSave);

            if (result.IsSuccess && result.Item is not null)
            {
                UrlInput = string.Empty;
                StatusError = null;
                CanOpenBrowserCapture = false;
                IsAddBarOpen = false;
                await LoadAsync();
                SelectedItem = Items.FirstOrDefault(i => i.Id == result.Item.Id) ?? SelectedItem;
            }
            else
            {
                StatusError = result.ErrorMessage ?? "Could not save captured product.";
            }
        }

        RequestShowFlyout?.Invoke();
    }

    [RelayCommand]
    private async Task RefreshSelectedAsync()
    {
        if (SelectedItem is null || IsBusy)
        {
            return;
        }

        StatusError = null;
        IsBusy = true;
        try
        {
            await _priceCheckService.CheckItemAsync(SelectedItem.Id);
            await LoadAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAllAsync()
    {
        if (IsBusy || Items.Count == 0)
        {
            return;
        }

        StatusError = null;
        IsBusy = true;
        try
        {
            await _priceCheckService.CheckDueItemsAsync(forceAll: true, delayBetweenItems: TimeSpan.FromSeconds(2));
            await LoadAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RemoveSelectedAsync()
    {
        if (SelectedItem is null)
        {
            return;
        }

        var id = SelectedItem.Id;
        await _repo.DeleteItemAsync(id);
        await LoadAsync();
    }

    [RelayCommand]
    private void OpenSelectedInBrowser()
    {
        if (SelectedItem is null || !Uri.TryCreate(SelectedItem.Url, UriKind.Absolute, out _))
        {
            return;
        }

        Process.Start(new ProcessStartInfo(SelectedItem.Url) { UseShellExecute = true });
    }

    [RelayCommand]
    private async Task SeeOtherOptionsAsync()
    {
        if (SelectedItem is null)
        {
            return;
        }

        IsNotificationsOpen = false;
        IsSettingsOpen = false;
        IsOtherOptionsOpen = true;
        IsLoadingOtherOptions = true;
        OtherOptionsStatus = null;
        OtherOptionsMatchedName = null;
        OtherOptionsFallbackUrl = null;
        OtherShopOffers.Clear();
        QuickSearchLinks.Clear();
        _rawComparisonOffers.Clear();

        _comparisonCts?.Cancel();
        _comparisonCts?.Dispose();
        _comparisonCts = new CancellationTokenSource();
        var ct = _comparisonCts.Token;

        try
        {
            var result = await _comparisonService.FindTopOffersAsync(SelectedItem, ct);

            if (ct.IsCancellationRequested)
            {
                return;
            }

            OtherOptionsFallbackUrl = result.ComparisonPageUrl;
            OtherOptionsMatchedName = result.MatchedProductName;

            if (result.QuickSearchLinks is not null)
            {
                foreach (var link in result.QuickSearchLinks)
                {
                    QuickSearchLinks.Add(link);
                }
            }

            if (!result.IsSuccess || result.TopOffers.Count == 0)
            {
                OtherOptionsStatus = result.ErrorMessage ?? "No other shop offers found.";
                return;
            }

            foreach (var offer in result.TopOffers)
            {
                OtherShopOffers.Add(offer);
                _rawComparisonOffers.Add((offer.SellerName, offer.PriceCents, offer.Currency, offer.OfferPageUrl));
            }

            OtherOptionsStatus = $"Top {result.TopOffers.Count} cheapest across global Amazon, SI & EU shops ({result.TotalOffersFound} offers) · Click a store below to import its prices";
        }
        catch (OperationCanceledException)
        {
            // Superseded by another request
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoadingOtherOptions = false;
            }
        }
    }

    [RelayCommand]
    private void ImportFromComparisonSite(QuickSearchLink? link)
    {
        if (link is null || SelectedItem is null)
        {
            return;
        }

        var win = new Views.ComparisonCaptureWindow(link.Label, link.Url);
        var imported = win.ShowDialog() == true;

        if (imported && win.ImportedOffers.Count > 0)
        {
            _rawComparisonOffers.AddRange(win.ImportedOffers);

            var referenceEurCents = SelectedItem.CurrentPriceCents.HasValue
                ? CurrencyFormatter.ToApproxEurCents(SelectedItem.CurrentPriceCents.Value, SelectedItem.Currency)
                : (int?)null;

            var mergedTop = MultiSourceComparisonService.AggregateTop5Offers(_rawComparisonOffers, referenceEurCents, SelectedMaxResults);
            OtherShopOffers.Clear();
            foreach (var offer in mergedTop)
            {
                OtherShopOffers.Add(offer);
            }

            OtherOptionsStatus = $"Imported {win.ImportedOffers.Count} offer(s) from {link.Label} — Top {mergedTop.Count} cheapest updated!";
        }

        IsOtherOptionsOpen = true;
        RequestShowFlyout?.Invoke();
    }

    [RelayCommand]
    private async Task TrackOfferInsteadAsync(ComparisonOffer? offer)
    {
        if (offer is null || SelectedItem is null || IsBusy)
        {
            return;
        }

        var oldItem = SelectedItem;
        IsBusy = true;
        OtherOptionsStatus = $"Switching to track {offer.SellerName} ({offer.FormattedPrice})...";

        try
        {
            var addResult = await _priceCheckService.AddItemAsync(offer.OfferPageUrl, oldItem.Category);
            TrackedItem? newItem = addResult.Item;

            if (!addResult.IsSuccess && !addResult.IsDuplicate)
            {
                // Fallback: save directly with the known offer price + existing item metadata
                var captured = ProductFetchResult.Success(
                    title: OtherOptionsMatchedName ?? oldItem.Title,
                    imageUrl: oldItem.ImageUrl,
                    currentPriceCents: offer.PriceCents,
                    originalPriceCents: oldItem.CurrentPriceCents > offer.PriceCents ? oldItem.CurrentPriceCents : null,
                    discountPercent: offer.SavingsPercentVsTracked,
                    currency: offer.Currency);

                var saveResult = await _priceCheckService.SaveCapturedItemAsync(offer.OfferPageUrl, captured, oldItem.Category);
                newItem = saveResult.Item;
            }

            if (newItem is null)
            {
                OtherOptionsStatus = $"Could not switch to {offer.SellerName}.";
                return;
            }

            // Remove the old item only if we actually switched to a different tracked record
            if (newItem.Id != oldItem.Id)
            {
                await _repo.DeleteItemAsync(oldItem.Id);
            }

            IsOtherOptionsOpen = false;
            await LoadAsync();
            SelectedItem = Items.FirstOrDefault(i => i.Id == newItem.Id) ?? SelectedItem;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CloseOtherOptions()
    {
        IsOtherOptionsOpen = false;
    }

    [RelayCommand]
    private void OpenComparisonUrl(string? url)
    {
        var target = string.IsNullOrWhiteSpace(url) ? OtherOptionsFallbackUrl : url;
        if (!string.IsNullOrWhiteSpace(target)
            && Uri.TryCreate(target, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
    }

    [RelayCommand]
    private void ToggleNotifications()
    {
        IsSettingsOpen = false;
        IsOtherOptionsOpen = false;
        IsNotificationsOpen = !IsNotificationsOpen;
    }

    [RelayCommand]
    private async Task SelectNotificationAsync(DealNotification? notification)
    {
        if (notification is null)
        {
            return;
        }

        await _repo.MarkNotificationReadAsync(notification.Id);
        await ReloadNotificationsAsync();

        var target = Items.FirstOrDefault(i => i.Id == notification.ItemId);
        if (target is not null)
        {
            SelectedItem = target;
        }

        IsNotificationsOpen = false;
    }

    [RelayCommand]
    private async Task MarkAllNotificationsReadAsync()
    {
        await _repo.MarkAllNotificationsReadAsync();
        await ReloadNotificationsAsync();
    }

    [RelayCommand]
    private void ToggleSettings()
    {
        IsNotificationsOpen = false;
        IsOtherOptionsOpen = false;
        IsSettingsOpen = !IsSettingsOpen;
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        var updated = new AppSettings(SelectedIntervalHours, SelectedTheme, HistoricalLowOnly, SelectedRegion, ManualBrowserCapture, SelectedMaxResults);
        await _repo.SaveSettingsAsync(updated);
        _startupService.SetEnabled(StartWithWindows);
        ThemeChanged?.Invoke(SelectedTheme);
        _scheduler.Reschedule();
        IsSettingsOpen = false;
    }

    public bool CloseOpenPopups()
    {
        if (IsNotificationsOpen || IsSettingsOpen || IsOtherOptionsOpen)
        {
            IsNotificationsOpen = false;
            IsSettingsOpen = false;
            IsOtherOptionsOpen = false;
            return true;
        }

        return false;
    }

    private async Task ReloadNotificationsAsync()
    {
        var list = await _repo.GetNotificationsAsync(30);
        Notifications.Clear();
        foreach (var n in list)
        {
            Notifications.Add(n);
        }

        UnreadCount = await _repo.GetUnreadNotificationCountAsync();
    }

    private async Task LoadPriceHistorySafeAsync(TrackedItem? item, CancellationToken ct)
    {
        try
        {
            await LoadPriceHistoryAsync(item, ct);
        }
        catch (OperationCanceledException)
        {
            // Selection changed before query completed
        }
        catch
        {
            // Ignore transient chart load errors
        }
    }

    private async Task LoadPriceHistoryAsync(TrackedItem? item, CancellationToken ct)
    {
        if (item is null)
        {
            PriceSeries = [];
            XAxes = [];
            YAxes = [];
            HasMultipleHistoryPoints = false;
            return;
        }

        var points = await _repo.GetPriceHistoryAsync(item.Id, ct);
        if (ct.IsCancellationRequested || SelectedItem?.Id != item.Id)
        {
            return;
        }

        HasMultipleHistoryPoints = points.Count > 1;

        var chartPoints = points
            .Select(p => new DateTimePoint(p.RecordedDate.ToDateTime(TimeOnly.MinValue), Math.Round(p.PriceCents / 100.0, 2)))
            .ToArray();

        var accent = new SKColor(16, 185, 129);
        var fill = new LinearGradientPaint(
            [accent.WithAlpha(90), accent.WithAlpha(0)],
            new SKPoint(0.5f, 0f),
            new SKPoint(0.5f, 1f));

        PriceSeries =
        [
            new LineSeries<DateTimePoint>
            {
                Name = "Price",
                Values = chartPoints,
                Fill = fill,
                Stroke = new SolidColorPaint(accent, 2.5f),
                GeometrySize = points.Count == 1 ? 8 : 5,
                GeometryFill = new SolidColorPaint(accent),
                GeometryStroke = new SolidColorPaint(SKColors.White, 1.5f),
                LineSmoothness = 0.25,
                YToolTipLabelFormatter = point =>
                    ((decimal)point.Coordinate.PrimaryValue).ToString("C2", GermanCulture)
            }
        ];

        var labelPaint = new SolidColorPaint(new SKColor(156, 163, 175));
        var gridPaint = new SolidColorPaint(new SKColor(128, 128, 128, 40), 1);

        XAxes =
        [
            new DateTimeAxis(TimeSpan.FromDays(1), date => date.ToString("MMM d", CultureInfo.InvariantCulture))
            {
                LabelsPaint = labelPaint,
                TextSize = 11,
                SeparatorsPaint = null
            }
        ];

        YAxes =
        [
            new Axis
            {
                LabelsPaint = labelPaint,
                TextSize = 11,
                SeparatorsPaint = gridPaint,
                Labeler = value => ((decimal)value).ToString("C0", GermanCulture)
            }
        ];
    }

    private void UpdateSelectedLastCheckedText(TrackedItem? item)
    {
        if (item?.LastCheckedUtc is null)
        {
            SelectedLastCheckedText = "Not checked yet";
            return;
        }

        var local = item.LastCheckedUtc.Value.ToLocalTime();
        SelectedLastCheckedText = $"Checked {local:dd.MM.yyyy HH:mm}";
    }

    private void OnServiceStateChanged()
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                await LoadAsync();
            }
            catch
            {
                // Ignore transient UI refresh errors
            }
        });
    }
}
