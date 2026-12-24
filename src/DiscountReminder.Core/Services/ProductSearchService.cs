using System.Net;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;

namespace DiscountReminder.Core.Services;

public sealed partial class ProductSearchService
{
    private static readonly string[] AccessoryMarkers =
    [
        "für ", "fuer ", "for ", "compatible", "kompatibel",
        "tasche", "skitasche", "bag", "case", "cover", "hülle", "huelle",
        "kabel", "cable", "ersatz", "replacement", "adapter",
        "protector", "schutz", "folie", "sleeve", "pouch", "etui", "zubehör", "accessory"
    ];

    private static readonly string[] NonShopDomains =
    [
        "youtube.com", "youtu.be", "reddit.com", "wikipedia.org", "facebook.com",
        "instagram.com", "tiktok.com", "twitter.com", "x.com", "pinterest.com",
        "quora.com", "medium.com", "head-fi.org", "audiosciencereview.com",
        "skiessentials.com/chairlift-chat", "blisterreview.com", "switchbacktravel.com"
    ];

    private readonly HttpClient _httpClient;

    public ProductSearchService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public static bool IsLikelyUrl(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var trimmed = input.Trim();
        if (trimmed.Contains(' '))
        {
            return false;
        }

        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return DomainLikeRegex().IsMatch(trimmed);
    }

    public static double ScoreTitleMatch(string query, string candidateTitle)
    {
        if (string.IsNullOrWhiteSpace(query) || string.IsNullOrWhiteSpace(candidateTitle))
        {
            return 0.0;
        }

        var queryTokens = Tokenize(query);
        if (queryTokens.Count == 0)
        {
            return 0.0;
        }

        var queryLower = query.ToLowerInvariant();
        var titleLower = candidateTitle.ToLowerInvariant();
        var titleTokens = Tokenize(candidateTitle);
        var titleSet = titleTokens.ToHashSet(StringComparer.OrdinalIgnoreCase);

        double matched = 0.0;
        foreach (var token in queryTokens)
        {
            if (titleSet.Contains(token))
            {
                matched += 1.0;
            }
            else if (titleLower.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                matched += 0.80;
            }
            else if (token.Length >= 5 && titleTokens.Any(tt => tt.Length >= 4 && LevenshteinDistance(token, tt) <= MaxFuzzyDistance(token.Length)))
            {
                // Typo tolerance (e.g. "tuether" -> "truthear", "plalymaker" -> "playmaker")
                matched += 0.85;
            }
        }

        var score = matched / queryTokens.Count;

        // Strong relevancy bonus when the product title starts with the searched brand/model
        if (titleTokens.Count > 0
            && (string.Equals(titleTokens[0], queryTokens[0], StringComparison.OrdinalIgnoreCase)
                || (queryTokens[0].Length >= 5 && LevenshteinDistance(queryTokens[0], titleTokens[0]) <= MaxFuzzyDistance(queryTokens[0].Length))))
        {
            score += 0.25;
        }

        // Penalize accessories (bags, cases, cables, covers, "für <item>") unless the user asked for one
        var isAccessory = AccessoryMarkers.Any(marker =>
            titleLower.Contains(marker, StringComparison.OrdinalIgnoreCase)
            && !queryLower.Contains(marker.Trim(), StringComparison.OrdinalIgnoreCase));

        if (isAccessory)
        {
            score -= 0.65;
        }

        return score;
    }

