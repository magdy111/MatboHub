import SwiftUI
import AppKit

// MARK: - One media tile

struct TileView: View {
    @EnvironmentObject var store: Store
    let item: MediaItem

    var body: some View {
        ZStack(alignment: .bottomLeading) {
            Theme.tile

            if let image = store.thumbs.image(item, size: 220) {
                Image(nsImage: image)
                    .resizable()
                    .scaledToFill()
            } else {
                Image(systemName: item.isVideo ? "film" : "photo")
                    .font(.system(size: 20))
                    .foregroundColor(Theme.text3)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }

            LinearGradient(
                colors: [Color.black.opacity(0), Color.black.opacity(0.72)],
                startPoint: .center,
                endPoint: .bottom
            )
            .frame(height: 46)

            Text(item.name)
                .font(.system(size: 9.8))
                .foregroundColor(.white)
                .lineLimit(1)
                .padding(.horizontal, 8)
                .padding(.bottom, 6)
        }
        .frame(height: 134)
        .clipShape(RoundedRectangle(cornerRadius: Theme.radiusCard))
        .overlay(RoundedRectangle(cornerRadius: Theme.radiusCard).stroke(Theme.line, lineWidth: 0.5))
        .overlay(alignment: .topTrailing) {
            if let duration = store.durationText(item) {
                Text(duration)
                    .font(.system(size: 9.5, weight: .semibold))
                    .foregroundColor(.white)
                    .padding(.horizontal, 5)
                    .frame(height: 16)
                    .background(Color.black.opacity(0.55))
                    .clipShape(Capsule())
                    .padding(6)
            }
        }
        .overlay(alignment: .topLeading) {
            if store.isFavourite(item) {
                Image(systemName: "star.fill")
                    .font(.system(size: 9))
                    .foregroundColor(Color(hex: 0xB8860B))
                    .frame(width: 18, height: 18)
                    .background(Color.white.opacity(0.94))
                    .clipShape(Circle())
                    .padding(6)
            }
        }
        .overlay(alignment: .bottomTrailing) {
            if store.isUsed(item) {
                Circle()
                    .fill(Theme.used)
                    .frame(width: 9, height: 9)
                    .overlay(Circle().stroke(Color.white.opacity(0.85), lineWidth: 0.8))
                    .padding(.trailing, 7)
                    .padding(.bottom, 24)
            }
        }
        .contentShape(RoundedRectangle(cornerRadius: Theme.radiusCard))
        .onDrag { NSItemProvider(contentsOf: item.url) ?? NSItemProvider() }
        .onAppear { store.thumbs.request(item, size: 220) }
        .contextMenu {
            Button(store.t("viewerFav")) { store.toggleFavourite(item) }
            Button(store.t("viewerUsed")) { store.toggleUsed(item) }
            Button(store.t("viewerFinder")) { store.revealInFinder(item) }
        }
    }
}

// MARK: - Script and note for the open scene

