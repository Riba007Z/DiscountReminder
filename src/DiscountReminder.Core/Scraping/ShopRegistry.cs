namespace DiscountReminder.Core.Scraping;

public sealed class ShopRegistry
{
    private readonly List<IShopProvider> _providers;

    public ShopRegistry(IEnumerable<IShopProvider> providers)
    {
        _providers = providers.ToList();
    }

    public IReadOnlyList<IShopProvider> All => _providers;

    public IShopProvider? GetById(string shopId) =>
        _providers.FirstOrDefault(p => string.Equals(p.ShopId, shopId, StringComparison.OrdinalIgnoreCase));

    public IShopProvider? ResolveForUrl(Uri uri) =>
        _providers.FirstOrDefault(p => p.CanHandleUrl(uri));
}