    public async Task<IReadOnlyList<ProductSearchCandidate>> SearchByNameAsync(
        string query,
        ProductCategory category = ProductCategory.All,
        int maxResults = 5,
        bool verifiedStoresOnly = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var tasks = new List<Task<IReadOnlyList<ProductSearchCandidate>>>();

        switch (category)
        {
            case ProductCategory.Sports:
                tasks.Add(SearchXspoAsync(query, ct));
                tasks.Add(SearchBergzeitAsync(query, ct));
                tasks.Add(SearchBlueTomatoAsync(query, ct));
                tasks.Add(SearchShopifySuggestAsync("www.skiessentials.com", "skiessentials.com", "USD", query, ct));
                tasks.Add(SearchBilligerAsync(query, ct));
                if (!verifiedStoresOnly) tasks.Add(SearchDuckDuckGoAsync($"{query} buy", query, ct));
                break;

            case ProductCategory.Audio:
                tasks.Add(SearchAmazonStoreAsync("amazon.de", "EUR", "de-DE,de;q=0.9,en;q=0.8", query, ct));
                tasks.Add(SearchAmazonStoreAsync("amazon.com", "USD", "en-US,en;q=0.9", query, ct));
                tasks.Add(SearchShopifySuggestAsync("shenzhenaudio.com", "shenzhenaudio.com", "USD", query, ct));
                tasks.Add(SearchShopifySuggestAsync("www.linsoul.com", "linsoul.com", "USD", query, ct));
                tasks.Add(SearchThomannAsync(query, ct));
                tasks.Add(SearchBilligerAsync(query, ct));
                if (!verifiedStoresOnly) tasks.Add(SearchDuckDuckGoAsync($"{query} buy", query, ct));
                break;

            case ProductCategory.Tech:
            case ProductCategory.Gaming:
                tasks.Add(SearchAmazonStoreAsync("amazon.de", "EUR", "de-DE,de;q=0.9,en;q=0.8", query, ct));
                tasks.Add(SearchAmazonStoreAsync("amazon.com", "USD", "en-US,en;q=0.9", query, ct));
                tasks.Add(SearchAlternateAsync(query, ct));
                tasks.Add(SearchBilligerAsync(query, ct));
                tasks.Add(SearchHarveyNormanAsync(query, ct));
                if (!verifiedStoresOnly) tasks.Add(SearchDuckDuckGoAsync($"{query} buy", query, ct));
                break;

            case ProductCategory.Home:
                tasks.Add(SearchAmazonStoreAsync("amazon.de", "EUR", "de-DE,de;q=0.9,en;q=0.8", query, ct));
                tasks.Add(SearchAmazonStoreAsync("amazon.com", "USD", "en-US,en;q=0.9", query, ct));
                tasks.Add(SearchBilligerAsync(query, ct));
                tasks.Add(SearchHarveyNormanAsync(query, ct));
                if (!verifiedStoresOnly) tasks.Add(SearchDuckDuckGoAsync($"{query} buy", query, ct));
                break;

            case ProductCategory.Fashion:
                tasks.Add(SearchAmazonStoreAsync("amazon.de", "EUR", "de-DE,de;q=0.9,en;q=0.8", query, ct));
                tasks.Add(SearchAmazonStoreAsync("amazon.com", "USD", "en-US,en;q=0.9", query, ct));
                tasks.Add(SearchBlueTomatoAsync(query, ct));
                tasks.Add(SearchBilligerAsync(query, ct));
                if (!verifiedStoresOnly) tasks.Add(SearchDuckDuckGoAsync($"{query} buy", query, ct));
                break;

            default: // All (universal)
                tasks.Add(SearchAmazonStoreAsync("amazon.de", "EUR", "de-DE,de;q=0.9,en;q=0.8", query, ct));
                tasks.Add(SearchAmazonStoreAsync("amazon.com", "USD", "en-US,en;q=0.9", query, ct));
                tasks.Add(SearchBilligerAsync(query, ct));
                tasks.Add(SearchAlternateAsync(query, ct));
                if (!verifiedStoresOnly) tasks.Add(SearchDuckDuckGoAsync($"{query} buy", query, ct));
                break;
        }

        var batches = await Task.WhenAll(tasks);
        var merged = batches.SelectMany(b => b).ToList();

        return DeduplicateAndRank(merged, maxResults);
    }

    public async Task<IReadOnlyList<ProductSearchCandidate>> SearchUsedByNameAsync(
        string query,
        int maxResults = 6,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var tasks = new List<Task<IReadOnlyList<ProductSearchCandidate>>>
        {
            SearchWillhabenAsync(query, ct),
            SearchKleinanzeigenAsync(query, ct)
        };

        var batches = await Task.WhenAll(tasks);
        var merged = batches.SelectMany(b => b).ToList();
        return DeduplicateAndRank(merged, maxResults);
    }

    public static IReadOnlyList<QuickSearchLink> BuildUsedMarketplaceLinks(string query)
    {
        var trimmed = query.Trim();
        var encoded = Uri.EscapeDataString(trimmed);
        var slug = string.Join('-', Tokenize(trimmed));
        if (string.IsNullOrWhiteSpace(slug))
        {
            slug = encoded;
        }

        return
        [
            new QuickSearchLink("Bolha.com", $"https://www.bolha.com/?ctl=search_ads&keywords={encoded}"),
            new QuickSearchLink("eBay Used (DE)", $"https://www.ebay.de/sch/i.html?_nkw={encoded}&LH_ItemCondition=3000"),
            new QuickSearchLink("eBay Used (.com)", $"https://www.ebay.com/sch/i.html?_nkw={encoded}&LH_ItemCondition=3000"),
            new QuickSearchLink("Vinted", $"https://www.vinted.si/catalog?search_text={encoded}"),
            new QuickSearchLink("Willhaben.at", $"https://www.willhaben.at/iad/kaufen-und-verkaufen/marktplatz?keyword={encoded}"),
            new QuickSearchLink("Kleinanzeigen.de", $"https://www.kleinanzeigen.de/s-{slug}/k0")
        ];
    }

    private async Task<IReadOnlyList<ProductSearchCandidate>> SearchWillhabenAsync(string query, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(7));

