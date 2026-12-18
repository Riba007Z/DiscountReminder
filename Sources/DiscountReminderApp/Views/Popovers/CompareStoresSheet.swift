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
        RegionalComparisonCatalog.getUsedMarketplaceLinks(
            regionCode: viewModel.settings.regionCode,
            query: item.title
        )
    }

    public var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    Text("Compare Stores")
                        .font(.system(size: 16, weight: .bold))
                    Text(item.title)
                        .font(.system(size: 11.5))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
                Spacer()
                Button("Done") { dismiss() }
                    .buttonStyle(ApplePrimaryPillButtonStyle())
            }

            // Quick Regional Search Links
            VStack(alignment: .leading, spacing: 8) {
                Text("QUICK SEARCH (\(RegionalComparisonCatalog.resolveEffectiveRegion(viewModel.settings.regionCode)))")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(.secondary)

                LazyVGrid(columns: [GridItem(.adaptive(minimum: 130), spacing: 8)], spacing: 8) {
                    ForEach(retailLinks) { link in
                        Button {
                            viewModel.openInBrowser(link.url)
                        } label: {
                            HStack {
                                Text(link.label)
                                    .font(.system(size: 11.5, weight: .medium))
                                    .lineLimit(1)
                                Spacer()
                                Image(systemName: "arrow.up.right")
                                    .font(.system(size: 10))
                            }
                            .padding(.horizontal, 10)
                            .padding(.vertical, 7)
                            .background(RoundedRectangle(cornerRadius: 9).fill(Color.primary.opacity(0.07)))
                        }
                        .buttonStyle(.plain)
                    }
                }

                Text("USED MARKETPLACES")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(.secondary)
                    .padding(.top, 4)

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
            .glassCard(cornerRadius: 12, padding: 12)

            // Add Competing Store Source to Graph
            VStack(alignment: .leading, spacing: 8) {
                Text("ADD COMPETING STORE TO PRICE GRAPH")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(.secondary)

                TextField("Paste competing product URL…", text: $state.sourceURL)
                    .textFieldStyle(.roundedBorder)

                HStack(spacing: 8) {
                    TextField("Optional label (e.g. Mimovrste)", text: $state.sourceName)
                        .textFieldStyle(.roundedBorder)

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
        .padding(18)
        .frame(width: 520)
    }

    private func addSource() {
        let url = state.sourceURL.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !url.isEmpty else { return }
        state.isAddingSource = true
        let label = state.sourceName.trimmingCharacters(in: .whitespacesAndNewlines)
        Task {
            await viewModel.addComparisonSource(url: url, customName: label.isEmpty ? nil : label)
            state.isAddingSource = false
            state.sourceURL = ""
            state.sourceName = ""
        }
    }
}
