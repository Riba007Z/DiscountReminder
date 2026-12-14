using DiscountReminder.Core.Models;

namespace DiscountReminder.Core.Services;

public interface IBrowserFallbackFetcher
{
    Task<ProductFetchResult?> FetchViaVisibleBrowserAsync(TrackedItem item, CancellationToken ct = default);
}
