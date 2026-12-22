import Cocoa

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var window: HubWindow!
    private var host: WebHost!
    private var engine: Engine!
    private var bridge: Bridge!
    private var statusItem: StatusItem!
    private var motion: MotionGate!
    private var screenObserver: NSObjectProtocol?

    func applicationDidFinishLaunching(_ notification: Notification) {
        buildMenu()

        // The safe-start marker goes down before any window exists, and the one thread that
        // watches for a step that never ends starts with it.
        SafeStart.begin(version: Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "")
        HangWatch.start()
        Stages.shared.begin("startup.window")

        engine = Engine()
        window = HubWindow()
        bridge = Bridge(engine: engine)
        host = WebHost(bridge: bridge, engine: engine)
        window.contentView = host.view
        host.view.hubWindow = window
        // A monitor plugged in or a resolution changed can leave a window where it cannot be
        // reached, so it is pulled back onto a screen instead of staying out there.
        screenObserver = NotificationCenter.default.addObserver(
            forName: NSApplication.didChangeScreenParametersNotification,
            object: nil, queue: .main) { [weak self] _ in
                self?.window?.pullBackOntoScreen()
            }
        bridge.web = host.web
        engine.onStateChanged = { [weak self] state in
            self?.bridge.emit("state.changed", state)
        }
        engine.onEmit = { [weak self] event, data in
            self?.bridge.emit(event, data)
        }

        host.load()
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        Stages.shared.end("startup.window")

        // The window is on screen, so this start reached its first frame.
        SafeStart.clear()

        // The motion gate: the same reasons, in the same order, as the Windows shell.
        motion = MotionGate(window: window)
        motion.onChange = { [weak self] reason in
            self?.bridge.emit("motion.state", ["paused": MotionRules.paused(reason), "reason": reason.rawValue])
        }
        motion.start()

        statusItem = StatusItem(window: window, engine: engine)
        engine.onActivity = { [weak self] icon, tooltip in
            self?.statusItem?.activity(icon: icon, tooltip: tooltip)
        }

        retireOlderCopies()
    }

    /// An older Hub left on this Mac is moved out of Applications, never deleted, and the person
    /// is told where it went. Off the main thread, so a slow disk cannot hold up the window, and
    /// silent when there was nothing to do.
    private func retireOlderCopies() {
        DispatchQueue.global(qos: .utility).async {
            let report = Retire.run()
            for line in report.logLines { Log.info(line) }
            guard !report.moved.isEmpty else { return }
            let places = report.moved.map { "\($0.from.lastPathComponent) -> \($0.to.path)" }
                .joined(separator: "\n")
            DispatchQueue.main.async {
                let arabic = (UserDefaults.standard.string(forKey: "lang") ?? "en") == "ar"
                let alert = NSAlert()
                alert.alertStyle = .informational
                alert.messageText = arabic ? "نقلت نسخة زيادة من الهاب" : "A second copy of the Hub was moved"
                alert.informativeText = arabic
                    ? "كان في أكتر من نسخة من MatboHub في مجلد التطبيقات، فنقلت الزيادة هنا:\n\(places)\n\nمفيش حاجة اتمسحت، وتقدر ترجّعها من هناك. إعداداتك وبيانات البرامج زي ما هي."
                    : "There was more than one copy of MatboHub in your Applications folders, so the extra one was moved here:\n\(places)\n\nNothing was deleted, and you can put it back from there. Your settings and the apps' data were not touched."
                alert.addButton(withTitle: arabic ? "تمام" : "OK")
                alert.runModal()
            }
        }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        // The menu bar item keeps the Hub alive, the same way the Windows tray does.
        return false
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if !flag { window.makeKeyAndOrderFront(nil) }
        motion?.note()
        return true
    }

    func applicationDidBecomeActive(_ notification: Notification) {
        motion?.note()
    }

    func applicationDidResignActive(_ notification: Notification) {
        motion?.note()
    }

    private func buildMenu() {
        let main = NSMenu()

        let appItem = NSMenuItem()
        main.addItem(appItem)
        let appMenu = NSMenu()
        appItem.submenu = appMenu
        appMenu.addItem(withTitle: "About MatboHub", action: #selector(NSApplication.orderFrontStandardAboutPanel(_:)), keyEquivalent: "")
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: "Hide MatboHub", action: #selector(NSApplication.hide(_:)), keyEquivalent: "h")
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: "Quit MatboHub", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")

        let editItem = NSMenuItem()
        main.addItem(editItem)
        let edit = NSMenu(title: "Edit")
        editItem.submenu = edit
        edit.addItem(withTitle: "Undo", action: Selector(("undo:")), keyEquivalent: "z")
        edit.addItem(withTitle: "Redo", action: Selector(("redo:")), keyEquivalent: "Z")
        edit.addItem(.separator())
        edit.addItem(withTitle: "Cut", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        edit.addItem(withTitle: "Copy", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        edit.addItem(withTitle: "Paste", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        edit.addItem(withTitle: "Select All", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")

        let viewItem = NSMenuItem()
        main.addItem(viewItem)
        let view = NSMenu(title: "View")
        viewItem.submenu = view
        view.addItem(withTitle: "Home", action: #selector(goHome), keyEquivalent: "1")
        view.addItem(withTitle: "Apps", action: #selector(goApps), keyEquivalent: "2")
        view.addItem(withTitle: "Themes", action: #selector(goThemes), keyEquivalent: "3")
        view.addItem(withTitle: "Settings", action: #selector(goSettings), keyEquivalent: ",")
        view.addItem(.separator())
        view.addItem(withTitle: "Reload", action: #selector(reload), keyEquivalent: "r")

        let windowItem = NSMenuItem()
        main.addItem(windowItem)
        let win = NSMenu(title: "Window")
        windowItem.submenu = win
        win.addItem(withTitle: "Minimise", action: #selector(NSWindow.performMiniaturize(_:)), keyEquivalent: "m")
        win.addItem(withTitle: "Zoom", action: #selector(NSWindow.performZoom(_:)), keyEquivalent: "")

        NSApp.mainMenu = main
    }

    @objc private func goHome() { host.navigate("home") }
    @objc private func goApps() { host.navigate("apps") }
    @objc private func goThemes() { host.navigate("themes") }
    @objc private func goSettings() { host.navigate("settings") }
    @objc private func reload() { host.load() }
}
