using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiscountReminder.App.Services;
using DiscountReminder.Core.Integrations;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using DiscountReminder.Core.Services;
using DiscountReminder.Core.Storage;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.Painting.Effects;
using SkiaSharp;
using Wpf.Ui.Appearance;

namespace DiscountReminder.App.ViewModels;

public sealed partial class MainFlyoutViewModel : ObservableObject, IDisposable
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
    private readonly GitHubUpdateService _updateService;
    private readonly AffiliateLinkService _affiliateLinks;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly List<(string Seller, int PriceCents, string Currency, string Url)> _rawComparisonOffers = [];
    private UpdateCheckResult? _latestUpdate;
    private string? _pendingBrowserCaptureUrl;
    private CancellationTokenSource? _filterDebounceCts;
    private CancellationTokenSource? _refreshAllCts;
    private IReadOnlyList<PricePoint> _lastLoadedPrimaryHistory = [];
    private sealed record UndoEntry(string Description, Func<Task> RestoreAsync);

    private readonly Stack<UndoEntry> _undoStack = new();
    private CancellationTokenSource? _historyCts;
    private CancellationTokenSource? _comparisonCts;
    private bool _reloadPending;
    private readonly Dictionary<long, bool> _groupExpandedState = [];
    private IReadOnlyList<ItemGroup> _cachedGroups = [];
    private IReadOnlyDictionary<long, HashSet<long>> _cachedGroupMemberships = new Dictionary<long, HashSet<long>>();
    private List<ProductSearchCandidate> _rawRetailSearchResults = [];
    private List<ProductSearchCandidate> _rawUsedSearchResults = [];

    public MainFlyoutViewModel(
        DiscountRepository repo,
        PriceCheckService priceCheckService,
        IPriceComparisonService comparisonService,
        ProductSearchService searchService,
        DailyCheckScheduler scheduler,
        StartupRegistrationService startupService,
        AmazonDeShopProvider amazonProvider,
        UniversalShopProvider universalProvider,
        GitHubUpdateService updateService,
        AffiliateLinkService affiliateLinks)
    {
        _repo = repo;
        _priceCheckService = priceCheckService;
        _comparisonService = comparisonService;
        _searchService = searchService;
        _scheduler = scheduler;
        _startupService = startupService;
        _amazonProvider = amazonProvider;
        _universalProvider = universalProvider;
        _updateService = updateService;
        _affiliateLinks = affiliateLinks;

        _priceCheckService.StateChanged += OnServiceStateChanged;
    }

    public event Action<int>? UnreadCountChanged;
    public event Action<AppThemePreference>? ThemeChanged;
    public event Action? RequestShowFlyout;
    public event Action<bool>? ExpandedModeChanged;
    public event Action<int, int>? WindowSizeRequested;
    public event Action<bool>? PermanentFullScreenRequested;

    public ObservableCollection<TrackedItem> Items { get; } = [];
    public ObservableCollection<DealNotification> Notifications { get; } = [];
    public ObservableCollection<ComparisonOffer> OtherShopOffers { get; } = [];
    public ObservableCollection<QuickSearchLink> QuickSearchLinks { get; } = [];
    public ObservableCollection<ProductSearchCandidate> SearchResults { get; } = [];
    public ObservableCollection<ProductSearchCandidate> UsedSearchResults { get; } = [];
    public ObservableCollection<QuickSearchLink> UsedMarketplaceLinks { get; } = [];
    public ObservableCollection<TrackedItem> FavoriteItems { get; } = [];
    public ObservableCollection<SidebarGroupViewModel> SidebarGroups { get; } = [];
    public ObservableCollection<TrackedItem> UngroupedItems { get; } = [];
    public ObservableCollection<GroupMembershipToggle> SelectedItemGroupToggles { get; } = [];
    public ObservableCollection<GraphLegendEntry> GraphLegendEntries { get; } = [];
    public ObservableCollection<HistoryTableRow> HistoryTableRows { get; } = [];

    public IReadOnlyList<string> AvailableDisplayCurrencies { get; } = ["EUR", "USD", "GBP"];

    public IReadOnlyList<SortOptionChoice> AvailableSortOptions { get; } =
    [
        new(WishlistSortOption.RecentlyAdded, "Recently Added"),
        new(WishlistSortOption.Custom, "Custom Order"),
        new(WishlistSortOption.PriorityHighToLow, "Priority (High → Low)"),
        new(WishlistSortOption.PriorityLowToHigh, "Priority (Low → High)"),
        new(WishlistSortOption.NameAsc, "Name (A → Z)"),
        new(WishlistSortOption.NameDesc, "Name (Z → A)"),
        new(WishlistSortOption.PriceLowToHigh, "Price (Low → High)"),
        new(WishlistSortOption.PriceHighToLow, "Price (High → Low)"),
        new(WishlistSortOption.BiggestDiscount, "Biggest Discount")
    ];

    public IReadOnlyList<SearchSortChoice> AvailableSearchSortOptions { get; } =
    [
        new(SearchSortOption.Relevance, "Best Match"),
        new(SearchSortOption.PriceLowToHigh, "Price (Low → High)"),
        new(SearchSortOption.PriceHighToLow, "Price (High → Low)"),
        new(SearchSortOption.NameAsc, "Name (A → Z)"),
        new(SearchSortOption.NameDesc, "Name (Z → A)")
    ];

    public IReadOnlyList<int> AvailableIntervals { get; } = [24, 12, 6];
    public IReadOnlyList<int> AvailableMinDropPercents { get; } = [0, 5, 10, 15, 20];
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
    [NotifyPropertyChangedFor(nameof(IsAnyOverlayOpen))]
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
    [NotifyPropertyChangedFor(nameof(IsAnyOverlayOpen))]
    private bool _isNotificationsOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyOverlayOpen))]
    private bool _isSettingsOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyOverlayOpen))]
    private bool _isCustomizeViewOpen;

    private bool _suppressLayoutPersist;

    [ObservableProperty] private bool _showSidebarFilterBar = true;
    [ObservableProperty] private bool _showSidebarPriorityBars = true;
    [ObservableProperty] private bool _showBottomTotalFooter = true;
    [ObservableProperty] private bool _showPriorityPicker = true;
    [ObservableProperty] private bool _showTargetProgressBar = true;
    [ObservableProperty] private bool _showItemNotes = true;
    [ObservableProperty] private bool _showPriceStatsStrip = true;
    [ObservableProperty] private bool _showTargetAlertBar = true;
    [ObservableProperty] private bool _showGraphLegend = true;
    [ObservableProperty] private bool _showDailyHistoryLog = true;
    [ObservableProperty] private bool _showSidebarItemQuickActions = true;
    [ObservableProperty] private bool _showPriceGraph = true;
    [ObservableProperty] private bool _showStorePagePreview = true;
    [ObservableProperty] private bool _isStorePagePreviewExpanded;
    [ObservableProperty] private double _storePagePreviewHeight = 420;
    [ObservableProperty] private bool _isStorePagePreviewLoading;
    [ObservableProperty] private string _storePagePreviewStatusText = string.Empty;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsAnyOverlayOpen))] private bool _isStorePreviewSettingsOpen;
    [ObservableProperty] private bool _isStorePagePreviewFullscreen;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPreviewRatio16x10))]
    [NotifyPropertyChangedFor(nameof(IsPreviewRatio16x9))]
    [NotifyPropertyChangedFor(nameof(IsPreviewRatio4x3))]
    [NotifyPropertyChangedFor(nameof(IsPreviewRatioFull))]
    private string _storePagePreviewAspectRatio = "16:10";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPreviewZoom75))]
    [NotifyPropertyChangedFor(nameof(IsPreviewZoom85))]
    [NotifyPropertyChangedFor(nameof(IsPreviewZoom100))]
    [NotifyPropertyChangedFor(nameof(IsPreviewZoom115))]
    private int _storePagePreviewZoomPercent = 100;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPreviewIdle1m))]
    [NotifyPropertyChangedFor(nameof(IsPreviewIdle2m))]
    [NotifyPropertyChangedFor(nameof(IsPreviewIdle5m))]
    [NotifyPropertyChangedFor(nameof(IsPreviewIdleOff))]
    private int _storePagePreviewIdleMinutes = 2;
    [ObservableProperty] private bool _storePagePreviewMuted = true;

    public bool IsPreviewRatio16x10 => StorePagePreviewAspectRatio == "16:10";
    public bool IsPreviewRatio16x9 => StorePagePreviewAspectRatio == "16:9";
    public bool IsPreviewRatio4x3 => StorePagePreviewAspectRatio == "4:3";
    public bool IsPreviewRatioFull => StorePagePreviewAspectRatio == "Full";

    public bool IsPreviewZoom75 => StorePagePreviewZoomPercent == 75;
    public bool IsPreviewZoom85 => StorePagePreviewZoomPercent == 85;
    public bool IsPreviewZoom100 => StorePagePreviewZoomPercent == 100;
    public bool IsPreviewZoom115 => StorePagePreviewZoomPercent == 115;

    public bool IsPreviewIdle1m => StorePagePreviewIdleMinutes == 1;
    public bool IsPreviewIdle2m => StorePagePreviewIdleMinutes == 2;
    public bool IsPreviewIdle5m => StorePagePreviewIdleMinutes == 5;
    public bool IsPreviewIdleOff => StorePagePreviewIdleMinutes == 0;

    public bool IsAnyOverlayOpen =>
        IsSettingsOpen
        || IsCustomizeViewOpen
        || IsNotificationsOpen
        || IsOtherOptionsOpen
        || IsSortMenuOpen
        || IsSearchSortMenuOpen
        || IsItemGroupsPopoverOpen
        || IsStorePreviewSettingsOpen
        || IsUndoBannerVisible;

    private static readonly SolidColorBrush DarkGraphBrush = CreateFrozenBrush(0x16, 0x19, 0x22);
    private static readonly SolidColorBrush LightGraphBrush = CreateFrozenBrush(0xFF, 0xFF, 0xFF);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGraphThemeSystem))]
    [NotifyPropertyChangedFor(nameof(IsGraphThemeDark))]
    [NotifyPropertyChangedFor(nameof(IsGraphThemeLight))]
    [NotifyPropertyChangedFor(nameof(GraphCanvasBrush))]
    private string _selectedGraphTheme = "System";

    public bool IsGraphThemeSystem => SelectedGraphTheme == "System";
    public bool IsGraphThemeDark => SelectedGraphTheme == "Dark";
    public bool IsGraphThemeLight => SelectedGraphTheme == "Light";

    private bool _suppressSettingsAutoSave;
    private CancellationTokenSource? _settingsSaveDebounceCts;

    private static bool IsWindowsAppsDarkMode()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            return val is int i && i == 0;
        }
        catch
        {
            return ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;
        }
    }

    private bool IsEffectiveGraphDark() => SelectedGraphTheme switch
    {
        "Dark" => true,
        "Light" => false,
        _ => SelectedTheme == AppThemePreference.Dark
             || (SelectedTheme == AppThemePreference.System && IsWindowsAppsDarkMode())
    };

    public System.Windows.Media.Brush GraphCanvasBrush => IsEffectiveGraphDark() ? DarkGraphBrush : LightGraphBrush;

    public void NotifyThemeApplied()
    {
        OnPropertyChanged(nameof(GraphCanvasBrush));
        if (SelectedItem is not null && SelectedGraphTheme == "System")
        {
            _historyCts?.Cancel();
            _historyCts?.Dispose();
            _historyCts = new CancellationTokenSource();
            _ = LoadPriceHistorySafeAsync(SelectedItem, _historyCts.Token);
        }
    }

    partial void OnSelectedIntervalHoursChanged(int value)
    {
        if (_suppressSettingsAutoSave) return;
        _ = AutoSaveSettingsAsync(reschedule: true);
    }

    partial void OnSelectedMaxResultsChanged(int value)
    {
        if (_suppressSettingsAutoSave) return;
        _ = AutoSaveSettingsAsync();
    }

    partial void OnSelectedRegionChanged(string value)
    {
        if (_suppressSettingsAutoSave) return;
        _ = AutoSaveSettingsAsync();
    }

    partial void OnSelectedDisplayCurrencyChanged(string value)
    {
        if (_suppressSettingsAutoSave) return;
        RebuildSidebarCollections();
        _ = AutoSaveSettingsAsync();
    }

    partial void OnSelectedThemeChanged(AppThemePreference value)
    {
        if (_suppressSettingsAutoSave) return;
        ThemeChanged?.Invoke(value);
        NotifyThemeApplied();
        _ = AutoSaveSettingsAsync();
    }

    partial void OnSelectedUiScaleLevelChanged(int value)
    {
        if (_suppressSettingsAutoSave) return;
        _ = AutoSaveSettingsAsync();
    }

    partial void OnSelectedWidgetWidthChanged(int value) => ScheduleWindowSizeAutoSave();
    partial void OnSelectedWidgetHeightChanged(int value) => ScheduleWindowSizeAutoSave();

    partial void OnPermanentFullScreenChanged(bool value)
    {
        if (_suppressSettingsAutoSave) return;
        if (value)
        {
            IsExpandedAppMode = true;
            PermanentFullScreenRequested?.Invoke(true);
        }
        else
        {
            PermanentFullScreenRequested?.Invoke(false);
            WindowSizeRequested?.Invoke(
                Math.Clamp(SelectedWidgetWidth, 680, 1800),
                Math.Clamp(SelectedWidgetHeight, 460, 1200));
        }
        _ = AutoSaveSettingsAsync();
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_suppressSettingsAutoSave) return;
        _startupService.SetEnabled(value);
    }

    partial void OnHistoricalLowOnlyChanged(bool value)
    {
        if (_suppressSettingsAutoSave) return;
        _ = AutoSaveSettingsAsync();
    }

    partial void OnSelectedMinDropPercentChanged(int value)
    {
        if (_suppressSettingsAutoSave) return;
        _ = AutoSaveSettingsAsync();
    }

    partial void OnManualBrowserCaptureChanged(bool value)
    {
        if (_suppressSettingsAutoSave) return;
        _ = AutoSaveSettingsAsync();
    }

    partial void OnSearchVerifiedStoresOnlyChanged(bool value)
    {
        if (_suppressSettingsAutoSave) return;
        _ = AutoSaveSettingsAsync();
    }

    private void ScheduleWindowSizeAutoSave()
    {
        if (_suppressSettingsAutoSave) return;
        _settingsSaveDebounceCts?.Cancel();
        _settingsSaveDebounceCts?.Dispose();
        var cts = new CancellationTokenSource();
        _settingsSaveDebounceCts = cts;
        _ = DebouncedWindowSizeAutoSaveAsync(cts.Token);
    }

    private async Task DebouncedWindowSizeAutoSaveAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(350, ct);
            if (ct.IsCancellationRequested) return;
            var w = Math.Clamp(SelectedWidgetWidth, 680, 1800);
            var h = Math.Clamp(SelectedWidgetHeight, 460, 1200);
            if (!PermanentFullScreen && SelectedWidgetWidth >= 680 && SelectedWidgetHeight >= 460)
            {
                WindowSizeRequested?.Invoke(w, h);
            }
            await AutoSaveSettingsAsync();
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer input
        }
    }

    private async Task AutoSaveSettingsAsync(bool reschedule = false)
    {
        var clampedW = Math.Clamp(SelectedWidgetWidth, 680, 1800);
        var clampedH = Math.Clamp(SelectedWidgetHeight, 460, 1200);
        var clampedScale = Math.Clamp(SelectedUiScaleLevel, 1, 5);
        var clampedChart = Math.Clamp((int)Math.Round(ChartHeight), 140, 680);
        var clampedSidebar = Math.Clamp((int)Math.Round(SidebarWidth), 190, 460);

        var updated = new AppSettings(
            SelectedIntervalHours,
            SelectedTheme,
            HistoricalLowOnly,
            SelectedRegion,
            ManualBrowserCapture,
            SelectedMaxResults,
            SelectedSortOption,
            SelectedMinDropPercent,
            clampedW,
            clampedH,
            PermanentFullScreen,
            SelectedDisplayCurrency,
            clampedScale,
            clampedChart,
            clampedSidebar,
            CurrentViewLayout,
            SelectedAccentPalette,
            SearchVerifiedStoresOnly,
            IsStorePagePreviewExpanded,
            Math.Clamp((int)Math.Round(StorePagePreviewHeight), 220, 1100),
            StorePagePreviewAspectRatio,
            StorePagePreviewZoomPercent,
            StorePagePreviewIdleMinutes,
            StorePagePreviewMuted);

        await _repo.SaveSettingsAsync(updated);
        if (reschedule)
        {
            _scheduler.Reschedule();
        }
    }

    public string ActiveViewPresetName => CurrentViewLayout.ActiveTierName;
    public bool IsMinimalPreset => ActiveViewPresetName == "Minimal";
    public bool IsStandardPreset => ActiveViewPresetName == "Standard";
    public bool IsAdvancedPreset => ActiveViewPresetName == "Advanced";
    public bool IsCustomPreset => ActiveViewPresetName == "Custom";

    public ViewLayoutPreferences CurrentViewLayout => new(
        ShowSidebarFilterBar,
        ShowSidebarPriorityBars,
        ShowBottomTotalFooter,
        ShowPriorityPicker,
        ShowTargetProgressBar,
        ShowItemNotes,
        ShowPriceStatsStrip,
        ShowTargetAlertBar,
        ShowGraphLegend,
        ShowDailyHistoryLog,
        ShowSidebarItemQuickActions,
        ShowPriceGraph,
        SelectedGraphTheme,
        ShowStorePagePreview);

    partial void OnShowSidebarFilterBarChanged(bool value) => OnViewLayoutToggleChanged();
    partial void OnShowSidebarPriorityBarsChanged(bool value) => OnViewLayoutToggleChanged();
    partial void OnShowBottomTotalFooterChanged(bool value) => OnViewLayoutToggleChanged();
    partial void OnShowPriorityPickerChanged(bool value) => OnViewLayoutToggleChanged();
    partial void OnShowTargetProgressBarChanged(bool value) => OnViewLayoutToggleChanged();
    partial void OnShowItemNotesChanged(bool value) => OnViewLayoutToggleChanged();
    partial void OnShowPriceStatsStripChanged(bool value) => OnViewLayoutToggleChanged();
    partial void OnShowTargetAlertBarChanged(bool value) => OnViewLayoutToggleChanged();
    partial void OnShowGraphLegendChanged(bool value) => OnViewLayoutToggleChanged();
    partial void OnShowDailyHistoryLogChanged(bool value) => OnViewLayoutToggleChanged();
    partial void OnShowSidebarItemQuickActionsChanged(bool value) => OnViewLayoutToggleChanged();
    partial void OnShowPriceGraphChanged(bool value) => OnViewLayoutToggleChanged();
    partial void OnShowStorePagePreviewChanged(bool value)
    {
        if (!value)
        {
            IsStorePagePreviewFullscreen = false;
            IsStorePreviewSettingsOpen = false;
        }

        OnViewLayoutToggleChanged();
    }

    partial void OnStorePagePreviewMutedChanged(bool value)
    {
        if (!_suppressSettingsAutoSave)
        {
            _ = SaveStorePagePreviewOptionsAsync();
        }
    }

    [RelayCommand]
    private void ToggleStorePagePreview()
    {
        IsStorePagePreviewExpanded = !IsStorePagePreviewExpanded;
        _ = SaveStorePagePreviewStateAsync();
    }

    [RelayCommand]
    private void ToggleStorePreviewSettings()
    {
        IsNotificationsOpen = false;
        IsOtherOptionsOpen = false;
        IsSettingsOpen = false;
        IsCustomizeViewOpen = false;
        IsSortMenuOpen = false;
        IsSearchSortMenuOpen = false;
        IsItemGroupsPopoverOpen = false;
        IsStorePreviewSettingsOpen = !IsStorePreviewSettingsOpen;
    }

    [RelayCommand]
    private void CloseStorePreviewSettings() => IsStorePreviewSettingsOpen = false;

    [RelayCommand]
    private void ToggleStorePagePreviewFullscreen()
    {
        if (!IsStorePagePreviewFullscreen)
        {
            IsNotificationsOpen = false;
            IsOtherOptionsOpen = false;
            IsSettingsOpen = false;
            IsCustomizeViewOpen = false;
            IsSortMenuOpen = false;
            IsSearchSortMenuOpen = false;
            IsItemGroupsPopoverOpen = false;
            IsStorePreviewSettingsOpen = false;
            if (!IsStorePagePreviewExpanded)
            {
                IsStorePagePreviewExpanded = true;
                _ = SaveStorePagePreviewStateAsync();
            }

            IsStorePagePreviewFullscreen = true;
        }
        else
        {
            IsStorePagePreviewFullscreen = false;
        }
    }

    [RelayCommand]
    private void ExitStorePagePreviewFullscreen() => IsStorePagePreviewFullscreen = false;

    [RelayCommand]
    private void SelectStorePreviewAspectRatio(string? ratio)
    {
        StorePagePreviewAspectRatio = ratio is "16:10" or "16:9" or "4:3" or "Full" ? ratio : "16:10";
        _ = SaveStorePagePreviewOptionsAsync();
    }

    [RelayCommand]
    private void SelectStorePreviewZoom(string? zoom)
    {
        if (int.TryParse(zoom, out var parsed))
        {
            StorePagePreviewZoomPercent = Math.Clamp(parsed, 50, 150);
            _ = SaveStorePagePreviewOptionsAsync();
        }
    }

    [RelayCommand]
    private void SelectStorePreviewIdleMinutes(string? mins)
    {
        if (int.TryParse(mins, out var parsed))
        {
            StorePagePreviewIdleMinutes = Math.Clamp(parsed, 0, 60);
            _ = SaveStorePagePreviewOptionsAsync();
        }
    }

    [RelayCommand]
    private void HideStorePagePreviewFromSettings()
    {
        ShowStorePagePreview = false;
        IsStorePreviewSettingsOpen = false;
        IsStorePagePreviewFullscreen = false;
    }

    public Task SaveStorePagePreviewStateAsync()
    {
        var clampedHeight = Math.Clamp((int)Math.Round(StorePagePreviewHeight), 220, 1100);
        StorePagePreviewHeight = clampedHeight;
        return _repo.SaveStorePagePreviewStateAsync(IsStorePagePreviewExpanded, clampedHeight);
    }

    public Task SaveStorePagePreviewOptionsAsync() =>
        _repo.SaveStorePagePreviewOptionsAsync(
            StorePagePreviewAspectRatio,
            Math.Clamp(StorePagePreviewZoomPercent, 50, 150),
            Math.Clamp(StorePagePreviewIdleMinutes, 0, 60),
            StorePagePreviewMuted);

    [RelayCommand]
    private void SelectGraphTheme(string? theme)
    {
        var normalized = theme is "Dark" or "Light" ? theme : "System";
        SelectedGraphTheme = normalized;
        OnViewLayoutToggleChanged();
        if (SelectedItem is not null)
        {
            _historyCts?.Cancel();
            _historyCts?.Dispose();
            _historyCts = new CancellationTokenSource();
            _ = LoadPriceHistorySafeAsync(SelectedItem, _historyCts.Token);
        }
    }

    private void OnViewLayoutToggleChanged()
    {
        OnPropertyChanged(nameof(ActiveViewPresetName));
        OnPropertyChanged(nameof(IsMinimalPreset));
        OnPropertyChanged(nameof(IsStandardPreset));
        OnPropertyChanged(nameof(IsAdvancedPreset));
        OnPropertyChanged(nameof(IsCustomPreset));
        if (!_suppressLayoutPersist)
        {
            _ = _repo.SaveViewLayoutAsync(CurrentViewLayout);
        }
    }

    private void ApplyViewLayoutState(ViewLayoutPreferences layout, bool persist)
    {
        _suppressLayoutPersist = true;
        try
        {
            ShowSidebarFilterBar = layout.ShowSidebarFilterBar;
            ShowSidebarPriorityBars = layout.ShowSidebarPriorityBars;
            ShowBottomTotalFooter = layout.ShowBottomTotalFooter;
            ShowPriorityPicker = layout.ShowPriorityPicker;
            ShowTargetProgressBar = layout.ShowTargetProgressBar;
            ShowItemNotes = layout.ShowItemNotes;
            ShowPriceStatsStrip = layout.ShowPriceStatsStrip;
            ShowTargetAlertBar = layout.ShowTargetAlertBar;
            ShowGraphLegend = layout.ShowGraphLegend;
            ShowDailyHistoryLog = layout.ShowDailyHistoryLog;
            ShowSidebarItemQuickActions = layout.ShowSidebarItemQuickActions;
            ShowPriceGraph = layout.ShowPriceGraph;
            SelectedGraphTheme = layout.GraphTheme is "Dark" or "Light" ? layout.GraphTheme : "System";
            ShowStorePagePreview = layout.ShowStorePagePreview;
        }
        finally
        {
            _suppressLayoutPersist = false;
        }

        OnPropertyChanged(nameof(ActiveViewPresetName));
        OnPropertyChanged(nameof(IsMinimalPreset));
        OnPropertyChanged(nameof(IsStandardPreset));
        OnPropertyChanged(nameof(IsAdvancedPreset));
        OnPropertyChanged(nameof(IsCustomPreset));

        if (persist)
        {
            _ = _repo.SaveViewLayoutAsync(layout);
        }
    }

    public IReadOnlyList<AccentPaletteInfo> AvailableAccentPalettes { get; } = AccentPaletteCatalog.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveLogoUri))]
    [NotifyPropertyChangedFor(nameof(ActiveAccentName))]
    private AccentPalette _selectedAccentPalette = AccentPalette.EmeraldTeal;

    public string ActiveLogoUri => AccentPaletteCatalog.Get(SelectedAccentPalette).IconPackUri;
    public string ActiveAccentName => AccentPaletteCatalog.Get(SelectedAccentPalette).Name;

    public event Action<AccentPalette>? AccentPaletteChanged;

    [RelayCommand]
    private async Task SelectAccentPaletteAsync(AccentPaletteInfo? info)
    {
        if (info is null) return;
        SelectedAccentPalette = info.Palette;
        AccentPaletteChanged?.Invoke(info.Palette);
        await _repo.SaveAccentPaletteAsync(info.Palette);
        if (SelectedItem is not null)
        {
            _historyCts?.Cancel();
            _historyCts?.Dispose();
            _historyCts = new CancellationTokenSource();
            _ = LoadPriceHistorySafeAsync(SelectedItem, _historyCts.Token);
        }
    }

    [ObservableProperty]
    private int _selectedIntervalHours = 24;

    [ObservableProperty]
    private int _selectedMaxResults = 5;

    [ObservableProperty]
    private int _selectedMinDropPercent;

    [ObservableProperty]
    private int _selectedWidgetWidth = 820;

    [ObservableProperty]
    private int _selectedWidgetHeight = 560;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UiScaleFactor))]
    [NotifyPropertyChangedFor(nameof(UiScaleLabel))]
    private int _selectedUiScaleLevel = 3;

    public double UiScaleFactor => SelectedUiScaleLevel switch
    {
        1 => 0.85,
        2 => 0.93,
        4 => 1.12,
        5 => 1.25,
        _ => 1.0
    };

    public string UiScaleLabel => SelectedUiScaleLevel switch
    {
        1 => "XS (85%)",
        2 => "Small (93%)",
        4 => "Large (112%)",
        5 => "XL (125%)",
        _ => "Default (100%)"
    };

    [ObservableProperty]
    private double _chartHeight = 210;

    [ObservableProperty]
    private double _sidebarWidth = 240;

    public event Action<double>? SidebarWidthLoaded;

    [ObservableProperty]
    private bool _isExpandedAppMode;

    [ObservableProperty]
    private bool _isWindowMaximized;

    [ObservableProperty]
    private bool _permanentFullScreen;

    [ObservableProperty]
    private string _selectedDisplayCurrency = "EUR";

    [ObservableProperty]
    private bool _isRefreshingAll;

    [ObservableProperty]
    private string? _refreshProgressText;

    [ObservableProperty]
    private bool _isHistoryTableExpanded;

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
    private bool _searchVerifiedStoresOnly;

    [ObservableProperty]
    private bool _hasItems;

    [ObservableProperty]
    private bool _hasMultipleHistoryPoints;

    [ObservableProperty]
    private WishlistSortOption _selectedSortOption = WishlistSortOption.RecentlyAdded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyOverlayOpen))]
    private bool _isSortMenuOpen;

    [ObservableProperty]
    private bool _isFavoritesExpanded = true;

    [ObservableProperty]
    private bool _hasFavorites;

    [ObservableProperty]
    private bool _hasGroups;

    [ObservableProperty]
    private bool _hasUngroupedItems;

    [ObservableProperty]
    private bool _isNewGroupOpen;

    [ObservableProperty]
    private string _newGroupName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyOverlayOpen))]
    private bool _isItemGroupsPopoverOpen;

    [ObservableProperty]
    private SearchSortOption _selectedSearchSortOption = SearchSortOption.Relevance;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyOverlayOpen))]
    private bool _isSearchSortMenuOpen;

    [ObservableProperty]
    private bool _isAddGraphSourceOpen;

    [ObservableProperty]
    private string _newGraphSourceUrl = string.Empty;

    [ObservableProperty]
    private bool _canUndo;

    [ObservableProperty]
    private string? _undoBannerText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyOverlayOpen))]
    private bool _isUndoBannerVisible;

    public string ActiveSortLabel => AvailableSortOptions
        .FirstOrDefault(o => o.Option == SelectedSortOption)?.Label ?? "Recently Added";

    public string ActiveSearchSortLabel => AvailableSearchSortOptions
        .FirstOrDefault(o => o.Option == SelectedSearchSortOption)?.Label ?? "Best Match";

    [ObservableProperty]
    private string _selectedLastCheckedText = string.Empty;

    [ObservableProperty]
    private ISeries[] _priceSeries = [];

    [ObservableProperty]
    private Axis[] _xAxes = [];

    [ObservableProperty]
    private Axis[] _yAxes = [];

    [ObservableProperty]
    private RectangularSection[] _chartSections = [];

    [ObservableProperty]
    private string _targetPriceInput = string.Empty;

    [ObservableProperty]
    private bool _isPlacingAlertOnGraph;

    [ObservableProperty]
    private string? _hoverAlertPriceText;

    [ObservableProperty]
    private string? _chartPeriodDeltaText;

    [ObservableProperty]
    private string _chartPeriodDeltaColor = "#10B981";

    [ObservableProperty]
    private string? _chartScrubReadoutText;

    [ObservableProperty]
    private bool _isChartZoomed;

    private IReadOnlyList<PricePoint> _filteredChartPoints = [];
    private string? _baseChartPeriodDeltaText;
    private string _baseChartPeriodDeltaColor = "#10B981";

    [ObservableProperty]
    private bool _isUpdateAvailable;

    [ObservableProperty]
    private string? _availableUpdateTag;

    [ObservableProperty]
    private string? _updateStatusText;

    [ObservableProperty]
    private bool _isDownloadingUpdate;

    [ObservableProperty]
    private double _updateDownloadProgress;

    [ObservableProperty]
    private string _updateProgressText = "0%";

    [ObservableProperty]
    private bool _isOwnerPreviewPanelVisible;

    [ObservableProperty]
    private bool _isOwnerPreviewEnabled = OwnerPreviewCredentialStore.HasSavedToken();

    [ObservableProperty]
    private string _ownerPreviewTokenInput = string.Empty;

    [ObservableProperty]
    private string? _ownerPreviewStatusText;

    [ObservableProperty]
    private bool _isVerifyingOwnerToken;

    private int _versionTapCount;

    [ObservableProperty]
    private string? _backupStatusText;

    [ObservableProperty]
    private string _listFilterText = string.Empty;

    [ObservableProperty]
    private bool _filterOnSaleOnly;

    [ObservableProperty]
    private string _formattedFullListTotal = "0,00 €";

    [ObservableProperty]
    private string _fullListCountLabel = "Total (0)";

    [ObservableProperty]
    private string _formattedTotalSavings = string.Empty;

    [ObservableProperty]
    private bool _hasTotalSavings;

    [ObservableProperty]
    private bool _isMultiSelectMode;

    [ObservableProperty]
    private int _multiSelectedCount;

    [ObservableProperty]
    private bool _hasMultiSelectedItems;

    [ObservableProperty]
    private int _multiSelectVersion;

    private readonly HashSet<long> _multiSelectedIds = [];

    [ObservableProperty]
    private TrackedItem? _duplicateMatchItem;

    [ObservableProperty]
    private string? _duplicateCandidateUrl;

    [ObservableProperty]
    private bool _hasDuplicateBanner;

    public bool IsItemMultiSelected(long itemId) => _multiSelectedIds.Contains(itemId);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSelectedItemTrueHistoricalLow))]
    private PriceStatsSummary? _selectedPriceStats;

    public bool IsSelectedItemTrueHistoricalLow =>
        SelectedPriceStats?.Verdict == DealVerdictKind.BestPriceEver;

    [ObservableProperty]
    private string _selectedChartRange = "All";

    [ObservableProperty]
    private string _selectedItemNotes = string.Empty;

    [ObservableProperty]
    private bool _isEditingSelectedTitle;

    [ObservableProperty]
    private string _editSelectedTitleText = string.Empty;

    public string CurrentAppVersionText => $"v{GetCurrentVersionTag()}";

    private static string GetCurrentVersionTag()
    {
        var asm = Assembly.GetExecutingAssembly();
        var infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Trim();
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            var plusIdx = infoVer.IndexOf('+');
            var clean = plusIdx > 0 ? infoVer[..plusIdx].Trim() : infoVer;
            if (!string.IsNullOrWhiteSpace(clean))
            {
                return clean.TrimStart('v', 'V');
            }
        }

        var v = asm.GetName().Version ?? new Version(1, 4, 1);
        return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
    }

    public string UnreadBadgeText => UnreadCount > 9 ? "9+" : UnreadCount.ToString(CultureInfo.InvariantCulture);

    partial void OnUnreadCountChanged(int value)
    {
        OnPropertyChanged(nameof(UnreadBadgeText));
        UnreadCountChanged?.Invoke(value);
    }

    partial void OnSelectedItemChanged(TrackedItem? value)
    {
        IsItemGroupsPopoverOpen = false;
        IsPlacingAlertOnGraph = false;
        IsEditingSelectedTitle = false;
        HoverAlertPriceText = null;
        SelectedItemNotes = value?.Notes ?? string.Empty;
        TargetPriceInput = value?.TargetPriceCents.HasValue == true
            ? (value.TargetPriceCents.Value / 100.0m).ToString("0.##", CultureInfo.InvariantCulture)
            : string.Empty;
        UpdateSelectedLastCheckedText(value);
        RebuildSelectedItemGroupToggles(value);
        _historyCts?.Cancel();
        _historyCts?.Dispose();
        _historyCts = new CancellationTokenSource();
        var ct = _historyCts.Token;
        _ = LoadPriceHistorySafeAsync(value, ct);
    }

    partial void OnSelectedSortOptionChanged(WishlistSortOption value)
    {
        OnPropertyChanged(nameof(ActiveSortLabel));
        RebuildSidebarCollections();
    }

    partial void OnListFilterTextChanged(string value)
    {
        _filterDebounceCts?.Cancel();
        _filterDebounceCts?.Dispose();
        var cts = new CancellationTokenSource();
        _filterDebounceCts = cts;
        _ = DebouncedRebuildSidebarAsync(cts.Token);
    }

    private async Task DebouncedRebuildSidebarAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(120, ct);
            if (!ct.IsCancellationRequested)
            {
                RebuildSidebarCollections();
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer keystroke
        }
    }

    [RelayCommand]
    private void ToggleHistoryTable()
    {
        IsHistoryTableExpanded = !IsHistoryTableExpanded;
    }

    [RelayCommand]
    private async Task ExportSelectedHistoryCsvAsync()
    {
        if (SelectedItem is null || _lastLoadedPrimaryHistory.Count == 0) return;

        var safeTitle = string.Join('_', SelectedItem.Title.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
        if (safeTitle.Length > 40) safeTitle = safeTitle[..40];

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export Item Price History (CSV)",
            Filter = "CSV File (*.csv)|*.csv",
            FileName = $"PriceHistory-{safeTitle}.csv"
        };

        if (dlg.ShowDialog() != true) return;

        var sb = new StringBuilder();
        sb.AppendLine("Date,Price,OriginalPrice,Currency");
        foreach (var pt in _lastLoadedPrimaryHistory)
        {
            var price = (pt.PriceCents / 100.0m).ToString("0.00", CultureInfo.InvariantCulture);
            var orig = pt.OriginalPriceCents.HasValue ? (pt.OriginalPriceCents.Value / 100.0m).ToString("0.00", CultureInfo.InvariantCulture) : string.Empty;
            sb.AppendLine($"{pt.RecordedDate:yyyy-MM-dd},{price},{orig},{SelectedItem.Currency}");
        }

        await File.WriteAllTextAsync(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
        UndoBannerText = $"Exported {_lastLoadedPrimaryHistory.Count} price points to CSV.";
        IsUndoBannerVisible = true;
    }

    [RelayCommand]
    private async Task ToggleMuteItemAsync(TrackedItem? item)
    {
        var target = item ?? SelectedItem;
        if (target is null) return;

        var oldMuted = target.IsMuted;
        var newMuted = !oldMuted;
        ApplyLocalItemUpdate(target.Id, i => i with { IsMuted = newMuted });
        await _repo.SetItemMutedAsync(target.Id, newMuted);

        PushUndo(
            newMuted ? $"Muted alerts on \"{ShortTitle(target.Title)}\"" : $"Unmuted alerts on \"{ShortTitle(target.Title)}\"",
            async () =>
            {
                await _repo.SetItemMutedAsync(target.Id, oldMuted);
                await LoadAsync();
            });
    }

    [RelayCommand]
    private void CancelRefreshAll()
    {
        _refreshAllCts?.Cancel();
    }

    partial void OnFilterOnSaleOnlyChanged(bool value)
    {
        RebuildSidebarCollections();
    }

    [RelayCommand]
    private void BeginEditSelectedTitle()
    {
        if (SelectedItem is null) return;
        EditSelectedTitleText = SelectedItem.Title;
        IsEditingSelectedTitle = true;
    }

    [RelayCommand]
    private void CancelEditSelectedTitle()
    {
        IsEditingSelectedTitle = false;
        EditSelectedTitleText = string.Empty;
    }

    [RelayCommand]
    private async Task CommitEditSelectedTitleAsync()
    {
        if (SelectedItem is null) return;
        var item = SelectedItem;
        var oldTitle = item.Title;
        var newTitle = EditSelectedTitleText.Trim();
        IsEditingSelectedTitle = false;

        if (string.IsNullOrWhiteSpace(newTitle) || string.Equals(oldTitle, newTitle, StringComparison.Ordinal))
        {
            return;
        }

        await _repo.SetItemTitleAsync(item.Id, newTitle);
        PushUndo($"Renamed \"{ShortTitle(oldTitle)}\"", async () =>
        {
            await _repo.SetItemTitleAsync(item.Id, oldTitle);
            await LoadAsync();
        });
        await LoadAsync();
    }

    [RelayCommand]
    private async Task SaveItemNotesAsync()
    {
        if (SelectedItem is null) return;
        var item = SelectedItem;
        var oldNotes = item.Notes;
        var newNotes = string.IsNullOrWhiteSpace(SelectedItemNotes) ? null : SelectedItemNotes.Trim();

        if (string.Equals(oldNotes, newNotes, StringComparison.Ordinal))
        {
            return;
        }

        await _repo.SetItemNotesAsync(item.Id, newNotes);
        PushUndo(newNotes is null ? $"Cleared note on \"{ShortTitle(item.Title)}\"" : $"Saved note on \"{ShortTitle(item.Title)}\"", async () =>
        {
            await _repo.SetItemNotesAsync(item.Id, oldNotes);
            await LoadAsync();
        });
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ExportGroupAsync(SidebarGroupViewModel? groupVm)
    {
        if (groupVm is null) return;

        var safeName = string.Join('_', groupVm.Name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "Group";

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = $"Export Group \"{groupVm.Name}\" (JSON)",
            Filter = "JSON Group Backup (*.json)|*.json",
            FileName = $"DiscountReminder-{safeName}.json"
        };

        if (dlg.ShowDialog() != true) return;

        var json = await BackupService.ExportJsonAsync(_repo, onlyGroupId: groupVm.GroupId);
        await File.WriteAllTextAsync(dlg.FileName, json, new UTF8Encoding(false));
        UndoBannerText = $"Exported group \"{groupVm.Name}\" ({groupVm.ItemCount} items).";
        IsUndoBannerVisible = true;
    }

    public void SelectAdjacentItem(int delta)
    {
        var visible = new List<TrackedItem>();
        var seen = new HashSet<long>();
        foreach (var f in FavoriteItems)
        {
            if (seen.Add(f.Id)) visible.Add(f);
        }
        foreach (var g in SidebarGroups)
        {
            if (!g.IsExpanded) continue;
            foreach (var gi in g.Items)
            {
                if (seen.Add(gi.Id)) visible.Add(gi);
            }
        }
        foreach (var u in UngroupedItems)
        {
            if (seen.Add(u.Id)) visible.Add(u);
        }

        if (visible.Count == 0) return;

        var idx = SelectedItem is null ? -1 : visible.FindIndex(i => i.Id == SelectedItem.Id);
        var nextIdx = idx < 0
            ? (delta > 0 ? 0 : visible.Count - 1)
            : (idx + delta + visible.Count) % visible.Count;

        SelectedItem = visible[nextIdx];
    }

    [RelayCommand]
    private void SelectChartRange(string? range)
    {
        if (string.IsNullOrWhiteSpace(range) || SelectedChartRange == range) return;
        SelectedChartRange = range;
        if (SelectedItem is not null)
        {
            _historyCts?.Cancel();
            _historyCts?.Dispose();
            _historyCts = new CancellationTokenSource();
            _ = LoadPriceHistorySafeAsync(SelectedItem, _historyCts.Token);
        }
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        Directory.CreateDirectory(AppLogger.LogsDirectory);
        Process.Start(new ProcessStartInfo(AppLogger.LogsDirectory) { UseShellExecute = true });
    }

    [RelayCommand]
    private void ReportUnsupportedStore()
    {
        var domain = string.Empty;
        var candidate = ProductSearchService.IsLikelyUrl(UrlInput)
            ? UrlInput.Trim()
            : SelectedItem?.Url?.Trim();

        if (!string.IsNullOrWhiteSpace(candidate))
        {
            var normalized = candidate.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? candidate
                : $"https://{candidate}";

            if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
            {
                domain = uri.Host;
            }
        }

        var title = string.IsNullOrWhiteSpace(domain)
            ? "Unsupported store request"
            : $"Unsupported store: {domain}";
        var body = $"Domain: {(string.IsNullOrWhiteSpace(domain) ? "(enter store domain)" : domain)}\nWishPal version: {CurrentAppVersionText}";
        var issueUrl = $"https://github.com/Riba007Z/WishPal/issues/new?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}";

        Process.Start(new ProcessStartInfo(issueUrl) { UseShellExecute = true });
    }

    [RelayCommand]
    private void OpenItemInBrowser(TrackedItem? item)
    {
        if (item is null || !Uri.TryCreate(item.Url, UriKind.Absolute, out _)) return;
        var target = _affiliateLinks.DecorateOutboundUrl(item.Url);
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    [RelayCommand]
    private void CopyItemUrl(TrackedItem? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Url)) return;
        try
        {
            System.Windows.Clipboard.SetText(item.Url);
            UndoBannerText = $"Copied URL for \"{ShortTitle(item.Title)}\"";
            IsUndoBannerVisible = true;
        }
        catch
        {
            // Ignore transient clipboard lock errors
        }
    }

    [RelayCommand]
    private async Task RefreshItemAsync(TrackedItem? item)
    {
        if (item is null || IsBusy) return;
        SelectedItem = item;
        await RefreshSelectedAsync();
    }

    [RelayCommand]
    private async Task DeleteItemAsync(TrackedItem? item)
    {
        if (item is null) return;
        SelectedItem = item;
        await RemoveSelectedAsync();
    }

    [RelayCommand]
    private void ToggleFilterOnSaleOnly()
    {
        FilterOnSaleOnly = !FilterOnSaleOnly;
    }

    public async Task SelectAndFocusItemByIdAsync(long itemId)
    {
        await LoadAsync();
        var match = Items.FirstOrDefault(i => i.Id == itemId);
        if (match is not null)
        {
            SelectedItem = match;
        }
        IsAddBarOpen = false;
        RequestShowFlyout?.Invoke();
    }

    partial void OnSelectedSearchSortOptionChanged(SearchSortOption value)
    {
        OnPropertyChanged(nameof(ActiveSearchSortLabel));
        ApplySearchResultsSort();
    }

    private void RebuildSelectedItemGroupToggles(TrackedItem? item)
    {
        SelectedItemGroupToggles.Clear();
        if (item is null) return;

        _cachedGroupMemberships.TryGetValue(item.Id, out var memberSet);
        foreach (var g in _cachedGroups)
        {
            var isMember = memberSet is not null && memberSet.Contains(g.Id);
            SelectedItemGroupToggles.Add(new GroupMembershipToggle(g.Id, g.Name, isMember));
        }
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

        var snapshot = await _repo.GetDashboardSnapshotAsync();
        var items = snapshot.Items;
        var groups = snapshot.Groups;
        var memberships = snapshot.Memberships;
        var settings = snapshot.Settings;
        _cachedGroups = groups;
        _cachedGroupMemberships = memberships;

        if (!IsSettingsOpen && !IsCustomizeViewOpen)
        {
            _suppressSettingsAutoSave = true;
            try
            {
                SelectedIntervalHours = settings.CheckIntervalHours;
                SelectedMaxResults = settings.MaxResultsCount;
                SelectedMinDropPercent = settings.MinDropPercent;
                SelectedWidgetWidth = settings.WidgetWidth;
                SelectedWidgetHeight = settings.WidgetHeight;
                PermanentFullScreen = settings.PermanentFullScreen;
                SelectedDisplayCurrency = settings.DisplayCurrency;
                SelectedUiScaleLevel = Math.Clamp(settings.UiScaleLevel, 1, 5);
                ChartHeight = Math.Clamp(settings.ChartHeight, 140, 680);
                SidebarWidth = Math.Clamp(settings.SidebarWidth, 190, 460);
                IsStorePagePreviewExpanded = settings.StorePagePreviewExpanded;
                StorePagePreviewHeight = Math.Clamp(settings.StorePagePreviewHeight, 220, 1100);
                StorePagePreviewAspectRatio = settings.StorePagePreviewAspectRatio is "16:10" or "16:9" or "4:3" or "Full" ? settings.StorePagePreviewAspectRatio : "16:10";
                StorePagePreviewZoomPercent = Math.Clamp(settings.StorePagePreviewZoomPercent, 50, 150);
                StorePagePreviewIdleMinutes = Math.Clamp(settings.StorePagePreviewIdleMinutes, 0, 60);
                StorePagePreviewMuted = settings.StorePagePreviewMuted;
                SidebarWidthLoaded?.Invoke(SidebarWidth);
                ApplyViewLayoutState(settings.EffectiveViewLayout, persist: false);
                SelectedRegion = settings.RegionCode;
                SelectedTheme = settings.Theme;
                SelectedAccentPalette = settings.AccentPalette;
                AccentPaletteChanged?.Invoke(settings.AccentPalette);
                HistoricalLowOnly = settings.HistoricalLowOnly;
                ManualBrowserCapture = settings.ManualBrowserCapture;
                SearchVerifiedStoresOnly = settings.SearchVerifiedStoresOnly;
                StartWithWindows = _startupService.IsEnabled();
            }
            finally
            {
                _suppressSettingsAutoSave = false;
            }
        }

        if (SelectedSortOption != settings.SortOption)
        {
            SelectedSortOption = settings.SortOption;
        }

        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        RebuildSidebarCollections();

        HasItems = Items.Count > 0;
        if (!HasItems)
        {
            IsAddBarOpen = true;
            SelectedItem = null;
        }
        else
        {
            SelectedItem = Items.FirstOrDefault(i => i.Id == previousSelectedId) ?? Items[0];
            RebuildSelectedItemGroupToggles(SelectedItem);
        }

        Notifications.Clear();
        foreach (var n in snapshot.Notifications)
        {
            Notifications.Add(n);
        }
        UnreadCount = snapshot.UnreadCount;
    }

    [RelayCommand]
    private void ToggleAddBar()
    {
        IsAddBarOpen = !IsAddBarOpen;
        StatusError = null;
        HasDuplicateBanner = false;
        DuplicateMatchItem = null;
        DuplicateCandidateUrl = null;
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
        HasDuplicateBanner = false;
        DuplicateMatchItem = null;
        DuplicateCandidateUrl = null;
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

                var retailTask = _searchService.SearchByNameAsync(input, SelectedCategory, SelectedMaxResults, SearchVerifiedStoresOnly);
                var usedTask = _searchService.SearchUsedByNameAsync(input, SelectedMaxResults);
                await Task.WhenAll(retailTask, usedTask);

                var matches = await retailTask;
                var usedMatches = await usedTask;

                _rawRetailSearchResults = matches.ToList();
                _rawUsedSearchResults = usedMatches.ToList();
                ApplySearchResultsSort();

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
    private void OpenSearchCandidateUrl(ProductSearchCandidate? candidate)
    {
        if (candidate is null || string.IsNullOrWhiteSpace(candidate.Url))
        {
            return;
        }

        if (Uri.TryCreate(candidate.Url.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            var outbound = _affiliateLinks.DecorateOutboundUrl(uri.AbsoluteUri);
            Process.Start(new ProcessStartInfo(outbound) { UseShellExecute = true });
        }
    }

    [RelayCommand]
    private void CopySearchCandidateUrl(ProductSearchCandidate? candidate)
    {
        if (candidate is null || string.IsNullOrWhiteSpace(candidate.Url))
        {
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(candidate.Url.Trim());
            BusyStatusText = "Copied product URL to clipboard.";
        }
        catch
        {
            // Ignore transient clipboard lock errors
        }
    }

    [RelayCommand]
    private async Task SelectSearchResultAsync(ProductSearchCandidate? candidate)
    {
        if (candidate is null || IsBusy)
        {
            return;
        }

        StatusError = null;
        HasDuplicateBanner = false;
        DuplicateMatchItem = null;
        DuplicateCandidateUrl = null;
        CanOpenBrowserCapture = false;
        _pendingBrowserCaptureUrl = candidate.Url;
        IsBusy = true;
        BusyStatusText = "Adding selected product...";
        try
        {
            SearchResults.Clear();
            UsedSearchResults.Clear();
            UsedMarketplaceLinks.Clear();
            HasSearchResults = false;
            // Keep the user's searched product name intact in UrlInput
            await TrackUrlCoreAsync(candidate.Url, clearUrlInputOnSuccess: false);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task TrackUrlCoreAsync(string url, bool clearUrlInputOnSuccess = true)
    {
        _pendingBrowserCaptureUrl = url;
        var result = await _priceCheckService.AddItemAsync(url, SelectedCategory);
        if (result.IsDuplicate && result.Item is not null)
        {
            DuplicateMatchItem = Items.FirstOrDefault(i => i.Id == result.Item.Id) ?? result.Item;
            DuplicateCandidateUrl = url;
            HasDuplicateBanner = true;
            StatusError = result.ErrorMessage;
            SelectedItem = Items.FirstOrDefault(i => i.Id == result.Item.Id) ?? SelectedItem;
            return;
        }

        HasDuplicateBanner = false;
        DuplicateMatchItem = null;
        DuplicateCandidateUrl = null;

        if (!result.IsSuccess || result.Item is null)
        {
            StatusError = result.ErrorMessage ?? "Could not add item.";
            CanOpenBrowserCapture = true;
            return;
        }

        _pendingBrowserCaptureUrl = null;
        if (clearUrlInputOnSuccess)
        {
            UrlInput = string.Empty;
        }
        IsAddBarOpen = false;
        await LoadAsync();
        SelectedItem = Items.FirstOrDefault(i => i.Id == result.Item.Id) ?? SelectedItem;
    }

    [RelayCommand]
    private async Task OpenBrowserCaptureAsync(string? explicitUrl)
    {
        var targetUrl = !string.IsNullOrWhiteSpace(explicitUrl)
            ? explicitUrl
            : (!string.IsNullOrWhiteSpace(_pendingBrowserCaptureUrl) ? _pendingBrowserCaptureUrl : UrlInput);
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
        if (IsBusy || IsRefreshingAll || Items.Count == 0)
        {
            return;
        }

        StatusError = null;
        IsRefreshingAll = true;
        RefreshProgressText = $"Checking 0/{Items.Count}...";
        _refreshAllCts?.Dispose();
        _refreshAllCts = new CancellationTokenSource();

        var progress = new Progress<RefreshProgress>(p =>
        {
            RefreshProgressText = $"Checking {p.Completed}/{p.Total}...";
        });

        try
        {
            await _priceCheckService.CheckDueItemsAsync(
                forceAll: true,
                delayBetweenItems: TimeSpan.FromSeconds(1.5),
                ct: _refreshAllCts.Token,
                progress: progress);
            await LoadAsync();
        }
        catch (OperationCanceledException)
        {
            await LoadAsync();
        }
        finally
        {
            IsRefreshingAll = false;
            RefreshProgressText = null;
        }
    }

    [RelayCommand]
    private async Task RemoveSelectedAsync()
    {
        if (SelectedItem is null)
        {
            return;
        }

        var item = SelectedItem;
        var history = await _repo.GetPriceHistoryAsync(item.Id);
        var sources = await _repo.GetItemSourcesAsync(item.Id);
        var sourceHistories = new Dictionary<long, IReadOnlyList<SourcePricePoint>>();
        foreach (var src in sources)
        {
            sourceHistories[src.Id] = await _repo.GetSourcePriceHistoryAsync(src.Id);
        }

        var groupIds = _cachedGroupMemberships.TryGetValue(item.Id, out var set)
            ? set.ToList()
            : [];

        await _repo.DeleteItemAsync(item.Id);

        PushUndo($"Deleted \"{ShortTitle(item.Title)}\"", async () =>
        {
            var restoredId = await _repo.InsertItemAsync(item with { Id = 0 });
            if (item.IsFavorite)
            {
                await _repo.SetItemFavoriteAsync(restoredId, true);
            }

            if (item.TargetPriceCents.HasValue && item.TargetPriceCents.Value > 0)
            {
                await _repo.SetItemTargetPriceAsync(restoredId, item.TargetPriceCents.Value);
            }

            if (item.Priority is >= 1 and <= 5)
            {
                await _repo.SetItemPriorityAsync(restoredId, item.Priority);
            }

            if (!string.IsNullOrWhiteSpace(item.Notes))
            {
                await _repo.SetItemNotesAsync(restoredId, item.Notes);
            }

            foreach (var h in history)
            {
                await _repo.UpsertDailyPriceAsync(restoredId, h.RecordedDate, h.PriceCents, h.OriginalPriceCents, h.RecordedUtc);
            }

            foreach (var src in sources)
            {
                var restoredSrc = await _repo.AddOrUpdateItemSourceAsync(
                    restoredId,
                    src.SourceName,
                    src.Url,
                    src.ColorHex,
                    src.Currency,
                    src.CurrentPriceCents,
                    src.LastCheckedUtc ?? src.CreatedUtc);

                if (sourceHistories.TryGetValue(src.Id, out var pts))
                {
                    foreach (var pt in pts)
                    {
                        await _repo.UpsertSourceDailyPriceAsync(restoredSrc.Id, pt.RecordedDate, pt.PriceCents, pt.RecordedUtc);
                    }
                }
            }

            foreach (var gid in groupIds)
            {
                await _repo.SetItemGroupMembershipAsync(restoredId, gid, true);
            }

            await LoadAsync();
            SelectedItem = Items.FirstOrDefault(i => i.Id == restoredId) ?? SelectedItem;
        });

        await LoadAsync();
    }

    [RelayCommand]
    private void OpenSelectedInBrowser()
    {
        if (SelectedItem is null || !Uri.TryCreate(SelectedItem.Url, UriKind.Absolute, out _))
        {
            return;
        }

        var target = _affiliateLinks.DecorateOutboundUrl(SelectedItem.Url);
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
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
        IsStorePreviewSettingsOpen = false;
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
            var finalUrl = _affiliateLinks.DecorateOutboundUrl(uri.AbsoluteUri);
            Process.Start(new ProcessStartInfo(finalUrl) { UseShellExecute = true });
        }
    }

    [RelayCommand]
    private void ToggleNotifications()
    {
        IsSettingsOpen = false;
        IsOtherOptionsOpen = false;
        IsStorePreviewSettingsOpen = false;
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
    private void TogglePlaceAlertOnGraph()
    {
        IsPlacingAlertOnGraph = !IsPlacingAlertOnGraph;
        if (!IsPlacingAlertOnGraph)
        {
            HoverAlertPriceText = null;
        }
    }

    [RelayCommand]
    private async Task SetTargetPriceFromInputAsync()
    {
        if (SelectedItem is null) return;

        if (string.IsNullOrWhiteSpace(TargetPriceInput))
        {
            await ClearTargetPriceAsync();
            return;
        }

        var cents = UniversalShopProvider.TryParseFlexiblePriceToCents(TargetPriceInput);
        if (!cents.HasValue || cents.Value <= 0)
        {
            StatusError = "Enter a valid target price (e.g. 65 or 65.50).";
            return;
        }

        StatusError = null;
        await SaveTargetPriceWithUndoAsync(SelectedItem, cents.Value);
    }

    [RelayCommand]
    private async Task ClearTargetPriceAsync()
    {
        if (SelectedItem is null || !SelectedItem.TargetPriceCents.HasValue) return;
        await SaveTargetPriceWithUndoAsync(SelectedItem, null);
    }

    public void PreviewTargetLineOnChart(double priceEur)
    {
        if (SelectedItem is null || double.IsNaN(priceEur) || double.IsInfinity(priceEur) || priceEur <= 0)
        {
            return;
        }

        var snappedCents = SnapPriceEurToCents(priceEur);
        var formatted = CurrencyFormatter.FormatCents(snappedCents, SelectedItem.Currency);
        HoverAlertPriceText = $"Alert ≤ {formatted}";
        ChartSections = BuildTargetPriceSections(snappedCents, SelectedItem.Currency);
    }

    public async Task CommitTargetPriceFromChartAsync(double priceEur)
    {
        if (SelectedItem is null || double.IsNaN(priceEur) || double.IsInfinity(priceEur) || priceEur <= 0)
        {
            return;
        }

        var snappedCents = SnapPriceEurToCents(priceEur);
        IsPlacingAlertOnGraph = false;
        HoverAlertPriceText = null;
        await SaveTargetPriceWithUndoAsync(SelectedItem, snappedCents);
    }

    private async Task SaveTargetPriceWithUndoAsync(TrackedItem item, int? newTargetCents)
    {
        var oldTargetCents = item.TargetPriceCents;
        if (oldTargetCents == newTargetCents)
        {
            ChartSections = BuildTargetPriceSections(newTargetCents, item.Currency);
            return;
        }

        await _repo.SetItemTargetPriceAsync(item.Id, newTargetCents);
        var desc = newTargetCents.HasValue
            ? $"Alert set ≤ {CurrencyFormatter.FormatCents(newTargetCents, item.Currency)}"
            : $"Cleared alert on \"{ShortTitle(item.Title)}\"";

        PushUndo(desc, async () =>
        {
            await _repo.SetItemTargetPriceAsync(item.Id, oldTargetCents);
            await LoadAsync();
        });

        await LoadAsync();
    }

    private static int SnapPriceEurToCents(double priceEur)
    {
        if (priceEur < 10.0)
        {
            return Math.Max(1, (int)Math.Round(priceEur * 100.0));
        }

        // Snap to clean 0.50 increments like trading platforms
        var snapped = Math.Round(priceEur * 2.0, MidpointRounding.AwayFromZero) / 2.0;
        return Math.Max(50, (int)Math.Round(snapped * 100.0));
    }

    private static RectangularSection[] BuildTargetPriceSections(int? targetCents, string currency)
    {
        if (!targetCents.HasValue || targetCents.Value <= 0)
        {
            return [];
        }

        var yVal = Math.Round(targetCents.Value / 100.0, 2);
        var amber = new SKColor(245, 158, 11);

        return
        [
            new RectangularSection
            {
                Yi = yVal,
                Yj = yVal,
                Stroke = new SolidColorPaint(amber, 2f)
                {
                    PathEffect = new DashEffect([6f, 4f])
                },
                Label = $"🎯 Alert ≤ {CurrencyFormatter.FormatCents(targetCents, currency)}",
                LabelPaint = new SolidColorPaint(amber),
                LabelSize = 11
            }
        ];
    }

    public async Task CheckForUpdatesSilentAsync()
    {
        await CheckForUpdatesCoreAsync(silent: true);
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        await CheckForUpdatesCoreAsync(silent: false);
    }

    [RelayCommand]
    private void TapVersionLabel()
    {
        if (IsOwnerPreviewEnabled)
        {
            IsOwnerPreviewPanelVisible = !IsOwnerPreviewPanelVisible;
            return;
        }

        _versionTapCount++;
        if (_versionTapCount >= 5)
        {
            _versionTapCount = 0;
            IsOwnerPreviewPanelVisible = true;
            OwnerPreviewStatusText ??= "Enter a GitHub token with maintainer/push access to Riba007Z/WishPal.";
        }
    }

    [RelayCommand]
    private void CloseOwnerPreviewPanel()
    {
        IsOwnerPreviewPanelVisible = false;
    }

    [RelayCommand]
    private async Task EnableOwnerPreviewAsync()
    {
        var token = OwnerPreviewTokenInput?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(token))
        {
            OwnerPreviewStatusText = "Paste a GitHub Personal Access Token first.";
            return;
        }

        IsVerifyingOwnerToken = true;
        OwnerPreviewStatusText = "Verifying maintainer permissions on GitHub...";
        try
        {
            var isMaintainer = await _updateService.VerifyRepoMaintainerAsync(token);
            if (!isMaintainer)
            {
                OwnerPreviewStatusText = "Access denied: token must belong to a WishPal repo owner/collaborator.";
                return;
            }

            OwnerPreviewCredentialStore.SaveToken(token);
            OwnerPreviewTokenInput = string.Empty;
            IsOwnerPreviewEnabled = true;
            OwnerPreviewStatusText = "Owner preview channel active (verified collaborator).";
            await CheckForUpdatesAsync();
        }
        finally
        {
            IsVerifyingOwnerToken = false;
        }
    }

    [RelayCommand]
    private void DisableOwnerPreview()
    {
        OwnerPreviewCredentialStore.ClearToken();
        IsOwnerPreviewEnabled = false;
        IsUpdateAvailable = false;
        _latestUpdate = null;
        OwnerPreviewStatusText = "Switched back to public stable releases.";
        UpdateStatusText = null;
    }

    private async Task CheckForUpdatesCoreAsync(bool silent)
    {
        if (!silent)
        {
            UpdateStatusText = IsOwnerPreviewEnabled
                ? "Checking owner preview & draft releases..."
                : "Checking GitHub Releases...";
        }

        var current = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 4, 1);
        var currentTag = GetCurrentVersionTag();
        var ownerToken = IsOwnerPreviewEnabled ? OwnerPreviewCredentialStore.LoadToken() : null;
        var usePreviewChannel = IsOwnerPreviewEnabled && !string.IsNullOrWhiteSpace(ownerToken);

        var result = await _updateService.CheckForUpdateAsync(
            current,
            includeOwnerPreviews: usePreviewChannel,
            githubToken: ownerToken,
            currentVersionTag: currentTag);

        if (result is null)
        {
            if (!silent)
            {
                UpdateStatusText = usePreviewChannel
                    ? "Could not reach GitHub or owner token was rejected."
                    : "Could not reach GitHub Releases.";
            }
            return;
        }

        _latestUpdate = result;
        IsUpdateAvailable = result.IsUpdateAvailable;
        AvailableUpdateTag = result.LatestTag;

        if (!silent)
        {
            if (result.IsUpdateAvailable)
            {
                UpdateStatusText = result.IsPrereleaseOrDraft
                    ? $"Preview {result.LatestTag} is available!"
                    : $"New version {result.LatestTag} is available!";
            }
            else
            {
                UpdateStatusText = $"You're up to date ({CurrentAppVersionText}).";
            }
        }
    }

    [RelayCommand]
    private async Task InstallUpdateAsync()
    {
        if (_latestUpdate is null || !_latestUpdate.IsUpdateAvailable || IsDownloadingUpdate)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_latestUpdate.InstallerDownloadUrl) && string.IsNullOrWhiteSpace(_latestUpdate.ApiAssetUrl))
        {
            Process.Start(new ProcessStartInfo(_latestUpdate.ReleaseUrl) { UseShellExecute = true });
            return;
        }

        IsDownloadingUpdate = true;
        UpdateDownloadProgress = 0;
        UpdateProgressText = "0%";
        UpdateStatusText = $"Downloading {_latestUpdate.LatestTag}...";
        try
        {
            var progress = new Progress<double>(pct =>
            {
                UpdateDownloadProgress = pct;
                UpdateProgressText = $"{(int)Math.Round(pct)}%";
                UpdateStatusText = pct >= 100
                    ? $"Installing {_latestUpdate.LatestTag} silently..."
                    : $"Downloading {_latestUpdate.LatestTag}... {(int)Math.Round(pct)}%";
            });

            var ownerToken = IsOwnerPreviewEnabled ? OwnerPreviewCredentialStore.LoadToken() : null;
            var path = await _updateService.DownloadInstallerAsync(
                _latestUpdate.InstallerDownloadUrl ?? string.Empty,
                _latestUpdate.InstallerFileName ?? $"WishPal-Setup-{_latestUpdate.LatestTag}.exe",
                progress,
                githubToken: ownerToken,
                apiAssetUrl: _latestUpdate.ApiAssetUrl);

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                UpdateStatusText = "Download failed — opening GitHub Releases...";
                Process.Start(new ProcessStartInfo(_latestUpdate.ReleaseUrl) { UseShellExecute = true });
                return;
            }

            UpdateDownloadProgress = 100;
            UpdateProgressText = "Installing...";
            UpdateStatusText = $"Installing {_latestUpdate.LatestTag} and restarting...";

            // Run Inno Setup silently with no wizard prompts; it will close this app, upgrade in place, and relaunch.
            Process.Start(new ProcessStartInfo(path)
            {
                Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /FORCECLOSEAPPLICATIONS",
                UseShellExecute = true
            });

            await Task.Delay(400);
            System.Windows.Application.Current?.Shutdown();
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }

    [RelayCommand]
    private async Task ExportJsonBackupAsync()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export Full Backup (JSON)",
            Filter = "JSON Backup (*.json)|*.json",
            FileName = $"DiscountReminder-Backup-{DateTime.Now:yyyy-MM-dd}.json"
        };

        if (dlg.ShowDialog() != true) return;

        var json = await BackupService.ExportJsonAsync(_repo);
        await File.WriteAllTextAsync(dlg.FileName, json, new UTF8Encoding(false));
        BackupStatusText = $"Exported full backup ({Items.Count} items).";
    }

    [RelayCommand]
    private async Task ExportCsvAsync()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export My List (CSV)",
            Filter = "CSV Spreadsheet (*.csv)|*.csv",
            FileName = $"DiscountReminder-MyList-{DateTime.Now:yyyy-MM-dd}.csv"
        };

        if (dlg.ShowDialog() != true) return;

        var csv = await BackupService.ExportCsvAsync(_repo);
        await File.WriteAllTextAsync(dlg.FileName, csv, new UTF8Encoding(true));
        BackupStatusText = $"Exported CSV ({Items.Count} items).";
    }

    [RelayCommand]
    private async Task ImportJsonBackupAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import Backup (JSON)",
            Filter = "JSON Backup (*.json)|*.json"
        };

        if (dlg.ShowDialog() != true) return;

        try
        {
            var json = await File.ReadAllTextAsync(dlg.FileName);
            var res = await BackupService.ImportJsonAsync(_repo, json);
            BackupStatusText = $"Imported {res.ImportedItems} new items ({res.UpdatedExisting} merged, {res.ImportedGroups} groups).";
            await LoadAsync();
        }
        catch (Exception ex)
        {
            BackupStatusText = $"Import failed: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ToggleSettings()
    {
        IsNotificationsOpen = false;
        IsOtherOptionsOpen = false;
        IsCustomizeViewOpen = false;
        IsStorePreviewSettingsOpen = false;
        IsSettingsOpen = !IsSettingsOpen;
    }

    [RelayCommand]
    private void ToggleCustomizeView()
    {
        IsNotificationsOpen = false;
        IsOtherOptionsOpen = false;
        IsSettingsOpen = false;
        IsStorePreviewSettingsOpen = false;
        IsCustomizeViewOpen = !IsCustomizeViewOpen;
    }

    [RelayCommand]
    private void ApplyViewPreset(string? presetName)
    {
        var preset = presetName switch
        {
            "Minimal" => ViewLayoutPreferences.Minimal,
            "Standard" => ViewLayoutPreferences.Standard,
            "Advanced" => ViewLayoutPreferences.Advanced,
            _ => ViewLayoutPreferences.Advanced
        };

        ApplyViewLayoutState(preset, persist: true);
    }

    [RelayCommand]
    private void ToggleExpandedAppMode()
    {
        IsExpandedAppMode = !IsExpandedAppMode;
        ExpandedModeChanged?.Invoke(IsExpandedAppMode);
    }

    [RelayCommand]
    private void ApplyWindowSizePreset(string? preset)
    {
        switch (preset)
        {
            case "Compact":
                PermanentFullScreen = false;
                SelectedWidgetWidth = 820;
                SelectedWidgetHeight = 560;
                break;
            case "Wide":
                PermanentFullScreen = false;
                SelectedWidgetWidth = 1040;
                SelectedWidgetHeight = 660;
                break;
            case "Large":
                PermanentFullScreen = false;
                SelectedWidgetWidth = 1220;
                SelectedWidgetHeight = 760;
                break;
            case "FullScreen":
                PermanentFullScreen = true;
                IsExpandedAppMode = true;
                PermanentFullScreenRequested?.Invoke(true);
                return;
            default:
                return;
        }

        PermanentFullScreenRequested?.Invoke(false);
        WindowSizeRequested?.Invoke(SelectedWidgetWidth, SelectedWidgetHeight);
    }

    public async Task SaveMouseResizedDimensionsAsync(int width, int height)
    {
        var clampedW = Math.Clamp(width, 680, 1800);
        var clampedH = Math.Clamp(height, 460, 1200);
        _suppressSettingsAutoSave = true;
        try
        {
            SelectedWidgetWidth = clampedW;
            SelectedWidgetHeight = clampedH;
        }
        finally
        {
            _suppressSettingsAutoSave = false;
        }
        await _repo.SaveWindowSizeAsync(clampedW, clampedH);
    }

    public async Task SaveLayoutSizesAsync(int chartHeight, int sidebarWidth)
    {
        var clampedChart = Math.Clamp(chartHeight, 140, 680);
        var clampedSidebar = Math.Clamp(sidebarWidth, 190, 460);
        ChartHeight = clampedChart;
        SidebarWidth = clampedSidebar;
        await _repo.SaveLayoutSizesAsync(clampedChart, clampedSidebar);
    }

    public async Task StepUiScaleAsync(int delta)
    {
        var next = Math.Clamp(SelectedUiScaleLevel + delta, 1, 5);
        if (next == SelectedUiScaleLevel) return;
        SelectedUiScaleLevel = next;
        await PersistUiScaleOnlyAsync();
    }

    public async Task ResetUiScaleAsync()
    {
        if (SelectedUiScaleLevel == 3) return;
        SelectedUiScaleLevel = 3;
        await PersistUiScaleOnlyAsync();
    }

    private async Task PersistUiScaleOnlyAsync()
    {
        var current = await _repo.GetSettingsAsync();
        await _repo.SaveSettingsAsync(current with { UiScaleLevel = SelectedUiScaleLevel });
        UndoBannerText = $"Text & UI size: {UiScaleLabel}";
        IsUndoBannerVisible = true;
    }

    [RelayCommand]
    private async Task AddDuplicateToGraphAsync()
    {
        if (DuplicateMatchItem is null || string.IsNullOrWhiteSpace(DuplicateCandidateUrl)) return;
        var targetItem = DuplicateMatchItem;
        var candidateUrl = DuplicateCandidateUrl;
        HasDuplicateBanner = false;
        DuplicateMatchItem = null;
        DuplicateCandidateUrl = null;
        StatusError = null;

        IsBusy = true;
        BusyStatusText = "Adding store to existing price graph...";
        try
        {
            var added = await _priceCheckService.AddItemGraphSourceAsync(targetItem.Id, null, candidateUrl);
            SelectedItem = Items.FirstOrDefault(i => i.Id == targetItem.Id) ?? targetItem;
            IsAddBarOpen = false;
            if (added is not null)
            {
                await LoadPriceHistoryAsync(SelectedItem, CancellationToken.None);
                UndoBannerText = $"Added {added.SourceName} to \"{ShortTitle(targetItem.Title)}\" graph.";
                IsUndoBannerVisible = true;
            }
            else
            {
                StatusError = "Could not add that store URL to the existing graph.";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenDuplicateItem()
    {
        if (DuplicateMatchItem is not null)
        {
            SelectedItem = Items.FirstOrDefault(i => i.Id == DuplicateMatchItem.Id) ?? DuplicateMatchItem;
        }

        HasDuplicateBanner = false;
        DuplicateMatchItem = null;
        DuplicateCandidateUrl = null;
        StatusError = null;
        IsAddBarOpen = false;
    }

    [RelayCommand]
    private void DismissDuplicateBanner()
    {
        HasDuplicateBanner = false;
        DuplicateMatchItem = null;
        DuplicateCandidateUrl = null;
    }

    [RelayCommand]
    private void ToggleMultiSelectMode()
    {
        IsMultiSelectMode = !IsMultiSelectMode;
        if (!IsMultiSelectMode)
        {
            _multiSelectedIds.Clear();
            SyncMultiSelectState();
        }
    }

    public void ToggleItemMultiSelect(TrackedItem? item)
    {
        if (item is null) return;
        if (!IsMultiSelectMode)
        {
            IsMultiSelectMode = true;
        }

        if (!_multiSelectedIds.Add(item.Id))
        {
            _multiSelectedIds.Remove(item.Id);
        }

        SyncMultiSelectState();
    }

    [RelayCommand]
    private void SelectAllVisible()
    {
        IsMultiSelectMode = true;
        foreach (var item in FavoriteItems.Concat(SidebarGroups.SelectMany(g => g.Items)).Concat(UngroupedItems))
        {
            _multiSelectedIds.Add(item.Id);
        }

        SyncMultiSelectState();
    }

    [RelayCommand]
    private void ClearMultiSelection()
    {
        _multiSelectedIds.Clear();
        IsMultiSelectMode = false;
        SyncMultiSelectState();
    }

    private void SyncMultiSelectState()
    {
        MultiSelectedCount = _multiSelectedIds.Count;
        HasMultiSelectedItems = _multiSelectedIds.Count > 0;
        MultiSelectVersion++;
    }

    [RelayCommand]
    private async Task BulkMoveToGroupAsync(SidebarGroupViewModel? groupVm)
    {
        if (groupVm is null || _multiSelectedIds.Count == 0) return;
        var ids = _multiSelectedIds.ToList();
        var addedIds = new List<long>();

        foreach (var id in ids)
        {
            var already = _cachedGroupMemberships.TryGetValue(id, out var set) && set.Contains(groupVm.GroupId);
            if (!already)
            {
                await _repo.SetItemGroupMembershipAsync(id, groupVm.GroupId, true);
                addedIds.Add(id);
            }
        }

        if (addedIds.Count > 0)
        {
            PushUndo($"Added {addedIds.Count} item(s) to {groupVm.Name}", async () =>
            {
                foreach (var id in addedIds)
                {
                    await _repo.SetItemGroupMembershipAsync(id, groupVm.GroupId, false);
                }
                await LoadAsync();
            });
        }

        ClearMultiSelection();
        await LoadAsync();
    }

    [RelayCommand]
    private async Task BulkSetPriorityAsync(string? levelText)
    {
        if (_multiSelectedIds.Count == 0 || !int.TryParse(levelText, out var level)) return;
        var clamped = Math.Clamp(level, 0, 5);
        var snapshot = Items
            .Where(i => _multiSelectedIds.Contains(i.Id))
            .Select(i => (i.Id, OldPriority: i.Priority))
            .ToList();

        foreach (var entry in snapshot)
        {
            await _repo.SetItemPriorityAsync(entry.Id, clamped);
        }

        PushUndo($"Set priority {clamped}/5 on {snapshot.Count} item(s)", async () =>
        {
            foreach (var entry in snapshot)
            {
                await _repo.SetItemPriorityAsync(entry.Id, entry.OldPriority);
            }
            await LoadAsync();
        });

        ClearMultiSelection();
        await LoadAsync();
    }

    [RelayCommand]
    private async Task BulkToggleMuteAsync()
    {
        if (_multiSelectedIds.Count == 0) return;
        var targets = Items.Where(i => _multiSelectedIds.Contains(i.Id)).ToList();
        if (targets.Count == 0) return;

        var newMuted = targets.Any(i => !i.IsMuted);
        var prevStates = targets.Select(i => (i.Id, i.IsMuted)).ToList();

        foreach (var t in targets)
        {
            await _repo.SetItemMutedAsync(t.Id, newMuted);
        }

        PushUndo(
            newMuted ? $"Muted {targets.Count} item(s)" : $"Unmuted {targets.Count} item(s)",
            async () =>
            {
                foreach (var (id, oldMuted) in prevStates)
                {
                    await _repo.SetItemMutedAsync(id, oldMuted);
                }
                await LoadAsync();
            });

        ClearMultiSelection();
        await LoadAsync();
    }

    [RelayCommand]
    private async Task BulkDeleteAsync()
    {
        if (_multiSelectedIds.Count == 0) return;
        var targets = Items.Where(i => _multiSelectedIds.Contains(i.Id)).ToList();
        if (targets.Count == 0) return;

        var backup = new List<(TrackedItem Item, IReadOnlyList<PricePoint> History, List<long> GroupIds)>();
        foreach (var item in targets)
        {
            var history = await _repo.GetPriceHistoryAsync(item.Id);
            var gids = _cachedGroupMemberships.TryGetValue(item.Id, out var set) ? set.ToList() : [];
            backup.Add((item, history, gids));
            await _repo.DeleteItemAsync(item.Id);
        }

        PushUndo($"Deleted {targets.Count} item(s)", async () =>
        {
            foreach (var (item, history, gids) in backup)
            {
                var restoredId = await _repo.InsertItemAsync(item with { Id = 0 });
                if (item.IsFavorite) await _repo.SetItemFavoriteAsync(restoredId, true);
                if (item.TargetPriceCents.HasValue) await _repo.SetItemTargetPriceAsync(restoredId, item.TargetPriceCents.Value);
                if (item.Priority > 0) await _repo.SetItemPriorityAsync(restoredId, item.Priority);
                if (!string.IsNullOrWhiteSpace(item.Notes)) await _repo.SetItemNotesAsync(restoredId, item.Notes);
                if (item.IsMuted) await _repo.SetItemMutedAsync(restoredId, true);
                foreach (var h in history)
                {
                    await _repo.UpsertDailyPriceAsync(restoredId, h.RecordedDate, h.PriceCents, h.OriginalPriceCents, h.RecordedUtc);
                }
                foreach (var gid in gids)
                {
                    await _repo.SetItemGroupMembershipAsync(restoredId, gid, true);
                }
            }
            await LoadAsync();
        });

        ClearMultiSelection();
        await LoadAsync();
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        var clampedW = Math.Clamp(SelectedWidgetWidth, 680, 1800);
        var clampedH = Math.Clamp(SelectedWidgetHeight, 460, 1200);
        var clampedScale = Math.Clamp(SelectedUiScaleLevel, 1, 5);
        var clampedChart = Math.Clamp((int)Math.Round(ChartHeight), 140, 680);
        var clampedSidebar = Math.Clamp((int)Math.Round(SidebarWidth), 190, 460);
        SelectedWidgetWidth = clampedW;
        SelectedWidgetHeight = clampedH;
        SelectedUiScaleLevel = clampedScale;

        var updated = new AppSettings(SelectedIntervalHours, SelectedTheme, HistoricalLowOnly, SelectedRegion, ManualBrowserCapture, SelectedMaxResults, SelectedSortOption, SelectedMinDropPercent, clampedW, clampedH, PermanentFullScreen, SelectedDisplayCurrency, clampedScale, clampedChart, clampedSidebar, CurrentViewLayout, SelectedAccentPalette, SearchVerifiedStoresOnly, IsStorePagePreviewExpanded, Math.Clamp((int)Math.Round(StorePagePreviewHeight), 220, 1100), StorePagePreviewAspectRatio, StorePagePreviewZoomPercent, StorePagePreviewIdleMinutes, StorePagePreviewMuted);
        await _repo.SaveSettingsAsync(updated);
        RebuildSidebarCollections();
        _startupService.SetEnabled(StartWithWindows);
        ThemeChanged?.Invoke(SelectedTheme);
        if (PermanentFullScreen)
        {
            IsExpandedAppMode = true;
            PermanentFullScreenRequested?.Invoke(true);
        }
        else
        {
            PermanentFullScreenRequested?.Invoke(false);
            WindowSizeRequested?.Invoke(clampedW, clampedH);
        }
        _scheduler.Reschedule();
        IsSettingsOpen = false;
    }

    public bool CloseOpenPopups()
    {
        if (IsNotificationsOpen || IsSettingsOpen || IsCustomizeViewOpen || IsOtherOptionsOpen || IsSortMenuOpen || IsSearchSortMenuOpen || IsItemGroupsPopoverOpen || IsStorePreviewSettingsOpen)
        {
            IsNotificationsOpen = false;
            IsSettingsOpen = false;
            IsCustomizeViewOpen = false;
            IsOtherOptionsOpen = false;
            IsSortMenuOpen = false;
            IsSearchSortMenuOpen = false;
            IsItemGroupsPopoverOpen = false;
            IsStorePreviewSettingsOpen = false;
            return true;
        }

        return false;
    }

    [RelayCommand]
    private void ToggleSearchSortMenu()
    {
        IsNotificationsOpen = false;
        IsSettingsOpen = false;
        IsOtherOptionsOpen = false;
        IsSortMenuOpen = false;
        IsStorePreviewSettingsOpen = false;
        IsSearchSortMenuOpen = !IsSearchSortMenuOpen;
    }

    [RelayCommand]
    private void SelectSearchSortOption(SearchSortChoice? choice)
    {
        if (choice is null) return;
        SelectedSearchSortOption = choice.Option;
        IsSearchSortMenuOpen = false;
    }

    [RelayCommand]
    private void ToggleItemGroupsPopover()
    {
        IsItemGroupsPopoverOpen = !IsItemGroupsPopoverOpen;
    }

    [RelayCommand]
    private async Task ToggleItemGroupMembershipAsync(GroupMembershipToggle? toggle)
    {
        if (toggle is null || SelectedItem is null) return;
        var itemId = SelectedItem.Id;
        var itemTitle = SelectedItem.Title;
        var newState = !toggle.IsMember;

        await _repo.SetItemGroupMembershipAsync(itemId, toggle.GroupId, newState);

        PushUndo(
            newState
                ? $"Added \"{ShortTitle(itemTitle)}\" to {toggle.Name}"
                : $"Removed \"{ShortTitle(itemTitle)}\" from {toggle.Name}",
            async () =>
            {
                await _repo.SetItemGroupMembershipAsync(itemId, toggle.GroupId, !newState);
                await LoadAsync();
            });

        await LoadAsync();
    }

    public async Task DropItemOnGroupAsync(long itemId, long targetGroupId)
    {
        var item = Items.FirstOrDefault(i => i.Id == itemId);
        var group = _cachedGroups.FirstOrDefault(g => g.Id == targetGroupId);
        if (item is null || group is null) return;

        var alreadyMember = _cachedGroupMemberships.TryGetValue(itemId, out var set) && set.Contains(targetGroupId);
        if (alreadyMember) return;

        await _repo.SetItemGroupMembershipAsync(itemId, targetGroupId, true);
        _groupExpandedState[targetGroupId] = true;

        PushUndo($"Added \"{ShortTitle(item.Title)}\" to {group.Name}", async () =>
        {
            await _repo.SetItemGroupMembershipAsync(itemId, targetGroupId, false);
            await LoadAsync();
        });

        await LoadAsync();
    }

    public async Task ReorderItemAsync(long draggedItemId, long targetItemId, long? sourceGroupId, long? targetGroupId)
    {
        if (draggedItemId == targetItemId) return;

        if (sourceGroupId != targetGroupId)
        {
            if (targetGroupId.HasValue)
            {
                await _repo.SetItemGroupMembershipAsync(draggedItemId, targetGroupId.Value, true);
                _groupExpandedState[targetGroupId.Value] = true;
            }
            if (sourceGroupId.HasValue)
            {
                await _repo.SetItemGroupMembershipAsync(draggedItemId, sourceGroupId.Value, false);
            }
        }

        var orderedIds = SortItems(Items).Select(i => i.Id).ToList();
        var fromIdx = orderedIds.IndexOf(draggedItemId);
        var toIdx = orderedIds.IndexOf(targetItemId);
        if (fromIdx >= 0 && toIdx >= 0)
        {
            var moved = orderedIds[fromIdx];
            orderedIds.RemoveAt(fromIdx);
            orderedIds.Insert(toIdx, moved);
            await _repo.SaveItemsOrderAsync(orderedIds);
        }

        if (SelectedSortOption != WishlistSortOption.Custom)
        {
            SelectedSortOption = WishlistSortOption.Custom;
        }

        await LoadAsync();
    }

    public async Task ReorderGroupAsync(long draggedGroupId, long targetGroupId)
    {
        if (draggedGroupId == targetGroupId) return;

        var orderedIds = _cachedGroups.Select(g => g.Id).ToList();
        var fromIdx = orderedIds.IndexOf(draggedGroupId);
        var toIdx = orderedIds.IndexOf(targetGroupId);
        if (fromIdx < 0 || toIdx < 0) return;

        var moved = orderedIds[fromIdx];
        orderedIds.RemoveAt(fromIdx);
        orderedIds.Insert(toIdx, moved);
        await _repo.SaveGroupsOrderAsync(orderedIds);
        await LoadAsync();
    }

    public async Task RemoveItemFromGroupAsync(long itemId, long sourceGroupId)
    {
        var item = Items.FirstOrDefault(i => i.Id == itemId);
        var group = _cachedGroups.FirstOrDefault(g => g.Id == sourceGroupId);
        if (item is null || group is null) return;

        var isMember = _cachedGroupMemberships.TryGetValue(itemId, out var set) && set.Contains(sourceGroupId);
        if (!isMember) return;

        await _repo.SetItemGroupMembershipAsync(itemId, sourceGroupId, false);

        PushUndo($"Removed \"{ShortTitle(item.Title)}\" from {group.Name}", async () =>
        {
            await _repo.SetItemGroupMembershipAsync(itemId, sourceGroupId, true);
            await LoadAsync();
        });

        await LoadAsync();
    }

    public async Task DropItemOnFavoritesAsync(long itemId)
    {
        var item = Items.FirstOrDefault(i => i.Id == itemId);
        if (item is null || item.IsFavorite) return;

        await _repo.SetItemFavoriteAsync(itemId, true);

        PushUndo($"Favourited \"{ShortTitle(item.Title)}\"", async () =>
        {
            await _repo.SetItemFavoriteAsync(itemId, false);
            await LoadAsync();
        });

        await LoadAsync();
    }

    [RelayCommand]
    private async Task UndoAsync()
    {
        if (_undoStack.Count == 0)
        {
            CanUndo = false;
            IsUndoBannerVisible = false;
            return;
        }

        var entry = _undoStack.Pop();
        CanUndo = _undoStack.Count > 0;
        UndoBannerText = _undoStack.Count > 0 ? _undoStack.Peek().Description : null;
        IsUndoBannerVisible = _undoStack.Count > 0;

        try
        {
            await entry.RestoreAsync();
        }
        catch
        {
            // Ignore restore errors if referenced entity no longer exists
        }
    }

    [RelayCommand]
    private void DismissUndoBanner()
    {
        IsUndoBannerVisible = false;
    }

    private void PushUndo(string description, Func<Task> restoreAsync)
    {
        _undoStack.Push(new UndoEntry(description, restoreAsync));
        CanUndo = true;
        UndoBannerText = description;
        IsUndoBannerVisible = true;
    }

    private static string ShortTitle(string title) =>
        title.Length <= 26 ? title : title[..25] + "…";

    private void ApplySearchResultsSort()
    {
        SearchResults.Clear();
        foreach (var item in SortSearchCandidates(_rawRetailSearchResults))
        {
            SearchResults.Add(item);
        }

        UsedSearchResults.Clear();
        foreach (var item in SortSearchCandidates(_rawUsedSearchResults))
        {
            UsedSearchResults.Add(item);
        }
    }

    private IEnumerable<ProductSearchCandidate> SortSearchCandidates(IEnumerable<ProductSearchCandidate> source) =>
        SelectedSearchSortOption switch
        {
            SearchSortOption.PriceLowToHigh => source.OrderBy(c => c.PriceCents.HasValue ? CurrencyFormatter.ToApproxEurCents(c.PriceCents.Value, c.Currency) : int.MaxValue),
            SearchSortOption.PriceHighToLow => source.OrderByDescending(c => c.PriceCents.HasValue ? CurrencyFormatter.ToApproxEurCents(c.PriceCents.Value, c.Currency) : -1),
            SearchSortOption.NameAsc => source.OrderBy(c => c.Title, StringComparer.OrdinalIgnoreCase),
            SearchSortOption.NameDesc => source.OrderByDescending(c => c.Title, StringComparer.OrdinalIgnoreCase),
            _ => source
        };

    [RelayCommand]
    private void SelectItem(TrackedItem? item)
    {
        if (item is not null)
        {
            SelectedItem = item;
        }
    }

    [RelayCommand]
    private void ToggleSortMenu()
    {
        IsNotificationsOpen = false;
        IsSettingsOpen = false;
        IsOtherOptionsOpen = false;
        IsStorePreviewSettingsOpen = false;
        IsSortMenuOpen = !IsSortMenuOpen;
    }

    [RelayCommand]
    private async Task SelectSortOptionAsync(SortOptionChoice? choice)
    {
        if (choice is null) return;
        SelectedSortOption = choice.Option;
        IsSortMenuOpen = false;
        await _repo.SaveSortOptionAsync(choice.Option);
    }

    [RelayCommand]
    private void ToggleFavoritesExpanded()
    {
        IsFavoritesExpanded = !IsFavoritesExpanded;
    }

    [RelayCommand]
    private async Task SetPriorityAsync(string? levelText)
    {
        if (SelectedItem is null || !int.TryParse(levelText, CultureInfo.InvariantCulture, out var clickedLevel))
        {
            return;
        }

        var item = SelectedItem;
        var oldPriority = item.Priority;
        // Clicking the already-active priority level clears it back to 0 (None)
        var newPriority = oldPriority == clickedLevel ? 0 : Math.Clamp(clickedLevel, 0, 5);

        ApplyLocalItemUpdate(item.Id, i => i with { Priority = newPriority });
        await _repo.SetItemPriorityAsync(item.Id, newPriority);

        PushUndo(
            newPriority > 0
                ? $"Priority {newPriority}/5 on \"{ShortTitle(item.Title)}\""
                : $"Cleared priority on \"{ShortTitle(item.Title)}\"",
            async () =>
            {
                await _repo.SetItemPriorityAsync(item.Id, oldPriority);
                await LoadAsync();
            });
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync(TrackedItem? item)
    {
        var target = item ?? SelectedItem;
        if (target is null) return;

        var oldValue = target.IsFavorite;
        var newValue = !oldValue;
        ApplyLocalItemUpdate(target.Id, i => i with { IsFavorite = newValue });
        await _repo.SetItemFavoriteAsync(target.Id, newValue);

        PushUndo(
            newValue ? $"Favourited \"{ShortTitle(target.Title)}\"" : $"Unfavourited \"{ShortTitle(target.Title)}\"",
            async () =>
            {
                await _repo.SetItemFavoriteAsync(target.Id, oldValue);
                await LoadAsync();
            });
    }

    private void ApplyLocalItemUpdate(long itemId, Func<TrackedItem, TrackedItem> transform)
    {
        var idx = -1;
        for (var i = 0; i < Items.Count; i++)
        {
            if (Items[i].Id == itemId)
            {
                idx = i;
                break;
            }
        }

        if (idx < 0) return;

        var updated = transform(Items[idx]);
        Items[idx] = updated;
        if (SelectedItem?.Id == itemId)
        {
            SelectedItem = updated;
        }

        RebuildSidebarCollections();
    }

    [RelayCommand]
    private void ToggleNewGroup()
    {
        IsNewGroupOpen = !IsNewGroupOpen;
        if (!IsNewGroupOpen)
        {
            NewGroupName = string.Empty;
        }
    }

    [RelayCommand]
    private async Task CreateGroupAsync()
    {
        var name = NewGroupName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var created = await _repo.CreateGroupAsync(name);
        _groupExpandedState[created.Id] = true;
        NewGroupName = string.Empty;
        IsNewGroupOpen = false;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task CommitGroupRenameAsync(SidebarGroupViewModel? groupVm)
    {
        if (groupVm is null) return;
        var oldName = groupVm.Name;
        var newName = groupVm.EditNameText.Trim();
        groupVm.IsEditingName = false;

        if (string.IsNullOrWhiteSpace(newName) || string.Equals(oldName, newName, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await _repo.RenameGroupAsync(groupVm.GroupId, newName);
            PushUndo($"Renamed group \"{oldName}\" → \"{newName}\"", async () =>
            {
                await _repo.RenameGroupAsync(groupVm.GroupId, oldName);
                await LoadAsync();
            });
            await LoadAsync();
        }
        catch
        {
            StatusError = $"A group named \"{newName}\" already exists.";
        }
    }

    private static readonly string[] GroupColorPalette =
    [
        "#60A5FA", // Blue
        "#10B981", // Green
        "#F59E0B", // Amber
        "#A855F7", // Purple
        "#F43F5E", // Rose
        "#06B6D4", // Cyan
        "#94A3B8"  // Slate
    ];

    [RelayCommand]
    private async Task CycleGroupColorAsync(SidebarGroupViewModel? groupVm)
    {
        if (groupVm is null) return;
        var oldColor = groupVm.ColorHex;
        var idx = Array.FindIndex(GroupColorPalette, c => string.Equals(c, oldColor, StringComparison.OrdinalIgnoreCase));
        var nextColor = GroupColorPalette[(idx + 1) % GroupColorPalette.Length];

        await _repo.SetGroupColorAsync(groupVm.GroupId, nextColor);
        PushUndo($"Changed color of \"{groupVm.Name}\"", async () =>
        {
            await _repo.SetGroupColorAsync(groupVm.GroupId, oldColor);
            await LoadAsync();
        });

        await LoadAsync();
    }

    [RelayCommand]
    private async Task ToggleGroupExcludeFromTotalAsync(SidebarGroupViewModel? groupVm)
    {
        if (groupVm is null) return;
        var oldVal = groupVm.ExcludeFromTotal;
        var newVal = !oldVal;
        await _repo.SetGroupExcludeFromTotalAsync(groupVm.GroupId, newVal);

        PushUndo(
            newVal ? $"Excluded \"{groupVm.Name}\" from total sum" : $"Included \"{groupVm.Name}\" in total sum",
            async () =>
            {
                await _repo.SetGroupExcludeFromTotalAsync(groupVm.GroupId, oldVal);
                await LoadAsync();
            });

        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteGroupAsync(SidebarGroupViewModel? groupVm)
    {
        if (groupVm is null) return;

        var groupName = groupVm.Name;
        var memberIds = groupVm.Items.Select(i => i.Id).ToList();
        _groupExpandedState.Remove(groupVm.GroupId);
        await _repo.DeleteGroupAsync(groupVm.GroupId);

        PushUndo($"Deleted group \"{groupName}\"", async () =>
        {
            var recreated = await _repo.CreateGroupAsync(groupName);
            _groupExpandedState[recreated.Id] = true;
            foreach (var mid in memberIds)
            {
                await _repo.SetItemGroupMembershipAsync(mid, recreated.Id, true);
            }
            await LoadAsync();
        });

        await LoadAsync();
    }

    [RelayCommand]
    private void ToggleAddGraphSource()
    {
        IsAddGraphSourceOpen = !IsAddGraphSourceOpen;
        if (!IsAddGraphSourceOpen)
        {
            NewGraphSourceUrl = string.Empty;
        }
    }

    [RelayCommand]
    private async Task AddGraphSourceFromUrlAsync()
    {
        if (SelectedItem is null || string.IsNullOrWhiteSpace(NewGraphSourceUrl))
        {
            return;
        }

        var url = NewGraphSourceUrl.Trim();
        IsBusy = true;
        BusyStatusText = "Adding store to price graph...";
        try
        {
            var added = await _priceCheckService.AddItemGraphSourceAsync(SelectedItem.Id, null, url);
            if (added is not null)
            {
                NewGraphSourceUrl = string.Empty;
                IsAddGraphSourceOpen = false;
                await LoadPriceHistoryAsync(SelectedItem, CancellationToken.None);
            }
            else
            {
                StatusError = "Could not add that store URL to the graph.";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task AddOfferToGraphAsync(ComparisonOffer? offer)
    {
        if (offer is null || SelectedItem is null)
        {
            return;
        }

        var added = await _priceCheckService.AddItemGraphSourceAsync(
            SelectedItem.Id,
            offer.SellerName,
            offer.OfferPageUrl,
            offer.PriceCents,
            offer.Currency);

        if (added is not null)
        {
            OtherOptionsStatus = $"Added {offer.SellerName} ({offer.FormattedPrice}) to price history graph.";
            await LoadPriceHistoryAsync(SelectedItem, CancellationToken.None);
        }
    }

    [RelayCommand]
    private async Task RemoveGraphSourceAsync(GraphLegendEntry? entry)
    {
        if (entry is null || !entry.SourceId.HasValue || SelectedItem is null)
        {
            return;
        }

        var itemId = SelectedItem.Id;
        var allSources = await _repo.GetItemSourcesAsync(itemId);
        var removedSource = allSources.FirstOrDefault(s => s.Id == entry.SourceId.Value);
        var removedHistory = removedSource is not null
            ? await _repo.GetSourcePriceHistoryAsync(removedSource.Id)
            : [];

        await _repo.DeleteItemSourceAsync(entry.SourceId.Value);

        if (removedSource is not null)
        {
            PushUndo($"Removed {removedSource.SourceName} from graph", async () =>
            {
                var restored = await _repo.AddOrUpdateItemSourceAsync(
                    itemId,
                    removedSource.SourceName,
                    removedSource.Url,
                    removedSource.ColorHex,
                    removedSource.Currency,
                    removedSource.CurrentPriceCents,
                    removedSource.LastCheckedUtc ?? removedSource.CreatedUtc);
                foreach (var pt in removedHistory)
                {
                    await _repo.UpsertSourceDailyPriceAsync(restored.Id, pt.RecordedDate, pt.PriceCents, pt.RecordedUtc);
                }
                if (SelectedItem?.Id == itemId)
                {
                    await LoadPriceHistoryAsync(SelectedItem, CancellationToken.None);
                }
            });
        }

        await LoadPriceHistoryAsync(SelectedItem, CancellationToken.None);
    }

    private void RebuildSidebarCollections()
    {
        // Preserve current expand/collapse state of existing sidebar groups
        foreach (var existing in SidebarGroups)
        {
            _groupExpandedState[existing.GroupId] = existing.IsExpanded;
        }

        var filtered = Items.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(ListFilterText))
        {
            var term = ListFilterText.Trim();
            filtered = filtered.Where(i =>
                i.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || i.ShopId.Contains(term, StringComparison.OrdinalIgnoreCase)
                || i.Category.ToString().Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        if (FilterOnSaleOnly)
        {
            filtered = filtered.Where(i =>
                i.IsDiscounted
                || (i.TargetPriceCents.HasValue && i.CurrentPriceCents.HasValue && i.CurrentPriceCents.Value <= i.TargetPriceCents.Value));
        }

        var sortedAll = SortItems(filtered).ToList();

        // Full deduplicated sum of all unique items currently shown (in user's DisplayCurrency),
        // skipping items whose groups are all marked ExcludeFromTotal.
        var currency = string.IsNullOrWhiteSpace(SelectedDisplayCurrency) ? "EUR" : SelectedDisplayCurrency;
        var excludedGroupIds = _cachedGroups
            .Where(g => g.ExcludeFromTotal)
            .Select(g => g.Id)
            .ToHashSet();

        var includedForTotal = sortedAll.Where(i =>
        {
            if (!_cachedGroupMemberships.TryGetValue(i.Id, out var memberGroups) || memberGroups.Count == 0)
            {
                return true; // Ungrouped items are always included
            }

            // Include if the item belongs to at least one non-excluded group
            return memberGroups.Any(gid => !excludedGroupIds.Contains(gid));
        }).ToList();

        var fullSumCents = includedForTotal
            .Where(i => i.CurrentPriceCents.HasValue && i.CurrentPriceCents.Value > 0)
            .Sum(i => CurrencyFormatter.ConvertCents(i.CurrentPriceCents!.Value, i.Currency, currency));
        FormattedFullListTotal = CurrencyFormatter.FormatCents(fullSumCents, currency);
        FullListCountLabel = includedForTotal.Count == 1 ? "Total (1 item)" : $"Total ({includedForTotal.Count} items)";

        var totalSavingsCents = includedForTotal
            .Where(i => i.SavingsCents > 0)
            .Sum(i => CurrencyFormatter.ConvertCents(i.SavingsCents, i.Currency, currency));
        HasTotalSavings = totalSavingsCents > 0;
        FormattedTotalSavings = totalSavingsCents > 0
            ? $"Saved {CurrencyFormatter.FormatCents(totalSavingsCents, currency)}"
            : string.Empty;

        FavoriteItems.Clear();
        foreach (var fav in sortedAll.Where(i => i.IsFavorite))
        {
            FavoriteItems.Add(fav);
        }
        HasFavorites = FavoriteItems.Count > 0;

        SidebarGroups.Clear();
        var groupedItemIds = new HashSet<long>();
        foreach (var group in _cachedGroups)
        {
            var groupItems = sortedAll
                .Where(i => _cachedGroupMemberships.TryGetValue(i.Id, out var set) && set.Contains(group.Id))
                .ToList();
            foreach (var gi in groupItems)
            {
                groupedItemIds.Add(gi.Id);
            }
            var expanded = _groupExpandedState.TryGetValue(group.Id, out var isExp) ? isExp : true;
            SidebarGroups.Add(new SidebarGroupViewModel(group.Id, group.Name, groupItems, expanded, currency, group.ExcludeFromTotal, group.ColorHex));
        }
        HasGroups = SidebarGroups.Count > 0;

        // No duplicates: ungrouped list excludes items already moved to Favourites or placed into any Group.
        UngroupedItems.Clear();
        foreach (var item in sortedAll.Where(i => !i.IsFavorite && !groupedItemIds.Contains(i.Id)))
        {
            UngroupedItems.Add(item);
        }
        HasUngroupedItems = UngroupedItems.Count > 0;
    }

    private IEnumerable<TrackedItem> SortItems(IEnumerable<TrackedItem> source) =>
        SelectedSortOption switch
        {
            WishlistSortOption.Custom => source.OrderBy(i => i.SortOrder).ThenByDescending(i => i.Id),
            WishlistSortOption.PriorityHighToLow => source
                .OrderBy(i => i.Priority == 0 ? 1 : 0)
                .ThenByDescending(i => i.Priority)
                .ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase),
            WishlistSortOption.PriorityLowToHigh => source
                .OrderBy(i => i.Priority == 0 ? 1 : 0)
                .ThenBy(i => i.Priority)
                .ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase),
            WishlistSortOption.NameAsc => source.OrderBy(i => i.Title, StringComparer.OrdinalIgnoreCase),
            WishlistSortOption.NameDesc => source.OrderByDescending(i => i.Title, StringComparer.OrdinalIgnoreCase),
            WishlistSortOption.PriceLowToHigh => source.OrderBy(i => i.CurrentPriceCents ?? int.MaxValue).ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase),
            WishlistSortOption.PriceHighToLow => source.OrderByDescending(i => i.CurrentPriceCents ?? -1).ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase),
            WishlistSortOption.BiggestDiscount => source.OrderByDescending(i => i.DiscountPercent ?? 0).ThenBy(i => i.CurrentPriceCents ?? int.MaxValue),
            _ => source.OrderByDescending(i => i.Id)
        };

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
            ChartSections = [];
            XAxes = [];
            YAxes = [];
            GraphLegendEntries.Clear();
            SelectedPriceStats = null;
            HasMultipleHistoryPoints = false;
            _filteredChartPoints = [];
            _baseChartPeriodDeltaText = null;
            ChartPeriodDeltaText = null;
            ChartScrubReadoutText = null;
            IsChartZoomed = false;
            return;
        }

        var points = await _repo.GetPriceHistoryAsync(item.Id, ct);
        var extraSources = await _repo.GetItemSourcesAsync(item.Id, ct);
        if (ct.IsCancellationRequested || SelectedItem?.Id != item.Id)
        {
            return;
        }

        var allSeries = new List<ISeries>();
        GraphLegendEntries.Clear();

        var filteredPrimary = FilterPointsByRange(points, SelectedChartRange);
        _filteredChartPoints = filteredPrimary;
        ChartScrubReadoutText = null;
        IsChartZoomed = false;
        UpdateBasePeriodDelta(filteredPrimary, item.Currency, SelectedChartRange);

        var primaryChartPoints = filteredPrimary
            .Select(p => new DateTimePoint(p.RecordedDate.ToDateTime(TimeOnly.MinValue), Math.Round(p.PriceCents / 100.0, 2)))
            .ToArray();

        var accentInfo = AccentPaletteCatalog.Get(SelectedAccentPalette);
        var primaryColor = SKColor.TryParse(accentInfo.PrimaryHex, out var parsedAccent)
            ? parsedAccent
            : new SKColor(16, 185, 129);
        var fill = new LinearGradientPaint(
            [primaryColor.WithAlpha(extraSources.Count == 0 ? (byte)105 : (byte)40), primaryColor.WithAlpha(0)],
            new SKPoint(0.5f, 0f),
            new SKPoint(0.5f, 1f));

        var primaryCurrency = item.Currency;
        allSeries.Add(new LineSeries<DateTimePoint>
        {
            Name = item.ShopId,
            Values = primaryChartPoints,
            Fill = fill,
            Stroke = new SolidColorPaint(primaryColor, 2.5f),
            GeometrySize = primaryChartPoints.Length <= 12 ? (primaryChartPoints.Length == 1 ? 8 : 4.5) : 0,
            GeometryFill = new SolidColorPaint(primaryColor),
            GeometryStroke = new SolidColorPaint(SKColors.White, 1.5f),
            LineSmoothness = 0.2,
            YToolTipLabelFormatter = point =>
                CurrencyFormatter.FormatCents((int)Math.Round(point.Coordinate.PrimaryValue * 100), primaryCurrency)
        });

        GraphLegendEntries.Add(new GraphLegendEntry(
            SourceId: null,
            Label: item.ShopId,
            ColorHex: accentInfo.PrimaryHex,
            LatestPriceText: item.FormattedCurrentPrice,
            IsRemovable: false));

        var maxPoints = points.Count;
        foreach (var src in extraSources)
        {
            var srcPoints = await _repo.GetSourcePriceHistoryAsync(src.Id, ct);
            if (ct.IsCancellationRequested || SelectedItem?.Id != item.Id)
            {
                return;
            }

            if (srcPoints.Count > maxPoints)
            {
                maxPoints = srcPoints.Count;
            }

            var skColor = SKColor.TryParse(src.ColorHex, out var parsed)
                ? parsed
                : new SKColor(59, 130, 246);

            var filteredSrcPoints = FilterSourcePointsByRange(srcPoints, SelectedChartRange);
            var srcChartPoints = filteredSrcPoints
                .Select(p => new DateTimePoint(p.RecordedDate.ToDateTime(TimeOnly.MinValue), Math.Round(p.PriceCents / 100.0, 2)))
                .ToArray();

            var labelName = src.SourceName;
            var srcCurrency = src.Currency;
            allSeries.Add(new LineSeries<DateTimePoint>
            {
                Name = labelName,
                Values = srcChartPoints,
                Fill = null,
                Stroke = new SolidColorPaint(skColor, 2.2f),
                GeometrySize = srcChartPoints.Length <= 12 ? (srcChartPoints.Length == 1 ? 8 : 4.5) : 0,
                GeometryFill = new SolidColorPaint(skColor),
                GeometryStroke = new SolidColorPaint(SKColors.White, 1.5f),
                LineSmoothness = 0.2,
                YToolTipLabelFormatter = point =>
                    CurrencyFormatter.FormatCents((int)Math.Round(point.Coordinate.PrimaryValue * 100), srcCurrency)
            });

            GraphLegendEntries.Add(new GraphLegendEntry(
                SourceId: src.Id,
                Label: labelName,
                ColorHex: src.ColorHex,
                LatestPriceText: src.FormattedCurrentPrice,
                IsRemovable: true));
        }

        HasMultipleHistoryPoints = maxPoints > 1;
        PriceSeries = allSeries.ToArray();
        ChartSections = BuildTargetPriceSections(item.TargetPriceCents, item.Currency);
        SelectedPriceStats = PriceStatsCalculator.Compute(item, points);

        _lastLoadedPrimaryHistory = points;
        HistoryTableRows.Clear();
        for (var i = points.Count - 1; i >= 0; i--)
        {
            var pt = points[i];
            var changeText = "—";
            var changeColor = "#9CA3AF";
            if (i > 0)
            {
                var diff = pt.PriceCents - points[i - 1].PriceCents;
                if (diff < 0)
                {
                    changeText = $"-{CurrencyFormatter.FormatCents(Math.Abs(diff), item.Currency)}";
                    changeColor = "#10B981";
                }
                else if (diff > 0)
                {
                    changeText = $"+{CurrencyFormatter.FormatCents(diff, item.Currency)}";
                    changeColor = "#F87171";
                }
                else
                {
                    changeText = "0";
                }
            }

            HistoryTableRows.Add(new HistoryTableRow(
                pt.RecordedDate.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
                CurrencyFormatter.FormatCents(pt.PriceCents, item.Currency),
                changeText,
                changeColor));
        }

        var effectiveDark = IsEffectiveGraphDark();
        var (labelColor, gridColor) = effectiveDark
            ? (new SKColor(203, 213, 225), new SKColor(255, 255, 255, 26))
            : (new SKColor(51, 65, 85), new SKColor(15, 23, 42, 26));
        var labelPaint = new SolidColorPaint(labelColor);
        var gridPaint = new SolidColorPaint(gridColor, 1) { PathEffect = new DashEffect([4, 4]) };

        XAxes =
        [
            new DateTimeAxis(TimeSpan.FromDays(1), date => date.ToString("MMM d", CultureInfo.InvariantCulture))
            {
                LabelsPaint = labelPaint,
                TextSize = 11,
                SeparatorsPaint = null
            }
        ];

        var axisCurrency = item.Currency;
        YAxes =
        [
            new Axis
            {
                LabelsPaint = labelPaint,
                TextSize = 11,
                SeparatorsPaint = gridPaint,
                Labeler = value => CurrencyFormatter.FormatCents((int)Math.Round(value * 100), axisCurrency)
            }
        ];
    }

    private void UpdateBasePeriodDelta(IReadOnlyList<PricePoint> filtered, string currency, string range)
    {
        if (filtered.Count < 2)
        {
            _baseChartPeriodDeltaText = null;
            _baseChartPeriodDeltaColor = "#9CA3AF";
            ChartPeriodDeltaText = null;
            ChartPeriodDeltaColor = "#9CA3AF";
            return;
        }

        var first = filtered[0].PriceCents;
        var last = filtered[^1].PriceCents;
        var (text, color) = FormatDelta(first, last, currency, range);
        _baseChartPeriodDeltaText = text;
        _baseChartPeriodDeltaColor = color;
        ChartPeriodDeltaText = text;
        ChartPeriodDeltaColor = color;
    }

    public void UpdateChartScrub(double dateTicks)
    {
        if (_filteredChartPoints.Count == 0 || SelectedItem is null)
        {
            ClearChartScrub();
            return;
        }

        var targetTicks = (long)Math.Clamp(dateTicks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks);
        var closest = _filteredChartPoints[0];
        var bestDiff = Math.Abs(closest.RecordedDate.ToDateTime(TimeOnly.MinValue).Ticks - targetTicks);
        for (var i = 1; i < _filteredChartPoints.Count; i++)
        {
            var pt = _filteredChartPoints[i];
            var diff = Math.Abs(pt.RecordedDate.ToDateTime(TimeOnly.MinValue).Ticks - targetTicks);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                closest = pt;
            }
        }

        var currency = SelectedItem.Currency;
        ChartScrubReadoutText = $"{closest.RecordedDate.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)} · {CurrencyFormatter.FormatCents(closest.PriceCents, currency)}";
        if (_filteredChartPoints.Count >= 2)
        {
            var (text, color) = FormatDelta(_filteredChartPoints[0].PriceCents, closest.PriceCents, currency, SelectedChartRange);
            ChartPeriodDeltaText = text;
            ChartPeriodDeltaColor = color;
        }
    }

    public void ClearChartScrub()
    {
        ChartScrubReadoutText = null;
        ChartPeriodDeltaText = _baseChartPeriodDeltaText;
        ChartPeriodDeltaColor = _baseChartPeriodDeltaColor;
    }

    private static (string Text, string ColorHex) FormatDelta(int startCents, int endCents, string currency, string range)
    {
        var diff = endCents - startCents;
        var pct = startCents > 0 ? Math.Abs((double)diff / startCents * 100.0) : 0.0;
        var suffix = range == "All" ? "all time" : range;
        if (diff < 0)
        {
            return ($"▼ -{CurrencyFormatter.FormatCents(Math.Abs(diff), currency)} (-{pct:0.0}%) · {suffix}", "#10B981");
        }
        if (diff > 0)
        {
            return ($"▲ +{CurrencyFormatter.FormatCents(diff, currency)} (+{pct:0.0}%) · {suffix}", "#F87171");
        }
        return ($"• 0% · {suffix}", "#9CA3AF");
    }

    private static IReadOnlyList<PricePoint> FilterPointsByRange(IReadOnlyList<PricePoint> points, string range)
    {
        var days = range switch
        {
            "7D" => 7,
            "30D" => 30,
            "90D" => 90,
            _ => 0
        };

        if (days <= 0 || points.Count <= 1) return points;

        var cutoff = DateOnly.FromDateTime(DateTime.Now).AddDays(-days);
        var filtered = points.Where(p => p.RecordedDate >= cutoff).ToList();
        return filtered.Count > 0 ? filtered : [points[^1]];
    }

    private static IReadOnlyList<SourcePricePoint> FilterSourcePointsByRange(IReadOnlyList<SourcePricePoint> points, string range)
    {
        var days = range switch
        {
            "7D" => 7,
            "30D" => 30,
            "90D" => 90,
            _ => 0
        };

        if (days <= 0 || points.Count <= 1) return points;

        var cutoff = DateOnly.FromDateTime(DateTime.Now).AddDays(-days);
        var filtered = points.Where(p => p.RecordedDate >= cutoff).ToList();
        return filtered.Count > 0 ? filtered : [points[^1]];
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

    public void Dispose()
    {
        _priceCheckService.StateChanged -= OnServiceStateChanged;
        CancelAndDispose(ref _filterDebounceCts);
        CancelAndDispose(ref _refreshAllCts);
        CancelAndDispose(ref _historyCts);
        CancelAndDispose(ref _comparisonCts);
        CancelAndDispose(ref _settingsSaveDebounceCts);
        _loadGate.Dispose();
    }

    private static void CancelAndDispose(ref CancellationTokenSource? cts)
    {
        if (cts is null) return;
        try
        {
            cts.Cancel();
            cts.Dispose();
        }
        catch
        {
            // Ignore disposal races on shutdown
        }
        cts = null;
    }
}
