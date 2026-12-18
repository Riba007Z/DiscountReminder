@testable import DiscountReminderCore
import XCTest

private final class SpyNotifier: DealNotifier, @unchecked Sendable {
    var received: [(itemId: Int64, kind: DealNotificationKind, oldPrice: Int, newPrice: Int)] = []
    func notify(item: TrackedItem, kind: DealNotificationKind, oldPriceCents: Int, newPriceCents: Int, discountPercent: Int?) {
        received.append((item.id, kind, oldPriceCents, newPriceCents))
    }
}

final class PriceCheckAndStatsTests: XCTestCase {
    func testAlertEvaluationTargetHitHistoricalLowAndMute() throws {
        let repo = try DiscountRepository(databasePath: ":memory:")
        let notifier = SpyNotifier()
        let service = PriceCheckService(repo: repo, shops: ShopRegistry.makeDefault(), notifier: notifier)

        let id = try repo.insertItem(TrackedItem(
            shopId: "amazon.de",
            externalId: "ALERT1",
            url: "https://www.amazon.de/dp/ALERT1",
            title: "Headphones",
            currentPriceCents: 30000,
            lowestPriceCents: 28000,
            targetPriceCents: 25000
        ))
        let item = try XCTUnwrap(repo.getItemById(id))

        // Historical low (below 280, above target 250)
        let r1 = service.applyFetchedResult(
            to: item,
            fetched: .success(title: "Headphones", currentPriceCents: 26500, currency: "EUR")
        )
        XCTAssertEqual(r1.triggeredAlert, .historicalLow)

        // Target hit (at or below 250)
        let item2 = try XCTUnwrap(repo.getItemById(id))
        let r2 = service.applyFetchedResult(
            to: item2,
            fetched: .success(title: "Headphones", currentPriceCents: 24900, currency: "EUR")
        )
        XCTAssertEqual(r2.triggeredAlert, .targetHit)

        // Duplicate same price does not re-notify
        let item3 = try XCTUnwrap(repo.getItemById(id))
        let r3 = service.applyFetchedResult(
            to: item3,
            fetched: .success(title: "Headphones", currentPriceCents: 24900, currency: "EUR")
        )
        XCTAssertNil(r3.triggeredAlert)

        // Muted item suppresses notifications
        try repo.setItemMuted(id: id, isMuted: true)
        let item4 = try XCTUnwrap(repo.getItemById(id))
        let r4 = service.applyFetchedResult(
            to: item4,
            fetched: .success(title: "Headphones", currentPriceCents: 19900, currency: "EUR")
        )
        XCTAssertNil(r4.triggeredAlert)
        XCTAssertEqual(notifier.received.count, 2)
    }

    func testPriceStatsCalculatorVerdicts() {
        let history = [
            PricePoint(itemId: 1, recordedDate: "2026-12-01", priceCents: 30000),
            PricePoint(itemId: 1, recordedDate: "2026-12-02", priceCents: 28000),
            PricePoint(itemId: 1, recordedDate: "2026-12-03", priceCents: 20000)
        ]
        let great = PriceStatsCalculator.calculate(history: history, currentPriceCents: 20000)
        XCTAssertEqual(great.verdict, .greatDeal)
        XCTAssertEqual(great.lowCents, 20000)
        XCTAssertEqual(great.highCents, 30000)

        let above = PriceStatsCalculator.calculate(history: history, currentPriceCents: 30000)
        XCTAssertEqual(above.verdict, .aboveAverage)

        let fair = PriceStatsCalculator.calculate(history: history, currentPriceCents: 26000)
        XCTAssertEqual(fair.verdict, .fairPrice)
    }

    func testBackupExportImportAndCSV() throws {
        let srcRepo = try DiscountRepository(databasePath: ":memory:")
        let itemId = try srcRepo.insertItem(TrackedItem(
            shopId: "amazon.de",
            externalId: "BK1",
            url: "https://www.amazon.de/dp/BK1",
            title: "Keyboard, Wireless",
            currentPriceCents: 9900,
            lowestPriceCents: 8900,
            category: .tech,
            isFavorite: true,
            targetPriceCents: 8500,
            priority: 3,
            notes: "Great layout"
        ))
        let group = try srcRepo.createGroup(name: "Desk Setup")
        try srcRepo.setItemGroupMembership(itemId: itemId, groupId: group.id, isMember: true)
        try srcRepo.upsertDailyPrice(itemId: itemId, recordedDate: "2026-12-01", priceCents: 9900, originalPriceCents: nil, recordedUtc: Date())

        let json = try BackupService.exportJSON(repo: srcRepo)
        let dstRepo = try DiscountRepository(databasePath: ":memory:")
        let importRes = try BackupService.importJSON(json, into: dstRepo)
        XCTAssertEqual(importRes.importedItems, 1)
        XCTAssertEqual(importRes.importedGroups, 1)

        let restored = try dstRepo.getAllItems()
        XCTAssertEqual(restored.first?.title, "Keyboard, Wireless")
        XCTAssertEqual(restored.first?.priority, 3)

        let csv = try BackupService.exportWishlistCSV(repo: dstRepo)
        XCTAssertTrue(csv.contains("\"Keyboard, Wireless\""))
    }

    func testRegionalCatalogAndCurrencyConversion() {
        let siLinks = RegionalComparisonCatalog.getQuickSearchLinks(regionCode: "SI", query: "Sony XM5")
        XCTAssertTrue(siLinks.contains { $0.label == "Ceneje.si" })

        let deLinks = RegionalComparisonCatalog.getQuickSearchLinks(regionCode: "DE", query: "Sony XM5")
        XCTAssertTrue(deLinks.contains { $0.label == "Idealo.de" })

        CurrencyFormatter.updateLiveRates(eurToUsd: 1.10, eurToGbp: 0.85)
        XCTAssertEqual(CurrencyFormatter.convertCents(10000, from: "EUR", to: "USD"), 11000)
        XCTAssertEqual(CurrencyFormatter.convertCents(10000, from: "EUR", to: "EUR"), 10000)
    }

    func testGitHubUpdateParser() {
        let sample = """
        {
          "tag_name": "v0.9.0",
          "html_url": "https://github.com/Riba007Z/DiscountReminder/releases/tag/v0.9.0",
          "assets": [
            {
              "name": "DiscountReminder-macOS.dmg",
              "browser_download_url": "https://example.com/DiscountReminder-macOS.dmg"
            }
          ]
        }
        """.data(using: .utf8)!
        let parsed = GitHubUpdateService.parseLatestReleaseJSON(sample, currentVersion: "0.8.0")
        XCTAssertEqual(parsed?.isUpdateAvailable, true)
        XCTAssertEqual(parsed?.latestTag, "v0.9.0")
        XCTAssertEqual(parsed?.assetFileName, "DiscountReminder-macOS.dmg")
    }
}
