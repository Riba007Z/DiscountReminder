import DiscountReminderCore
import SwiftUI

private final class CompareStoresState: ObservableObject {
    @Published var sourceURL = ""
    @Published var sourceName = ""
    @Published var isAddingSource = false
}

public struct CompareStoresSheet: View {
    @ObservedObject var viewModel: DashboardViewModel
    let item: TrackedItem
    @Environment(\.dismiss) private var dismiss
    @Environment(\.accentPalette) private var accent
    @Environment(\.uiScale) private var uiScale

    @StateObject private var state = CompareStoresState()

    public init(viewModel: DashboardViewModel, item: TrackedItem) {
        self.viewModel = viewModel
        self.item = item
    }

    private var retailLinks: [QuickSearchLink] {
        RegionalComparisonCatalog.getQuickSearchLinks(
            regionCode: viewModel.settings.regionCode,
            query: item.title,
            category: item.category
        )
    }

    private var usedLinks: [QuickSearchLink] {
        let regional = RegionalComparisonCatalog.getUsedMarketplaceLinks(
            regionCode: viewModel.settings.regionCode,
            query: item.title
        )
        let global = ProductSearchService.buildUsedMarketplaceLinks(query: item.title)
        var seen = Set<String>()
        var combined: [QuickSearchLink] = []
        for link in regional + global {
            let key = link.label.lowercased()
            if seen.insert(key).inserted {
                combined.append(link)
            }
        }
        return combined
    }

    private var activeComparisonResult: ComparisonSearchResult? {
        guard viewModel.comparisonResultItemId == item.id else { return nil }
        return viewModel.comparisonResult
    }

