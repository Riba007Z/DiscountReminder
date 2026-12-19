import AppKit
import DiscountReminderCore
import SwiftUI

public struct SettingsPopoverView: View {
    @ObservedObject var viewModel: DashboardViewModel

    public init(viewModel: DashboardViewModel) {
        self.viewModel = viewModel
    }

    public var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                Text("Settings")
                    .font(.system(size: 14, weight: .semibold))

                Divider().overlay(Color.white.opacity(0.10))

                // Monitoring & Search
                sectionHeader("MONITORING & SEARCH")
                HStack(spacing: 6) {
                    Text("Check interval")
                        .font(.system(size: 12))
                        .lineLimit(1)
                    Spacer()
                    Picker(
                        "",
                        selection: Binding(
                            get: { viewModel.settings.checkIntervalHours },
                            set: { val in viewModel.updateSettings { $0.checkIntervalHours = val } }
                        )
                    ) {
                        Text("Every 6h").tag(6)
                        Text("Every 12h").tag(12)
                        Text("Daily (24h)").tag(24)
                    }
                    .labelsHidden()
                    .frame(width: 112)

                    Button("Check Now") {
                        viewModel.refreshAll()
                    }
                    .buttonStyle(AppleGlassButtonStyle())
                    .disabled(viewModel.isRefreshingAll || viewModel.allItems.isEmpty)
                    .help("Check all tracked items now")
                }

                labeledPicker(
                    "Min drop alert",
                    selection: Binding(
                        get: { viewModel.settings.minDropPercent },
                        set: { val in viewModel.updateSettings { $0.minDropPercent = val } }
                    )
                ) {
                    Text("Any drop (0%)").tag(0)
                    Text("≥ 5% drop").tag(5)
                    Text("≥ 10% drop").tag(10)
                    Text("≥ 20% drop").tag(20)
                }

                labeledPicker(
                    "Max search results",
                    selection: Binding(
                        get: { viewModel.settings.maxResultsCount },
                        set: { val in viewModel.updateSettings { $0.maxResultsCount = val } }
                    )
                ) {
                    Text("3 results").tag(3)
                    Text("5 results").tag(5)
                    Text("8 results").tag(8)
                    Text("12 results").tag(12)
                }

                Toggle(
                    "Historical low alerts only",
                    isOn: Binding(
                        get: { viewModel.settings.historicalLowOnly },
                        set: { val in viewModel.updateSettings { $0.historicalLowOnly = val } }
                    )
                )
                .toggleStyle(.switch)
                .controlSize(.small)
                .font(.system(size: 12))

                Toggle(
                    "Manual browser capture",
                    isOn: Binding(
                        get: { viewModel.settings.manualBrowserCapture },
                        set: { val in viewModel.updateSettings { $0.manualBrowserCapture = val } }
                    )
                )
                .toggleStyle(.switch)
                .controlSize(.small)
                .font(.system(size: 12))

                Toggle(
                    "Launch at login",
                    isOn: Binding(
                        get: { viewModel.settings.launchAtLogin },
                        set: { val in viewModel.setLaunchAtLogin(val) }
                    )
                )
                .toggleStyle(.switch)
                .controlSize(.small)
                .font(.system(size: 12))

                Divider().overlay(Color.white.opacity(0.08))

                // Appearance & Locale
                sectionHeader("APPEARANCE & REGION")
                labeledPicker(
                    "Theme",
                    selection: Binding(
                        get: { viewModel.settings.theme },
                        set: { val in viewModel.updateSettings { $0.theme = val } }
                    )
                ) {
                    ForEach(AppThemePreference.allCases) { theme in
                        Text(theme.displayName).tag(theme)
                    }
                }

                labeledPicker(
                    "Display currency",
                    selection: Binding(
                        get: { viewModel.settings.displayCurrency },
                        set: { val in viewModel.updateSettings { $0.displayCurrency = val } }
                    )
                ) {
                    ForEach(CurrencyFormatter.supportedCurrencies, id: \.self) { code in
                        Text(code).tag(code)
                    }
                }

                labeledPicker(
                    "Comparison region",
                    selection: Binding(
                        get: { viewModel.settings.regionCode },
                        set: { val in viewModel.updateSettings { $0.regionCode = val } }
                    )
                ) {
                    ForEach(RegionalComparisonCatalog.availableRegions, id: \.self) { reg in
                        Text(reg).tag(reg)
                    }
                }

                // UI Scale 1-5
                VStack(alignment: .leading, spacing: 4) {
                    HStack {
                        Text("UI Scale")
                            .font(.system(size: 12))
                        Spacer()
                        Text(viewModel.uiScaleLabel)
                            .font(.system(size: 11, weight: .semibold))
                            .foregroundStyle(LiquidGlass.appleBlue)
                    }
                    Slider(
                        value: Binding(
                            get: { Double(viewModel.settings.uiScaleLevel) },
                            set: { val in
                                let clamped = max(1, min(5, Int(val.rounded())))
                                viewModel.updateSettings { $0.uiScaleLevel = clamped }
                            }
                        ),
                        in: 1...5,
                        step: 1
                    )
                    HStack {
                        Text("XS 85%")
                        Spacer()
                        Text("Normal 100%")
                        Spacer()
                        Text("XL 125%")
                    }
                    .font(.system(size: 9.5))
                    .foregroundStyle(Color.secondary)
                }

