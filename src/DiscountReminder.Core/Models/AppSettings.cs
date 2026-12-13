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
    bool HistoricalLowOnly)
{
    public static AppSettings Default => new(24, AppThemePreference.System, false);
}
