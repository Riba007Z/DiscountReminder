using DiscountReminder.Core.Integrations;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using Xunit;

namespace DiscountReminder.Core.Tests.Services;

public sealed class IntegrationsTests
{
    [Fact]
    public void AffiliateLinkService_LeavesUrlsUntouchedWhenDisabled_AndDecoratesWhenEnabled()
    {
        var disabled = new AffiliateLinkService(new AffiliateConfig { Enabled = false });
        Assert.Equal("https://www.amazon.de/dp/B07W6HLJJT", disabled.DecorateOutboundUrl("https://www.amazon.de/dp/B07W6HLJJT"));

        var enabled = new AffiliateLinkService(new AffiliateConfig
        {
            Enabled = true,
            AmazonTagsByHost = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["amazon.de"] = "discountrem-21"
            },
            DeepLinkRules =
            [
                new AffiliateDeepLinkRule
                {
                    HostContains = "bigbang.si",
                    NetworkName = "CJ Affiliate",
                    UrlTemplate = "https://www.anrdoezrs.net/links/99999/type/dlg/{rawUrl}"
                }
            ]
        });

        var amazonUrl = enabled.DecorateOutboundUrl("https://www.amazon.de/dp/B07W6HLJJT?th=1");
        Assert.Contains("tag=discountrem-21", amazonUrl);
        Assert.Contains("th=1", amazonUrl);

        var bigBangUrl = enabled.DecorateOutboundUrl("https://www.bigbang.si/test-izdelek/");
        Assert.Equal("https://www.anrdoezrs.net/links/99999/type/dlg/https://www.bigbang.si/test-izdelek/", bigBangUrl);
    }

    [Fact]
    public void ProductFeedService_ParsesXmlAndCsvAndMatchesByExactEan()
    {
        const string xml = """
            <SHOP>
              <SHOPITEM>
                <PRODUCTNAME>Logitech MX Keys Mini Graphite</PRODUCTNAME>
                <URL>https://www.bigbang.si/mx-keys-mini</URL>
                <PRICE_VAT>84,99 €</PRICE_VAT>
                <EAN>5099206098152</EAN>
                <shop>BigBang.si</shop>
              </SHOPITEM>
            </SHOP>
            """;

        const string csv = """
            merchant_name,product_name,search_price,currency,ean,aw_deep_link
            Mimovrste,Logitech MX Keys Mini,81.50,EUR,5099206098152,https://www.mimovrste.com/mx-keys-mini
            """;

        var xmlOffers = ProductFeedService.ParseXmlFeed(xml);
        var csvOffers = ProductFeedService.ParseCsvFeed(csv);

        Assert.Single(xmlOffers);
        Assert.Equal(8499, xmlOffers[0].PriceCents);
        Assert.Equal("5099206098152", xmlOffers[0].Ean);

        Assert.Single(csvOffers);
        Assert.Equal(8150, csvOffers[0].PriceCents);

        var matched = ProductFeedService.MatchOffers(xmlOffers.Concat(csvOffers), "5099206098152", "unrelated title");
        Assert.Equal(2, matched.Count);
    }

    [Fact]
    public void UniversalShopProvider_ExtractsGtin13EanFromJsonLd()
    {
        const string html = """
            <html><head>
            <script type="application/ld+json">
            {
              "@type": "Product",
              "name": "Logitech MX Keys Mini",
              "gtin13": "5099206098152",
              "offers": { "@type": "Offer", "price": "79.99", "priceCurrency": "EUR" }
            }
            </script>
            </head><body></body></html>
            """;

        using var http = new HttpClient();
        var provider = new UniversalShopProvider(http);
        var result = provider.ParseHtml(html, new Uri("https://www.bigbang.si/mx-keys"));

        Assert.True(result.IsSuccess);
        Assert.Equal("5099206098152", result.Ean);
    }

    [Fact]
    public void CurrencyFormatter_ConvertsBetweenEurUsdAndGbp()
    {
        CurrencyFormatter.UpdateLiveRates(eurToUsd: 1.10, eurToGbp: 0.85);
        Assert.Equal(11000, CurrencyFormatter.ConvertCents(10000, "EUR", "USD"));
        Assert.Equal(8500, CurrencyFormatter.ConvertCents(10000, "EUR", "GBP"));
        Assert.Equal(10000, CurrencyFormatter.ConvertCents(10000, "EUR", "EUR"));
    }
}
