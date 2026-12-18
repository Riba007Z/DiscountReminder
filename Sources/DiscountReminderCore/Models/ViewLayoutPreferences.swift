import Foundation

public struct ViewLayoutPreferences: Codable, Equatable, Hashable, Sendable {
    public var showSidebarFilterBar: Bool
    public var showSidebarPriorityBars: Bool
    public var showBottomTotalFooter: Bool
    public var showPriorityPicker: Bool
    public var showTargetProgressBar: Bool
    public var showItemNotes: Bool
    public var showPriceStatsStrip: Bool
    public var showTargetAlertBar: Bool
    public var showGraphLegend: Bool
    public var showDailyHistoryLog: Bool

    public init(
        showSidebarFilterBar: Bool = true,
        showSidebarPriorityBars: Bool = true,
        showBottomTotalFooter: Bool = true,
        showPriorityPicker: Bool = true,
        showTargetProgressBar: Bool = true,
        showItemNotes: Bool = true,
        showPriceStatsStrip: Bool = true,
        showTargetAlertBar: Bool = true,
        showGraphLegend: Bool = true,
        showDailyHistoryLog: Bool = true
    ) {
        self.showSidebarFilterBar = showSidebarFilterBar
        self.showSidebarPriorityBars = showSidebarPriorityBars
        self.showBottomTotalFooter = showBottomTotalFooter
        self.showPriorityPicker = showPriorityPicker
        self.showTargetProgressBar = showTargetProgressBar
        self.showItemNotes = showItemNotes
        self.showPriceStatsStrip = showPriceStatsStrip
        self.showTargetAlertBar = showTargetAlertBar
        self.showGraphLegend = showGraphLegend
        self.showDailyHistoryLog = showDailyHistoryLog
    }

    enum CodingKeys: String, CodingKey {
        case showSidebarFilterBar = "ShowSidebarFilterBar"
        case showSidebarPriorityBars = "ShowSidebarPriorityBars"
        case showBottomTotalFooter = "ShowBottomTotalFooter"
        case showPriorityPicker = "ShowPriorityPicker"
        case showTargetProgressBar = "ShowTargetProgressBar"
        case showItemNotes = "ShowItemNotes"
        case showPriceStatsStrip = "ShowPriceStatsStrip"
        case showTargetAlertBar = "ShowTargetAlertBar"
        case showGraphLegend = "ShowGraphLegend"
        case showDailyHistoryLog = "ShowDailyHistoryLog"
    }

    public static let minimal = ViewLayoutPreferences(
        showSidebarFilterBar: false,
        showSidebarPriorityBars: false,
        showBottomTotalFooter: false,
        showPriorityPicker: false,
        showTargetProgressBar: false,
        showItemNotes: false,
        showPriceStatsStrip: false,
        showTargetAlertBar: false,
        showGraphLegend: false,
        showDailyHistoryLog: false
    )

    public static let standard = ViewLayoutPreferences(
        showSidebarFilterBar: true,
        showSidebarPriorityBars: false,
        showBottomTotalFooter: true,
        showPriorityPicker: false,
        showTargetProgressBar: true,
        showItemNotes: false,
        showPriceStatsStrip: true,
        showTargetAlertBar: true,
        showGraphLegend: true,
        showDailyHistoryLog: false
    )

    public static let advanced = ViewLayoutPreferences()

    public var activeTierName: String {
        if self == .minimal { return "Minimal" }
        if self == .standard { return "Standard" }
        if self == .advanced { return "Advanced" }
        return "Custom"
    }

    public func toJSON() -> String {
        let encoder = JSONEncoder()
        guard let data = try? encoder.encode(self),
              let string = String(data: data, encoding: .utf8) else {
            return "{}"
        }
        return string
    }

    public static func fromJSON(_ json: String?) -> ViewLayoutPreferences {
        guard let json, !json.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              let data = json.data(using: .utf8) else {
            return .advanced
        }
        if let decoded = try? JSONDecoder().decode(ViewLayoutPreferences.self, from: data) {
            return decoded
        }
        return .advanced
    }
}
