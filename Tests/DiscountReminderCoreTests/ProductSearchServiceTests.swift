@testable import DiscountReminderCore
import XCTest

final class ProductSearchServiceTests: XCTestCase {
    func testIsLikelyURLDistinguishesURLsFromProductNames() {
        XCTAssertTrue(ProductSearchService.isLikelyURL("https://www.amazon.de/dp/B07W6HLJJT"))
        XCTAssertTrue(ProductSearchService.isLikelyURL("amazon.de/-/en/Logitech/dp/B07W6HLJJT"))
        XCTAssertTrue(ProductSearchService.isLikelyURL("www.bigbang.si/izdelek-123/"))
        XCTAssertTrue(ProductSearchService.isLikelyURL("amzn.eu/d/abc123"))

        XCTAssertFalse(ProductSearchService.isLikelyURL("Logitech MX Keys Mini"))
        XCTAssertFalse(ProductSearchService.isLikelyURL("Sony WH-1000XM5 black"))
        XCTAssertFalse(ProductSearchService.isLikelyURL("Atomic Redster G9 177cm"))
        XCTAssertFalse(ProductSearchService.isLikelyURL("JBL Tune 520BT"))
        XCTAssertFalse(ProductSearchService.isLikelyURL(nil))
        XCTAssertFalse(ProductSearchService.isLikelyURL("   "))
    }

    func testBuildSearchQueryStripsNoiseAndKeepsKeyTokens() {
        let noisy = "Sony WH-1000XM5 Wireless Noise Cancelling Headphones, Black | Official Free Shipping"
        XCTAssertEqual(
            ProductSearchService.buildSearchQuery(from: noisy),
            "Sony WH-1000XM5 Wireless Noise Cancelling Headphones"
        )

        let withNoiseWords = "Original Logitech MX Keys Mini New Sale"
        XCTAssertEqual(
            ProductSearchService.buildSearchQuery(from: withNoiseWords),
            "Logitech MX Keys Mini"
        )
    }

    func testScoreTitleMatchRanksExactHigherThanPartialAndUnrelated() {
        let exact = ProductSearchService.scoreTitleMatch(
            query: "Logitech MX Keys Mini",
            candidateTitle: "Logitech MX Keys Mini Wireless Illuminated Keyboard"
        )
        let partial = ProductSearchService.scoreTitleMatch(
            query: "Logitech MX Keys Mini",
            candidateTitle: "Logitech Mouse Pad"
        )
        let unrelated = ProductSearchService.scoreTitleMatch(
            query: "Logitech MX Keys Mini",
            candidateTitle: "Apple USB-C Cable"
        )

        XCTAssertGreaterThan(exact, partial)
        XCTAssertGreaterThan(partial, unrelated)
        XCTAssertGreaterThanOrEqual(exact, 1.0)
    }

    func testScoreTitleMatchPenalizesAccessories() {
        let realSki = ProductSearchService.scoreTitleMatch(
            query: "Elan Playmaker 101",
            candidateTitle: "Elan Playmaker 101 Freeride Ski 2025"
        )
        let skiBag = ProductSearchService.scoreTitleMatch(
            query: "Elan Playmaker 101",
            candidateTitle: "Oxford-Skitasche für Elan Playmaker 101 2024-2026"
        )

        XCTAssertGreaterThan(realSki, skiBag + 0.5)
    }

    func testScoreTitleMatchFuzzyTypoTolerance() {
        let truthearScore = ProductSearchService.scoreTitleMatch(
            query: "tuether zero:2 blue",
            candidateTitle: "TRUTHEAR x Crinacle ZERO:BLUE2 In-Ear"
        )
        let elanScore = ProductSearchService.scoreTitleMatch(
            query: "elan plalymaker 101",
            candidateTitle: "PLAYMAKER 101 - Elan Sports"
        )

        XCTAssertGreaterThanOrEqual(truthearScore, 0.85)
        XCTAssertGreaterThanOrEqual(elanScore, 0.85)
    }

