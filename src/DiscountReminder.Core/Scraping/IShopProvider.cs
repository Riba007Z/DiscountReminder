using DiscountReminder.Core.Models;

namespace DiscountReminder.Core.Scraping;

public interface IShopProvider
{
    string ShopId { get; }
    string DisplayName { get; }
    string GetStoreIdForUrl(Uri uri) => ShopId;
    bool CanHandleUrl(Uri uri);
    Task<Uri> ResolveFinalUriAsync(Uri uri, CancellationToken ct = default) => Task.FromResult(uri);
    string? TryExtractExternalId(Uri uri);
    string BuildCanonicalUrl(string externalId);
    string BuildCanonicalUrl(Uri resolvedUri, string externalId) => BuildCanonicalUrl(externalId);
    Task<ProductFetchResult> FetchProductAsync(string url, CancellationToken ct = default);
}
