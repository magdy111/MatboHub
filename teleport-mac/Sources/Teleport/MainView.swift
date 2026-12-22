import SwiftUI
import AppKit
import UniformTypeIdentifiers

struct MainView: View {
    @ObservedObject var engine: TransferEngine
    @ObservedObject private var mini = MiniBarController.shared
    @AppStorage("lang") private var lang: String = "ar"
    @State private var isTargeted = false

    private var l: L { L(lang) }

    var body: some View {
        ZStack {
            GlassBackground().ignoresSafeArea()
            LinearGradient(colors: [Color.black.opacity(0.50), Color.black.opacity(0.72)],
                           startPoint: .top, endPoint: .bottom)
                .ignoresSafeArea()

            VStack(spacing: 0) {
                header
                if engine.items.isEmpty {
                    emptyState
                } else {
                    transferView
                }
            }
            .padding(.horizontal, 14)
            .padding(.bottom, 12)
        }
        .frame(width: 420, height: 580)
        .environment(\.layoutDirection, l.isArabic ? .rightToLeft : .leftToRight)
        .background(WindowConfigurator())
        .onDrop(of: [UTType.fileURL], isTargeted: $isTargeted) { providers in
            for provider in providers {
                provider.loadItem(forTypeIdentifier: UTType.fileURL.identifier, options: nil) { item, _ in
                    var url: URL?
                    if let data = item as? Data {
                        url = URL(dataRepresentation: data, relativeTo: nil)
                    } else if let direct = item as? URL {
                        url = direct
                    }
                    if let url = url {
                        DispatchQueue.main.async { engine.add([url]) }
                    }
                }
            }
            return true
        }
    }

    // MARK: - header

