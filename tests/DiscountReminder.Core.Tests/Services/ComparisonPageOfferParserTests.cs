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

    [Fact]
    public void ParseOffers_CenejeHashedDivsWithOdPrefixAndShipping_ExtractsRealStoreOffers()
    {
        const string html = """
            <html><body>
              <section>
                <div class="css-1x2y3z">
                  <img alt="Mimovrste" src="/s/mimovrste.png" />
                  <span>77,65 €</span>
                  <span>Dostava 3,90 €</span>
                  <a href="/redirect/mimo">V trgovino</a>
                </div>
                <div class="css-1x2y3z">
                  <img alt="Big Bang" src="/s/bb.png" />
                  <span>od 79,99 €</span>
                  <a href="/redirect/bb">V trgovino</a>
                </div>
              </section>
            </body></html>
            """;

        var offers = ComparisonPageOfferParser.ParseOffers(html, "https://www.ceneje.si/Izdelek/99999");

        Assert.Equal(2, offers.Count);
        Assert.Contains(offers, o => o.Seller == "Mimovrste" && o.PriceCents == 7765);
        Assert.Contains(offers, o => o.Seller == "Big Bang" && o.PriceCents == 7999);
    }

    [Fact]
    public void ParseOffers_CenejeSearchResultCardWithOdPrice_ExtractsFromPrice()
    {
        const string html = """
            <html><body>
              <article class="card-abc">
                <a href="/Izdelek/55555/logitech-mx-keys-mini">
                  <h3>Tipkovnica brezžična Logitech MX Keys Mini</h3>
                  <span>od 77,65 €</span>
                  <span>v 13 trgovinah</span>
                </a>
              </article>
            </body></html>
            """;

        var offers = ComparisonPageOfferParser.ParseOffers(html, "https://www.ceneje.si/Iskanje/Izdelki?q=Logitech+MX+Keys+Mini");

        Assert.Single(offers);
        Assert.Equal(7765, offers[0].PriceCents);
        Assert.Contains("ceneje.si", offers[0].Seller, StringComparison.OrdinalIgnoreCase);
    }
}
