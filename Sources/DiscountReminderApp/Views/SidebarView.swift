import DiscountReminderCore
import SwiftUI

public struct SidebarView: View {
    @ObservedObject var viewModel: DashboardViewModel
    @FocusState private var isSearchFocused: Bool

    public init(viewModel: DashboardViewModel) {
        self.viewModel = viewModel
    }

    public var body: some View {
        VStack(spacing: 0) {
            // Search & Quick Controls
            VStack(spacing: 8) {
                HStack(spacing: 6) {
                    Image(systemName: "magnifyingglass")
                        .font(.system(size: 12))
                        .foregroundStyle(.secondary)
                    TextField("Search wishlist…", text: $viewModel.searchQuery)
                        .textFieldStyle(.plain)
                        .font(.system(size: 12.5))
                        .focused($isSearchFocused)
                    if !viewModel.searchQuery.isEmpty {
                        Button {
                            viewModel.searchQuery = ""
                        } label: {
                            Image(systemName: "xmark.circle.fill")
                                .font(.system(size: 11))
                                .foregroundStyle(.secondary)
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(.horizontal, 9)
                .padding(.vertical, 6)
                .background(
                    RoundedRectangle(cornerRadius: 9, style: .continuous)
                        .fill(Color.primary.opacity(0.08))
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 9, style: .continuous)
                        .strokeBorder(Color.white.opacity(0.12), lineWidth: 0.75)
                )

                // Sort + Select + Group Editor Row
                HStack(spacing: 6) {
                    Menu {
                        ForEach(WishlistSortOption.allCases) { opt in
                            Button {
                                viewModel.updateSettings { $0.sortOption = opt }
                            } label: {
                                if viewModel.settings.sortOption == opt {
                                    Label(opt.displayName, systemImage: "checkmark")
                                } else {
                                    Text(opt.displayName)
                                }
                            }
                        }
                    } label: {
                        HStack(spacing: 4) {
                            Image(systemName: "arrow.up.arrow.down")
                            Text("Sort")
                        }
                        .font(.system(size: 11, weight: .medium))
                        .padding(.horizontal, 8)
                        .padding(.vertical, 4)
                        .background(Capsule().fill(Color.primary.opacity(0.08)))
                    }
                    .menuStyle(.borderlessButton)
                    .fixedSize()

                    Button {
                        viewModel.isMultiSelectMode.toggle()
                        if !viewModel.isMultiSelectMode {
                            viewModel.selectedBulkIds.removeAll()
                        }
                    } label: {
                        Image(systemName: viewModel.isMultiSelectMode ? "checklist.checked" : "checklist")
                            .font(.system(size: 11.5))
                            .padding(.horizontal, 7)
                            .padding(.vertical, 4)
                            .background(
                                Capsule().fill(
                                    viewModel.isMultiSelectMode
                                        ? LiquidGlass.appleBlue.opacity(0.25)
                                        : Color.primary.opacity(0.08)
                                )
                            )
                    }
                    .buttonStyle(.plain)
                    .help("Multi-select bulk actions")

                    Spacer()

                    Button {
                        viewModel.isGroupEditorOpen = true
                    } label: {
                        Image(systemName: "folder.badge.gearshape")
                            .font(.system(size: 11.5))
                            .padding(.horizontal, 7)
                            .padding(.vertical, 4)
                            .background(Capsule().fill(Color.primary.opacity(0.08)))
                    }
                    .buttonStyle(.plain)
                    .help("Manage groups")
                }

                // Filter Pills Bar
                if viewModel.viewLayout.showSidebarFilterBar {
                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 5) {
                            filterPill("All", isActive: viewModel.filterMode == .all) {
                                viewModel.filterMode = .all
                            }
                            filterPill("Favorites", symbol: "star.fill", isActive: viewModel.filterMode == .favorites) {
                                viewModel.filterMode = .favorites
                            }
                            filterPill("On Sale", symbol: "tag.fill", isActive: viewModel.filterMode == .onSale) {
                                viewModel.filterMode = .onSale
                            }
                            ForEach(ProductCategory.allCases.filter { $0 != .all }) { cat in
                                filterPill(cat.displayName, isActive: viewModel.filterMode == .category(cat)) {
                                    viewModel.filterMode = .category(cat)
                                }
                            }
                            ForEach(viewModel.groups) { group in
                                filterPill(
                                    group.name,
                                    dotHex: group.colorHex,
                                    isActive: viewModel.filterMode == .group(group.id)
                                ) {
                                    viewModel.filterMode = .group(group.id)
                                }
                            }
                        }
                        .padding(.vertical, 2)
                    }
                }
            }
            .padding(10)

            // Bulk Actions Bar
            if viewModel.isMultiSelectMode && !viewModel.selectedBulkIds.isEmpty {
                HStack(spacing: 6) {
                    Text("\(viewModel.selectedBulkIds.count) selected")
                        .font(.system(size: 11, weight: .semibold))
                    Spacer()
                    Menu {
                        ForEach(ProductCategory.allCases) { cat in
                            Button(cat.displayName) {
                                viewModel.bulkSetCategory(cat)
                            }
                        }
                    } label: {
                        Image(systemName: "tag")
                    }
                    .menuStyle(.borderlessButton)
                    .frame(width: 22)

                    if !viewModel.groups.isEmpty {
                        Menu {
                            ForEach(viewModel.groups) { g in
                                Button(g.name) {
                                    viewModel.bulkAssignGroup(g.id)
                                }
                            }
                        } label: {
                            Image(systemName: "folder.badge.plus")
                        }
                        .menuStyle(.borderlessButton)
                        .frame(width: 22)
                    }

                    Button {
                        viewModel.bulkDeleteSelected()
                    } label: {
                        Image(systemName: "trash")
                            .foregroundStyle(LiquidGlass.appleRed)
                    }
                    .buttonStyle(.plain)
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 6)
                .background(LiquidGlass.appleBlue.opacity(0.16))
            }

            Divider().overlay(Color.white.opacity(0.08))

            // Tracked Items List
            if viewModel.filteredItems.isEmpty {
                VStack(spacing: 10) {
                    Image(systemName: "shippingbox")
                        .font(.system(size: 28))
                        .foregroundStyle(.tertiary)
                    Text(viewModel.allItems.isEmpty ? "No tracked items yet" : "No matches")
                        .font(.system(size: 12.5, weight: .medium))
                        .foregroundStyle(.secondary)
                    if viewModel.allItems.isEmpty {
                        Button("Add First Item") {
                            viewModel.isAddBarVisible = true
                        }
                        .buttonStyle(ApplePrimaryPillButtonStyle())
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .padding()
            } else {
                ScrollView {
                    LazyVStack(spacing: 6) {
                        ForEach(viewModel.filteredItems) { item in
                            sidebarItemRow(item)
                        }
                    }
                    .padding(8)
                }
            }

            // Bottom Total Footer
            if viewModel.viewLayout.showBottomTotalFooter {
                Divider().overlay(Color.white.opacity(0.08))
                HStack {
                    VStack(alignment: .leading, spacing: 1) {
                        Text("TRACKED TOTAL")
                            .font(.system(size: 9.5, weight: .semibold))
                            .foregroundStyle(.secondary)
                        Text("\(viewModel.filteredItems.count) item(s)")
                            .font(.system(size: 10.5))
                            .foregroundStyle(.tertiary)
                    }
                    Spacer()
                    Text(viewModel.totalWishlistValueFormatted)
                        .font(.system(size: 14, weight: .bold, design: .rounded))
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 9)
                .background(Color.primary.opacity(0.04))
            }
        }
        .background(Color.black.opacity(0.10))
        .onChange(of: viewModel.shouldFocusSearchTrigger) { _, _ in
            isSearchFocused = true
        }
    }

    private func filterPill(
        _ title: String,
        symbol: String? = nil,
        dotHex: String? = nil,
        isActive: Bool,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            HStack(spacing: 4) {
                if let dotHex {
                    Circle()
                        .fill(Color(hex: dotHex))
                        .frame(width: 6, height: 6)
                } else if let symbol {
                    Image(systemName: symbol)
                        .font(.system(size: 9))
                }
                Text(title)
                    .font(.system(size: 10.5, weight: isActive ? .semibold : .medium))
            }
            .padding(.horizontal, 8)
            .padding(.vertical, 4)
            .background(
                Capsule().fill(isActive ? LiquidGlass.appleBlue.opacity(0.28) : Color.primary.opacity(0.07))
            )
            .overlay(
                Capsule().strokeBorder(isActive ? LiquidGlass.appleBlue.opacity(0.6) : Color.white.opacity(0.10), lineWidth: 0.75)
            )
            .foregroundStyle(isActive ? Color.white : Color.primary)
        }
        .buttonStyle(.plain)
    }

    private func sidebarItemRow(_ item: TrackedItem) -> some View {
        let isSelected = viewModel.selectedItemId == item.id
        let isBulkChecked = viewModel.selectedBulkIds.contains(item.id)

        return HStack(spacing: 9) {
            if viewModel.isMultiSelectMode {
                Image(systemName: isBulkChecked ? "checkmark.circle.fill" : "circle")
                    .font(.system(size: 15))
                    .foregroundStyle(isBulkChecked ? LiquidGlass.appleBlue : Color.secondary)
            }

            // Thumbnail
            AsyncImage(url: item.imageUrl.flatMap(URL.init(string:))) { phase in
                switch phase {
                case .success(let image):
                    image.resizable().scaledToFill()
                default:
                    Image(systemName: item.category.sfSymbol)
                        .font(.system(size: 15))
                        .foregroundStyle(.secondary)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                        .background(Color.primary.opacity(0.06))
                }
            }
            .frame(width: 40, height: 40)
            .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .strokeBorder(Color.white.opacity(0.12), lineWidth: 0.5)
            )

            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 4) {
                    Text(item.title)
                        .font(.system(size: 12, weight: .semibold))
                        .lineLimit(1)
                    if item.isFavorite {
                        Image(systemName: "star.fill")
                            .font(.system(size: 9))
                            .foregroundStyle(LiquidGlass.appleAmber)
                    }
                    if item.isMuted {
                        Image(systemName: "bell.slash.fill")
                            .font(.system(size: 9))
                            .foregroundStyle(.secondary)
                    }
                }

                HStack(spacing: 5) {
                    Text(item.formattedCurrentPrice)
                        .font(.system(size: 12, weight: .bold, design: .rounded))
                        .foregroundStyle(item.isOutOfStock ? Color.secondary : Color.primary)

                    if let pct = item.discountPercent, pct > 0 {
                        Text("-\(pct)%")
                            .font(.system(size: 9.5, weight: .bold))
                            .foregroundStyle(LiquidGlass.appleGreen)
                            .padding(.horizontal, 4)
                            .padding(.vertical, 1)
                            .background(Capsule().fill(LiquidGlass.appleGreen.opacity(0.18)))
                    }

                    if item.isTargetHit {
                        Image(systemName: "target")
                            .font(.system(size: 9.5, weight: .bold))
                            .foregroundStyle(LiquidGlass.appleGreen)
                    } else if item.isAtHistoricalLow {
                        Image(systemName: "star.circle.fill")
                            .font(.system(size: 9.5))
                            .foregroundStyle(LiquidGlass.appleAmber)
                    }

                    if item.isOutOfStock {
                        Text("OOS")
                            .font(.system(size: 9, weight: .bold))
                            .foregroundStyle(LiquidGlass.appleRed)
                    }
                }

                HStack(spacing: 6) {
                    Text(item.shopId)
                        .font(.system(size: 10))
                        .foregroundStyle(.tertiary)
                        .lineLimit(1)
                    Spacer()
                    if viewModel.viewLayout.showSidebarPriorityBars && item.hasPriority {
                        HStack(spacing: 1.5) {
                            ForEach(1...5, id: \.self) { level in
                                RoundedRectangle(cornerRadius: 1)
                                    .fill(level <= item.priority ? Color(hex: item.priorityColorHex) : Color.primary.opacity(0.16))
                                    .frame(width: 3, height: CGFloat(5 + level))
                            }
                        }
                    }
                }
            }
        }
        .padding(8)
        .background(
            RoundedRectangle(cornerRadius: 11, style: .continuous)
                .fill(isSelected ? LiquidGlass.appleBlue.opacity(0.22) : Color.white.opacity(0.04))
        )
        .overlay(
            RoundedRectangle(cornerRadius: 11, style: .continuous)
                .strokeBorder(
                    isSelected ? LiquidGlass.appleBlue.opacity(0.65) : Color.white.opacity(0.08),
                    lineWidth: isSelected ? 1.1 : 0.75
                )
        )
        .contentShape(Rectangle())
        .onTapGesture {
            if viewModel.isMultiSelectMode {
                viewModel.toggleBulkSelection(item.id)
            } else {
                viewModel.selectedItemId = item.id
            }
        }
        .contextMenu {
            Button("Open in Browser") { viewModel.openInBrowser(item.url) }
            Button("Copy URL") { viewModel.copyToClipboard(item.url, label: "URL copied") }
            Button("Refresh Price") { viewModel.refreshItem(item) }
            Divider()
            Button(item.isFavorite ? "Remove Favorite" : "Add to Favorites") { viewModel.toggleFavorite(item) }
            Button(item.isMuted ? "Unmute Alerts" : "Mute Alerts") { viewModel.toggleMute(item) }
            Divider()
            Button("Delete", role: .destructive) { viewModel.deleteItem(item) }
        }
    }
}