struct WordsPanel: View {
    @EnvironmentObject var store: Store
    @State private var editingScript = false
    @State private var scriptDraft = ""
    @State private var noteDraft = ""
    @State private var saveWork: DispatchWorkItem?

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            if let scene = store.currentScene {
                scriptCard(scene)
                noteCard(scene)
                hintCard
            }
        }
    }

    private func scriptCard(_ scene: AssetScene) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 8) {
                Text(store.t("script"))
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundColor(Theme.text)
                Spacer(minLength: 0)
                Text(scene.title)
                    .font(.system(size: 10))
                    .foregroundColor(Theme.text3)
                    .lineLimit(1)
                Button(editingScript ? store.t("done") : store.t("edit")) {
                    if editingScript {
                        store.setScript(sceneID: scene.id, text: scriptDraft)
                    } else {
                        scriptDraft = scene.script
                    }
                    editingScript.toggle()
                }
                .buttonStyle(.plain)
                .font(.system(size: 10.5, weight: .semibold))
                .foregroundColor(Theme.accent)
            }

            if editingScript {
                TextEditor(text: $scriptDraft)
                    .font(.system(size: 11.6))
                    .foregroundColor(Theme.text)
                    .scrollContentBackground(.hidden)
                    .frame(height: 120)
                    .padding(5)
                    .background(Theme.fill)
                    .clipShape(RoundedRectangle(cornerRadius: 7))
            } else if scene.script.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                Text(store.t("notesEmpty"))
                    .font(.system(size: 11.6))
                    .foregroundColor(Theme.text3)
            } else {
                VStack(alignment: .leading, spacing: 2) {
                    ForEach(Array(scriptLines(scene.script).enumerated()), id: \.offset) { index, line in
                        HStack(alignment: .top, spacing: 6) {
                            Text("\(index + 1)")
                                .font(.system(size: 9.5))
                                .foregroundColor(Theme.text3)
                                .frame(width: 12, alignment: .leading)
                                .padding(.top, 2)
                            Text(line)
                                .font(.system(size: 11.6))
                                .foregroundColor(Theme.text)
                                .fixedSize(horizontal: false, vertical: true)
                        }
                    }
                }
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Theme.card)
        .clipShape(RoundedRectangle(cornerRadius: Theme.radiusCard))
        .overlay(RoundedRectangle(cornerRadius: Theme.radiusCard).stroke(Theme.line, lineWidth: 0.5))
        .onAppear { scriptDraft = scene.script }
    }

    private func noteCard(_ scene: AssetScene) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text(store.t("note"))
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundColor(Theme.text)
                Spacer(minLength: 0)
                Text(store.t("saved"))
                    .font(.system(size: 10))
                    .foregroundColor(Theme.text3)
            }
            TextEditor(text: $noteDraft)
                .font(.system(size: 11.6))
                .foregroundColor(Theme.text)
                .scrollContentBackground(.hidden)
                .frame(minHeight: 150)
                .padding(5)
                .background(Theme.fill)
                .clipShape(RoundedRectangle(cornerRadius: 7))
                .onChange(of: noteDraft) { value in
                    saveWork?.cancel()
                    let work = DispatchWorkItem { store.setNote(sceneID: scene.id, text: value) }
                    saveWork = work
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.5, execute: work)
                }
            Text(store.t("autoSaved"))
                .font(.system(size: 10))
                .foregroundColor(Theme.text3)
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Theme.card)
        .clipShape(RoundedRectangle(cornerRadius: Theme.radiusCard))
        .overlay(RoundedRectangle(cornerRadius: Theme.radiusCard).stroke(Theme.line, lineWidth: 0.5))
        .onAppear { noteDraft = scene.note }
    }

    private var hintCard: some View {
        HStack(alignment: .top, spacing: 8) {
            Image(systemName: "hand.draw")
                .font(.system(size: 11))
                .foregroundColor(Theme.accent)
            Text(store.t("hint"))
                .font(.system(size: 10.5))
                .foregroundColor(Theme.text3)
                .fixedSize(horizontal: false, vertical: true)
        }
        .padding(11)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Theme.fill)
        .clipShape(RoundedRectangle(cornerRadius: Theme.radiusCard))
        .overlay(RoundedRectangle(cornerRadius: Theme.radiusCard).stroke(Theme.line, lineWidth: 0.5))
    }

    private func scriptLines(_ text: String) -> [String] {
        text.components(separatedBy: .newlines)
            .map { $0.trimmingCharacters(in: .whitespaces) }
            .filter { !$0.isEmpty }
    }
}

// MARK: - Nothing open yet

struct EmptyStateView: View {
    @EnvironmentObject var store: Store

    var body: some View {
        VStack(spacing: 10) {
            AppMark(size: 46)
            Text(store.t("emptyTitle"))
                .font(.system(size: 21, weight: .semibold))
                .foregroundColor(Theme.text)
            Text(store.t("emptyBody"))
                .font(.system(size: 12.2))
                .foregroundColor(Theme.text2)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 460)
                .fixedSize(horizontal: false, vertical: true)

            HStack(spacing: 10) {
                ActionButton(icon: "folder", title: store.t("chooseFolder"), accent: true) {
                    store.chooseFolder()
                }
                ActionButton(icon: "info.circle", title: store.t("whatItDoes")) {
                    store.showSettings = true
                }
            }
            .padding(.top, 6)

            VStack(alignment: .leading, spacing: 6) {
                bullet(store.t("emptyReadOnly"))
                bullet(store.t("emptyLocal"))
                bullet(store.t("emptyNoAccount"))
            }
            .padding(.top, 12)
        }
        .padding(30)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private func bullet(_ text: String) -> some View {
        HStack(alignment: .top, spacing: 7) {
            Circle().fill(Theme.text3).frame(width: 3, height: 3).padding(.top, 6)
            Text(text)
                .font(.system(size: 11.5))
                .foregroundColor(Theme.text3)
                .fixedSize(horizontal: false, vertical: true)
        }
    }
}

