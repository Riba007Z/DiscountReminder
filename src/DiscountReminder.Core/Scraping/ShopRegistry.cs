namespace DiscountReminder.Core.Scraping;

public sealed class ShopRegistry
{
    private readonly List<IShopProvider> _providers;

    public ShopRegistry(IEnumerable<IShopProvider> providers)
    {
        // Keep dedicated shop providers ahead of the universal fallback
        _providers = providers
            .OrderBy(p => string.Equals(p.ShopId, UniversalShopProvider.UniversalId, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ToList();
    }

    public IReadOnlyList<IShopProvider> All => _providers;

    public IShopProvider? GetById(string shopId) =>
        _providers.FirstOrDefault(p => string.Equals(p.ShopId, shopId, StringComparison.OrdinalIgnoreCase))
        ?? _providers.FirstOrDefault(p => Uri.TryCreate($"https://{shopId}/", UriKind.Absolute, out var uri)
            && !string.Equals(p.ShopId, UniversalShopProvider.UniversalId, StringComparison.OrdinalIgnoreCase)
            && p.CanHandleUrl(uri))
        ?? _providers.FirstOrDefault(p => string.Equals(p.ShopId, UniversalShopProvider.UniversalId, StringComparison.OrdinalIgnoreCase));

    public IShopProvider? ResolveForUrl(Uri uri) =>
        _providers.FirstOrDefault(p => p.CanHandleUrl(uri));
}
