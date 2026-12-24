using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using DiscountReminder.Core.Scraping;

namespace DiscountReminder.Core.Services;

public static partial class ComparisonPageOfferParser
{
    public static IReadOnlyList<(string Seller, int PriceCents, string Currency, string Url)> ParseOffers(
        string html,
        string pageUrl)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return [];
        }

        var parser = new HtmlParser();
        using var doc = parser.ParseDocument(html);
        Uri.TryCreate(pageUrl, UriKind.Absolute, out var pageUri);

        var results = new List<(string Seller, int PriceCents, string Currency, string Url)>();

        // 1. JSON-LD AggregateOffer / Offer list (ceneje.si, billiger.de, idealo, jeftinije.hr, etc.)
        ExtractJsonLdOffers(doc, pageUrl, results);

        // 2. Known HTML Offer rows
        if (results.Count == 0)
        {
            ExtractHtmlOfferRows(doc, pageUri, pageUrl, results);
        }

        // 3. Heuristic DOM scanner for hashed/Tailwind comparison pages (e.g. ceneje.si store rows)
        if (results.Count == 0)
        {
            ExtractHeuristicStoreRows(doc, pageUri, pageUrl, results);
        }

        // 4. Search-page "od XX,XX €" / "ab XX,XX €" card fallback (e.g. ceneje.si search page before clicking in)
        if (results.Count == 0)
        {
            ExtractSearchPageLowestOffer(doc, pageUri, pageUrl, results);
        }

        // 5. Single-store product page fallback (e.g. user opened BigBang.si or Mimovrste product directly)
        if (results.Count == 0 && pageUri is not null)
        {
            var universal = new UniversalShopProvider(new HttpClient());
            var single = universal.ParseHtml(html, pageUri);
            if (single.IsSuccess && single.CurrentPriceCents.HasValue)
            {
                var storeName = universal.GetStoreIdForUrl(pageUri);
                results.Add((storeName, single.CurrentPriceCents.Value, single.Currency, pageUrl));
            }
        }

        return results;
    }

    public static int? ExtractEmbeddedPriceCents(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        // Skip shipping/delivery lines
        if (raw.Contains("dostav", StringComparison.OrdinalIgnoreCase)
            || raw.Contains("poštnin", StringComparison.OrdinalIgnoreCase)
            || raw.Contains("postnin", StringComparison.OrdinalIgnoreCase)
            || raw.Contains("versand", StringComparison.OrdinalIgnoreCase)
            || raw.Contains("shipping", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var sanitized = DatePatternRegex().Replace(raw, " ");
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return null;
        }

        var direct = UniversalShopProvider.TryParseFlexiblePriceToCents(sanitized);
        if (direct.HasValue)
        {
            return direct;
        }

        var match = EmbeddedPriceRegex().Match(sanitized);
        if (!match.Success)
        {
            return null;
        }

        return UniversalShopProvider.TryParseFlexiblePriceToCents(match.Groups[1].Value);
    }

    private static void ExtractJsonLdOffers(
        IHtmlDocument doc,
        string pageUrl,
        List<(string Seller, int PriceCents, string Currency, string Url)> results)
    {
        foreach (var script in doc.QuerySelectorAll("script[type='application/ld+json']"))
        {
            var raw = script.TextContent?.Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            try
            {
                using var json = JsonDocument.Parse(raw);
                VisitJsonElement(json.RootElement, pageUrl, results);
            }
            catch (JsonException)
            {
                // Skip invalid JSON-LD
            }
        }
    }

    private static void VisitJsonElement(
        JsonElement el,
        string pageUrl,
        List<(string Seller, int PriceCents, string Currency, string Url)> results)
    {
        if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
            {
                VisitJsonElement(item, pageUrl, results);
            }
            return;
        }

        if (el.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (el.TryGetProperty("@graph", out var graph))
        {
            VisitJsonElement(graph, pageUrl, results);
        }

        if (el.TryGetProperty("offers", out var offersProp))
        {
            ExtractOfferElement(offersProp, pageUrl, results);
        }
    }

    private static void ExtractOfferElement(
        JsonElement el,
        string pageUrl,
        List<(string Seller, int PriceCents, string Currency, string Url)> results)
    {
        if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
            {
                ExtractOfferElement(item, pageUrl, results);
            }
            return;
        }

        if (el.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (el.TryGetProperty("offers", out var nested))
        {
            ExtractOfferElement(nested, pageUrl, results);
        }

        if (el.TryGetProperty("availability", out var avail)
            && avail.ValueKind == JsonValueKind.String
            && avail.GetString()?.Contains("OutOfStock", StringComparison.OrdinalIgnoreCase) == true)
        {
            return;
        }

        if (!el.TryGetProperty("price", out var priceProp))
        {
            return;
        }

        int? priceCents = priceProp.ValueKind switch
        {
            JsonValueKind.Number when priceProp.TryGetDecimal(out var d) && d > 0m =>
                (int)Math.Round(d * 100m, 0, MidpointRounding.AwayFromZero),
            JsonValueKind.String => ExtractEmbeddedPriceCents(priceProp.GetString()),
            _ => null
        };

        if (!priceCents.HasValue)
        {
            return;
        }

        string? seller = null;
        if (el.TryGetProperty("seller", out var sellerProp)
            && sellerProp.ValueKind == JsonValueKind.Object
            && sellerProp.TryGetProperty("name", out var sellerName)
            && sellerName.ValueKind == JsonValueKind.String)
        {
            seller = sellerName.GetString()?.Trim();
        }

        if (string.IsNullOrWhiteSpace(seller))
        {
            return;
        }

        var currency = el.TryGetProperty("priceCurrency", out var curProp) && curProp.ValueKind == JsonValueKind.String
            ? (curProp.GetString()?.Trim().ToUpperInvariant() ?? "EUR")
            : "EUR";

        var offerUrl = pageUrl;
        if (el.TryGetProperty("url", out var urlProp) && urlProp.ValueKind == JsonValueKind.String)
        {
            var u = urlProp.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(u) && Uri.TryCreate(u, UriKind.Absolute, out _))
            {
                offerUrl = u;
            }
        }

        results.Add((seller, priceCents.Value, currency, offerUrl));
    }

    private static void ExtractHtmlOfferRows(
        IHtmlDocument doc,
        Uri? pageUri,
        string pageUrl,
        List<(string Seller, int PriceCents, string Currency, string Url)> results)
    {
        var rowSelectors = new[]
        {
            ".offer-item",
            ".offer-row",
            ".c-offer",
            ".product-offer",
            "[data-testid*='offer']",
            ".offers-list li",
            "tr[class*='offer']"
        };

        foreach (var selector in rowSelectors)
        {
            var rows = doc.QuerySelectorAll(selector);
            if (rows.Length == 0)
            {
                continue;
            }

            foreach (var row in rows)
            {
                var seller = ExtractSellerNameFromRow(row);
                var priceCents = ExtractPriceFromRow(row);
                if (string.IsNullOrWhiteSpace(seller) || !priceCents.HasValue)
                {
                    continue;
                }

                var offerUrl = ResolveRowUrl(row, pageUri, pageUrl);
                results.Add((seller, priceCents.Value, "EUR", offerUrl));
            }

            if (results.Count > 0)
            {
                return;
            }
        }
    }

    private static void ExtractHeuristicStoreRows(
        IHtmlDocument doc,
        Uri? pageUri,
        string pageUrl,
        List<(string Seller, int PriceCents, string Currency, string Url)> results)
    {
        var seenContainers = new HashSet<IElement>();
        foreach (var img in doc.QuerySelectorAll("img[alt]"))
        {
            var alt = img.GetAttribute("alt")?.Trim();
            if (string.IsNullOrWhiteSpace(alt) || alt.Length < 2 || alt.Length > 45)
            {
                continue;
            }

            // Walk up 1-3 levels to find a compact offer row containing a currency price
            var container = img.ParentElement;
            for (var depth = 0; depth < 3 && container is not null; depth++, container = container.ParentElement)
            {
                if (container.TagName is "BODY" or "HTML" or "MAIN" or "SECTION" || seenContainers.Contains(container))
                {
                    continue;
                }

                // Avoid huge page-wide wrappers
                if (container.TextContent.Length > 450)
                {
                    break;
                }

                var priceCents = FindFirstCurrencyPriceInContainer(container);
                if (priceCents.HasValue && priceCents.Value >= 200)
                {
                    seenContainers.Add(container);
                    var offerUrl = ResolveRowUrl(container, pageUri, pageUrl);
                    results.Add((alt, priceCents.Value, "EUR", offerUrl));
                    break;
                }
            }
        }
    }

    private static void ExtractSearchPageLowestOffer(
        IHtmlDocument doc,
        Uri? pageUri,
        string pageUrl,
        List<(string Seller, int PriceCents, string Currency, string Url)> results)
    {
        var host = pageUri?.Host.ToLowerInvariant().Replace("www.", "") ?? "comparison";
        var candidates = new List<(int PriceCents, string Url)>();

        foreach (var el in doc.QuerySelectorAll("a, article, li, div"))
        {
            if (el.ChildElementCount > 15 || el.TextContent.Length > 300)
            {
                continue;
            }

            var text = el.TextContent;
            if (!text.Contains('€') && !text.Contains('$') && !text.Contains('£'))
            {
                continue;
            }

            if (text.Contains("od ", StringComparison.OrdinalIgnoreCase)
                || text.Contains("ab ", StringComparison.OrdinalIgnoreCase)
                || text.Contains("trgovin", StringComparison.OrdinalIgnoreCase))
            {
                var priceCents = FindFirstCurrencyPriceInContainer(el);
                if (priceCents.HasValue && priceCents.Value >= 200)
                {
                    var href = el.TagName == "A" ? el.GetAttribute("href") : el.QuerySelector("a[href]")?.GetAttribute("href");
                    var url = !string.IsNullOrWhiteSpace(href) && pageUri is not null && Uri.TryCreate(pageUri, href, out var abs)
                        ? abs.AbsoluteUri
                        : pageUrl;
                    candidates.Add((priceCents.Value, url));
                }
            }
        }

        if (candidates.Count > 0)
        {
            var best = candidates.OrderBy(c => c.PriceCents).First();
            results.Add(($"{host} (best)", best.PriceCents, "EUR", best.Url));
        }
    }

    private static int? FindFirstCurrencyPriceInContainer(IElement container)
    {
        foreach (var leaf in container.QuerySelectorAll("span, div, p, strong, b, a"))
        {
            if (leaf.ChildElementCount > 2)
            {
                continue;
            }

            var text = leaf.TextContent?.Trim();
            if (string.IsNullOrWhiteSpace(text) || (!text.Contains('€') && !text.Contains('$') && !text.Contains('£')))
            {
                continue;
            }

            var parsed = ExtractEmbeddedPriceCents(text);
            if (parsed.HasValue)
            {
                return parsed;
            }
        }

        return null;
    }

    private static string ResolveRowUrl(IElement row, Uri? pageUri, string fallbackUrl)
    {
        var href = row.QuerySelector("a[href]")?.GetAttribute("href");
        if (!string.IsNullOrWhiteSpace(href) && pageUri is not null && Uri.TryCreate(pageUri, href, out var abs))
        {
            return abs.AbsoluteUri;
        }

        return fallbackUrl;
    }

    private static string? ExtractSellerNameFromRow(IElement row)
    {
        var textSeller =
            row.QuerySelector(".merchant-name, .shop-name, .seller-name, .store-name, [data-testid*='shop'], [data-testid*='merchant']")
                ?.TextContent.Trim();

        if (!string.IsNullOrWhiteSpace(textSeller))
        {
            return textSeller;
        }

        var logoAlt = row.QuerySelector("img[alt]")?.GetAttribute("alt")?.Trim();
        if (!string.IsNullOrWhiteSpace(logoAlt) && logoAlt.Length <= 50)
        {
            return logoAlt;
        }

        return null;
    }

    private static int? ExtractPriceFromRow(IElement row)
    {
        foreach (var priceEl in row.QuerySelectorAll(".offer-price, .price, [class*='price'], [data-price-amount]"))
        {
            var raw = priceEl.GetAttribute("data-price-amount") ?? priceEl.TextContent;
            var parsed = ExtractEmbeddedPriceCents(raw);
            if (parsed.HasValue)
            {
                return parsed;
            }
        }

        return null;
    }

    [GeneratedRegex(@"\b\d{1,2}\.\d{1,2}\.\d{2,4}\b")]
    private static partial Regex DatePatternRegex();

    [GeneratedRegex(@"(\d{1,3}(?:[.\s]\d{3})*,\d{2}|\d{1,3}(?:,\d{3})*\.\d{2}|\d+[.,]\d{2})(?!\d)")]
    private static partial Regex EmbeddedPriceRegex();
}
