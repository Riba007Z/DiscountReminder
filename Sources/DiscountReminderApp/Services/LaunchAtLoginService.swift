import Foundation
import ServiceManagement

public enum LaunchAtLoginService {
    public static var isAvailable: Bool {
        Bundle.main.bundleURL.pathExtension == "app" && Bundle.main.bundleIdentifier != nil
    }

    public static var isEnabled: Bool {
        guard isAvailable else { return false }
        return SMAppService.mainApp.status == .enabled
    }

    @discardableResult
    public static func setEnabled(_ enabled: Bool) -> Result<Void, Error> {
        guard isAvailable else {
            return .failure(NSError(
                domain: "DiscountReminder",
                code: 1,
                userInfo: [NSLocalizedDescriptionKey: "Launch at Login requires running the packaged DiscountReminder.app bundle."]
            ))
        }
        do {
            if enabled {
                if SMAppService.mainApp.status != .enabled {
                    try SMAppService.mainApp.register()
                }
            } else {
                if SMAppService.mainApp.status == .enabled {
                    try SMAppService.mainApp.unregister()
                }
            }
            return .success(())
        } catch {
            return .failure(error)
        }
    }
}
