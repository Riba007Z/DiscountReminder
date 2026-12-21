import AppKit
import DiscountReminderCore
import SwiftUI

// MARK: - Native AppKit Vibrancy Backdrop

public struct VisualEffectBackdrop: NSViewRepresentable {
    public var material: NSVisualEffectView.Material
    public var blendingMode: NSVisualEffectView.BlendingMode
    public var state: NSVisualEffectView.State
    public var appearance: NSAppearance?

    public init(
        material: NSVisualEffectView.Material = .windowBackground,
        blendingMode: NSVisualEffectView.BlendingMode = .behindWindow,
        state: NSVisualEffectView.State = .active,
        appearance: NSAppearance? = nil
    ) {
        self.material = material
        self.blendingMode = blendingMode
        self.state = state
        self.appearance = appearance
    }

    public func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.material = material
        view.blendingMode = blendingMode
        view.state = state
        view.appearance = appearance
        view.isEmphasized = true
        return view
    }

    public func updateNSView(_ nsView: NSVisualEffectView, context: Context) {
        nsView.material = material
        nsView.blendingMode = blendingMode
        nsView.state = state
        if nsView.appearance?.name != appearance?.name {
            nsView.appearance = appearance
        }
    }
}

// MARK: - Exact NSWindow Accessor

public struct WindowAccessor: NSViewRepresentable {
    public let onResolve: (NSWindow) -> Void

    public init(onResolve: @escaping (NSWindow) -> Void) {
        self.onResolve = onResolve
    }

    public func makeNSView(context: Context) -> NSView {
        let view = NSView()
        DispatchQueue.main.async {
            if let window = view.window {
                onResolve(window)
            }
        }
        return view
    }

    public func updateNSView(_ nsView: NSView, context: Context) {
        DispatchQueue.main.async {
            if let window = nsView.window {
                onResolve(window)
            }
        }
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
            let g = Double((rgb & 0x0000FF00) >> 8) / 255.0
            let b = Double(rgb & 0x000000FF) / 255.0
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

    public static func adaptiveBorder(for colorScheme: ColorScheme) -> LinearGradient {
        if colorScheme == .dark {
            return specularBorder
        }
        return LinearGradient(
            colors: [
                Color.black.opacity(0.12),
                Color.black.opacity(0.06),
                Color.black.opacity(0.10)
            ],
            startPoint: .topLeading,
            endPoint: .bottomTrailing
        )
    }

    public static func adaptiveDivider(for colorScheme: ColorScheme) -> Color {
        colorScheme == .dark ? Color.white.opacity(0.10) : Color.black.opacity(0.10)
    }

    public static let windowSheen = LinearGradient(
        colors: [
            Color.white.opacity(0.08),
            Color.clear,
            appleBlue.opacity(0.06)
        ],
        startPoint: .topLeading,
        endPoint: .bottomTrailing
    )

    public static func adaptiveWindowSheen(for colorScheme: ColorScheme) -> LinearGradient {
        if colorScheme == .dark {
            return windowSheen
        }
        return LinearGradient(
            colors: [
                Color.white.opacity(0.45),
                Color.clear,
                appleBlue.opacity(0.04)
            ],
            startPoint: .topLeading,
            endPoint: .bottomTrailing
        )
    }
}

// MARK: - UI Scale Environment & Helper

private struct UIScaleKey: EnvironmentKey {
    static let defaultValue: CGFloat = 1.0
}

public extension EnvironmentValues {
    var uiScale: CGFloat {
        get { self[UIScaleKey.self] }
        set { self[UIScaleKey.self] = newValue }
    }
}

public func scaledControlSize(_ scale: CGFloat) -> ControlSize {
    if scale < 0.94 { return .mini }
    if scale > 1.05 { return .regular }
    return .small
}

public struct ScaledFontModifier: ViewModifier {
    @Environment(\.uiScale) private var uiScale
    let size: CGFloat
    let weight: Font.Weight
    let design: Font.Design

    public func body(content: Content) -> some View {
        content.font(.system(size: max(8, (size * uiScale * 2).rounded() / 2), weight: weight, design: design))
    }
}

public extension View {
    func scaledFont(size: CGFloat, weight: Font.Weight = .regular, design: Font.Design = .default) -> some View {
        modifier(ScaledFontModifier(size: size, weight: weight, design: design))
    }
}

// MARK: - Modifiers & Button Styles

public struct GlassCardModifier: ViewModifier {
    @Environment(\.colorScheme) private var colorScheme
    @Environment(\.uiScale) private var uiScale
    public var cornerRadius: CGFloat
    public var padding: CGFloat

