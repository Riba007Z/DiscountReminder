using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using DiscountReminder.Core.Services;
using Microsoft.Web.WebView2.Core;
using Wpf.Ui.Controls;

namespace DiscountReminder.App.Views;

public partial class ComparisonCaptureWindow : FluentWindow
{
    private readonly string _initialUrl;

    public ComparisonCaptureWindow(string label, string url)
    {
        _initialUrl = url;
        InitializeComponent();
        WindowTitleBar.Title = $"Import Prices from {label}";
        UrlLabel.Text = url;
        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            try
            {
                WebView.Dispose();
            }
            catch
            {
                // Ignore WebView disposal errors during window teardown
            }
        };
    }

    public IReadOnlyList<(string Seller, int PriceCents, string Currency, string Url)> ImportedOffers { get; private set; } = [];

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DiscountReminder",
                "WebView2Profile");
            Directory.CreateDirectory(userDataFolder);

            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder);
            await WebView.EnsureCoreWebView2Async(env);

            WebView.CoreWebView2.NavigationCompleted += (_, _) =>
            {
                Dispatcher.Invoke(() =>
                {
                    UrlLabel.Text = WebView.Source?.AbsoluteUri ?? _initialUrl;
                    StatusText.Text = "Ready! Click the product you want, then click 'Import Offers into Top 5'.";
                });
            };

            WebView.Source = new Uri(_initialUrl);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not start Edge WebView2: {ex.Message}";
        }
    }

    private async void OnImportOffersClick(object sender, RoutedEventArgs e)
    {
        if (WebView.CoreWebView2 is null)
        {
            StatusText.Text = "Browser is still loading...";
            return;
        }

        ImportButton.IsEnabled = false;
        StatusText.Text = "Scanning page for store offers and prices...";
        try
        {
            var jsonHtml = await WebView.CoreWebView2.ExecuteScriptAsync("document.documentElement.outerHTML");
            var html = JsonSerializer.Deserialize<string>(jsonHtml) ?? string.Empty;
            var currentUrl = WebView.Source?.AbsoluteUri ?? _initialUrl;

            var parsed = ComparisonPageOfferParser.ParseOffers(html, currentUrl);
            if (parsed.Count == 0)
            {
                StatusText.Text = "No store prices detected on this page yet. Make sure you clicked into the specific product page, then try again.";
                return;
            }

            ImportedOffers = parsed;
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Import failed: {ex.Message}";
        }
        finally
        {
            ImportButton.IsEnabled = true;
        }
    }

    private void OnOpenExternalClick(object sender, RoutedEventArgs e)
    {
        var target = WebView.Source?.AbsoluteUri ?? _initialUrl;
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
    }
}
