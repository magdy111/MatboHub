import AppKit

/// Retiring an older Hub.
///
/// The Hub was once called Apps Hub. A Mac that still has that build should end up with one
/// Hub and no stray copy, so the old bundle is moved, never deleted, into the same Replaced
/// Apps folder the installer keeps its own previous versions in. Nothing else is touched: the
/// old app's Application Support, its preferences and its containers stay exactly where they are,
/// and only the .app bundle moves.
///
/// The match is on the bundle identifier, never on the file name alone, so an app that happens
/// to be called AppsHub but is not ours is left where it is and the log says why.
enum Retire {

    /// The identifiers that mean "an older Hub". The old product name was Apps Hub, so these are
    /// the two shapes that name would have carried. Nothing else is ever treated as ours.
    static let oldIdentifiers: Set<String> = ["com.magdy.appshub", "com.matbo.appshub"]

    /// A name that looks like the old Hub. Used only to decide what to look at closely and what
    /// to explain in the log; the identifier above decides whether anything is moved.
    private static let oldNameHint = "appshub"

    struct Moved {
        let from: URL
        let to: URL
        let identifier: String
    }

    struct Report {
        var moved: [Moved] = []
        var leftRunning: [URL] = []
        var leftNotOurs: [(path: URL, identifier: String)] = []
        var folders: [URL] = []
        var logLines: [String] = []
    }

    /// Where an old bundle goes: the installer's own folder for replaced apps, so it sits beside
    /// the previous versions of the apps the Hub itself has replaced and can be put back by hand.
    static var storeFolder: URL {
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? URL(fileURLWithPath: NSHomeDirectory() + "/Library/Application Support")
        return base.appendingPathComponent("MatboHub/Replaced Apps", isDirectory: true)
    }

    /// The two places a Mac keeps apps a person installed by dragging.
    static func folders() -> [URL] {
        var out = [URL(fileURLWithPath: "/Applications", isDirectory: true)]
        let mine = URL(fileURLWithPath: NSHomeDirectory() + "/Applications", isDirectory: true)
        if FileManager.default.fileExists(atPath: mine.path) { out.append(mine) }
        return out
    }

    /// Runs once per launch. Quiet when there is nothing to do: it only writes a log line, and
    /// the caller decides whether anything is worth showing on screen.
    static func run() -> Report {
        let fm = FileManager.default
        var report = Report()
        report.folders = folders()
        report.logLines.append("retire: looking for an older Hub in "
                               + report.folders.map { $0.path }.joined(separator: " and "))

        for folder in report.folders {
            let entries = (try? fm.contentsOfDirectory(at: folder,
                                                       includingPropertiesForKeys: nil,
                                                       options: [.skipsHiddenFiles])) ?? []
            for app in entries where app.pathExtension.lowercased() == "app" {
                let identifier = self.identifier(of: app)
                let nameLooksOurs = app.deletingPathExtension().lastPathComponent
                    .lowercased().replacingOccurrences(of: " ", with: "")
                    .contains(oldNameHint)
                let isOurs = identifier.map { oldIdentifiers.contains($0) } ?? false

                // Anything that is neither named like the old Hub nor carries its identifier is
                // simply not this code's business.
                if !isOurs && !nameLooksOurs { continue }

                guard isOurs else {
                    let seen = identifier ?? "no identifier"
                    report.leftNotOurs.append((app, seen))
                    report.logLines.append("retire: left \(app.path) alone, its identifier is "
                                           + "\(seen), which is not ours")
                    continue
                }

                let id = identifier ?? ""
                if isRunning(identifier: id) {
                    report.leftRunning.append(app)
                    report.logLines.append("retire: \(app.path) is running, so it was left where it is;"
                                           + " the next launch will move it once it has quit")
                    continue
                }

                do {
                    try fm.createDirectory(at: storeFolder, withIntermediateDirectories: true)
                    let destination = freeDestination(for: app)
                    try fm.moveItem(at: app, to: destination)
                    report.moved.append(Moved(from: app, to: destination, identifier: id))
                    report.logLines.append("retire: moved \(app.path) to \(destination.path)")
                } catch {
                    report.logLines.append("retire: could not move \(app.path) :: "
                                           + (error as NSError).localizedDescription)
                }
            }
        }

        if report.moved.isEmpty && report.leftRunning.isEmpty && report.leftNotOurs.isEmpty {
            report.logLines.append("retire: no older Hub found")
        }
        return report
    }

    // MARK: helpers

    /// Whether any app with this identifier is running, wherever it is running from. A running
    /// bundle is never moved: the process would carry on from a path that no longer exists.
    private static func isRunning(identifier: String) -> Bool {
        guard !identifier.isEmpty else { return false }
        return !NSRunningApplication.runningApplications(withBundleIdentifier: identifier).isEmpty
    }

    private static func identifier(of app: URL) -> String? {
        guard let info = infoPlist(of: app) else { return nil }
        return info["CFBundleIdentifier"] as? String
    }

    private static func version(of app: URL) -> String {
        guard let info = infoPlist(of: app),
              let version = info["CFBundleShortVersionString"] as? String,
              !version.isEmpty else { return "unknown" }
        return version
    }

    private static func infoPlist(of app: URL) -> [String: Any]? {
        let plist = app.appendingPathComponent("Contents/Info.plist")
        guard let data = try? Data(contentsOf: plist),
              let parsed = try? PropertyListSerialization.propertyList(from: data, options: [], format: nil)
        else { return nil }
        return parsed as? [String: Any]
    }

    /// "<name>-<version>-<stamp>.app", the same shape the installer uses for the version it
    /// replaces, and never an existing file: a second copy in the same second gets a counter.
    private static func freeDestination(for app: URL) -> URL {
        let fm = FileManager.default
        let name = app.deletingPathExtension().lastPathComponent
        let stamp = Int(Date().timeIntervalSince1970)
        var candidate = storeFolder.appendingPathComponent("\(name)-\(version(of: app))-\(stamp).app")
        var n = 2
        while fm.fileExists(atPath: candidate.path) {
            candidate = storeFolder.appendingPathComponent("\(name)-\(version(of: app))-\(stamp)-\(n).app")
            n += 1
        }
        return candidate
    }
}
