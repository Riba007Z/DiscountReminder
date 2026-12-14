using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using Microsoft.Web.WebView2.Core;
using Wpf.Ui.Controls;

namespace DiscountReminder.App.Views;

public partial class BrowserCaptureWindow : FluentWindow
{
    private readonly string _initialUrl;
    private readonly AmazonDeShopProvider _amazonProvider;
    private readonly UniversalShopProvider _universalProvider;
    private readonly bool _preserveExistingTitle;

    private string? _capturedImageUrl;
    private int? _capturedOriginalPriceCents;
    private int? _capturedDiscountPercent;

    public BrowserCaptureWindow(
        string url,
        AmazonDeShopProvider amazonProvider,
        UniversalShopProvider universalProvider,
        TrackedItem? existingItem = null)
    {
        _initialUrl = NormalizeUrl(url);
        _amazonProvider = amazonProvider;
        _universalProvider = universalProvider;

        InitializeComponent();
        UrlLabel.Text = _initialUrl;

        if (existingItem is not null)
        {
            TitleInput.Text = existingItem.Title;
            _preserveExistingTitle = !string.IsNullOrWhiteSpace(existingItem.Title);
            _capturedImageUrl = existingItem.ImageUrl;
            SelectCurrency(existingItem.Currency);
            SaveButton.Content = "Update Item";
        }

        Loaded += OnLoaded;
    }

    public string CapturedUrl { get; private set; } = string.Empty;
    public ProductFetchResult? CapturedResult { get; private set; }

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

            WebView.CoreWebView2.NavigationCompleted += (_, args) =>
            {
                Dispatcher.Invoke(() =>
                {
                    UrlLabel.Text = WebView.Source?.AbsoluteUri ?? _initialUrl;
                    CaptureStatusText.Text = args.IsSuccess
                        ? "Page loaded! Click 'Read Price from Page' to auto-detect title & price (or type them below)."
                        : "Page finished with warnings — if it looks loaded above, click 'Read Price from Page'.";
                });
            };

            WebView.Source = new Uri(_initialUrl);
        }
        catch (Exception ex)
        {
            CaptureStatusText.Text = $"Could not start Edge WebView2: {ex.Message}. You can still type Title & Price below and Save.";
        }
    }

    private async void OnReadPageClick(object sender, RoutedEventArgs e)
    {
        if (WebView.CoreWebView2 is null)
        {
            CaptureStatusText.Text = "Browser is still starting — please wait a second and try again.";
            return;
        }

        ReadPageButton.IsEnabled = false;
        CaptureStatusText.Text = "Reading product details from page...";
        try
        {
            var jsonHtml = await WebView.CoreWebView2.ExecuteScriptAsync("document.documentElement.outerHTML");
            var html = JsonSerializer.Deserialize<string>(jsonHtml) ?? string.Empty;
            var currentUri = WebView.Source ?? new Uri(_initialUrl);

            ProductFetchResult parsed;
            if (_amazonProvider.CanHandleUrl(currentUri))
            {
                parsed = _amazonProvider.ParseHtml(html);
            }
            else
            {
                parsed = _universalProvider.ParseHtml(html, currentUri);
            }

            if (parsed.IsSuccess && parsed.CurrentPriceCents.HasValue)
            {
                if (!_preserveExistingTitle || string.IsNullOrWhiteSpace(TitleInput.Text))
                {
                    TitleInput.Text = parsed.Title ?? string.Empty;
                }

                PriceInput.Text = (parsed.CurrentPriceCents.Value / 100.0m).ToString("F2", CultureInfo.GetCultureInfo("de-DE"));
                SelectCurrency(parsed.Currency);
                _capturedImageUrl = string.IsNullOrWhiteSpace(parsed.ImageUrl) ? _capturedImageUrl : parsed.ImageUrl;
                _capturedOriginalPriceCents = parsed.OriginalPriceCents;
                _capturedDiscountPercent = parsed.DiscountPercent;

                var formatted = CurrencyFormatter.FormatCents(parsed.CurrentPriceCents, parsed.Currency);
                var discountText = parsed.DiscountPercent.HasValue ? $" (-{parsed.DiscountPercent.Value}%)" : string.Empty;
                CaptureStatusText.Text = $"Detected {formatted}{discountText}! Review below and click '{SaveButton.Content}'.";
            }
            else
            {
                if (string.IsNullOrWhiteSpace(TitleInput.Text))
                {
                    TitleInput.Text = WebView.CoreWebView2.DocumentTitle ?? string.Empty;
                }

                CaptureStatusText.Text =
                    $"{parsed.ErrorMessage ?? "Could not auto-detect price."} You can type the price below and click 'Save to Wishlist'.";
            }
        }
        catch (Exception ex)
        {
            CaptureStatusText.Text = $"Read failed: {ex.Message}. You can still type Title & Price below and Save.";
        }
        finally
        {
            ReadPageButton.IsEnabled = true;
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var title = TitleInput.Text.Trim();
        var priceCents = UniversalShopProvider.TryParseFlexiblePriceToCents(PriceInput.Text);
        var currency = (CurrencyCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "EUR";

        if (string.IsNullOrWhiteSpace(title))
        {
            CaptureStatusText.Text = "Please enter or detect a product title before saving.";
            return;
        }

        if (!priceCents.HasValue)
        {
            CaptureStatusText.Text = "Please enter a valid price (e.g. 79,99 or 79.99) before saving.";
            return;
        }

        int? orig = _capturedOriginalPriceCents;
        int? disc = _capturedDiscountPercent;
        if (!orig.HasValue || orig.Value <= priceCents.Value)
        {
            orig = null;
            disc = null;
        }

        CapturedUrl = WebView.Source?.AbsoluteUri ?? _initialUrl;
        CapturedResult = ProductFetchResult.Success(
            title: title,
            imageUrl: _capturedImageUrl,
            currentPriceCents: priceCents.Value,
            originalPriceCents: orig,
            discountPercent: disc,
            currency: currency);

        DialogResult = true;
        Close();
    }

    private void SelectCurrency(string? currency)
    {
        var target = (currency ?? "EUR").Trim().ToUpperInvariant();
        for (var i = 0; i < CurrencyCombo.Items.Count; i++)
        {
            if (CurrencyCombo.Items[i] is ComboBoxItem item
                && string.Equals(item.Content?.ToString(), target, StringComparison.OrdinalIgnoreCase))
            {
                CurrencyCombo.SelectedIndex = i;
                return;
            }
        }
    }

    private static string NormalizeUrl(string raw)
    {
        var trimmed = raw.Trim();
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return "https://" + trimmed;
        }

        return trimmed;
    }
}
