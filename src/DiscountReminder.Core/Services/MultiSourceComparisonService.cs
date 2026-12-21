using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using DiscountReminder.Core.Storage;

namespace DiscountReminder.Core.Services;

public sealed partial class MultiSourceComparisonService : IPriceComparisonService
{
    private static readonly (string Domain, string DisplayName, string Currency)[] GlobalAmazonStores =
    [
        ("amazon.de", "Amazon.de", "EUR"),
        ("amazon.fr", "Amazon.fr", "EUR"),
        ("amazon.it", "Amazon.it", "EUR"),
        ("amazon.es", "Amazon.es", "EUR"),
        ("amazon.nl", "Amazon.nl", "EUR"),
        ("amazon.co.uk", "Amazon.co.uk", "GBP"),
        ("amazon.com", "Amazon.com", "USD")
    ];

    private readonly BilligerComparisonService _billiger;
    private readonly AmazonDeShopProvider _amazonProvider;
    private readonly UniversalShopProvider _universalProvider;
    private readonly ProductSearchService _searchService;
    private readonly DiscountRepository _repo;
    private readonly HttpClient _httpClient;

    public MultiSourceComparisonService(
        BilligerComparisonService billiger,
        AmazonDeShopProvider amazonProvider,
        UniversalShopProvider universalProvider,
        ProductSearchService searchService,
        DiscountRepository repo,
        HttpClient httpClient)
    {
        _billiger = billiger;
        _amazonProvider = amazonProvider;
        _universalProvider = universalProvider;
        _searchService = searchService;
        _repo = repo;
        _httpClient = httpClient;
    }

    public Task<ComparisonSearchResult> FindTopOffersAsync(
        string productTitle,
        int? referencePriceCents,
        CancellationToken ct = default) =>
        FindTopOffersAsync(
            productTitle,
            referencePriceCents,
            referenceCurrency: "EUR",
            amazonAsin: null,
            currentStoreId: null,
            category: ProductCategory.All,
            ct);

    public async Task<ComparisonSearchResult> FindTopOffersAsync(
        TrackedItem item,
        CancellationToken ct = default)
    {
        var isAmazon = item.ShopId.StartsWith("amazon.", StringComparison.OrdinalIgnoreCase)
            && AsinOnlyRegex().IsMatch(item.ExternalId);

        return await FindTopOffersAsync(
            item.Title,
            item.CurrentPriceCents,
            item.Currency,
            amazonAsin: isAmazon ? item.ExternalId : null,
            currentStoreId: item.ShopId,
            category: item.Category,
            ct);
    }

