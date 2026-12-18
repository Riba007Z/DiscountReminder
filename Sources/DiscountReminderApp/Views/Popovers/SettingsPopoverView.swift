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

                // General
                sectionHeader("MONITORING")
                labeledPicker(
                    "Check interval",
                    selection: Binding(
                        get: { viewModel.settings.checkIntervalHours },
                        set: { val in viewModel.updateSettings { $0.checkIntervalHours = val } }
                    )
                ) {
                    Text("Every 6 hours").tag(6)
                    Text("Every 12 hours").tag(12)
                    Text("Once daily (24h)").tag(24)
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
                }

                HStack(spacing: 6) {
                    Button("Export CSV") {
                        viewModel.exportWishlistCSV()
                    }
                    .buttonStyle(AppleGlassButtonStyle())

                    Button("Open Data Folder") {
                        viewModel.openDataFolder()
                    }
                    .buttonStyle(AppleGlassButtonStyle())
                }

                Divider().overlay(Color.white.opacity(0.08))

                HStack {
                    Text("DiscountReminder v\(DashboardViewModel.appVersion)")
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                    Spacer()
                    Button("Check Updates") {
                        Task { await viewModel.checkForUpdates(silent: false) }
                    }
                    .buttonStyle(AppleGlassButtonStyle())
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
            .foregroundStyle(.secondary)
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
