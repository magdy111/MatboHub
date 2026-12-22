import SwiftUI

struct RootView: View {
    @EnvironmentObject var store: Store

    var body: some View {
        ZStack {
            Theme.wall.ignoresSafeArea()
            HStack(spacing: 0) {
                SidebarView()
                ContentView()
                    .padding(6)
            }
        }
        .frame(minWidth: 980, minHeight: 640)
        .overlay {
            if store.viewer != nil {
                ViewerOverlay()
                    .environmentObject(store)
            }
        }
        .sheet(isPresented: $store.showSettings) {
            SettingsSheet()
                .environmentObject(store)
                .environment(\.layoutDirection, store.lang == .ar ? .rightToLeft : .leftToRight)
        }
    }
}

// MARK: - Sidebar

struct SidebarView: View {
    @EnvironmentObject var store: Store

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 9) {
                AppMark(size: 28)
                VStack(alignment: .leading, spacing: 1) {
                    Text(store.t("brand"))
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundColor(Theme.text)
                    Text(store.project?.name ?? store.t("noProject"))
                        .font(.system(size: 10.5))
                        .foregroundColor(Theme.text2)
                        .lineLimit(1)
                }
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 8)
            .frame(height: 34)

            VStack(spacing: 1) {
                navRow(.scenes, icon: "film", title: store.t("scenes"), count: store.scenes.count)
                navRow(.notes, icon: "text.alignleft", title: store.t("notes"), count: notesCount)
                navRow(.favourites, icon: "star", title: store.t("favourites"), count: store.project?.favourites.count ?? 0)
                navRow(.used, icon: "checkmark.circle", title: store.t("used"), count: store.project?.used.count ?? 0)
            }
            .padding(.top, 10)

            Text(store.t("scenes"))
                .font(.system(size: 10, weight: .semibold))
                .foregroundColor(Theme.text3)
                .padding(.horizontal, 9)
                .padding(.top, 18)
                .padding(.bottom, 5)

            ScrollView(showsIndicators: false) {
                VStack(spacing: 1) {
                    ForEach(Array(store.scenes.enumerated()), id: \.element.id) { index, scene in
                        sceneRow(index: index, scene: scene)
                    }
                }
            }

            Spacer(minLength: 8)

            Rectangle().fill(Theme.line).frame(height: 1).padding(.horizontal, 9)

            Button {
                store.showSettings = true
            } label: {
                rowLabel(icon: "gearshape", title: store.t("settings"), count: nil, active: false)
            }
            .buttonStyle(.plain)
            .padding(.top, 4)

            Button {
                if let root = store.project?.rootPath {
                    store.revealInFinder(MediaItem(path: root, name: "", isVideo: false))
                }
            } label: {
                rowLabel(icon: "doc.text", title: store.t("log"), count: nil, active: false)
            }
            .buttonStyle(.plain)
            .disabled(store.project == nil)
            .opacity(store.project == nil ? 0.45 : 1)

            Text(store.t("readOnly") + " · " + store.t("emptyNoAccount"))
                .font(.system(size: 9.5))
                .foregroundColor(Theme.text3)
                .lineLimit(2)
                .padding(.horizontal, 9)
                .padding(.top, 9)
                .padding(.bottom, 4)
        }
        .padding(.top, 42)
        .padding(.horizontal, 10)
        .padding(.bottom, 10)
        .frame(width: 240)
        .background(.ultraThinMaterial)
    }

    private var notesCount: Int {
        store.scenes.filter { !$0.note.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }.count
    }

    private func rowLabel(icon: String, title: String, count: Int?, active: Bool) -> some View {
        HStack(spacing: 9) {
            Image(systemName: icon)
                .font(.system(size: 12.5))
                .frame(width: 16)
                .foregroundColor(active ? Theme.accent : Theme.text2)
            Text(title)
                .font(.system(size: 13, weight: active ? .semibold : .regular))
                .foregroundColor(Theme.text)
                .lineLimit(1)
            Spacer(minLength: 0)
            if let count = count {
                Text("\(count)")
                    .font(.system(size: 10.5, weight: .semibold))
                    .foregroundColor(active ? Theme.accentInk : Theme.text2)
                    .padding(.horizontal, 5)
                    .frame(minWidth: 18, minHeight: 17)
                    .background(active ? Theme.accent : Theme.fill)
                    .clipShape(Capsule())
            }
        }
        .padding(.horizontal, 9)
        .frame(height: 29)
        .background(active ? Theme.sel : Color.clear)
        .clipShape(RoundedRectangle(cornerRadius: 7))
        .contentShape(Rectangle())
    }

    private func navRow(_ target: Page, icon: String, title: String, count: Int) -> some View {
        Button {
            store.page = target
        } label: {
            rowLabel(icon: icon, title: title, count: count, active: store.page == target)
        }
        .buttonStyle(.plain)
    }

    private func sceneRow(index: Int, scene: Scene) -> some View {
        let active = store.selectedScene == scene.id
        return Button {
            store.selectedScene = scene.id
            store.page = .scenes
        } label: {
            HStack(spacing: 8) {
                Text("\(index + 1)")
                    .font(.system(size: 10))
                    .foregroundColor(Theme.text3)
                    .frame(width: 12, alignment: .leading)
                Text(scene.title)
                    .font(.system(size: 12.5, weight: active ? .semibold : .regular))
                    .foregroundColor(Theme.text)
                    .lineLimit(1)
                Spacer(minLength: 0)
                Text("\(scene.items.count)")
                    .font(.system(size: 10.5))
                    .foregroundColor(Theme.text3)
            }
            .padding(.horizontal, 9)
            .frame(height: 27)
            .background(active ? Theme.sel : Color.clear)
            .clipShape(RoundedRectangle(cornerRadius: 7))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}

// MARK: - Content

struct ContentView: View {
    @EnvironmentObject var store: Store

    var body: some View {
        VStack(spacing: 0) {
            toolbar
            Rectangle().fill(Theme.line).frame(height: 1)
            if store.project == nil {
                EmptyStateView()
            } else {
                pageBody
            }
        }
        .background(Theme.content)
        .clipShape(RoundedRectangle(cornerRadius: Theme.radiusPanel))
        .overlay(
            RoundedRectangle(cornerRadius: Theme.radiusPanel)
                .stroke(Theme.line, lineWidth: 0.5)
        )
    }

    private var toolbar: some View {
        HStack(spacing: 10) {
            HStack(spacing: 6) {
                Image(systemName: "folder").font(.system(size: 11.5)).foregroundColor(Theme.text3)
                Text(store.project?.name ?? store.t("noProject"))
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundColor(Theme.text2)
                    .lineLimit(1)
            }

            Spacer(minLength: 8)

            HStack(spacing: 7) {
                Image(systemName: "magnifyingglass")
                    .font(.system(size: 11))
                    .foregroundColor(Theme.text3)
                TextField(store.t("search"), text: $store.search)
                    .textFieldStyle(.plain)
                    .font(.system(size: 12.5))
                    .foregroundColor(Theme.text)
            }
            .padding(.horizontal, 9)
            .frame(width: 290, height: 28)
            .background(Theme.fill)
            .clipShape(RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).stroke(Theme.line2, lineWidth: 0.5))

            Spacer(minLength: 8)

            HStack(spacing: 9) {
                Text(store.busy ? "…" : store.t("read"))
                    .font(.system(size: 11.5))
                    .foregroundColor(Theme.text3)
                    .lineLimit(1)
                Pill(text: store.t("readOnly"), strong: true)
                Button {
                    store.lang = store.lang == .ar ? .en : .ar
                } label: {
                    Pill(text: store.lang == .ar ? "EN" : "ع")
                }
                .buttonStyle(.plain)
            }
        }
        .padding(.horizontal, 16)
        .padding(store.lang == .ar ? .trailing : .leading, 72)
        .frame(height: 52)
    }

    @ViewBuilder
    private var pageBody: some View {
        switch store.page {
        case .scenes:
            ScenesPage()
        case .notes:
            NotesPage()
        case .favourites:
            MarksPage(used: false)
        case .used:
            MarksPage(used: true)
        }
    }
}

