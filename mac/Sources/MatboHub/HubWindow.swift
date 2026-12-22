import Cocoa

/// Where the window opens, and where it is pulled back to when the screens change.
///
/// The rules live here, apart from the window, so they can be read on their own: a place that
/// was remembered is kept only while it still lands on a screen, and the title bar has to be on
/// the screen too, because a window whose title bar is above the top of the screen cannot be
/// moved at all.
enum WindowPlacement {
    /// The band at the top of a window that the title bar owns, used when there is no window to
    /// measure. A standard macOS title bar is 28 points.
    static let standardTitleBand: CGFloat = 28

    /// The frame to open with.
    /// - Parameters:
    ///   - saved: the frame the last run was left in, when the system had one to come back to.
    ///   - preferred: the size the window asks for when there is nothing to come back to.
    ///   - screens: the visible area of each screen, the one with the pointer first.
    static func openingFrame(saved: NSRect?, preferred: NSSize, screens: [NSRect]) -> NSRect {
        let home = screens.first ?? NSRect(x: 0, y: 0, width: 1280, height: 800)
        if let saved = saved {
            if let host = screens.first(where: { fits(saved, in: $0) }) {
                return clamped(saved, into: host)
            }
            // A place that no longer lands on a screen is not a place: the window would open where
            // it cannot be seen, or with its title bar above the top of the screen.
            return centred(size: saved.size, on: home)
        }
        return centred(size: preferred, on: home)
    }

    /// Whether a remembered frame still works on a screen: enough of it is on it to be seen, and
    /// the title bar is on it as well.
    static func fits(_ frame: NSRect, in visible: NSRect) -> Bool {
        let band = NSRect(x: frame.minX, y: frame.maxY - standardTitleBand,
                          width: frame.width, height: standardTitleBand)
        guard visible.contains(NSPoint(x: band.midX, y: band.midY)) else { return false }
        let shared = frame.intersection(visible)
        return !shared.isNull && shared.width >= 200 && shared.height >= 150
    }

    /// A frame that fits inside one screen: the size is kept when it can be, and the window is
    /// pulled back inside when it cannot.
    static func clamped(_ frame: NSRect, into visible: NSRect) -> NSRect {
        let width = min(frame.width, visible.width)
        let height = min(frame.height, visible.height)
        let x = min(max(frame.minX, visible.minX), visible.maxX - width)
        let y = min(max(frame.minY, visible.minY), visible.maxY - height)
        return NSRect(x: x, y: y, width: width, height: height)
    }

    /// The middle of a screen, at the size asked for, and never bigger than the screen.
    static func centred(size: NSSize, on visible: NSRect) -> NSRect {
        let width = min(size.width, max(320, visible.width - 40))
        let height = min(size.height, max(240, visible.height - 40))
        let frame = NSRect(x: visible.midX - width / 2, y: visible.midY - height / 2,
                           width: width, height: height)
        return clamped(frame, into: visible)
    }
}

/// The window: a real titled window with a hidden title bar, so the traffic lights are the
/// system's own buttons, sitting in the title area the shared UI draws around them.
final class HubWindow: NSWindow {
    /// The name macOS remembers this window's place under. It changed with 0.2.19 on purpose: the
    /// builds before it never chose a place for the window, so what they remembered was the corner
    /// the window was born in. A new name starts the memory over instead of carrying that corner
    /// forward for ever.
    static let frameName = "MatboHubMainWindowV2"

    init() {
        let content = NSRect(x: 0, y: 0, width: 1256, height: 856)
        super.init(contentRect: content,
                   styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView],
                   backing: .buffered,
                   defer: false)

        titleVisibility = .hidden
        titlebarAppearsTransparent = true
        isMovable = true
        isMovableByWindowBackground = true
        backgroundColor = NSColor(calibratedRed: 0.106, green: 0.106, blue: 0.118, alpha: 1)
        isReleasedWhenClosed = false

        // The place the last run was left in, when the system really has one to come back to.
        // `setFrameUsingName` is the only thing that answers that question: `frameAutosaveName`
        // is filled in by the line below whether a place was found or not, so testing it said
        // "there is one" every time and the window was never placed at all.
        var remembered: NSRect? = nil
        if setFrameUsingName(HubWindow.frameName) { remembered = frame }
        setFrameAutosaveName(HubWindow.frameName)

