using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using Xunit;

namespace DiscountReminder.Core.Tests.Scraping;

public sealed class UniversalShopProviderTests
{
    private readonly UniversalShopProvider _provider = new(new HttpClient());

    [Fact]
    public void ParseHtml_JsonLdProductWithOffer_ExtractsTitleImageAndPrice()
    {
        const string html = """
            <html><head>
              <script type="application/ld+json">
              {
                "@context": "https://schema.org",
                "@type": "Product",
                "name": "Logitech MX Master 3S",
                "image": ["https://cdn.example.de/mx3s.jpg"],
                "offers": {
                  "@type": "Offer",
                  "price": "89.99",
                  "priceCurrency": "EUR"
                }
              }
              </script>
            </head><body></body></html>
            """;

        var result = _provider.ParseHtml(html, new Uri("https://www.mediamarkt.de/de/product/mx-master-3s-123.html"));

        Assert.True(result.IsSuccess);
        Assert.Equal("Logitech MX Master 3S", result.Title);
        Assert.Equal("https://cdn.example.de/mx3s.jpg", result.ImageUrl);
        Assert.Equal(8999, result.CurrentPriceCents);
        Assert.Equal("EUR", result.Currency);
    }

    [Fact]
    public void ParseHtml_JsonLdGraphWithAggregateOffer_ExtractsLowAndHighPriceDiscount()
    {
        const string html = """
            <html><head>
              <script type="application/ld+json">
              {
                "@context": "https://schema.org",
                "@graph": [
                  { "@type": "WebPage", "name": "Store" },
                  {
                    "@type": "Product",
                    "name": "Keychron K2 Pro",
                    "image": "https://shop.example.de/k2.png",
                    "offers": {
                      "@type": "AggregateOffer",
                      "lowPrice": 99.00,
                      "highPrice": 120.00,
                      "priceCurrency": "EUR"
                    }
                  }
                ]
              }
              </script>
            </head><body></body></html>
            """;

        var result = _provider.ParseHtml(html, new Uri("https://shop.example.de/k2-pro"));

        Assert.True(result.IsSuccess);
        Assert.Equal("Keychron K2 Pro", result.Title);
        Assert.Equal(9900, result.CurrentPriceCents);
        Assert.Equal(12000, result.OriginalPriceCents);
        Assert.Equal(18, result.DiscountPercent);
    }

    [Fact]
    public void ParseHtml_OpenGraphAndMicrodataFallback_ExtractsProductDetails()
    {
        const string html = """
            <html><head>
              <meta property="og:title" content="Sony WH-1000XM5" />
              <meta property="og:image" content="https://example.de/sony.jpg" />
              <meta property="product:price:amount" content="279,50" />
              <meta property="product:price:currency" content="EUR" />
            </head><body></body></html>
            """;

        var result = _provider.ParseHtml(html, new Uri("https://www.galaxus.de/de/s1/product/sony-123"));

        Assert.True(result.IsSuccess);
        Assert.Equal("Sony WH-1000XM5", result.Title);
        Assert.Equal("https://example.de/sony.jpg", result.ImageUrl);
        Assert.Equal(27950, result.CurrentPriceCents);
    }

    [Fact]
    public void TryExtractExternalId_NormalizesHostAndPathWithoutQueryOrTrailingSlash()
    {
        var id1 = _provider.TryExtractExternalId(new Uri("https://www.galaxus.de/de/s1/product/sony-123/?utm_source=abc"));
        var id2 = _provider.TryExtractExternalId(new Uri("https://galaxus.de/de/s1/product/sony-123"));

        Assert.Equal(id1, id2);
        Assert.Equal("galaxus.de/de/s1/product/sony-123", id1);
    }
}
