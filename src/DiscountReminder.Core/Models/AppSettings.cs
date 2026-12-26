namespace DiscountReminder.Core.Models;

public enum AppThemePreference
{
    System,
    Dark,
    Light
}

public enum AccentPalette
{
    EmeraldTeal,
    ObsidianEmerald,
    SunsetCoral,
    RoyalBlue,
    ElectricViolet,
    AmberGold,
    MonoDark,
    MonoLight
}

public sealed record AppSettings(
    int CheckIntervalHours,
    AppThemePreference Theme,
    bool HistoricalLowOnly,
    string RegionCode = "Auto",
    bool ManualBrowserCapture = false,
    int MaxResultsCount = 5,
    WishlistSortOption SortOption = WishlistSortOption.RecentlyAdded,
    int MinDropPercent = 0,
    int WidgetWidth = 820,
    int WidgetHeight = 560,
    bool PermanentFullScreen = false,
    string DisplayCurrency = "EUR",
    int UiScaleLevel = 3,
    int ChartHeight = 210,
    int SidebarWidth = 240,
    ViewLayoutPreferences? ViewLayout = null,
    AccentPalette AccentPalette = AccentPalette.EmeraldTeal,
    bool SearchVerifiedStoresOnly = false,
    bool StorePagePreviewExpanded = false,
    int StorePagePreviewHeight = 420,
    string StorePagePreviewAspectRatio = "16:10",
    int StorePagePreviewZoomPercent = 100,
    int StorePagePreviewIdleMinutes = 2,
    bool StorePagePreviewMuted = true)
{
    public ViewLayoutPreferences EffectiveViewLayout => ViewLayout ?? ViewLayoutPreferences.Standard;

    public static AppSettings Default => new(24, AppThemePreference.System, false, "Auto", false, 5, WishlistSortOption.RecentlyAdded, 0, 820, 560, false, "EUR", 3, 210, 240, ViewLayoutPreferences.Standard, AccentPalette.EmeraldTeal, false, false, 420, "16:10", 100, 2, true);
}
