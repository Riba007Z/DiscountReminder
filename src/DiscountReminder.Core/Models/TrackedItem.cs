namespace DiscountReminder.Core.Models;

public sealed record TrackedItem(
    long Id,
    string ShopId,
    string ExternalId,
    string Url,
    string Title,
    string? ImageUrl,
    string Currency,
    int? CurrentPriceCents,
    int? OriginalPriceCents,
    int? DiscountPercent,
    int? LowestPriceCents,
    int? LastNotifiedPriceCents,
    DateTimeOffset? LastCheckedUtc,
    string? LastError,
    DateTimeOffset CreatedUtc,
    ProductCategory Category = ProductCategory.All,
    bool IsFavorite = false,
    long? GroupId = null,
    int? TargetPriceCents = null)
{
    public bool IsAtHistoricalLow =>
        CurrentPriceCents.HasValue &&
        LowestPriceCents.HasValue &&
        CurrentPriceCents.Value <= LowestPriceCents.Value;

    public bool IsDiscounted =>
        OriginalPriceCents.HasValue &&
        CurrentPriceCents.HasValue &&
        OriginalPriceCents.Value > CurrentPriceCents.Value;

    public bool HasTargetPrice => TargetPriceCents.HasValue && TargetPriceCents.Value > 0;

    public string FormattedCurrentPrice => CurrencyFormatter.FormatCents(CurrentPriceCents, Currency);
    public string FormattedOriginalPrice => CurrencyFormatter.FormatCents(OriginalPriceCents, Currency);
    public string FormattedLowestPrice => CurrencyFormatter.FormatCents(LowestPriceCents, Currency);
    public string FormattedTargetPrice => CurrencyFormatter.FormatCents(TargetPriceCents, Currency);
}
