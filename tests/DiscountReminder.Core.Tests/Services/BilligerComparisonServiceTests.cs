using DiscountReminder.Core.Services;
using Xunit;

namespace DiscountReminder.Core.Tests.Services;

public sealed class BilligerComparisonServiceTests
{
    [Fact]
    public void BuildSearchQuery_TrimsLongAmazonStyleTitleToCoreProductName()
    {
        var query = BilligerComparisonService.BuildSearchQuery(
            "Logitech MX Keys Mini Minimalist Wireless Illuminated Keyboard, Compact, Bluetooth, USB-C, Backlit Keys");

        Assert.Equal("Logitech MX Keys Mini Minimalist Wireless", query);
    }

    [Fact]
    public void ExtractTopPricelistPath_FindsFirstPricelistHref()
    {
        const string searchHtml = """
            <html><body>
              <a href="/pricelist/3252482073-logitech-mx-keys-mini-de-grafit?uds=abc">MX Keys Mini</a>
              <a href="/pricelist/999-other">Other</a>
            </body></html>
            """;

        var path = BilligerComparisonService.ExtractTopPricelistPath(searchHtml);

        Assert.Equal("/pricelist/3252482073-logitech-mx-keys-mini-de-grafit", path);
    }

    [Fact]
    public void ParseOffersFromPricelistHtml_DeduplicatesSellersSortsCheapestAndReturnsTop5WithSavings()
    {
        const string pricelistHtml = """
            <html><head>
              <script type="application/ld+json">
              {
                "@context": "https://schema.org",
                "@type": "Product",
                "name": "Logitech MX Keys Mini DE grafit",
                "offers": {
                  "@type": "AggregateOffer",
                  "lowPrice": 68.99,
                  "highPrice": 120.00,
                  "offerCount": 12,
                  "offers": [
                    { "price": 79.99, "priceCurrency": "EUR", "availability": "https://schema.org/InStock", "seller": { "name": "Shop F" } },
                    { "price": 68.99, "priceCurrency": "EUR", "availability": "https://schema.org/InStock", "seller": { "name": "Shop A" } },
                    { "price": 75.00, "priceCurrency": "EUR", "availability": "https://schema.org/InStock", "seller": { "name": "Shop A" } },
                    { "price": 70.75, "priceCurrency": "EUR", "availability": "https://schema.org/InStock", "seller": { "name": "voelkner" } },
                    { "price": 71.99, "priceCurrency": "EUR", "availability": "https://schema.org/InStock", "seller": { "name": "MediaMarkt" } },
                    { "price": 73.50, "priceCurrency": "EUR", "availability": "https://schema.org/InStock", "seller": { "name": "Cyberport" } },
                    { "price": 74.90, "priceCurrency": "EUR", "availability": "https://schema.org/InStock", "seller": { "name": "Galaxus" } },
                    { "price": 50.00, "priceCurrency": "EUR", "availability": "https://schema.org/OutOfStock", "seller": { "name": "OOS Shop" } }
                  ]
                }
              }
              </script>
            </head><body></body></html>
            """;

        var result = BilligerComparisonService.ParseOffersFromPricelistHtml(
            pricelistHtml,
            "https://www.billiger.de/pricelist/3252482073-logitech-mx-keys-mini",
            referencePriceCents: 7830);

        Assert.True(result.IsSuccess);
        Assert.Equal("Logitech MX Keys Mini DE grafit", result.MatchedProductName);
        Assert.Equal(12, result.TotalOffersFound);
        Assert.Equal(5, result.TopOffers.Count);

        Assert.Equal("Shop A", result.TopOffers[0].SellerName);
        Assert.Equal(6899, result.TopOffers[0].PriceCents);
        Assert.Equal(12, result.TopOffers[0].SavingsPercentVsTracked);
        Assert.Equal(931, result.TopOffers[0].SavingsCentsVsTracked);
        Assert.True(result.TopOffers[0].IsCheaperThanTracked);

        Assert.Equal("voelkner", result.TopOffers[1].SellerName);
        Assert.Equal("MediaMarkt", result.TopOffers[2].SellerName);
        Assert.Equal("Cyberport", result.TopOffers[3].SellerName);
        Assert.Equal("Galaxus", result.TopOffers[4].SellerName);
    }
}
