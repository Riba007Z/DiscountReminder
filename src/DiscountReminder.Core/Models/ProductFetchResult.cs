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
    string? ErrorMessage,
    string? Ean = null,
    bool IsInStock = true)
{
    public static ProductFetchResult Success(
        string title,
        string? imageUrl,
        int currentPriceCents,
        int? originalPriceCents = null,
        int? discountPercent = null,
        string currency = "EUR",
        string? ean = null,
        bool isInStock = true) =>
        new(true, title, imageUrl, currentPriceCents, originalPriceCents, discountPercent, currency, FetchErrorKind.None, null, ean, isInStock);

    public static ProductFetchResult Failure(FetchErrorKind errorKind, string errorMessage) =>
        new(false, null, null, null, null, null, "EUR", errorKind, errorMessage, null, errorKind != FetchErrorKind.Unavailable);
}
