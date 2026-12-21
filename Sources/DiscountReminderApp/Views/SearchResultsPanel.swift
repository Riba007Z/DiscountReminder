import DiscountReminderCore
import SwiftUI

public struct SearchResultsPanel: View {
    @ObservedObject var viewModel: DashboardViewModel
    @Environment(\.accentPalette) private var accent

    public init(viewModel: DashboardViewModel) {
        self.viewModel = viewModel
    }

    public var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            headerBar

            if viewModel.isSearchResultsExpanded {
                retailSection
            }

            Toggle(
                "Verified stores only (hide unverified domains in search; direct URL paste still works)",
                isOn: Binding(
                    get: { viewModel.settings.searchVerifiedStoresOnly },
                    set: { val in
                        viewModel.updateSettings { $0.searchVerifiedStoresOnly = val }
                        let currentQuery = viewModel.lastProductSearchQuery
                        if !currentQuery.isEmpty {
                            viewModel.performProductSearch(query: currentQuery)
                        }
                    }
                )
            )
            .toggleStyle(.checkbox)
            .controlSize(.small)
            .font(.system(size: 11))
            .foregroundStyle(Color.secondary)

            Divider()
                .overlay(Color.white.opacity(0.08))

            usedSection
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
        .background(Color.primary.opacity(0.045))
        .overlay(
            Rectangle()
                .frame(height: 1)
                .foregroundStyle(Color.white.opacity(0.10))
                .allowsHitTesting(false),
            alignment: .bottom
        )
    }

    // MARK: - Header Bar

    private var headerBar: some View {
        HStack(spacing: 10) {
            Button {
                withAnimation(.easeInOut(duration: 0.18)) {
                    viewModel.isSearchResultsExpanded.toggle()
                }
            } label: {
                HStack(spacing: 6) {
                    Image(systemName: viewModel.isSearchResultsExpanded ? "chevron.down" : "chevron.right")
                        .font(.system(size: 10, weight: .bold))
                        .foregroundStyle(Color.secondary)
                    Image(systemName: "magnifyingglass")
                        .font(.system(size: 11.5, weight: .semibold))
                        .foregroundStyle(accent.primary)
                    if viewModel.lastProductSearchQuery.isEmpty {
                        Text("Search Results")
                            .font(.system(size: 12.5, weight: .semibold))
                    } else {
                        Text("Results for \"\(viewModel.lastProductSearchQuery)\"")
                            .font(.system(size: 12.5, weight: .semibold))
                            .lineLimit(1)
                    }
                    if !viewModel.isSearchingProducts {
                        Text("\(viewModel.searchCandidates.count)")
                            .font(.system(size: 10.5, weight: .bold))
                            .foregroundStyle(Color.secondary)
                            .padding(.horizontal, 6)
                            .padding(.vertical, 1.5)
                            .background(Capsule().fill(Color.primary.opacity(0.09)))
                    }
                }
            .contentShape(Rectangle())
            }
            .buttonStyle(.plain)

            Spacer()

            if !viewModel.searchCandidates.isEmpty {
                Menu {
                    ForEach(SearchSortOption.allCases) { option in
                        Button {
                            viewModel.searchSortOption = option
                        } label: {
                            HStack {
                                Text(option.displayName)
                                if viewModel.searchSortOption == option {
                                    Image(systemName: "checkmark")
                                }
                            }
                        }
                    }
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "arrow.up.arrow.down")
                            .font(.system(size: 10))
                        Text(viewModel.searchSortOption.displayName)
                            .font(.system(size: 11, weight: .medium))
                    }
                    .padding(.horizontal, 8)
                    .padding(.vertical, 4)
                    .background(Capsule().fill(Color.primary.opacity(0.08)))
                }
                .menuStyle(.borderlessButton)
                .fixedSize()
                .help("Sort search results")
            }

            Button {
                withAnimation(.easeInOut(duration: 0.18)) {
                    viewModel.clearProductSearch()
                }
            } label: {
                Label("Clear Search", systemImage: "xmark.circle")
                    .font(.system(size: 11, weight: .medium))
            }
            .buttonStyle(AppleGlassButtonStyle())
        }
    }

    // MARK: - Retail Results Section

    @ViewBuilder
    private var retailSection: some View {
        if viewModel.isSearchingProducts {
            HStack(spacing: 8) {
                ProgressView()
                    .scaleEffect(0.65)
                    .frame(width: 16, height: 16)
                Text("Searching stores for \"\(viewModel.lastProductSearchQuery)\"…")
                    .font(.system(size: 12))
                    .foregroundStyle(Color.secondary)
                Spacer()
            }
            .padding(.vertical, 8)
        } else if viewModel.sortedSearchCandidates.isEmpty {
            HStack(spacing: 8) {
                Image(systemName: "tray")
                    .foregroundStyle(Color.secondary)
                Text("No retail results found. Try a shorter query, pick another category, or use Browser Capture.")
                    .font(.system(size: 11.5))
                    .foregroundStyle(Color.secondary)
                Spacer()
                Button {
                    viewModel.openBrowserCapture(url: "https://www.amazon.de/s?k=\(encodedQuery(viewModel.lastProductSearchQuery))")
                } label: {
                    Label("Search in Browser", systemImage: "safari")
                }
                .buttonStyle(AppleGlassButtonStyle())
            }
            .padding(.vertical, 6)
        } else {
            ScrollView {
                LazyVStack(spacing: 6) {
                    ForEach(viewModel.sortedSearchCandidates) { candidate in
                        candidateRow(candidate, isUsedBadge: false)
                    }
                }
                .padding(.vertical, 2)
            }
            .frame(maxHeight: 240)
        }
    }

    // MARK: - Used Marketplaces Section

    private var usedSection: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 8) {
                Button {
                    withAnimation(.easeInOut(duration: 0.18)) {
                        viewModel.toggleUsedResultsSection()
                    }
                } label: {
                    HStack(spacing: 6) {
                        Image(systemName: viewModel.isUsedResultsExpanded ? "chevron.down" : "chevron.right")
                            .font(.system(size: 10, weight: .bold))
                            .foregroundStyle(Color.secondary)
                        Image(systemName: "arrow.triangle.2.circlepath")
                            .font(.system(size: 11, weight: .semibold))
                            .foregroundStyle(LiquidGlass.appleAmber)
                        Text("Used Marketplaces")
                            .font(.system(size: 12, weight: .semibold))
                        if !viewModel.usedSearchCandidates.isEmpty {
                            Text("\(viewModel.usedSearchCandidates.count)")
                                .font(.system(size: 10, weight: .bold))
                                .foregroundStyle(LiquidGlass.appleAmber)
                                .padding(.horizontal, 6)
                                .padding(.vertical, 1)
                                .background(Capsule().fill(LiquidGlass.appleAmber.opacity(0.18)))
                        }
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)

                Spacer()

                if viewModel.isSearchingUsed {
                    ProgressView()
                        .scaleEffect(0.55)
                        .frame(width: 14, height: 14)
                }
            }

            if !viewModel.usedMarketplaceLinks.isEmpty {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 6) {
                        ForEach(viewModel.usedMarketplaceLinks) { link in
                            Button {
                                viewModel.openInBrowser(link.url)
                            } label: {
                                HStack(spacing: 4) {
                                    Text(link.label)
                                        .font(.system(size: 11, weight: .medium))
                                    Image(systemName: "arrow.up.right")
                                        .font(.system(size: 9))
                                }
                            }
                            .buttonStyle(AppleGlassButtonStyle())
                        }
                    }
                }
            }

            if viewModel.isUsedResultsExpanded {
                if viewModel.isSearchingUsed {
                    HStack(spacing: 8) {
                        ProgressView()
                            .scaleEffect(0.6)
                            .frame(width: 14, height: 14)
                        Text("Checking used listings (Willhaben, Kleinanzeigen, eBay)…")
                            .font(.system(size: 11.5))
                            .foregroundStyle(Color.secondary)
                    }
                    .padding(.vertical, 4)
                } else if viewModel.usedSearchCandidates.isEmpty {
                    Text("No live used listings matched. Use the marketplace quick links above to browse directly.")
                        .font(.system(size: 11))
                        .foregroundStyle(Color.secondary)
                        .padding(.vertical, 2)
                } else {
                    ScrollView {
                        LazyVStack(spacing: 6) {
                            ForEach(viewModel.usedSearchCandidates) { candidate in
                                candidateRow(candidate, isUsedBadge: true)
                            }
                        }
                        .padding(.vertical, 2)
                    }
                    .frame(maxHeight: 165)
                }
            }
        }
    }

    // MARK: - Candidate Row

    private func candidateRow(_ candidate: ProductSearchCandidate, isUsedBadge: Bool) -> some View {
        let isTrackingThis = viewModel.trackingCandidateURLs.contains(candidate.url)
        let isUsed = isUsedBadge || candidate.isUsed

        return HStack(spacing: 10) {
            AsyncImage(url: candidate.imageUrl.flatMap(URL.init(string:))) { phase in
                switch phase {
                case .success(let image):
                    image
                        .resizable()
                        .scaledToFit()
                default:
                    Image(systemName: isUsed ? "arrow.triangle.2.circlepath" : "bag.fill")
                        .font(.system(size: 15))
                        .foregroundStyle(Color.secondary)
                }
            }
            .frame(width: 40, height: 40)
            .background(Color.white.opacity(0.06))
            .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .strokeBorder(Color.white.opacity(0.12), lineWidth: 0.75)
                    .allowsHitTesting(false)
            )

            VStack(alignment: .leading, spacing: 3) {
                Text(candidate.title)
                    .font(.system(size: 12, weight: .semibold))
                    .lineLimit(1)
                    .foregroundStyle(Color.primary)

                HStack(spacing: 6) {
                    Text(candidate.storeName)
                        .font(.system(size: 10, weight: .medium))
                        .foregroundStyle(Color.secondary)
                        .padding(.horizontal, 6)
                        .padding(.vertical, 1.5)
                        .background(Capsule().fill(Color.primary.opacity(0.08)))

                    if isUsed {
                        Text("USED")
                            .font(.system(size: 9, weight: .bold))
                            .foregroundStyle(LiquidGlass.appleAmber)
                            .padding(.horizontal, 5)
                            .padding(.vertical, 1.5)
                            .background(Capsule().fill(LiquidGlass.appleAmber.opacity(0.18)))
                    }
                }
            }

            Spacer(minLength: 8)

            Text(candidate.priceCents != nil ? candidate.formattedPrice : "View Price")
                .font(.system(size: 12.5, weight: .bold, design: .rounded))
                .foregroundStyle(candidate.priceCents != nil ? Color.primary : Color.secondary)
                .frame(minWidth: 72, alignment: .trailing)

            Button {
                viewModel.openInBrowser(candidate.url)
            } label: {
                Image(systemName: "arrow.up.right.square")
                    .font(.system(size: 12))
            }
            .buttonStyle(AppleGlassButtonStyle())
            .help("Open listing in browser")

            Button {
                viewModel.trackSearchCandidate(candidate)
            } label: {
                if isTrackingThis {
                    ProgressView()
                        .scaleEffect(0.55)
                        .frame(width: 44, height: 14)
                } else {
                    Label("Track", systemImage: "plus")
                }
            }
            .buttonStyle(ApplePrimaryPillButtonStyle())
            .disabled(isTrackingThis)
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 6)
        .background(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .fill(Color.white.opacity(0.045))
                .allowsHitTesting(false)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .strokeBorder(Color.white.opacity(0.09), lineWidth: 0.75)
                .allowsHitTesting(false)
        )
    }

    private func encodedQuery(_ query: String) -> String {
        var allowed = CharacterSet.urlQueryAllowed
        allowed.remove(charactersIn: "&+=#?")
        return query.addingPercentEncoding(withAllowedCharacters: allowed) ?? query
    }
}
