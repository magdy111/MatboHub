import SwiftUI
import AppKit

enum T {
    static let orange = Color(red: 1.00, green: 0.541, blue: 0.239)   // FF8A3D
    static let amber  = Color(red: 1.00, green: 0.624, blue: 0.039)   // FF9F0A
    static let teal   = Color(red: 0.176, green: 0.831, blue: 0.749)  // 2DD4BF
    static let text   = Color(red: 0.953, green: 0.965, blue: 0.976)
    static let muted  = Color.white.opacity(0.45)
    static let faint  = Color.white.opacity(0.10)

    static func ar(_ size: CGFloat, _ weight: Font.Weight = .regular) -> Font {
        let name: String
        switch weight {
        case .bold: name = "IBMPlexSansArabic-Bold"
        case .semibold: name = "IBMPlexSansArabic-SemiBold"
        case .medium: name = "IBMPlexSansArabic-Medium"
        default: name = "IBMPlexSansArabic-Regular"
        }
        return .custom(name, size: size)
    }

    static func num(_ size: CGFloat, _ weight: Font.Weight = .semibold) -> Font {
        .custom("Quicksand", size: size).weight(weight)
    }

    static func ui(_ size: CGFloat, _ weight: Font.Weight = .regular) -> Font {
        .system(size: size, weight: weight, design: .default)
    }
}

/// خلفية زجاجية من النظام نفسه.
struct GlassBackground: NSViewRepresentable {
    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.material = .hudWindow
        view.blendingMode = .behindWindow
        view.state = .active
        return view
    }
    func updateNSView(_ nsView: NSVisualEffectView, context: Context) {}
}

struct CardBackground: ViewModifier {
    var radius: CGFloat = 18
    func body(content: Content) -> some View {
        content
            .background(
                RoundedRectangle(cornerRadius: radius, style: .continuous)
                    .fill(LinearGradient(colors: [Color.white.opacity(0.075), Color.white.opacity(0.028)],
                                         startPoint: .top, endPoint: .bottom))
            )
            .overlay(
                RoundedRectangle(cornerRadius: radius, style: .continuous)
                    .strokeBorder(Color.white.opacity(0.09), lineWidth: 1)
            )
    }
}

extension View {
    func card(radius: CGFloat = 18) -> some View { modifier(CardBackground(radius: radius)) }
}

struct PrimaryButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(T.ar(11.5, .semibold))
            .foregroundColor(Color(red: 0.10, green: 0.055, blue: 0.02))
            .padding(.horizontal, 13)
            .frame(height: 32)
            .background(
                RoundedRectangle(cornerRadius: 11, style: .continuous)
                    .fill(LinearGradient(colors: [Color(red: 1.0, green: 0.596, blue: 0.329),
                                                  Color(red: 0.941, green: 0.455, blue: 0.157)],
                                         startPoint: .top, endPoint: .bottom))
            )
            .opacity(configuration.isPressed ? 0.85 : 1)
    }
}

struct GhostButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(T.ar(11.5, .semibold))
            .foregroundColor(Color.white.opacity(0.82))
            .padding(.horizontal, 13)
            .frame(height: 32)
            .background(RoundedRectangle(cornerRadius: 11, style: .continuous).fill(Color.white.opacity(0.07)))
            .overlay(RoundedRectangle(cornerRadius: 11, style: .continuous).strokeBorder(Color.white.opacity(0.10), lineWidth: 1))
            .opacity(configuration.isPressed ? 0.8 : 1)
    }
}

struct SquareButtonStyle: ButtonStyle {
    var active: Bool = false
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .foregroundColor(active ? Color(red: 1.0, green: 0.690, blue: 0.478) : Color.white.opacity(0.66))
            .frame(width: 32, height: 32)
            .background(
                RoundedRectangle(cornerRadius: 11, style: .continuous)
                    .fill(active ? T.orange.opacity(0.16) : Color.white.opacity(0.06))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 11, style: .continuous)
                    .strokeBorder(active ? T.orange.opacity(0.30) : Color.white.opacity(0.08), lineWidth: 1)
            )
    }
}

/// أيقونة التطبيق: حلقتان متقاطعتان = نقطتان والملف بينهما.
struct AppMark: View {
    var size: CGFloat = 20
    var body: some View {
        ZStack {
            Ellipse()
                .stroke(T.teal, lineWidth: max(1, size * 0.075))
                .frame(width: size * 0.80, height: size * 0.34)
                .rotationEffect(.degrees(-28))
            Ellipse()
                .stroke(T.amber, lineWidth: max(1, size * 0.075))
                .frame(width: size * 0.80, height: size * 0.34)
                .rotationEffect(.degrees(28))
            Circle()
                .fill(Color.white)
                .frame(width: size * 0.17)
        }
        .frame(width: size, height: size)
    }
}

struct Badge: View {
    let text: String
    let color: Color
    let fill: Color
    var body: some View {
        Text(text)
            .font(T.ar(10, .medium))
            .foregroundColor(color)
            .padding(.horizontal, 7)
            .padding(.vertical, 4)
            .background(Capsule().fill(fill))
    }
}
