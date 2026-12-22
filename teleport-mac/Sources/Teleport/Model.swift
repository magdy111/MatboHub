import Foundation
import AppKit

enum ItemState: Equatable {
    case waiting
    case active
    case done
    case failed(String)
    case skipped
}

struct TransferItem: Identifiable, Equatable {
    let id: UUID
    let source: URL
    var size: Int64
    var copied: Int64
    var state: ItemState

    init(id: UUID = UUID(), source: URL, size: Int64 = 0, copied: Int64 = 0, state: ItemState = .waiting) {
        self.id = id
        self.source = source
        self.size = size
        self.copied = copied
        self.state = state
    }

    var name: String { source.lastPathComponent }
    var progress: Double { size > 0 ? min(1.0, Double(copied) / Double(size)) : 0 }
}

func formatBytes(_ value: Int64) -> String {
    let formatter = ByteCountFormatter()
    formatter.countStyle = .file
    formatter.allowedUnits = value >= 1_000_000_000 ? [.useGB] : [.useMB]
    formatter.includesUnit = true
    formatter.isAdaptive = false
    return formatter.string(fromByteCount: max(value, 0))
}

func speedParts(_ value: Double) -> (String, String) {
    if value >= 1_000_000_000 { return (String(format: "%.2f", value / 1_000_000_000), "GB/s") }
    if value >= 1_000_000 { return (String(format: "%.0f", value / 1_000_000), "MB/s") }
    if value >= 1_000 { return (String(format: "%.0f", value / 1_000), "KB/s") }
    return ("0", "MB/s")
}

final class TransferEngine: ObservableObject {
    static let shared = TransferEngine()

    @Published var items: [TransferItem] = []
    @Published var destination: URL?
    @Published var speed: Double = 0
    @Published var samples: [Double] = Array(repeating: 0, count: 56)
    @Published var isRunning = false
    @Published var isPaused = false
    @Published var recent: [String] = []
    @Published var notice: String = ""

    private let fm = FileManager.default
    private let io = DispatchQueue(label: "com.magdy111.teleport.copy", qos: .userInitiated)
    private var paused = false
    private var cancelled = false
    private var bytesAtLastSample: Int64 = 0
    private var lastSampleTime = Date()
    private var activeID: UUID?

    init() {
        loadJournal()
        recent = UserDefaults.standard.stringArray(forKey: "recentDestinations") ?? []
        if destination == nil, let first = recent.first {
            destination = URL(fileURLWithPath: first)
        }
        Log.write("engine ready: \(items.count) item(s), destination=\(destination?.path ?? "none")")
    }

    // MARK: - computed

    var totalBytes: Int64 { items.reduce(0) { $0 + $1.size } }
    var doneBytes: Int64 { items.reduce(0) { $0 + $1.copied } }
    var progress: Double { totalBytes > 0 ? min(1, Double(doneBytes) / Double(totalBytes)) : 0 }
    var doneCount: Int { items.filter { $0.state == .done }.count }
    var failedCount: Int { items.filter { if case .failed = $0.state { return true }; return false }.count }
    var remainingSeconds: Int {
        guard speed > 1 else { return 0 }
        return Int(Double(max(0, totalBytes - doneBytes)) / speed)
    }
    var maxSample: Double { max(samples.max() ?? 0, 1) }

    // MARK: - adding files

    func add(_ urls: [URL]) {
        var added = 0
        for url in urls {
            var isDirectory: ObjCBool = false
            guard fm.fileExists(atPath: url.path, isDirectory: &isDirectory) else { continue }
            if isDirectory.boolValue {
                if let enumerator = fm.enumerator(at: url, includingPropertiesForKeys: [.fileSizeKey, .isRegularFileKey], options: [.skipsHiddenFiles]) {
                    for case let file as URL in enumerator {
                        let values = try? file.resourceValues(forKeys: [.fileSizeKey, .isRegularFileKey])
                        guard values?.isRegularFile == true else { continue }
                        let size = Int64(values?.fileSize ?? 0)
                        items.append(TransferItem(source: file, size: size))
                        added += 1
                    }
                }
            } else {
                let attrs = (try? fm.attributesOfItem(atPath: url.path)) ?? [:]
                let size = (attrs[.size] as? NSNumber)?.int64Value ?? 0
                items.append(TransferItem(source: url, size: size))
                added += 1
            }
        }
        Log.write("added \(added) file(s), total=\(items.count)")
        saveJournal()
    }

