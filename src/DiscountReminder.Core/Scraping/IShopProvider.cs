using DiscountReminder.Core.Models;

namespace DiscountReminder.Core.Scraping;

public interface IShopProvider
{
    string ShopId { get; }
    string DisplayName { get; }
    bool CanHandleUrl(Uri uri);
    string? TryExtractExternalId(Uri uri);
    string BuildCanonicalUrl(string externalId);
    Task<ProductFetchResult> FetchProductAsync(string url, CancellationToken ct = default);
}
