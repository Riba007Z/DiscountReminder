using DiscountReminder.Core.Services;
using Xunit;

namespace DiscountReminder.Core.Tests.Services;

public sealed class ProductSearchServiceTests
{
    [Theory]
    [InlineData("https://www.amazon.de/dp/B07W6HLJJT", true)]
    [InlineData("amazon.de/-/en/Logitech/dp/B07W6HLJJT", true)]
    [InlineData("www.bigbang.si/izdelek-123/", true)]
    [InlineData("amzn.eu/d/abc123", true)]
    [InlineData("Logitech MX Keys Mini", false)]
    [InlineData("Sony WH-1000XM5 black", false)]
    [InlineData("Atomic Redster G9 177cm", false)]
    [InlineData("JBL Tune 520BT", false)]
    public void IsLikelyUrl_DistinguishesUrlsFromProductNames(string input, bool expectedIsUrl)
    {
        Assert.Equal(expectedIsUrl, ProductSearchService.IsLikelyUrl(input));
    }

    [Fact]
    public void ScoreTitleMatch_RanksExactAllWordMatchHigherThanPartialMatch()
    {
        var exact = ProductSearchService.ScoreTitleMatch("Logitech MX Keys Mini", "Logitech MX Keys Mini Wireless Illuminated Keyboard");
        var partial = ProductSearchService.ScoreTitleMatch("Logitech MX Keys Mini", "Logitech Mouse Pad");
        var unrelated = ProductSearchService.ScoreTitleMatch("Logitech MX Keys Mini", "Apple USB-C Cable");

        Assert.True(exact > partial);
        Assert.True(partial > unrelated);
        Assert.True(exact >= 1.0);
    }

    [Fact]
    public void ScoreTitleMatch_PenalizesAccessoriesLikeBagsAndCasesWhenUserSearchedBaseItem()
    {
        var realSki = ProductSearchService.ScoreTitleMatch("Elan Playmaker 101", "Elan Playmaker 101 Freeride Ski 2025");
        var skiBag = ProductSearchService.ScoreTitleMatch("Elan Playmaker 101", "Oxford-Skitasche für Elan Playmaker 101 2024-2026");

        Assert.True(realSki > skiBag + 0.5);
    }

    [Fact]
    public void ParseAmazonSearchHtml_DeduplicatesIdenticalTitlesAndRanksRealProductAboveBag()
    {
        const string html = """
            <html><body>
              <div data-component-type="s-search-result" data-asin="B000BAG001">
                <h2><a href="/dp/B000BAG001"><span>Oxford-Skitasche für Elan Playmaker 101</span></a></h2>
                <img class="s-image" src="https://img/bag.jpg" />
                <span class="a-price"><span class="a-offscreen">41,00 €</span></span>
              </div>
              <div data-component-type="s-search-result" data-asin="B000BAG002">
                <h2><a href="/dp/B000BAG002"><span>Oxford-Skitasche für Elan Playmaker 101</span></a></h2>
                <img class="s-image" src="https://img/bag2.jpg" />
                <span class="a-price"><span class="a-offscreen">41,00 €</span></span>
              </div>
              <div data-component-type="s-search-result" data-asin="B000SKI001">
                <h2><a href="/dp/B000SKI001"><span>Elan Playmaker 101 Freeride Ski</span></a></h2>
                <img class="s-image" src="https://img/ski.jpg" />
                <span class="a-price"><span class="a-offscreen">499,00 €</span></span>
              </div>
            </body></html>
            """;

        var results = ProductSearchService.ParseAmazonSearchHtml(html, "Elan Playmaker 101");

        Assert.Equal(2, results.Count);
        Assert.Equal("Elan Playmaker 101 Freeride Ski", results[0].Title);
    }

