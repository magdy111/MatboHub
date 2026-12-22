import AppKit
import Foundation

/// Installing an update, and undoing it.
///
/// Rules this follows, from what he asked for:
/// - The new bundle replaces the old one in /Applications.
/// - The old bundle is never deleted: it is moved into the Hub's own folder first, so a rollback
///   is a move back, and a re-install of an old build still finds everything where it was.
/// - Nothing here touches app data or preferences. Only the .app bundle moves.
/// - Sibling apps are not touched at all in this build.
final class Installer {
    struct Installed {
        let appName: String
        let version: String
        let backup: URL?
        /// The folder the app actually went into. /Applications unless it is not writable, and the
        /// page says so when it is not: an app in ~/Applications does not appear in Launchpad.
        let folder: URL
    }

    private let fm = FileManager.default
    private var warnedAboutFallback = false

    var supportFolder: URL {
        let base = fm.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? URL(fileURLWithPath: NSHomeDirectory() + "/Library/Application Support")
        return base.appendingPathComponent("MatboHub", isDirectory: true)
    }
    var downloadsFolder: URL { supportFolder.appendingPathComponent("Downloads", isDirectory: true) }
    var backupsFolder: URL { supportFolder.appendingPathComponent("Replaced Apps", isDirectory: true) }
    var reportsFolder: URL { supportFolder.appendingPathComponent("Reports", isDirectory: true) }
    var workFolder: URL { supportFolder.appendingPathComponent("Work", isDirectory: true) }

    func prepare() throws {
        for url in [supportFolder, downloadsFolder, backupsFolder, reportsFolder, workFolder] {
            try fm.createDirectory(at: url, withIntermediateDirectories: true)
        }
    }

    // MARK: install

    /// Unpacks `archive` and puts the app inside it into place, keeping the previous bundle.
    func install(archive: URL, appName: String, newVersion: String,
                 progress: @escaping (Double, String, String) -> Void) throws -> Installed {
        try prepare()
        let work = workFolder.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try fm.createDirectory(at: work, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: work) }

        progress(0.05, "Unpacking", "unpack")
        let unpack = Process()
        unpack.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
        unpack.arguments = ["-x", "-k", archive.path, work.path]
        try unpack.run()
        unpack.waitUntilExit()
        guard unpack.terminationStatus == 0 else { throw HubError.unpackFailed }

        progress(0.45, "Checking the app", "check")
        guard let bundle = findApp(in: work) else { throw HubError.noAppInArchive }
        let infoPlist = bundle.appendingPathComponent("Contents/Info.plist")
        guard fm.fileExists(atPath: infoPlist.path) else { throw HubError.noAppInArchive }

        progress(0.6, "Replacing the old version", "replace")
        let target = destinationFolder().appendingPathComponent(appName + ".app")

        // An app that is running is asked to quit and then waited for, rather than having its
        // bundle moved out from under it. One request is not a promise: an app that is saving is
        // still there a moment later, and replacing files under a running app is how an update
        // ends up half applied. When it will not go, the page says which app is open.
        try quitRunningApp(at: target, name: appName)
        let incoming = identifier(of: bundle)
        var backup: URL?
        if fm.fileExists(atPath: target.path) {
            // The bundle in place is only ours to move when it is the same app. A different
            // identifier means an unrelated app happens to carry the same file name, and it is
            // left exactly where it is rather than moved out from under someone.
            if let incoming = incoming, let existing = identifier(of: target), incoming != existing {
                throw HubError.copyFailed
            }
            let stamp = Int(Date().timeIntervalSince1970)
            let held = installedVersion(appName: appName) ?? "unknown"
            let previous = backupsFolder.appendingPathComponent("\(appName)-\(held)-\(stamp).app")
            try? fm.removeItem(at: previous)
            try fm.moveItem(at: target, to: previous)
            backup = previous
        }

        progress(0.75, "Copying into Applications", "copy")
        let copy = Process()
        copy.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
        copy.arguments = [bundle.path, target.path]
        try copy.run()
        copy.waitUntilExit()
        guard copy.terminationStatus == 0, fm.fileExists(atPath: target.path) else {
            if let backup = backup { try? fm.moveItem(at: backup, to: target) }
            throw HubError.copyFailed
        }

