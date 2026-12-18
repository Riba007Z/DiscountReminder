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
    int? TargetPriceCents = null,
    int Priority = 0,
    string? Notes = null,
    string? Ean = null,
    bool IsMuted = false)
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
    public bool HasPriority => Priority is >= 1 and <= 5;
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
    public bool HasEan => !string.IsNullOrWhiteSpace(Ean);

    public string PriorityColorHex => Priority switch
    {
        1 => "#22C55E", // Green (Low)
        2 => "#84CC16", // Lime (Normal)
        3 => "#EAB308", // Yellow (Medium)
        4 => "#F97316", // Orange (High)
        5 => "#EF4444", // Red (Urgent)
        _ => "#4B5563"  // Neutral
    };

    public string PriorityBar1Color => Priority >= 1 ? PriorityColorHex : "#33888888";
    public string PriorityBar2Color => Priority >= 2 ? PriorityColorHex : "#33888888";
    public string PriorityBar3Color => Priority >= 3 ? PriorityColorHex : "#33888888";
    public string PriorityBar4Color => Priority >= 4 ? PriorityColorHex : "#33888888";
    public string PriorityBar5Color => Priority >= 5 ? PriorityColorHex : "#33888888";

    public string PriorityTooltip => Priority switch
    {
        1 => "Priority 1/5 (Low)",
        2 => "Priority 2/5 (Normal)",
        3 => "Priority 3/5 (Medium)",
        4 => "Priority 4/5 (High)",
        5 => "Priority 5/5 (Urgent)",
        _ => "No priority set"
    };

    public string FormattedCurrentPrice => CurrencyFormatter.FormatCents(CurrentPriceCents, Currency);
    public string FormattedOriginalPrice => CurrencyFormatter.FormatCents(OriginalPriceCents, Currency);
    public string FormattedLowestPrice => CurrencyFormatter.FormatCents(LowestPriceCents, Currency);
    public string FormattedTargetPrice => CurrencyFormatter.FormatCents(TargetPriceCents, Currency);
}
