@testable import DiscountReminderCore
import Foundation
import XCTest

private final class StubURLProtocol: URLProtocol, @unchecked Sendable {
    static var handler: ((URLRequest) throws -> (HTTPURLResponse, Data))?

    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }

    override func startLoading() {
        guard let handler = Self.handler else {
            client?.urlProtocol(self, didFailWithError: URLError(.badURL))
            return
        }
        do {
            let (response, data) = try handler(request)
            client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
            client?.urlProtocol(self, didLoad: data)
            client?.urlProtocolDidFinishLoading(self)
        } catch {
            client?.urlProtocol(self, didFailWithError: error)
        }
    }

    override func stopLoading() {}
}

final class ComparisonAndIntegrationsTests: XCTestCase {

    // MARK: - BilligerComparisonService

    func testBilligerBuildSearchQueryAndExtractPath() {
        XCTAssertEqual(
            BilligerComparisonService.buildSearchQuery("Sony WH-1000XM5 Wireless Noise Cancelling Headphones, Black | 30h Battery"),
            "Sony WH-1000XM5 Wireless Noise Cancelling Headphones"
        )
        XCTAssertEqual(
            BilligerComparisonService.buildSearchQuery("Apple AirPods Pro 2 USB-C – MagSafe", maxWords: 4),
            "Apple AirPods Pro 2"
        )
        XCTAssertEqual(BilligerComparisonService.buildSearchQuery("   "), "")

        let searchHtml = #"<div class="card"><a href="/pricelist/123456-sony-wh-1000xm5?ref=abc#top">Sony</a></div>"#
        XCTAssertEqual(
            BilligerComparisonService.extractTopPricelistPath(from: searchHtml),
            "/pricelist/123456-sony-wh-1000xm5"
        )
    }

    func testBilligerParseOffersFromPricelistHtml() {
        let html = """
        <html><head>
        <script type="application/ld+json">
        {
          "@type": "Product",
          "name": "Sony WH-1000XM5",
          "offers": {
            "offerCount": 4,
            "offers": [
              { "price": 299.00, "priceCurrency": "EUR", "seller": { "name": "StoreA" } },
              { "price": "279,00", "priceCurrency": "EUR", "seller": { "name": "StoreA" } },
              { "price": 265.00, "priceCurrency": "EUR", "availability": "https://schema.org/OutOfStock", "seller": { "name": "OutStore" } },
              { "price": 289.50, "priceCurrency": "EUR", "seller": { "name": "StoreB" } }
            ]
          }
        }
        </script>
        </head><body></body></html>
        """

        let result = BilligerComparisonService.parseOffersFromPricelistHtml(
            html,
            pricelistUrl: "https://www.billiger.de/pricelist/123",
            referencePriceCents: 31000
        )

        XCTAssertTrue(result.isSuccess)
        XCTAssertEqual(result.matchedProductName, "Sony WH-1000XM5")
        XCTAssertEqual(result.totalOffersFound, 4)
        XCTAssertEqual(result.topOffers.count, 2)
        XCTAssertEqual(result.topOffers[0].sellerName, "StoreA")
        XCTAssertEqual(result.topOffers[0].priceCents, 27900)
        XCTAssertEqual(result.topOffers[0].savingsCentsVsTracked, 3100)
        XCTAssertEqual(result.topOffers[0].savingsPercentVsTracked, 10)
        XCTAssertEqual(result.topOffers[1].sellerName, "StoreB")
        XCTAssertEqual(result.topOffers[1].priceCents, 28950)
    }

    // MARK: - ComparisonPageOfferParser

    func testExtractEmbeddedPriceCents() {
        XCTAssertEqual(ComparisonPageOfferParser.extractEmbeddedPriceCents("279,99 €"), 27999)
        XCTAssertEqual(ComparisonPageOfferParser.extractEmbeddedPriceCents("1.299,00 EUR"), 129900)
        XCTAssertEqual(ComparisonPageOfferParser.extractEmbeddedPriceCents("Cena 49,90 € z DDV"), 4990)
        XCTAssertNil(ComparisonPageOfferParser.extractEmbeddedPriceCents("Dostava 4,99 €"))
        XCTAssertNil(ComparisonPageOfferParser.extractEmbeddedPriceCents("Versand 5,90 €"))
        XCTAssertNil(ComparisonPageOfferParser.extractEmbeddedPriceCents("Shipping $9.99"))
        XCTAssertNil(ComparisonPageOfferParser.extractEmbeddedPriceCents(nil))
    }

