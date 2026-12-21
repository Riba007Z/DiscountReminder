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
    public var showSidebarItemQuickActions: Bool
    public var showPriceGraph: Bool
    public var graphTheme: String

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
        showDailyHistoryLog: Bool = true,
        showSidebarItemQuickActions: Bool = true,
        showPriceGraph: Bool = true,
        graphTheme: String = "System"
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
        self.showSidebarItemQuickActions = showSidebarItemQuickActions
        self.showPriceGraph = showPriceGraph
        self.graphTheme = Self.normalizeGraphTheme(graphTheme)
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
        case showSidebarItemQuickActions = "ShowSidebarItemQuickActions"
        case showPriceGraph = "ShowPriceGraph"
        case graphTheme = "GraphTheme"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.showSidebarFilterBar = try c.decodeIfPresent(Bool.self, forKey: .showSidebarFilterBar) ?? true
        self.showSidebarPriorityBars = try c.decodeIfPresent(Bool.self, forKey: .showSidebarPriorityBars) ?? true
        self.showBottomTotalFooter = try c.decodeIfPresent(Bool.self, forKey: .showBottomTotalFooter) ?? true
        self.showPriorityPicker = try c.decodeIfPresent(Bool.self, forKey: .showPriorityPicker) ?? true
        self.showTargetProgressBar = try c.decodeIfPresent(Bool.self, forKey: .showTargetProgressBar) ?? true
        self.showItemNotes = try c.decodeIfPresent(Bool.self, forKey: .showItemNotes) ?? true
        self.showPriceStatsStrip = try c.decodeIfPresent(Bool.self, forKey: .showPriceStatsStrip) ?? true
        self.showTargetAlertBar = try c.decodeIfPresent(Bool.self, forKey: .showTargetAlertBar) ?? true
        self.showGraphLegend = try c.decodeIfPresent(Bool.self, forKey: .showGraphLegend) ?? true
        self.showDailyHistoryLog = try c.decodeIfPresent(Bool.self, forKey: .showDailyHistoryLog) ?? true
        self.showSidebarItemQuickActions = try c.decodeIfPresent(Bool.self, forKey: .showSidebarItemQuickActions) ?? true
        self.showPriceGraph = try c.decodeIfPresent(Bool.self, forKey: .showPriceGraph) ?? true
        self.graphTheme = Self.normalizeGraphTheme(try c.decodeIfPresent(String.self, forKey: .graphTheme))
    }

    public static func normalizeGraphTheme(_ raw: String?) -> String {
        switch raw?.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() {
        case "dark": return "Dark"
        case "light": return "Light"
        default: return "System"
        }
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
        showDailyHistoryLog: false,
        showSidebarItemQuickActions: false,
        showPriceGraph: true,
        graphTheme: "System"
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
        showDailyHistoryLog: false,
        showSidebarItemQuickActions: false,
        showPriceGraph: true,
        graphTheme: "System"
    )

    public static let advanced = ViewLayoutPreferences()

    public var activeTierName: String {
        var normalized = self
        normalized.graphTheme = "System"
        if normalized == .minimal { return "Minimal" }
        if normalized == .standard { return "Standard" }
        if normalized == .advanced { return "Advanced" }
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
