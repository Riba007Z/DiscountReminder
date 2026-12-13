namespace DiscountReminder.Core.Models;

public sealed record PricePoint(
    long Id,
    long ItemId,
    DateOnly RecordedDate,
    int PriceCents,
    int? OriginalPriceCents,
    DateTimeOffset RecordedUtc);
