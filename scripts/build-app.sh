#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
cd "$ROOT_DIR"

UNIVERSAL=false
CREATE_DMG=false

for arg in "$@"; do
    case "$arg" in
        --universal) UNIVERSAL=true ;;
        --dmg) CREATE_DMG=true ;;
        *)
            echo "Unknown option: $arg" >&2
            echo "Usage: $0 [--universal] [--dmg]" >&2
            exit 1
            ;;
    esac
done

APP_NAME="DiscountReminder"
DIST_DIR="$ROOT_DIR/dist"
APP_BUNDLE="$DIST_DIR/$APP_NAME.app"
CONTENTS_DIR="$APP_BUNDLE/Contents"
MACOS_DIR="$CONTENTS_DIR/MacOS"
RESOURCES_DIR="$CONTENTS_DIR/Resources"

echo "==> Building $APP_NAME (release)..."
if [[ "$UNIVERSAL" == true ]]; then
    swift build -c release --arch arm64 --arch x86_64
    BIN_PATH="$ROOT_DIR/.build/apple/Products/Release/$APP_NAME"
else
    swift build -c release
    BIN_PATH="$(swift build -c release --show-bin-path)/$APP_NAME"
fi

if [[ ! -f "$BIN_PATH" ]]; then
    echo "Error: Built executable not found at $BIN_PATH" >&2
    exit 1
fi

echo "==> Assembling $APP_BUNDLE..."
rm -rf "$APP_BUNDLE"
mkdir -p "$MACOS_DIR" "$RESOURCES_DIR"
cp "$BIN_PATH" "$MACOS_DIR/$APP_NAME"
chmod +x "$MACOS_DIR/$APP_NAME"
cp "$ROOT_DIR/Packaging/Info.plist" "$CONTENTS_DIR/Info.plist"

