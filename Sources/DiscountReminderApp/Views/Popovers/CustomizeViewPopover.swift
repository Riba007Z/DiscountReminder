import DiscountReminderCore
import SwiftUI

public struct CustomizeViewPopover: View {
    @ObservedObject var viewModel: DashboardViewModel
    @Environment(\.accentPalette) private var accent

    public init(viewModel: DashboardViewModel) {
        self.viewModel = viewModel
    }

    private var activeTier: String {
        viewModel.viewLayout.activeTierName
    }

    public var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                HStack {
                    Text("Customize View")
                        .font(.system(size: 13.5, weight: .semibold))
                    Spacer()
                    Text(activeTier)
                        .font(.system(size: 10.5, weight: .semibold))
                        .foregroundStyle(accent.primary)
                        .padding(.horizontal, 7)
                        .padding(.vertical, 2)
                        .background(Capsule().fill(accent.soft))
                }

                // Preset Picker
                HStack(spacing: 4) {
                    presetButton("Minimal", .minimal)
                    presetButton("Standard", .standard)
                    presetButton("Advanced", .advanced)
                }
                .padding(3)
                .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.primary.opacity(0.08)))

                Divider().overlay(Color.white.opacity(0.10))

                Group {
                    Text("SIDEBAR").font(.system(size: 10, weight: .semibold)).foregroundStyle(.secondary)
                    toggleRow("Filter pills bar", keyPath: \.showSidebarFilterBar)
                    toggleRow("Priority bars on rows", keyPath: \.showSidebarPriorityBars)
                    toggleRow("Quick actions on list items", keyPath: \.showSidebarItemQuickActions)
                    toggleRow("Bottom total footer", keyPath: \.showBottomTotalFooter)
                }

                Divider().overlay(Color.white.opacity(0.08))

                Group {
                    Text("DETAIL & CHART").font(.system(size: 10, weight: .semibold)).foregroundStyle(.secondary)
                    toggleRow("Show price graph", keyPath: \.showPriceGraph)
                    VStack(alignment: .leading, spacing: 4) {
                        Text("Graph theme")
                            .font(.system(size: 11))
                            .foregroundStyle(.secondary)
                        HStack(spacing: 4) {
                            graphThemeButton("Default", "System")
                            graphThemeButton("Dark", "Dark")
                            graphThemeButton("Light", "Light")
                        }
                        .padding(2)
                        .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color.primary.opacity(0.08)))
                    }
                    .padding(.vertical, 2)
                    toggleRow("Priority picker", keyPath: \.showPriorityPicker)
                    toggleRow("Price stats strip", keyPath: \.showPriceStatsStrip)
                    toggleRow("Target alert bar", keyPath: \.showTargetAlertBar)
                    toggleRow("Target progress bar", keyPath: \.showTargetProgressBar)
                    toggleRow("Graph legend", keyPath: \.showGraphLegend)
                    toggleRow("Daily history log", keyPath: \.showDailyHistoryLog)
                    toggleRow("Item notes", keyPath: \.showItemNotes)
                }
            }
            .padding(14)
        }
        .glassPopover(cornerRadius: 16)
    }

    private func presetButton(_ title: String, _ preset: ViewLayoutPreferences) -> some View {
        var normalizedCurrent = viewModel.viewLayout
        normalizedCurrent.graphTheme = "System"
        let isSelected = normalizedCurrent == preset
        return Button {
            var next = preset
            next.graphTheme = viewModel.viewLayout.graphTheme
            viewModel.applyLayoutPreset(next)
        } label: {
            Text(title)
                .font(.system(size: 11.5, weight: isSelected ? .semibold : .medium))
                .frame(maxWidth: .infinity)
                .padding(.vertical, 5)
                .background(
                    RoundedRectangle(cornerRadius: 7, style: .continuous)
                        .fill(isSelected ? accent.primary : Color.clear)
                )
                .foregroundStyle(isSelected ? accent.buttonForeground : Color.primary)
                .contentShape(RoundedRectangle(cornerRadius: 7, style: .continuous))
        }
        .buttonStyle(.plain)
    }

    private func graphThemeButton(_ title: String, _ value: String) -> some View {
        let isSelected = ViewLayoutPreferences.normalizeGraphTheme(viewModel.settings.viewLayout.graphTheme) == value
        return Button {
            viewModel.selectGraphTheme(value)
        } label: {
            Text(title)
                .font(.system(size: 11, weight: isSelected ? .semibold : .medium))
                .frame(maxWidth: .infinity)
                .padding(.vertical, 4)
                .background(
                    RoundedRectangle(cornerRadius: 6, style: .continuous)
                        .fill(isSelected ? accent.primary : Color.clear)
                )
                .foregroundStyle(isSelected ? accent.buttonForeground : Color.primary)
                .contentShape(RoundedRectangle(cornerRadius: 6, style: .continuous))
        }
        .buttonStyle(.plain)
    }

    private func toggleRow(_ label: String, keyPath: WritableKeyPath<ViewLayoutPreferences, Bool>) -> some View {
        Toggle(
            isOn: Binding(
                get: { viewModel.settings.viewLayout[keyPath: keyPath] },
                set: { newValue in
                    viewModel.updateSettings { $0.viewLayout[keyPath: keyPath] = newValue }
                }
            )
        ) {
            Text(label)
                .font(.system(size: 12))
        }
        .toggleStyle(.switch)
        .controlSize(.small)
    }
}
