import AppKit
import DiscountReminderCore
import SwiftUI

private final class ItemDetailDraftState: ObservableObject {
    @Published var isEditingTitle = false
    @Published var titleDraft = ""
    @Published var targetDraft = ""
    @Published var notesDraft = ""
}

public struct ItemDetailView: View {
    @ObservedObject var viewModel: DashboardViewModel
    @Environment(\.accentPalette) private var accent

    @StateObject private var drafts = ItemDetailDraftState()

    public init(viewModel: DashboardViewModel) {
        self.viewModel = viewModel
    }

    public var body: some View {
        Group {
            if let item = viewModel.selectedItem {
                ScrollView {
                    VStack(spacing: 14) {
                        headerCard(item)

                        if viewModel.viewLayout.showPriceStatsStrip {
                            priceStatsStrip
                        }

                        if viewModel.viewLayout.showTargetAlertBar {
                            targetAlertBar(item)
                        }

                        if viewModel.viewLayout.showPriceGraph {
                            PriceHistoryChartView(viewModel: viewModel, item: item)
                        }

                        if viewModel.viewLayout.showDailyHistoryLog {
                            historyLogSection(item)
                        }

                        comparisonSourcesCard(item)

                        if viewModel.viewLayout.showItemNotes {
                            notesCard(item)
                        }
                    }
                    .padding(16)
                }
                .onAppear { syncDrafts(for: item) }
                .onChange(of: item.id) { _, _ in syncDrafts(for: item) }
                .onChange(of: item.targetPriceCents) { _, newValue in
                    drafts.targetDraft = newValue.map { String(format: "%.2f", Double($0) / 100.0) } ?? ""
                }
                .onChange(of: item.title) { _, newTitle in
                    if !drafts.isEditingTitle {
                        drafts.titleDraft = newTitle
                    }
                }
                .onChange(of: item.notes) { _, newNotes in
                    drafts.notesDraft = newNotes ?? ""
                }
            } else {
                emptyState
            }
        }
    }

    private func syncDrafts(for item: TrackedItem) {
        drafts.isEditingTitle = false
        drafts.titleDraft = item.title
        drafts.targetDraft = item.targetPriceCents.map { String(format: "%.2f", Double($0) / 100.0) } ?? ""
        drafts.notesDraft = item.notes ?? ""
    }

    // MARK: - Empty State

    private var emptyState: some View {
        VStack(spacing: 14) {
            WishPalLogoView(palette: viewModel.settings.accentPalette, size: 54)
                .shadow(color: accent.primary.opacity(0.28), radius: 14, x: 0, y: 6)

            VStack(spacing: 4) {
                Text("Welcome to WishPal")
                    .font(.system(size: 19, weight: .bold))
                Text("Track prices across stores locally on your Mac — no account needed.")
                    .font(.system(size: 12.5))
                    .foregroundStyle(Color.secondary)
                    .multilineTextAlignment(.center)
            }

            VStack(alignment: .leading, spacing: 11) {
                welcomeStep(
                    number: "1",
                    title: "Search or paste any product URL",
                    detail: "Add items from Amazon or any other webshop using the bar above."
                )
                welcomeStep(
                    number: "2",
                    title: "Click the graph to set a target price",
                    detail: "Compare other stores on the same chart and organize items into groups."
                )
                welcomeStep(
                    number: "3",
                    title: "Get notified on drops",
                    detail: "WishPal checks prices in the background and alerts you on sales, target hits, and historical lows."
                )
            }
            .frame(maxWidth: 410, alignment: .leading)
            .padding(.top, 4)

            HStack(spacing: 10) {
                Button {
                    viewModel.isAddBarVisible = true
                } label: {
                    Label("Search or Add Product", systemImage: "magnifyingglass")
                }
                .buttonStyle(ApplePrimaryPillButtonStyle())

                Button {
                    viewModel.openBrowserCapture()
                } label: {
                    Label("Open Browser Capture", systemImage: "safari")
                }
                .buttonStyle(AppleGlassButtonStyle())
            }
            .padding(.top, 6)
        }
        .frame(maxWidth: 480)
        .glassCard(cornerRadius: 14, padding: 28)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .padding(24)
    }

