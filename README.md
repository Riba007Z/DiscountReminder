# DiscountReminder for macOS

A native **Swift / SwiftUI** macOS menu bar & desktop price tracker with a **macOS Sequoia Liquid Glass** aesthetic (`apple` branch).

> **Branch note:** This `apple` branch contains the native macOS Swift/SwiftUI app. The Windows WPF version remains on `main` and `windows`.

## Features

- **Native Menu Bar Popover & Expanded App Mode** — Lives cleanly in the macOS menu bar (`MenuBarExtra` with live unread deal badge) and opens a full resizable `hiddenTitleBar` window whenever you want more room.
- **macOS Sequoia / Liquid Glass Design** — Real AppKit vibrancy backdrops (`NSVisualEffectView`), specular rim highlights, Apple Blue/Green/Amber/Red accents, and clean pill controls.
- **Universal Store Tracking** — Supports all Amazon regions (`amazon.de`, `amazon.com`, `amazon.co.uk`, `amazon.fr`, `amazon.it`, `amazon.es`, `amazon.nl`, `amazon.com.be`, `amazon.pl`, `amazon.se`, `amazon.ca`, `amazon.com.au`, `amazon.co.jp`, plus `amzn.eu`/`amzn.to`/`a.co` short links) and any webshop via JSON-LD `schema.org/Product`, OpenGraph, and microdata extraction.
- **Built-in WebKit Capture (`WKWebView`)** — Open any JavaScript-rendered product page inside a native sheet and capture title, price, currency, and image with one click.
- **Interactive Swift Charts** — Area + line price history chart with `7D` / `30D` / `90D` / `All` ranges, multi-store overlay curves, dashed Target Price & Historical Low reference lines, hover crosshair tooltip, and zoom controls.
- **Smart Alerts & Notifications** — Native `UserNotifications` alerts for Target Hit, Historical Low, Price Drop (with configurable minimum drop % and Historical-Low-only mode), and Back in Stock. Automatically respects per-item mute and deduplicates repeated alerts.
- **Organization & Power Features** — Categories, Favorites, custom colored Groups (many-to-many, with `excludeFromTotal` option), 1–5 Priority bars, inline click-to-edit titles, notes, multi-select bulk actions, Undo delete banner, and live currency conversion (`EUR`, `USD`, `GBP`, `CAD`, `AUD`, `PLN`, `SEK`, `JPY`).
- **Customize View Presets** — Instant `Minimal`, `Standard`, `Advanced`, and `Custom` layout tiers with 10 individual visibility toggles.
- **Regional Comparison Links & Multi-Source Graphs** — Quick-search links tailored to `SI`, `DE`, `AT`, `HR`, `IT`, `FR`, `GB`, `US` (and `Auto`) plus the ability to track competing stores on the same chart.
- **Browser Extension Compatible** — Built-in local `Network.framework` HTTP bridge on `127.0.0.1:47891` (`/health`, `/groups`, `/track`) works out of the box with the included `extension/` folder.
- **Cross-Platform SQLite & Backup Compatibility** — Uses the exact same SQLite schema and JSON backup format as the Windows version, stored at:
  `~/Library/Application Support/DiscountReminder/prices.db`

## Requirements

- **macOS 14.0 (Sonoma) or newer** (styled for macOS 15 Sequoia)
- **Xcode 15.3+** or **Swift 5.10+** command line tools

## Quick Start

### Run directly via SwiftPM
```bash
swift run
```

### Open in Xcode
```bash
open Package.swift
```

### Run unit tests
```bash
swift test
```

### Build a `.app` bundle (and optional `.dmg`)
```bash
chmod +x scripts/build-app.sh
./scripts/build-app.sh --dmg
```

Artifacts are written to `dist/DiscountReminder.app` and `dist/DiscountReminder-macOS.dmg`.

Pass `--universal` to build a universal (`arm64` + `x86_64`) binary.

## Browser Extension Setup

1. Open Chrome, Brave, or Edge and go to `chrome://extensions`.
2. Enable **Developer mode**.
3. Click **Load unpacked** and select the `extension/` folder from this repository.
4. Keep DiscountReminder running in the menu bar and click the extension icon on any product page.

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `⌘N` | Toggle Add Item bar |
| `⌘R` | Refresh selected item |
| `⇧⌘R` | Refresh all items |
| `⌘F` | Focus search field |
| `⌘,` | Open Settings |
| `⌘Z` | Undo last item delete |

## Architecture

- `Sources/DiscountReminderCore/` — Pure `Foundation` + `SQLite3` library (models, SQLite repository, price parsers, Amazon & Universal scrapers, scheduler, stats, regional catalog, backup/CSV, GitHub updater). Zero SwiftUI/AppKit dependency.
- `Sources/DiscountReminderApp/` — Native macOS SwiftUI + AppKit app (`MenuBarExtra`, `NSVisualEffectView` Liquid Glass theme, `Charts`, `WKWebView`, `UserNotifications`, `SMAppService`, `Network.framework` extension bridge).
- `Tests/DiscountReminderCoreTests/` — `XCTest` unit tests for parsing, scraping, SQLite storage, alert evaluation, stats, and backups.