    func testParseAmazonSearchHtmlDeduplicatesAndRanksRealProductAboveBag() {
        let html = """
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
        """

        let results = ProductSearchService.parseAmazonSearchHtml(html, query: "Elan Playmaker 101")

        XCTAssertEqual(results.count, 2)
        XCTAssertEqual(results[0].title, "Elan Playmaker 101 Freeride Ski")
        XCTAssertEqual(results[0].priceCents, 49900)
        XCTAssertEqual(results[0].url, "https://www.amazon.de/dp/B000SKI001")
        XCTAssertEqual(results[0].imageUrl, "https://img/ski.jpg")
    }

    func testParseAmazonSearchHtmlExtractsProductsAndFiltersLowScoreAccessory() {
        let html = """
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
        """

        let results = ProductSearchService.parseAmazonSearchHtml(html, query: "Logitech MX Keys Mini")

        XCTAssertEqual(results.count, 1)
        XCTAssertEqual(results[0].title, "Logitech MX Keys Mini Wireless Keyboard")
        XCTAssertEqual(results[0].url, "https://www.amazon.de/dp/B07W6HLJJT")
        XCTAssertEqual(results[0].priceCents, 7830)
        XCTAssertEqual(results[0].imageUrl, "https://img/mxkeys.jpg")
    }

    func testParseShopifySuggestJson() {
        let json = """
        {
          "resources": {
            "results": {
              "products": [
                {
                  "title": "TRUTHEAR x Crinacle ZERO:BLUE2",
                  "url": "/products/truthear-zero-blue2",
                  "price": "64.99",
                  "image": "https://cdn.shopify.com/zero-blue2.jpg"
                }
              ]
            }
          }
        }
        """

        let results = ProductSearchService.parseShopifySuggestJson(
            json,
            host: "shenzhenaudio.com",
            storeName: "shenzhenaudio.com",
            currency: "USD",
            query: "truthear zero blue2"
        )

        XCTAssertEqual(results.count, 1)
        XCTAssertEqual(results[0].storeName, "shenzhenaudio.com")
        XCTAssertEqual(results[0].priceCents, 6499)
        XCTAssertEqual(results[0].currency, "USD")
        XCTAssertEqual(results[0].url, "https://shenzhenaudio.com/products/truthear-zero-blue2")
    }

    func testParseBilligerSearchHtml() {
        let html = """
        <html><body>
          <div class="product-card">
            <img src="https://img.billiger.de/xm5.jpg" />
            <a href="/pricelist/4123456-sony-wh-1000xm5?ref=search" title="Sony WH-1000XM5">Sony WH-1000XM5</a>
            <span>ab 279,00 €</span>
          </div>
        </body></html>
        """

        let results = ProductSearchService.parseBilligerSearchHtml(html, query: "Sony XM5")

        XCTAssertEqual(results.count, 1)
        XCTAssertEqual(results[0].storeName, "billiger.de")
        XCTAssertEqual(results[0].url, "https://www.billiger.de/pricelist/4123456-sony-wh-1000xm5")
        XCTAssertEqual(results[0].priceCents, 27900)
        XCTAssertEqual(results[0].imageUrl, "https://img.billiger.de/xm5.jpg")
    }

    func testParseDuckDuckGoHtmlUnwrapsOfficialStoreAndFiltersNonShops() {
        let ddgHtml = """
        <html><body>
          <div class="result">
            <a class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Felansports.com%2Fen-si%2Fproducts%2Fplaymaker-101&amp;rut=1">PLAYMAKER 101 - Elan Sports</a>
          </div>
          <div class="result">
            <a class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fwww.youtube.com%2Fwatch%3Fv%3D123">Elan Playmaker 101 Review</a>
          </div>
        </body></html>
        """

        let results = ProductSearchService.parseDuckDuckGoHtml(ddgHtml, originalQuery: "elan playmaker 101")

        XCTAssertEqual(results.count, 1)
        XCTAssertEqual(results[0].storeName, "elansports.com")
        XCTAssertEqual(results[0].url, "https://elansports.com/en-si/products/playmaker-101")
    }

