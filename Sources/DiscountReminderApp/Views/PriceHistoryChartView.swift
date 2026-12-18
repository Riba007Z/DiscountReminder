import Charts
import DiscountReminderCore
import SwiftUI

private final class ChartInteractionState: ObservableObject {
    @Published var selectedDate: Date?
    @Published var zoomFactor: Double = 1.0
}

public struct PriceHistoryChartView: View {
    @ObservedObject var viewModel: DashboardViewModel
    let item: TrackedItem

    @StateObject private var interaction = ChartInteractionState()

    public init(viewModel: DashboardViewModel, item: TrackedItem) {
        self.viewModel = viewModel
        self.item = item
    }

    private struct ChartSeriesPoint: Identifiable {
        let id: String
        let seriesName: String
        let date: Date
        let dateLabel: String
        let price: Double
        let colorHex: String
    }

    private var primaryPoints: [ChartSeriesPoint] {
        viewModel.filteredChartHistory.map { pt in
            ChartSeriesPoint(
                id: "main-\(pt.recordedDate)",
                seriesName: item.shopId,
                date: pt.date,
                dateLabel: pt.recordedDate,
                price: Double(pt.priceCents) / 100.0,
                colorHex: "#0A84FF"
            )
        }
    }

    private var extraSourcePoints: [ChartSeriesPoint] {
        var result: [ChartSeriesPoint] = []
        for src in viewModel.selectedSources {
            let history = viewModel.selectedSourceHistory[src.id] ?? []
            for pt in history {
                let converted = CurrencyFormatter.convertCents(pt.priceCents, from: src.currency, to: item.currency)
                result.append(ChartSeriesPoint(
                    id: "src-\(src.id)-\(pt.recordedDate)",
                    seriesName: src.sourceName,
                    date: pt.date,
                    dateLabel: pt.recordedDate,
                    price: Double(converted) / 100.0,
                    colorHex: src.colorHex
                ))
            }
        }
        return result
    }

    private var yDomain: ClosedRange<Double> {
        var prices = primaryPoints.map(\.price) + extraSourcePoints.map(\.price)
        if let target = item.targetPriceCents, target > 0 {
            prices.append(Double(target) / 100.0)
        }
        guard let minP = prices.min(), let maxP = prices.max() else {
            return 0...100
        }
        let span = max(maxP - minP, maxP * 0.08, 1.0)
        let zoomedSpan = span / interaction.zoomFactor
        let mid = (minP + maxP) / 2.0
        let low = max(0, mid - zoomedSpan * 0.65)
        let high = mid + zoomedSpan * 0.65
        return low...max(low + 1.0, high)
    }

    private var hoveredPoint: ChartSeriesPoint? {
        guard let selectedDate = interaction.selectedDate else { return nil }
        return primaryPoints.min(by: {
            abs($0.date.timeIntervalSince(selectedDate)) < abs($1.date.timeIntervalSince(selectedDate))
        })
    }

