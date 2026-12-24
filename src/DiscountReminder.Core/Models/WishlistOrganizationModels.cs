namespace DiscountReminder.Core.Models;

public sealed record ItemGroup(
    long Id,
    string Name,
    DateTimeOffset CreatedUtc,
    bool ExcludeFromTotal = false,
    string ColorHex = "#60A5FA",
    int SortOrder = 0);

public sealed record TrackedItemSource(
    long Id,
    long ItemId,
    string SourceName,
    string Url,
    string ColorHex,
    string Currency,
    int? CurrentPriceCents,
    DateTimeOffset? LastCheckedUtc,
    DateTimeOffset CreatedUtc)
{
    public string FormattedCurrentPrice => CurrencyFormatter.FormatCents(CurrentPriceCents, Currency);
}

public sealed record SourcePricePoint(
    long Id,
    long SourceId,
    DateOnly RecordedDate,
    int PriceCents,
    DateTimeOffset RecordedUtc);

public enum WishlistSortOption
{
    RecentlyAdded,
    PriorityHighToLow,
    PriorityLowToHigh,
    NameAsc,
    NameDesc,
    PriceLowToHigh,
    PriceHighToLow,
    BiggestDiscount,
    Custom
}

public enum SearchSortOption
{
    Relevance,
    PriceLowToHigh,
    PriceHighToLow,
    NameAsc,
    NameDesc
}
