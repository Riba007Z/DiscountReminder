using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;

namespace DiscountReminder.Core.Services;

public sealed partial class ProductSearchService
{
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

        return matched / queryTokens.Count;
    }

    public async Task<IReadOnlyList<ProductSearchCandidate>> SearchByNameAsync(string query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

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

        return candidates
            .OrderByDescending(c => c.MatchScore)
            .ThenBy(c => c.Title.Length)
            .Take(6)
            .ToList();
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
}
