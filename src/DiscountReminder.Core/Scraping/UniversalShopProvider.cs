using System.Globalization;
using System.Net;
using System.Text.Json;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using DiscountReminder.Core.Models;

namespace DiscountReminder.Core.Scraping;

public sealed class UniversalShopProvider : IShopProvider
{
    public const string UniversalId = "universal";

    private readonly HttpClient _httpClient;

    public UniversalShopProvider(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public string ShopId => UniversalId;
    public string DisplayName => "Any Webshop";

    public string GetStoreIdForUrl(Uri uri) => NormalizeHost(uri.Host);

    public bool CanHandleUrl(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;

    public string? TryExtractExternalId(Uri uri)
    {
        var host = NormalizeHost(uri.Host);
        var path = uri.AbsolutePath.TrimEnd('/');
        if (string.IsNullOrEmpty(host))
        {
            return null;
        }

        return string.IsNullOrEmpty(path) ? host : $"{host}{path}";
    }

    public string BuildCanonicalUrl(string externalId) =>
        externalId.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        || externalId.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? externalId
            : $"https://{externalId}";

    public async Task<ProductFetchResult> FetchProductAsync(string url, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !CanHandleUrl(uri))
        {
            return ProductFetchResult.Failure(FetchErrorKind.InvalidUrl, "Please enter a valid http/https product URL.");
        }

        try
        {
            var currentUri = uri;
            HttpResponseMessage? response = null;
            const int maxManualRedirects = 5;

            for (var hop = 0; hop <= maxManualRedirects; hop++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
                request.Headers.TryAddWithoutValidation("User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
                request.Headers.TryAddWithoutValidation("Accept",
                    "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
                request.Headers.TryAddWithoutValidation("Accept-Language", "de-DE,de;q=0.9,en-US;q=0.8,en;q=0.7");

                response?.Dispose();
                response = await _httpClient.SendAsync(request, ct);

                var status = (int)response.StatusCode;
                if (status is 301 or 302 or 303 or 307 or 308
                    && response.Headers.Location is { } location
                    && hop < maxManualRedirects)
                {
                    var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                    // .NET SocketsHttpHandler blocks HTTPS->HTTP redirects (e.g., https://tradeinn.com -> http://www.tradeinn.com).
                    // Upgrade downgraded redirects to HTTPS cleanly.
                    if (currentUri.Scheme == Uri.UriSchemeHttps && nextUri.Scheme == Uri.UriSchemeHttp)
                    {
                        nextUri = new UriBuilder(nextUri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri;
                    }

                    currentUri = nextUri;
                    continue;
                }

                break;
            }

            using var finalResponse = response!;
            var finalUri = finalResponse.RequestMessage?.RequestUri ?? currentUri;

            if (finalResponse.StatusCode == HttpStatusCode.TooManyRequests
                || finalResponse.StatusCode == HttpStatusCode.Forbidden
                || finalResponse.StatusCode == HttpStatusCode.ServiceUnavailable)
            {
                return ProductFetchResult.Failure(
                    FetchErrorKind.RateLimitedOrBlocked,
                    $"{NormalizeHost(finalUri.Host)} blocked automated access (HTTP {(int)finalResponse.StatusCode}).");
            }

            if (!finalResponse.IsSuccessStatusCode)
            {
                return ProductFetchResult.Failure(
                    FetchErrorKind.NetworkOrParseError,
                    $"{NormalizeHost(finalUri.Host)} returned HTTP {(int)finalResponse.StatusCode}.");
            }

            var html = await finalResponse.Content.ReadAsStringAsync(ct);
            return ParseHtml(html, finalUri);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return ProductFetchResult.Failure(FetchErrorKind.NetworkOrParseError, $"Request to {NormalizeHost(uri.Host)} timed out.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
        {
            return ProductFetchResult.Failure(FetchErrorKind.NetworkOrParseError, $"Could not reach {NormalizeHost(uri.Host)}: {ex.Message}");
        }
    }

    public static bool IsAntiBotChallengePage(string? html, string? pageTitle = null)
    {
        if (!string.IsNullOrWhiteSpace(pageTitle)
            && (pageTitle.Contains("Just a moment", StringComparison.OrdinalIgnoreCase)
                || pageTitle.Contains("Attention Required", StringComparison.OrdinalIgnoreCase)
                || pageTitle.Contains("Verify you are human", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(html))
        {
            return false;
        }

        return html.Contains("challenges.cloudflare.com", StringComparison.OrdinalIgnoreCase)
            || html.Contains("cf-turnstile", StringComparison.OrdinalIgnoreCase)
            || html.Contains("cf-challenge", StringComparison.OrdinalIgnoreCase)
            || html.Contains("/errors/validateCaptcha", StringComparison.OrdinalIgnoreCase)
            || html.Contains("captchacharacters", StringComparison.OrdinalIgnoreCase)
            || html.Contains("g-recaptcha", StringComparison.OrdinalIgnoreCase)
            || html.Contains("h-captcha", StringComparison.OrdinalIgnoreCase);
    }

    public ProductFetchResult ParseHtml(string html, Uri pageUri)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return ProductFetchResult.Failure(FetchErrorKind.NetworkOrParseError, "Received empty response from store.");
        }

        var parser = new HtmlParser();
        using var doc = parser.ParseDocument(html);

        string? title = null;
        string? imageUrl = null;
        int? currentPriceCents = null;
        int? originalPriceCents = null;
        string currency = "EUR";
        string? ean = null;

        // 1. JSON-LD (schema.org/Product)
        foreach (var script in doc.QuerySelectorAll("script[type='application/ld+json']"))
        {
            var rawJson = script.TextContent?.Trim();
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                continue;
            }

            try
            {
                using var jsonDoc = JsonDocument.Parse(rawJson);
                if (TryExtractFromJsonLd(jsonDoc.RootElement, ref title, ref imageUrl, ref currentPriceCents, ref originalPriceCents, ref currency, ref ean))
                {
                    if (currentPriceCents.HasValue && !string.IsNullOrWhiteSpace(title))
                    {
                        break;
                    }
                }
            }
            catch (JsonException)
            {
                // Skip malformed JSON-LD blocks
            }
        }

        // 2. OpenGraph / Product Meta Tags fallback
        title ??= GetMetaContent(doc, "meta[property='og:title']", "meta[name='twitter:title']");
        imageUrl ??= GetMetaContent(doc, "meta[property='og:image']", "meta[name='twitter:image']");
        if (!currentPriceCents.HasValue)
        {
            var metaPrice = GetMetaContent(doc,
                "meta[property='product:price:amount']",
                "meta[property='og:price:amount']",
                "meta[name='twitter:data1']");
            currentPriceCents = TryParseFlexiblePriceToCents(metaPrice);
        }

        var metaCurrency = GetMetaContent(doc, "meta[property='product:price:currency']", "meta[property='og:price:currency']");
        if (!string.IsNullOrWhiteSpace(metaCurrency))
        {
            currency = metaCurrency.Trim().ToUpperInvariant();
        }

        // 3. Microdata & E-commerce platform DOM fallbacks (Magento 2, WooCommerce, Shopware, BigBang, sports/ski shops)
        title ??= doc.QuerySelector("[itemprop='name']")?.TextContent.Trim();
        title ??= doc.QuerySelector("h1")?.TextContent.Trim();
        title ??= doc.Title?.Trim();

        imageUrl ??= doc.QuerySelector("[itemprop='image']")?.GetAttribute("content")
            ?? doc.QuerySelector("[itemprop='image']")?.GetAttribute("src")
            ?? doc.QuerySelector(".product-image img, .gallery-placeholder img, .woocommerce-product-gallery img")?.GetAttribute("src");

        if (!currentPriceCents.HasValue)
        {
            var microEl = doc.QuerySelector("[itemprop='price']");
            var rawMicro = microEl?.GetAttribute("content") ?? microEl?.TextContent;
            currentPriceCents = TryParseFlexiblePriceToCents(rawMicro);
        }

        if (!currentPriceCents.HasValue)
        {
            currentPriceCents = ExtractFromEcommerceDom(doc, out var domOriginalPriceCents);
            originalPriceCents ??= domOriginalPriceCents;
        }
        else if (!originalPriceCents.HasValue)
        {
            ExtractFromEcommerceDom(doc, out var domOriginalPriceCents);
            originalPriceCents = domOriginalPriceCents;
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return ProductFetchResult.Failure(FetchErrorKind.NetworkOrParseError, $"Could not find product title on {NormalizeHost(pageUri.Host)}.");
        }

        if (!currentPriceCents.HasValue)
        {
            return ProductFetchResult.Failure(FetchErrorKind.Unavailable, $"Could not detect a product price on {NormalizeHost(pageUri.Host)}.");
        }

        if (!string.IsNullOrWhiteSpace(imageUrl) && Uri.TryCreate(pageUri, imageUrl, out var absImg))
        {
            imageUrl = absImg.AbsoluteUri;
        }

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
            title: title.Trim(),
            imageUrl: string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl,
            currentPriceCents: currentPriceCents.Value,
            originalPriceCents: originalPriceCents,
            discountPercent: discountPercent,
            currency: currency,
            ean: ean);
    }

    private static bool TryExtractFromJsonLd(
        JsonElement element,
        ref string? title,
        ref string? imageUrl,
        ref int? currentPriceCents,
        ref int? originalPriceCents,
        ref string currency,
        ref string? ean)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            var foundAny = false;
            foreach (var item in element.EnumerateArray())
            {
                if (TryExtractFromJsonLd(item, ref title, ref imageUrl, ref currentPriceCents, ref originalPriceCents, ref currency, ref ean))
                {
                    foundAny = true;
                }
            }
            return foundAny;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (element.TryGetProperty("@graph", out var graph))
        {
            return TryExtractFromJsonLd(graph, ref title, ref imageUrl, ref currentPriceCents, ref originalPriceCents, ref currency, ref ean);
        }

        if (!IsSchemaType(element, "Product") && !IsSchemaType(element, "ProductGroup"))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(title) && element.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
        {
            title = nameProp.GetString()?.Trim();
        }

        if (string.IsNullOrWhiteSpace(imageUrl) && element.TryGetProperty("image", out var imgProp))
        {
            imageUrl = ExtractImageUrl(imgProp);
        }

        if (string.IsNullOrWhiteSpace(ean))
        {
            foreach (var gtinKey in new[] { "gtin13", "gtin", "ean", "gtin14", "gtin12" })
            {
                if (element.TryGetProperty(gtinKey, out var gtinProp))
                {
                    var rawGtin = gtinProp.ValueKind == JsonValueKind.String ? gtinProp.GetString() : gtinProp.ToString();
                    var digits = new string((rawGtin ?? string.Empty).Where(char.IsDigit).ToArray());
                    if (digits.Length is >= 8 and <= 14)
                    {
                        ean = digits;
                        break;
                    }
                }
            }
        }

        if (element.TryGetProperty("offers", out var offersProp))
        {
            ExtractOfferPrice(offersProp, ref currentPriceCents, ref originalPriceCents, ref currency);
        }

        if (!currentPriceCents.HasValue && element.TryGetProperty("hasVariant", out var variantsProp))
        {
            TryExtractFromJsonLd(variantsProp, ref title, ref imageUrl, ref currentPriceCents, ref originalPriceCents, ref currency, ref ean);
        }

        return true;
    }

    private static void ExtractOfferPrice(
        JsonElement offers,
        ref int? currentPriceCents,
        ref int? originalPriceCents,
        ref string currency)
    {
        if (offers.ValueKind == JsonValueKind.Array)
        {
            foreach (var offer in offers.EnumerateArray())
            {
                ExtractOfferPrice(offer, ref currentPriceCents, ref originalPriceCents, ref currency);
                if (currentPriceCents.HasValue)
                {
                    return;
                }
            }
            return;
        }

        if (offers.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (offers.TryGetProperty("priceCurrency", out var curProp) && curProp.ValueKind == JsonValueKind.String)
        {
            var c = curProp.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(c))
            {
                currency = c.ToUpperInvariant();
            }
        }

        if (offers.TryGetProperty("price", out var priceProp))
        {
            currentPriceCents ??= TryParseJsonPrice(priceProp);
        }

        if (offers.TryGetProperty("lowPrice", out var lowProp))
        {
            currentPriceCents ??= TryParseJsonPrice(lowProp);
        }

        if (offers.TryGetProperty("highPrice", out var highProp))
        {
            originalPriceCents ??= TryParseJsonPrice(highProp);
        }

        if (!currentPriceCents.HasValue && offers.TryGetProperty("priceSpecification", out var specProp))
        {
            ExtractOfferPrice(specProp, ref currentPriceCents, ref originalPriceCents, ref currency);
        }

        if (!currentPriceCents.HasValue && offers.TryGetProperty("offers", out var nestedOffers))
        {
            ExtractOfferPrice(nestedOffers, ref currentPriceCents, ref originalPriceCents, ref currency);
        }
    }

    private static int? ExtractFromEcommerceDom(IHtmlDocument doc, out int? originalPriceCents)
    {
        originalPriceCents = null;

        // Original / strike-through price selectors (WooCommerce, Magento 2, Shopware, generic)
        foreach (var oldSel in new[]
        {
            ".price del .woocommerce-Price-amount",
            ".price del",
            ".old-price [data-price-amount]",
            ".old-price .price",
            ".list-price-price",
            ".price-old",
            ".regular-price .price",
            "s.price"
        })
        {
            var el = doc.QuerySelector(oldSel);
            if (el is null) continue;
            var raw = el.GetAttribute("data-price-amount") ?? el.TextContent;
            var parsed = TryParseFlexiblePriceToCents(raw);
            if (parsed.HasValue)
            {
                originalPriceCents = parsed;
                break;
            }
        }

        // Current / sale price selectors (WooCommerce, Magento 2, Shopware, PrestaShop, generic)
        foreach (var sel in new[]
        {
            ".price ins .woocommerce-Price-amount",
            ".price .woocommerce-Price-amount",
            ".special-price [data-price-amount]",
            ".price-final_price [data-price-amount]",
            "[data-price-type='finalPrice'][data-price-amount]",
            ".product-detail-price",
            ".current-price-value",
            ".product-price .price",
            "[data-testid*='price']",
            "[class*='product-price']",
            "[class*='ProductPrice']",
            "[class*='final-price']"
        })
        {
            foreach (var el in doc.QuerySelectorAll(sel))
            {
                var raw = el.GetAttribute("data-price-amount") ?? el.GetAttribute("content") ?? el.TextContent;
                var parsed = TryParseFlexiblePriceToCents(raw);
                if (parsed.HasValue)
                {
                    return parsed;
                }
            }
        }

        // TradeInn network (trekkinn/snowinn/bikeinn/etc.) stores EUR price in hidden input
        var tradeInnVal = doc.QuerySelector("input#precio_producto_euros")?.GetAttribute("value");
        var tradeInnPrice = TryParseFlexiblePriceToCents(tradeInnVal);
        if (tradeInnPrice.HasValue)
        {
            return tradeInnPrice;
        }

        return null;
    }

    private static int? TryParseJsonPrice(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Number when el.TryGetDecimal(out var d) && d > 0m =>
            (int)Math.Round(d * 100m, 0, MidpointRounding.AwayFromZero),
        JsonValueKind.String => TryParseFlexiblePriceToCents(el.GetString()),
        _ => null
    };

    public static int? TryParseFlexiblePriceToCents(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var cleaned = raw
            .Replace("\u00A0", " ")
            .Replace("EUR", "", StringComparison.OrdinalIgnoreCase)
            .Replace("USD", "", StringComparison.OrdinalIgnoreCase)
            .Replace("€", "")
            .Replace("$", "")
            .Replace("£", "")
            .Trim();

        if (cleaned.Length == 0 || cleaned.StartsWith('-'))
        {
            return null;
        }

        // If it uses a dot as decimal separator (e.g. "89.99" or "1,299.99"), parse invariant
        var lastDot = cleaned.LastIndexOf('.');
        var lastComma = cleaned.LastIndexOf(',');
        if (lastDot > lastComma && (cleaned.Length - lastDot - 1) is 1 or 2)
        {
            if (decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var invVal) && invVal > 0m)
            {
                return (int)Math.Round(invVal * 100m, 0, MidpointRounding.AwayFromZero);
            }
        }

        // Otherwise try German format ("78,30", "1.299,99"), then invariant integer/decimal
        var de = GermanPriceParser.TryParseToCents(cleaned);
        if (de.HasValue)
        {
            return de;
        }

        if (decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var fallbackVal) && fallbackVal > 0m)
        {
            return (int)Math.Round(fallbackVal * 100m, 0, MidpointRounding.AwayFromZero);
        }

        return null;
    }

    private static bool IsSchemaType(JsonElement obj, string expectedType)
    {
        if (!obj.TryGetProperty("@type", out var typeProp))
        {
            return false;
        }

        if (typeProp.ValueKind == JsonValueKind.String)
        {
            return string.Equals(typeProp.GetString(), expectedType, StringComparison.OrdinalIgnoreCase);
        }

        if (typeProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in typeProp.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String
                    && string.Equals(item.GetString(), expectedType, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string? ExtractImageUrl(JsonElement imgProp)
    {
        if (imgProp.ValueKind == JsonValueKind.String)
        {
            return imgProp.GetString()?.Trim();
        }

        if (imgProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in imgProp.EnumerateArray())
            {
                var found = ExtractImageUrl(item);
                if (!string.IsNullOrWhiteSpace(found))
                {
                    return found;
                }
            }
        }

        if (imgProp.ValueKind == JsonValueKind.Object && imgProp.TryGetProperty("url", out var urlProp) && urlProp.ValueKind == JsonValueKind.String)
        {
            return urlProp.GetString()?.Trim();
        }

        return null;
    }

    private static string? GetMetaContent(IHtmlDocument doc, params string[] selectors)
    {
        foreach (var sel in selectors)
        {
            var val = doc.QuerySelector(sel)?.GetAttribute("content")?.Trim();
            if (!string.IsNullOrWhiteSpace(val))
            {
                return val;
            }
        }

        return null;
    }

    private static string NormalizeHost(string host)
    {
        var lower = host.Trim().ToLowerInvariant();
        return lower.StartsWith("www.", StringComparison.Ordinal) ? lower[4..] : lower;
    }
}