    public async Task<ComparisonSearchResult> FindTopOffersAsync(
        string productTitle,
        int? referencePriceCents,
        string referenceCurrency,
        string? amazonAsin,
        string? currentStoreId,
        ProductCategory category = ProductCategory.All,
        CancellationToken ct = default)
    {
        var settings = await _repo.GetSettingsAsync(ct);
        var region = RegionalComparisonCatalog.ResolveEffectiveRegion(settings.RegionCode);

        var query = BilligerComparisonService.BuildSearchQuery(productTitle);
        var quickLinks = RegionalComparisonCatalog.GetQuickSearchLinks(region, query, category);

        var billigerTask = _billiger.FindTopOffersAsync(productTitle, referencePriceCents, ct);
        var categorySearchTask = category is ProductCategory.Sports or ProductCategory.Audio or ProductCategory.Fashion
            ? _searchService.SearchByNameAsync(query, category, settings.MaxResultsCount, ct: ct)
            : Task.FromResult<IReadOnlyList<ProductSearchCandidate>>([]);
        var alternateTask = category is ProductCategory.All or ProductCategory.Tech or ProductCategory.Gaming
            ? FetchAlternateOfferAsync(query, ct)
            : Task.FromResult<(string Seller, int PriceCents, string Currency, string Url)?>(null);
        var includeSloveniaLive = region is "SI" or "HR" && category is ProductCategory.All or ProductCategory.Tech or ProductCategory.Gaming or ProductCategory.Home;
        var anniTask = includeSloveniaLive
            ? FetchAnniSiOfferAsync(query, ct)
            : Task.FromResult<(string Seller, int PriceCents, string Currency, string Url)?>(null);
        var harveyTask = includeSloveniaLive
            ? FetchHarveyNormanSiOfferAsync(query, ct)
            : Task.FromResult<(string Seller, int PriceCents, string Currency, string Url)?>(null);
        var amazonTasks = !string.IsNullOrWhiteSpace(amazonAsin)
            ? GlobalAmazonStores
                .Where(s => !string.Equals(s.Domain, currentStoreId, StringComparison.OrdinalIgnoreCase))
                .Select(s => FetchAmazonStoreOfferAsync(s.Domain, s.DisplayName, amazonAsin, ct))
                .ToArray()
            : [];

        await Task.WhenAll([billigerTask, categorySearchTask, alternateTask, anniTask, harveyTask, .. amazonTasks]);

        var billigerResult = await billigerTask;
        var rawOffers = new List<(string Seller, int PriceCents, string Currency, string Url)>();

        if (billigerResult.IsSuccess)
        {
            foreach (var offer in billigerResult.TopOffers)
            {
                rawOffers.Add((offer.SellerName, offer.PriceCents, offer.Currency, offer.OfferPageUrl));
            }
        }

        foreach (var cand in await categorySearchTask)
        {
            if (cand.PriceCents.HasValue && cand.MatchScore >= 0.70)
            {
                rawOffers.Add((cand.SourceName, cand.PriceCents.Value, cand.Currency, cand.Url));
            }
        }

        var alternateOffer = await alternateTask;
        if (alternateOffer.HasValue)
        {
            rawOffers.Add(alternateOffer.Value);
        }

        var anniOffer = await anniTask;
        if (anniOffer.HasValue)
        {
            rawOffers.Add(anniOffer.Value);
        }

        var harveyOffer = await harveyTask;
        if (harveyOffer.HasValue)
        {
            rawOffers.Add(harveyOffer.Value);
        }

        foreach (var task in amazonTasks)
        {
            var amazonOffer = await task;
            if (amazonOffer.HasValue)
            {
                rawOffers.Add(amazonOffer.Value);
            }
        }

        var referenceEurCents = referencePriceCents.HasValue
            ? CurrencyFormatter.ToApproxEurCents(referencePriceCents.Value, referenceCurrency)
            : (int?)null;

        var topOffers = AggregateTop5Offers(rawOffers, referenceEurCents, settings.MaxResultsCount);
        var totalCount = Math.Max(rawOffers.Count, billigerResult.TotalOffersFound);

        if (topOffers.Count == 0)
        {
            return new ComparisonSearchResult(
                IsSuccess: false,
                MatchedProductName: billigerResult.MatchedProductName ?? query,
                TotalOffersFound: 0,
                TopOffers: [],
                ComparisonPageUrl: billigerResult.ComparisonPageUrl,
                ErrorMessage: "No live offers matched automatically. Try the global search buttons below.",
                QuickSearchLinks: quickLinks);
        }

        return new ComparisonSearchResult(
            IsSuccess: true,
            MatchedProductName: billigerResult.MatchedProductName ?? query,
            TotalOffersFound: totalCount,
            TopOffers: topOffers,
            ComparisonPageUrl: billigerResult.ComparisonPageUrl,
            ErrorMessage: null,
            QuickSearchLinks: quickLinks);
    }

    public static IReadOnlyList<ComparisonOffer> AggregateTop5Offers(
        IEnumerable<(string Seller, int PriceCents, string Currency, string Url)> rawOffers,
        int? referenceEurCents,
        int maxResults = 5)
    {
        var limit = Math.Clamp(maxResults, 1, 100);
        return rawOffers
            .Where(o => o.PriceCents > 0 && !string.IsNullOrWhiteSpace(o.Seller))
            .GroupBy(o => o.Seller.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(x => CurrencyFormatter.ToApproxEurCents(x.PriceCents, x.Currency)).First())
            .OrderBy(o => CurrencyFormatter.ToApproxEurCents(o.PriceCents, o.Currency))
            .Take(limit)
            .Select((o, idx) =>
            {
                var offerEurCents = CurrencyFormatter.ToApproxEurCents(o.PriceCents, o.Currency);
                int? savingsCents = null;
                int? savingsPct = null;

                if (referenceEurCents.HasValue && referenceEurCents.Value > 0)
                {
                    savingsCents = referenceEurCents.Value - offerEurCents;
                    if (savingsCents > 0)
                    {
                        savingsPct = (int)Math.Round(
                            savingsCents.Value * 100.0 / referenceEurCents.Value,
                            0,
                            MidpointRounding.AwayFromZero);
                    }
                }

                return new ComparisonOffer(
                    Rank: idx + 1,
                    SellerName: o.Seller.Trim(),
                    PriceCents: o.PriceCents,
                    Currency: o.Currency,
                    SavingsPercentVsTracked: savingsPct,
                    SavingsCentsVsTracked: savingsCents,
                    OfferPageUrl: o.Url);
            })
            .ToList();
    }

    private async Task<(string Seller, int PriceCents, string Currency, string Url)?> FetchAmazonStoreOfferAsync(
        string domain,
        string displayName,
        string asin,
        CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

            var url = $"https://www.{domain}/dp/{asin}";
            var res = await _amazonProvider.FetchProductAsync(url, timeoutCts.Token);
            if (res.IsSuccess && res.CurrentPriceCents.HasValue)
            {
                return (displayName, res.CurrentPriceCents.Value, res.Currency, url);
            }
        }
        catch
        {
            // Individual store failure never blocks other stores
        }

