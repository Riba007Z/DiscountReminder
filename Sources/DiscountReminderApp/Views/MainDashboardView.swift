import AppKit
import DiscountReminderCore
import SwiftUI

public struct MainDashboardView: View {
    @ObservedObject var viewModel: DashboardViewModel
    let isMenuBarPopover: Bool
    @Environment(\.openWindow) private var openWindow
    @Environment(\.accentPalette) private var accent

    public init(viewModel: DashboardViewModel, isMenuBarPopover: Bool) {
        self.viewModel = viewModel
        self.isMenuBarPopover = isMenuBarPopover
    }

    public var body: some View {
        dashboardContent
            .sheet(
                isPresented: Binding(
                    get: { !isMenuBarPopover && viewModel.isGroupEditorOpen },
                    set: { if !$0 { viewModel.isGroupEditorOpen = false } }
                )
            ) {
                GroupEditorSheet(viewModel: viewModel)
            }
            .sheet(
                isPresented: Binding(
                    get: { !isMenuBarPopover && viewModel.isCompareStoresOpen && viewModel.selectedItem != nil },
                    set: { if !$0 { viewModel.isCompareStoresOpen = false } }
                )
            ) {
                if let item = viewModel.selectedItem {
                    CompareStoresSheet(viewModel: viewModel, item: item)
                }
            }
            .sheet(
                isPresented: Binding(
                    get: { !isMenuBarPopover && viewModel.isBrowserCaptureOpen },
                    set: { if !$0 { viewModel.isBrowserCaptureOpen = false } }
                )
            ) {
                BrowserCaptureSheet(
                    initialURL: viewModel.browserCaptureInitialURL,
                    onCapture: { url, result in
                        viewModel.handleCapturedProduct(url: url, result: result)
                    },
                    onClose: {
                        viewModel.isBrowserCaptureOpen = false
                    }
                )
            }
            .onChange(of: viewModel.isGroupEditorOpen) { _, isOpen in
                if isMenuBarPopover && isOpen { promoteToMainWindow() }
            }
            .onChange(of: viewModel.isCompareStoresOpen) { _, isOpen in
                if isMenuBarPopover && isOpen { promoteToMainWindow() }
            }
            .onChange(of: viewModel.isBrowserCaptureOpen) { _, isOpen in
                if isMenuBarPopover && isOpen { promoteToMainWindow() }
            }
    }

    private func promoteToMainWindow() {
        NSApp.setActivationPolicy(.regular)
        openWindow(id: "main-window")
        DispatchQueue.main.async {
            NSApp.activate(ignoringOtherApps: true)
        }
    }

    private var dashboardContent: some View {
        ZStack {
            VisualEffectBackdrop(material: isMenuBarPopover ? .popover : .hudWindow)
                .ignoresSafeArea()
                .allowsHitTesting(false)
            LiquidGlass.windowSheen
                .ignoresSafeArea()
                .allowsHitTesting(false)
                .overlay(
                    accent.primary.opacity(0.05)
                        .ignoresSafeArea()
                        .allowsHitTesting(false)
                )

            VStack(spacing: 0) {
                topToolbar

                if let update = viewModel.updateInfo, update.isUpdateAvailable {
                    updateBanner(update)
                }

                if viewModel.isAddBarVisible {
                    addItemBar
                        .transition(.move(edge: .top).combined(with: .opacity))

                    if viewModel.shouldShowSearchResultsPanel {
                        SearchResultsPanel(viewModel: viewModel)
                            .transition(.move(edge: .top).combined(with: .opacity))
                    }
                }

                if let duplicateItem = viewModel.duplicateMatchItem {
                    duplicateMatchBanner(duplicateItem)
                        .transition(.move(edge: .top).combined(with: .opacity))
                }

                if viewModel.isRefreshingAll {
                    refreshProgressStrip
                }

                if let message = viewModel.statusMessage {
                    statusBanner(message, isError: viewModel.statusIsError)
                }

                Divider()
                    .overlay(Color.white.opacity(0.10))

                HSplitView {
                    SidebarView(viewModel: viewModel)
                        .frame(minWidth: 215, idealWidth: CGFloat(viewModel.settings.sidebarWidth), maxWidth: 340)

                    ItemDetailView(viewModel: viewModel)
                        .frame(minWidth: 460, maxWidth: .infinity, maxHeight: .infinity)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }

            // Floating Liquid Glass Popovers
            if viewModel.isNotificationsOpen || viewModel.isCustomizeViewOpen || viewModel.isSettingsOpen {
                Color.black.opacity(0.001)
                    .contentShape(Rectangle())
                    .ignoresSafeArea()
                    .onTapGesture {
                        viewModel.closeAllPopovers()
                    }
            }

            if viewModel.isNotificationsOpen {
                NotificationsPopoverView(viewModel: viewModel)
                    .frame(width: 340)
                    .frame(maxHeight: 400)
                    .padding(.top, 52)
                    .padding(.trailing, 54)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topTrailing)
                    .transition(.opacity.combined(with: .scale(scale: 0.96, anchor: .topTrailing)))
            }

            if viewModel.isCustomizeViewOpen {
                CustomizeViewPopover(viewModel: viewModel)
                    .frame(width: 300)
                    .frame(maxHeight: 460)
                    .padding(.top, 52)
                    .padding(.trailing, 32)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topTrailing)
                    .transition(.opacity.combined(with: .scale(scale: 0.96, anchor: .topTrailing)))
            }

            if viewModel.isSettingsOpen {
                SettingsPopoverView(viewModel: viewModel)
                    .frame(width: 368)
                    .frame(maxHeight: 580)
                    .padding(.top, 52)
                    .padding(.trailing, 12)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topTrailing)
                    .transition(.opacity.combined(with: .scale(scale: 0.96, anchor: .topTrailing)))
            }