// MARK: - Enlarged media

struct ViewerOverlay: View {
    @EnvironmentObject var store: Store

    var body: some View {
        ZStack {
            Color.black.opacity(0.55)
                .ignoresSafeArea()
                .onTapGesture { store.viewer = nil }

            if let item = store.viewerItem() {
                VStack(spacing: 0) {
                    header(item)
                    picture(item)
                    strip
                    footer(item)
                }
                .frame(width: 900)
                .background(Theme.card.opacity(0.97))
                .clipShape(RoundedRectangle(cornerRadius: 16))
                .overlay(RoundedRectangle(cornerRadius: 16).stroke(Theme.line2, lineWidth: 0.5))
                .shadow(color: Color.black.opacity(0.55), radius: 40, x: 0, y: 24)
            }

            // Arrow keys step through the scene without showing a control for it.
            HStack(spacing: 0) {
                Button("") { store.stepViewer(-1) }
                    .keyboardShortcut(.leftArrow, modifiers: [])
                    .opacity(0)
                    .frame(width: 0, height: 0)
                Button("") { store.stepViewer(1) }
                    .keyboardShortcut(.rightArrow, modifiers: [])
                    .opacity(0)
                    .frame(width: 0, height: 0)
            }
        }
        .onExitCommand { store.viewer = nil }
    }

    private func header(_ item: MediaItem) -> some View {
        HStack(spacing: 10) {
            VStack(alignment: .leading, spacing: 1) {
                Text(item.name)
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundColor(Theme.text)
                Text(store.currentScene?.title ?? "")
                    .font(.system(size: 10.5))
                    .foregroundColor(Theme.text2)
            }
            Spacer(minLength: 0)
            if let state = store.viewer, let scene = store.scene(id: state.sceneID) {
                Pill(text: "\(state.index + 1) \(store.t("of")) \(store.items(in: scene).count)")
            }
            Button {
                store.viewer = nil
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundColor(Theme.text)
                    .frame(width: 26, height: 26)
                    .background(Theme.fill2)
                    .clipShape(Circle())
            }
            .buttonStyle(.plain)
        }
        .padding(.horizontal, 14)
        .frame(height: 46)
    }

    private func picture(_ item: MediaItem) -> some View {
        ZStack {
            Color.black
            if !item.isVideo, let full = NSImage(contentsOf: item.url) {
                Image(nsImage: full)
                    .resizable()
                    .scaledToFit()
            } else if let thumb = store.thumbs.image(item, size: 900) {
                Image(nsImage: thumb)
                    .resizable()
                    .scaledToFit()
            } else {
                Image(systemName: item.isVideo ? "film" : "photo")
                    .font(.system(size: 34))
                    .foregroundColor(Theme.text3)
                    .onAppear { store.thumbs.request(item, size: 900) }
            }
        }
        .frame(height: 500)
        .clipped()
        .overlay(alignment: .leading) {
            arrow("chevron.left") { store.stepViewer(store.lang == .ar ? 1 : -1) }
        }
        .overlay(alignment: .trailing) {
            arrow("chevron.right") { store.stepViewer(store.lang == .ar ? -1 : 1) }
        }
    }