    func testParseOffersJsonLdAndHtmlRows() {
        let jsonLdHtml = """
        <script type="application/ld+json">
        {
          "@graph": [
            {
              "@type": "Product",
              "offers": {
                "@type": "AggregateOffer",
                "offers": [
                  { "price": 199.99, "priceCurrency": "EUR", "seller": { "name": "BigBang" }, "url": "https://www.bigbang.si/p/1" },
                  { "price": 189.00, "priceCurrency": "EUR", "availability": "OutOfStock", "seller": { "name": "Gone" } }
                ]
              }
            }
          ]
        }
        </script>
        """
        let ldOffers = ComparisonPageOfferParser.parseOffers(html: jsonLdHtml, pageURL: "https://www.ceneje.si/Izdelek/1")
        XCTAssertEqual(ldOffers.count, 1)
        XCTAssertEqual(ldOffers[0].seller, "BigBang")
        XCTAssertEqual(ldOffers[0].priceCents, 19999)
        XCTAssertEqual(ldOffers[0].url, "https://www.bigbang.si/p/1")

        let rowHtml = """
        <div class="offer-item">
          <span class="merchant-name">Mimovrste</span>
          <span class="offer-price">249,90 €</span>
          <a href="/go/123">Buy</a>
        </div>
        """
        let rowOffers = ComparisonPageOfferParser.parseOffers(html: rowHtml, pageURL: "https://www.ceneje.si/Izdelek/2")
        XCTAssertEqual(rowOffers.count, 1)
        XCTAssertEqual(rowOffers[0].seller, "Mimovrste")
        XCTAssertEqual(rowOffers[0].priceCents, 24990)
        XCTAssertEqual(rowOffers[0].url, "https://www.ceneje.si/go/123")
    }

    // MARK: - MultiSourceComparisonService

    func testAggregateTopOffersSortsCrossCurrencyAndDeduplicates() {
        CurrencyFormatter.updateLiveRates(eurToUsd: 1.10, eurToGbp: 0.85)
        let raw: [MultiSourceComparisonService.RawOffer] = [
            (seller: "Amazon.de", priceCents: 30000, currency: "EUR", url: "https://www.amazon.de/dp/B000000001"),
            (seller: "amazon.de", priceCents: 28000, currency: "EUR", url: "https://www.amazon.de/dp/B000000001"),
            (seller: "Amazon.com", priceCents: 27500, currency: "USD", url: "https://www.amazon.com/dp/B000000001"),
            (seller: "StoreC", priceCents: 31000, currency: "EUR", url: "https://example.com/c")
        ]

        let top = MultiSourceComparisonService.aggregateTopOffers(raw, referenceEurCents: 30000, maxResults: 2)
        XCTAssertEqual(top.count, 2)
        XCTAssertEqual(top[0].sellerName, "Amazon.com")
        XCTAssertEqual(top[0].rank, 1)
        XCTAssertEqual(top[0].savingsCentsVsTracked, 5000)
        XCTAssertEqual(top[1].sellerName, "amazon.de")
        XCTAssertEqual(top[1].priceCents, 28000)
    }

    // MARK: - AffiliateLinkService

    func testAffiliateLinkServiceDecoratesAmazonAndDeepLinks() throws {
        let disabled = AffiliateLinkService()
        XCTAssertFalse(disabled.isEnabled)
        XCTAssertEqual(
            disabled.decorateOutboundURL("https://www.amazon.de/dp/B09XS7JWHH"),
            "https://www.amazon.de/dp/B09XS7JWHH"
        )

        let cfg = AffiliateConfig(
            enabled: true,
            amazonTagsByHost: ["Amazon.de": "mytag-21"],
            deepLinkRules: [
                AffiliateDeepLinkRule(
                    hostContains: "bigbang.si",
                    networkName: "Awin",
                    urlTemplate: "https://track.example.com/?ued={encodedUrl}"
                ),
                AffiliateDeepLinkRule(
                    hostContains: "mimovrste.com",
                    networkName: "CJ",
                    urlTemplate: "https://cj.example.com/dlg/{rawUrl}"
                )
            ]
        )
        let service = AffiliateLinkService(config: cfg)
        XCTAssertTrue(service.isEnabled)

        let decoratedAmazon = service.decorateOutboundURL("https://www.amazon.de/dp/B09XS7JWHH?tag=old-21&th=1")
        XCTAssertTrue(decoratedAmazon.contains("tag=mytag-21"))
        XCTAssertFalse(decoratedAmazon.contains("tag=old-21"))
        XCTAssertTrue(decoratedAmazon.contains("th=1"))

        let decoratedBigBang = service.decorateOutboundURL("https://www.bigbang.si/izdelek?id=42")
        XCTAssertEqual(
            decoratedBigBang,
            "https://track.example.com/?ued=https%3A%2F%2Fwww.bigbang.si%2Fizdelek%3Fid%3D42"
        )

        let decoratedMimovrste = service.decorateOutboundURL("https://www.mimovrste.com/item-1")
        XCTAssertEqual(
            decoratedMimovrste,
            "https://cj.example.com/dlg/https://www.mimovrste.com/item-1"
        )

        let tempURL = FileManager.default.temporaryDirectory.appendingPathComponent("affiliate-\(UUID().uuidString).json")
        defer { _ = try? FileManager.default.removeItem(at: tempURL) }
        try JSONEncoder().encode(cfg).write(to: tempURL)
        let loaded = AffiliateLinkService.loadFromFileOrDefault(path: tempURL.path)
        XCTAssertTrue(loaded.isEnabled)
    }

