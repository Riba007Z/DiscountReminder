using System.Net;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using DiscountReminder.Core.Models;

namespace DiscountReminder.Core.Scraping;

public sealed partial class AmazonDeShopProvider : IShopProvider
{
    private readonly HttpClient _httpClient;

    public AmazonDeShopProvider(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public string ShopId => "amazon.de";
    public string DisplayName => "Amazon.de";

    public bool CanHandleUrl(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        return host == "amazon.de"
            || host == "www.amazon.de"
            || host == "m.amazon.de"
            || host == "amzn.eu"
            || host == "amzn.to";
    }

    public async Task<Uri> ResolveFinalUriAsync(Uri uri, CancellationToken ct = default)
    {
        var host = uri.Host.ToLowerInvariant();
        if (host != "amzn.eu" && host != "amzn.to")
        {
            return uri;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            return response.RequestMessage?.RequestUri ?? uri;
        }
        catch
        {
            return uri;
        }
    }

    public string? TryExtractExternalId(Uri uri)
    {
        var match = AsinRegex().Match(uri.AbsolutePath);
        return match.Success ? match.Groups[1].Value.ToUpperInvariant() : null;
    }

    public string BuildCanonicalUrl(string externalId) =>
        $"https://www.amazon.de/dp/{externalId.ToUpperInvariant()}";

    public async Task<ProductFetchResult> FetchProductAsync(string url, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !CanHandleUrl(uri))
        {
            return ProductFetchResult.Failure(FetchErrorKind.InvalidUrl, "Please enter a valid Amazon.de product URL.");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            request.Headers.TryAddWithoutValidation("Accept",
                "text/html,application/xhtml+xml,application/xml;q=0.9,image/webp,*/*;q=0.8");
            request.Headers.TryAddWithoutValidation("Accept-Language", "de-DE,de;q=0.9,en-US;q=0.8,en;q=0.7");

            using var response = await _httpClient.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.TooManyRequests || response.StatusCode == HttpStatusCode.ServiceUnavailable)
            {
                return ProductFetchResult.Failure(
                    FetchErrorKind.RateLimitedOrBlocked,
                    $"Amazon.de temporarily throttled the request ({(int)response.StatusCode}).");
            }

            if (!response.IsSuccessStatusCode)
            {
                return ProductFetchResult.Failure(
                    FetchErrorKind.NetworkOrParseError,
                    $"Amazon.de returned HTTP {(int)response.StatusCode}.");
            }

            var html = await response.Content.ReadAsStringAsync(ct);
            return ParseHtml(html);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return ProductFetchResult.Failure(FetchErrorKind.NetworkOrParseError, "Request to Amazon.de timed out.");
        }
        catch (HttpRequestException ex)
        {
            return ProductFetchResult.Failure(FetchErrorKind.NetworkOrParseError, $"Network error: {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            return ProductFetchResult.Failure(FetchErrorKind.NetworkOrParseError, $"Response error: {ex.Message}");
        }
    }

    public ProductFetchResult ParseHtml(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return ProductFetchResult.Failure(FetchErrorKind.NetworkOrParseError, "Received empty response from Amazon.de.");
        }

        if (html.Contains("/errors/validateCaptcha", StringComparison.OrdinalIgnoreCase)
            || html.Contains("captchacharacters", StringComparison.OrdinalIgnoreCase))
        {
            return ProductFetchResult.Failure(
                FetchErrorKind.RateLimitedOrBlocked,
                "Amazon.de returned a bot-check page. Will retry on the next check.");
        }

        var parser = new HtmlParser();
        using var doc = parser.ParseDocument(html);