// MARK: - Scenes page

struct ScenesPage: View {
    @EnvironmentObject var store: Store

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            header
            HStack(alignment: .top, spacing: 16) {
                grid
                WordsPanel()
                    .frame(width: 300)
                    .id(scene?.id ?? "none")
            }
        }
        .padding(.horizontal, 24)
        .padding(.top, 6)
        .padding(.bottom, 16)
    }

    private var scene: Scene? { store.currentScene }

    private var header: some View {
        HStack(alignment: .bottom, spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                Text(store.project?.name ?? "")
                    .font(.system(size: 11.5))
                    .foregroundColor(Theme.text2)
                Text(scene?.title ?? store.t("noProject"))
                    .font(.system(size: 21, weight: .semibold))
                    .foregroundColor(Theme.text)
                Text(counts)
                    .font(.system(size: 11.5))
                    .foregroundColor(Theme.text2)
            }
            Spacer(minLength: 8)
            HStack(spacing: 8) {
                Menu {
                    Button(store.t("sortShot")) { store.sort = .shot }
                    Button(store.t("sortName")) { store.sort = .name }
                    Button(store.t("sortNewest")) { store.sort = .newest }
                } label: {
                    Text(sortTitle)
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundColor(Theme.text)
                        .padding(.horizontal, 11)
                        .frame(height: 28)
                        .background(Theme.fill)
                        .clipShape(RoundedRectangle(cornerRadius: Theme.radiusButton))
                        .overlay(RoundedRectangle(cornerRadius: Theme.radiusButton).stroke(Theme.line2, lineWidth: 0.5))
                }
                .menuStyle(.borderlessButton)
                .menuIndicator(.hidden)
                .fixedSize()

                ActionButton(icon: "arrow.clockwise", title: store.t("rescan")) {
                    store.rescan()
                }
            }
        }
        .padding(.bottom, 14)
    }

    private var sortTitle: String {
        switch store.sort {
        case .shot: return store.t("sortShot")
        case .name: return store.t("sortName")
        case .newest: return store.t("sortNewest")
        }
    }

    private var counts: String {
        guard let scene = scene else { return "" }
        let total = scene.items.count
        let clips = scene.items.filter { $0.isVideo }.count
        let used = scene.items.filter { store.isUsed($0) }.count
        return "\(total) \(store.t("items")) · \(clips) \(store.t("clips")) · \(used) \(store.t("usedMarks"))"
    }

    @ViewBuilder
    private var grid: some View {
        ScrollView(showsIndicators: true) {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 188, maximum: 260), spacing: 10)], spacing: 10) {
                ForEach(Array(gridItems.enumerated()), id: \.element.id) { index, item in
                    TileView(item: item)
                        .onTapGesture {
                            store.openViewer(sceneID: scene?.id ?? "", index: index)
                        }
                }
            }
            .padding(.bottom, 8)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private var gridItems: [MediaItem] {
        guard let scene = scene else { return [] }
        return store.items(in: scene)
    }
}

