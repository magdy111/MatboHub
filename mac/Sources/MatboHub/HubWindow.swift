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
        if frameAutosaveName.isEmpty || frame.width < 400 { center() }

        // Rounded corners, like the approved design. The window keeps its own shadow.
        if let view = contentView {
            view.wantsLayer = true
            view.layer?.cornerRadius = 20
            view.layer?.masksToBounds = true
        }
    }
}