            // Undo Delete Banner
            if viewModel.isUndoBannerVisible, let deleted = viewModel.lastDeletedItem {
                HStack(spacing: 12) {
                    Image(systemName: "trash.circle.fill")
                        .foregroundStyle(LiquidGlass.appleAmber)
                    Text("Removed \"\(deleted.title)\"")
                        .font(.system(size: 12.5, weight: .medium))
                        .lineLimit(1)
                    Button("Undo") {
                        viewModel.undoLastDelete()
                    }
                    .buttonStyle(ApplePrimaryPillButtonStyle())
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 8)
                .glassPopover(cornerRadius: 20)
                .padding(.bottom, 16)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottom)
                .transition(.move(edge: .bottom).combined(with: .opacity))
            }
        }
        .animation(.spring(response: 0.24, dampingFraction: 0.88), value: viewModel.isNotificationsOpen)
        .animation(.spring(response: 0.24, dampingFraction: 0.88), value: viewModel.isCustomizeViewOpen)
        .animation(.spring(response: 0.24, dampingFraction: 0.88), value: viewModel.isSettingsOpen)
        .animation(.spring(response: 0.24, dampingFraction: 0.88), value: viewModel.isUndoBannerVisible)
        .animation(.spring(response: 0.24, dampingFraction: 0.88), value: viewModel.shouldShowSearchResultsPanel)
        .animation(.spring(response: 0.24, dampingFraction: 0.88), value: viewModel.duplicateMatchItem?.id)
        .onKeyPress(.escape) {
            if isAnySheetOpen {
                return .ignored
            }
            if viewModel.isNotificationsOpen || viewModel.isCustomizeViewOpen || viewModel.isSettingsOpen {
                viewModel.closeAllPopovers()
                return .handled
            }
            if viewModel.duplicateMatchItem != nil {
                viewModel.dismissDuplicateBanner()
                return .handled
            }
            if viewModel.isAddBarVisible {
                withAnimation(.spring(response: 0.24, dampingFraction: 0.88)) {
                    viewModel.isAddBarVisible = false
                }
                viewModel.clearProductSearch()
                return .handled
            }
            if viewModel.isMultiSelectMode {
                viewModel.clearBulkSelection()
                return .handled
            }
            return .ignored
        }
    }

    private var isAnySheetOpen: Bool {
        viewModel.isGroupEditorOpen
            || viewModel.isCompareStoresOpen
            || viewModel.isBrowserCaptureOpen
            || viewModel.isComparisonCaptureOpen
    }

    // MARK: - Top Toolbar

    private var topToolbar: some View {
        HStack(spacing: 10) {
            if !isMenuBarPopover {
                Spacer().frame(width: 64)
            }

            HStack(spacing: 7) {
                WishPalLogoView(palette: viewModel.settings.accentPalette, size: 26)
                Text("WishPal")
                    .font(.system(size: 14, weight: .semibold))
                Text("v\(DashboardViewModel.appVersion)")
                    .font(.system(size: 10.5, weight: .medium))
                    .foregroundStyle(Color.secondary)
                    .padding(.horizontal, 6)
                    .padding(.vertical, 2)
                    .background(Capsule().fill(Color.primary.opacity(0.08)))
            }

            Spacer()

            Button {
                viewModel.refreshAll()
            } label: {
                Label("Refresh", systemImage: "arrow.clockwise")
            }
            .buttonStyle(AppleGlassButtonStyle())
            .disabled(viewModel.isRefreshingAll || viewModel.allItems.isEmpty)
            .help("Refresh all tracked items (⇧⌘R)")

            Button {
                viewModel.toggleAddBar()
            } label: {
                Label("Add", systemImage: "plus")
            }
            .buttonStyle(ApplePrimaryPillButtonStyle())
            .help("Search product name or paste URL (⌘N)")

            // Notifications bell
            Button {
                let next = !viewModel.isNotificationsOpen
                viewModel.closeAllPopovers()
                viewModel.isNotificationsOpen = next
            } label: {
                HStack(spacing: 4) {
                    Image(systemName: viewModel.unreadCount > 0 ? "bell.badge.fill" : "bell")
                    if viewModel.unreadCount > 0 {
                        Text("\(viewModel.unreadCount)")
                            .font(.system(size: 11, weight: .bold))
                    }
                }
            }
            .buttonStyle(AppleGlassButtonStyle(isActive: viewModel.isNotificationsOpen || viewModel.unreadCount > 0))
            .help("Deal notifications")

            // Customize View
            Button {
                let next = !viewModel.isCustomizeViewOpen
                viewModel.closeAllPopovers()
                viewModel.isCustomizeViewOpen = next
            } label: {
                Image(systemName: "slider.horizontal.3")
            }
            .buttonStyle(AppleGlassButtonStyle(isActive: viewModel.isCustomizeViewOpen))
            .help("Customize view layout")

            // Settings
            Button {
                let next = !viewModel.isSettingsOpen
                viewModel.closeAllPopovers()
                viewModel.isSettingsOpen = next
            } label: {
                Image(systemName: "gearshape")
            }
            .buttonStyle(AppleGlassButtonStyle(isActive: viewModel.isSettingsOpen))
            .help("Settings (⌘,)")

            // Expand from menu bar popover into full resizable window
            if isMenuBarPopover {
                Button {
                    NSApp.setActivationPolicy(.regular)
                    openWindow(id: "main-window")
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.1) {
                        NSApp.activate(ignoringOtherApps: true)
                        if viewModel.settings.permanentFullScreen {
                            viewModel.applyPermanentFullScreen(true)
                        }
                    }
                } label: {
                    Image(systemName: "arrow.up.left.and.arrow.down.right")
                }
                .buttonStyle(AppleGlassButtonStyle())
                .help("Open in full window")
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
        .background(viewModel.activeAccent.headerGlow)
    }

    // MARK: - Collapsible Unified Search / Paste URL Bar

    private var addItemBar: some View {
        let isURL = viewModel.isAddBarInputURL
        let isBusy = viewModel.isAddingItem || viewModel.isSearchingProducts

        return HStack(spacing: 10) {
            Image(systemName: isURL ? "link" : "magnifyingglass")
                .foregroundStyle(isURL ? accent.primary : Color.secondary)

            TextField("Search product name (e.g. Sony XM5) or paste URL…", text: $viewModel.newItemURL)
                .textFieldStyle(.plain)
                .font(.system(size: 13))
                .padding(.vertical, 4)
                .contentShape(Rectangle())
                .onSubmit {
                    viewModel.addItemFromBar()
                }

            if !viewModel.newItemURL.isEmpty {
                Button {
                    viewModel.newItemURL = ""
                } label: {
                    Image(systemName: "xmark.circle.fill")
                        .font(.system(size: 12))
                        .foregroundStyle(Color.secondary)
                        .padding(4)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .help("Clear input")
            }

            Picker("", selection: $viewModel.newItemCategory) {
                ForEach(ProductCategory.allCases) { cat in
                    Text(cat.displayName).tag(cat)
                }
            }
            .labelsHidden()
            .pickerStyle(.menu)
            .frame(width: 112)

            Button {
                viewModel.openBrowserCapture()
            } label: {
                Label("Browser", systemImage: "safari")
            }
            .buttonStyle(AppleGlassButtonStyle())
            .help("Capture with built-in WebKit browser")

            Button {
                viewModel.addItemFromBar()
            } label: {
                if isBusy {
                    ProgressView()
                        .scaleEffect(0.6)
                        .frame(width: 44, height: 14)
                } else {
                    Text(isURL ? "Track" : "Search")
                }
            }
            .buttonStyle(ApplePrimaryPillButtonStyle())
            .disabled(isBusy)
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 9)
        .background(Color.primary.opacity(0.06))
        .overlay(
            Rectangle()
                .frame(height: 1)
                .foregroundStyle(Color.white.opacity(0.10))
                .allowsHitTesting(false),
            alignment: .bottom
        )
    }

    // MARK: - Status & Progress Banners

    private func duplicateMatchBanner(_ item: TrackedItem) -> some View {
        HStack(spacing: 10) {
            Image(systemName: "doc.on.doc.fill")
                .foregroundStyle(LiquidGlass.appleAmber)

            Text(viewModel.duplicateBannerMessage ?? "Already tracking \"\(item.title)\" from \(item.shopId).")
                .font(.system(size: 12, weight: .medium))
                .lineLimit(2)

            Spacer()

            if viewModel.duplicateCandidateURL != nil {
                Button("Add Store to Graph") {
                    viewModel.addDuplicateToGraph()
                }
                .buttonStyle(ApplePrimaryPillButtonStyle())
            }

            Button("Open Existing") {
                viewModel.openDuplicateItem()
            }
            .buttonStyle(AppleGlassButtonStyle())

            Button {
                viewModel.dismissDuplicateBanner()
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 10, weight: .bold))
                    .padding(4)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .foregroundStyle(Color.secondary)
            .help("Dismiss")
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 8)
        .background(LiquidGlass.appleAmber.opacity(0.14))
        .overlay(
            Rectangle()
                .frame(height: 1)
                .foregroundStyle(LiquidGlass.appleAmber.opacity(0.28))
                .allowsHitTesting(false),
            alignment: .bottom
        )
    }

    private var refreshProgressStrip: some View {
        HStack(spacing: 10) {
            ProgressView(
                value: Double(viewModel.refreshCompleted),
                total: max(1, Double(viewModel.refreshTotal))
            )
            .tint(accent.primary)
            .frame(width: 140)

            Text("Checking \(viewModel.refreshCompleted)/\(viewModel.refreshTotal): \(viewModel.refreshCurrentTitle)")
                .font(.system(size: 11.5))
                .foregroundStyle(Color.secondary)
                .lineLimit(1)

            Spacer()

            Button("Cancel") {
                viewModel.cancelRefreshAll()
            }
            .buttonStyle(AppleGlassButtonStyle())
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 6)
        .background(accent.soft)
    }

    private func statusBanner(_ message: String, isError: Bool) -> some View {
        HStack(spacing: 8) {
            Image(systemName: isError ? "exclamationmark.triangle.fill" : "checkmark.circle.fill")
                .foregroundStyle(isError ? LiquidGlass.appleRed : LiquidGlass.appleGreen)
            Text(message)
                .font(.system(size: 12, weight: .medium))
                .lineLimit(2)
            Spacer()
            if isError, let failedURL = viewModel.lastFailedURL {
                Button("Browser Capture") {
                    viewModel.openBrowserCapture(url: failedURL)
                }
                .buttonStyle(AppleGlassButtonStyle())

                Button("Report Store") {
                    viewModel.reportUnsupportedStore(urlOverride: failedURL)
                }
                .buttonStyle(AppleGlassButtonStyle())
                .help("Report an unsupported store domain on GitHub")
            }
            Button {
                viewModel.statusMessage = nil
                viewModel.lastFailedURL = nil
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 10, weight: .bold))
                    .padding(4)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .foregroundStyle(Color.secondary)
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 7)
        .background((isError ? LiquidGlass.appleRed : LiquidGlass.appleGreen).opacity(0.14))
    }

    private func updateBanner(_ info: UpdateCheckResult) -> some View {
        HStack(spacing: 10) {
            Image(systemName: "arrow.down.circle.fill")
                .foregroundStyle(accent.primary)

            if viewModel.isDownloadingUpdate {
                ProgressView(value: viewModel.updateDownloadProgress, total: 1.0)
                    .tint(accent.primary)
                    .frame(width: 140)
                Text("Downloading \(info.displayLabel)… \(Int((viewModel.updateDownloadProgress * 100).rounded()))%")
                    .font(.system(size: 12, weight: .semibold))
            } else {
                Text("WishPal \(info.displayLabel) is available")
                    .font(.system(size: 12, weight: .semibold))
            }

            Spacer()

            if !viewModel.isDownloadingUpdate {
                if info.downloadURL != nil && MacAutoUpdater.isRunningFromAppBundle {
                    Button("Update & Relaunch") {
                        viewModel.installAvailableUpdate(info)
                    }
                    .buttonStyle(ApplePrimaryPillButtonStyle())
                } else {
                    Button("Download") {
                        viewModel.openInBrowser(info.downloadURL ?? info.releaseURL)
                    }
                    .buttonStyle(ApplePrimaryPillButtonStyle())
                }

                Button {
                    viewModel.updateInfo = nil
                } label: {
                    Image(systemName: "xmark")
                        .font(.system(size: 10, weight: .bold))
                        .padding(4)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .foregroundStyle(Color.secondary)
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 7)
        .background(accent.soft)
    }
}
