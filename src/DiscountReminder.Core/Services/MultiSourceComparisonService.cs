using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;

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
    private readonly HttpClient _httpClient;

    public MultiSourceComparisonService(
        BilligerComparisonService billiger,
        AmazonDeShopProvider amazonProvider,
        HttpClient httpClient)
    {
        _billiger = billiger;
        _amazonProvider = amazonProvider;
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
            ct);
    }

    public async Task<ComparisonSearchResult> FindTopOffersAsync(
        string productTitle,
        int? referencePriceCents,
        string referenceCurrency,
        string? amazonAsin,
        string? currentStoreId,
        CancellationToken ct = default)
    {
        var query = BilligerComparisonService.BuildSearchQuery(productTitle);
        var encoded = Uri.EscapeDataString(query);
        var quickLinks = new List<QuickSearchLink>
        {
            new("Google Shopping", $"https://www.google.com/search?tbm=shop&q={encoded}"),
            new("eBay", $"https://www.ebay.com/sch/i.html?_nkw={encoded}&LH_BIN=1&_sop=15"),
            new("billiger.de", $"https://www.billiger.de/search?searchstring={encoded}")
        };

        var billigerTask = _billiger.FindTopOffersAsync(productTitle, referencePriceCents, ct);
        var alternateTask = FetchAlternateOfferAsync(query, ct);
        var amazonTasks = !string.IsNullOrWhiteSpace(amazonAsin)
            ? GlobalAmazonStores
                .Where(s => !string.Equals(s.Domain, currentStoreId, StringComparison.OrdinalIgnoreCase))
                .Select(s => FetchAmazonStoreOfferAsync(s.Domain, s.DisplayName, amazonAsin, ct))
                .ToArray()
            : [];

        await Task.WhenAll([billigerTask, alternateTask, .. amazonTasks]);

        var billigerResult = await billigerTask;
        var rawOffers = new List<(string Seller, int PriceCents, string Currency, string Url)>();

        if (billigerResult.IsSuccess)
        {
            foreach (var offer in billigerResult.TopOffers)
            {
                rawOffers.Add((offer.SellerName, offer.PriceCents, offer.Currency, offer.OfferPageUrl));
            }
        }

        var alternateOffer = await alternateTask;
        if (alternateOffer.HasValue)
        {
            rawOffers.Add(alternateOffer.Value);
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

        var top5 = AggregateTop5Offers(rawOffers, referenceEurCents);
        var totalCount = Math.Max(rawOffers.Count, billigerResult.TotalOffersFound);

        if (top5.Count == 0)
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
            TopOffers: top5,
            ComparisonPageUrl: billigerResult.ComparisonPageUrl,
            ErrorMessage: null,
            QuickSearchLinks: quickLinks);
    }

    public static IReadOnlyList<ComparisonOffer> AggregateTop5Offers(
        IEnumerable<(string Seller, int PriceCents, string Currency, string Url)> rawOffers,
        int? referenceEurCents)
    {
        return rawOffers
            .Where(o => o.PriceCents > 0 && !string.IsNullOrWhiteSpace(o.Seller))
            .GroupBy(o => o.Seller.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(x => CurrencyFormatter.ToApproxEurCents(x.PriceCents, x.Currency)).First())
            .OrderBy(o => CurrencyFormatter.ToApproxEurCents(o.PriceCents, o.Currency))
            .Take(5)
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

    [GeneratedRegex("^[A-Za-z0-9]{10}$")]
    private static partial Regex AsinOnlyRegex();
}
