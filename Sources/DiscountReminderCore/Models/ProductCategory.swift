import Foundation

public enum ProductCategory: String, CaseIterable, Codable, Sendable, Identifiable {
    case all = "All"
    case tech = "Tech"
    case sports = "Sports"
    case audio = "Audio"
    case gaming = "Gaming"
    case home = "Home"
    case fashion = "Fashion"

    public var id: String { rawValue }

    public var displayName: String { rawValue }

    public var sfSymbol: String {
        switch self {
        case .all: return "square.grid.2x2"
        case .tech: return "laptopcomputer"
        case .sports: return "figure.run"
        case .audio: return "headphones"
        case .gaming: return "gamecontroller"
        case .home: return "house"
        case .fashion: return "tshirt"
        }
    }

    public static func parse(_ raw: String?) -> ProductCategory {
        guard let trimmed = raw?.trimmingCharacters(in: .whitespacesAndNewlines), !trimmed.isEmpty else {
            return .all
        }
        return allCases.first { $0.rawValue.caseInsensitiveCompare(trimmed) == .orderedSame } ?? .all
    }
}
