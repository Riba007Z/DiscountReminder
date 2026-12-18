using System.Net.Http;
using System.Text.Json;
using System.Xml.Linq;
using DiscountReminder.Core.Scraping;

namespace DiscountReminder.Core.Integrations;

public sealed record FeedOffer(
    string StoreName,
    string Title,
    string? Ean,
    int PriceCents,
    string Currency,
    string ProductUrl,
    bool InStock = true);

public sealed class FeedIntegrationConfig
{
    public string? RemoteFeedApiBaseUrl { get; set; }
    public string? RemoteFeedApiKey { get; set; }
    public List<string> LocalFeedFiles { get; set; } = [];
}

/// <summary>
/// Parses official XML/CSV affiliate product feeds (CJ/BigBang, Dognet, Awin, Google Shopping, Heureka/Ceneje)
/// and optionally queries a future remote backend Feed API by EAN/GTIN or title.
/// </summary>
public sealed class ProductFeedService
{
    private readonly HttpClient _httpClient;
    private readonly FeedIntegrationConfig _config;

    public ProductFeedService(HttpClient httpClient, FeedIntegrationConfig? config = null)
    {
        _httpClient = httpClient;
        _config = config ?? new FeedIntegrationConfig();
    }

    public static ProductFeedService LoadFromFileOrDefault(HttpClient httpClient, string configPath)
    {
        try
        {
            if (File.Exists(configPath))
            {
                var cfg = JsonSerializer.Deserialize<FeedIntegrationConfig>(
                    File.ReadAllText(configPath),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (cfg is not null)
                {
                    return new ProductFeedService(httpClient, cfg);
                }
            }
        }
        catch
        {
            // Ignore malformed integration config
        }

        return new ProductFeedService(httpClient);
    }

    public async Task<IReadOnlyList<FeedOffer>> QueryOffersAsync(
        string? ean,
        string queryTitle,
        CancellationToken ct = default)
    {
        var results = new List<FeedOffer>();

        // 1. Optional Remote Feed API (for future BigBang/Mimovrste/Awin backend)
        if (!string.IsNullOrWhiteSpace(_config.RemoteFeedApiBaseUrl))
        {
            var remote = await FetchRemoteApiOffersAsync(ean, queryTitle, ct);
            results.AddRange(remote);
        }

        // 2. Local XML/CSV affiliate feeds (for testing or offline partner catalogs)
        foreach (var path in _config.LocalFeedFiles)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
            try
            {
                var content = await File.ReadAllTextAsync(path, ct);
                var storeFallback = Path.GetFileNameWithoutExtension(path);
                var parsed = path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
                    ? ParseCsvFeed(content, storeFallback)
                    : ParseXmlFeed(content, storeFallback);

                results.AddRange(MatchOffers(parsed, ean, queryTitle));
            }
            catch
            {
                // Skip unreadable feed file
            }
        }

        return results
            .Where(o => o.PriceCents > 0 && !string.IsNullOrWhiteSpace(o.ProductUrl))
            .OrderBy(o => o.PriceCents)
            .ToList();
    }