    public init(cornerRadius: CGFloat = 14, padding: CGFloat = 14) {
        self.cornerRadius = cornerRadius
        self.padding = padding
    }

    public func body(content: Content) -> some View {
        let isDark = colorScheme == .dark
        let scaledPadding = padding * uiScale
        let scaledRadius = cornerRadius * min(1.12, max(0.88, uiScale))
        return content
            .padding(scaledPadding)
            .background(
                RoundedRectangle(cornerRadius: scaledRadius, style: .continuous)
                    .fill(isDark ? Color.white.opacity(0.06) : Color.white.opacity(0.72))
                    .overlay(
                        RoundedRectangle(cornerRadius: scaledRadius, style: .continuous)
                            .fill(
                                LinearGradient(
                                    colors: isDark
                                        ? [Color.white.opacity(0.07), Color.white.opacity(0.01)]
                                        : [Color.white.opacity(0.45), Color.black.opacity(0.01)],
                                    startPoint: .top,
                                    endPoint: .bottom
                                )
                            )
                            .allowsHitTesting(false)
                    )
                    .allowsHitTesting(false)
            )
            .overlay(
                RoundedRectangle(cornerRadius: scaledRadius, style: .continuous)
                    .strokeBorder(LiquidGlass.adaptiveBorder(for: colorScheme), lineWidth: isDark ? 1 : 0.85)
                    .allowsHitTesting(false)
            )
    }
}

public struct GlassPopoverModifier: ViewModifier {
    @Environment(\.colorScheme) private var colorScheme
    @Environment(\.uiScale) private var uiScale
    public var cornerRadius: CGFloat

    public init(cornerRadius: CGFloat = 16) {
        self.cornerRadius = cornerRadius
    }

    public func body(content: Content) -> some View {
        let isDark = colorScheme == .dark
        let scaledRadius = cornerRadius * min(1.12, max(0.88, uiScale))
        return content
            .background(
                RoundedRectangle(cornerRadius: scaledRadius, style: .continuous)
                    .fill(.regularMaterial)
                    .allowsHitTesting(false)
            )
            .overlay(
                RoundedRectangle(cornerRadius: scaledRadius, style: .continuous)
                    .strokeBorder(LiquidGlass.adaptiveBorder(for: colorScheme), lineWidth: 1)
                    .allowsHitTesting(false)
            )
            .shadow(color: .black.opacity(isDark ? 0.35 : 0.16), radius: isDark ? 22 : 18, x: 0, y: 10)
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
    @Environment(\.colorScheme) private var colorScheme
    @Environment(\.uiScale) private var uiScale

    public init() {}

    public func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: max(9.5, (12.5 * uiScale * 2).rounded() / 2), weight: .semibold))
            .foregroundStyle(accent.buttonForeground)
            .padding(.horizontal, 13 * uiScale)
            .padding(.vertical, 6 * uiScale)
            .background(
                Capsule()
                    .fill(configuration.isPressed ? accent.primary.opacity(0.85) : accent.primary)
                    .allowsHitTesting(false)
            )
            .overlay(
                Capsule()
                    .strokeBorder(
                        colorScheme == .dark ? Color.white.opacity(0.32) : Color.black.opacity(0.10),
                        lineWidth: 0.75
                    )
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
    @Environment(\.colorScheme) private var colorScheme
    @Environment(\.uiScale) private var uiScale
    public var isActive: Bool

    public init(isActive: Bool = false) {
        self.isActive = isActive
    }

    public func makeBody(configuration: Configuration) -> some View {
        let isDark = colorScheme == .dark
        return configuration.label
            .font(.system(size: max(9.5, (12 * uiScale * 2).rounded() / 2), weight: .medium))
            .padding(.horizontal, 10 * uiScale)
            .padding(.vertical, 5 * uiScale)
            .background(
                Capsule()
                    .fill(
                        isActive
                            ? accent.soft
                            : Color.primary.opacity(configuration.isPressed ? 0.14 : (isDark ? 0.08 : 0.06))
                    )
                    .allowsHitTesting(false)
            )
            .overlay(
                Capsule()
                    .strokeBorder(
                        isActive
                            ? accent.primary.opacity(0.55)
                            : (isDark ? Color.white.opacity(0.18) : Color.black.opacity(0.12)),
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