        var title = doc.QuerySelector("#productTitle")?.TextContent.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            return ProductFetchResult.Failure(FetchErrorKind.NetworkOrParseError, "Could not find product title on page.");
        }

        var imageEl = doc.QuerySelector("#landingImage") ?? doc.QuerySelector("#imgBlkFront");
        var imageUrl = imageEl?.GetAttribute("data-old-hires");
        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            imageUrl = imageEl?.GetAttribute("src");
        }

        var currentPriceCents = ExtractCurrentPriceCents(doc);
        if (!currentPriceCents.HasValue)
        {
            var availability = doc.QuerySelector("#availability")?.TextContent ?? string.Empty;
            if (availability.Contains("nicht verfügbar", StringComparison.OrdinalIgnoreCase)
                || availability.Contains("currently unavailable", StringComparison.OrdinalIgnoreCase))
            {
                return ProductFetchResult.Failure(FetchErrorKind.Unavailable, "Currently unavailable on Amazon.de.");
            }

            return ProductFetchResult.Failure(FetchErrorKind.Unavailable, "Price not currently listed on Amazon.de.");
        }

        var originalPriceCents = ExtractFirstValidPriceCents(doc,
        [
            "#corePriceDisplay_desktop_feature_div .basisPrice .a-offscreen",
            "#corePriceDisplay_desktop_feature_div .a-text-price .a-offscreen",
            "#corePrice_feature_div .basisPrice .a-offscreen",
            "#corePrice_feature_div .a-text-price .a-offscreen"
        ]);
        int? discountPercent = null;

        if (originalPriceCents.HasValue && originalPriceCents.Value > currentPriceCents.Value)
        {
            discountPercent = (int)Math.Round(
                (originalPriceCents.Value - currentPriceCents.Value) * 100.0 / originalPriceCents.Value,
                0,
                MidpointRounding.AwayFromZero);
        }
        else
        {
            originalPriceCents = null;
        }

        return ProductFetchResult.Success(
            title: title,
            imageUrl: string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl,
            currentPriceCents: currentPriceCents.Value,
            originalPriceCents: originalPriceCents,
            discountPercent: discountPercent,
            currency: "EUR");
    }

    private static int? ExtractCurrentPriceCents(AngleSharp.Html.Dom.IHtmlDocument doc)
    {
        var offscreenPrice = ExtractFirstValidPriceCents(doc,
        [
            "#corePriceDisplay_desktop_feature_div .apex-pricetopay-value .a-offscreen",
            "#corePriceDisplay_desktop_feature_div .priceToPay .a-offscreen",
            "#corePrice_feature_div .apex-pricetopay-value .a-offscreen",
            "#corePriceDisplay_desktop_feature_div .a-price:not(.a-text-price) .a-offscreen",
            "#corePrice_feature_div .a-price:not(.a-text-price) .a-offscreen",
            "#priceblock_dealprice",
            "#priceblock_ourprice"
        ]);

        if (offscreenPrice.HasValue)
        {
            return offscreenPrice;
        }

        // Fallback for Amazon's split whole + fraction markup when .a-offscreen is blank
        foreach (var containerSelector in new[]
        {
            "#corePriceDisplay_desktop_feature_div .priceToPay",
            "#corePriceDisplay_desktop_feature_div .apex-pricetopay-value",
            "#corePrice_feature_div .apex-pricetopay-value",
            "#corePriceDisplay_desktop_feature_div .a-price:not(.a-text-price)",
            "#corePrice_feature_div .a-price:not(.a-text-price)"
        })
        {
            var container = doc.QuerySelector(containerSelector);
            if (container is null)
            {
                continue;
            }

            var whole = container.QuerySelector(".a-price-whole")?.TextContent.Trim().TrimEnd(',', '.');
            var fraction = container.QuerySelector(".a-price-fraction")?.TextContent.Trim();
            if (!string.IsNullOrWhiteSpace(whole))
            {
                var combined = string.IsNullOrWhiteSpace(fraction) ? whole : $"{whole},{fraction}";
                var parsed = GermanPriceParser.TryParseToCents(combined);
                if (parsed.HasValue)
                {
                    return parsed;
                }
            }
        }

        return null;
    }

    private static int? ExtractFirstValidPriceCents(AngleSharp.Html.Dom.IHtmlDocument doc, string[] selectors)
    {
        foreach (var selector in selectors)
        {
            foreach (var el in doc.QuerySelectorAll(selector))
            {
                var parsed = GermanPriceParser.TryParseToCents(el.TextContent);
                if (parsed.HasValue)
                {
                    return parsed;
                }
            }
        }

        return null;
    }

    [GeneratedRegex(@"/(?:dp|gp/product|gp/aw/d)/([A-Za-z0-9]{10})(?:[/?#]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex AsinRegex();
}