        return null;
    }

    private async Task<(string Seller, int PriceCents, string Currency, string Url)?> FetchAlternateOfferAsync(
        string query,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

            var searchUrl = $"https://www.alternate.de/listing.xhtml?q={Uri.EscapeDataString(query)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, searchUrl);
            req.Headers.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            req.Headers.TryAddWithoutValidation("Accept-Language", "de-DE,de;q=0.9,en;q=0.8");

            using var resp = await _httpClient.SendAsync(req, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            var html = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            var parser = new HtmlParser();
            using var doc = parser.ParseDocument(html);

            var card = doc.QuerySelector("a.productBox");
            if (card is null)
            {
                return null;
            }

            var priceText = card.QuerySelector(".price")?.TextContent;
            var priceCents = GermanPriceParser.TryParseToCents(priceText);
            if (!priceCents.HasValue)
            {
                return null;
            }

            var href = card.GetAttribute("href");
            var offerUrl = !string.IsNullOrWhiteSpace(href) && Uri.TryCreate(new Uri("https://www.alternate.de"), href, out var abs)
                ? abs.AbsoluteUri
                : searchUrl;

            return ("Alternate.de", priceCents.Value, "EUR", offerUrl);
        }
        catch
        {
            return null;
        }
    }

    private async Task<(string Seller, int PriceCents, string Currency, string Url)?> FetchAnniSiOfferAsync(
        string query,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

            var searchUrl = $"https://www.anni.si/iskanje?s={Uri.EscapeDataString(query)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, searchUrl);
            req.Headers.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            req.Headers.TryAddWithoutValidation("Accept-Language", "sl-SI,sl;q=0.9,en;q=0.8");

            using var resp = await _httpClient.SendAsync(req, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            var html = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            var parser = new HtmlParser();
            using var doc = parser.ParseDocument(html);

            string? productUrl = null;
            foreach (var script in doc.QuerySelectorAll("script[type='application/ld+json']"))
            {
                var raw = script.TextContent?.Trim();
                if (string.IsNullOrWhiteSpace(raw) || !raw.Contains("ItemList", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    using var json = System.Text.Json.JsonDocument.Parse(raw);
                    if (json.RootElement.TryGetProperty("itemListElement", out var items)
                        && items.ValueKind == System.Text.Json.JsonValueKind.Array)
                    {
                        foreach (var el in items.EnumerateArray())
                        {
                            if (el.TryGetProperty("url", out var urlProp) && urlProp.ValueKind == System.Text.Json.JsonValueKind.String)
                            {
                                productUrl = urlProp.GetString()?.Trim();
                                break;
                            }
                        }
                    }
                }
                catch
                {
                    // Skip invalid JSON-LD
                }

                if (!string.IsNullOrWhiteSpace(productUrl))
                {
                    break;
                }
            }

            if (string.IsNullOrWhiteSpace(productUrl))
            {
                return null;
            }

            var fetched = await _universalProvider.FetchProductAsync(productUrl, timeoutCts.Token);
            if (fetched.IsSuccess && fetched.CurrentPriceCents.HasValue)
            {
                return ("Anni.si", fetched.CurrentPriceCents.Value, fetched.Currency, productUrl);
            }
        }
        catch
        {
            // Ignore individual store failure
        }

        return null;
    }

    private async Task<(string Seller, int PriceCents, string Currency, string Url)?> FetchHarveyNormanSiOfferAsync(
        string query,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

            var searchUrl = $"https://www.harveynorman.si/catalogsearch/result/?q={Uri.EscapeDataString(query)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, searchUrl);
            req.Headers.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            req.Headers.TryAddWithoutValidation("Accept-Language", "sl-SI,sl;q=0.9,en;q=0.8");

            using var resp = await _httpClient.SendAsync(req, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            var html = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            var parser = new HtmlParser();
            using var doc = parser.ParseDocument(html);

            var card = doc.QuerySelector(".product-item");
            if (card is null)
            {
                return null;
            }

            var priceAttr = card.QuerySelector("[data-price-amount]")?.GetAttribute("data-price-amount")
                ?? card.QuerySelector(".price")?.TextContent;
            var priceCents = UniversalShopProvider.TryParseFlexiblePriceToCents(priceAttr);
            if (!priceCents.HasValue)
            {
                return null;
            }

            var href = card.QuerySelector("a.product-item-link")?.GetAttribute("href") ?? searchUrl;
            return ("HarveyNorman.si", priceCents.Value, "EUR", href);
        }
        catch
        {
            return null;
        }
    }

    [GeneratedRegex("^[A-Za-z0-9]{10}$")]
    private static partial Regex AsinOnlyRegex();
}
