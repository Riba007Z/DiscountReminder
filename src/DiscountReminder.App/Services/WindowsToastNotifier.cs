using System.Globalization;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Services;
using Microsoft.Toolkit.Uwp.Notifications;

namespace DiscountReminder.App.Services;

public sealed class WindowsToastNotifier : IToastNotifier
{
    private static readonly CultureInfo GermanCulture = CultureInfo.GetCultureInfo("de-DE");

    public void ShowPriceAlert(
        TrackedItem item,
        NotificationKind kind,
        int oldPriceCents,
        int newPriceCents,
        int? discountPercent)
    {
        try
        {
            var oldText = FormatEur(oldPriceCents);
            var newText = FormatEur(newPriceCents);
            var discountSuffix = discountPercent.HasValue ? $" (-{discountPercent.Value}%)" : string.Empty;

            var headline = kind == NotificationKind.HistoricalLow
                ? $"★ Historical Low! {item.Title}"
                : $"Price Drop! {item.Title}";

            var body = kind == NotificationKind.HistoricalLow
                ? $"New lowest recorded price: {newText}{discountSuffix} (previous low {oldText})"
                : $"Now {newText}{discountSuffix} (was {oldText})";

            new ToastContentBuilder()
                .AddArgument("action", "openDeal")
                .AddArgument("url", item.Url)
                .AddText(headline)
                .AddText(body)
                .AddButton(new ToastButton()
                    .SetContent("Open Deal")
                    .AddArgument("action", "openDeal")
                    .AddArgument("url", item.Url))
                .Show();
        }
        catch
        {
            // Never crash background checks if Windows notification service is unavailable
        }
    }

    private static string FormatEur(int cents) =>
        (cents / 100.0m).ToString("C2", GermanCulture);
}
