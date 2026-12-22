import Foundation
import Combine
import SwiftUI
import AppKit
import QuickLookThumbnailing
import AVFoundation

// MARK: - Model

struct MediaItem: Identifiable, Codable, Hashable {
    var path: String
    var name: String
    var isVideo: Bool
    var duration: Double?

    var id: String { path }
    var url: URL { URL(fileURLWithPath: path) }
}

struct AssetScene: Identifiable, Codable, Hashable {
    var id: String
    var title: String
    var script: String
    var note: String
    var items: [MediaItem]
}

struct Project: Codable {
    var name: String
    var rootPath: String
    var scenes: [AssetScene]
    var favourites: [String]
    var used: [String]
}

enum SidebarPage: String {
    case scenes, notes, favourites, used
}

enum SortMode: String {
    case shot, name, newest
}

struct ViewerState: Identifiable {
    let id = UUID()
    var sceneID: String
    var index: Int
}

// MARK: - Reading a folder

enum MediaScanner {
    static let videoExt: Set<String> = ["mov", "mp4", "m4v", "avi", "mkv", "webm"]
    static let imageExt: Set<String> = ["png", "jpg", "jpeg", "heic", "heif", "tiff", "tif", "gif", "webp", "bmp"]

    static func isMedia(_ url: URL) -> Bool {
        let ext = url.pathExtension.lowercased()
        return videoExt.contains(ext) || imageExt.contains(ext)
    }

    static func scan(root: URL) -> [AssetScene] {
        let fm = FileManager.default
        guard let entries = try? fm.contentsOfDirectory(
            at: root,
            includingPropertiesForKeys: [.isDirectoryKey],
            options: [.skipsHiddenFiles]
        ) else { return [] }

        var folders: [URL] = []
        var loose: [URL] = []
        for entry in entries {
            let isDir = (try? entry.resourceValues(forKeys: [.isDirectoryKey]).isDirectory) ?? false
            if isDir {
                folders.append(entry)
            } else if isMedia(entry) {
                loose.append(entry)
            }
        }

        var scenes: [AssetScene] = []

        if !loose.isEmpty {
            scenes.append(makeScene(id: root.path, title: clean(root.lastPathComponent), files: loose))
        }

        let sortedFolders = folders.sorted {
            $0.lastPathComponent.localizedStandardCompare($1.lastPathComponent) == .orderedAscending
        }
        for folder in sortedFolders {
            let files = mediaFiles(in: folder)
            if files.isEmpty { continue }
            scenes.append(makeScene(id: folder.path, title: clean(folder.lastPathComponent), files: files))
        }

        let sections = scriptSections(root: root)
        if !sections.isEmpty {
            for index in scenes.indices {
                if let match = sections.first(where: { matches(scene: scenes[index].title, section: $0.title) }) {
                    scenes[index].script = match.body
                } else if sections.count == scenes.count {
                    scenes[index].script = sections[index].body
                }
            }
        }
        return scenes
    }

    static func mediaFiles(in folder: URL) -> [URL] {
        let fm = FileManager.default
        guard let items = try? fm.contentsOfDirectory(
            at: folder,
            includingPropertiesForKeys: [.isDirectoryKey],
            options: [.skipsHiddenFiles]
        ) else { return [] }
        return items.filter { isMedia($0) }.sorted {
            $0.lastPathComponent.localizedStandardCompare($1.lastPathComponent) == .orderedAscending
        }
    }

    static func makeScene(id: String, title: String, files: [URL]) -> AssetScene {
        let items = files.map { url -> MediaItem in
            MediaItem(
                path: url.path,
                name: url.lastPathComponent,
                isVideo: videoExt.contains(url.pathExtension.lowercased()),
                duration: nil
            )
        }
        return AssetScene(id: id, title: title, script: "", note: "", items: items)
    }

    static func clean(_ name: String) -> String {
        name.replacingOccurrences(of: "_", with: " ")
            .replacingOccurrences(of: "-", with: " ")
            .trimmingCharacters(in: .whitespaces)
    }

