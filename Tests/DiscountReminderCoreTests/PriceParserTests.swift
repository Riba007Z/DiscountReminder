@testable import DiscountReminderCore
import XCTest

final class PriceParserTests: XCTestCase {
    func testGermanEuroPrices() {
        XCTAssertEqual(PriceParser.tryParseToCents("1.299,99 €"), 129999)
        XCTAssertEqual(PriceParser.tryParseToCents("279,00\u{00A0}EUR"), 27900)
        XCTAssertEqual(PriceParser.tryParseToCents("89,5 €"), 8950)
        XCTAssertEqual(PriceParser.tryParseToCents("€19,99"), 1999)
    }

    func testUSAndUKPrices() {
        XCTAssertEqual(PriceParser.tryParseToCents("$1,299.99"), 129999)
        XCTAssertEqual(PriceParser.tryParseToCents("£89.50"), 8950)
        XCTAssertEqual(PriceParser.tryParseToCents("279.99"), 27999)
        XCTAssertEqual(PriceParser.tryParseToCents("199"), 19900)
    }

    func testInvalidAndNegativeInputs() {
        XCTAssertNil(PriceParser.tryParseToCents(nil))
        XCTAssertNil(PriceParser.tryParseToCents(""))
        XCTAssertNil(PriceParser.tryParseToCents("-19,99 €"))
        XCTAssertNil(PriceParser.tryParseToCents("0,00 €"))
        XCTAssertNil(PriceParser.tryParseToCents("0"))
        XCTAssertNil(PriceParser.tryParseToCents("0.00"))
        XCTAssertNil(PriceParser.tryParseToCents("Free"))
    }

    func testTargetAlertEdgeCases() {
        XCTAssertEqual(PriceParser.tryParseToCents("199,99"), 19999)
        XCTAssertEqual(PriceParser.tryParseToCents("199.99"), 19999)
        XCTAssertEqual(PriceParser.tryParseToCents("199,99 €"), 19999)
        XCTAssertEqual(PriceParser.tryParseToCents("€199,99"), 19999)
        XCTAssertEqual(PriceParser.tryParseToCents("1.299,99"), 129999)
        XCTAssertEqual(PriceParser.tryParseToCents("1,299.99"), 129999)
        XCTAssertEqual(PriceParser.tryParseToCents("199 CHF"), 19900)
        XCTAssertEqual(PriceParser.tryParseToCents("450 zł"), 45000)
        XCTAssertEqual(PriceParser.tryParseToCents("  249,5  "), 24950)
    }

    func testCurrencyDetection() {
        XCTAssertEqual(PriceParser.detectCurrency(in: "279,00 €"), "EUR")
        XCTAssertEqual(PriceParser.detectCurrency(in: "$199.99"), "USD")
        XCTAssertEqual(PriceParser.detectCurrency(in: "£49.00"), "GBP")
        XCTAssertEqual(PriceParser.detectCurrency(in: "CA$129.00"), "CAD")
        XCTAssertEqual(PriceParser.detectCurrency(in: "450 zł"), "PLN")
    }

    func testHtmlEntityDecoder() {
        XCTAssertEqual(HtmlEntityDecoder.decode("Sony &amp; Bose &#8211; Pro &quot;X&quot;"), "Sony & Bose – Pro \"X\"")
        XCTAssertEqual(HtmlEntityDecoder.stripTags("<span><b>279,00&nbsp;&euro;</b></span>"), "279,00 €")
    }
}
