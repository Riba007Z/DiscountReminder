using DiscountReminder.App.Views;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using DiscountReminder.Core.Services;
using Application = System.Windows.Application;

namespace DiscountReminder.App.Services;

public sealed class WebViewBrowserFallbackFetcher : IBrowserFallbackFetcher
{
    private readonly AmazonDeShopProvider _amazonProvider;
    private readonly UniversalShopProvider _universalProvider;

    public WebViewBrowserFallbackFetcher(
        AmazonDeShopProvider amazonProvider,
        UniversalShopProvider universalProvider)
    {
        _amazonProvider = amazonProvider;
        _universalProvider = universalProvider;
    }

    public async Task<ProductFetchResult?> FetchViaVisibleBrowserAsync(TrackedItem item, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested || Application.Current is null)
        {
            return null;
        }

        return await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            var win = new BrowserCaptureWindow(
                item.Url,
                _amazonProvider,
                _universalProvider,
                existingItem: item,
                autoCapture: true,
                silentBackground: true);

            return win.ShowDialog() == true ? win.CapturedResult : null;
        });
    }
}