    static func matches(scene: String, section: String) -> Bool {
        let a = scene.lowercased().folding(options: [.diacriticInsensitive, .caseInsensitive], locale: nil)
        let b = section.lowercased().folding(options: [.diacriticInsensitive, .caseInsensitive], locale: nil)
        if a.isEmpty || b.isEmpty { return false }
        return a.contains(b) || b.contains(a)
    }

    /// A script file at the root, split on lines that start with '#'.
    static func scriptSections(root: URL) -> [(title: String, body: String)] {
        let names = ["script.md", "script.txt", "السيناريو.md", "السيناريو.txt", "السكربت.md", "السكربت.txt"]
        for name in names {
            let url = root.appendingPathComponent(name)
            guard let text = try? String(contentsOf: url, encoding: .utf8) else { continue }
            var result: [(title: String, body: String)] = []
            var currentTitle = ""
            var currentBody: [String] = []
            for line in text.components(separatedBy: .newlines) {
                if line.hasPrefix("#") {
                    if !currentTitle.isEmpty || !currentBody.isEmpty {
                        result.append((currentTitle, currentBody.joined(separator: "\n").trimmingCharacters(in: .whitespacesAndNewlines)))
                    }
                    currentTitle = String(line.drop(while: { $0 == "#" })).trimmingCharacters(in: .whitespaces)
                    currentBody = []
                } else {
                    currentBody.append(line)
                }
            }
            if !currentTitle.isEmpty || !currentBody.isEmpty {
                result.append((currentTitle, currentBody.joined(separator: "\n").trimmingCharacters(in: .whitespacesAndNewlines)))
            }
            return result
        }
        return []
    }
}

// MARK: - Thumbnails

final class Thumbs: ObservableObject {
    @Published private var images: [String: NSImage] = [:]
    private var pending: Set<String> = []
    private var failed: Set<String> = []

    private func key(_ item: MediaItem, _ size: CGFloat) -> String {
        "\(item.path)|\(Int(size))"
    }

    func image(_ item: MediaItem, size: CGFloat) -> NSImage? {
        images[key(item, size)]
    }

    func request(_ item: MediaItem, size: CGFloat) {
        let k = key(item, size)
        if images[k] != nil || pending.contains(k) || failed.contains(k) { return }
        pending.insert(k)

        let scale = NSScreen.main?.backingScaleFactor ?? 2
        let request = QLThumbnailGenerator.Request(
            fileAt: item.url,
            size: CGSize(width: size * 2, height: size * 2),
            scale: scale,
            representationTypes: .thumbnail
        )
        QLThumbnailGenerator.shared.generateBestRepresentation(for: request) { [weak self] representation, _ in
            guard let self = self else { return }
            DispatchQueue.main.async {
                self.pending.remove(k)
                if let representation = representation {
                    self.images[k] = representation.nsImage
                } else {
                    self.failed.insert(k)
                }
            }
        }
    }
}

// MARK: - Log

enum Log {
    static var url: URL { Store.supportDirectory.appendingPathComponent("log.txt") }

    static func write(_ line: String) {
        let stamp = ISO8601DateFormatter().string(from: Date())
        let text = "[\(stamp)] \(line)\n"
        let data = text.data(using: .utf8) ?? Data()
        let fm = FileManager.default
        if !fm.fileExists(atPath: url.path) {
            try? data.write(to: url)
            return
        }
        if let handle = try? FileHandle(forWritingTo: url) {
            handle.seekToEndOfFile()
            handle.write(data)
            try? handle.close()
        }
    }
}

// MARK: - Store

final class Store: ObservableObject {
    @Published var project: Project? {
        didSet { saveProject() }
    }
    @Published var lang: Lang = .ar {
        didSet { savePrefs() }
    }
    @Published var page: SidebarPage = .scenes
    @Published var search: String = ""
    @Published var sort: SortMode = .shot
    @Published var selectedScene: String?
    @Published var viewer: ViewerState?
    @Published var showSettings = false
    @Published var busy = false
    @Published var errorText: String?

    let thumbs = Thumbs()
    private var thumbsSink: AnyCancellable?

