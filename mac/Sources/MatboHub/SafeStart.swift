import Foundation

/// The safe-start marker, the same file and the same rule as the Windows shell: it is written
/// before the window is opened and removed once the first frame is on screen. A start that dies
/// before that leaves it behind, and the next start reads it and draws that one run without the
/// GPU layer and without motion - without touching a single setting, so the run after it is back
/// to normal.
///
/// The Mac has no switch that turns WebKit's drawing over to the processor, so "on the CPU" here
/// means the one thing that is in this app's hands: the window's layer is not used for that run
/// and the page is told not to animate, which is the path that does not go through the graphics
/// driver that failed.
enum SafeStart {
    static let fileName = "starting.json"

    private struct Marker: Codable {
        let version: String
        let pid: Int32
        let at: Double
    }

    static var file: URL { Log.folder.appendingPathComponent(fileName) }

    /// True for this run only. Nothing is saved: the next start is a normal one.
    private(set) static var softwareThisRun = false

    /// Reads what the last start left, then writes this start's own marker.
    static func begin(version: String) {
        let previous = read()
        let alive = previous.map { isAlive($0.pid) } ?? false
        let age = previous.map { Date().timeIntervalSince1970 - $0.at } ?? 0

        softwareThisRun = decide(markerExists: previous != nil, processAlive: alive, ageSeconds: age)
        if softwareThisRun {
            Log.warn("safe start: the run before this one never reached its first frame (marker from \(previous?.version ?? "?")); drawing this one without the GPU layer and without motion")
        }

        let marker = Marker(version: version, pid: ProcessInfo.processInfo.processIdentifier,
                            at: Date().timeIntervalSince1970)
        do {
            try FileManager.default.createDirectory(at: Log.folder, withIntermediateDirectories: true)
            let data = try JSONEncoder().encode(marker)
            try data.write(to: file)
        } catch {
            Log.warn("safe start: the marker could not be written: \(error.localizedDescription)")
        }
    }

    /// The first frame is on screen, so this start is not a failure: the file goes.
    static func clear() {
        guard FileManager.default.fileExists(atPath: file.path) else { return }
        do {
            try FileManager.default.removeItem(at: file)
            Log.info("safe start: the first frame is up, the marker is cleared")
        } catch {
            Log.warn("safe start: the marker could not be cleared: \(error.localizedDescription)")
        }
    }

    private static func read() -> Marker? {
        guard let data = try? Data(contentsOf: file) else { return nil }
        return try? JSONDecoder().decode(Marker.self, from: data)
    }

    private static func isAlive(_ pid: Int32) -> Bool {
        if pid <= 0 { return false }
        if pid == ProcessInfo.processInfo.processIdentifier { return true }
        return kill(pid, 0) == 0
    }

    /// A copy that is still inside its own first minute is starting, not stuck.
    static let startingGraceSeconds: Double = 60

    static func decide(markerExists: Bool, processAlive: Bool, ageSeconds: Double) -> Bool {
        if !markerExists { return false }
        if processAlive && ageSeconds < startingGraceSeconds { return false }
        return true
    }
}