// MARK: - Notes page

struct NotesPage: View {
    @EnvironmentObject var store: Store

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Text(store.t("notes"))
                .font(.system(size: 21, weight: .semibold))
                .foregroundColor(Theme.text)
                .padding(.bottom, 12)
            ScrollView {
                VStack(spacing: 10) {
                    ForEach(store.scenes) { scene in
                        SceneNoteCard(scene: scene)
                    }
                }
                .padding(.bottom, 12)
            }
        }
        .padding(.horizontal, 24)
        .padding(.top, 10)
        .padding(.bottom, 16)
    }
}

struct SceneNoteCard: View {
    @EnvironmentObject var store: Store
    let scene: Scene
    @State private var draft: String = ""
    @State private var pending: DispatchWorkItem?

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text(scene.title)
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundColor(Theme.text)
                Spacer()
                Text("\(scene.items.count)")
                    .font(.system(size: 10.5))
                    .foregroundColor(Theme.text3)
            }
            TextEditor(text: $draft)
                .font(.system(size: 12))
                .foregroundColor(Theme.text)
                .scrollContentBackground(.hidden)
                .frame(height: 76)
                .padding(6)
                .background(Theme.fill)
                .clipShape(RoundedRectangle(cornerRadius: 8))
                .onChange(of: draft) { value in
                    pending?.cancel()
                    let work = DispatchWorkItem { store.setNote(sceneID: scene.id, text: value) }
                    pending = work
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.5, execute: work)
                }
        }
        .padding(12)
        .background(Theme.card)
        .clipShape(RoundedRectangle(cornerRadius: Theme.radiusCard))
        .overlay(RoundedRectangle(cornerRadius: Theme.radiusCard).stroke(Theme.line, lineWidth: 0.5))
        .onAppear { draft = scene.note }
    }
}

// MARK: - Favourites / Used

struct MarksPage: View {
    @EnvironmentObject var store: Store
    let used: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text(store.t(used ? "used" : "favourites"))
                    .font(.system(size: 21, weight: .semibold))
                    .foregroundColor(Theme.text)
                Spacer()
                Text("\(list.count)")
                    .font(.system(size: 11.5))
                    .foregroundColor(Theme.text3)
            }
            .padding(.bottom, 12)

            if list.isEmpty {
                Text(store.t(used ? "usedEmpty" : "favouritesEmpty"))
                    .font(.system(size: 12))
                    .foregroundColor(Theme.text3)
                Spacer()
            } else {
                ScrollView {
                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 188, maximum: 260), spacing: 10)], spacing: 10) {
                        ForEach(list) { item in
                            TileView(item: item)
                                .onTapGesture {
                                    open(item)
                                }
                        }
                    }
                    .padding(.bottom, 10)
                }
            }
        }
        .padding(.horizontal, 24)
        .padding(.top, 10)
        .padding(.bottom, 16)
    }

    private var list: [MediaItem] {
        store.marked(used)
    }

    private func open(_ item: MediaItem) {
        guard let scene = store.scenes.first(where: { $0.items.contains(where: { $0.path == item.path }) }) else { return }
        let index = store.items(in: scene).firstIndex(where: { $0.path == item.path }) ?? 0
        store.openViewer(sceneID: scene.id, index: index)
    }
}