                HStack {
                    Text("Chart height")
                        .font(.system(size: 12))
                    Spacer()
                    Slider(
                        value: Binding(
                            get: { Double(viewModel.settings.chartHeight) },
                            set: { val in viewModel.updateSettings { $0.chartHeight = Int(val.rounded()) } }
                        ),
                        in: 160...380,
                        step: 10
                    )
                    .frame(width: 130)
                }

                VStack(alignment: .leading, spacing: 5) {
                    HStack {
                        Text("Window size")
                            .font(.system(size: 12))
                        Spacer()
                        Text("\(viewModel.settings.widgetWidth)×\(viewModel.settings.widgetHeight)")
                            .font(.system(size: 10.5, weight: .medium))
                            .foregroundStyle(Color.secondary)
                    }
                    HStack(spacing: 6) {
                        ForEach(["Compact", "Standard", "Wide"], id: \.self) { preset in
                            Button {
                                viewModel.applyWindowSizePreset(preset)
                            } label: {
                                Text(preset)
                                    .frame(maxWidth: .infinity)
                            }
                            .buttonStyle(AppleGlassButtonStyle(isActive: isCurrentWindowPreset(preset)))
                        }
                    }
                }

                Toggle(
                    "Permanent full screen",
                    isOn: Binding(
                        get: { viewModel.settings.permanentFullScreen },
                        set: { val in viewModel.setPermanentFullScreen(val) }
                    )
                )
                .toggleStyle(.switch)
                .controlSize(.small)
                .font(.system(size: 12))

                Divider().overlay(Color.white.opacity(0.08))

                // Data & Backups
                sectionHeader("DATA & BACKUPS")
                HStack(spacing: 6) {
                    Button("Export JSON") {
                        viewModel.exportJSONBackup()
                    }
                    .buttonStyle(AppleGlassButtonStyle())

                    Button("Import JSON") {
                        viewModel.importJSONBackup()
                    }
                    .buttonStyle(AppleGlassButtonStyle())

                    Button("Export CSV") {
                        viewModel.exportWishlistCSV()
                    }
                    .buttonStyle(AppleGlassButtonStyle())
                }

                HStack(spacing: 6) {
                    Button("Open Data Folder") {
                        viewModel.openDataFolder()
                    }
                    .buttonStyle(AppleGlassButtonStyle())

                    Button("Open Logs Folder") {
                        viewModel.openLogsFolder()
                    }
                    .buttonStyle(AppleGlassButtonStyle())
                }

                Divider().overlay(Color.white.opacity(0.08))

                VStack(alignment: .leading, spacing: 6) {
                    HStack {
                        Text("DiscountReminder v\(DashboardViewModel.appVersion)")
                            .font(.system(size: 11))
                            .foregroundStyle(Color.secondary)
                        Spacer()
                        if let info = viewModel.updateInfo, info.isUpdateAvailable, !viewModel.isDownloadingUpdate {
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
                        } else {
                            Button("Check Updates") {
                                Task { await viewModel.checkForUpdates(silent: false) }
                            }
                            .buttonStyle(AppleGlassButtonStyle())
                            .disabled(viewModel.isDownloadingUpdate)
                        }
                    }

                    if viewModel.isDownloadingUpdate {
                        ProgressView(value: viewModel.updateDownloadProgress, total: 1.0)
                            .tint(LiquidGlass.appleBlue)
                    }
                    if let status = viewModel.updateStatusText {
                        Text(status)
                            .font(.system(size: 10.5))
                            .foregroundStyle(Color.secondary)
                            .lineLimit(2)
                    }
                }

                HStack {
                    Spacer()
                    Button("Quit DiscountReminder") {
                        NSApp.terminate(nil)
                    }
                    .font(.system(size: 11.5))
                    .foregroundStyle(LiquidGlass.appleRed)
                    .buttonStyle(.plain)
                }
            }
            .padding(14)
        }
        .glassPopover(cornerRadius: 16)
    }

    private func sectionHeader(_ text: String) -> some View {
        Text(text)
            .font(.system(size: 10, weight: .semibold))
            .foregroundStyle(Color.secondary)
    }

    private func isCurrentWindowPreset(_ preset: String) -> Bool {
        switch preset {
        case "Compact":
            return viewModel.settings.widgetWidth == 780 && viewModel.settings.widgetHeight == 520
        case "Standard":
            return viewModel.settings.widgetWidth == 960 && viewModel.settings.widgetHeight == 640
        case "Wide":
            return viewModel.settings.widgetWidth == 1240 && viewModel.settings.widgetHeight == 760
        default:
            return false
        }
    }

    private func labeledPicker<T: Hashable, Content: View>(
        _ title: String,
        selection: Binding<T>,
        @ViewBuilder content: () -> Content
    ) -> some View {
        HStack {
            Text(title)
                .font(.system(size: 12))
            Spacer()
            Picker("", selection: selection, content: content)
                .labelsHidden()
                .frame(width: 145)
        }
    }
}
