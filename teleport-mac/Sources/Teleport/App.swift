import SwiftUI
import AppKit
import CoreText

@main
struct TeleportApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @StateObject private var engine = TransferEngine.shared

    var body: some Scene {
        WindowGroup {
            MainView(engine: engine)
        }
        .windowStyle(.hiddenTitleBar)
        .windowResizability(.contentMinSize)
        .commands {
            CommandGroup(replacing: .newItem) {}
        }

        MenuBarExtra {
            MenuBarView(engine: engine)
        } label: {
            Image(systemName: "arrow.left.arrow.right")
        }
        .menuBarExtraStyle(.window)
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationDidFinishLaunching(_ notification: Notification) {
        Fonts.register()
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
        Log.write("launched — args: \(CommandLine.arguments.joined(separator: " "))")
        if CommandLine.arguments.contains("--demo") {
            TransferEngine.shared.seedDemo()
        }
        Screenshot.runIfRequested()
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        false
    }
}

enum Fonts {
    static func register() {
        var urls: [URL] = []
        if let resource = Bundle.main.resourceURL?.appendingPathComponent("Fonts") {
            urls = (try? FileManager.default.contentsOfDirectory(at: resource, includingPropertiesForKeys: nil)) ?? []
        }
        if urls.isEmpty {
            let local = URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
                .appendingPathComponent("Resources/Fonts")
            urls = (try? FileManager.default.contentsOfDirectory(at: local, includingPropertiesForKeys: nil)) ?? []
        }
        for url in urls where ["ttf", "otf"].contains(url.pathExtension.lowercased()) {
            var error: Unmanaged<CFError>?
            let ok = CTFontManagerRegisterFontsForURL(url as CFURL, .process, &error)
            Log.write("font \(url.lastPathComponent): \(ok)")
        }
    }
}

/// تصوير نوافذ التطبيق نفسه — صور حقيقية من التشغيل، من غير صلاحيات تسجيل الشاشة.
enum Screenshot {
    static func runIfRequested() {
        let args = CommandLine.arguments
        guard let flagIndex = args.firstIndex(of: "--screenshot"), flagIndex + 1 < args.count else { return }
        let folder = URL(fileURLWithPath: args[flagIndex + 1])
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)

        DispatchQueue.main.asyncAfter(deadline: .now() + 2.5) {
            var counter = 0
            for window in NSApp.windows where window.isVisible {
                guard let view = window.contentView else { continue }
                let bounds = view.bounds
                guard bounds.width > 1, bounds.height > 1 else { continue }
                guard let rep = view.bitmapImageRepForCachingDisplay(in: bounds) else { continue }
                view.cacheDisplay(in: bounds, to: rep)
                if let data = rep.representation(using: .png, properties: [:]) {
                    let url = folder.appendingPathComponent("teleport-\(counter).png")
                    try? data.write(to: url)
                    Log.write("screenshot -> \(url.path)")
                }
                counter += 1
            }
            Log.write("screenshots done: \(counter) window(s)")
            NSApp.terminate(nil)
        }
    }
}