    private var header: some View {
        HStack(spacing: 9) {
            Color.clear.frame(width: 58, height: 1)
            AppMark(size: 20)
            Text(l.appName)
                .font(T.ar(13, .semibold))
                .foregroundColor(T.text)
            Spacer()
            Menu {
                Button(l.chooseFiles) { engine.chooseFiles() }
                Button(l.chooseDestination) { engine.chooseDestination() }
                Divider()
                Button(l.miniBar) { MiniBarController.shared.toggle(engine: engine) }
                Button(l.openDestination) { engine.revealDestination() }
                Divider()
                Button(l.log) { engine.revealLog() }
                Button(l.isArabic ? "English" : "العربية") {
                    lang = l.isArabic ? "en" : "ar"
                }
                Divider()
                Button(l.quit) { NSApp.terminate(nil) }
            } label: {
                Image(systemName: "ellipsis")
                    .font(.system(size: 11, weight: .bold))
                    .foregroundColor(T.muted)
                    .frame(width: 24, height: 24)
                    .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color.white.opacity(0.06)))
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .frame(width: 26)
        }
        .padding(.top, 12)
        .padding(.bottom, 8)
    }

    // MARK: - transfer

    private var transferView: some View {
        VStack(spacing: 0) {
            hero
            filesHeader
            fileList
            footer
        }
    }

    private var hero: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 6) {
                Image(systemName: "folder")
                    .font(.system(size: 11, weight: .medium))
                    .foregroundColor(Color(red: 1.0, green: 0.690, blue: 0.478))
                Text(l.to)
                    .font(T.ar(11, .regular))
                    .foregroundColor(Color.white.opacity(0.62))
                Text(engine.destination?.path ?? "—")
                    .font(T.num(11, .medium))
                    .foregroundColor(Color.white.opacity(0.72))
                    .lineLimit(1)
                    .truncationMode(.middle)
                Spacer(minLength: 4)
                Button {
                    engine.chooseDestination()
                } label: {
                    Image(systemName: "chevron.down")
                        .font(.system(size: 9, weight: .semibold))
                        .foregroundColor(T.muted)
                }
                .buttonStyle(.plain)
            }

            HStack(alignment: .bottom) {
                VStack(alignment: .leading, spacing: 4) {
                    HStack(alignment: .firstTextBaseline, spacing: 5) {
                        Text(speedParts(engine.speed).0)
                            .font(T.num(30, .bold))
                            .foregroundColor(.white)
                        Text(speedParts(engine.speed).1)
                            .font(T.num(12, .semibold))
                            .foregroundColor(Color.white.opacity(0.5))
                    }
                    Text(l.speedNow)
                        .font(T.ar(10.5, .regular))
                        .foregroundColor(T.muted)
                }
                Spacer()
                VStack(alignment: .trailing, spacing: 5) {
                    Text("\(Int(engine.progress * 100))%")
                        .font(T.num(15, .semibold))
                        .foregroundColor(Color.white.opacity(0.92))
                    Text("\(l.eta(engine.remainingSeconds)) · \(l.filesCount(engine.doneCount, engine.items.count))")
                        .font(T.ar(10.5, .regular))
                        .foregroundColor(T.muted)
                }
            }
            .padding(.top, 10)

            SpeedGraph(samples: engine.samples)
                .frame(height: 84)
                .padding(.top, 6)

            HStack {
                Text("0")
                Spacer()
                Text("\(speedParts(engine.maxSample).0) \(speedParts(engine.maxSample).1)")
            }
            .font(T.num(9.5, .medium))
            .foregroundColor(Color.white.opacity(0.30))
            .padding(.top, 2)
        }
        .padding(13)
        .card()
    }

    private var filesHeader: some View {
        HStack(spacing: 8) {
            Text(l.files)
                .font(T.ar(11.5, .semibold))
                .foregroundColor(Color.white.opacity(0.78))
            Text("\(engine.doneCount) / \(engine.items.count)")
                .font(T.num(10.5, .semibold))
                .foregroundColor(T.orange)
                .padding(.horizontal, 7)
                .padding(.vertical, 3)
                .background(Capsule().fill(T.orange.opacity(0.12)))
            Spacer()
        }
        .padding(.top, 12)
        .padding(.bottom, 4)
        .padding(.horizontal, 2)
    }

    private var fileList: some View {
        ScrollView {
            LazyVStack(spacing: 0) {
                ForEach(engine.items) { item in
                    fileRow(item)
                }
            }
        }
        .frame(maxHeight: 190)
    }

    private func fileRow(_ item: TransferItem) -> some View {
        HStack(spacing: 10) {
            Image(nsImage: NSWorkspace.shared.icon(forFile: item.source.path))
                .resizable()
                .frame(width: 22, height: 22)
            VStack(alignment: .leading, spacing: 3) {
                Text(item.name)
                    .font(T.ar(11.5, .medium))
                    .foregroundColor(Color.white.opacity(0.90))
                    .lineLimit(1)
                    .truncationMode(.middle)
                Text("\(formatBytes(item.size)) · \(item.source.pathExtension.uppercased())")
                    .font(T.num(10, .medium))
                    .foregroundColor(Color.white.opacity(0.40))
            }
            Spacer(minLength: 6)
            stateView(item)
        }
        .frame(height: 40)
        .padding(.horizontal, 2)
        .overlay(
            Rectangle()
                .fill(Color.white.opacity(0.06))
                .frame(height: 1)
                .frame(maxHeight: .infinity, alignment: .top)
        )
    }

    @ViewBuilder
    private func stateView(_ item: TransferItem) -> some View {
        switch item.state {
        case .done:
            Badge(text: l.done, color: Color(red: 0.482, green: 0.890, blue: 0.812), fill: T.teal.opacity(0.12))
        case .waiting:
            Badge(text: l.waiting, color: Color.white.opacity(0.45), fill: Color.white.opacity(0.05))
        case .skipped:
            Badge(text: l.skip, color: Color.white.opacity(0.45), fill: Color.white.opacity(0.05))
        case .failed:
            Badge(text: l.failed, color: Color(red: 1.0, green: 0.690, blue: 0.478), fill: T.orange.opacity(0.13))
        case .active:
            HStack(spacing: 7) {
                ZStack(alignment: .leading) {
                    Capsule().fill(Color.white.opacity(0.12)).frame(width: 54, height: 3)
                    Capsule().fill(T.orange).frame(width: CGFloat(max(2, 54 * item.progress)), height: 3)
                }
                Text("\(Int(item.progress * 100))%")
                    .font(T.num(10, .semibold))
                    .foregroundColor(Color.white.opacity(0.70))
                    .frame(width: 28, alignment: .trailing)
            }
        }
    }

    private var footer: some View {
        HStack(spacing: 8) {
            Button(engine.isRunning && !engine.isPaused ? l.pause : l.resume) {
                if engine.isRunning && !engine.isPaused {
                    engine.pause()
                } else {
                    engine.start()
                }
            }
            .buttonStyle(PrimaryButtonStyle())

            Button(l.cancel) {
                if engine.isRunning { engine.cancel() } else { engine.removeAll() }
            }
            .buttonStyle(GhostButtonStyle())

            Spacer()

            Button {
                mini.toggle(engine: engine)
            } label: {
                Image(systemName: "rectangle.compress.vertical")
                    .font(.system(size: 12, weight: .medium))
            }
            .buttonStyle(SquareButtonStyle(active: mini.isVisible))

            Button {
                engine.revealDestination()
            } label: {
                Image(systemName: "folder")
                    .font(.system(size: 12, weight: .medium))
            }
            .buttonStyle(SquareButtonStyle())
        }
        .padding(.top, 10)
    }

    // MARK: - empty state

    private var emptyState: some View {
        VStack(spacing: 0) {
            Spacer(minLength: 8)
            ZStack {
                RoundedRectangle(cornerRadius: 22, style: .continuous)
                    .fill(Color.white.opacity(0.05))
                    .frame(width: 78, height: 78)
                AppMark(size: 44)
            }
            .overlay(
                RoundedRectangle(cornerRadius: 22, style: .continuous)
                    .strokeBorder(Color.white.opacity(0.12), lineWidth: 1)
                    .frame(width: 78, height: 78)
            )
            .shadow(color: T.orange.opacity(0.25), radius: 18, y: 8)

            Text(l.dropHere)
                .font(T.ar(14, .semibold))
                .foregroundColor(.white)
                .padding(.top, 16)

            Text(l.dropSub)
                .font(T.ar(11, .regular))
                .foregroundColor(Color.white.opacity(0.50))
                .multilineTextAlignment(.center)
                .lineSpacing(3)
                .padding(.top, 5)

            Text(l.or)
                .font(T.ar(10.5, .regular))
                .foregroundColor(Color.white.opacity(0.35))
                .padding(.top, 12)

            Button(l.chooseFiles) { engine.chooseFiles() }
                .buttonStyle(GhostButtonStyle())
                .padding(.top, 8)

            HStack(spacing: 6) {
                ForEach(engine.recent.prefix(2), id: \.self) { path in
                    Button {
                        engine.setDestination(URL(fileURLWithPath: path))
                    } label: {
                        Text((path as NSString).lastPathComponent)
                            .font(T.ar(10.5, .medium))
                            .foregroundColor(Color.white.opacity(0.70))
                            .padding(.horizontal, 9)
                            .padding(.vertical, 6)
                            .background(Capsule().fill(Color.white.opacity(0.055)))
                            .overlay(Capsule().strokeBorder(Color.white.opacity(0.08), lineWidth: 1))
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.top, 14)

            Spacer()

            HStack {
                Button(l.openDestination) { engine.revealDestination() }
                    .buttonStyle(GhostButtonStyle())
                Spacer()
                Button {
                    engine.revealLog()
                } label: {
                    Image(systemName: "doc.text")
                        .font(.system(size: 12, weight: .medium))
                }
                .buttonStyle(SquareButtonStyle())
            }
            .padding(.top, 10)
        }
        .frame(maxHeight: .infinity)
        .padding(18)
        .card(radius: 20)
    }
}

/// يجهّز النافذة: شريط عنوان شفاف، خلفية شفافة، حجم ثابت.
struct WindowConfigurator: NSViewRepresentable {
    func makeNSView(context: Context) -> NSView {
        let view = NSView()
        DispatchQueue.main.async {
            guard let window = view.window else { return }
            window.titlebarAppearsTransparent = true
            window.titleVisibility = .hidden
            window.isMovableByWindowBackground = true
            window.backgroundColor = .clear
            window.isOpaque = false
            window.hasShadow = true
            window.minSize = NSSize(width: 420, height: 580)
        }
        return view
    }
    func updateNSView(_ nsView: NSView, context: Context) {}
}
