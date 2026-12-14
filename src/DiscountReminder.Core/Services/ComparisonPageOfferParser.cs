using System.Text.Json;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using DiscountReminder.Core.Scraping;

namespace DiscountReminder.Core.Services;

public static class ComparisonPageOfferParser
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

        // 1. JSON-LD AggregateOffer / Offer list (used by ceneje.si, billiger.de, idealo, jeftinije.hr, etc.)
        ExtractJsonLdOffers(doc, pageUrl, results);

        // 2. HTML Offer rows (ceneje.si, jeftinije.hr, idealo, geizhals, generic comparison tables)
        if (results.Count == 0)
        {
            ExtractHtmlOfferRows(doc, pageUri, pageUrl, results);
        }

        // 3. Single-store product page fallback (e.g. user opened BigBang.si or Mimovrste product directly)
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
            JsonValueKind.String => UniversalShopProvider.TryParseFlexiblePriceToCents(priceProp.GetString()),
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

                var href = row.QuerySelector("a[href]")?.GetAttribute("href");
                var offerUrl = pageUrl;
                if (!string.IsNullOrWhiteSpace(href) && pageUri is not null && Uri.TryCreate(pageUri, href, out var abs))
                {
                    offerUrl = abs.AbsoluteUri;
                }

                results.Add((seller, priceCents.Value, "EUR", offerUrl));
            }

            if (results.Count > 0)
            {
                return;
            }
        }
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
            var parsed = UniversalShopProvider.TryParseFlexiblePriceToCents(raw);
            if (parsed.HasValue)
            {
                return parsed;
            }
        }

        return null;
    }
}
