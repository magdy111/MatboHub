import Cocoa
import CoreGraphics
import IOKit.ps

/// Why the Hub's motion is not running. Each one is a state the system reports: the session is
/// locked, the window is not on screen, another app is fullscreen in front, or the Mac is drawing
/// from its battery.
enum MotionReason: String {
    case none, tray, fullscreen, battery, locked
}

/// The same decision the Windows shell makes in `Services/MotionRules.cs`, in the same order, so
/// the two platforms stop and start the motion for the same reasons and say the same words.
enum MotionRules {
    static func decide(locked: Bool, hidden: Bool, fullScreen: Bool, onBattery: Bool) -> MotionReason {
        if locked { return .locked }
        if hidden { return .tray }
        if fullScreen { return .fullscreen }
        if onBattery { return .battery }
        return .none
    }

    static func paused(_ reason: MotionReason) -> Bool { reason != .none }
}

/// The gate in front of the Hub's motion, once a second. Every answer is read from the system -
/// the window's own visibility, the frontmost app's window against the screen, the power source,
/// the lock notification - and the page hears about a change the moment it happens.
final class MotionGate {
    var onChange: ((MotionReason) -> Void)?

    private weak var window: NSWindow?
    private var timer: Timer?
    private var reason: MotionReason = .none
    private var locked = false
    private var observers: [NSObjectProtocol] = []

    init(window: NSWindow) {
        self.window = window
    }

    func start() {
        let center = DistributedNotificationCenter.default()
        observers.append(center.addObserver(forName: NSNotification.Name("com.apple.screenIsLocked"),
                                            object: nil, queue: .main) { [weak self] _ in
            self?.locked = true
            self?.evaluate()
        })
        observers.append(center.addObserver(forName: NSNotification.Name("com.apple.screenIsUnlocked"),
                                            object: nil, queue: .main) { [weak self] _ in
            self?.locked = false
            self?.evaluate()
        })

        if let session = CGSessionCopyCurrentDictionary() as? [String: Any],
           let value = session["CGSSessionScreenIsLocked"] as? Bool {
            locked = value
        }

        timer = Timer.scheduledTimer(withTimeInterval: 1.0, repeats: true) { [weak self] _ in
            self?.evaluate()
        }
        if let timer = timer { RunLoop.main.add(timer, forMode: .common) }

        Log.info("motion: watching the session, the screen, the front app and the power source")
        evaluate()
    }

    func stop() {
        timer?.invalidate()
        timer = nil
        for observer in observers { DistributedNotificationCenter.default().removeObserver(observer) }
        observers = []
    }

    /// The window was shown or hidden: the answer is wanted now, not up to a second later.
    func note() {
        evaluate()
    }

    private func evaluate() {
        let hidden = isHidden()
        let fullScreen = otherAppFullScreen()
        let battery = onBattery()
        let next = MotionRules.decide(locked: locked, hidden: hidden, fullScreen: fullScreen, onBattery: battery)
        guard next != reason else { return }

        let previous = reason
        reason = next
        Log.info("motion: \(previous.rawValue) -> \(next.rawValue) (locked=\(locked), hidden=\(hidden), fullscreen=\(fullScreen), battery=\(battery))")
        onChange?(next)
    }

    private func isHidden() -> Bool {
        guard let window = window else { return true }
        if !window.isVisible { return true }
        if window.isMiniaturized { return true }
        return !window.occlusionState.contains(.visible)
    }

    /// Another app owning the whole screen is what a fullscreen game or a video looks like from
    /// here: the frontmost app is not the Hub, and its front window is the size of a screen.
    private func otherAppFullScreen() -> Bool {
        guard let front = NSWorkspace.shared.frontmostApplication else { return false }
        if front.processIdentifier == ProcessInfo.processInfo.processIdentifier { return false }
        guard let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements],
                                                    kCGNullWindowID) as? [[String: Any]] else { return false }

        for info in list {
            guard let layer = info[kCGWindowLayer as String] as? Int, layer == 0 else { continue }
            guard let pid = info[kCGWindowOwnerPID as String] as? pid_t,
                  pid == front.processIdentifier else { continue }
            guard let bounds = info[kCGWindowBounds as String] as? [String: CGFloat] else { return false }

            let width = bounds["Width"] ?? 0
            let height = bounds["Height"] ?? 0
            for screen in NSScreen.screens {
                if width >= screen.frame.width - 2 && height >= screen.frame.height - 2 { return true }
            }
            return false
        }

        return false
    }

    private func onBattery() -> Bool {
        guard let blob = IOPSCopyPowerSourcesInfo()?.takeRetainedValue(),
              let type = IOPSGetProvidingPowerSourceType(blob)?.takeUnretainedValue() as String? else {
            return false
        }
        return type == (kIOPSBatteryPowerValue as String)
    }
}
