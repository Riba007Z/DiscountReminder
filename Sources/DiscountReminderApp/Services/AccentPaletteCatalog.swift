import AppKit
import DiscountReminderCore
import SwiftUI

public struct AccentPaletteInfo: Identifiable, Sendable {
    public var id: String { palette.rawValue }
    public let palette: AccentPalette
    public let name: String
    public let assetKey: String
    public let primaryHex: String
    public let secondaryHex: String
    public let softHex: String
    public let buttonForegroundHex: String

    public init(
        palette: AccentPalette,
        name: String,
        assetKey: String,
        primaryHex: String,
        secondaryHex: String,
        softHex: String,
        buttonForegroundHex: String
    ) {
        self.palette = palette
        self.name = name
        self.assetKey = assetKey
        self.primaryHex = primaryHex
        self.secondaryHex = secondaryHex
        self.softHex = softHex
        self.buttonForegroundHex = buttonForegroundHex
    }

    public var primary: Color { Color(hex: primaryHex) }
    public var secondary: Color { Color(hex: secondaryHex) }
    public var soft: Color { Color(hex: softHex) }
    public var buttonForeground: Color { Color(hex: buttonForegroundHex) }

    public var headerGlow: LinearGradient {
        LinearGradient(
            colors: [
                primary.opacity(0.16),
                secondary.opacity(0.05),
                Color.clear
            ],
            startPoint: .topLeading,
            endPoint: .bottomTrailing
        )
    }
}

private final class LogoImageCache: @unchecked Sendable {
    static let shared = LogoImageCache()

    private let lock = NSLock()
    private var images: [String: NSImage] = [:]
    private var missingKeys: Set<String> = []

    func image(forAssetKey assetKey: String, loader: () -> NSImage?) -> NSImage? {
        lock.lock()
        if let cached = images[assetKey] {
            lock.unlock()
            return cached
        }
        if missingKeys.contains(assetKey) {
            lock.unlock()
            return nil
        }
        lock.unlock()

        let loaded = loader()

        lock.lock()
        if let loaded {
            images[assetKey] = loaded
        } else {
            missingKeys.insert(assetKey)
        }
        lock.unlock()
        return loaded
    }
}

public enum AccentPaletteCatalog {
    private static let resourceBundleName = "DiscountReminder_DiscountReminderApp.bundle"

    public static let all: [AccentPaletteInfo] = [
        AccentPaletteInfo(
            palette: .emeraldTeal,
            name: "Emerald Teal",
            assetKey: "emerald_teal",
            primaryHex: "#10B981",
            secondaryHex: "#0EA5E9",
            softHex: "#2410B981",
            buttonForegroundHex: "#FFFFFF"
        ),
        AccentPaletteInfo(
            palette: .obsidianEmerald,
            name: "Obsidian Emerald",
            assetKey: "obsidian_emerald",
            primaryHex: "#16C987",
            secondaryHex: "#0BA86E",
            softHex: "#2416C987",
            buttonForegroundHex: "#0C1218"
        ),
        AccentPaletteInfo(
            palette: .sunsetCoral,
            name: "Sunset Coral",
            assetKey: "sunset_coral",
            primaryHex: "#FF764E",
            secondaryHex: "#FF9F43",
            softHex: "#26FF764E",
            buttonForegroundHex: "#FFFFFF"
        ),
        AccentPaletteInfo(
            palette: .royalBlue,
            name: "Royal Blue",
            assetKey: "royal_blue",
            primaryHex: "#3898FF",
            secondaryHex: "#06B6D4",
            softHex: "#263898FF",
            buttonForegroundHex: "#FFFFFF"
        ),
        AccentPaletteInfo(
            palette: .electricViolet,
            name: "Electric Violet",
            assetKey: "electric_violet",
            primaryHex: "#A855F7",
            secondaryHex: "#EC4899",
            softHex: "#26A855F7",
            buttonForegroundHex: "#FFFFFF"
        ),
        AccentPaletteInfo(
            palette: .amberGold,
            name: "Amber Gold",
            assetKey: "amber_gold",
            primaryHex: "#F59E0B",
            secondaryHex: "#EF4444",
            softHex: "#26F59E0B",
            buttonForegroundHex: "#140E08"
        ),
        AccentPaletteInfo(
            palette: .monoDark,
            name: "Mono Black",
            assetKey: "mono_dark",
            primaryHex: "#F0F0F4",
            secondaryHex: "#A1A1AA",
            softHex: "#26FFFFFF",
            buttonForegroundHex: "#0F0F12"
        ),
        AccentPaletteInfo(
            palette: .monoLight,
            name: "Mono White",
            assetKey: "mono_light",
            primaryHex: "#E4E4EA",
            secondaryHex: "#A1A1AA",
            softHex: "#24FFFFFF",
            buttonForegroundHex: "#0F0F12"
        )
    ]

