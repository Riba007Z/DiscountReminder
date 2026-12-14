using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;

namespace DiscountReminder.Core.Services;

public interface IPriceComparisonService
{
    Task<ComparisonSearchResult> FindTopOffersAsync(
        string productTitle,
        int? referencePriceCents,
        CancellationToken ct = default);

    Task<ComparisonSearchResult> FindTopOffersAsync(
        TrackedItem item,
        CancellationToken ct = default) =>
        FindTopOffersAsync(item.Title, item.CurrentPriceCents, ct);
}

public sealed partial class BilligerComparisonService : IPriceComparisonService
{
    private const string BaseUrl = "https://www.billiger.de";
    private readonly HttpClient _httpClient;

    public BilligerComparisonService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<ComparisonSearchResult> FindTopOffersAsync(
        string productTitle,
        int? referencePriceCents,
        CancellationToken ct = default)
    {
        var query = BuildSearchQuery(productTitle);
        var fallbackSearchUrl = $"{BaseUrl}/search?searchstring={Uri.EscapeDataString(query)}";

        if (string.IsNullOrWhiteSpace(query))
        {
            return new ComparisonSearchResult(false, null, 0, [], fallbackSearchUrl, "Product title is empty.");
        }

        try
        {
            var pricelistPath = await SearchForPricelistPathAsync(query, ct);

            // If 6-word query didn't match, try a shorter 4-word core query
            if (pricelistPath is null)
            {
                var shorter = BuildSearchQuery(productTitle, maxWords: 4);
                if (!string.Equals(shorter, query, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(shorter))
                {
                    pricelistPath = await SearchForPricelistPathAsync(shorter, ct);
                }
            }

            if (pricelistPath is null)
            {
                return new ComparisonSearchResult(
                    false,
                    null,
                    0,
                    [],
                    fallbackSearchUrl,
                    "No matching comparison listing found automatically. You can search directly on billiger.de.");
            }

            var pricelistUrl = $"{BaseUrl}{pricelistPath}";
            var pricelistHtml = await GetHtmlAsync(pricelistUrl, ct);
            if (string.IsNullOrWhiteSpace(pricelistHtml))
            {
                return new ComparisonSearchResult(
                    false,
                    null,
                    0,
                    [],
                    pricelistUrl,
                    "Could not load offers from billiger.de.");
            }

            return ParseOffersFromPricelistHtml(pricelistHtml, pricelistUrl, referencePriceCents);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ComparisonSearchResult(
                false,
                null,
                0,
                [],
                fallbackSearchUrl,
                $"Could not load comparison offers: {ex.Message}");
        }
    }

    public static string BuildSearchQuery(string title, int maxWords = 6)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        // Stop at typical spec separators (",", "|", " - ", " – ")
        var head = title.Split([',', '|', '–', '—'], StringSplitOptions.RemoveEmptyEntries)[0];
        var words = WhitespaceRegex().Split(head.Trim())
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Take(maxWords);

        return string.Join(' ', words);
    }

    public static string? ExtractTopPricelistPath(string searchHtml)
    {
        if (string.IsNullOrWhiteSpace(searchHtml))
        {
            return null;
        }

        var match = PricelistHrefRegex().Match(searchHtml);
        return match.Success ? match.Groups[1].Value : null;
    }