    private func welcomeStep(number: String, title: String, detail: String) -> some View {
        HStack(alignment: .top, spacing: 11) {
            Text(number)
                .font(.system(size: 11.5, weight: .semibold))
                .foregroundStyle(accent.primary)
                .frame(width: 22, height: 22)
                .background(Circle().fill(accent.soft).allowsHitTesting(false))
                .padding(.top, 1)

            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundStyle(Color.primary)
                Text(detail)
                    .font(.system(size: 11.5))
                    .foregroundStyle(Color.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
    }

    // MARK: - Product Header Card

    private func headerCard(_ item: TrackedItem) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(alignment: .top, spacing: 14) {
                AsyncImage(url: item.imageUrl.flatMap(URL.init(string:))) { phase in
                    switch phase {
                    case .success(let image):
                        image.resizable().scaledToFit()
                    default:
                        Image(systemName: item.category.sfSymbol)
                            .font(.system(size: 30))
                            .foregroundStyle(.secondary)
                    }
                }
                .frame(width: 96, height: 96)
                .background(Color.white.opacity(0.06))
                .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 12, style: .continuous)
                        .strokeBorder(Color.white.opacity(0.14), lineWidth: 0.75)
                        .allowsHitTesting(false)
                )

                VStack(alignment: .leading, spacing: 6) {
                    if drafts.isEditingTitle {
                        HStack(spacing: 6) {
                            TextField("Product title", text: $drafts.titleDraft)
                                .textFieldStyle(.roundedBorder)
                                .onSubmit {
                                    if viewModel.updateTitle(item, newTitle: drafts.titleDraft) {
                                        drafts.isEditingTitle = false
                                    }
                                }
                            Button("Save") {
                                if viewModel.updateTitle(item, newTitle: drafts.titleDraft) {
                                    drafts.isEditingTitle = false
                                }
                            }
                            .buttonStyle(ApplePrimaryPillButtonStyle())
                            Button("Cancel") {
                                drafts.titleDraft = item.title
                                drafts.isEditingTitle = false
                            }
                            .buttonStyle(AppleGlassButtonStyle())
                        }
                    } else {
                        Text(item.title)
                            .font(.system(size: 17, weight: .bold))
                            .lineLimit(2)
                            .contentShape(Rectangle())
                            .onTapGesture {
                                drafts.titleDraft = item.title
                                drafts.isEditingTitle = true
                            }
                            .help("Click to rename")
                    }

                    HStack(spacing: 8) {
                        Label(item.shopId, systemImage: "storefront")
                        if let checked = item.lastCheckedUtc {
                            Text("·")
                            Text("Checked \(checked, style: .relative) ago")
                        }
                        if let ean = item.ean, !ean.isEmpty {
                            Text("·")
                            Button {
                                viewModel.copyToClipboard(ean, label: "EAN copied")
                            } label: {
                                HStack(spacing: 3) {
                                    Text("EAN \(ean)")
                                        .fontDesign(.monospaced)
                                    Image(systemName: "doc.on.doc")
                                        .font(.system(size: 8.5))
                                }
                                .padding(.horizontal, 6)
                                .padding(.vertical, 2)
                                .background(Capsule().fill(Color.primary.opacity(0.08)))
                                .overlay(
                                    Capsule().strokeBorder(Color.white.opacity(0.12), lineWidth: 0.5)
                                        .allowsHitTesting(false)
                                )
                                .contentShape(Capsule())
                            }
                            .buttonStyle(.plain)
                            .help("Click to copy EAN")
                        }

                        Menu {
                            ForEach(ProductCategory.allCases) { cat in
                                Button {
                                    viewModel.updateCategory(item, category: cat)
                                } label: {
                                    if item.category == cat {
                                        Label(cat.displayName, systemImage: "checkmark")
                                    } else {
                                        Label(cat.displayName, systemImage: cat.sfSymbol)
                                    }
                                }
                            }
                        } label: {
                            HStack(spacing: 4) {
                                Image(systemName: item.category.sfSymbol)
                                    .font(.system(size: 9.5))
                                Text(item.category.displayName)
                                    .font(.system(size: 10.5, weight: .medium))
                                Image(systemName: "chevron.down")
                                    .font(.system(size: 7.5, weight: .bold))
                                    .foregroundStyle(Color.secondary)
                            }
                            .padding(.horizontal, 7)
                            .padding(.vertical, 2.5)
                            .background(Capsule().fill(Color.primary.opacity(0.08)))
                            .overlay(
                                Capsule().strokeBorder(Color.white.opacity(0.14), lineWidth: 0.6)
                                    .allowsHitTesting(false)
                            )
                            .foregroundStyle(Color.primary)
                            .contentShape(Capsule())
                        }
                        .menuStyle(.borderlessButton)
                        .menuIndicator(.hidden)
                        .fixedSize()
                        .help("Change product category")
                    }
                    .font(.system(size: 11))
                    .foregroundStyle(Color.secondary)

                    // Price line
                    HStack(alignment: .firstTextBaseline, spacing: 10) {
                        Text(item.formattedCurrentPrice)
                            .font(.system(size: 28, weight: .bold, design: .rounded))

                        if item.isDiscounted {
                            Text(item.formattedOriginalPrice)
                                .font(.system(size: 14, design: .rounded))
                                .strikethrough()
                                .foregroundStyle(.secondary)
                        }

                        if let pct = item.discountPercent, pct > 0 {
                            badge("-\(pct)%", color: LiquidGlass.appleGreen)
                        }

                        if item.isTargetHit {
                            badge("Target Hit", symbol: "target", color: LiquidGlass.appleGreen)
                        } else if viewModel.isSelectedItemTrueHistoricalLow {
                            badge("Historical Low", symbol: "star.fill", color: LiquidGlass.appleAmber)
                        }

                        if item.isOutOfStock {
                            badge("Out of Stock", color: LiquidGlass.appleRed)
                        }
                    }

                    if let err = item.lastError, !err.isEmpty {
                        Label(err, systemImage: "exclamationmark.triangle.fill")
                            .font(.system(size: 11))
                            .foregroundStyle(LiquidGlass.appleAmber)
                            .lineLimit(2)
                    }
                }
                Spacer(minLength: 0)
            }

