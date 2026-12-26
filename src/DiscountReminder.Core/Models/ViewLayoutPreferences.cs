using System.Text.Json;

namespace DiscountReminder.Core.Models;

public sealed record ViewLayoutPreferences(
    bool ShowSidebarFilterBar = true,
    bool ShowSidebarPriorityBars = true,
    bool ShowBottomTotalFooter = true,
    bool ShowPriorityPicker = true,
    bool ShowTargetProgressBar = true,
    bool ShowItemNotes = true,
    bool ShowPriceStatsStrip = true,
    bool ShowTargetAlertBar = true,
    bool ShowGraphLegend = true,
    bool ShowDailyHistoryLog = true,
    bool ShowSidebarItemQuickActions = false,
    bool ShowPriceGraph = true,
    string GraphTheme = "System",
    bool ShowStorePagePreview = true)
{
    public static ViewLayoutPreferences Minimal => new(
        ShowSidebarFilterBar: false,
        ShowSidebarPriorityBars: false,
        ShowBottomTotalFooter: false,
        ShowPriorityPicker: false,
        ShowTargetProgressBar: false,
        ShowItemNotes: false,
        ShowPriceStatsStrip: false,
        ShowTargetAlertBar: false,
        ShowGraphLegend: false,
        ShowDailyHistoryLog: false,
        ShowSidebarItemQuickActions: false,
        ShowPriceGraph: true,
        GraphTheme: "System",
        ShowStorePagePreview: false);

    public static ViewLayoutPreferences Standard => new(
        ShowSidebarFilterBar: true,
        ShowSidebarPriorityBars: false,
        ShowBottomTotalFooter: true,
        ShowPriorityPicker: false,
        ShowTargetProgressBar: true,
        ShowItemNotes: false,
        ShowPriceStatsStrip: true,
        ShowTargetAlertBar: true,
        ShowGraphLegend: true,
        ShowDailyHistoryLog: false,
        ShowSidebarItemQuickActions: false,
        ShowPriceGraph: true,
        GraphTheme: "System",
        ShowStorePagePreview: true);

    public static ViewLayoutPreferences Advanced => new(
        ShowSidebarFilterBar: true,
        ShowSidebarPriorityBars: true,
        ShowBottomTotalFooter: true,
        ShowPriorityPicker: true,
        ShowTargetProgressBar: true,
        ShowItemNotes: true,
        ShowPriceStatsStrip: true,
        ShowTargetAlertBar: true,
        ShowGraphLegend: true,
        ShowDailyHistoryLog: true,
        ShowSidebarItemQuickActions: true,
        ShowPriceGraph: true,
        GraphTheme: "System",
        ShowStorePagePreview: true);

    public string ActiveTierName
    {
        get
        {
            var normalized = this with { GraphTheme = "System" };
            if (normalized == Minimal) return "Minimal";
            if (normalized == Standard) return "Standard";
            if (normalized == Advanced) return "Advanced";
            return "Custom";
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this);

    public static ViewLayoutPreferences FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Advanced;
        }

        try
        {
            return JsonSerializer.Deserialize<ViewLayoutPreferences>(json) ?? Advanced;
        }
        catch
        {
            return Advanced;
        }
    }
}
