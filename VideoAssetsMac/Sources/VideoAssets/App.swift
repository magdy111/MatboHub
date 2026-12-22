import SwiftUI

@main
struct VideoAssetsApp: App {
    @StateObject private var store = Store()

    var body: some Scene {
        WindowGroup {
            RootView()
                .environmentObject(store)
                .environment(\.layoutDirection, store.lang == .ar ? .rightToLeft : .leftToRight)
                .preferredColorScheme(.dark)
        }
        .windowStyle(.hiddenTitleBar)
        .defaultSize(width: 1180, height: 780)
        .commands {
            CommandGroup(replacing: .newItem) {
                Button(store.t("chooseFolder")) {
                    store.chooseFolder()
                }
                .keyboardShortcut("o", modifiers: .command)
            }
        }
    }
}