            var url = $"https://www.willhaben.at/iad/kaufen-und-verkaufen/marktplatz?keyword={Uri.EscapeDataString(query.Trim())}";
            var html = await GetHtmlAsync(url, "de-AT,de;q=0.9,en;q=0.8", timeoutCts.Token);
            return html is null ? [] : ParseWillhabenSearchHtml(html, query);
        }
        catch
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<ProductSearchCandidate>> SearchKleinanzeigenAsync(string query, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(7));

            var slug = string.Join('-', Tokenize(query));
            if (string.IsNullOrWhiteSpace(slug))
            {
                return [];
            }

            var url = $"https://www.kleinanzeigen.de/s-{slug}/k0";
            var html = await GetHtmlAsync(url, "de-DE,de;q=0.9,en;q=0.8", timeoutCts.Token);
            return html is null ? [] : ParseKleinanzeigenSearchHtml(html, query);
        }
        catch
        {
            return [];
        }
    }

    public static IReadOnlyList<ProductSearchCandidate> ParseWillhabenSearchHtml(string html, string query)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return [];
        }

        var parser = new HtmlParser();
        using var doc = parser.ParseDocument(html);
        var nextData = doc.QuerySelector("script#__NEXT_DATA__")?.TextContent;
        if (string.IsNullOrWhiteSpace(nextData))
        {
            return [];
        }

        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(nextData);
            if (!json.RootElement.TryGetProperty("props", out var props)
                || !props.TryGetProperty("pageProps", out var pageProps)
                || !pageProps.TryGetProperty("searchResult", out var searchResult)
                || !searchResult.TryGetProperty("advertSummaryList", out var listEl)
                || !listEl.TryGetProperty("advertSummary", out var adsEl)
                || adsEl.ValueKind != System.Text.Json.JsonValueKind.Array)
            {
                return [];
            }

            var results = new List<ProductSearchCandidate>();
            foreach (var ad in adsEl.EnumerateArray())
            {
                var title = ad.TryGetProperty("description", out var descEl) ? descEl.GetString()?.Trim() : null;
                var id = ad.TryGetProperty("id", out var idEl) ? idEl.GetString()?.Trim() : null;

                string? seoUrl = null;
                int? priceCents = null;
                string? location = null;

                if (ad.TryGetProperty("attributes", out var attrsObj)
                    && attrsObj.TryGetProperty("attribute", out var attrArr)
                    && attrArr.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var attr in attrArr.EnumerateArray())
                    {
                        var name = attr.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                        if (string.IsNullOrWhiteSpace(name)
                            || !attr.TryGetProperty("values", out var valsEl)
                            || valsEl.ValueKind != System.Text.Json.JsonValueKind.Array
                            || valsEl.GetArrayLength() == 0)
                        {
                            continue;
                        }

                        var firstVal = valsEl[0].GetString();
                        if (string.IsNullOrWhiteSpace(firstVal)) continue;

                        if (string.Equals(name, "SEO_URL", StringComparison.OrdinalIgnoreCase))
                        {
                            seoUrl = firstVal;
                        }
                        else if (string.Equals(name, "PRICE/AMOUNT", StringComparison.OrdinalIgnoreCase))
                        {
                            priceCents = UniversalShopProvider.TryParseFlexiblePriceToCents(firstVal);
                        }
                        else if (string.Equals(name, "LOCATION", StringComparison.OrdinalIgnoreCase))
                        {
                            location = firstVal;
                        }
                        else if (string.IsNullOrWhiteSpace(title) && string.Equals(name, "HEADING", StringComparison.OrdinalIgnoreCase))
                        {
                            title = firstVal.Trim();
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(title) || !priceCents.HasValue || priceCents.Value <= 0)
                {
                    continue;
                }

                var adUrl = !string.IsNullOrWhiteSpace(seoUrl)
                    ? (seoUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                        ? seoUrl
                        : $"https://www.willhaben.at/iad/{seoUrl.TrimStart('/')}")
                    : (!string.IsNullOrWhiteSpace(id) ? $"https://www.willhaben.at/iad/object?adId={id}" : null);

                if (string.IsNullOrWhiteSpace(adUrl))
                {
                    continue;
                }

                string? imageUrl = null;
                if (ad.TryGetProperty("advertImageList", out var imgListObj)
                    && imgListObj.TryGetProperty("advertImage", out var imgArr)
                    && imgArr.ValueKind == System.Text.Json.JsonValueKind.Array
                    && imgArr.GetArrayLength() > 0)
                {
                    var firstImg = imgArr[0];
                    if (firstImg.TryGetProperty("mainImageUrl", out var mainImgEl))
                    {
                        imageUrl = mainImgEl.GetString();
                    }
                    else if (firstImg.TryGetProperty("thumbnailImageUrl", out var thumbEl))
                    {
                        imageUrl = thumbEl.GetString();
                    }
                }

                var sourceLabel = string.IsNullOrWhiteSpace(location)
                    ? "willhaben.at (used)"
                    : $"willhaben.at · {location}";

                results.Add(new ProductSearchCandidate(
                    Title: title,
                    Url: adUrl,
                    SourceName: sourceLabel,
                    ImageUrl: string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl,
                    PriceCents: priceCents,
                    Currency: "EUR",
                    MatchScore: ScoreTitleMatch(query, title)));
            }

            return results;
        }
        catch
        {
            return [];
        }
    }

    public static IReadOnlyList<ProductSearchCandidate> ParseKleinanzeigenSearchHtml(string html, string query)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return [];
        }

        var parser = new HtmlParser();
        using var doc = parser.ParseDocument(html);
        var baseUri = new Uri("https://www.kleinanzeigen.de");

        var results = new List<ProductSearchCandidate>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var card in doc.QuerySelectorAll("article[data-adid]"))
        {
            var href = card.GetAttribute("data-href")
                ?? card.QuerySelector("a[href*='/s-anzeige/']")?.GetAttribute("href");
            if (string.IsNullOrWhiteSpace(href) || !Uri.TryCreate(baseUri, href, out var absUrl))
            {
                continue;
            }

            if (!seenUrls.Add(absUrl.AbsoluteUri))
            {
                continue;
            }

            string? title = null;
            string? imageUrl = null;

            var ldJson = card.QuerySelector("script[type='application/ld+json']")?.TextContent;
            if (!string.IsNullOrWhiteSpace(ldJson))
            {
                try
                {
                    using var jdoc = System.Text.Json.JsonDocument.Parse(ldJson);
                    if (jdoc.RootElement.TryGetProperty("title", out var tEl))
                        title = tEl.GetString()?.Trim();
                    if (jdoc.RootElement.TryGetProperty("contentUrl", out var imgEl))
                        imageUrl = imgEl.GetString()?.Trim();
                }
                catch
                {
                    // Fall back to DOM selectors below
                }
            }

            title ??= card.QuerySelector("h2, .ellipsis, a[href*='/s-anzeige/']")?.TextContent.Trim();
            imageUrl ??= card.QuerySelector("img")?.GetAttribute("src")
                ?? card.QuerySelector("img")?.GetAttribute("data-src");

            if (string.IsNullOrWhiteSpace(title) || title.Length < 3)
            {
                continue;
            }

            var priceText = card.QuerySelector(
                ".aditem-main--middle--price-shipping--price, [class*='price-shipping--price'], .aditem-details strong, [itemprop='price']")
                ?.TextContent;
            var priceCents = ComparisonPageOfferParser.ExtractEmbeddedPriceCents(priceText)
                ?? ExtractWholeEuroPriceCents(priceText)
                ?? ExtractWholeEuroPriceCents(card.TextContent)
                ?? ComparisonPageOfferParser.ExtractEmbeddedPriceCents(card.TextContent);
            if (!priceCents.HasValue || priceCents.Value <= 0)
            {
                continue;
            }

            results.Add(new ProductSearchCandidate(
                Title: title,
                Url: absUrl.AbsoluteUri,
                SourceName: "kleinanzeigen.de (used)",
                ImageUrl: string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl,
                PriceCents: priceCents,
                Currency: "EUR",
                MatchScore: ScoreTitleMatch(query, title)));
        }

        return results;
    }

    private async Task<IReadOnlyList<ProductSearchCandidate>> SearchAmazonStoreAsync(
        string domain,
        string currency,
        string acceptLanguage,
        string query,
        CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(7));

            var url = $"https://www.{domain}/s?k={Uri.EscapeDataString(query.Trim())}";
            var html = await GetHtmlAsync(url, acceptLanguage, timeoutCts.Token);
            return html is null ? [] : ParseAmazonSearchHtml(html, query, domain, currency);
        }
        catch
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<ProductSearchCandidate>> SearchShopifySuggestAsync(
        string host,
        string sourceName,
        string currency,
        string query,
        CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));

            var url = $"https://{host}/search/suggest.json?q={Uri.EscapeDataString(query.Trim())}&resources[type]=product&resources[limit]=10";
            var jsonText = await GetHtmlAsync(url, "en-US,en;q=0.9", timeoutCts.Token);
            if (string.IsNullOrWhiteSpace(jsonText))
            {
                return [];
            }

            using var doc = System.Text.Json.JsonDocument.Parse(jsonText);
            if (!doc.RootElement.TryGetProperty("resources", out var res)
                || !res.TryGetProperty("results", out var resultsObj)
                || !resultsObj.TryGetProperty("products", out var products)
                || products.ValueKind != System.Text.Json.JsonValueKind.Array)
            {
                return [];
            }

            var list = new List<ProductSearchCandidate>();
            foreach (var p in products.EnumerateArray())
            {
                var title = p.TryGetProperty("title", out var t) ? t.GetString()?.Trim() : null;
                var relUrl = p.TryGetProperty("url", out var u) ? u.GetString()?.Trim() : null;
                var priceRaw = p.TryGetProperty("price", out var pr)
                    ? (pr.ValueKind == System.Text.Json.JsonValueKind.String ? pr.GetString() : pr.ToString())
                    : null;
                var img = p.TryGetProperty("image", out var im) && im.ValueKind == System.Text.Json.JsonValueKind.String
                    ? im.GetString()?.Trim()
                    : null;

                var priceCents = UniversalShopProvider.TryParseFlexiblePriceToCents(priceRaw);
                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(relUrl) || !priceCents.HasValue)
                {
                    continue;
                }

                var absUrl = Uri.TryCreate(new Uri($"https://{host}"), relUrl, out var abs) ? abs.AbsoluteUri : $"https://{host}{relUrl}";
                list.Add(new ProductSearchCandidate(
                    Title: title,
                    Url: absUrl,
                    SourceName: sourceName,
                    ImageUrl: string.IsNullOrWhiteSpace(img) ? null : img,
                    PriceCents: priceCents,
                    Currency: currency,
                    MatchScore: ScoreTitleMatch(query, title)));
            }

            return list;
        }
        catch
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<ProductSearchCandidate>> SearchBilligerAsync(string query, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(7));

            var url = $"https://www.billiger.de/search?searchstring={Uri.EscapeDataString(query.Trim())}";
            var html = await GetHtmlAsync(url, "de-DE,de;q=0.9,en;q=0.8", timeoutCts.Token);
            return html is null ? [] : ParseBilligerSearchHtml(html, query);
        }
        catch
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<ProductSearchCandidate>> SearchAlternateAsync(string query, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));

            var url = $"https://www.alternate.de/listing.xhtml?q={Uri.EscapeDataString(query.Trim())}";
            var html = await GetHtmlAsync(url, "de-DE,de;q=0.9,en;q=0.8", timeoutCts.Token);
            if (html is null) return [];

            var parser = new HtmlParser();
            using var doc = parser.ParseDocument(html);

            var results = new List<ProductSearchCandidate>();
            foreach (var card in doc.QuerySelectorAll("a.productBox").Take(6))
            {
                var title = card.QuerySelector(".product-name")?.TextContent.Trim()
                    ?? card.GetAttribute("title")?.Trim();
                var priceCents = GermanPriceParser.TryParseToCents(card.QuerySelector(".price")?.TextContent);
                var href = card.GetAttribute("href");

                if (string.IsNullOrWhiteSpace(title) || !priceCents.HasValue || string.IsNullOrWhiteSpace(href))
                    continue;

                var absUrl = Uri.TryCreate(new Uri("https://www.alternate.de"), href, out var abs) ? abs.AbsoluteUri : url;
                var img = card.QuerySelector("img")?.GetAttribute("src");
                if (!string.IsNullOrWhiteSpace(img) && Uri.TryCreate(new Uri("https://www.alternate.de"), img, out var absImg))
                    img = absImg.AbsoluteUri;

                results.Add(new ProductSearchCandidate(
                    title, absUrl, "alternate.de", img, priceCents, "EUR", ScoreTitleMatch(query, title)));
            }

            return results;
        }
        catch
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<ProductSearchCandidate>> SearchHarveyNormanAsync(string query, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));

            var url = $"https://www.harveynorman.si/catalogsearch/result/?q={Uri.EscapeDataString(query.Trim())}";
            var html = await GetHtmlAsync(url, "sl-SI,sl;q=0.9,en;q=0.8", timeoutCts.Token);
            if (html is null) return [];

            var parser = new HtmlParser();
            using var doc = parser.ParseDocument(html);

            var results = new List<ProductSearchCandidate>();
            foreach (var card in doc.QuerySelectorAll(".product-item").Take(6))
            {
                var link = card.QuerySelector("a.product-item-link");
                var title = link?.TextContent.Trim();
                var href = link?.GetAttribute("href");
                var priceAttr = card.QuerySelector("[data-price-amount]")?.GetAttribute("data-price-amount")
                    ?? card.QuerySelector(".price")?.TextContent;
                var priceCents = UniversalShopProvider.TryParseFlexiblePriceToCents(priceAttr);

                if (string.IsNullOrWhiteSpace(title) || !priceCents.HasValue || string.IsNullOrWhiteSpace(href))
                    continue;

                var img = card.QuerySelector("img.product-image-photo")?.GetAttribute("src")
                    ?? card.QuerySelector("img")?.GetAttribute("src");

                results.Add(new ProductSearchCandidate(
                    title, href, "harveynorman.si", img, priceCents, "EUR", ScoreTitleMatch(query, title)));
            }

            return results;
        }
        catch
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<ProductSearchCandidate>> SearchXspoAsync(string query, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(7));

            var url = $"https://www.xspo.de/search?sSearch={Uri.EscapeDataString(query.Trim())}";
            var html = await GetHtmlAsync(url, "de-DE,de;q=0.9,en;q=0.8", timeoutCts.Token);
            if (html is null) return [];

            return ParseGenericProductCards(html, new Uri("https://www.xspo.de"), "xspo.de", query,
                ".product--box, .product-box, article");
        }
        catch
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<ProductSearchCandidate>> SearchBergzeitAsync(string query, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(7));

            var url = $"https://www.bergzeit.de/search/?q={Uri.EscapeDataString(query.Trim())}";
            var html = await GetHtmlAsync(url, "de-DE,de;q=0.9,en;q=0.8", timeoutCts.Token);
            if (html is null) return [];

            return ParseGenericProductCards(html, new Uri("https://www.bergzeit.de"), "bergzeit.de", query,
                "[data-testid*='product'], .product-tile, article");
        }
        catch
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<ProductSearchCandidate>> SearchBlueTomatoAsync(string query, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(7));

            var url = $"https://www.blue-tomato.com/en-GB/products/?q={Uri.EscapeDataString(query.Trim())}";
            var html = await GetHtmlAsync(url, "en-GB,en;q=0.9,de;q=0.8", timeoutCts.Token);
            if (html is null) return [];

            return ParseGenericProductCards(html, new Uri("https://www.blue-tomato.com"), "blue-tomato.com", query,
                "li.productcell, .product-item, article");
        }
        catch
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<ProductSearchCandidate>> SearchThomannAsync(string query, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(7));

            var url = $"https://www.thomann.de/intl/search_dir.html?sw={Uri.EscapeDataString(query.Trim())}";
            var html = await GetHtmlAsync(url, "en-US,en;q=0.9,de;q=0.8", timeoutCts.Token);
            if (html is null) return [];

            return ParseGenericProductCards(html, new Uri("https://www.thomann.de"), "thomann.de", query,
                ".product, .fx-product-list-entry, article");
        }
        catch
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<ProductSearchCandidate>> SearchDuckDuckGoAsync(string searchQuery, string originalQuery, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(7));

            var url = $"https://html.duckduckgo.com/html/?q={Uri.EscapeDataString(searchQuery.Trim())}";
            var html = await GetHtmlAsync(url, "en-US,en;q=0.9,de;q=0.8", timeoutCts.Token);
            return html is null ? [] : ParseDuckDuckGoHtml(html, originalQuery);
        }
        catch
        {
            return [];
        }
    }

    public static IReadOnlyList<ProductSearchCandidate> ParseDuckDuckGoHtml(string html, string originalQuery)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return [];
        }

        var parser = new HtmlParser();
        using var doc = parser.ParseDocument(html);

        var results = new List<ProductSearchCandidate>();
        foreach (var link in doc.QuerySelectorAll("a.result__a").Take(10))
        {
            var rawHref = link.GetAttribute("href");
            var title = WebUtility.HtmlDecode(link.TextContent?.Trim() ?? string.Empty);
            if (string.IsNullOrWhiteSpace(rawHref) || string.IsNullOrWhiteSpace(title))
                continue;

            var targetUrl = UnwrapDuckDuckGoUrl(rawHref);
            if (string.IsNullOrWhiteSpace(targetUrl) || !Uri.TryCreate(targetUrl, UriKind.Absolute, out var uri))
                continue;

            var host = uri.Host.ToLowerInvariant().Replace("www.", "");
            if (NonShopDomains.Any(d => host.Contains(d, StringComparison.OrdinalIgnoreCase)
                                        || targetUrl.Contains(d, StringComparison.OrdinalIgnoreCase)))
                continue;

            var container = link.ParentElement?.ParentElement;
            var snippet = container?.TextContent ?? string.Empty;
            var priceCents = ComparisonPageOfferParser.ExtractEmbeddedPriceCents(snippet);
            var currency = snippet.Contains('$') && !snippet.Contains('€') ? "USD"
                : snippet.Contains('£') && !snippet.Contains('€') ? "GBP"
                : "EUR";

            var score = ScoreTitleMatch(originalQuery, title);
            // Slight relevancy boost for official brand product pages (/products/, /dp/)
            if (uri.AbsolutePath.Contains("/products/", StringComparison.OrdinalIgnoreCase)
                || uri.AbsolutePath.Contains("/dp/", StringComparison.OrdinalIgnoreCase))
            {
                score += 0.15;
            }

            results.Add(new ProductSearchCandidate(
                Title: title,
                Url: targetUrl,
                SourceName: host,
                ImageUrl: null,
                PriceCents: priceCents,
                Currency: currency,
                MatchScore: score));
        }

        return results;
    }

    private static string? UnwrapDuckDuckGoUrl(string rawHref)
    {
        var match = UddgRegex().Match(rawHref);
        if (match.Success)
        {
            return Uri.UnescapeDataString(match.Groups[1].Value);
        }

        return rawHref.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? rawHref : null;
    }

    private static IReadOnlyList<ProductSearchCandidate> ParseGenericProductCards(
        string html,
        Uri baseUri,
        string sourceName,
        string query,
        string cardSelector)
    {
        var parser = new HtmlParser();
        using var doc = parser.ParseDocument(html);

        var results = new List<ProductSearchCandidate>();
        foreach (var card in doc.QuerySelectorAll(cardSelector).Take(20))
        {
            var anchor = card.QuerySelector("a[href]");
            var href = anchor?.GetAttribute("href");
            if (string.IsNullOrWhiteSpace(href) || !Uri.TryCreate(baseUri, href, out var absUrl))
                continue;

            var title = card.QuerySelector("h2, h3, .product--title, .product-title, .title")?.TextContent.Trim()
                ?? anchor?.GetAttribute("title")?.Trim()
                ?? anchor?.TextContent.Trim();

            if (string.IsNullOrWhiteSpace(title) || title.Length < 4)
                continue;

            var priceCents = ComparisonPageOfferParser.ExtractEmbeddedPriceCents(card.TextContent);
            if (!priceCents.HasValue)
                continue;

            var imgEl = card.QuerySelector("img");
            var img = imgEl?.GetAttribute("src") ?? imgEl?.GetAttribute("data-src");
            if (!string.IsNullOrWhiteSpace(img) && Uri.TryCreate(baseUri, img, out var absImg))
                img = absImg.AbsoluteUri;

            results.Add(new ProductSearchCandidate(
                title, absUrl.AbsoluteUri, sourceName, img, priceCents, "EUR", ScoreTitleMatch(query, title)));
        }

        return results;
    }

    public static IReadOnlyList<ProductSearchCandidate> ParseAmazonSearchHtml(
        string html,
        string query,
        string domain = "amazon.de",
        string currency = "EUR")
    {
        if (string.IsNullOrWhiteSpace(html)
            || html.Contains("/errors/validateCaptcha", StringComparison.OrdinalIgnoreCase)
            || html.Contains("captchacharacters", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var parser = new HtmlParser();
        using var doc = parser.ParseDocument(html);

        var candidates = new List<ProductSearchCandidate>();
        var seenAsins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var card in doc.QuerySelectorAll("div[data-component-type='s-search-result'][data-asin]"))
        {
            var asin = card.GetAttribute("data-asin")?.Trim();
            if (string.IsNullOrWhiteSpace(asin) || asin.Length != 10 || !seenAsins.Add(asin))
                continue;

            var title = card.QuerySelector("h2 span")?.TextContent.Trim()
                ?? card.QuerySelector("h2")?.TextContent.Trim();
            if (string.IsNullOrWhiteSpace(title))
                continue;

            int? priceCents = null;
            foreach (var offscreen in card.QuerySelectorAll(".a-price .a-offscreen"))
            {
                priceCents = UniversalShopProvider.TryParseFlexiblePriceToCents(offscreen.TextContent);
                if (priceCents.HasValue) break;
            }

            if (!priceCents.HasValue)
            {
                var whole = card.QuerySelector(".a-price-whole")?.TextContent.Trim().TrimEnd(',', '.');
                var frac = card.QuerySelector(".a-price-fraction")?.TextContent.Trim();
                if (!string.IsNullOrWhiteSpace(whole))
                {
                    priceCents = UniversalShopProvider.TryParseFlexiblePriceToCents(
                        string.IsNullOrWhiteSpace(frac) ? whole : $"{whole}.{frac}");
                }
            }

            if (!priceCents.HasValue)
                continue;

            var imageUrl = card.QuerySelector("img.s-image")?.GetAttribute("src");
            var score = ScoreTitleMatch(query, title);

            candidates.Add(new ProductSearchCandidate(
                Title: title,
                Url: $"https://www.{domain}/dp/{asin.ToUpperInvariant()}",
                SourceName: domain,
                ImageUrl: string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl,
                PriceCents: priceCents,
                Currency: currency,
                MatchScore: score));
        }

        return DeduplicateAndRank(candidates, maxResults: 100);
    }

    public static IReadOnlyList<ProductSearchCandidate> ParseBilligerSearchHtml(string html, string query)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return [];
        }

        var parser = new HtmlParser();
        using var doc = parser.ParseDocument(html);

        var candidates = new List<ProductSearchCandidate>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var anchor in doc.QuerySelectorAll("a[href*='/pricelist/']"))
        {
            var href = anchor.GetAttribute("href");
            if (string.IsNullOrWhiteSpace(href))
                continue;

            var path = href.Split('?', '#')[0];
            if (!path.StartsWith("/pricelist/", StringComparison.OrdinalIgnoreCase) || !seenPaths.Add(path))
                continue;

            var container = anchor.ParentElement?.ParentElement ?? anchor;
            var title = anchor.GetAttribute("title")?.Trim();
            if (string.IsNullOrWhiteSpace(title))
                title = anchor.TextContent?.Trim();

            if (string.IsNullOrWhiteSpace(title) || title.Length < 4 || title.Contains('€'))
                title = FormatTitleFromBilligerSlug(path);

            if (string.IsNullOrWhiteSpace(title))
                continue;

            var priceCents = ComparisonPageOfferParser.ExtractEmbeddedPriceCents(container.TextContent);
            var imgEl = container.QuerySelector("img");
            var img = imgEl?.GetAttribute("src")
                ?? imgEl?.GetAttribute("data-src")
                ?? imgEl?.GetAttribute("srcset")?.Split(' ', ',').FirstOrDefault(s => s.StartsWith("http", StringComparison.OrdinalIgnoreCase));

            var score = ScoreTitleMatch(query, title);
            candidates.Add(new ProductSearchCandidate(
                Title: title,
                Url: $"https://www.billiger.de{path}",
                SourceName: "billiger.de",
                ImageUrl: string.IsNullOrWhiteSpace(img) || !img.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? null : img,
                PriceCents: priceCents,
                Currency: "EUR",
                MatchScore: score));
        }

        return DeduplicateAndRank(candidates, maxResults: 100);
    }

    public static IReadOnlyList<ProductSearchCandidate> DeduplicateAndRank(
        List<ProductSearchCandidate> candidates,
        int maxResults = 6)
    {
        var limit = Math.Clamp(maxResults, 1, 100);
        var deduped = candidates
            .GroupBy(c => NormalizeTitleKey(c.Title), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(EffectiveSortPrice).ThenByDescending(x => x.MatchScore).First())
            .ToList();

        if (deduped.Any(c => c.MatchScore >= 0.50))
        {
            deduped = deduped.Where(c => c.MatchScore > 0.15).ToList();
        }

        var ordered = deduped
            .OrderBy(c => c.MatchScore >= 0.70 ? 0 : 1)
            .ThenBy(EffectiveSortPrice)
            .ThenByDescending(c => Math.Round(c.MatchScore, 2))
            .ToList();

        var distinctSources = ordered.Select(c => c.SourceName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (distinctSources <= 1 || ordered.Count <= limit)
        {
            return ordered.Take(limit).ToList();
        }

        var perSourceCap = Math.Max(2, (int)Math.Ceiling(limit / 2.5));
        var mixed = new List<ProductSearchCandidate>(limit);
        var perSourceCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var overflow = new List<ProductSearchCandidate>();

        foreach (var item in ordered)
        {
            perSourceCount.TryGetValue(item.SourceName, out var count);
            if (count < perSourceCap && mixed.Count < limit)
            {
                mixed.Add(item);
                perSourceCount[item.SourceName] = count + 1;
            }
            else
            {
                overflow.Add(item);
            }
        }

        foreach (var item in overflow)
        {
            if (mixed.Count >= limit) break;
            mixed.Add(item);
        }

        return mixed;
    }

    private async Task<string?> GetHtmlAsync(string url, string acceptLanguage, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        req.Headers.TryAddWithoutValidation("Accept",
            "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        req.Headers.TryAddWithoutValidation("Accept-Language", acceptLanguage);

        using var resp = await _httpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        return await resp.Content.ReadAsStringAsync(ct);
    }

    private static double EffectiveSortPrice(ProductSearchCandidate candidate)
    {
        if (!candidate.PriceCents.HasValue)
        {
            // Keep high-relevancy official brand/web links visible right after priced matches
            return candidate.MatchScore >= 0.90 ? 9_000_000.0 - (candidate.MatchScore * 1000.0) : double.MaxValue;
        }

        var eurCents = CurrencyFormatter.ToApproxEurCents(candidate.PriceCents.Value, candidate.Currency);
        var isAmazon = candidate.SourceName.StartsWith("amazon.", StringComparison.OrdinalIgnoreCase);
        return isAmazon ? eurCents * 0.95 : eurCents;
    }

    private static int MaxFuzzyDistance(int tokenLength) => tokenLength >= 7 ? 3 : 2;

    private static int LevenshteinDistance(string a, string b)
    {
        var n = a.Length;
        var m = b.Length;
        if (Math.Abs(n - m) > 3) return 4;

        var dp = new int[n + 1, m + 1];
        for (var i = 0; i <= n; i++) dp[i, 0] = i;
        for (var j = 0; j <= m; j++) dp[0, j] = j;

        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= m; j++)
            {
                var cost = char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
                dp[i, j] = Math.Min(
                    Math.Min(dp[i - 1, j] + 1, dp[i, j - 1] + 1),
                    dp[i - 1, j - 1] + cost);
            }
        }

        return dp[n, m];
    }

    private static string NormalizeTitleKey(string title) =>
        WhitespaceRegex().Replace(title.Trim().ToLowerInvariant(), " ");

    private static string FormatTitleFromBilligerSlug(string path)
    {
        var slug = path.Replace("/pricelist/", "", StringComparison.OrdinalIgnoreCase);
        var dashIdx = slug.IndexOf('-');
        if (dashIdx > 0 && dashIdx < slug.Length - 1)
            slug = slug[(dashIdx + 1)..];

        return string.Join(' ', slug.Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }

    private static List<string> Tokenize(string text)
    {
        return TokenRegex().Matches(text.ToLowerInvariant())
            .Select(m => m.Value)
            .Where(t => t.Length >= 2 || char.IsDigit(t[0]))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    [GeneratedRegex(@"^[a-z0-9\-]+(\.[a-z0-9\-]+)+(/.*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex DomainLikeRegex();

    [GeneratedRegex(@"[a-z0-9]+", RegexOptions.IgnoreCase)]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    private static int? ExtractWholeEuroPriceCents(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = WholeEuroPriceRegex().Match(text);
        if (!match.Success) return null;
        var digits = match.Groups[1].Value.Replace(".", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        return int.TryParse(digits, System.Globalization.CultureInfo.InvariantCulture, out var euros) && euros > 0
            ? euros * 100
            : null;
    }

    [GeneratedRegex(@"(\d{1,3}(?:[.\s]\d{3})+|\d{1,5})\s*€")]
    private static partial Regex WholeEuroPriceRegex();

    [GeneratedRegex(@"uddg=([^&]+)", RegexOptions.IgnoreCase)]
    private static partial Regex UddgRegex();
}
