import Cocoa

/// The window: a real titled window with a hidden title bar, so the traffic lights are the
/// system's own buttons, sitting in the title area the shared UI draws around them.
final class HubWindow: NSWindow {
    init() {
        let content = NSRect(x: 0, y: 0, width: 1256, height: 856)
        super.init(contentRect: content,
                   styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView],
                   backing: .buffered,
                   defer: false)

        titleVisibility = .hidden
        titlebarAppearsTransparent = true
        isMovableByWindowBackground = true
        minSize = NSSize(width: 1100, height: 760)
        backgroundColor = NSColor(calibratedRed: 0.106, green: 0.106, blue: 0.118, alpha: 1)
        isReleasedWhenClosed = false
        setFrameAutosaveName("MatboHubMainWindow")
        if frameAutosaveName.isEmpty || frame.width < 400 {
            // No frame to come back to: the window opens on the screen the pointer is on, which is
            // the screen the person is looking at. macOS keeps the size and the place it was left
            // on afterwards, and it already copes with a change of screen or scaling.
            if let screen = HubWindow.screenUnderPointer() {
                let visible = screen.visibleFrame
                let width = min(content.width, max(900, visible.width - 40))
                let height = min(content.height, max(600, visible.height - 40))
                setFrame(NSRect(x: visible.midX - width / 2, y: visible.midY - height / 2,
                                width: width, height: height), display: false)
            } else {
                center()
            }
        }

        // Rounded corners, like the approved design. The window keeps its own shadow.
        if let view = contentView {
            view.wantsLayer = true
            view.layer?.cornerRadius = 20
            view.layer?.masksToBounds = true
        }
    }

    /// The screen the pointer is on, read from the system each time it is asked.
    static func screenUnderPointer() -> NSScreen? {
        let mouse = NSEvent.mouseLocation
        return NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main
    }
}
