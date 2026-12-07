import Foundation
import ServiceManagement

/// Starting with the Mac, through the one mechanism macOS gives an app that ships outside the
/// App Store: a login item registered for this app itself. The system owns the answer, so it is
/// read from the system every time it is asked, never remembered here.
enum Startup {
    static var isOn: Bool {
        SMAppService.mainApp.status == .enabled
    }

    /// Answers a sentence when the system refused, so the page can say what happened instead of
    /// a switch that silently springs back.
    static func set(_ on: Bool) -> String? {
        do {
            if on {
                if SMAppService.mainApp.status != .enabled { try SMAppService.mainApp.register() }
            } else {
                if SMAppService.mainApp.status == .enabled { try SMAppService.mainApp.unregister() }
            }
            return nil
        } catch {
            Log.warn("start at login: \(error.localizedDescription)")
            return error.localizedDescription
        }
    }
}