    [Fact]
    public void ParseAmazonSearchHtml_ExtractsProductsAndRanksByQueryAccuracy()
    {
        const string html = """
            <html><body>
              <div data-component-type="s-search-result" data-asin="B000ACCESS">
                <h2><a href="/dp/B000ACCESS"><span>Keyboard Carrying Case for Logitech</span></a></h2>
                <img class="s-image" src="https://img/case.jpg" />
                <span class="a-price"><span class="a-offscreen">19,99 €</span></span>
              </div>
              <div data-component-type="s-search-result" data-asin="B07W6HLJJT">
                <h2><a href="/Logitech-MX-Keys-Mini/dp/B07W6HLJJT/ref=sr_1_2"><span>Logitech MX Keys Mini Wireless Keyboard</span></a></h2>
                <img class="s-image" src="https://img/mxkeys.jpg" />
                <span class="a-price"><span class="a-offscreen">78,30 €</span></span>
              </div>
            </body></html>
            """;

        var results = ProductSearchService.ParseAmazonSearchHtml(html, "Logitech MX Keys Mini");

        Assert.Single(results);
        Assert.Equal("Logitech MX Keys Mini Wireless Keyboard", results[0].Title);
        Assert.Equal("https://www.amazon.de/dp/B07W6HLJJT", results[0].Url);
        Assert.Equal(7830, results[0].PriceCents);
        Assert.Equal("https://img/mxkeys.jpg", results[0].ImageUrl);
    }

    [Fact]
    public void DeduplicateAndRank_EqualRelevancy_RanksCheaperStoreFirstEvenWithLongerTitle()
    {
        var amazon = new DiscountReminder.Core.Models.ProductSearchCandidate(
            "Razer Viper V3 Pro Wireless Esports Gaming Mouse Lightweight 54g Black",
            "https://www.amazon.de/dp/B0CSYG1234",
            "amazon.de",
            "https://img/razer.jpg",
            7999,
            "EUR",
            ProductSearchService.ScoreTitleMatch("razer viper", "Razer Viper V3 Pro Wireless Esports Gaming Mouse Lightweight 54g Black"));

        var billiger = new DiscountReminder.Core.Models.ProductSearchCandidate(
            "Razer Viper V3 Pro Schwarz",
            "https://www.billiger.de/pricelist/123-razer-viper-v3-pro",
            "billiger.de",
            null,
            8290,
            "EUR",
            ProductSearchService.ScoreTitleMatch("razer viper", "Razer Viper V3 Pro Schwarz"));

        var ranked = ProductSearchService.DeduplicateAndRank([billiger, amazon]);

        Assert.Equal(2, ranked.Count);
        Assert.Equal("amazon.de", ranked[0].SourceName);
        Assert.Equal(7999, ranked[0].PriceCents);
    }

    [Fact]
    public void DeduplicateAndRank_SortsByPriceFirstWithSlightAmazonBoostWhileKeepingAccessoriesBelow()
    {
        var amazonClose = new DiscountReminder.Core.Models.ProductSearchCandidate(
            "Razer Viper V3 Pro Wireless", "https://www.amazon.de/dp/B000000001", "amazon.de", null, 8400, "EUR", 1.25);
        var billigerSlightlyCheaper = new DiscountReminder.Core.Models.ProductSearchCandidate(
            "Razer Viper V3 Pro Schwarz", "https://www.billiger.de/pricelist/1", "billiger.de", null, 8290, "EUR", 1.25);
        var billigerMuchCheaper = new DiscountReminder.Core.Models.ProductSearchCandidate(
            "Razer Viper 8KHz", "https://www.billiger.de/pricelist/2", "billiger.de", null, 4175, "EUR", 1.25);
        var cheapAccessory = new DiscountReminder.Core.Models.ProductSearchCandidate(
            "Case für Razer Viper", "https://www.amazon.de/dp/B000000002", "amazon.de", null, 1200, "EUR", 0.35);

        var ranked = ProductSearchService.DeduplicateAndRank([cheapAccessory, billigerSlightlyCheaper, amazonClose, billigerMuchCheaper]);

        Assert.Equal(4, ranked.Count);
        Assert.Equal("Razer Viper 8KHz", ranked[0].Title);           // Much cheaper real product wins #1
        Assert.Equal("amazon.de", ranked[1].SourceName);             // Amazon wins close price tie (~1.3% diff)
        Assert.Equal("Razer Viper V3 Pro Schwarz", ranked[2].Title);
        Assert.Equal("Case für Razer Viper", ranked[3].Title);       // Cheap accessory stays at bottom
    }

