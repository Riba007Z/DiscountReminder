import AppKit
import DiscountReminderCore
import SwiftUI

// MARK: - Native AppKit Vibrancy Backdrop

public struct VisualEffectBackdrop: NSViewRepresentable {
    public var material: NSVisualEffectView.Material
    public var blendingMode: NSVisualEffectView.BlendingMode
    public var state: NSVisualEffectView.State

    public init(
        material: NSVisualEffectView.Material = .hudWindow,
        blendingMode: NSVisualEffectView.BlendingMode = .behindWindow,
        state: NSVisualEffectView.State = .active
    ) {
        self.material = material
        self.blendingMode = blendingMode
        self.state = state
    }

    public func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.material = material
        view.blendingMode = blendingMode
        view.state = state
        view.isEmphasized = true
        return view
    }

    public func updateNSView(_ nsView: NSVisualEffectView, context: Context) {
        nsView.material = material
        nsView.blendingMode = blendingMode
        nsView.state = state
    }
}

// MARK: - Color Hex Helper

public extension Color {
    init(hex: String) {
        var cleaned = hex.trimmingCharacters(in: .whitespacesAndNewlines)
        if cleaned.hasPrefix("#") { cleaned.removeFirst() }
        var rgb: UInt64 = 0
        Scanner(string: cleaned).scanHexInt64(&rgb)
        if cleaned.count == 8 {
            let a = Double((rgb & 0xFF000000) >> 24) / 255.0
            let r = Double((rgb & 0x00FF0000) >> 16) / 255.0
            let g = Double((rgb & 0x0000FF00) >> 8) / 255.0
            let b = Double(rgb & 0x000000FF) / 255.0
            self.init(.sRGB, red: r, green: g, blue: b, opacity: a)
        } else {
            let r = Double((rgb & 0xFF0000) >> 16) / 255.0
            let g = Double((rgb & 0x00FF00) >> 8) / 255.0
            let b = Double(rgb & 0x0000FF) / 255.0
            self.init(.sRGB, red: r, green: g, blue: b, opacity: 1.0)
        }
    }
}

// MARK: - macOS Sequoia / Liquid Glass Palette

public enum LiquidGlass {
    public static let appleBlue = Color(hex: "#0A84FF")
    public static let appleBlueHover = Color(hex: "#339BFF")
    public static let appleGreen = Color(hex: "#30D158")
    public static let appleAmber = Color(hex: "#FF9F0A")
    public static let appleRed = Color(hex: "#FF453A")
    public static let applePurple = Color(hex: "#BF5AF2")

    public static let specularBorder = LinearGradient(
        colors: [
            Color.white.opacity(0.32),
            Color.white.opacity(0.10),
            Color.white.opacity(0.18)
        ],
        startPoint: .topLeading,
        endPoint: .bottomTrailing
    )

    public static let windowSheen = LinearGradient(
        colors: [
            Color.white.opacity(0.08),
            Color.clear,
            appleBlue.opacity(0.06)
        ],
        startPoint: .topLeading,
        endPoint: .bottomTrailing
    )
}

// MARK: - Modifiers & Button Styles

public struct GlassCardModifier: ViewModifier {
    public var cornerRadius: CGFloat
    public var padding: CGFloat

    public init(cornerRadius: CGFloat = 14, padding: CGFloat = 14) {
        self.cornerRadius = cornerRadius
        self.padding = padding
    }

    public func body(content: Content) -> some View {
        content
            .padding(padding)
            .background(
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .fill(.thinMaterial)
                    .overlay(
                        RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                            .fill(
                                LinearGradient(
                                    colors: [Color.white.opacity(0.10), Color.white.opacity(0.02)],
                                    startPoint: .top,
                                    endPoint: .bottom
                                )
                            )
                            .allowsHitTesting(false)
                    )
                    .allowsHitTesting(false)
            )
            .overlay(
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .strokeBorder(LiquidGlass.specularBorder, lineWidth: 1)
                    .allowsHitTesting(false)
            )
    }
}

public struct GlassPopoverModifier: ViewModifier {
    public var cornerRadius: CGFloat

    public init(cornerRadius: CGFloat = 16) {
        self.cornerRadius = cornerRadius
    }

    public func body(content: Content) -> some View {
        content
            .background(
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .fill(.regularMaterial)
                    .allowsHitTesting(false)
            )
            .overlay(
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .strokeBorder(LiquidGlass.specularBorder, lineWidth: 1)
                    .allowsHitTesting(false)
            )
            .shadow(color: .black.opacity(0.35), radius: 22, x: 0, y: 10)
    }
}

public extension View {
    func glassCard(cornerRadius: CGFloat = 14, padding: CGFloat = 14) -> some View {
        modifier(GlassCardModifier(cornerRadius: cornerRadius, padding: padding))
    }

    func glassPopover(cornerRadius: CGFloat = 16) -> some View {
        modifier(GlassPopoverModifier(cornerRadius: cornerRadius))
    }
}

private struct AccentPaletteInfoKey: EnvironmentKey {
    static let defaultValue: AccentPaletteInfo = AccentPaletteCatalog.get(.emeraldTeal)
}

public extension EnvironmentValues {
    var accentPalette: AccentPaletteInfo {
        get { self[AccentPaletteInfoKey.self] }
        set { self[AccentPaletteInfoKey.self] = newValue }
    }
}

public struct ApplePrimaryPillButtonStyle: ButtonStyle {
    @Environment(\.accentPalette) private var accent
    @Environment(\.isEnabled) private var isEnabled

    public init() {}

    public func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 12.5, weight: .semibold))
            .foregroundStyle(accent.buttonForeground)
            .padding(.horizontal, 13)
            .padding(.vertical, 6)
            .background(
                Capsule()
                    .fill(configuration.isPressed ? accent.primary.opacity(0.85) : accent.primary)
                    .allowsHitTesting(false)
            )
            .overlay(
                Capsule()
                    .strokeBorder(Color.white.opacity(0.32), lineWidth: 0.75)
                    .allowsHitTesting(false)
            )
            .contentShape(Capsule())
            .opacity(isEnabled ? 1.0 : 0.45)
            .scaleEffect(configuration.isPressed ? 0.97 : 1.0)
            .animation(.easeOut(duration: 0.12), value: configuration.isPressed)
    }
}

public struct AppleGlassButtonStyle: ButtonStyle {
    @Environment(\.accentPalette) private var accent
    @Environment(\.isEnabled) private var isEnabled
    public var isActive: Bool

    public init(isActive: Bool = false) {
        self.isActive = isActive
    }

    public func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 12, weight: .medium))
            .padding(.horizontal, 10)
            .padding(.vertical, 5)
            .background(
                Capsule()
                    .fill(
                        isActive
                            ? accent.soft
                            : Color.primary.opacity(configuration.isPressed ? 0.14 : 0.08)
                    )
                    .allowsHitTesting(false)
            )
            .overlay(
                Capsule()
                    .strokeBorder(
                        isActive ? accent.primary.opacity(0.55) : Color.white.opacity(0.18),
                        lineWidth: 0.75
                    )
                    .allowsHitTesting(false)
            )
            .foregroundStyle(isActive ? accent.primary : Color.primary)
            .contentShape(Capsule())
            .opacity(isEnabled ? 1.0 : 0.45)
            .scaleEffect(configuration.isPressed ? 0.97 : 1.0)
            .animation(.easeOut(duration: 0.12), value: configuration.isPressed)
    }
}
