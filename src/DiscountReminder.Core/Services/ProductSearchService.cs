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
        var titleTokens = Tokenize(candidateTitle).ToHashSet(StringComparer.OrdinalIgnoreCase);

        double matched = 0.0;
        foreach (var token in queryTokens)
        {
            if (titleTokens.Contains(token))
            {
                matched += 1.0;
            }
            else if (titleLower.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                matched += 0.75;
            }
        }

        var score = matched / queryTokens.Count;

        // Strong relevancy bonus when the product title starts with the searched brand/model
        if (titleLower.StartsWith(queryTokens[0], StringComparison.OrdinalIgnoreCase))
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

    public async Task<IReadOnlyList<ProductSearchCandidate>> SearchByNameAsync(string query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var amazonTask = SearchAmazonAsync(query, ct);
        var billigerTask = SearchBilligerAsync(query, ct);

        await Task.WhenAll(amazonTask, billigerTask);

        var merged = new List<ProductSearchCandidate>();
        merged.AddRange(await amazonTask);
        merged.AddRange(await billigerTask);

        return DeduplicateAndRank(merged);
    }

    private async Task<IReadOnlyList<ProductSearchCandidate>> SearchAmazonAsync(string query, CancellationToken ct)
    {
        try
        {
            var url = $"https://www.amazon.de/s?k={Uri.EscapeDataString(query.Trim())}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            req.Headers.TryAddWithoutValidation("Accept",
                "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            req.Headers.TryAddWithoutValidation("Accept-Language", "de-DE,de;q=0.9,en-US;q=0.8,en;q=0.7");

            using var resp = await _httpClient.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return [];
            }

            var html = await resp.Content.ReadAsStringAsync(ct);
            return ParseAmazonSearchHtml(html, query);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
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
            var url = $"https://www.billiger.de/search?searchstring={Uri.EscapeDataString(query.Trim())}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            req.Headers.TryAddWithoutValidation("Accept-Language", "de-DE,de;q=0.9,en;q=0.8");

            using var resp = await _httpClient.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return [];
            }

            var html = await resp.Content.ReadAsStringAsync(ct);
            return ParseBilligerSearchHtml(html, query);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return [];
        }
    }

    public static IReadOnlyList<ProductSearchCandidate> ParseAmazonSearchHtml(string html, string query)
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
            {
                continue;
            }

            var title = card.QuerySelector("h2 span")?.TextContent.Trim()
                ?? card.QuerySelector("h2")?.TextContent.Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var priceText = card.QuerySelector(".a-price .a-offscreen")?.TextContent;
            var priceCents = UniversalShopProvider.TryParseFlexiblePriceToCents(priceText);
            if (!priceCents.HasValue)
            {
                continue;
            }

            var imageUrl = card.QuerySelector("img.s-image")?.GetAttribute("src");
            var score = ScoreTitleMatch(query, title);

            candidates.Add(new ProductSearchCandidate(
                Title: title,
                Url: $"https://www.amazon.de/dp/{asin.ToUpperInvariant()}",
                SourceName: "amazon.de",
                ImageUrl: string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl,
                PriceCents: priceCents,
                Currency: "EUR",
                MatchScore: score));
        }

        return DeduplicateAndRank(candidates);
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
            {
                continue;
            }

            var path = href.Split('?', '#')[0];
            if (!path.StartsWith("/pricelist/", StringComparison.OrdinalIgnoreCase) || !seenPaths.Add(path))
            {
                continue;
            }

            var container = anchor.ParentElement?.ParentElement ?? anchor;
            var title = anchor.GetAttribute("title")?.Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                title = anchor.TextContent?.Trim();
            }

            if (string.IsNullOrWhiteSpace(title) || title.Length < 4 || title.Contains('€'))
            {
                title = FormatTitleFromBilligerSlug(path);
            }

            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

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

        return DeduplicateAndRank(candidates);
    }

    public static IReadOnlyList<ProductSearchCandidate> DeduplicateAndRank(List<ProductSearchCandidate> candidates)
    {
        return candidates
            .GroupBy(c => NormalizeTitleKey(c.Title), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(EffectiveSortPrice).ThenByDescending(x => x.MatchScore).First())
            // Keep real product matches ahead of penalized accessories/bags
            .OrderBy(c => c.MatchScore >= 0.70 ? 0 : 1)
            // Primary sort: cheapest price (with a slight 5% preference for Amazon)
            .ThenBy(EffectiveSortPrice)
            // Secondary sort: highest relevancy
            .ThenByDescending(c => Math.Round(c.MatchScore, 2))
            .Take(6)
            .ToList();
    }

    private static double EffectiveSortPrice(ProductSearchCandidate candidate)
    {
        if (!candidate.PriceCents.HasValue)
        {
            return double.MaxValue;
        }

        var isAmazon = candidate.SourceName.StartsWith("amazon.", StringComparison.OrdinalIgnoreCase);
        return isAmazon ? candidate.PriceCents.Value * 0.95 : candidate.PriceCents.Value;
    }

    private static string NormalizeTitleKey(string title) =>
        WhitespaceRegex().Replace(title.Trim().ToLowerInvariant(), " ");

    private static string FormatTitleFromBilligerSlug(string path)
    {
        var slug = path.Replace("/pricelist/", "", StringComparison.OrdinalIgnoreCase);
        var dashIdx = slug.IndexOf('-');
        if (dashIdx > 0 && dashIdx < slug.Length - 1)
        {
            slug = slug[(dashIdx + 1)..];
        }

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
}
