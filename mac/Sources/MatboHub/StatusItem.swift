import Cocoa

/// The menu bar item, matching what the Mac Hub already had: it stays alive when the window
/// closes, and lights up when an update is waiting.
final class StatusItem {
    private let item: NSStatusItem
    private let window: NSWindow
    private let engine: Engine

    init(window: NSWindow, engine: Engine) {
        self.window = window
        self.engine = engine
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        if let button = item.button {
            button.image = NSImage(systemSymbolName: "square.grid.2x2", accessibilityDescription: "MatboHub")
            button.image?.isTemplate = true
        }
        let menu = NSMenu()
        menu.addItem(withTitle: "Open MatboHub", action: #selector(show), keyEquivalent: "").target = self
        menu.addItem(withTitle: "Check for Updates", action: #selector(check), keyEquivalent: "").target = self
        menu.addItem(.separator())
        menu.addItem(withTitle: "Quit MatboHub", action: #selector(quit), keyEquivalent: "q").target = self
        item.menu = menu
    }

    /// The Windows tray swaps its icon and its words while a transfer runs and when an update is
    /// waiting. This is the same two facts, said in the menu bar.
    func activity(icon: String, tooltip: String) {
        guard let button = item.button else { return }
        button.image = NSImage(systemSymbolName: icon, accessibilityDescription: tooltip)
        button.image?.isTemplate = true
        button.toolTip = tooltip
    }

    @objc private func show() {
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }

    @objc private func check() {
        engine.handle(cmd: "catalog:refresh", args: [:]) { _, _ in }
        show()
    }

    @objc private func quit() {
        NSApp.terminate(nil)
    }
}