    private func arrow(_ icon: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: icon)
                .font(.system(size: 15, weight: .semibold))
                .foregroundColor(.white)
                .frame(width: 38, height: 38)
                .background(Color.white.opacity(0.14))
                .clipShape(Circle())
        }
        .buttonStyle(.plain)
        .padding(.horizontal, 14)
    }

    private var strip: some View {
        HStack(spacing: 6) {
            if let state = store.viewer, let scene = store.scene(id: state.sceneID) {
                let list = store.items(in: scene)
                ForEach(Array(list.prefix(9).enumerated()), id: \.element.id) { index, item in
                    Group {
                        if let thumb = store.thumbs.image(item, size: 160) {
                            Image(nsImage: thumb).resizable().scaledToFill()
                        } else {
                            Theme.fill
                        }
                    }
                    .frame(width: 72, height: 42)
                    .clipped()
                    .clipShape(RoundedRectangle(cornerRadius: 5))
                    .overlay(
                        RoundedRectangle(cornerRadius: 5)
                            .stroke(index == state.index ? Theme.accent : Theme.line, lineWidth: index == state.index ? 1.5 : 0.5)
                    )
                    .opacity(index == state.index ? 1 : 0.62)
                    .onTapGesture {
                        var next = state
                        next.index = index
                        store.viewer = next
                    }
                    .onAppear { store.thumbs.request(item, size: 160) }
                }
            }
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
        .background(Color.black.opacity(0.25))
    }

    private func footer(_ item: MediaItem) -> some View {
        HStack(spacing: 9) {
            Button {
                store.toggleFavourite(item)
            } label: {
                label(store.isFavourite(item) ? store.t("viewerFavOn") : store.t("viewerFav"), icon: "star")
            }
            .buttonStyle(.plain)

            Button {
                store.toggleUsed(item)
            } label: {
                label(store.isUsed(item) ? store.t("viewerUsedOn") : store.t("viewerUsed"), icon: "checkmark.circle")
            }
            .buttonStyle(.plain)

            Button {
                store.revealInFinder(item)
            } label: {
                label(store.t("viewerFinder"), icon: "eye")
            }
            .buttonStyle(.plain)

            Button {
                store.viewer = nil
            } label: {
                label(store.t("viewerDrag"), icon: "hand.draw")
            }
            .buttonStyle(.plain)

            Spacer(minLength: 0)

            Text("← →  ·  esc")
                .font(.system(size: 10))
                .foregroundColor(Theme.text3)
        }
        .padding(.horizontal, 14)
        .frame(height: 48)
    }

    private func label(_ text: String, icon: String) -> some View {
        HStack(spacing: 6) {
            Image(systemName: icon).font(.system(size: 11, weight: .semibold))
            Text(text).font(.system(size: 11.5, weight: .semibold))
        }
        .foregroundColor(Theme.text)
        .padding(.horizontal, 10)
        .frame(height: 27)
        .background(Theme.fill2)
        .clipShape(RoundedRectangle(cornerRadius: 7))
    }
}

// MARK: - Settings

struct SettingsSheet: View {
    @EnvironmentObject var store: Store

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(spacing: 9) {
                AppMark(size: 30)
                VStack(alignment: .leading, spacing: 1) {
                    Text(store.t("brand"))
                        .font(.system(size: 14, weight: .semibold))
                    Text("0.1.0 · macOS")
                        .font(.system(size: 10.5))
                        .foregroundColor(Theme.text2)
                }
            }

            VStack(alignment: .leading, spacing: 6) {
                Text(store.t("language"))
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundColor(Theme.text2)
                Picker("", selection: $store.lang) {
                    Text("العربية").tag(Lang.ar)
                    Text("English").tag(Lang.en)
                }
                .pickerStyle(.segmented)
                .labelsHidden()
            }

            VStack(alignment: .leading, spacing: 6) {
                Text(store.t("folder"))
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundColor(Theme.text2)
                Text(store.project?.rootPath ?? "—")
                    .font(.system(size: 10.5))
                    .foregroundColor(Theme.text3)
                    .lineLimit(2)
                HStack(spacing: 8) {
                    ActionButton(icon: "folder", title: store.t("changeFolder"), accent: true) {
                        store.chooseFolder()
                    }
                    ActionButton(icon: "arrow.clockwise", title: store.t("rescan")) {
                        store.rescan()
                    }
                }
            }

            HStack {
                Text(store.t("readOnly") + " · " + store.t("emptyNoAccount"))
                    .font(.system(size: 10))
                    .foregroundColor(Theme.text3)
                Spacer()
                ActionButton(title: store.t("close")) { store.showSettings = false }
            }
        }
        .padding(22)
        .frame(width: 460)
        .background(Theme.content)
        .preferredColorScheme(.dark)
    }
}
