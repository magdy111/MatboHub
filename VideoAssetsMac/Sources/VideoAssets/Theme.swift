import SwiftUI
import AppKit

// MARK: - Colour

extension Color {
    init(hex: UInt32) {
        let r = Double((hex >> 16) & 0xFF) / 255.0
        let g = Double((hex >> 8) & 0xFF) / 255.0
        let b = Double(hex & 0xFF) / 255.0
        self.init(.sRGB, red: r, green: g, blue: b, opacity: 1)
    }
}

// The same values the hub uses, so the two apps sit in one family.
enum Theme {
    static let content = Color(hex: 0x1B1B1E)
    static let card = Color(hex: 0x242428)
    static let text = Color(hex: 0xEDEDF0)
    static let text2 = Color(hex: 0x9B9BA3)
    static let text3 = Color(hex: 0x7E7E87)
    static let line = Color.white.opacity(0.09)
    static let line2 = Color.white.opacity(0.14)
    static let fill = Color.white.opacity(0.075)
    static let fill2 = Color.white.opacity(0.13)
    static let sel = Color.white.opacity(0.105)
    static let accent = Color(hex: 0xD9824E)
    static let accentStrong = Color(hex: 0xC4622B)
    static let accentInk = Color(hex: 0x1A1208)
    static let tile = Color(hex: 0x101013)
    static let used = Color(hex: 0x3DBB7C)

    static let radiusCard: CGFloat = 10
    static let radiusButton: CGFloat = 8
    static let radiusPanel: CGFloat = 15

    static let wall = LinearGradient(
        colors: [Color(hex: 0x141C2E), Color(hex: 0x1A1526), Color(hex: 0x0B0F14)],
        startPoint: .topLeading,
        endPoint: .bottomTrailing
    )
}

// MARK: - Small pieces

struct Pill: View {
    var text: String
    var strong: Bool = false
    var body: some View {
        Text(text)
            .font(.system(size: 10.5, weight: .semibold))
            .foregroundColor(strong ? Theme.text : Theme.text2)
            .lineLimit(1)
            .padding(.horizontal, 9)
            .frame(height: 22)
            .background(strong ? Theme.fill2 : Theme.fill)
            .clipShape(Capsule())
    }
}

struct ActionButton: View {
    var icon: String? = nil
    var title: String
    var accent: Bool = false
    var action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack(spacing: 6) {
                if let icon = icon {
                    Image(systemName: icon).font(.system(size: 11, weight: .semibold))
                }
                Text(title).font(.system(size: 12, weight: .semibold))
            }
            .foregroundColor(accent ? Theme.accentInk : Theme.text)
            .padding(.horizontal, 11)
            .frame(height: 28)
            .background(accent ? Theme.accent : Theme.fill)
            .clipShape(RoundedRectangle(cornerRadius: Theme.radiusButton))
            .overlay(
                RoundedRectangle(cornerRadius: Theme.radiusButton)
                    .stroke(accent ? Color.clear : Theme.line2, lineWidth: 0.5)
            )
        }
        .buttonStyle(.plain)
    }
}

/// The app's own mark: the orange tile with a frame and a dune inside it.
struct AppMark: View {
    var size: CGFloat = 28

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: size * 0.28)
                .fill(LinearGradient(
                    colors: [Color(hex: 0xF2B25E), Color(hex: 0xD87B33), Color(hex: 0xB4531F)],
                    startPoint: .topLeading, endPoint: .bottomTrailing))
            RoundedRectangle(cornerRadius: size * 0.13)
                .fill(Color(hex: 0xFFF7EC).opacity(0.95))
                .frame(width: size * 0.60, height: size * 0.47)
                .offset(y: size * 0.03)
            Circle()
                .fill(Color(hex: 0xE39A4A))
                .frame(width: size * 0.10, height: size * 0.10)
                .offset(x: -size * 0.08, y: -size * 0.05)
        }
        .frame(width: size, height: size)
    }
}

struct VisualEffectBackground: NSViewRepresentable {
    var material: NSVisualEffectView.Material = .sidebar

    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.material = material
        view.blendingMode = .withinWindow
        view.state = .active
        return view
    }

    func updateNSView(_ nsView: NSVisualEffectView, context: Context) {
        nsView.material = material
    }
}
