import SwiftUI
import AppKit

struct MenuBarView: View {
    @ObservedObject var engine: TransferEngine
    @AppStorage("lang") private var lang: String = "ar"

    private var l: L { L(lang) }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 8) {
                AppMark(size: 18)
                Text(l.appName)
                    .font(T.ar(12, .semibold))
                    .foregroundColor(T.text)
                Spacer()
            }

            if engine.items.isEmpty {
                Text(l.waitingForFiles)
                    .font(T.ar(11, .regular))
                    .foregroundColor(T.muted)
            } else {
                VStack(alignment: .leading, spacing: 6) {
                    Text(engine.items.first(where: { $0.state == .active })?.name ?? l.files)
                        .font(T.ar(11, .medium))
                        .foregroundColor(Color.white.opacity(0.9))
                        .lineLimit(1)
                        .truncationMode(.middle)
                    HStack {
                        Text("\(speedParts(engine.speed).0) \(speedParts(engine.speed).1)")
                            .font(T.num(15, .semibold))
                            .foregroundColor(.white)
                        Spacer()
                        Text("\(Int(engine.progress * 100))% · \(l.eta(engine.remainingSeconds))")
                            .font(T.ar(10.5, .regular))
                            .foregroundColor(T.muted)
                    }
                }
                .padding(10)
                .card(radius: 12)
            }

            HStack(spacing: 8) {
                Button(engine.isRunning && !engine.isPaused ? l.pause : l.resume) {
                    if engine.isRunning && !engine.isPaused { engine.pause() } else { engine.start() }
                }
                .buttonStyle(PrimaryButtonStyle())

                Button(l.cancel) {
                    if engine.isRunning { engine.cancel() } else { engine.removeAll() }
                }
                .buttonStyle(GhostButtonStyle())
            }

            Button(l.miniBar) { MiniBarController.shared.toggle(engine: engine) }
                .buttonStyle(GhostButtonStyle())

            Button(l.quit) { NSApp.terminate(nil) }
                .buttonStyle(GhostButtonStyle())
        }
        .padding(14)
        .frame(width: 300)
        .background(Color(red: 0.07, green: 0.08, blue: 0.10))
        .environment(\.layoutDirection, l.isArabic ? .rightToLeft : .leftToRight)
    }
}