    func testParseWillhabenSearchHtmlExtractsUsedListing() {
        let html = """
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
                          { "name": "SEO_URL", "values": ["kaufen-und-verkaufen/d/logitech-mx-keys-mini-1613361445/"] },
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
        """

        let results = ProductSearchService.parseWillhabenSearchHtml(html, query: "logitech mx keys mini")

        XCTAssertEqual(results.count, 1)
        XCTAssertEqual(results[0].title, "Logitech MX Keys Mini")
        XCTAssertEqual(results[0].priceCents, 5500)
        XCTAssertEqual(results[0].url, "https://www.willhaben.at/iad/kaufen-und-verkaufen/d/logitech-mx-keys-mini-1613361445/")
        XCTAssertEqual(results[0].storeName, "willhaben.at · Graz")
        XCTAssertEqual(results[0].imageUrl, "https://cache.willhaben.at/mmo/5/161/336/1445.jpg")
        XCTAssertTrue(results[0].isUsed)
    }

    func testParseKleinanzeigenSearchHtmlExtractsUsedListing() {
        let html = """
        <html><body>
          <article data-adid="3600418155" data-href="/s-anzeige/logitech-mx-keys-s/3600418155-225-3493">
            <script type="application/ld+json">
              {"@type":"ImageObject","title":"Logitech MX Keys S","contentUrl":"https://img.kleinanzeigen.de/test.jpg"}
            </script>
            <p>65 € VB</p>
          </article>
        </body></html>
        """

        let results = ProductSearchService.parseKleinanzeigenSearchHtml(html, query: "logitech mx keys")

        XCTAssertEqual(results.count, 1)
        XCTAssertEqual(results[0].title, "Logitech MX Keys S")
        XCTAssertEqual(results[0].priceCents, 6500)
        XCTAssertEqual(results[0].url, "https://www.kleinanzeigen.de/s-anzeige/logitech-mx-keys-s/3600418155-225-3493")
        XCTAssertEqual(results[0].storeName, "kleinanzeigen.de (used)")
        XCTAssertTrue(results[0].isUsed)
    }

    func testDeduplicateAndRankAndStoreBalancing() {
        let amazonClose = ProductSearchCandidate(
            title: "Razer Viper V3 Pro Wireless",
            url: "https://www.amazon.de/dp/B000000001",
            storeName: "amazon.de",
            priceCents: 8400,
            currency: "EUR",
            relevanceScore: 1.25
        )
        let billigerSlightlyCheaper = ProductSearchCandidate(
            title: "Razer Viper V3 Pro Schwarz",
            url: "https://www.billiger.de/pricelist/1",
            storeName: "billiger.de",
            priceCents: 8290,
            currency: "EUR",
            relevanceScore: 1.25
        )
        let billigerMuchCheaper = ProductSearchCandidate(
            title: "Razer Viper 8KHz",
            url: "https://www.billiger.de/pricelist/2",
            storeName: "billiger.de",
            priceCents: 4175,
            currency: "EUR",
            relevanceScore: 1.25
        )
        let cheapAccessory = ProductSearchCandidate(
            title: "Case für Razer Viper",
            url: "https://www.amazon.de/dp/B000000002",
            storeName: "amazon.de",
            priceCents: 1200,
            currency: "EUR",
            relevanceScore: 0.35
        )

        let ranked = ProductSearchService.deduplicateAndRank(
            [cheapAccessory, billigerSlightlyCheaper, amazonClose, billigerMuchCheaper]
        )

        XCTAssertEqual(ranked.count, 4)
        XCTAssertEqual(ranked[0].title, "Razer Viper 8KHz")
        XCTAssertEqual(ranked[1].storeName, "amazon.de")
        XCTAssertEqual(ranked[2].title, "Razer Viper V3 Pro Schwarz")
        XCTAssertEqual(ranked[3].title, "Case für Razer Viper")
    }

