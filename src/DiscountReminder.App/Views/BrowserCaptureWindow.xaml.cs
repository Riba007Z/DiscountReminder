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
    private readonly bool _autoCapture;
    private readonly bool _silentBackground;
    private bool _autoCaptureAttempted;

    private string? _capturedImageUrl;
    private int? _capturedOriginalPriceCents;
    private int? _capturedDiscountPercent;
    private CancellationTokenSource? _silentTimeoutCts;

    public BrowserCaptureWindow(
        string url,
        AmazonDeShopProvider amazonProvider,
        UniversalShopProvider universalProvider,
        TrackedItem? existingItem = null,
        bool autoCapture = false,
        bool silentBackground = false)
    {
        _initialUrl = NormalizeUrl(url);
        _amazonProvider = amazonProvider;
        _universalProvider = universalProvider;
        _autoCapture = autoCapture;
        _silentBackground = silentBackground;

        InitializeComponent();
        UrlLabel.Text = _initialUrl;

        if (_silentBackground)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -32000;
            Top = -32000;
            ShowInTaskbar = false;
            ShowActivated = false;
            Opacity = 0;
        }

        if (existingItem is not null)
        {
            TitleInput.Text = existingItem.Title;
            _preserveExistingTitle = !string.IsNullOrWhiteSpace(existingItem.Title);
            _capturedImageUrl = existingItem.ImageUrl;
            SelectCurrency(existingItem.Currency);
            SaveButton.Content = "Update Item";
        }

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_silentTimeoutCts is not null)
        {
            _silentTimeoutCts.Cancel();
            _silentTimeoutCts.Dispose();
            _silentTimeoutCts = null;
        }

        try
        {
            WebView.Dispose();
        }
        catch
        {
            // Ignore WebView disposal errors during window teardown
        }
    }

    private void CloseWithResult(bool result)
    {
        if (!_silentBackground)
        {
            DialogResult = result;
        }

        Close();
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

            WebView.CoreWebView2.NavigationCompleted += async (_, args) =>
            {
                await Dispatcher.InvokeAsync(async () =>
                {
                    UrlLabel.Text = WebView.Source?.AbsoluteUri ?? _initialUrl;

                    if (_autoCapture && !_autoCaptureAttempted && args.IsSuccess)
                    {
                        _autoCaptureAttempted = true;
                        await TryReadPageAsync(autoSaveIfFound: true);
                        return;
                    }

                    if (_silentBackground)
                    {
                        CloseWithResult(false);
                        return;
                    }

                    CaptureStatusText.Text = args.IsSuccess
                        ? "Page loaded! Click 'Read Price from Page' to auto-detect title & price (or type them below)."
                        : "Page finished with warnings — if it looks loaded above, click 'Read Price from Page'.";
                });
            };

            if (_silentBackground)
            {
                _silentTimeoutCts = new CancellationTokenSource();
                _ = CloseSilentAfterTimeoutAsync(_silentTimeoutCts.Token);
            }

            WebView.Source = new Uri(_initialUrl);
        }
        catch (Exception ex)
        {
            if (_silentBackground)
            {
                CloseWithResult(false);
                return;
            }
            CaptureStatusText.Text = $"Could not start Edge WebView2: {ex.Message}. You can still type Title & Price below and Save.";
        }
    }

    private async Task CloseSilentAfterTimeoutAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(12), ct);
            await Dispatcher.InvokeAsync(() =>
            {
                if (IsLoaded && CapturedResult is null)
                {
                    CloseWithResult(false);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Window closed before timeout elapsed
        }
    }

    private async void OnReadPageClick(object sender, RoutedEventArgs e)
    {
        await TryReadPageAsync(autoSaveIfFound: false);
    }

    private async Task TryReadPageAsync(bool autoSaveIfFound)
    {
        if (WebView.CoreWebView2 is null)
        {
            CaptureStatusText.Text = "Browser is still starting — please wait a second and try again.";
            return;
        }

        ReadPageButton.IsEnabled = false;
        CaptureStatusText.Text = autoSaveIfFound
            ? "Auto-reading product price from page..."
            : "Reading product details from page...";
        try
        {
            var jsonHtml = await WebView.CoreWebView2.ExecuteScriptAsync("document.documentElement.outerHTML");
            var html = JsonSerializer.Deserialize<string>(jsonHtml) ?? string.Empty;
            var docTitle = WebView.CoreWebView2.DocumentTitle;

            // Never auto-process or wait out anti-bot/CAPTCHA challenges — let the user handle it directly
            if (UniversalShopProvider.IsAntiBotChallengePage(html, docTitle))
            {
                if (_silentBackground)
                {
                    CloseWithResult(false);
                    return;
                }

                CaptureStatusText.Text =
                    "Human verification check detected. Please complete it yourself above, then click 'Read Price from Page'.";
                return;
            }

            var currentUri = WebView.Source ?? new Uri(_initialUrl);

            ProductFetchResult parsed = _amazonProvider.CanHandleUrl(currentUri)
                ? _amazonProvider.ParseHtml(html)
                : _universalProvider.ParseHtml(html, currentUri);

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

                if (autoSaveIfFound && !string.IsNullOrWhiteSpace(TitleInput.Text))
                {
                    SaveAndClose();
                    return;
                }

                var formatted = CurrencyFormatter.FormatCents(parsed.CurrentPriceCents, parsed.Currency);
                var discountText = parsed.DiscountPercent.HasValue ? $" (-{parsed.DiscountPercent.Value}%)" : string.Empty;
                CaptureStatusText.Text = $"Detected {formatted}{discountText}! Review below and click '{SaveButton.Content}'.";
            }
            else
            {
                if (_silentBackground)
                {
                    CloseWithResult(false);
                    return;
                }

                if (string.IsNullOrWhiteSpace(TitleInput.Text))
                {
                    TitleInput.Text = docTitle ?? string.Empty;
                }

                CaptureStatusText.Text =
                    $"{parsed.ErrorMessage ?? "Could not auto-detect price."} You can type the price below and click '{SaveButton.Content}'.";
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
        SaveAndClose();
    }

    private void SaveAndClose()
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

        CloseWithResult(true);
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