    func removeAll() {
        items.removeAll()
        speed = 0
        samples = Array(repeating: 0, count: 56)
        saveJournal()
    }

    // MARK: - destination

    func chooseDestination() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.allowsMultipleSelection = false
        panel.prompt = "اختيار"
        if panel.runModal() == .OK, let url = panel.url {
            setDestination(url)
        }
    }

    func setDestination(_ url: URL) {
        destination = url
        var list = recent.filter { $0 != url.path }
        list.insert(url.path, at: 0)
        recent = Array(list.prefix(3))
        UserDefaults.standard.set(recent, forKey: "recentDestinations")
        Log.write("destination set: \(url.path)")
        saveJournal()
    }

    func chooseFiles() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = true
        panel.canChooseDirectories = true
        panel.allowsMultipleSelection = true
        if panel.runModal() == .OK {
            add(panel.urls)
        }
    }

    // MARK: - running

    func start() {
        guard !isRunning, !items.isEmpty else { return }
        if destination == nil { chooseDestination() }
        guard let dest = destination else { return }

        paused = false
        cancelled = false
        isPaused = false
        isRunning = true
        speed = 0
        samples = Array(repeating: 0, count: 56)
        bytesAtLastSample = doneBytes
        lastSampleTime = Date()
        notice = ""

        let snapshot = items
        Log.write("start: \(snapshot.count) item(s) -> \(dest.path)")
        io.async { [weak self] in
            self?.run(snapshot: snapshot, destination: dest)
        }
    }

    func pause() {
        paused = true
        isPaused = true
        speed = 0
        Log.write("paused")
        saveJournal()
    }

    func resume() { start() }

    func cancel() {
        cancelled = true
        paused = false
        isPaused = false
        Log.write("cancel requested")
    }

    func retry(_ id: UUID) {
        if let index = items.firstIndex(where: { $0.id == id }) {
            items[index].state = .waiting
        }
    }

    // MARK: - copy loop (background queue)

    private func run(snapshot: [TransferItem], destination: URL) {
        for item in snapshot {
            if cancelled || paused { break }
            guard item.state == .waiting || isFailed(item.state) else { continue }

            setState(item.id, .active)
            activeID = item.id
            Log.write("copy start: \(item.name) (\(formatBytes(item.size)))")

            do {
                try copyFile(item: item, destination: destination)
                if paused || cancelled {
                    setState(item.id, .waiting)
                    break
                }
                setState(item.id, .done)
                Log.write("copy done: \(item.name)")
            } catch {
                setState(item.id, .failed(error.localizedDescription))
                Log.write("copy failed: \(item.name) — \(error.localizedDescription)")
            }
            activeID = nil
            saveJournal()
        }

        DispatchQueue.main.async {
            self.isRunning = false
            self.speed = 0
            self.saveJournal()
            if !self.cancelled && self.failedCount == 0 && !self.paused {
                self.notice = "done"
            }
        }
    }

    private func isFailed(_ state: ItemState) -> Bool {
        if case .failed = state { return true }
        return false
    }

    private func copyFile(item: TransferItem, destination: URL) throws {
        let target = destination.appendingPathComponent(item.name)
        if !fm.fileExists(atPath: target.path) {
            fm.createFile(atPath: target.path, contents: nil)
        }

        let sourceHandle = try FileHandle(forReadingFrom: item.source)
        let targetHandle = try FileHandle(forWritingTo: target)

        var offset = Int64((try? targetHandle.seekToEnd()) ?? 0)
        if offset > item.size {
            try targetHandle.truncate(atOffset: 0)
            offset = 0
        }
        if offset > 0 {
            Log.write("resume \(item.name) from \(formatBytes(offset))")
        }
        try sourceHandle.seek(toOffset: UInt64(offset))

        var copied = offset
        let chunk = 4 * 1024 * 1024
        while true {
            if cancelled || paused { break }
            guard let data = try sourceHandle.read(upToCount: chunk), !data.isEmpty else { break }
            try targetHandle.write(contentsOf: data)
            copied += Int64(data.count)
            report(item.id, copied: copied)
        }

        try? sourceHandle.close()
        try? targetHandle.close()

        if copied < item.size && (paused || cancelled) {
            return
        }
        if copied < item.size {
            throw NSError(domain: "Teleport", code: 1,
                          userInfo: [NSLocalizedDescriptionKey: "المساحة غير كافية في الوجهة"])
        }
    }

    private func report(_ id: UUID, copied: Int64) {
        let now = Date()
        DispatchQueue.main.async {
            if let index = self.items.firstIndex(where: { $0.id == id }) {
                self.items[index].copied = copied
            }
            let elapsed = now.timeIntervalSince(self.lastSampleTime)
            guard elapsed >= 0.25 else { return }
            let total = self.doneBytes
            let instant = Double(total - self.bytesAtLastSample) / elapsed
            self.bytesAtLastSample = total
            self.lastSampleTime = now
            self.speed = instant
            self.samples.removeFirst()
            self.samples.append(instant)
        }
    }

    private func setState(_ id: UUID, _ state: ItemState) {
        DispatchQueue.main.async {
            if let index = self.items.firstIndex(where: { $0.id == id }) {
                self.items[index].state = state
                if state == .done, let index2 = self.items.firstIndex(where: { $0.id == id }) {
                    self.items[index2].copied = self.items[index2].size
                }
            }
        }
    }

    // MARK: - journal (resume after quit / crash)

    private struct Journal: Codable {
        struct Entry: Codable {
            var path: String
            var size: Int64
            var copied: Int64
        }
        var destination: String
        var entries: [Entry]
    }

    private var journalURL: URL {
        let base = fm.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? fm.homeDirectoryForCurrentUser
        let dir = base.appendingPathComponent("Teleport", isDirectory: true)
        try? fm.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir.appendingPathComponent("journal.json")
    }

    func saveJournal() {
        guard let dest = destination else { return }
        let entries = items.map { Journal.Entry(path: $0.source.path, size: $0.size, copied: $0.copied) }
        let journal = Journal(destination: dest.path, entries: entries)
        if let data = try? JSONEncoder().encode(journal) {
            try? data.write(to: journalURL)
        }
    }

    private func loadJournal() {
        guard let data = try? Data(contentsOf: journalURL),
              let journal = try? JSONDecoder().decode(Journal.self, from: data) else { return }
        destination = URL(fileURLWithPath: journal.destination)
        items = journal.entries.map { entry in
            let url = URL(fileURLWithPath: entry.path)
            let state: ItemState = entry.copied >= entry.size && entry.size > 0 ? .done : .waiting
            return TransferItem(source: url, size: entry.size, copied: entry.copied, state: state)
        }
        Log.write("journal loaded: \(items.count) item(s)")
    }

    // MARK: - demo data (لقطات الشاشة والاختبار البصري فقط)

    func seedDemo() {
        guard items.isEmpty else { return }
        let names = ["A001_C012_0918AB.mov", "Poster_Final_v3.psd", "Interview_Notes.pdf", "B-roll_Beach_4K.mov"]
        let sizes: [Int64] = [3_100_000_000, 842_000_000, 12_400_000, 2_700_000_000]
        let copied: [Int64] = [2_294_000_000, 345_000_000, 0, 2_700_000_000]
        let states: [ItemState] = [.active, .active, .waiting, .done]
        let base = URL(fileURLWithPath: NSTemporaryDirectory()).appendingPathComponent("Project X")
        for index in names.indices {
            let url = base.appendingPathComponent(names[index])
            items.append(TransferItem(source: url, size: sizes[index], copied: copied[index], state: states[index]))
        }
        destination = URL(fileURLWithPath: "/Users/magdymatbooly/Movies/Project X")
        isRunning = true
        speed = 1_420_000_000
        samples = [0.30, 0.38, 0.34, 0.46, 0.58, 0.52, 0.66, 0.60, 0.74, 0.70, 0.82, 0.76, 0.88, 0.84, 0.92, 0.86,
                   0.96, 0.90, 1.00, 0.94, 1.06, 1.00, 1.10, 1.04, 1.14, 1.08, 1.18, 1.12, 1.22, 1.16, 1.26, 1.20,
                   1.30, 1.24, 1.34, 1.28, 1.38, 1.32, 1.42, 1.36, 1.46, 1.40, 1.50, 1.44, 1.52, 1.46, 1.54, 1.48,
                   1.56, 1.50, 1.58, 1.52, 1.60, 1.54, 1.62, 1.42].map { $0 * 1_000_000_000 }
        Log.write("demo data seeded")
    }

    // MARK: - helpers

    func revealDestination() {
        guard let dest = destination else { return }
        NSWorkspace.shared.activateFileViewerSelecting([dest])
    }

    func revealLog() {
        NSWorkspace.shared.activateFileViewerSelecting([Log.fileURL])
    }

    func open(_ url: URL) {
        NSWorkspace.shared.open(url)
    }
}