    public var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                // Header
                HStack(alignment: .top, spacing: 10) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text("Find Cheaper & Compare Stores")
                            .scaledFont(size: 16, weight: .bold)
                        Text("\(item.title) · Currently \(item.formattedCurrentPrice)")
                            .scaledFont(size: 11.5)
                            .foregroundStyle(Color.secondary)
                            .lineLimit(1)
                    }
                    Spacer()

                    Button {
                        viewModel.findCheaperOffers(for: item, force: true)
                    } label: {
                        Image(systemName: "arrow.clockwise")
                    }
                    .buttonStyle(AppleGlassButtonStyle())
                    .disabled(viewModel.isFindingCheaperOffers)
                    .help("Re-scan stores for cheaper offers")

                    Button("Done") { dismiss() }
                        .buttonStyle(ApplePrimaryPillButtonStyle())
                }

                // Live Cheaper Offers Section
                liveOffersCard

                // Quick Regional Search Links
                quickSearchCard

                // Add Competing Store Source to Graph
                manualSourceCard
            }
            .padding(18)
        }
        .frame(width: min(720, max(520, 600 * uiScale)), height: min(720, max(520, 610 * uiScale)))
        .onAppear {
            viewModel.findCheaperOffers(for: item)
        }
        .sheet(isPresented: $viewModel.isComparisonCaptureOpen) {
            ComparisonCaptureSheet(
                initialURL: viewModel.comparisonCaptureInitialURL,
                referencePriceCents: item.currentPriceCents,
                referenceCurrency: item.currency,
                quickLinks: retailLinks,
                onImportOffers: { offers, pageURL in
                    viewModel.importCapturedComparisonOffers(offers, for: item, pageURL: pageURL)
                },
                onClose: {
                    viewModel.isComparisonCaptureOpen = false
                }
            )
            .preferredColorScheme(viewModel.preferredColorScheme)
            .environment(\.uiScale, uiScale)
            .environment(\.accentPalette, viewModel.activeAccent)
        }
    }

    // MARK: - Live Offers Card

    private var liveOffersCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Label("LIVE CHEAPER OFFERS", systemImage: "bolt.fill")
                    .scaledFont(size: 10, weight: .semibold)
                    .foregroundStyle(LiquidGlass.appleGreen)
                Spacer()
                Button {
                    let defaultURL = retailLinks.first?.url ?? "https://www.ceneje.si"
                    viewModel.openComparisonCapture(url: defaultURL)
                } label: {
                    Label("Capture Offers in Browser", systemImage: "safari")
                }
                .buttonStyle(AppleGlassButtonStyle())
                .help("Open JS-heavy comparison sites (ceneje.si, idealo.de, geizhals.eu) in built-in browser and capture all offers")
            }

            if viewModel.isFindingCheaperOffers {
                HStack(spacing: 10) {
                    ProgressView()
                        .scaleEffect(0.7)
                        .frame(width: 18, height: 18)
                    VStack(alignment: .leading, spacing: 2) {
                        Text("Scanning comparison sites & regional stores…")
                            .scaledFont(size: 12, weight: .medium)
                        Text("Checking Amazon EU, Billiger.de, Alternate, Anni.si & category stores")
                            .scaledFont(size: 10.5)
                            .foregroundStyle(Color.secondary)
                    }
                    Spacer()
                }
                .padding(.vertical, 10)
            } else if let result = activeComparisonResult, !result.topOffers.isEmpty {
                VStack(spacing: 6) {
                    ForEach(result.topOffers) { offer in
                        offerRow(offer)
                    }
                }
            } else {
                VStack(alignment: .leading, spacing: 6) {
                    HStack(spacing: 6) {
                        Image(systemName: "info.circle")
                            .foregroundStyle(Color.secondary)
                        Text(viewModel.comparisonErrorMessage ?? "No automated offers found for this item yet.")
                            .scaledFont(size: 11.5)
                            .foregroundStyle(Color.secondary)
                    }
                    Text("Some comparison portals (like ceneje.si or idealo.de) load offers via JavaScript. Click \"Capture Offers in Browser\" above to extract every offer directly.")
                        .scaledFont(size: 11)
                        .foregroundStyle(Color.secondary.opacity(0.85))
                }
                .padding(.vertical, 4)
            }
        }
        .glassCard(cornerRadius: 12, padding: 12)
    }

    private func offerRow(_ offer: ComparisonOffer) -> some View {
        let isCheaper = offer.isCheaperThanTracked
        let savingsCents = offer.savingsCentsVsTracked ?? 0
        let savingsPct = offer.savingsPercentVsTracked ?? 0

        return HStack(spacing: 10) {
            Text("#\(offer.rank)")
                .scaledFont(size: 11, weight: .bold, design: .rounded)
                .foregroundStyle(offer.rank == 1 ? LiquidGlass.appleGreen : Color.secondary)
                .frame(width: 24, alignment: .leading)

            VStack(alignment: .leading, spacing: 2) {
                Text(offer.sellerName)
                    .scaledFont(size: 12, weight: .semibold)
                    .lineLimit(1)
                if isCheaper && savingsCents > 0 {
                    Text("Save \(CurrencyFormatter.formatCents(savingsCents, currency: item.currency)) (-\(savingsPct)%)")
                        .scaledFont(size: 10, weight: .bold)
                        .foregroundStyle(LiquidGlass.appleGreen)
                } else if savingsCents < 0 {
                    Text("+\(CurrencyFormatter.formatCents(-savingsCents, currency: item.currency)) vs tracked")
                        .scaledFont(size: 10)
                        .foregroundStyle(Color.secondary)
                } else {
                    Text("Same price as tracked")
                        .scaledFont(size: 10)
                        .foregroundStyle(Color.secondary)
                }
            }

            Spacer()

            Text(offer.formattedPrice)
                .scaledFont(size: 13, weight: .bold, design: .rounded)
                .foregroundStyle(isCheaper ? LiquidGlass.appleGreen : Color.primary)

            Button {
                viewModel.openInBrowser(offer.offerPageUrl)
            } label: {
                Text("Open")
            }
            .buttonStyle(AppleGlassButtonStyle())

            Button {
                viewModel.trackComparisonOfferOnGraph(offer, for: item)
            } label: {
                Label("Track on Graph", systemImage: "chart.line.uptrend.xyaxis")
            }
            .buttonStyle(ApplePrimaryPillButtonStyle())
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 7)
        .background(
            RoundedRectangle(cornerRadius: 9, style: .continuous)
                .fill(isCheaper ? LiquidGlass.appleGreen.opacity(0.08) : Color.primary.opacity(0.06))
        )
        .overlay(
            RoundedRectangle(cornerRadius: 9, style: .continuous)
                .strokeBorder(isCheaper ? LiquidGlass.appleGreen.opacity(0.28) : Color.primary.opacity(0.08), lineWidth: 0.75)
        )
    }

    // MARK: - Quick Search Card

    private var quickSearchCard: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("QUICK SEARCH (\(RegionalComparisonCatalog.resolveEffectiveRegion(viewModel.settings.regionCode)))")
                .scaledFont(size: 10, weight: .semibold)
                .foregroundStyle(Color.secondary)

            LazyVGrid(columns: [GridItem(.adaptive(minimum: 155), spacing: 8)], spacing: 8) {
                ForEach(retailLinks) { link in
                    HStack(spacing: 4) {
                        Button {
                            viewModel.openInBrowser(link.url)
                        } label: {
                            HStack(spacing: 4) {
                                Text(link.label)
                                    .scaledFont(size: 11.5, weight: .medium)
                                    .lineLimit(1)
                                Spacer(minLength: 2)
                                Image(systemName: "arrow.up.right")
                                    .scaledFont(size: 9.5)
                                    .foregroundStyle(Color.secondary)
                            }
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)

                        Button {
                            viewModel.openComparisonCapture(url: link.url)
                        } label: {
                            Image(systemName: "safari")
                                .scaledFont(size: 11)
                                .foregroundStyle(accent.primary)
                                .padding(4)
                                .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .help("Open \(link.label) in built-in browser to capture all offers")
                    }
                    .padding(.horizontal, 9)
                    .padding(.vertical, 7)
                    .background(RoundedRectangle(cornerRadius: 9).fill(Color.primary.opacity(0.07)))
                }
            }

            Text("USED MARKETPLACES")
                .scaledFont(size: 10, weight: .semibold)
                .foregroundStyle(Color.secondary)
                .padding(.top, 4)

            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    ForEach(usedLinks) { link in
                        Button {
                            viewModel.openInBrowser(link.url)
                        } label: {
                            Label(link.label, systemImage: "arrow.up.right")
                        }
                        .buttonStyle(AppleGlassButtonStyle())
                    }
                }
            }
        }
        .glassCard(cornerRadius: 12, padding: 12)
    }

    // MARK: - Manual Source Card

    private var manualSourceCard: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("ADD COMPETING STORE TO PRICE GRAPH")
                .scaledFont(size: 10, weight: .semibold)
                .foregroundStyle(Color.secondary)

            TextField("Paste competing product URL…", text: $state.sourceURL)
                .textFieldStyle(.roundedBorder)
                .onSubmit {
                    addSource()
                }

            HStack(spacing: 8) {
                TextField("Optional label (e.g. Mimovrste)", text: $state.sourceName)
                    .textFieldStyle(.roundedBorder)
                    .onSubmit {
                        addSource()
                    }

                Button {
                    addSource()
                } label: {
                    if state.isAddingSource {
                        ProgressView().scaleEffect(0.6).frame(width: 48, height: 14)
                    } else {
                        Text("Add Source")
                    }
                }
                .buttonStyle(ApplePrimaryPillButtonStyle())
                .disabled(state.isAddingSource || state.sourceURL.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
        }
        .glassCard(cornerRadius: 12, padding: 12)
    }

    private func addSource() {
        let url = state.sourceURL.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !url.isEmpty, !state.isAddingSource else { return }
        state.isAddingSource = true
        let label = state.sourceName.trimmingCharacters(in: .whitespacesAndNewlines)
        Task {
            let added = await viewModel.addComparisonSource(url: url, customName: label.isEmpty ? nil : label)
            state.isAddingSource = false
            if added {
                state.sourceURL = ""
                state.sourceName = ""
            }
        }
    }
}