    public var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 8) {
                Text("Price History")
                    .font(.system(size: 13.5, weight: .semibold))

                Spacer()

                // Timeframe Segmented Pills
                HStack(spacing: 2) {
                    ForEach(ChartRange.allCases) { range in
                        Button {
                            viewModel.chartRange = range
                        } label: {
                            Text(range.rawValue)
                                .font(.system(size: 11, weight: viewModel.chartRange == range ? .semibold : .medium))
                                .padding(.horizontal, 8)
                                .padding(.vertical, 3)
                                .background(
                                    Capsule().fill(viewModel.chartRange == range ? LiquidGlass.appleBlue : Color.clear)
                                )
                                .foregroundStyle(viewModel.chartRange == range ? Color.white : Color.secondary)
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(2)
                .background(Capsule().fill(Color.primary.opacity(0.08)))

                // Zoom Controls
                HStack(spacing: 4) {
                    Button {
                        interaction.zoomFactor = max(1.0, interaction.zoomFactor - 0.5)
                    } label: {
                        Image(systemName: "minus.magnifyingglass")
                            .font(.system(size: 11))
                    }
                    .buttonStyle(.plain)
                    .disabled(interaction.zoomFactor <= 1.0)

                    Button {
                        interaction.zoomFactor = min(4.0, interaction.zoomFactor + 0.5)
                    } label: {
                        Image(systemName: "plus.magnifyingglass")
                            .font(.system(size: 11))
                    }
                    .buttonStyle(.plain)
                    .disabled(interaction.zoomFactor >= 4.0)

                    if interaction.zoomFactor > 1.0 {
                        Button("Reset") { interaction.zoomFactor = 1.0 }
                            .font(.system(size: 10.5))
                            .buttonStyle(.plain)
                            .foregroundStyle(LiquidGlass.appleBlue)
                    }
                }
                .padding(.horizontal, 7)
                .padding(.vertical, 4)
                .background(Capsule().fill(Color.primary.opacity(0.08)))
            }

            if primaryPoints.isEmpty {
                VStack(spacing: 6) {
                    Image(systemName: "chart.xyaxis.line")
                        .font(.system(size: 26))
                        .foregroundStyle(.tertiary)
                    Text("Price history chart appears after the first price check.")
                        .font(.system(size: 12))
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity)
                .frame(height: CGFloat(viewModel.settings.chartHeight))
            } else {
                ZStack(alignment: .topLeading) {
                    Chart {
                        // Primary Area + Line
                        ForEach(primaryPoints) { pt in
                            AreaMark(
                                x: .value("Date", pt.date),
                                y: .value("Price", pt.price)
                            )
                            .interpolationMethod(.catmullRom)
                            .foregroundStyle(
                                LinearGradient(
                                    colors: [LiquidGlass.appleBlue.opacity(0.28), LiquidGlass.appleBlue.opacity(0.01)],
                                    startPoint: .top,
                                    endPoint: .bottom
                                )
                            )

                            LineMark(
                                x: .value("Date", pt.date),
                                y: .value("Price", pt.price),
                                series: .value("Store", pt.seriesName)
                            )
                            .interpolationMethod(.catmullRom)
                            .lineStyle(StrokeStyle(lineWidth: 2.5))
                            .foregroundStyle(LiquidGlass.appleBlue)

                            if primaryPoints.count <= 24 {
                                PointMark(
                                    x: .value("Date", pt.date),
                                    y: .value("Price", pt.price)
                                )
                                .foregroundStyle(LiquidGlass.appleBlue)
                                .symbolSize(26)
                            }
                        }

                        // Extra comparison sources
                        ForEach(extraSourcePoints) { pt in
                            LineMark(
                                x: .value("Date", pt.date),
                                y: .value("Price", pt.price),
                                series: .value("Store", pt.seriesName)
                            )
                            .interpolationMethod(.catmullRom)
                            .lineStyle(StrokeStyle(lineWidth: 1.8, dash: [4, 3]))
                            .foregroundStyle(Color(hex: pt.colorHex))
                        }

                        // Target Price RuleMark
                        if let target = item.targetPriceCents, target > 0 {
                            RuleMark(y: .value("Target", Double(target) / 100.0))
                                .lineStyle(StrokeStyle(lineWidth: 1.2, dash: [5, 4]))
                                .foregroundStyle(LiquidGlass.appleGreen.opacity(0.85))
                                .annotation(position: .top, alignment: .trailing) {
                                    Text("Target \(item.formattedTargetPrice)")
                                        .font(.system(size: 10, weight: .semibold))
                                        .foregroundStyle(LiquidGlass.appleGreen)
                                        .padding(.horizontal, 5)
                                        .padding(.vertical, 2)
                                        .background(Capsule().fill(Color.black.opacity(0.55)))
                                }
                        }

                        // Historical Low RuleMark
                        if let low = item.lowestPriceCents, low > 0, primaryPoints.count > 1 {
                            RuleMark(y: .value("Low", Double(low) / 100.0))
                                .lineStyle(StrokeStyle(lineWidth: 1.0, dash: [2, 3]))
                                .foregroundStyle(LiquidGlass.appleAmber.opacity(0.75))
                        }

                        // Hover Crosshair
                        if let hovered = hoveredPoint {
                            RuleMark(x: .value("Selected", hovered.date))
                                .lineStyle(StrokeStyle(lineWidth: 1, dash: [3, 3]))
                                .foregroundStyle(Color.white.opacity(0.45))

                            PointMark(
                                x: .value("Selected", hovered.date),
                                y: .value("Price", hovered.price)
                            )
                            .foregroundStyle(.white)
                            .symbolSize(52)
                        }
                    }
                    .chartYScale(domain: yDomain)
                    .chartYAxis {
                        AxisMarks(position: .leading) { value in
                            AxisGridLine().foregroundStyle(Color.white.opacity(0.08))
                            AxisValueLabel {
                                if let doubleVal = value.as(Double.self) {
                                    Text(CurrencyFormatter.formatCents(Int((doubleVal * 100).rounded()), currency: item.currency))
                                        .font(.system(size: 10))
                                        .foregroundStyle(.secondary)
                                }
                            }
                        }
                    }
                    .chartXAxis {
                        AxisMarks { value in
                            AxisGridLine().foregroundStyle(Color.white.opacity(0.05))
                            AxisValueLabel {
                                if let d = value.as(Date.self) {
                                    Text(d, format: .dateTime.month(.abbreviated).day())
                                        .font(.system(size: 10))
                                        .foregroundStyle(.secondary)
                                }
                            }
                        }
                    }
                    .chartOverlay { proxy in
                        GeometryReader { geo in
                            Rectangle()
                                .fill(Color.clear)
                                .contentShape(Rectangle())
                                .onContinuousHover { phase in
                                    switch phase {
                                    case .active(let location):
                                        guard let plotFrame = proxy.plotFrame else { return }
                                        let frame = geo[plotFrame]
                                        let x = location.x - frame.origin.x
                                        if let date: Date = proxy.value(atX: x) {
                                            interaction.selectedDate = date
                                        }
                                    case .ended:
                                        interaction.selectedDate = nil
                                    }
                                }
                        }
                    }
                    .frame(height: CGFloat(viewModel.settings.chartHeight))

                    if let hovered = hoveredPoint {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(hovered.dateLabel)
                                .font(.system(size: 10, design: .monospaced))
                                .foregroundStyle(.secondary)
                            Text(CurrencyFormatter.formatCents(Int((hovered.price * 100).rounded()), currency: item.currency))
                                .font(.system(size: 13, weight: .bold, design: .rounded))
                        }
                        .padding(.horizontal, 9)
                        .padding(.vertical, 5)
                        .glassPopover(cornerRadius: 9)
                        .padding(8)
                    }
                }
            }

            if viewModel.viewLayout.showGraphLegend {
                HStack(spacing: 12) {
                    legendChip(item.shopId, color: LiquidGlass.appleBlue)
                    if item.hasTargetPrice {
                        legendChip("Target", color: LiquidGlass.appleGreen)
                    }
                    if item.lowestPriceCents != nil {
                        legendChip("Lowest", color: LiquidGlass.appleAmber)
                    }
                    ForEach(viewModel.selectedSources) { src in
                        legendChip(src.sourceName, color: Color(hex: src.colorHex))
                    }
                    Spacer()
                }
            }
        }
        .glassCard(cornerRadius: 15, padding: 14)
    }

    private func legendChip(_ title: String, color: Color) -> some View {
        HStack(spacing: 4) {
            Circle()
                .fill(color)
                .frame(width: 7, height: 7)
            Text(title)
                .font(.system(size: 10.5))
                .foregroundStyle(.secondary)
        }
    }
}