    init() {
        loadPrefs()
        loadProject()
        if selectedScene == nil {
            selectedScene = project?.scenes.first?.id
        }
        // A thumbnail arriving is a change the tiles have to see.
        thumbsSink = thumbs.objectWillChange.sink { [weak self] _ in
            self?.objectWillChange.send()
        }
    }

    // MARK: Files

    static var supportDirectory: URL {
        let fm = FileManager.default
        let base = fm.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? URL(fileURLWithPath: NSTemporaryDirectory())
        let dir = base.appendingPathComponent("VideoAssets", isDirectory: true)
        try? fm.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir
    }

    private func saveProject() {
        guard let project = project else { return }
        let url = Store.supportDirectory.appendingPathComponent("project.json")
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted]
        if let data = try? encoder.encode(project) {
            try? data.write(to: url, options: .atomic)
        }
    }

    private func loadProject() {
        let url = Store.supportDirectory.appendingPathComponent("project.json")
        guard let data = try? Data(contentsOf: url),
              let saved = try? JSONDecoder().decode(Project.self, from: data) else { return }
        let root = URL(fileURLWithPath: saved.rootPath)
        if FileManager.default.fileExists(atPath: root.path) {
            project = saved
        }
    }

    private func savePrefs() {
        let url = Store.supportDirectory.appendingPathComponent("prefs.json")
        let payload = ["lang": lang.rawValue]
        if let data = try? JSONEncoder().encode(payload) {
            try? data.write(to: url, options: .atomic)
        }
    }

    private func loadPrefs() {
        let url = Store.supportDirectory.appendingPathComponent("prefs.json")
        guard let data = try? Data(contentsOf: url),
              let payload = try? JSONDecoder().decode([String: String].self, from: data) else { return }
        if let raw = payload["lang"], let saved = Lang(rawValue: raw) {
            lang = saved
        }
    }

    // MARK: Opening a project

    func chooseFolder() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.allowsMultipleSelection = false
        panel.prompt = t("chooseFolder")
        panel.message = t("emptyTitle")
        if panel.runModal() == .OK, let url = panel.url {
            openFolder(url)
        }
    }

    func openFolder(_ url: URL) {
        busy = true
        Log.write("open folder: \(url.path)")
        DispatchQueue.global(qos: .userInitiated).async {
            let scenes = MediaScanner.scan(root: url)
            DispatchQueue.main.async {
                self.busy = false
                Log.write("scanned \(scenes.count) scenes, \(scenes.reduce(0) { $0 + $1.items.count }) items")
                if scenes.isEmpty {
                    self.errorText = self.t("noMedia")
                    return
                }
                self.project = Project(
                    name: url.lastPathComponent,
                    rootPath: url.path,
                    scenes: scenes,
                    favourites: [],
                    used: []
                )
                self.selectedScene = scenes.first?.id
                self.page = .scenes
                self.loadDurations()
            }
        }
    }

    func rescan() {
        guard let project = project else { return }
        let root = URL(fileURLWithPath: project.rootPath)
        busy = true
        let keptNotes = Dictionary(uniqueKeysWithValues: project.scenes.map { ($0.id, ($0.script, $0.note)) })
        DispatchQueue.global(qos: .userInitiated).async {
            var scenes = MediaScanner.scan(root: root)
            for index in scenes.indices {
                if let kept = keptNotes[scenes[index].id] {
                    if scenes[index].script.isEmpty { scenes[index].script = kept.0 }
                    scenes[index].note = kept.1
                }
            }
            DispatchQueue.main.async {
                self.busy = false
                if var current = self.project {
                    current.scenes = scenes
                    self.project = current
                }
            }
        }
    }

    func loadDurations() {
        guard let project = project else { return }
        for scene in project.scenes {
            for item in scene.items where item.isVideo && item.duration == nil {
                Task {
                    let asset: AVAsset = AVURLAsset(url: item.url)
                    if let time = try? await asset.load(.duration) {
                        let seconds = CMTimeGetSeconds(time)
                        if seconds.isFinite && seconds > 0 {
                            DispatchQueue.main.async { self.setDuration(path: item.path, seconds: seconds) }
                        }
                    }
                }
            }
        }
    }

    private func setDuration(path: String, seconds: Double) {
        guard var current = project else { return }
        for sceneIndex in current.scenes.indices {
            for itemIndex in current.scenes[sceneIndex].items.indices {
                if current.scenes[sceneIndex].items[itemIndex].path == path {
                    current.scenes[sceneIndex].items[itemIndex].duration = seconds
                }
            }
        }
        project = current
    }

    // MARK: Reading the model

    var scenes: [AssetScene] {
        project?.scenes ?? []
    }

    func scene(id: String?) -> AssetScene? {
        guard let id = id else { return nil }
        return scenes.first(where: { $0.id == id })
    }

    var currentScene: AssetScene? {
        scene(id: selectedScene) ?? scenes.first
    }

    func items(in scene: AssetScene) -> [MediaItem] {
        var list = scene.items
        let query = search.trimmingCharacters(in: .whitespaces).lowercased()
        if !query.isEmpty {
            list = list.filter { $0.name.lowercased().contains(query) }
        }
        switch sort {
        case .shot, .name:
            list.sort { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        case .newest:
            list.sort { a, b in
                let da = ((try? a.url.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate) ?? Date.distantPast
                let db = ((try? b.url.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate) ?? Date.distantPast
                return da > db
            }
        }
        return list
    }

    func marked(_ used: Bool) -> [MediaItem] {
        guard let project = project else { return [] }
        let paths = used ? project.used : project.favourites
        var result: [MediaItem] = []
        for scene in project.scenes {
            for item in scene.items where paths.contains(item.path) {
                result.append(item)
            }
        }
        return result
    }

    func isFavourite(_ item: MediaItem) -> Bool {
        project?.favourites.contains(item.path) ?? false
    }

    func isUsed(_ item: MediaItem) -> Bool {
        project?.used.contains(item.path) ?? false
    }

    func toggleFavourite(_ item: MediaItem) {
        guard var current = project else { return }
        if let index = current.favourites.firstIndex(of: item.path) {
            current.favourites.remove(at: index)
        } else {
            current.favourites.append(item.path)
        }
        project = current
    }

    func toggleUsed(_ item: MediaItem) {
        guard var current = project else { return }
        if let index = current.used.firstIndex(of: item.path) {
            current.used.remove(at: index)
        } else {
            current.used.append(item.path)
        }
        project = current
    }

    func setScript(sceneID: String, text: String) {
        guard var current = project else { return }
        for index in current.scenes.indices where current.scenes[index].id == sceneID {
            current.scenes[index].script = text
        }
        project = current
    }

    func setNote(sceneID: String, text: String) {
        guard var current = project else { return }
        for index in current.scenes.indices where current.scenes[index].id == sceneID {
            current.scenes[index].note = text
        }
        project = current
    }

    func revealInFinder(_ item: MediaItem) {
        NSWorkspace.shared.activateFileViewerSelecting([item.url])
    }

    func openLog() {
        Log.write("log opened")
        NSWorkspace.shared.activateFileViewerSelecting([Log.url])
    }

    // MARK: Viewer

    func openViewer(sceneID: String, index: Int) {
        viewer = ViewerState(sceneID: sceneID, index: index)
    }

    func stepViewer(_ delta: Int) {
        guard var state = viewer, let scene = scene(id: state.sceneID) else { return }
        let list = items(in: scene)
        if list.isEmpty { return }
        var next = state.index + delta
        if next < 0 { next = list.count - 1 }
        if next >= list.count { next = 0 }
        state.index = next
        viewer = state
    }

    func viewerItem() -> MediaItem? {
        guard let state = viewer, let scene = scene(id: state.sceneID) else { return nil }
        let list = items(in: scene)
        guard list.indices.contains(state.index) else { return nil }
        return list[state.index]
    }

    // MARK: Small formatting

    func durationText(_ item: MediaItem) -> String? {
        guard let seconds = item.duration, seconds > 0 else { return nil }
        let total = Int(seconds.rounded())
        return String(format: "%02d:%02d", total / 60, total % 60)
    }
}