    public static IReadOnlyList<FeedOffer> ParseXmlFeed(string xmlContent, string defaultStoreName = "Partner Feed")
    {
        if (string.IsNullOrWhiteSpace(xmlContent)) return [];

        try
        {
            var doc = XDocument.Parse(xmlContent);
            var offers = new List<FeedOffer>();

            var itemElements = doc.Descendants()
                .Where(e => e.Name.LocalName.Equals("item", StringComparison.OrdinalIgnoreCase)
                    || e.Name.LocalName.Equals("SHOPITEM", StringComparison.OrdinalIgnoreCase)
                    || e.Name.LocalName.Equals("product", StringComparison.OrdinalIgnoreCase));

            foreach (var el in itemElements)
            {
                var title = GetChildValue(el, "title", "PRODUCTNAME", "name");
                var url = GetChildValue(el, "link", "URL", "product_url", "buyurl");
                var priceRaw = GetChildValue(el, "sale_price", "price", "PRICE_VAT", "price_vat");
                var ean = NormalizeDigits(GetChildValue(el, "gtin", "gtin13", "EAN", "ean"));
                var store = GetChildValue(el, "store", "merchant", "advertiser", "shop") ?? defaultStoreName;
                var currency = GetChildValue(el, "currency", "price_currency") ?? DetectCurrency(priceRaw);
                var avail = GetChildValue(el, "availability", "in_stock");

                var priceCents = UniversalShopProvider.TryParseFlexiblePriceToCents(priceRaw);
                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(url) || !priceCents.HasValue || priceCents.Value <= 0)
                {
                    continue;
                }

                var inStock = string.IsNullOrWhiteSpace(avail)
                    || !avail.Contains("out", StringComparison.OrdinalIgnoreCase);

                offers.Add(new FeedOffer(store.Trim(), title.Trim(), ean, priceCents.Value, currency, url.Trim(), inStock));
            }

            return offers;
        }
        catch
        {
            return [];
        }
    }

    public static IReadOnlyList<FeedOffer> ParseCsvFeed(string csvContent, string defaultStoreName = "Partner Feed")
    {
        if (string.IsNullOrWhiteSpace(csvContent)) return [];

        var lines = csvContent.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2) return [];

        var headers = SplitCsvLine(lines[0]).Select(h => h.Trim().ToLowerInvariant()).ToList();
        var titleIdx = FindColumn(headers, "title", "product_name", "name");
        var priceIdx = FindColumn(headers, "sale_price", "search_price", "price");
        var urlIdx = FindColumn(headers, "aw_deep_link", "deep_link", "url", "link", "product_url");
        var eanIdx = FindColumn(headers, "ean", "gtin", "gtin13", "product_gtin");
        var storeIdx = FindColumn(headers, "merchant_name", "store", "advertiser", "shop");
        var curIdx = FindColumn(headers, "currency", "price_currency");

        if (titleIdx < 0 || priceIdx < 0 || urlIdx < 0) return [];

        var offers = new List<FeedOffer>();
        for (var i = 1; i < lines.Length; i++)
        {
            var cols = SplitCsvLine(lines[i]);
            if (cols.Count <= Math.Max(titleIdx, Math.Max(priceIdx, urlIdx))) continue;

            var title = cols[titleIdx].Trim();
            var priceRaw = cols[priceIdx].Trim();
            var url = cols[urlIdx].Trim();
            var ean = eanIdx >= 0 && eanIdx < cols.Count ? NormalizeDigits(cols[eanIdx]) : null;
            var store = storeIdx >= 0 && storeIdx < cols.Count && !string.IsNullOrWhiteSpace(cols[storeIdx])
                ? cols[storeIdx].Trim()
                : defaultStoreName;
            var currency = curIdx >= 0 && curIdx < cols.Count && !string.IsNullOrWhiteSpace(cols[curIdx])
                ? cols[curIdx].Trim().ToUpperInvariant()
                : DetectCurrency(priceRaw);

            var priceCents = UniversalShopProvider.TryParseFlexiblePriceToCents(priceRaw);
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(url) || !priceCents.HasValue || priceCents.Value <= 0)
            {
                continue;
            }

            offers.Add(new FeedOffer(store, title, ean, priceCents.Value, currency, url, true));
        }

        return offers;
    }

    public static IReadOnlyList<FeedOffer> MatchOffers(
        IEnumerable<FeedOffer> offers,
        string? ean,
        string queryTitle)
    {
        var normalizedEan = NormalizeDigits(ean);
        var list = offers.ToList();

        if (!string.IsNullOrWhiteSpace(normalizedEan))
        {
            var exactEan = list.Where(o => string.Equals(o.Ean, normalizedEan, StringComparison.Ordinal)).ToList();
            if (exactEan.Count > 0)
            {
                return exactEan;
            }
        }

        if (string.IsNullOrWhiteSpace(queryTitle)) return [];

        var tokens = queryTitle.Split([' ', '-', '_', '/', ','], StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (tokens.Count == 0) return [];

        return list
            .Where(o => tokens.Count(t => o.Title.Contains(t, StringComparison.OrdinalIgnoreCase)) >= Math.Ceiling(tokens.Count * 0.6))
            .ToList();
    }

    private async Task<IReadOnlyList<FeedOffer>> FetchRemoteApiOffersAsync(string? ean, string queryTitle, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));

            var baseUrl = _config.RemoteFeedApiBaseUrl!.TrimEnd('/');
            var url = $"{baseUrl}/offers?ean={Uri.EscapeDataString(ean ?? "")}&q={Uri.EscapeDataString(queryTitle)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(_config.RemoteFeedApiKey))
            {
                req.Headers.TryAddWithoutValidation("X-API-Key", _config.RemoteFeedApiKey);
            }

            using var resp = await _httpClient.SendAsync(req, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode) return [];

            var json = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            var parsed = JsonSerializer.Deserialize<List<FeedOffer>>(
                json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            return parsed ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static string? GetChildValue(XElement parent, params string[] localNames)
    {
        foreach (var name in localNames)
        {
            var el = parent.Elements().FirstOrDefault(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (el is not null && !string.IsNullOrWhiteSpace(el.Value))
            {
                return el.Value.Trim();
            }
        }
        return null;
    }

    private static string? NormalizeDigits(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var digits = new string(raw.Where(char.IsDigit).ToArray());
        return digits.Length is >= 8 and <= 14 ? digits : null;
    }

    private static string DetectCurrency(string? rawPrice)
    {
        if (string.IsNullOrWhiteSpace(rawPrice)) return "EUR";
        if (rawPrice.Contains("USD", StringComparison.OrdinalIgnoreCase) || rawPrice.Contains('$')) return "USD";
        if (rawPrice.Contains("GBP", StringComparison.OrdinalIgnoreCase) || rawPrice.Contains('£')) return "GBP";
        return "EUR";
    }

    private static int FindColumn(List<string> headers, params string[] names)
    {
        foreach (var n in names)
        {
            var idx = headers.IndexOf(n);
            if (idx >= 0) return idx;
        }
        return -1;
    }

    private static List<string> SplitCsvLine(string line)
    {
        var cols = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (ch == ',' && !inQuotes)
            {
                cols.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        cols.Add(current.ToString());
        return cols;
    }
}
