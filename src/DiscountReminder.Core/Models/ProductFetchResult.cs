namespace DiscountReminder.Core.Models;

public enum FetchErrorKind
{
    None,
    InvalidUrl,
    UnsupportedShop,
    RateLimitedOrBlocked,
    Unavailable,
    NetworkOrParseError
}

public sealed record ProductFetchResult(
    bool IsSuccess,
    string? Title,
    string? ImageUrl,
    int? CurrentPriceCents,
    int? OriginalPriceCents,
    int? DiscountPercent,
    string Currency,
    FetchErrorKind ErrorKind,
    string? ErrorMessage)
{
    public static ProductFetchResult Success(
        string title,
        string? imageUrl,
        int currentPriceCents,
        int? originalPriceCents = null,
        int? discountPercent = null,
        string currency = "EUR") =>
        new(true, title, imageUrl, currentPriceCents, originalPriceCents, discountPercent, currency, FetchErrorKind.None, null);

    public static ProductFetchResult Failure(FetchErrorKind errorKind, string errorMessage) =>
        new(false, null, null, null, null, null, "EUR", errorKind, errorMessage);
}