    func testDeduplicateAndRankBalancesMultipleStores() {
        let list: [ProductSearchCandidate] = [
            ProductSearchCandidate(title: "Item B1", url: "https://billiger.de/1", storeName: "billiger.de", priceCents: 5000, relevanceScore: 1.25),
            ProductSearchCandidate(title: "Item B2", url: "https://billiger.de/2", storeName: "billiger.de", priceCents: 5100, relevanceScore: 1.25),
            ProductSearchCandidate(title: "Item B3", url: "https://billiger.de/3", storeName: "billiger.de", priceCents: 5200, relevanceScore: 1.25),
            ProductSearchCandidate(title: "Item B4", url: "https://billiger.de/4", storeName: "billiger.de", priceCents: 5300, relevanceScore: 1.25),
            ProductSearchCandidate(title: "Item B5", url: "https://billiger.de/5", storeName: "billiger.de", priceCents: 5400, relevanceScore: 1.25),
            ProductSearchCandidate(title: "Item A1", url: "https://amazon.de/1", storeName: "amazon.de", priceCents: 6000, relevanceScore: 1.25),
            ProductSearchCandidate(title: "Item Alt1", url: "https://alternate.de/1", storeName: "alternate.de", priceCents: 6100, relevanceScore: 1.25)
        ]

        let ranked = ProductSearchService.deduplicateAndRank(list)

        XCTAssertEqual(ranked.count, 6)
        XCTAssertTrue(ranked.contains(where: { $0.storeName == "amazon.de" }))
        XCTAssertTrue(ranked.contains(where: { $0.storeName == "alternate.de" }))
        XCTAssertLessThanOrEqual(ranked.filter { $0.storeName == "billiger.de" }.count, 4)
    }

    func testSortOptions() {
        let items: [ProductSearchCandidate] = [
            ProductSearchCandidate(title: "Beta", url: "https://a/1", storeName: "a", priceCents: 3000, relevanceScore: 0.8),
            ProductSearchCandidate(title: "Alpha", url: "https://a/2", storeName: "a", priceCents: 1000, relevanceScore: 1.1),
            ProductSearchCandidate(title: "Gamma", url: "https://a/3", storeName: "a", priceCents: nil, relevanceScore: 0.9)
        ]

        XCTAssertEqual(ProductSearchService.sort(items, by: .priceLowToHigh).map(\.title), ["Alpha", "Beta", "Gamma"])
        XCTAssertEqual(ProductSearchService.sort(items, by: .priceHighToLow).map(\.title), ["Beta", "Alpha", "Gamma"])
        XCTAssertEqual(ProductSearchService.sort(items, by: .nameAsc).map(\.title), ["Alpha", "Beta", "Gamma"])
        XCTAssertEqual(ProductSearchService.sort(items, by: .nameDesc).map(\.title), ["Gamma", "Beta", "Alpha"])
    }

    func testBuildUsedMarketplaceLinksIncludesBolhaAndGlobalSites() {
        let links = ProductSearchService.buildUsedMarketplaceLinks(query: "elan playmaker 101")

        XCTAssertTrue(links.contains { $0.label == "Bolha.com" && $0.url.lowercased().contains("bolha.com") })
        XCTAssertTrue(links.contains { $0.label.lowercased().contains("ebay") && $0.url.contains("LH_ItemCondition=3000") })
        XCTAssertTrue(links.contains { $0.label == "Vinted" })
        XCTAssertTrue(links.contains { $0.label == "Willhaben.at" })
        XCTAssertTrue(links.contains { $0.label == "Kleinanzeigen.de" })
    }
}
