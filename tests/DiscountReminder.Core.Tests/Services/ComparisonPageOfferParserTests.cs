using DiscountReminder.Core.Services;
using Xunit;

namespace DiscountReminder.Core.Tests.Services;

public sealed class ComparisonPageOfferParserTests
{
    [Fact]
    public void ParseOffers_JsonLdAggregateOffer_ExtractsAllInStockSellers()
    {
        const string html = """
            <html><head>
              <script type="application/ld+json">
              {
                "@context": "https://schema.org",
                "@type": "Product",
                "name": "JBL Tune 520BT",
                "offers": {
                  "@type": "AggregateOffer",
                  "offers": [
                    { "price": 41.99, "priceCurrency": "EUR", "seller": { "name": "Mimovrste" } },
                    { "price": 44.99, "priceCurrency": "EUR", "seller": { "name": "BigBang" } },
                    { "price": 46.50, "priceCurrency": "EUR", "seller": { "name": "enaA" } }
                  ]
                }
              }
              </script>
            </head><body></body></html>
            """;

        var offers = ComparisonPageOfferParser.ParseOffers(html, "https://www.ceneje.si/Izdelek/12345/jbl-tune-520bt");

        Assert.Equal(3, offers.Count);
        Assert.Contains(offers, o => o.Seller == "Mimovrste" && o.PriceCents == 4199);
        Assert.Contains(offers, o => o.Seller == "BigBang" && o.PriceCents == 4499);
        Assert.Contains(offers, o => o.Seller == "enaA" && o.PriceCents == 4650);
    }

    [Fact]
    public void ParseOffers_CenejeHtmlOfferRowsWithShopLogosAndPrices_ExtractsShopOffers()
    {
        const string html = """
            <html><body>
              <div class="offer-list">
                <div class="offer-item">
                  <img class="shop-logo" alt="Big Bang" src="/logos/bigbang.png" />
                  <span class="offer-price">44,99 €</span>
                  <a href="https://www.ceneje.si/redirect/1">V trgovino</a>
                </div>
                <div class="offer-item">
                  <img class="shop-logo" alt="Mimovrste" src="/logos/mimovrste.png" />
                  <span class="offer-price">41,50 €</span>
                  <a href="https://www.ceneje.si/redirect/2">V trgovino</a>
                </div>
                <div class="offer-item">
                  <span class="merchant-name">Shoppster</span>
                  <span class="price">43,90 €</span>
                  <a href="https://www.ceneje.si/redirect/3">V trgovino</a>
                </div>
              </div>
            </body></html>
            """;

        var offers = ComparisonPageOfferParser.ParseOffers(html, "https://www.ceneje.si/Izdelek/12345");

        Assert.Equal(3, offers.Count);
        Assert.Contains(offers, o => o.Seller == "Big Bang" && o.PriceCents == 4499);
        Assert.Contains(offers, o => o.Seller == "Mimovrste" && o.PriceCents == 4150);
        Assert.Contains(offers, o => o.Seller == "Shoppster" && o.PriceCents == 4390);
    }
}
