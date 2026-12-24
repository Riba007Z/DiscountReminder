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

        var tcs = new TaskCompletionSource<ProductFetchResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        BrowserCaptureWindow? win = null;

        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            if (ct.IsCancellationRequested)
            {
                tcs.TrySetResult(null);
                return;
            }

            win = new BrowserCaptureWindow(
                item.Url,
                _amazonProvider,
                _universalProvider,
                existingItem: item,
                autoCapture: true,
                silentBackground: true);

            win.Closed += (_, _) => tcs.TrySetResult(win.CapturedResult);
            win.Show();
        });

        using var reg = ct.Register(() =>
        {
            var currentWin = win;
            if (currentWin is not null)
            {
                _ = Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (currentWin.IsLoaded)
                    {
                        currentWin.Close();
                    }
                });
            }
        });

        return await tcs.Task.ConfigureAwait(false);
    }
}