            // Action Toolbar Row (always keeps Delete visible even on narrow widths)
            ViewThatFits(in: .horizontal) {
                actionToolbar(item, compact: false)
                actionToolbar(item, compact: true)
            }

            // Priority & Groups row
            if viewModel.viewLayout.showPriorityPicker || !viewModel.groups.isEmpty {
                Divider().overlay(Color.white.opacity(0.08))
                HStack(spacing: 12) {
                    if viewModel.viewLayout.showPriorityPicker {
                        HStack(spacing: 2) {
                            Text("Priority")
                                .font(.system(size: 11, weight: .medium))
                                .foregroundStyle(.secondary)
                                .padding(.trailing, 3)
                            ForEach(1...5, id: \.self) { level in
                                Button {
                                    viewModel.updatePriority(item, priority: level)
                                } label: {
                                    RoundedRectangle(cornerRadius: 2)
                                        .fill(level <= item.priority ? Color(hex: item.priorityColorHex) : Color.primary.opacity(0.16))
                                        .frame(width: 8, height: CGFloat(8 + level * 2))
                                        .frame(width: 14, height: 22, alignment: .bottom)
                                        .contentShape(Rectangle())
                                }
                                .buttonStyle(.plain)
                                .help("Priority \(level)/5")
                            }
                        }
                    }

                    if !viewModel.groups.isEmpty {
                        ScrollView(.horizontal, showsIndicators: false) {
                            HStack(spacing: 5) {
                                ForEach(viewModel.groups) { group in
                                    let isMember = viewModel.groupMemberships[item.id]?.contains(group.id) == true
                                    Button {
                                        viewModel.toggleGroupMembership(itemId: item.id, groupId: group.id)
                                    } label: {
                                        HStack(spacing: 4) {
                                            Circle()
                                                .fill(Color(hex: group.colorHex))
                                                .frame(width: 6, height: 6)
                                            Text(group.name)
                                                .font(.system(size: 10.5, weight: isMember ? .semibold : .regular))
                                        }
                                        .padding(.horizontal, 8)
                                        .padding(.vertical, 3)
                                        .background(
                                            Capsule().fill(isMember ? Color(hex: group.colorHex).opacity(0.28) : Color.primary.opacity(0.07))
                                        )
                                        .overlay(
                                            Capsule().strokeBorder(isMember ? Color(hex: group.colorHex) : Color.white.opacity(0.12), lineWidth: 0.75)
                                                .allowsHitTesting(false)
                                        )
                                        .contentShape(Capsule())
                                    }
                                    .buttonStyle(.plain)
                                }
                            }
                        }
                    }
                }
            }
        }
        .glassCard(cornerRadius: 16, padding: 15)
    }

    private func actionToolbar(_ item: TrackedItem, compact: Bool) -> some View {
        HStack(spacing: compact ? 6 : 8) {
            Button {
                viewModel.openInBrowser(item.url)
            } label: {
                if compact {
                    Image(systemName: "arrow.up.right.square")
                } else {
                    Label("Open", systemImage: "arrow.up.right.square")
                        .lineLimit(1)
                }
            }
            .buttonStyle(ApplePrimaryPillButtonStyle())
            .fixedSize()
            .help("Open store page in browser")

            Button {
                viewModel.copyToClipboard(item.url, label: "Product URL copied")
            } label: {
                if compact {
                    Image(systemName: "doc.on.doc")
                } else {
                    Label("Copy", systemImage: "doc.on.doc")
                        .lineLimit(1)
                }
            }
            .buttonStyle(AppleGlassButtonStyle())
            .fixedSize()
            .help("Copy product URL to clipboard")

            Button {
                viewModel.refreshSelected()
            } label: {
                if viewModel.isRefreshingSelected {
                    ProgressView().scaleEffect(0.55).frame(width: 14, height: 14)
                } else if compact {
                    Image(systemName: "arrow.clockwise")
                } else {
                    Label("Refresh", systemImage: "arrow.clockwise")
                        .lineLimit(1)
                }
            }
            .buttonStyle(AppleGlassButtonStyle())
            .fixedSize()
            .disabled(viewModel.isRefreshingSelected)
            .help("Refresh price")

            Button {
                viewModel.isCompareStoresOpen = true
            } label: {
                if compact {
                    Image(systemName: "magnifyingglass")
                } else {
                    Label("Compare", systemImage: "magnifyingglass")
                        .lineLimit(1)
                }
            }
            .buttonStyle(AppleGlassButtonStyle())
            .fixedSize()
            .help("Search other stores & comparison portals for cheaper prices")

            Button {
                viewModel.toggleFavorite(item)
            } label: {
                Image(systemName: item.isFavorite ? "star.fill" : "star")
                    .foregroundStyle(item.isFavorite ? LiquidGlass.appleAmber : Color.primary)
            }
            .buttonStyle(AppleGlassButtonStyle(isActive: item.isFavorite))
            .fixedSize()
            .help("Toggle favorite")

            Button {
                viewModel.toggleMute(item)
            } label: {
                Image(systemName: item.isMuted ? "bell.slash.fill" : "bell")
            }
            .buttonStyle(AppleGlassButtonStyle(isActive: item.isMuted))
            .fixedSize()
            .help(item.isMuted ? "Unmute alerts" : "Mute alerts")

            Spacer(minLength: 4)

            Button {
                viewModel.deleteItem(item)
            } label: {
                Image(systemName: "trash")
                    .foregroundStyle(LiquidGlass.appleRed)
            }
            .buttonStyle(AppleGlassButtonStyle())
            .fixedSize()
            .help("Delete item (⌘⌫)")
        }
    }

    private func badge(_ text: String, symbol: String? = nil, color: Color) -> some View {
        HStack(spacing: 3) {
            if let symbol {
                Image(systemName: symbol)
                    .font(.system(size: 9.5, weight: .bold))
            }
            Text(text)
                .font(.system(size: 11, weight: .semibold))
        }
        .foregroundStyle(color)
        .padding(.horizontal, 8)
        .padding(.vertical, 3)
        .background(Capsule().fill(color.opacity(0.18)))
    }

    // MARK: - Price Stats Strip

    private var priceStatsStrip: some View {
        let stats = viewModel.selectedItemStats
        return HStack(spacing: 10) {
            statTile("LOWEST", stats.formattedLow, color: LiquidGlass.appleGreen)
            statTile("AVERAGE", stats.formattedAvg, color: accent.primary)
            statTile("HIGHEST", stats.formattedHigh, color: LiquidGlass.appleAmber)
            VStack(alignment: .leading, spacing: 3) {
                Text("DEAL VERDICT")
                    .font(.system(size: 9.5, weight: .semibold))
                    .foregroundStyle(.secondary)
                Text(stats.verdictLabel)
                    .font(.system(size: 12.5, weight: .bold))
                    .foregroundStyle(Color(hex: stats.verdictColorHex))
                    .lineLimit(1)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .glassCard(cornerRadius: 12, padding: 10)
        }
    }

    private func statTile(_ label: String, _ value: String, color: Color) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(label)
                .font(.system(size: 9.5, weight: .semibold))
                .foregroundStyle(.secondary)
            Text(value)
                .font(.system(size: 14, weight: .bold, design: .rounded))
                .foregroundStyle(color)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .glassCard(cornerRadius: 12, padding: 10)
    }

    // MARK: - Target Price Alert Bar

    private func targetAlertBar(_ item: TrackedItem) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 8) {
                Image(systemName: "target")
                    .foregroundStyle(LiquidGlass.appleGreen)
                Text("Target Alert")
                    .font(.system(size: 12.5, weight: .semibold))
                    .lineLimit(1)

                TextField("e.g. 199.99", text: $drafts.targetDraft)
                    .textFieldStyle(.roundedBorder)
                    .frame(width: 108)
                    .onSubmit {
                        viewModel.updateTargetPrice(item, rawInput: drafts.targetDraft)
                    }

                Button("Set") {
                    viewModel.updateTargetPrice(item, rawInput: drafts.targetDraft)
                }
                .buttonStyle(ApplePrimaryPillButtonStyle())
                .fixedSize()

                if item.hasTargetPrice {
                    Button("Clear") {
                        if viewModel.updateTargetPrice(item, rawInput: "") {
                            drafts.targetDraft = ""
                        }
                    }
                    .buttonStyle(AppleGlassButtonStyle())
                    .fixedSize()
                }

                Spacer(minLength: 4)
            }

            if item.hasTargetPrice {
                Text(item.targetProgressText)
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundStyle(item.isTargetHit ? LiquidGlass.appleGreen : Color.secondary)
            }

            if viewModel.viewLayout.showTargetProgressBar && item.hasTargetPrice {
                ProgressView(value: item.targetProgressPercent, total: 100)
                    .tint(item.isTargetHit ? LiquidGlass.appleGreen : accent.primary)
            }
        }
        .glassCard(cornerRadius: 13, padding: 12)
    }

    // MARK: - Daily History Log

    private func historyLogSection(_ item: TrackedItem) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Button {
                    withAnimation { viewModel.isHistoryLogExpanded.toggle() }
                } label: {
                    HStack(spacing: 6) {
                        Image(systemName: viewModel.isHistoryLogExpanded ? "chevron.down" : "chevron.right")
                            .font(.system(size: 10, weight: .bold))
                        Text("Daily History Log (\(viewModel.selectedHistory.count))")
                            .font(.system(size: 12.5, weight: .semibold))
                    }
                    .padding(.vertical, 2)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)

                Spacer()

                Button {
                    viewModel.exportSelectedHistoryCSV()
                } label: {
                    Label("Export CSV", systemImage: "square.and.arrow.up")
                }
                .buttonStyle(AppleGlassButtonStyle())
                .disabled(viewModel.selectedHistory.isEmpty)
            }

            if viewModel.isHistoryLogExpanded {
                if viewModel.selectedHistory.isEmpty {
                    Text("No history recorded yet.")
                        .font(.system(size: 12))
                        .foregroundStyle(Color.secondary)
                } else {
                    let ascending = viewModel.selectedHistory
                    let rows: [(point: PricePoint, deltaCents: Int?)] = ascending.enumerated().map { idx, pt in
                        let delta: Int? = idx > 0 ? (pt.priceCents - ascending[idx - 1].priceCents) : nil
                        return (point: pt, deltaCents: delta)
                    }.reversed()

                    VStack(spacing: 4) {
                        HStack(spacing: 12) {
                            Text("DATE")
                                .frame(alignment: .leading)
                            Spacer()
                            Text("CHANGE")
                                .frame(width: 90, alignment: .trailing)
                            Text("PRICE")
                                .frame(width: 130, alignment: .trailing)
                        }
                        .font(.system(size: 9.5, weight: .semibold))
                        .foregroundStyle(Color.secondary)
                        .padding(.bottom, 2)

                        Divider().overlay(Color.white.opacity(0.08))

                        ForEach(rows, id: \.point.id) { row in
                            let pt = row.point
                            HStack(spacing: 12) {
                                Text(pt.recordedDate)
                                    .font(.system(size: 11.5, design: .monospaced))
                                    .foregroundStyle(Color.secondary)

                                Spacer()

                                historyChangeText(deltaCents: row.deltaCents, currency: item.currency)
                                    .frame(width: 90, alignment: .trailing)

                                HStack(spacing: 6) {
                                    if let orig = pt.originalPriceCents, orig > pt.priceCents {
                                        Text(CurrencyFormatter.formatCents(orig, currency: item.currency))
                                            .font(.system(size: 11))
                                            .strikethrough()
                                            .foregroundStyle(Color.secondary.opacity(0.75))
                                    }
                                    Text(CurrencyFormatter.formatCents(pt.priceCents, currency: item.currency))
                                        .font(.system(size: 12, weight: .semibold, design: .rounded))
                                }
                                .frame(width: 130, alignment: .trailing)
                            }
                            .padding(.vertical, 2)
                        }
                    }
                }
            }
        }
        .glassCard(cornerRadius: 13, padding: 12)
    }

    private func historyChangeText(deltaCents: Int?, currency: String) -> some View {
        let label: String
        let color: Color
        if let delta = deltaCents, delta != 0 {
            if delta < 0 {
                label = "-\(CurrencyFormatter.formatCents(abs(delta), currency: currency))"
                color = LiquidGlass.appleGreen
            } else {
                label = "+\(CurrencyFormatter.formatCents(delta, currency: currency))"
                color = LiquidGlass.appleRed
            }
        } else {
            label = "—"
            color = Color.secondary.opacity(0.7)
        }
        return Text(label)
            .font(.system(size: 11.5, weight: (deltaCents ?? 0) != 0 ? .semibold : .regular, design: .rounded))
            .foregroundStyle(color)
    }

    // MARK: - Comparison Sources

    private func comparisonSourcesCard(_ item: TrackedItem) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Label("Other Tracked Stores (\(viewModel.selectedSources.count))", systemImage: "chart.line.uptrend.xyaxis")
                    .font(.system(size: 12.5, weight: .semibold))
                Spacer()
                Button {
                    viewModel.isCompareStoresOpen = true
                } label: {
                    Label("Add / Compare", systemImage: "plus")
                }
                .buttonStyle(AppleGlassButtonStyle())
            }

            if viewModel.selectedSources.isEmpty {
                Text("Add competing stores to overlay their prices on the history graph.")
                    .font(.system(size: 11.5))
                    .foregroundStyle(.secondary)
            } else {
                ForEach(viewModel.selectedSources) { src in
                    HStack(spacing: 8) {
                        Circle()
                            .fill(Color(hex: src.colorHex))
                            .frame(width: 8, height: 8)
                        Text(src.sourceName)
                            .font(.system(size: 12, weight: .medium))
                        Spacer()
                        Text(src.formattedCurrentPrice)
                            .font(.system(size: 12, weight: .bold, design: .rounded))
                        Button {
                            viewModel.openInBrowser(src.url)
                        } label: {
                            Image(systemName: "arrow.up.right")
                                .font(.system(size: 10.5))
                                .padding(4)
                                .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .help("Open \(src.sourceName)")
                        Button {
                            viewModel.deleteComparisonSource(src)
                        } label: {
                            Image(systemName: "xmark")
                                .font(.system(size: 10.5))
                                .foregroundStyle(.secondary)
                                .padding(4)
                                .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .help("Remove \(src.sourceName)")
                    }
                    .padding(.vertical, 3)
                }
            }
        }
        .glassCard(cornerRadius: 13, padding: 12)
    }

    // MARK: - Notes Card

    private func notesCard(_ item: TrackedItem) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Label("Notes", systemImage: "note.text")
                    .font(.system(size: 12.5, weight: .semibold))
                Spacer()
                Button("Save Notes") {
                    viewModel.updateNotes(item, notes: drafts.notesDraft)
                }
                .buttonStyle(AppleGlassButtonStyle())
            }
            TextEditor(text: $drafts.notesDraft)
                .font(.system(size: 12.5))
                .scrollContentBackground(.hidden)
                .frame(minHeight: 68, maxHeight: 140)
                .padding(6)
                .background(
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .fill(Color.primary.opacity(0.06))
                )
        }
        .glassCard(cornerRadius: 13, padding: 12)
    }
}
