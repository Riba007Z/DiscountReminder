import Foundation

public enum AppThemePreference: String, CaseIterable, Codable, Sendable, Identifiable {
    case system = "System"
    case dark = "Dark"
    case light = "Light"

    public var id: String { rawValue }
    public var displayName: String { rawValue }

    public static func parse(_ raw: String?) -> AppThemePreference {
        guard let raw, let found = allCases.first(where: { $0.rawValue.caseInsensitiveCompare(raw) == .orderedSame }) else {
            return .system
        }
        return found
    }
}

public enum AccentPalette: String, CaseIterable, Codable, Sendable, Identifiable {
    case emeraldTeal = "EmeraldTeal"
    case obsidianEmerald = "ObsidianEmerald"
    case sunsetCoral = "SunsetCoral"
    case royalBlue = "RoyalBlue"
    case electricViolet = "ElectricViolet"
    case amberGold = "AmberGold"
    case monoDark = "MonoDark"
    case monoLight = "MonoLight"

    public var id: String { rawValue }

    public static func parse(_ raw: String?) -> AccentPalette {
        guard let raw, let found = allCases.first(where: { $0.rawValue.caseInsensitiveCompare(raw) == .orderedSame }) else {
            return .emeraldTeal
        }
        return found
    }
}

public struct AppSettings: Codable, Equatable, Sendable {
    public var checkIntervalHours: Int
    public var theme: AppThemePreference
    public var historicalLowOnly: Bool
    public var regionCode: String
    public var manualBrowserCapture: Bool
    public var maxResultsCount: Int
    public var sortOption: WishlistSortOption
    public var minDropPercent: Int
    public var widgetWidth: Int
    public var widgetHeight: Int
    public var permanentFullScreen: Bool
    public var displayCurrency: String
    public var uiScaleLevel: Int
    public var chartHeight: Int
    public var sidebarWidth: Int
    public var viewLayout: ViewLayoutPreferences
    public var launchAtLogin: Bool
    public var accentPalette: AccentPalette
    public var searchVerifiedStoresOnly: Bool

    public init(
        checkIntervalHours: Int = 24,
        theme: AppThemePreference = .system,
        historicalLowOnly: Bool = false,
        regionCode: String = "Auto",
        manualBrowserCapture: Bool = false,
        maxResultsCount: Int = 5,
        sortOption: WishlistSortOption = .recentlyAdded,
        minDropPercent: Int = 0,
        widgetWidth: Int = 900,
        widgetHeight: Int = 600,
        permanentFullScreen: Bool = false,
        displayCurrency: String = "EUR",
        uiScaleLevel: Int = 3,
        chartHeight: Int = 220,
        sidebarWidth: Int = 250,
        viewLayout: ViewLayoutPreferences = .advanced,
        launchAtLogin: Bool = false,
        accentPalette: AccentPalette = .emeraldTeal,
        searchVerifiedStoresOnly: Bool = false
    ) {
        self.checkIntervalHours = checkIntervalHours
        self.theme = theme
        self.historicalLowOnly = historicalLowOnly
        self.regionCode = regionCode
        self.manualBrowserCapture = manualBrowserCapture
        self.maxResultsCount = maxResultsCount
        self.sortOption = sortOption
        self.minDropPercent = minDropPercent
        self.widgetWidth = widgetWidth
        self.widgetHeight = widgetHeight
        self.permanentFullScreen = permanentFullScreen
        self.displayCurrency = displayCurrency
        self.uiScaleLevel = uiScaleLevel
        self.chartHeight = chartHeight
        self.sidebarWidth = sidebarWidth
        self.viewLayout = viewLayout
        self.launchAtLogin = launchAtLogin
        self.accentPalette = accentPalette
        self.searchVerifiedStoresOnly = searchVerifiedStoresOnly
    }

    public static let `default` = AppSettings()

    public var uiScaleFactor: Double {
        switch uiScaleLevel {
        case 1: return 0.85
        case 2: return 0.92
        case 4: return 1.08
        case 5: return 1.16
        default: return 1.0
        }
    }
}
