import DiscountReminderCore
import SwiftUI

public struct NotificationsPopoverView: View {
    @ObservedObject var viewModel: DashboardViewModel
    @Environment(\.accentPalette) private var accent

    public init(viewModel: DashboardViewModel) {
        self.viewModel = viewModel
    }

    public var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("Deal Notifications")
                    .font(.system(size: 13.5, weight: .semibold))
                Spacer()
                if viewModel.unreadCount > 0 {
                    Button("Mark all read") {
                        viewModel.markAllNotificationsRead()
                    }
                    .font(.system(size: 11, weight: .medium))
                    .buttonStyle(.plain)
                    .foregroundStyle(accent.primary)
                }
                if !viewModel.notifications.isEmpty {
                    Button("Clear") {
                        viewModel.clearNotifications()
                    }
                    .font(.system(size: 11))
                    .buttonStyle(.plain)
                    .foregroundStyle(.secondary)
                }
            }

            Divider().overlay(Color.white.opacity(0.10))

            if viewModel.notifications.isEmpty {
                VStack(spacing: 8) {
                    Image(systemName: "bell.slash")
                        .font(.system(size: 24))
                        .foregroundStyle(.tertiary)
                    Text("No deal alerts yet.")
                        .font(.system(size: 12))
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity)
                .padding(.vertical, 28)
            } else {
                ScrollView {
                    VStack(spacing: 6) {
                        ForEach(viewModel.notifications) { note in
                            Button {
                                viewModel.openNotification(note)
                            } label: {
                                HStack(alignment: .top, spacing: 9) {
                                    Image(systemName: note.kind.sfSymbol)
                                        .font(.system(size: 14))
                                        .foregroundStyle(color(for: note.kind))
                                        .padding(.top, 2)

                                    VStack(alignment: .leading, spacing: 3) {
                                        Text(note.itemTitle)
                                            .font(.system(size: 12, weight: note.isRead ? .medium : .bold))
                                            .lineLimit(1)
                                            .foregroundStyle(.primary)
                                        HStack(spacing: 5) {
                                            Text("\(note.formattedOldPrice) → \(note.formattedNewPrice)")
                                                .font(.system(size: 11, design: .rounded))
                                                .foregroundStyle(.secondary)
                                            if let pct = note.discountPercent, pct > 0 {
                                                Text("-\(pct)%")
                                                    .font(.system(size: 10, weight: .bold))
                                                    .foregroundStyle(LiquidGlass.appleGreen)
                                            }
                                        }
                                        Text(note.kind.displayTitle)
                                            .font(.system(size: 10, weight: .semibold))
                                            .foregroundStyle(color(for: note.kind))
                                    }

                                    Spacer()

                                    if !note.isRead {
                                        Circle()
                                            .fill(accent.primary)
                                            .frame(width: 7, height: 7)
                                            .padding(.top, 6)
                                    }
                                }
                                .padding(8)
                                .background(
                                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                                        .fill(note.isRead ? Color.primary.opacity(0.03) : accent.soft)
                                )
                                .contentShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
                            }
                            .buttonStyle(.plain)
                        }
                    }
                }
            }
        }
        .padding(14)
        .glassPopover(cornerRadius: 16)
    }

    private func color(for kind: DealNotificationKind) -> Color {
        switch kind {
        case .historicalLow: return LiquidGlass.appleAmber
        case .targetHit: return LiquidGlass.appleGreen
        case .backInStock: return accent.primary
        case .priceDrop: return LiquidGlass.appleGreen
        }
    }
}
