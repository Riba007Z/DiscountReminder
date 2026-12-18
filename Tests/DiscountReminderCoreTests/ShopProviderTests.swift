@testable import DiscountReminderCore
import XCTest

final class ShopProviderTests: XCTestCase {
    func testAmazonAsinExtractionAndCanonicalURL() {
        let provider = AmazonShopProvider()
        let url = URL(string: "https://www.amazon.de/Sony-WH-1000XM5/dp/B09XS7JWHH/ref=sr_1_3?keywords=sony")!
        XCTAssertTrue(provider.canHandle(url: url))
        XCTAssertEqual(provider.getStoreId(for: url), "amazon.de")
        XCTAssertEqual(provider.extractExternalId(from: url), "B09XS7JWHH")
        XCTAssertEqual(
            provider.buildCanonicalURL(resolvedURL: url, externalId: "b09xs7jwhh"),
            "https://www.amazon.de/dp/B09XS7JWHH"
        )

        let ukURL = URL(string: "https://www.amazon.co.uk/gp/product/B0BSHF7WHW")!
        XCTAssertEqual(provider.getStoreId(for: ukURL), "amazon.co.uk")
        XCTAssertEqual(provider.extractExternalId(from: ukURL), "B0BSHF7WHW")
    }

    func testAmazonParseHTMLSuccessAndDiscount() {
        let provider = AmazonShopProvider()
        let html = """
        <html>
          <head><title>Sony Headphones</title></head>
          <body>
            <span id="productTitle">  Sony WH-1000XM5 Wireless Headphones  </span>
            <img id="landingImage" data-old-hires="https://images.example.com/sony.jpg" />
            <div class="priceToPay"><span class="a-offscreen">279,00 €</span></div>
            <div class="basisPrice"><span class="a-offscreen">349,00 €</span></div>
            <script>var data = {"gtin13":"4548736132580"};</script>
          </body>
        </html>
        """
        let result = provider.parseHTML(html, pageURL: URL(string: "https://www.amazon.de/dp/B09XS7JWHH")!)
        XCTAssertTrue(result.isSuccess)
        XCTAssertEqual(result.title, "Sony WH-1000XM5 Wireless Headphones")
        XCTAssertEqual(result.currentPriceCents, 27900)
        XCTAssertEqual(result.originalPriceCents, 34900)
        XCTAssertEqual(result.discountPercent, 20)
        XCTAssertEqual(result.currency, "EUR")
        XCTAssertEqual(result.ean, "4548736132580")
        XCTAssertTrue(result.isInStock)
    }

    func testAmazonAntiBotDetection() {
        let provider = AmazonShopProvider()
        let html = "<html><head><title>Robot Check</title></head><body><form action='/errors/validateCaptcha'></form></body></html>"
        let result = provider.parseHTML(html, pageURL: URL(string: "https://www.amazon.de/dp/B09XS7JWHH")!)
        XCTAssertFalse(result.isSuccess)
        XCTAssertEqual(result.errorKind, .rateLimitedOrBlocked)
    }

    func testUniversalJsonLdParsing() {
        let provider = UniversalShopProvider()
        let html = """
        <html>
          <head>
            <script type="application/ld+json">
            {
              "@context": "https://schema.org",
              "@graph": [
                {
                  "@type": "Product",
                  "name": "Keychron Q1 Pro",
                  "image": ["https://cdn.example.com/q1.png"],
                  "gtin13": "4895248832145",
                  "offers": {
                    "@type": "Offer",
                    "price": "199.99",
                    "priceCurrency": "USD",
                    "availability": "https://schema.org/InStock"
                  }
                }
              ]
            }
            </script>
          </head>
          <body></body>
        </html>
        """
        let result = provider.parseHTML(html, pageURL: URL(string: "https://www.keychron.com/products/keychron-q1-pro")!)
        XCTAssertTrue(result.isSuccess)
        XCTAssertEqual(result.title, "Keychron Q1 Pro")
        XCTAssertEqual(result.currentPriceCents, 19999)
        XCTAssertEqual(result.currency, "USD")
        XCTAssertEqual(result.imageUrl, "https://cdn.example.com/q1.png")
        XCTAssertEqual(result.ean, "4895248832145")
        XCTAssertTrue(result.isInStock)
    }

    func testUniversalOpenGraphFallback() {
        let provider = UniversalShopProvider()
        let html = """
        <html>
          <head>
            <meta property="og:title" content="Patagonia Jacket" />
            <meta property="og:image" content="//cdn.shop.example/jacket.jpg" />
            <meta property="product:price:amount" content="149.50" />
            <meta property="product:price:currency" content="EUR" />
          </head>
          <body></body>
        </html>
        """
        let result = provider.parseHTML(html, pageURL: URL(string: "https://shop.example/jacket")!)
        XCTAssertTrue(result.isSuccess)
        XCTAssertEqual(result.title, "Patagonia Jacket")
        XCTAssertEqual(result.currentPriceCents, 14950)
        XCTAssertEqual(result.currency, "EUR")
        XCTAssertEqual(result.imageUrl, "https://cdn.shop.example/jacket.jpg")
    }
}