    public static func get(_ palette: AccentPalette) -> AccentPaletteInfo {
        all.first(where: { $0.palette == palette }) ?? all[0]
    }

    public static func logoImage(for palette: AccentPalette) -> NSImage? {
        let assetKey = get(palette).assetKey
        return LogoImageCache.shared.image(forAssetKey: assetKey) {
            guard let url = resolveThemePNGURL(assetKey: assetKey) else {
                return nil
            }
            return NSImage(contentsOf: url)
        }
    }

    private static func resolveThemePNGURL(assetKey: String) -> URL? {
        let fm = FileManager.default
        let relativePNG = "Themes/\(assetKey).png"

        // Never invoke SwiftPM's Bundle.module unconditionally because it calls fatalError
        // if a relocated .app bundle does not place the resource bundle where SwiftPM expects.
        var candidateBundleURLs: [URL] = []
        if let resourceURL = Bundle.main.resourceURL {
            candidateBundleURLs.append(resourceURL.appendingPathComponent(resourceBundleName))
        }
        candidateBundleURLs.append(Bundle.main.bundleURL.appendingPathComponent(resourceBundleName))
        if let execDir = Bundle.main.executableURL?.deletingLastPathComponent() {
            candidateBundleURLs.append(execDir.appendingPathComponent(resourceBundleName))
        }

        for bundleURL in candidateBundleURLs {
            if let bundle = Bundle(url: bundleURL),
               let url = bundle.url(forResource: assetKey, withExtension: "png", subdirectory: "Themes"),
               fm.fileExists(atPath: url.path) {
                return url
            }

            let flatURL = bundleURL.appendingPathComponent(relativePNG)
            if fm.fileExists(atPath: flatURL.path) {
                return flatURL
            }

            let nestedURL = bundleURL.appendingPathComponent("Contents/Resources/\(relativePNG)")
            if fm.fileExists(atPath: nestedURL.path) {
                return nestedURL
            }
        }

        if let directURL = Bundle.main.url(forResource: assetKey, withExtension: "png", subdirectory: "Themes"),
           fm.fileExists(atPath: directURL.path) {
            return directURL
        }

        if let mainThemesURL = Bundle.main.resourceURL?.appendingPathComponent(relativePNG),
           fm.fileExists(atPath: mainThemesURL.path) {
            return mainThemesURL
        }

        for bundle in Bundle.allBundles {
            if let url = bundle.url(forResource: assetKey, withExtension: "png", subdirectory: "Themes"),
               fm.fileExists(atPath: url.path) {
                return url
            }
        }

        return nil
    }
}

public struct WishPalLogoView: View {
    public let palette: AccentPalette
    public var size: CGFloat

    public init(palette: AccentPalette = .emeraldTeal, size: CGFloat = 28) {
        self.palette = palette
        self.size = size
    }

    public var body: some View {
        let info = AccentPaletteCatalog.get(palette)
        let cornerRadius = max(5, size * 0.22)

        Group {
            if let image = AccentPaletteCatalog.logoImage(for: palette) {
                Image(nsImage: image)
                    .resizable()
                    .interpolation(.high)
                    .aspectRatio(contentMode: .fit)
                    .frame(width: size, height: size)
                    .clipShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
            } else {
                ZStack {
                    RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                        .fill(
                            LinearGradient(
                                colors: [info.primary, info.secondary],
                                startPoint: .topLeading,
                                endPoint: .bottomTrailing
                            )
                        )
                    Image(systemName: "tag.fill")
                        .font(.system(size: size * 0.48, weight: .bold))
                        .foregroundStyle(info.buttonForeground)
                }
                .frame(width: size, height: size)
                .overlay(
                    RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                        .strokeBorder(Color.white.opacity(0.28), lineWidth: 0.75)
                )
            }
        }
        .accessibilityLabel("WishPal Logo")
    }
}
