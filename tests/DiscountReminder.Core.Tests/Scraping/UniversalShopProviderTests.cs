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

    [Fact]
    public void ParseHtml_JsonLdProductGroupWithVariantsAndPriceSpecification_ExtractsPrice()
    {
        const string html = """
            <html><head>
              <script type="application/ld+json">
              {
                "@context": "https://schema.org",
                "@type": "ProductGroup",
                "name": "Atomic Redster G9 Revoshock S",
                "image": "https://ski.example.com/redster.jpg",
                "hasVariant": [
                  {
                    "@type": "Product",
                    "name": "Atomic Redster G9 177cm",
                    "offers": {
                      "@type": "Offer",
                      "priceCurrency": "EUR",
                      "priceSpecification": {
                        "@type": "UnitPriceSpecification",
                        "price": "699.95"
                      }
                    }
                  }
                ]
              }
              </script>
            </head><body></body></html>
            """;

        var result = _provider.ParseHtml(html, new Uri("https://www.sport-conrad.com/produkte/atomic/redster-g9.html"));

        Assert.True(result.IsSuccess);
        Assert.Equal("Atomic Redster G9 Revoshock S", result.Title);
        Assert.Equal(69995, result.CurrentPriceCents);
    }

    [Fact]
    public void ParseHtml_MagentoAndWooCommerceHtmlPriceSelectors_ExtractsDiscountedAndOriginalPrice()
    {
        const string html = """
            <html><body>
              <h1>Salomon QST 106 Freeride Ski</h1>
              <div class="price">
                <del><span class="woocommerce-Price-amount">650,00 €</span></del>
                <ins><span class="woocommerce-Price-amount">499,00 €</span></ins>
              </div>
            </body></html>
            """;

        var result = _provider.ParseHtml(html, new Uri("https://skishop.example.si/salomon-qst-106"));

        Assert.True(result.IsSuccess);
        Assert.Equal("Salomon QST 106 Freeride Ski", result.Title);
        Assert.Equal(49900, result.CurrentPriceCents);
        Assert.Equal(65000, result.OriginalPriceCents);
        Assert.Equal(23, result.DiscountPercent);
    }

    [Theory]
    [InlineData("<html><body><script src='https://challenges.cloudflare.com/turnstile/v0/api.js'></script></body></html>", null, true)]
    [InlineData("<html><body><div class='cf-turnstile'></div></body></html>", null, true)]
    [InlineData("<html><body>Normal page</body></html>", "Just a moment...", true)]
    [InlineData("<html><body><h1>JBL Tune 520BT</h1><span>44,99 €</span></body></html>", "JBL Tune 520BT | Big Bang", false)]
    public void IsAntiBotChallengePage_DetectsChallengesAccurately(string html, string? title, bool expected)
    {
        Assert.Equal(expected, UniversalShopProvider.IsAntiBotChallengePage(html, title));
    }
}