        let screens = HubWindow.visibleAreas()
        // The window may not be forced bigger than the screen it opens on, or its title bar ends
        // up above the top of it.
        if let home = screens.first {
            minSize = NSSize(width: min(1100, home.width), height: min(760, home.height))
        } else {
            minSize = NSSize(width: 1100, height: 760)
        }
        setFrame(WindowPlacement.openingFrame(saved: remembered,
                                              preferred: content.size,
                                              screens: screens),
                 display: false)

        // Rounded corners, like the approved design. The window keeps its own shadow.
        if let view = contentView {
            view.wantsLayer = true
            view.layer?.cornerRadius = 20
            view.layer?.masksToBounds = true
        }
    }

    /// The strip at the top that belongs to the title bar: from the top of the window down to the
    /// bottom of the traffic lights. The page leaves exactly this much empty, so a drag there moves
    /// the window and takes nothing away from the page.
    var titleBand: CGFloat {
        // In full screen there is no title bar to drag, and the page has no traffic lights to
        // leave room for, so nothing at the top belongs to the title bar.
        if styleMask.contains(.fullScreen) { return 0 }
        if let button = standardWindowButton(.closeButton), button.window === self {
            let inWindow = button.convert(button.bounds, to: nil)
            let fromTop = frame.height - inWindow.maxY
            let toBottom = frame.height - inWindow.minY
            if fromTop > 2 && toBottom < 60 { return min(max(toBottom, 18), 28) }
        }
        return WindowPlacement.standardTitleBand
    }

    /// The screens that are here now, the one with the pointer first: the window opens where the
    /// person is looking, and a place that has gone away is judged against the others.
    static func visibleAreas() -> [NSRect] {
        let pointer = screenUnderPointer()
        var areas = pointer.map { [$0.visibleFrame] } ?? []
        for screen in NSScreen.screens where screen !== pointer {
            areas.append(screen.visibleFrame)
        }
        return areas
    }

    /// The screen the pointer is on, read from the system each time it is asked.
    static func screenUnderPointer() -> NSScreen? {
        let mouse = NSEvent.mouseLocation
        return NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main
    }

    /// The screens changed under the window (a monitor plugged in, a resolution changed, the
    /// window carried over from a screen that is gone): pull it back onto one instead of leaving
    /// it where it cannot be reached. A window that is already in a place that works is left
    /// exactly where it is.
    func pullBackOntoScreen() {
        let areas = HubWindow.visibleAreas()
        guard !areas.isEmpty else { return }
        let fixed = WindowPlacement.openingFrame(saved: frame, preferred: frame.size, screens: areas)
        guard !NSEqualRects(fixed, frame) else { return }
        Log.info("window: pulled back on screen, \(Int(frame.origin.x)),\(Int(frame.origin.y)) -> \(Int(fixed.origin.x)),\(Int(fixed.origin.y))")
        setFrame(fixed, display: true)
    }
}

/// The window's content view.
///
/// The page is the whole window, so a mouse down on it never reaches the title bar that would
/// move the window, and the window looked bolted to the screen. The band at the top belongs to
/// the title bar - the page leaves it empty for the traffic lights - so a drag there moves the
/// window the way a title bar does, and everything below the band is the page's own.
final class HubContentView: NSView {
    weak var hubWindow: HubWindow?

    override func hitTest(_ point: NSPoint) -> NSView? {
        if let hub = hubWindow {
            let band = hub.titleBand
            if band > 0 && band < bounds.height {
                let local = convert(point, from: superview)
                if local.y >= bounds.height - band { return self }
            }
        }
        return super.hitTest(point)
    }

    override func mouseDown(with event: NSEvent) {
        guard let window = hubWindow else { return }
        if event.clickCount >= 2 {
            // The same thing a double click on a title bar does, which is whatever the person
            // chose in System Settings.
            switch UserDefaults.standard.string(forKey: "AppleActionOnDoubleClick") {
            case "Minimize": window.performMiniaturize(nil)
            case "None": break
            default: window.performZoom(nil)
            }
            return
        }
        window.performDrag(with: event)
    }
}
