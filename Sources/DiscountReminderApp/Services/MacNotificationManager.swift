import DiscountReminderCore
import Foundation
import UserNotifications

public final class MacNotificationManager: DealNotifier, @unchecked Sendable {
    private let isBundledApp: Bool

    public init() {
        self.isBundledApp =
            Bundle.main.bundleURL.pathExtension == "app"
            && Bundle.main.bundleIdentifier != nil
    }

    public func requestAuthorizationIfPossible() {
        guard isBundledApp else { return }
        UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound, .badge]) { _, _ in }
    }

    public func notify(
        item: TrackedItem,
        kind: DealNotificationKind,
        oldPriceCents: Int,
        newPriceCents: Int,
        discountPercent: Int?
    ) {
        guard isBundledApp else { return }

        let content = UNMutableNotificationContent()
        let newStr = CurrencyFormatter.formatCents(newPriceCents, currency: item.currency)
        let oldStr = CurrencyFormatter.formatCents(oldPriceCents, currency: item.currency)

        switch kind {
        case .historicalLow:
            content.title = "New Historical Low"
            content.body = "\(item.title) dropped to \(newStr) (was \(oldStr))"
        case .targetHit:
            content.title = "Target Price Hit!"
            content.body = "\(item.title) reached \(newStr) (target \(oldStr))"
        case .backInStock:
            content.title = "Back in Stock"
            content.body = "\(item.title) is available again at \(newStr)"
        case .priceDrop:
            let pctText = discountPercent.map { " (-\($0)%)" } ?? ""
            content.title = "Price Drop\(pctText)"
            content.body = "\(item.title): \(oldStr) → \(newStr)"
        }
        content.sound = .default
        content.userInfo = ["itemId": item.id]

        let request = UNNotificationRequest(
            identifier: "discountreminder-\(item.id)-\(Int(Date().timeIntervalSince1970))",
            content: content,
            trigger: nil
        )
        UNUserNotificationCenter.current().add(request, withCompletionHandler: nil)
    }
}
