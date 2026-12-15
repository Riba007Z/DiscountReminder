namespace DiscountReminder.Core.Models;

public enum AppThemePreference
{
    System,
    Dark,
    Light
}

public sealed record AppSettings(
    int CheckIntervalHours,
    AppThemePreference Theme,
    bool HistoricalLowOnly,
    string RegionCode = "Auto",
    bool ManualBrowserCapture = false,
    int MaxResultsCount = 5)
{
    public static AppSettings Default => new(24, AppThemePreference.System, false, "Auto", false, 5);
}