        record(incoming, for: appName)
        progress(1.0, "Installed", "done")
        return Installed(appName: appName, version: newVersion, backup: backup,
                         folder: target.deletingLastPathComponent())
    }

    /// Asks the app being replaced to quit and waits for it, up to twenty seconds.
    private func quitRunningApp(at bundle: URL, name: String) throws {
        guard let identifier = Bundle(url: bundle)?.bundleIdentifier else { return }
        let running = NSRunningApplication.runningApplications(withBundleIdentifier: identifier)
        guard !running.isEmpty else { return }

        Log.info("install: \(name) is open, asking it to quit before its files are replaced")
        for app in running { _ = app.terminate() }

        let deadline = Date().addingTimeInterval(20)
        while Date() < deadline {
            if running.allSatisfy({ $0.isTerminated }) {
                Log.info("install: \(name) closed")
                return
            }
            Thread.sleep(forTimeInterval: 0.25)
        }

        if running.contains(where: { !$0.isTerminated }) {
            Log.warn("install: \(name) is still open, nothing was replaced")
            throw HubError.appRunning
        }
    }

    /// Puts the most recent replaced bundle back. The version being replaced is kept, so a
    /// rollback is itself undoable.
    func rollback(appName: String) throws -> Installed {
        try prepare()
        let mine = backupFiles(appName: appName)
        guard let newest = mine.first else { throw HubError.nothingToRollBackTo }
        let restoredVersion = versionOf(backup: newest, appName: appName)

        let target = destinationFolder().appendingPathComponent(appName + ".app")
        let stamp = Int(Date().timeIntervalSince1970)
        var current: URL?
        if fm.fileExists(atPath: target.path) {
            let held = installedVersion(appName: appName) ?? "unknown"
            let kept = backupsFolder.appendingPathComponent("\(appName)-\(held)-\(stamp).app")
            try? fm.removeItem(at: kept)
            try fm.moveItem(at: target, to: kept)
            current = kept
        }
        try fm.moveItem(at: newest, to: target)
        return Installed(appName: appName, version: restoredVersion, backup: current,
                         folder: target.deletingLastPathComponent())
    }

    /// The versions kept from earlier installs, newest first. Names are
    /// "<appName>-<version>-<stamp>.app", so a version that itself contains a dash still parses.
    func backups(appName: String) -> [String] {
        return backupFiles(appName: appName).map { versionOf(backup: $0, appName: appName) }
    }

    private func backupFiles(appName: String) -> [URL] {
        let all = (try? fm.contentsOfDirectory(at: backupsFolder, includingPropertiesForKeys: nil)) ?? []
        return all.filter { $0.lastPathComponent.hasPrefix(appName + "-") && $0.pathExtension == "app" }
            .sorted { $0.lastPathComponent > $1.lastPathComponent }
    }

    private func versionOf(backup: URL, appName: String) -> String {
        var name = backup.deletingPathExtension().lastPathComponent
        if name.hasPrefix(appName + "-") { name = String(name.dropFirst(appName.count + 1)) }
        if let dash = name.lastIndex(of: "-") { name = String(name[name.startIndex..<dash]) }
        return name.isEmpty ? "previous" : name
    }

    // MARK: remove

    /// Removes only the app bundle, the way dragging it to the Trash does: reversible, and the
    /// app's own data (Application Support, preferences, containers) is left exactly as it was.
    func uninstall(appName: String) throws -> URL {
        let target = destinationFolder().appendingPathComponent(appName + ".app")
        guard fm.fileExists(atPath: target.path) else { throw HubError.notInstalled }
        // Only a bundle the Hub put there is ours to trash. If the identifier on disk is not the
        // one recorded when it was installed, this is some other app wearing the same name.
        if let recorded = recordedIdentifier(for: appName),
           let actual = identifier(of: target), recorded != actual {
            Log.warn("installer: \(appName) carries \(actual) on disk, not \(recorded), so it was left alone")
            throw HubError.copyFailed
        }
        var trashed: NSURL?
        try fm.trashItem(at: target, resultingItemURL: &trashed)
        return (trashed as URL?) ?? target
    }

    /// Whether a bundle with this name is on disk at all, readable or not.
    func bundleExists(appName: String) -> Bool {
        fm.fileExists(atPath: destinationFolder().appendingPathComponent(appName + ".app").path)
    }

    /// The version of the bundle that is actually in place, read from its own Info.plist.
    func installedVersion(appName: String) -> String? {
        let bundle = destinationFolder().appendingPathComponent(appName + ".app")
        let plist = bundle.appendingPathComponent("Contents/Info.plist")
        guard let data = try? Data(contentsOf: plist),
              let parsed = try? PropertyListSerialization.propertyList(from: data, options: [], format: nil),
              let info = parsed as? [String: Any],
              let version = info["CFBundleShortVersionString"] as? String else { return nil }
        return version
    }

    /// Where an app keeps its own data. Only used to word the removal message; nothing here is
    /// ever deleted.
    func dataFolders(appName: String) -> [URL] {
        let home = NSHomeDirectory()
        let candidates = [home + "/Library/Application Support/" + appName,
                          home + "/Library/Preferences/" + appName,
                          home + "/Library/Containers/" + appName,
                          home + "/Library/Saved Application State/" + appName + ".savedState"]
        return candidates.map { URL(fileURLWithPath: $0) }.filter { fm.fileExists(atPath: $0.path) }
    }

    func backupCount(appName: String) -> Int {
        return backupFiles(appName: appName).count
    }

    // MARK: helpers

    func destinationFolder() -> URL {
        let applications = URL(fileURLWithPath: "/Applications", isDirectory: true)
        if fm.isWritableFile(atPath: applications.path) { return applications }
        let local = URL(fileURLWithPath: NSHomeDirectory() + "/Applications", isDirectory: true)
        try? fm.createDirectory(at: local, withIntermediateDirectories: true)
        if !warnedAboutFallback {
            warnedAboutFallback = true
            Log.warn("installer: /Applications is not writable, so apps are put in \(local.path) and will not appear in Launchpad")
        }
        return local
    }

    /// The identifier a bundle carries, read from its own Info.plist.
    private func identifier(of bundle: URL) -> String? {
        let plist = bundle.appendingPathComponent("Contents/Info.plist")
        guard let data = try? Data(contentsOf: plist),
              let parsed = try? PropertyListSerialization.propertyList(from: data, options: [], format: nil),
              let info = parsed as? [String: Any] else { return nil }
        return info["CFBundleIdentifier"] as? String
    }

    /// What the Hub installed under each name, so a later removal can tell our bundle from an
    /// unrelated app that happens to share the name.
    private var recordsFile: URL { supportFolder.appendingPathComponent("Installed.json") }

    private func record(_ identifier: String?, for appName: String) {
        guard let identifier = identifier, !identifier.isEmpty else { return }
        var map: [String: String] = [:]
        if let data = try? Data(contentsOf: recordsFile),
           let object = try? JSONSerialization.jsonObject(with: data),
           let existing = object as? [String: String] {
            map = existing
        }
        map[appName] = identifier
        if let data = try? JSONSerialization.data(withJSONObject: map, options: [.prettyPrinted]) {
            try? data.write(to: recordsFile, options: .atomic)
        }
    }

    func recordedIdentifier(for appName: String) -> String? {
        guard let data = try? Data(contentsOf: recordsFile),
              let object = try? JSONSerialization.jsonObject(with: data),
              let map = object as? [String: String] else { return nil }
        return map[appName]
    }

    private func findApp(in folder: URL) -> URL? {
        if let list = try? fm.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil) {
            if let direct = list.first(where: { $0.pathExtension == "app" }) { return direct }
            for entry in list where (try? entry.resourceValues(forKeys: [.isDirectoryKey]))?.isDirectory == true {
                if let nested = findApp(in: entry) { return nested }
            }
        }
        return nil
    }

    // MARK: reports

    func writeReport(appName: String, hardware: [String: Any], log: String) throws -> URL {
        try prepare()
        let stamp = ISO8601DateFormatter().string(from: Date()).replacingOccurrences(of: ":", with: "-")
        let url = reportsFolder.appendingPathComponent("report-\(appName)-\(stamp).txt")
        var text = "MatboHub report\napp: \(appName)\nwhen: \(Date())\n\n"
        for key in hardware.keys.sorted() {
            text += "\(key): \(hardware[key] ?? "")\n"
        }
        text += "\n--- log ---\n\(log)\n"
        try text.write(to: url, atomically: true, encoding: .utf8)
        return url
    }
}