    public static ComparisonSearchResult ParseOffersFromPricelistHtml(
        string html,
        string pricelistUrl,
        int? referencePriceCents)
    {
        var parser = new HtmlParser();
        using var doc = parser.ParseDocument(html);

        string? productName = null;
        int totalOffersFound = 0;
        var rawOffers = new List<(string Seller, int PriceCents, string Currency)>();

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
                var root = jsonDoc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (!root.TryGetProperty("offers", out var offersObj) || offersObj.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (!offersObj.TryGetProperty("offers", out var offersArray) || offersArray.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                if (root.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
                {
                    productName = nameProp.GetString()?.Trim();
                }

                if (offersObj.TryGetProperty("offerCount", out var countProp) && countProp.TryGetInt32(out var count))
                {
                    totalOffersFound = count;
                }

                foreach (var offer in offersArray.EnumerateArray())
                {
                    if (offer.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    if (offer.TryGetProperty("availability", out var availProp)
                        && availProp.ValueKind == JsonValueKind.String
                        && availProp.GetString() is { } avail
                        && avail.Contains("OutOfStock", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!offer.TryGetProperty("price", out var priceProp))
                    {
                        continue;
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
                        continue;
                    }

                    var currency = offer.TryGetProperty("priceCurrency", out var curProp) && curProp.ValueKind == JsonValueKind.String
                        ? (curProp.GetString()?.Trim().ToUpperInvariant() ?? "EUR")
                        : "EUR";

                    var seller = "Store";
                    if (offer.TryGetProperty("seller", out var sellerProp)
                        && sellerProp.ValueKind == JsonValueKind.Object
                        && sellerProp.TryGetProperty("name", out var sellerNameProp)
                        && sellerNameProp.ValueKind == JsonValueKind.String)
                    {
                        var s = sellerNameProp.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(s))
                        {
                            seller = s;
                        }
                    }

                    rawOffers.Add((seller, priceCents.Value, currency));
                }

                if (rawOffers.Count > 0)
                {
                    break;
                }
            }
            catch (JsonException)
            {
                // Skip malformed JSON-LD blocks
            }
        }

        if (rawOffers.Count == 0)
        {
            return new ComparisonSearchResult(
                false,
                productName,
                0,
                [],
                pricelistUrl,
                "No in-stock offers found on billiger.de.");
        }

        var top5 = rawOffers
            .GroupBy(o => o.Seller, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(x => x.PriceCents).First())
            .OrderBy(o => o.PriceCents)
            .Take(5)
            .Select((o, idx) =>
            {
                int? savingsCents = null;
                int? savingsPct = null;
                if (referencePriceCents.HasValue && referencePriceCents.Value > 0)
                {
                    savingsCents = referencePriceCents.Value - o.PriceCents;
                    if (savingsCents > 0)
                    {
                        savingsPct = (int)Math.Round(
                            savingsCents.Value * 100.0 / referencePriceCents.Value,
                            0,
                            MidpointRounding.AwayFromZero);
                    }
                }

                return new ComparisonOffer(
                    Rank: idx + 1,
                    SellerName: o.Seller,
                    PriceCents: o.PriceCents,
                    Currency: o.Currency,
                    SavingsPercentVsTracked: savingsPct,
                    SavingsCentsVsTracked: savingsCents,
                    OfferPageUrl: pricelistUrl);
            })
            .ToList();

        return new ComparisonSearchResult(
            IsSuccess: true,
            MatchedProductName: productName,
            TotalOffersFound: totalOffersFound > 0 ? totalOffersFound : rawOffers.Count,
            TopOffers: top5,
            ComparisonPageUrl: pricelistUrl,
            ErrorMessage: null);
    }

    private async Task<string?> SearchForPricelistPathAsync(string query, CancellationToken ct)
    {
        var searchUrl = $"{BaseUrl}/search?searchstring={Uri.EscapeDataString(query)}";
        var html = await GetHtmlAsync(searchUrl, ct);
        return html is null ? null : ExtractTopPricelistPath(html);
    }

    private async Task<string?> GetHtmlAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        request.Headers.TryAddWithoutValidation("Accept",
            "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        request.Headers.TryAddWithoutValidation("Accept-Language", "de-DE,de;q=0.9,en;q=0.8");

        using var response = await _httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content.ReadAsStringAsync(ct);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"href=""(/pricelist/[^""?#]+)", RegexOptions.IgnoreCase)]
    private static partial Regex PricelistHrefRegex();
}