    // MARK: - ProductFeedService

    func testProductFeedParseXmlCsvAndMatch() async throws {
        let xml = """
        <SHOP>
          <SHOPITEM>
            <PRODUCTNAME>Sony WH-1000XM5 Black</PRODUCTNAME>
            <URL>https://shop.example/sony</URL>
            <PRICE_VAT>289,99 €</PRICE_VAT>
            <EAN>4548736132566</EAN>
            <STORE>ShopSI</STORE>
            <AVAILABILITY>in stock</AVAILABILITY>
          </SHOPITEM>
        </SHOP>
        """
        let xmlOffers = ProductFeedService.parseXmlFeed(xml)
        XCTAssertEqual(xmlOffers.count, 1)
        XCTAssertEqual(xmlOffers[0].storeName, "ShopSI")
        XCTAssertEqual(xmlOffers[0].priceCents, 28999)
        XCTAssertEqual(xmlOffers[0].ean, "4548736132566")
        XCTAssertTrue(xmlOffers[0].inStock)

        let csv = """
        title,price,url,ean,merchant_name,currency
        "Sony WH-1000XM5, Silver",275.50,https://csv.example/sony,4548736132566,CsvStore,EUR
        "Other Cable",12.99,https://csv.example/cable,1234567890123,CsvStore,EUR
        """
        let csvOffers = ProductFeedService.parseCsvFeed(csv)
        XCTAssertEqual(csvOffers.count, 2)
        XCTAssertEqual(csvOffers[0].title, "Sony WH-1000XM5, Silver")
        XCTAssertEqual(csvOffers[0].priceCents, 27550)

        let eanMatched = ProductFeedService.matchOffers(csvOffers, ean: "4548736132566", queryTitle: "Unrelated")
        XCTAssertEqual(eanMatched.count, 1)
        XCTAssertEqual(eanMatched[0].productUrl, "https://csv.example/sony")

        let titleMatched = ProductFeedService.matchOffers(csvOffers, ean: nil, queryTitle: "Sony WH-1000XM5")
        XCTAssertEqual(titleMatched.count, 1)

        let tempCsv = FileManager.default.temporaryDirectory.appendingPathComponent("feed-\(UUID().uuidString).csv")
        defer { _ = try? FileManager.default.removeItem(at: tempCsv) }
        try csv.write(to: tempCsv, atomically: true, encoding: .utf8)

        let feedService = ProductFeedService(config: FeedIntegrationConfig(localFeedFiles: [tempCsv.path]))
        let queried = await feedService.queryOffers(ean: "4548736132566", queryTitle: "Sony WH-1000XM5")
        XCTAssertEqual(queried.count, 1)
        XCTAssertEqual(queried[0].priceCents, 27550)
    }

    // MARK: - LiveCurrencyService

    func testLiveCurrencyServiceUpdatesRates() async {
        let config = URLSessionConfiguration.ephemeral
        config.protocolClasses = [StubURLProtocol.self]
        let session = URLSession(configuration: config)

        StubURLProtocol.handler = { req in
            let response = HTTPURLResponse(
                url: req.url!,
                statusCode: 200,
                httpVersion: nil,
                headerFields: ["Content-Type": "application/json"]
            )!
            let body = #"{"amount":1.0,"base":"EUR","rates":{"USD":1.12,"GBP":0.84}}"#.data(using: .utf8)!
            return (response, body)
        }
        defer { StubURLProtocol.handler = nil }

        let ok = await LiveCurrencyService.refreshRates(session: session)
        XCTAssertTrue(ok)
        XCTAssertEqual(CurrencyFormatter.convertCents(10000, from: "EUR", to: "USD"), 11200)
        XCTAssertEqual(CurrencyFormatter.convertCents(10000, from: "EUR", to: "GBP"), 8400)
    }

    // MARK: - AppLogger

    func testAppLoggerLogsDirectoryAndWrite() {
        let path = AppLogger.logsDirectoryURL.path
        XCTAssertTrue(path.hasSuffix("DiscountReminder/logs"))
        AppLogger.info("ComparisonAndIntegrationsTests smoke test")
    }
}
