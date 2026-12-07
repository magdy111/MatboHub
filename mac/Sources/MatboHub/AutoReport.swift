import Foundation

/// The log goes by itself when something really fails: an app that would not install, an
/// update that failed, or the Hub coming down. Not on a launch, not on an update check, not
/// while the Hub is being used.
///
/// The rules are all local, so a broken release cannot turn into a flood:
///   - one report per distinct failure; the same failure again is not sent again
///   - three a day at most, and forty different failures for the life of the machine
///   - a report that cannot go now is kept and goes on a later start, once
///   - when the server asks to slow down, nothing is sent until its own wait is over
///   - what is sent is exactly what the button sends: the summary and the log tail, scrubbed.
///
/// It reads nothing about any other program. The only file it opens is the Hub's own log.
enum AutoReport {
    static let maxPerDay = 3
    static let maxDistinct = 40
    static let maxPending = 3
    /// How long a failure is remembered before the same one could be sent again.
    static let memory: TimeInterval = 180 * 86_400

    private static let queue = DispatchQueue(label: "com.matbohub.autoreport")
    private static let lock = NSLock()

    struct State {
        var sent: [[String: Any]] = []      // sig, at
        var pending: [[String: Any]] = []   // sig, kind, app, detail, at
        var dropped: [String] = []
        var cooldownUntil: Double = 0
    }

    private static var folder: URL {
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? URL(fileURLWithPath: NSHomeDirectory() + "/Library/Application Support")
        return base.appendingPathComponent("MatboHub", isDirectory: true)
    }

    private static var stateFile: URL { folder.appendingPathComponent("autoreport.json") }

    static var enabled: Bool {
        let defaults = UserDefaults.standard
        return defaults.object(forKey: "autoReport") == nil ? true : defaults.bool(forKey: "autoReport")
    }

    /// A stable signature for "this same failure", so one broken release is one report.
    private static func signature(_ kind: String, _ appId: String, _ detail: String) -> String {
        let text = "\(kind)|\(appId)|\(detail)".lowercased()
        var hash: UInt64 = 0xcbf29ce484222325
        for byte in text.utf8 {
            hash ^= UInt64(byte)
            hash = hash &* 0x100000001b3
        }
        return String(hash, radix: 16)
    }

    private static func load() -> State {
        var state = State()
        guard let data = try? Data(contentsOf: stateFile) else { return state }
        guard let object = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            Log.warn("Auto report: the state file could not be read, starting from nothing")
            return state
        }
        state.sent = object["sent"] as? [[String: Any]] ?? []
        state.pending = object["pending"] as? [[String: Any]] ?? []
        state.dropped = object["dropped"] as? [String] ?? []
        state.cooldownUntil = object["cooldownUntil"] as? Double ?? 0
        return state
    }

    private static func save(_ state: State) {
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let object: [String: Any] = ["sent": state.sent, "pending": state.pending,
                                     "dropped": state.dropped, "cooldownUntil": state.cooldownUntil]
        guard let data = try? JSONSerialization.data(withJSONObject: object, options: [.prettyPrinted]) else {
            Log.error("Auto report: the state could not be encoded")
            return
        }
        do {
            try data.write(to: stateFile)
        } catch {
            Log.error("Auto report: the state could not be saved, a report may be lost", error)
        }
    }

    /// Called where something failed. Never throws and never holds up the interface.
    static func failure(kind: String, appId: String, detail: String, hub: String, onDisk: String = "") {
        guard enabled else { Log.info("Auto report: switched off in settings, nothing sent"); return }
        let sig = signature(kind, appId, detail)
        let now = Date().timeIntervalSince1970

        lock.lock()
        var state = load()
        let alreadySent = state.sent.contains { ($0["sig"] as? String) == sig && now - ($0["at"] as? Double ?? 0) < memory }
        let alreadyPending = state.pending.contains { ($0["sig"] as? String) == sig }
        lock.unlock()
        if alreadySent || alreadyPending || state.dropped.contains(sig) { return }

        lock.lock()
        state = load()
        let kept = state.sent.filter { now - ($0["at"] as? Double ?? 0) < memory }
        if kept.count >= maxDistinct {
            state.dropped.append(sig)
            save(state)
            lock.unlock()
            Log.warn("Auto report: already \(kept.count) different failures on this machine, not sending another")
            return
        }
        let today = state.sent.filter { now - ($0["at"] as? Double ?? 0) < 86_400 }
        if today.count >= maxPerDay {
            if !state.dropped.contains(sig) { state.dropped.append(sig) }
            save(state)
            lock.unlock()
            Log.warn("Auto report: \(today.count) reports today already, this one stays unsent")
            return
        }
        state.pending.append(["sig": sig, "kind": kind, "app": appId, "detail": detail, "at": now])
        if state.pending.count > maxPending { state.pending.removeFirst(state.pending.count - maxPending) }
        save(state)
        lock.unlock()

        queue.async {
            drain(hub: hub, onDisk: onDisk)
        }
    }

    /// Sends what is waiting, one at a time, and stops at the first refusal.
    static func drain(hub: String, onDisk: String = "") {
        lock.lock()
        var state = load()
        let ready = Date().timeIntervalSince1970 >= state.cooldownUntil
        lock.unlock()
        guard ready else { Log.info("Auto report: the server asked to wait, nothing sent yet"); return }
        guard enabled, LogReport.canUpload else { return }

        lock.lock()
        state = load()
        guard let next = state.pending.first else { lock.unlock(); return }
        lock.unlock()

        let kind = next["kind"] as? String ?? "log"
        let appId = next["app"] as? String ?? "matbo-hub"
        let detail = next["detail"] as? String ?? ""
        let sig = next["sig"] as? String ?? ""

        let outcome = LogReport.send(appName: appId == "matbo-hub" ? "MatboHub" : appId,
                                     appId: appId,
                                     appVersion: hub,
                                     hub: hub,
                                     kind: kind,
                                     detail: detail,
                                     onDisk: onDisk,
                                     keepCopy: false)

        lock.lock()
        state = load()
        state.pending.removeAll { ($0["sig"] as? String) == sig }
        if outcome.ok {
            state.sent.append(["sig": sig, "at": Date().timeIntervalSince1970])
            state.sent = state.sent.suffix(maxDistinct).map { $0 }
        } else if outcome.status == 429 {
            state.cooldownUntil = Date().timeIntervalSince1970 + Double(max(outcome.retryAfter, 600))
        } else if outcome.status == 400 || outcome.status == 401 || outcome.status == 413 {
            // The server refused the shape of it: keeping it would retry the same refusal forever.
            state.dropped.append(sig)
        } else {
            // Offline, or the server is down: keep it for the next start, once.
            state.pending.append(next)
        }
        save(state)
        let more = !state.pending.isEmpty
        lock.unlock()

        if more { drain(hub: hub, onDisk: onDisk) }
    }
}