    [Fact]
    public void DeduplicateAndRank_BalancesMultipleStoresSoOneStoreCannotHogAll6Slots()
    {
        var list = new List<DiscountReminder.Core.Models.ProductSearchCandidate>
        {
            new("Item B1", "https://billiger.de/1", "billiger.de", null, 5000, "EUR", 1.25),
            new("Item B2", "https://billiger.de/2", "billiger.de", null, 5100, "EUR", 1.25),
            new("Item B3", "https://billiger.de/3", "billiger.de", null, 5200, "EUR", 1.25),
            new("Item B4", "https://billiger.de/4", "billiger.de", null, 5300, "EUR", 1.25),
            new("Item B5", "https://billiger.de/5", "billiger.de", null, 5400, "EUR", 1.25),
            new("Item A1", "https://amazon.de/1", "amazon.de", null, 6000, "EUR", 1.25),
            new("Item Alt1", "https://alternate.de/1", "alternate.de", null, 6100, "EUR", 1.25)
        };

        var ranked = ProductSearchService.DeduplicateAndRank(list);

        Assert.Equal(6, ranked.Count);
        Assert.Contains(ranked, r => r.SourceName == "amazon.de");
        Assert.Contains(ranked, r => r.SourceName == "alternate.de");
        Assert.True(ranked.Count(r => r.SourceName == "billiger.de") <= 4);
    }

    [Fact]
    public void ScoreTitleMatch_FuzzyTypoTolerance_MatchesTruthearAndPlaymakerTypos()
    {
        var truthearScore = ProductSearchService.ScoreTitleMatch("tuether zero:2 blue", "TRUTHEAR x Crinacle ZERO:BLUE2 In-Ear");
        var elanScore = ProductSearchService.ScoreTitleMatch("elan plalymaker 101", "PLAYMAKER 101 - Elan Sports");

        Assert.True(truthearScore >= 0.85);
        Assert.True(elanScore >= 0.85);
    }

    [Fact]
    public void ParseDuckDuckGoHtml_UnwrapsOfficialBrandStoreAndFiltersNonShops()
    {
        const string ddgHtml = """
            <html><body>
              <div class="result">
                <a class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Felansports.com%2Fen-si%2Fproducts%2Fplaymaker-101&amp;rut=1">PLAYMAKER 101 - Elan Sports</a>
              </div>
              <div class="result">
                <a class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fwww.youtube.com%2Fwatch%3Fv%3D123">Elan Playmaker 101 Review</a>
              </div>
            </body></html>
            """;

        var results = ProductSearchService.ParseDuckDuckGoHtml(ddgHtml, "elan playmaker 101");

        Assert.Single(results);
        Assert.Equal("elansports.com", results[0].SourceName);
        Assert.Equal("https://elansports.com/en-si/products/playmaker-101", results[0].Url);
    }

    [Fact]
    public void DeduplicateAndRank_RespectsCustomMaxResultsCount()
    {
        var list = Enumerable.Range(1, 12)
            .Select(i => new DiscountReminder.Core.Models.ProductSearchCandidate(
                $"Product {i}", $"https://amazon.com/dp/B0000000{i:D2}", "amazon.com", null, 1000 + i * 100, "USD", 1.25))
            .ToList();

        Assert.Equal(5, ProductSearchService.DeduplicateAndRank(list, maxResults: 5).Count);
        Assert.Equal(10, ProductSearchService.DeduplicateAndRank(list, maxResults: 10).Count);
    }

