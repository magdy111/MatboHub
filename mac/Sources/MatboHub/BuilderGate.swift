import CryptoKit
import Foundation

/// The Builder's machine lock, Mac side: the same idea as the Windows one, with the parts a Mac
/// can answer for. The decision is read from `builder.grant` in the Hub's own support folder,
/// which holds three hashed identity parts separately. The gate stays open while any two of them
/// still match, and the marker is rewritten with the current values. A file named
/// `builder.unlock` in the same folder switches it on and is never removed, so there is always a
/// way back that survives every update.
///
/// Like the Windows gate this is a switch, not a security boundary. Nothing here is hardened on
/// purpose: it keeps the Builder off machines that are not his, and that is all it is for.
enum BuilderGate {
    private static var cache: Bool?

    static var supportFolder: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/MatboHub", isDirectory: true)
    }

    static var grantFile: URL { supportFolder.appendingPathComponent("builder.grant") }
    static var unlockFile: URL { supportFolder.appendingPathComponent("builder.unlock") }

    static func isUnlocked() -> Bool {
        if let cache = cache { return cache }
        let open = decide()
        cache = open
        return open
    }

    /// A Mac that just had Command Line Tools installed, or a grant the person wrote by hand,
    /// is read again on the next call rather than at the next launch.
    static func refresh() { cache = nil }

    private static func decide() -> Bool {
        let fm = FileManager.default

        // The way back comes first and stands alone: it needs no identity, writes nothing the
        // answer depends on, and says nothing in the log.
        if fm.fileExists(atPath: unlockFile.path) {
            enroll()
            return true
        }

        if let text = try? String(contentsOf: grantFile, encoding: .utf8) {
            let lines = text.split(separator: "\n")
                .map { $0.trimmingCharacters(in: .whitespaces) }
                .filter { !$0.isEmpty }
            if lines.first == "v3" {
                let stored = Array(lines.dropFirst())
                let parts = identityParts()
                var matches = 0
                for (index, part) in parts.enumerated() where index < stored.count {
                    if !part.isEmpty && stored[index] != "-" && stored[index] == part { matches += 1 }
                }
                if matches >= 2 {
                    enroll()
                    return true
                }
                // A marker that no longer matches this Mac is withdrawn, exactly as on Windows.
                try? fm.removeItem(at: grantFile)
                Log.info("Builder: the marker does not match this Mac, so the Builder stays hidden")
                return false
            }
        }

        // A Mac that already carried Hub history is recorded once, so the Builder is there after
        // the update rather than missing until a file is written by hand.
        if hasEarlierHistory() {
            enroll()
            return true
        }

        return false
    }

    private static func enroll() {
        let parts = identityParts()
        let body = "v3\n" + dash(parts[0]) + "\n" + dash(parts[1]) + "\n" + dash(parts[2]) + "\n"
        do {
            try FileManager.default.createDirectory(at: supportFolder, withIntermediateDirectories: true)
            try body.write(to: grantFile, atomically: true, encoding: .utf8)
        } catch {
            Log.warn("Builder: this Mac could not be recorded (\(error.localizedDescription))")
        }
    }

    private static func dash(_ part: String) -> String { part.isEmpty ? "-" : part }

    /// The three parts, each hashed alone: the hardware UUID, the boot volume's UUID and the
    /// computer's own name. A part that cannot be read is empty, and a dash stands in for it.
    private static func identityParts() -> [String] {
        [
            hash("guid", hardwareUUID()),
            hash("volume", volumeUUID()),
            hash("name", computerName())
        ]
    }

    private static func hash(_ label: String, _ value: String) -> String {
        guard !value.isEmpty else { return "" }
        let digest = SHA256.hash(data: Data(("buildergate:" + label + ":" + value).utf8))
        return digest.map { String(format: "%02x", $0) }.joined()
    }

    private static func hardwareUUID() -> String {
        let text = output("/usr/sbin/ioreg", ["-rd1", "-c", "IOPlatformExpertDevice"])
        return value(in: text, key: "IOPlatformUUID")
    }

    private static func volumeUUID() -> String {
        let text = output("/usr/sbin/diskutil", ["info", "/"])
        for line in text.split(separator: "\n") where line.contains("Volume UUID") {
            let parts = line.split(separator: ":", maxSplits: 1).map { $0.trimmingCharacters(in: .whitespaces) }
            if parts.count == 2 { return parts[1] }
        }
        return ""
    }

    private static func computerName() -> String {
        let name = output("/usr/sbin/scutil", ["--get", "ComputerName"]).trimmingCharacters(in: .whitespacesAndNewlines)
        if !name.isEmpty { return name }
        return Host.current().localizedName ?? ""
    }

    private static func value(in text: String, key: String) -> String {
        guard let range = text.range(of: "\"\(key)\"") else { return "" }
        let rest = text[range.upperBound...]
        guard let equals = rest.firstIndex(of: "=") else { return "" }
        let tail = rest[rest.index(after: equals)...]
        guard let open = tail.firstIndex(of: "\"") else { return "" }
        let afterOpen = tail[tail.index(after: open)...]
        guard let close = afterOpen.firstIndex(of: "\"") else { return "" }
        return String(afterOpen[..<close]).trimmingCharacters(in: .whitespacesAndNewlines)
    }

    /// Whether this machine has actually used the Builder, which is the only thing that opens it
    /// without a grant. The Hub being installed is not evidence of that: every Mac that installs
    /// the Hub has it, so a check for it would put the Builder in front of everyone. The Builder's
    /// own folder is evidence, because nothing but the Builder creates it, and an empty one is not
    /// enough: there has to be a project, a built app or a build log inside.
    private static func hasEarlierHistory() -> Bool {
        let fm = FileManager.default
        let root = supportFolder.appendingPathComponent("Builder", isDirectory: true)
        guard let items = try? fm.contentsOfDirectory(atPath: root.path) else { return false }
        return !items.isEmpty
    }

    private static func output(_ tool: String, _ args: [String]) -> String {
        guard FileManager.default.isExecutableFile(atPath: tool) else { return "" }
        let process = Process()
        process.executableURL = URL(fileURLWithPath: tool)
        process.arguments = args
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = Pipe()
        do { try process.run() } catch { return "" }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        return String(data: data, encoding: .utf8) ?? ""
    }
}
