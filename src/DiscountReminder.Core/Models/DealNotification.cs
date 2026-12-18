namespace DiscountReminder.Core.Models;

public enum NotificationKind
{
    PriceDrop,
    HistoricalLow,
    TargetPriceReached,
    BackInStock
}

public sealed record DealNotification(
    long Id,
    long ItemId,
    string ItemTitle,
    string ItemUrl,
    NotificationKind Kind,
    int OldPriceCents,
    int NewPriceCents,
    int? DiscountPercent,
    bool IsRead,
    DateTimeOffset CreatedUtc);