    [Fact]
    public void ParseWillhabenSearchHtml_ExtractsUsedListingWithPriceAndImage()
    {
        const string html = """
            <html><body>
            <script id="__NEXT_DATA__" type="application/json">
            {
              "props": {
                "pageProps": {
                  "searchResult": {
                    "advertSummaryList": {
                      "advertSummary": [
                        {
                          "id": "1613361445",
                          "description": "Logitech MX Keys Mini",
                          "attributes": {
                            "attribute": [
                              { "name": "PRICE/AMOUNT", "values": ["55.0"] },
                              { "name": "SEO_URL", "values": "kaufen-und-verkaufen/d/logitech-mx-keys-mini-1613361445/" },
                              { "name": "LOCATION", "values": ["Graz"] }
                            ]
                          },
                          "advertImageList": {
                            "advertImage": [
                              { "mainImageUrl": "https://cache.willhaben.at/mmo/5/161/336/1445.jpg" }
                            ]
                          }
                        }
                      ]
                    }
                  }
                }
              }
            }
            </script>
            </body></html>
            """;

        // Note: SEO_URL in real Willhaben JSON is an array ["..."], so also test array form:
        var validHtml = html.Replace("\"values\": \"kaufen-und-verkaufen/d/logitech-mx-keys-mini-1613361445/\"", "\"values\": [\"kaufen-und-verkaufen/d/logitech-mx-keys-mini-1613361445/\"]");

        var results = ProductSearchService.ParseWillhabenSearchHtml(validHtml, "logitech mx keys mini");

        Assert.Single(results);
        Assert.Equal("Logitech MX Keys Mini", results[0].Title);
        Assert.Equal(5500, results[0].PriceCents);
        Assert.Equal("https://www.willhaben.at/iad/kaufen-und-verkaufen/d/logitech-mx-keys-mini-1613361445/", results[0].Url);
        Assert.Equal("willhaben.at · Graz", results[0].SourceName);
        Assert.Equal("https://cache.willhaben.at/mmo/5/161/336/1445.jpg", results[0].ImageUrl);
    }

    [Fact]
    public void ParseKleinanzeigenSearchHtml_ExtractsUsedListingWithPrice()
    {
        const string html = """
            <html><body>
              <article data-adid="3600418155" data-href="/s-anzeige/logitech-mx-keys-s/3600418155-225-3493">
                <script type="application/ld+json">
                  {"@type":"ImageObject","title":"Logitech MX Keys S","contentUrl":"https://img.kleinanzeigen.de/test.jpg"}
                </script>
                <p>65 € VB</p>
              </article>
            </body></html>
            """;

        var results = ProductSearchService.ParseKleinanzeigenSearchHtml(html, "logitech mx keys");

        Assert.Single(results);
        Assert.Equal("Logitech MX Keys S", results[0].Title);
        Assert.Equal(6500, results[0].PriceCents);
        Assert.Equal("https://www.kleinanzeigen.de/s-anzeige/logitech-mx-keys-s/3600418155-225-3493", results[0].Url);
        Assert.Equal("kleinanzeigen.de (used)", results[0].SourceName);
    }

    [Fact]
    public void ParseKleinanzeigenSearchHtml_DoesNotConfusePostedDateWithPrice()
    {
        const string html = """
            <html><body>
              <article data-adid="3600419999" data-href="/s-anzeige/lenovo-legion-5/3600419999-278-1234">
                <h2>Lenovo Legion 5 i7 / 32GB / 1 TB SSD / RTX 5070 / 15 Zoll OLED</h2>
                <div class="aditem-main--top--right">11.12.2026</div>
                <p class="aditem-main--middle--price-shipping--price">1.800 € VB</p>
              </article>
            </body></html>
            """;

        var results = ProductSearchService.ParseKleinanzeigenSearchHtml(html, "lenovo legion 5");

        Assert.Single(results);
        Assert.Equal(180000, results[0].PriceCents);
        Assert.Null(ComparisonPageOfferParser.ExtractEmbeddedPriceCents("Posted 11.12.2026"));
        Assert.Null(ComparisonPageOfferParser.ExtractEmbeddedPriceCents("1.800 € VB"));
    }

    [Fact]
    public void BuildUsedMarketplaceLinks_IncludesBolhaAndGlobalUsedSites()
    {
        var links = ProductSearchService.BuildUsedMarketplaceLinks("elan playmaker 101");

        Assert.Contains(links, l => l.Label == "Bolha.com" && l.Url.Contains("bolha.com", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(links, l => l.Label.Contains("eBay", StringComparison.OrdinalIgnoreCase) && l.Url.Contains("LH_ItemCondition=3000"));
        Assert.Contains(links, l => l.Label == "Vinted");
    }
}