BIN_DIR="$(dirname "$BIN_PATH")"
shopt -s nullglob
for bundle in "$BIN_DIR"/*.bundle; do
    if [[ -d "$bundle" ]]; then
        bundle_name="$(basename "$bundle")"
        echo "==> Copying resource bundle $bundle_name..."
        cp -R "$bundle" "$RESOURCES_DIR/$bundle_name"
    fi
done
shopt -u nullglob

# Generate AppIcon.icns on macOS, preferring the WishPal emerald_teal.png asset via sips
ICON_SRC="$ROOT_DIR/Sources/DiscountReminderApp/Resources/Themes/emerald_teal.png"
if command -v iconutil >/dev/null 2>&1 && [[ "$(uname -s)" == "Darwin" ]]; then
    echo "==> Generating AppIcon.icns..."
    ICONSET_DIR="$DIST_DIR/AppIcon.iconset"
    rm -rf "$ICONSET_DIR"
    mkdir -p "$ICONSET_DIR"
    ICON_READY=false

    if [[ -f "$ICON_SRC" ]] && command -v sips >/dev/null 2>&1; then
        ICON_READY=true
        for spec in \
            "icon_16x16.png:16" \
            "icon_16x16@2x.png:32" \
            "icon_32x32.png:32" \
            "icon_32x32@2x.png:64" \
            "icon_128x128.png:128" \
            "icon_128x128@2x.png:256" \
            "icon_256x256.png:256" \
            "icon_256x256@2x.png:512" \
            "icon_512x512.png:512" \
            "icon_512x512@2x.png:1024"
        do
            icon_name="${spec%%:*}"
            icon_size="${spec##*:}"
            if ! sips -s format png -z "$icon_size" "$icon_size" "$ICON_SRC" --out "$ICONSET_DIR/$icon_name" >/dev/null 2>&1; then
                ICON_READY=false
                break
            fi
        done
    fi

    if [[ "$ICON_READY" != true ]] && command -v swift >/dev/null 2>&1; then
        rm -rf "$ICONSET_DIR"
        mkdir -p "$ICONSET_DIR"
        swift - "$ICONSET_DIR" <<'SWIFT'
import AppKit
import Foundation

let outDir = URL(fileURLWithPath: CommandLine.arguments[1])
let specs: [(String, CGFloat)] = [
    ("icon_16x16.png", 16),
    ("icon_16x16@2x.png", 32),
    ("icon_32x32.png", 32),
    ("icon_32x32@2x.png", 64),
    ("icon_128x128.png", 128),
    ("icon_128x128@2x.png", 256),
    ("icon_256x256.png", 256),
    ("icon_256x256@2x.png", 512),
    ("icon_512x512.png", 512),
    ("icon_512x512@2x.png", 1024),
]

for (name, size) in specs {
    let image = NSImage(size: NSSize(width: size, height: size))
    image.lockFocus()
    let rect = NSRect(x: 0, y: 0, width: size, height: size)
    let inset = size * 0.08
    let cardRect = rect.insetBy(dx: inset, dy: inset)
    let radius = size * 0.22
    let path = NSBezierPath(roundedRect: cardRect, xRadius: radius, yRadius: radius)

    let gradient = NSGradient(colors: [
        NSColor(calibratedRed: 0.04, green: 0.52, blue: 1.0, alpha: 1.0),
        NSColor(calibratedRed: 0.12, green: 0.78, blue: 0.50, alpha: 1.0)
    ])!
    gradient.draw(in: path, angle: -45)

    // Subtle specular rim
    NSColor.white.withAlphaComponent(0.45).setStroke()
    path.lineWidth = max(1, size * 0.02)
    path.stroke()

    if let symbol = NSImage(systemSymbolName: "tag.fill", accessibilityDescription: nil) {
        let cfg = NSImage.SymbolConfiguration(pointSize: size * 0.44, weight: .bold)
            .applying(.init(paletteColors: [.white]))
        if let styled = symbol.withSymbolConfiguration(cfg) {
            let symSize = styled.size
            let dest = NSRect(
                x: (size - symSize.width) / 2,
                y: (size - symSize.height) / 2,
                width: symSize.width,
                height: symSize.height
            )
            styled.draw(in: dest)
        }
    }
    image.unlockFocus()

    if let tiff = image.tiffRepresentation,
       let rep = NSBitmapImageRep(data: tiff),
       let png = rep.representation(using: .png, properties: [:]) {
        try png.write(to: outDir.appendingPathComponent(name))
    }
}
SWIFT
        ICON_READY=true
    fi

    if [[ "$ICON_READY" == true ]]; then
        iconutil -c icns "$ICONSET_DIR" -o "$RESOURCES_DIR/AppIcon.icns" || true
    fi
    rm -rf "$ICONSET_DIR"
fi

if command -v codesign >/dev/null 2>&1; then
    echo "==> Ad-hoc signing $APP_BUNDLE..."
    codesign --force --deep --sign - "$APP_BUNDLE"
fi

echo "==> Done: $APP_BUNDLE"

if [[ "$CREATE_DMG" == true ]]; then
    if ! command -v hdiutil >/dev/null 2>&1; then
        echo "Warning: hdiutil not found (macOS required for DMG creation)." >&2
        exit 0
    fi
    DMG_PATH="$DIST_DIR/$APP_NAME-macOS.dmg"
    STAGE_DIR="$DIST_DIR/dmg-stage"
    rm -rf "$STAGE_DIR" "$DMG_PATH"
    mkdir -p "$STAGE_DIR"
    cp -R "$APP_BUNDLE" "$STAGE_DIR/"
    ln -s /Applications "$STAGE_DIR/Applications"
    echo "==> Creating DMG at $DMG_PATH..."
    hdiutil create -volname "$APP_NAME" -srcfolder "$STAGE_DIR" -ov -format UDZO "$DMG_PATH"
    rm -rf "$STAGE_DIR"
    echo "==> Done: $DMG_PATH"
fi