enum HubError: LocalizedError {
    case unpackFailed, noAppInArchive, copyFailed, nothingToRollBackTo, noMacAsset, badRelease, notInstalled, appRunning, hashMismatch

    /// The page owns the words, in both languages, so a failure travels as a code and the
    /// sentence is only a fallback for the log.
    var code: String {
        switch self {
        case .unpackFailed: return "unpack_failed"
        case .noAppInArchive: return "no_app_in_archive"
        case .copyFailed: return "copy_failed"
        case .nothingToRollBackTo: return "nothing_to_roll_back_to"
        case .noMacAsset: return "no_mac_asset"
        case .badRelease: return "bad_release"
        case .notInstalled: return "not_installed"
        case .appRunning: return "app_running"
        case .hashMismatch: return "hash_mismatch"
        }
    }

    var errorDescription: String? {
        switch self {
        case .unpackFailed: return "The download could not be unpacked."
        case .noAppInArchive: return "There is no app inside that download."
        case .copyFailed: return "The app could not be put into Applications."
        case .nothingToRollBackTo: return "There is no earlier version kept to go back to."
        case .noMacAsset: return "That release has no Mac download yet."
        case .badRelease: return "That release is not shaped the way the Hub expects."
        case .notInstalled: return "That app is not in Applications, so there is nothing to remove."
        case .appRunning: return "That app is still open, so nothing was replaced."
        case .hashMismatch: return "The download does not match its checksum, so it was not installed."
        }
    }
}
