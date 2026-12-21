import AppKit
import DiscountReminderCore
import SwiftUI

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var closeObserver: NSObjectProtocol?

    func applicationDidFinishLaunching(_ notification: Notification) {
        // Keep app running cleanly as a menu bar utility even if expanded window closes
        NSApp.setActivationPolicy(.accessory)
        NotificationCenter.default.post(name: .wishPalAppDidFinishLaunching, object: nil)
        closeObserver = NotificationCenter.default.addObserver(
            forName: NSWindow.willCloseNotification,
            object: nil,
            queue: .main
        ) { note in
            guard let closingWindow = note.object as? NSWindow,
                  closingWindow.identifier?.rawValue == "main-window" || closingWindow.title == "WishPal" else {
                return
            }
            // Wait a tick so SwiftUI finishes closing before checking remaining windows
            DispatchQueue.main.async {
                let hasVisibleMain = NSApp.windows.contains {
                    $0 !== closingWindow && $0.isVisible && $0.canBecomeMain && $0.level == .normal
                }
                if !hasVisibleMain {
                    NSApp.setActivationPolicy(.accessory)
                }
            }
        }
    }

    deinit {
        if let closeObserver {
            NotificationCenter.default.removeObserver(closeObserver)
        }
    }
}

extension Notification.Name {
    static let wishPalAppDidFinishLaunching = Notification.Name("wishPalAppDidFinishLaunching")
}

@main
struct DiscountReminderApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate
    @StateObject private var viewModel = DashboardViewModel()

    var body: some Scene {
        MenuBarExtra {
            MainDashboardView(viewModel: viewModel, isMenuBarPopover: true)
                .frame(
                    width: CGFloat(max(780, min(1100, viewModel.settings.widgetWidth))),
                    height: CGFloat(max(520, min(760, viewModel.settings.widgetHeight)))
                )
                .preferredColorScheme(viewModel.preferredColorScheme)
                .environment(\.accentPalette, viewModel.activeAccent)
                .environment(\.uiScale, CGFloat(viewModel.settings.uiScaleFactor))
        } label: {
            HStack(spacing: 4) {
                if let icon = menuBarLogoImage() {
                    Image(nsImage: icon)
                        .resizable()
                        .interpolation(.high)
                        .scaledToFit()
                        .frame(width: 18, height: 18)
                        .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                } else {
                    Image(systemName: "tag.fill")
                }
                if viewModel.unreadCount > 0 {
                    Text(viewModel.unreadCount > 9 ? "9+" : "\(viewModel.unreadCount)")
                        .font(.system(size: 11, weight: .bold))
                }
            }
        }
        .menuBarExtraStyle(.window)

        Window("WishPal", id: "main-window") {
            MainDashboardView(viewModel: viewModel, isMenuBarPopover: false)
                .frame(minWidth: 820, minHeight: 540)
                .preferredColorScheme(viewModel.preferredColorScheme)
                .environment(\.accentPalette, viewModel.activeAccent)
                .environment(\.uiScale, CGFloat(viewModel.settings.uiScaleFactor))
        }
        .windowStyle(.hiddenTitleBar)
        .defaultSize(width: 1080, height: 700)
        .defaultPosition(.center)
        .commands {
            CommandGroup(replacing: .newItem) {
                Button("Add Item…") {
                    viewModel.toggleAddBar()
                }
                .keyboardShortcut("n", modifiers: .command)
            }
            CommandGroup(after: .newItem) {
                Button("Refresh Selected Item") {
                    viewModel.refreshSelected()
                }
                .keyboardShortcut("r", modifiers: .command)

                Button("Refresh All Items") {
                    viewModel.refreshAll()
                }
                .keyboardShortcut("r", modifiers: [.command, .shift])

                Divider()

                Button("Find in Wishlist") {
                    viewModel.triggerSearchFocus()
                }
                .keyboardShortcut("f", modifiers: .command)

                Button("Delete Selected Item") {
                    guard !isTextInputFocused else { return }
                    viewModel.deleteSelectedItem()
                }
                .keyboardShortcut(.delete, modifiers: .command)
                .disabled(viewModel.selectedItem == nil)

                Button("Undo Last Delete") {
                    viewModel.undoLastDelete()
                }
                .keyboardShortcut("z", modifiers: [.command, .option])
                .disabled(viewModel.lastDeletedItem == nil)
            }
            CommandGroup(after: .toolbar) {
                Divider()

                Button("Zoom In UI") {
                    viewModel.adjustUiScale(delta: 1)
                }
                .keyboardShortcut("=", modifiers: .command)

                Button("Zoom Out UI") {
                    viewModel.adjustUiScale(delta: -1)
                }
                .keyboardShortcut("-", modifiers: .command)

                Button("Actual Size UI") {
                    viewModel.resetUiScale()
                }
                .keyboardShortcut("0", modifiers: .command)
            }
            CommandGroup(replacing: .appSettings) {
                Button("Settings…") {
                    viewModel.closeAllPopovers()
                    viewModel.isSettingsOpen = true
                }
                .keyboardShortcut(",", modifiers: .command)
            }
        }
    }

    private var isTextInputFocused: Bool {
        for window in [NSApp.keyWindow, NSApp.mainWindow].compactMap({ $0 }) {
            if let responder = window.firstResponder,
               responder is NSTextView || responder is NSTextField {
                return true
            }
        }
        return false
    }

    private func menuBarLogoImage() -> NSImage? {
        guard let source = AccentPaletteCatalog.logoImage(for: viewModel.settings.accentPalette) else {
            return nil
        }
        guard let copy = source.copy() as? NSImage else {
            return source
        }
        copy.isTemplate = false
        copy.size = NSSize(width: 18, height: 18)
        return copy
    }
}
