import Foundation

/// The one log, as `docs/log-contract.md` (hub.log.v1) fixes it: one line per event,
/// `yyyy-MM-dd HH:mm:ss [LEVEL] message`, at `~/Documents/Instinct Logs/hub.log`, rotated by
/// size and never cut mid-line. This is the file a report is built from, and the same folder
/// the Windows shell writes its own log in, so one folder holds the whole family's logs.
enum Log {
    /// Rotate at half a megabyte. A report carries the last 24000 characters, so the current
    /// file always holds far more than one report can use.
    static let maxBytes = 512 * 1024

    private static let queue = DispatchQueue(label: "com.matbohub.log")
    private static let stamp: DateFormatter = {
        let f = DateFormatter()
        f.dateFormat = "yyyy-MM-dd HH:mm:ss"
        f.locale = Locale(identifier: "en_US_POSIX")
        f.timeZone = TimeZone.current
        return f
    }()

    /// Documents/Instinct Logs, the one folder every app in the family writes its log to, worked
    /// out once. macOS asks the person for permission to write in Documents the first time; if
    /// that is refused, or the folder cannot be written, the app's own log folder under
    /// Library/Logs is used instead, so a log is never lost to a permission problem.
    static let folder: URL = {
        let home = FileManager.default.homeDirectoryForCurrentUser
        let shared = home.appendingPathComponent("Documents/Instinct Logs", isDirectory: true)
        if (try? FileManager.default.createDirectory(at: shared, withIntermediateDirectories: true)) != nil,
           FileManager.default.isWritableFile(atPath: shared.path) {
            return shared
        }
        return home.appendingPathComponent("Library/Logs/MatboHub", isDirectory: true)
    }()

    static var file: URL { folder.appendingPathComponent("hub.log") }

    static func info(_ message: String) { write("INFO", message) }
    static func warn(_ message: String) { write("WARN", message) }
    static func error(_ message: String, _ error: Error? = nil) { write("ERROR", describe(message, error)) }
    static func fatal(_ message: String, _ error: Error? = nil) { write("FATAL", describe(message, error)) }

    /// A failure adds the error's own text after ` :: `, as the contract says.
    static func describe(_ message: String, _ error: Error?) -> String {
        guard let error = error else { return message }
        let ns = error as NSError
        return "\(message) :: \(ns.domain) \(ns.code): \(ns.localizedDescription)"
    }

    private static func write(_ level: String, _ message: String) {
        let line = "\(stamp.string(from: Date())) [\(level)] \(oneLine(message))\n"
        queue.async {
            do {
                try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            } catch {
                // The one thing the log cannot do is log itself, so this goes to the system log
                // where a crash report still carries it.
                NSLog("MatboHub log: the log folder could not be made: \(error.localizedDescription)")
                return
            }
            rotateIfNeeded()
            guard let data = line.data(using: .utf8) else { return }
            do {
                if let handle = try? FileHandle(forWritingTo: file) {
                    defer { try? handle.close() }
                    _ = try? handle.seekToEnd()
                    try handle.write(contentsOf: data)
                } else {
                    try data.write(to: file)
                }
            } catch {
                NSLog("MatboHub log: a line could not be written: \(error.localizedDescription)")
            }
        }
    }

    /// The log holds no colours and no control characters, and one event is one line.
    static func oneLine(_ message: String) -> String {
        var out = ""
        for scalar in message.unicodeScalars {
            if scalar == "\n" || scalar == "\r" || scalar == "\t" {
                out.append(" ")
            } else if scalar.properties.generalCategory == .control {
                continue
            } else {
                out.unicodeScalars.append(scalar)
            }
        }
        return out
    }

    private static func rotateIfNeeded() {
        let fm = FileManager.default
        guard let size = try? fm.attributesOfItem(atPath: file.path)[.size] as? Int, size > maxBytes else { return }
        let old = folder.appendingPathComponent("hub.log.1")
        try? fm.removeItem(at: old)
        try? fm.moveItem(at: file, to: old)
    }

    /// The last `maxChars` characters, starting on a line boundary so a report never begins
    /// halfway through an event.
    static func tail(maxChars: Int = 24000) -> String {
        queue.sync {
            guard let data = try? Data(contentsOf: file), !data.isEmpty else { return "" }
            guard let text = String(data: data, encoding: .utf8) else { return "" }
            if text.count <= maxChars { return text }
            let start = text.index(text.endIndex, offsetBy: -maxChars)
            guard let lineStart = text[start...].firstIndex(of: "\n") else { return String(text[start...]) }
            return String(text[text.index(after: lineStart)...])
        }
    }
}
