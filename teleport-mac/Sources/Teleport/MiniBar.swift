import SwiftUI
import AppKit

/// الشريط المصغّر: نافذة عائمة فوق كل النوافذ.
final class MiniBarController: ObservableObject {
    static let shared = MiniBarController()

    @Published var isVisible = false
    private var panel: NSPanel?

    func toggle(engine: TransferEngine) {
        if isVisible { hide() } else { show(engine: engine) }
    }

    func show(engine: TransferEngine) {
        let panel = self.panel ?? makePanel(engine: engine)
        self.panel = panel
        position(panel)
        panel.orderFrontRegardless()
        isVisible = true
        Log.write("mini bar shown")
    }

    func hide() {
        panel?.orderOut(nil)
        isVisible = false
        Log.write("mini bar hidden")
    }

    private func makePanel(engine: TransferEngine) -> NSPanel {
        let panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 368, height: 58),
                            styleMask: [.borderless, .nonactivatingPanel],
                            backing: .buffered,
                            defer: false)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.level = .floating
        panel.isMovableByWindowBackground = true
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        panel.contentView = NSHostingView(rootView: MiniBarView(engine: engine))
        return panel
    }

    private func position(_ panel: NSPanel) {
        guard let screen = NSScreen.main else { return }
        let visible = screen.visibleFrame
        panel.setFrameOrigin(NSPoint(x: visible.midX - panel.frame.width / 2,
                                     y: visible.maxY - panel.frame.height - 24))
    }
}

struct MiniBarView: View {
    @ObservedObject var engine: TransferEngine
    @AppStorage("lang") private var lang: String = "ar"

    private var l: L { L(lang) }

    var body: some View {
        let active = engine.items.first(where: { $0.state == .active })
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                AppMark(size: 18)

                VStack(alignment: .leading, spacing: 3) {
                    Text(active?.name ?? l.appName)
                        .font(T.ar(11.5, .medium))
                        .foregroundColor(Color.white.opacity(0.94))
                        .lineLimit(1)
                        .truncationMode(.middle)
                    Text("\(speedParts(engine.speed).0) \(speedParts(engine.speed).1) · \(l.eta(engine.remainingSeconds))")
                        .font(T.num(10, .medium))
                        .foregroundColor(Color.white.opacity(0.45))
                }

                Spacer(minLength: 6)

                Text("\(Int(engine.progress * 100))%")
                    .font(T.num(10.5, .semibold))
                    .foregroundColor(Color(red: 1.0, green: 0.690, blue: 0.478))
                    .padding(.horizontal, 7)
                    .padding(.vertical, 4)
                    .background(Capsule().fill(T.orange.opacity(0.14)))

                Button {
                    if engine.isRunning && !engine.isPaused { engine.pause() } else { engine.start() }
                } label: {
                    Image(systemName: engine.isRunning && !engine.isPaused ? "pause.fill" : "play.fill")
                        .font(.system(size: 10, weight: .bold))
                        .foregroundColor(Color.white.opacity(0.82))
                        .frame(width: 28, height: 28)
                        .background(RoundedRectangle(cornerRadius: 9, style: .continuous).fill(Color.white.opacity(0.08)))
                }
                .buttonStyle(.plain)
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 9)

            GeometryReader { geo in
                ZStack(alignment: .leading) {
                    Rectangle().fill(Color.white.opacity(0.10))
                    Rectangle().fill(T.orange).frame(width: geo.size.width * CGFloat(engine.progress))
                }
            }
            .frame(height: 2.5)
        }
        .frame(width: 368, height: 58)
        .background(
            RoundedRectangle(cornerRadius: 17, style: .continuous)
                .fill(LinearGradient(colors: [Color(red: 0.24, green: 0.26, blue: 0.31).opacity(0.92),
                                              Color(red: 0.08, green: 0.09, blue: 0.11).opacity(0.96)],
                                     startPoint: .top, endPoint: .bottom))
        )
        .overlay(
            RoundedRectangle(cornerRadius: 17, style: .continuous)
                .strokeBorder(Color.white.opacity(0.14), lineWidth: 1)
        )
        .clipShape(RoundedRectangle(cornerRadius: 17, style: .continuous))
        .environment(\.layoutDirection, l.isArabic ? .rightToLeft : .leftToRight)
    }
}
