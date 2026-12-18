using System.Text.Json;

namespace DiscountReminder.Core.Integrations;

public sealed class AffiliateConfig
{
    public bool Enabled { get; set; }
    public Dictionary<string, string> AmazonTagsByHost { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<AffiliateDeepLinkRule> DeepLinkRules { get; set; } = [];
}

public sealed class AffiliateDeepLinkRule
{
    public string HostContains { get; set; } = string.Empty;
    public string NetworkName { get; set; } = string.Empty;
    /// <summary>
    /// Template supporting {encodedUrl} or {rawUrl}.
    /// Example (CJ / BigBang): "https://www.anrdoezrs.net/links/12345/type/dlg/{rawUrl}"
    /// Example (Awin / Dognet): "https://www.awin1.com/cread.php?awinmid=123&amp;awinaffid=456&amp;ued={encodedUrl}"
    /// </summary>
    public string UrlTemplate { get; set; } = string.Empty;
}

/// <summary>
/// Pluggable, opt-in affiliate URL builder ready for Amazon Associates, CJ Affiliate (BigBang.si),
/// Dognet, Awin, and TradeDoubler. Returns URLs untouched unless explicitly configured and enabled.
/// </summary>
public sealed class AffiliateLinkService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private AffiliateConfig _config;

    public AffiliateLinkService(AffiliateConfig? config = null)
    {
        _config = config ?? new AffiliateConfig();
    }

    public bool IsEnabled => _config.Enabled;

    public static AffiliateLinkService LoadFromFileOrDefault(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
            {
                var json = File.ReadAllText(filePath);
                var cfg = JsonSerializer.Deserialize<AffiliateConfig>(json, JsonOptions);
                if (cfg is not null)
                {
                    return new AffiliateLinkService(cfg);
                }
            }
        }
        catch
        {
            // Fall back to disabled default config on malformed JSON
        }

        return new AffiliateLinkService();
    }

    public string DecorateOutboundUrl(string originalUrl)
    {
        if (!_config.Enabled || string.IsNullOrWhiteSpace(originalUrl))
        {
            return originalUrl;
        }

        if (!Uri.TryCreate(originalUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return originalUrl;
        }

        var host = uri.Host.ToLowerInvariant().Replace("www.", "", StringComparison.Ordinal);

        // 1. Amazon Associates tag
        if (host.StartsWith("amazon.", StringComparison.Ordinal)
            && _config.AmazonTagsByHost.TryGetValue(host, out var tag)
            && !string.IsNullOrWhiteSpace(tag))
        {
            return AppendOrReplaceQueryParam(uri, "tag", tag.Trim());
        }

        // 2. Affiliate Network deep-link wrappers (CJ, Dognet, Awin, TradeDoubler)
        foreach (var rule in _config.DeepLinkRules)
        {
            if (string.IsNullOrWhiteSpace(rule.HostContains) || string.IsNullOrWhiteSpace(rule.UrlTemplate))
            {
                continue;
            }

            if (host.Contains(rule.HostContains.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return rule.UrlTemplate
                    .Replace("{encodedUrl}", Uri.EscapeDataString(uri.AbsoluteUri), StringComparison.Ordinal)
                    .Replace("{rawUrl}", uri.AbsoluteUri, StringComparison.Ordinal);
            }
        }

        return originalUrl;
    }

    private static string AppendOrReplaceQueryParam(Uri uri, string key, string value)
    {
        var builder = new UriBuilder(uri);
        var query = builder.Query.TrimStart('?');
        var pairs = string.IsNullOrWhiteSpace(query)
            ? new List<string>()
            : query.Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Where(p => !p.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                .ToList();

        pairs.Add($"{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value)}");
        builder.Query = string.Join('&', pairs);
        return builder.Uri.AbsoluteUri;
    }
}
