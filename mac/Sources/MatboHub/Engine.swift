import Cocoa
import CryptoKit
import Metal

/// The native engine. It owns the catalog, settings, the real GitHub Releases check, the
/// download with a measured rate, install, rollback, removal, reports and the hardware block.
///
/// Two rules this follows, both of them about honesty rather than code:
/// - An app's "latest" is the newest published version that actually has a Mac download.
///   A release with only a Windows asset never becomes an update on this machine.
/// - The catalog holds only apps that exist for the Mac. Nothing here is invented: versions,
///   sizes, dates and release notes are read from the releases themselves.
final class Engine {
    var onStateChanged: ((Any) -> Void)?
    var onEmit: ((String, Any) -> Void)?
    /// The menu bar item: idle, a transfer running, or an update waiting. The Windows tray swaps
    /// its icon and its words the same way, from the same two facts.
    var onActivity: ((String, String) -> Void)?

    private var apps: [[String: Any]] = []
    private let defaults = UserDefaults.standard
    private let installer = Installer()
    /// The Builder: his own tool, and only on a Mac the machine lock is open for.
    private(set) lazy var builder = Builder(installer: installer)
    private var downloaders: [String: Downloader] = [:]
    /// The transfers running right now, in the shape the page's strip reads. Kept here rather
    /// than only in the events so a page that has just loaded, or repainted mid-download, can be
    /// told what is running instead of showing nothing until the next progress tick.
    private var transfers: [String: [String: Any]] = [:]
    private var archives: [String: URL] = [:]
    /// The checksum each download must match, as the release publishes it. Empty when the release
    /// carries none, and then nothing is installed from it.
    private var digests: [String: String] = [:]
    private var releasesByRepo: [String: [[String: Any]]] = [:]
    private var latestRelease: [String: [String: Any]] = [:]
    private var cancelled: Set<String> = []
    private var installAfterDownload: Set<String> = []
    private var timer: Timer?
    private let apiBase = "https://api.github.com/repos/"

    init() {
        loadCatalog()
        do {
            try installer.prepare()
        } catch {
            Log.error("the app support folder could not be prepared, installs will fail", error)
        }
        probeInstalled()
        builder.onEvent = { [weak self] event, data in
            guard let self = self else { return }
            self.onEmit?(event, data)
            // A build that finished changes what the Hub lists, so the page is told.
            if event == "builder:done" { self.onEmit?("state.changed", [:]) }
        }
        log("engine started, hub \(hubVersion), \(apps.count) apps in the catalog")
        startTimer()
        // Anything that failed last time and could not go then goes now, once.
        DispatchQueue.global(qos: .utility).async { AutoReport.drain(hub: self.hubVersion) }
    }

    var hubVersion: String {
        Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "0.0.0"
    }

    // MARK: catalog

    private func loadCatalog() {
        guard let url = Bundle.main.resourceURL?.appendingPathComponent("catalog.json"),
              let data = try? Data(contentsOf: url),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let list = root["apps"] as? [[String: Any]] else {
            log("catalog.json missing or unreadable")
            return
        }
        apps = list
    }

    private func state() -> [String: Any] {
        var hubLatest = hubVersion
        if let hub = apps.first(where: { ($0["id"] as? String) == "matbo-hub" }),
           let latest = hub["latest"] as? String, !latest.isEmpty {
            hubLatest = latest
        }
        return ["apps": apps, "hardware": hardware(), "hub": ["inst": hubVersion, "latest": hubLatest]]
    }

    private func appIndex(_ id: String?) -> Int? {
        guard let id = id else { return nil }
        return apps.firstIndex { ($0["id"] as? String) == id }
    }

    /// What is actually on this Mac right now. A catalog version number is never trusted for
    /// this: the bundle in Applications is asked for its own version.
    private func probeInstalled() {
        for i in apps.indices {
            guard let name = apps[i]["name"] as? String else { continue }
            let found = installer.installedVersion(appName: name)
            if found == nil, installer.bundleExists(appName: name) {
                log("the bundle for \(name) is on disk but its Info.plist could not be read")
            }
            apps[i]["inst"] = found ?? ""
            apps[i]["onDisk"] = found != nil
            apps[i]["backups"] = installer.backups(appName: name)
            let latest = apps[i]["latest"] as? String ?? ""
            apps[i]["update"] = (!(found ?? "").isEmpty && !latest.isEmpty && found != latest)
        }
        if transfers.isEmpty { restActivity() }
    }

    /// The idle words: how many apps have something waiting, or just the Hub's own name.
    private func restActivity() {
        let waiting = apps.filter { ($0["update"] as? Bool) == true }.count
        if waiting > 0 {
            onActivity?("arrow.up.circle", "MatboHub \u{00B7} \(waiting) update ready")
        } else {
            onActivity?("square.grid.2x2", "MatboHub")
        }
    }

    // MARK: commands

    func handle(cmd: String, args: [String: Any], done: @escaping (_ data: Any?, _ error: String?) -> Void) {
        switch cmd {

        // The shared UI's contract, hub.bridge.v1: the same three calls the Windows shell
        // answers, so one Updates page and one progress strip work on both platforms.
        case "catalog:rows":
            done(["rows": rowsV1()], nil)
        case "settings:get":
            done(["palette": settings()["palette"] as Any, "lang": settings()["lang"] as Any,
                  "animation": settings()["animate"] as Any, "accent": defaults.string(forKey: "accent") ?? "",
                  "accentOn": accentOn, "zoom": zoom,
                  "autoReport": settings()["autoReport"] as Any,
                  "checkEvery": settings()["checkEvery"] as Any,
                  "channel": settings()["channel"] as Any,
                  "followSystem": settings()["followSystem"] as Any,
                  // The system owns this one, so it is read from the system and never stored.
                  "startAtLogin": Startup.isOn,
                  // The Hub installs and relaunches itself on a button, not on a setting, so the
                  // page hides the self-update row instead of drawing a switch that does nothing.
                  "selfUpdate": false], nil)
        case "settings:set":
            saveSettings(args); done(true, nil)
        case "transfer:list":
            done(["transfers": Array(transfers.values)], nil)
        case "transfer:cancel":
            cancel(appId: args["id"] as? String, done: done)
        case "app:install":
            installFlow(appId: args["id"] as? String, done: done)
        case "catalog:refresh":
            refresh { _, error in done(["rows": self.rowsV1()], error) }
        // The same app actions the Windows shell answers, under the names the shared pages use
        // for their menu items, so a wired button works on both platforms without a translation.
        case "app:open":
            open(appId: args["id"] as? String, done: done)
        case "app:reveal":
            reveal(appId: args["id"] as? String, done: done)
        case "app:page":
            openPage(appId: args["id"] as? String, done: done)
        case "app:rollback":
            rollback(appId: args["id"] as? String, done: done)
        case "app:uninstall":
            uninstall(appId: args["id"] as? String, done: done)
        case "app:uninstall-info":
            done(["backups": apps.first { ($0["id"] as? String) == (args["id"] as? String) }?["backups"] ?? []], nil)
        case "report:preview":
            done(reportPreview(), nil)
        case "report:send":
            report(appId: args["id"] as? String, done: done)
        // The traffic lights the page draws for the Windows shell. The page calls the British
        // spelling; the other one is answered too, so neither shell has to care which it sends.
        case "window:minimise", "window:minimize":
            DispatchQueue.main.async { NSApp.keyWindow?.miniaturize(nil) }
            done(true, nil)
        case "window:maximise", "window:maximize":
            DispatchQueue.main.async { NSApp.keyWindow?.zoom(nil) }
            done(true, nil)
        case "window:close":
            DispatchQueue.main.async { NSApp.keyWindow?.performClose(nil) }
            done(true, nil)
        case "shell:metrics":
            done(["platform": "mac",
                  "version": hubVersion,
                  "titlebarInset": titlebarInset,
                  "minimumWidth": 1100,
                  "minimumHeight": 760], nil)
        // The five lines the app page prints about this machine, read by the same reader the
        // report uses, so the page and the report never disagree about what this Mac is.
        case "shell:facts":
            let block = hardware()
            done(["rows": [["k": "os", "v": block["os"] ?? ""],
                           ["k": "machine", "v": block["machine"] ?? ""],
                           ["k": "memory", "v": block["memory"] ?? ""],
                           ["k": "graphics", "v": block["graphics"] ?? ""],
                           ["k": "hub", "v": block["hub"] ?? ""]]], nil)
        // The two "..." menus. The same four calls the Windows shell answers, and the same
        // answers back, so a menu item reads the same whichever shell is drawing it.
        case "shell:openFolder":
            openFolder(args: args, done: done)
        case "shell:openUrl":
            openUrl(args: args, done: done)
        case "shell:copy":
            copyToClipboard(args: args, done: done)
        case "shell:about":
            about(done: done)
        // The Builder. The page asks for one state, then drives it with the same verbs the
        // Windows page uses, so the two shells answer one page.
        case "builder:state":
            done(builder.state(), nil)
        case "builder:choose":
            if let path = builder.choose(kind: args["kind"] as? String ?? "folder") { done(["path": path], nil) }
            else { done(nil, "Nothing was picked") }
        case "builder:add":
            let (row, error) = builder.add(path: args["path"] as? String ?? "", kind: args["kind"] as? String ?? "folder")
            done(row, error)
        case "builder:build":
            done(nil, builder.build(id: args["id"] as? String ?? ""))
        case "builder:cancel":
            builder.cancel(id: args["id"] as? String ?? ""); done(true, nil)
        case "builder:remove":
            builder.remove(id: args["id"] as? String ?? ""); done(true, nil)
        case "builder:openLog":
            done(nil, builder.openLog(id: args["id"] as? String ?? ""))
        case "builder:installTools":
            done(nil, builder.installTools())
        default:
            done(nil, "Unknown command: \(cmd)")
        }
    }

    // MARK: the shared UI's rows and the Update press

    /// One row per app, in the shape ui/js/pages reads. Nothing is invented: a version is the
    /// one the release carries, and "installed" is what the bundle on disk says about itself.
    func rowsV1() -> [[String: Any]] {
        var rows: [[String: Any]] = apps.map { app -> [String: Any] in
            let id = app["id"] as? String ?? ""
            let name = app["name"] as? String ?? id
            let installed = app["inst"] as? String ?? ""
            let latest = app["latest"] as? String ?? ""
            let repo = app["repo"] as? String ?? ""
            let tag = latestRelease[id]?["tag_name"] as? String ?? ""
            let art = artName(id)
            return [
                "id": id,
                "title": name,
                "subtitle": app["desc"] as? String ?? "",
                "subtitleAr": app["desc_ar"] as? String ?? "",
                // The catalog carries the exact file names, and it is the only place that knows
                // the Hub's own art is filed under matbohub-* while its id is matbo-hub.
                "icon": (app["icon"] as? String) ?? "img/\(art)-256.png",
                "card": (app["card"] as? String) ?? "img/\(art)-card.png",
                "hero": (app["hero"] as? String) ?? "img/\(art)-hero.png",
                "version": latest,
                "installed": installed,
                "update": app["update"] as? Bool ?? false,
                "size": app["size"] as? String ?? "",
                "category": app["category"] as? String ?? "",
                // The page parses one markdown blob and takes the Arabic half out of it, so the
                // release body goes across whole and the Arabic bullets are the fallback.
                "notes": app["notesBody"] as? String ?? "",
                "notesAr": (app["notes_ar"] as? [String] ?? []).joined(separator: "\n"),
                "published": app["published"] as? String ?? "",
                "shots": shots(id: id, app: app),
                "history": history(app),
                // The app page's menu opens the release page and copies the repo link, so the
                // row carries both. The release page is the exact tag when the check knows it,
                // the releases list when it does not; an app with no repo gets neither rather
                // than a broken link.
                "repo": repo,
                "releaseUrl": repo.isEmpty ? ""
                    : (tag.isEmpty ? "https://github.com/\(repo)/releases"
                                   : "https://github.com/\(repo)/releases/tag/\(tag)"),
                "canInstall": !latest.isEmpty
            ]
        }

        // An app the Builder made here has no release behind it: it is listed with what is on
        // disk, nothing to download, and the row says where it came from.
        for built in LocalApps.load() where !apps.contains(where: { ($0["id"] as? String) == built.id }) {
            let installed = installer.installedVersion(appName: built.name) ?? ""
            let local: [String: Any] = [
                "id": built.id,
                "title": built.name,
                "subtitle": built.description,
                "icon": built.icon,
                "card": "",
                "hero": "",
                "version": built.version,
                "installed": installed,
                "update": false,
                "size": "",
                "category": "",
                "notes": "",
                "notesAr": "",
                "published": built.builtAt,
                "shots": [],
                "history": [["version": built.version, "tag": "installed", "date": built.builtAt]],
                "repo": "",
                "releaseUrl": "",
                "canInstall": false,
                "local": true,
                "folder": built.folder,
                "builtAt": built.builtAt,
                "duration": built.duration
            ]
            rows.append(local)
        }
        return rows
    }

    /// An app the Hub knows about, from the catalog or from the Builder's own list, so opening a
    /// built app works the same as opening an installed one.
    private func anyApp(_ id: String?) -> [String: Any]? {
        guard let id = id else { return nil }
        if let app = apps.first(where: { ($0["id"] as? String) == id }) { return app }
        guard let built = LocalApps.find(id) else { return nil }
        return ["id": built.id, "name": built.name, "bundle": built.name + ".app"]
    }

    /// The two pictures the app page shows. The catalog's own screenshots come first; an app
    /// with none falls back to the card and hero art the grid already draws.
    private func shots(id: String, app: [String: Any]) -> [String] {
        if let shots = app["shots"] as? [String], !shots.isEmpty { return Array(shots.prefix(2)) }
        let art = artName(id)
        return ["img/\(art)-card.png", "img/\(art)-hero.png"]
    }

    /// The name an app's pictures are filed under. It is the app's id for every app but the Hub,
    /// whose art was drawn before it had an id and is named matbohub-*.
    private func artName(_ id: String) -> String {
        id == "matbo-hub" ? "matbohub" : id
    }

    /// The two lines the app page's history draws: the release it is offering, then the version
    /// on disk when that is a different one. Same shape the Windows shell sends.
    private func history(_ app: [String: Any]) -> [[String: Any]] {
        var out: [[String: Any]] = []
        let id = app["id"] as? String ?? ""
        let name = app["name"] as? String ?? id
        let latest = app["latest"] as? String ?? ""
        let installed = app["inst"] as? String ?? ""
        // A row that says "downloaded" has to mean the file is here. The offered version is only
        // listed once its archive is on disk; otherwise the history would claim a download that
        // never happened and the page would offer a Restore with nothing behind it.
        if !latest.isEmpty, archives[id] != nil || installed == latest {
            out.append(["version": latest, "tag": "downloaded", "date": app["published"] as? String ?? ""])
        }
        if !installed.isEmpty && installed != latest {
            out.append(["version": installed, "tag": "installed", "date": ""])
        }
        // The versions the installer kept when it replaced them, newest first: these are the ones
        // Restore can actually put back.
        for kept in installer.backups(appName: name) where kept != installed && kept != latest {
            out.append(["version": kept, "tag": "installed", "date": ""])
        }
        return out
    }

    /// Press Update: transfer first when nothing is on disk yet, then install, then the rows
    /// are pushed again so the card loses its Update pill. One line comes back either way.
    func installFlow(appId id: String?, done: @escaping (Any?, String?) -> Void) {
        guard let id = id, appIndex(id) != nil else { done(nil, "Unknown app"); return }
        let begin: () -> Void = { [weak self] in
            guard let self = self else { return }
            if self.archives[id] != nil {
                self.startInstall(id: id)
                done(true, nil)
                return
            }
            self.installAfterDownload.insert(id)
            self.download(appId: id) { _, error in
                if let error = error {
                    self.installAfterDownload.remove(id)
                    done(nil, error)
                } else {
                    done(true, nil)
                }
            }
        }
        if latestRelease[id] == nil {
            refresh { [weak self] _, _ in
                guard let self = self else { return }
                if self.latestRelease[id] == nil {
                    done(nil, HubError.noMacAsset.code)
                } else {
                    begin()
                }
            }
        } else {
            begin()
        }
    }

    // MARK: settings

    private func settings() -> [String: Any] {
        var out: [String: Any] = [:]
        out["palette"] = defaults.string(forKey: "palette") ?? "matbo"
        out["lang"] = defaults.string(forKey: "lang") ?? "en"
        out["channel"] = defaults.string(forKey: "channel") ?? "stable"
        out["checkEvery"] = defaults.object(forKey: "checkEvery") == nil ? 30 : defaults.integer(forKey: "checkEvery")
        out["animate"] = animationOn
        out["accentOn"] = accentOn
        out["zoom"] = zoom
        out["followSystem"] = defaults.object(forKey: "followSystem") == nil ? true : defaults.bool(forKey: "followSystem")
        out["autoReport"] = defaults.object(forKey: "autoReport") == nil ? true : defaults.bool(forKey: "autoReport")
        return out
    }

    /// Motion is on unless the page turned it off. The page saves "animation"; this shell used to
    /// read "animate", so a switch turned off came back on at the next launch. The page's name is
    /// read first and the older one is still honoured, so a Mac already set keeps its choice.
    private var animationOn: Bool {
        if let n = defaults.object(forKey: "animation") as? NSNumber { return n.boolValue }
        if let n = defaults.object(forKey: "animate") as? NSNumber { return n.boolValue }
        return true
    }

    /// The accent colour switch, off only when the page turned it off.
    private var accentOn: Bool {
        if let n = defaults.object(forKey: "accentOn") as? NSNumber { return n.boolValue }
        return true
    }

    /// The interface size, kept in the same range the Windows shell uses.
    private var zoom: Double {
        let stored = defaults.object(forKey: "zoom") == nil ? 1.0 : defaults.double(forKey: "zoom")
        if stored < 0.8 { return 0.8 }
        if stored > 1.5 { return 1.5 }
        return (stored * 100).rounded() / 100
    }

    private func saveSettings(_ args: [String: Any]) {
        if let wanted = args["startAtLogin"] as? Bool {
            if let refused = Startup.set(wanted) {
                log("start at login was refused: \(refused)")
            }
        }
        for (key, value) in args where key != "startAtLogin" {
            if let s = value as? String {
                defaults.set(s, forKey: key)
            } else if let b = value as? Bool {
                defaults.set(b, forKey: key)
            } else if let n = value as? NSNumber {
                // A whole number stays whole (30 minutes). A size like 0.9 has to keep its
                // fraction, or 80% and 90% both become 0 and the page springs back to 100%.
                let d = n.doubleValue
                if d == d.rounded() { defaults.set(n.intValue, forKey: key) }
                else { defaults.set(d, forKey: key) }
            }
        }
        if args["checkEvery"] != nil || args["channel"] != nil { startTimer() }
    }

    private func startTimer() {
        timer?.invalidate()
        let minutes = max(5, defaults.object(forKey: "checkEvery") == nil ? 30 : defaults.integer(forKey: "checkEvery"))
        timer = Timer.scheduledTimer(withTimeInterval: Double(minutes) * 60, repeats: true) { [weak self] _ in
            self?.refresh { _, _ in }
        }
        log("checking GitHub every \(minutes) minutes")
    }

    // MARK: open and reveal

    private func open(appId: String?, done: @escaping (Any?, String?) -> Void) {
        guard let id = appId, let app = anyApp(id) else {
            done(nil, "Unknown app"); return
        }
        guard let bundle = bundleURL(app) else { done(nil, "\(app["name"] as? String ?? id) is not installed yet"); return }
        NSWorkspace.shared.openApplication(at: bundle, configuration: NSWorkspace.OpenConfiguration()) { _, error in
            if let error = error { done(nil, error.localizedDescription) } else { done(true, nil) }
        }
    }

    /// Preview: the app's own release page, opened in the browser.
    private func openPage(appId: String?, done: @escaping (Any?, String?) -> Void) {
        guard let id = appId, let app = apps.first(where: { ($0["id"] as? String) == id }),
              let repo = app["repo"] as? String else { done(nil, "Unknown app"); return }
        if let release = latestRelease[id], let tag = release["tag_name"] as? String,
           let url = URL(string: "https://github.com/\(repo)/releases/tag/\(tag)") {
            NSWorkspace.shared.open(url)
            done(true, nil)
        } else if let url = URL(string: "https://github.com/\(repo)/releases") {
            NSWorkspace.shared.open(url)
            done(true, nil)
        } else {
            done(nil, "No release page")
        }
    }

    private func reveal(appId: String?, done: @escaping (Any?, String?) -> Void) {
        guard let id = appId, let app = anyApp(id) else {
            done(nil, "Unknown app"); return
        }
        guard let bundle = bundleURL(app) else { done(nil, HubError.notInstalled.code); return }
        NSWorkspace.shared.activateFileViewerSelecting([bundle])
        done(true, nil)
    }

    private func bundleURL(_ app: [String: Any]) -> URL? {
        guard let name = app["bundle"] as? String ?? (app["name"] as? String).map({ $0 + ".app" }) else { return nil }
        let url = installer.destinationFolder().appendingPathComponent(name)
        return FileManager.default.fileExists(atPath: url.path) ? url : nil
    }

    // MARK: releases

    private func refresh(_ done: @escaping (Any?, String?) -> Void) {
        let repos = Set(apps.compactMap { $0["repo"] as? String })
        guard !repos.isEmpty else { done(nil, "The catalog has no repositories"); return }
        let group = DispatchGroup()
        var failure: String?
        for repo in repos {
            group.enter()
            fetchReleases(repo: repo) { _, error in
                if let error = error {
                    failure = failure ?? error
                    self.log("check failed for \(repo): \(error)")
                }
                group.leave()
            }
        }
        group.notify(queue: .main) {
            self.applyReleases()
            if let failure = failure, self.releasesByRepo.isEmpty {
                done(nil, failure)
                return
            }
            done(["checkedAt": Date().timeIntervalSince1970], nil)
            self.onStateChanged?(self.state())
        }
    }

    private func fetchReleases(repo: String, done: @escaping ([[String: Any]], String?) -> Void) {
        guard let url = URL(string: apiBase + repo + "/releases?per_page=30") else {
            done([], "Bad API address"); return
        }
        var request = URLRequest(url: url)
        request.setValue("MatboHub-mac/\(hubVersion)", forHTTPHeaderField: "User-Agent")
        request.timeoutInterval = 20
        URLSession.shared.dataTask(with: request) { data, _, error in
            if let error = error {
                DispatchQueue.main.async { done([], "Could not reach GitHub: \(error.localizedDescription)") }
                return
            }
            guard let data = data,
                  let list = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]] else {
                DispatchQueue.main.async { done([], "GitHub sent something unexpected") }
                return
            }
            DispatchQueue.main.async {
                self.releasesByRepo[repo] = list
                done(list, nil)
            }
        }.resume()
    }

    /// Fills every app from its own repository's releases.
    private func applyReleases() {
        let beta = defaults.string(forKey: "channel") == "beta"
        for i in apps.indices {
            guard let id = apps[i]["id"] as? String, let repo = apps[i]["repo"] as? String else { continue }
            let all = releasesByRepo[repo] ?? []
            let prefix = apps[i]["tagPrefix"] as? String ?? ""

            // Stable releases that actually carry something this Mac can install.
            var usable: [(version: String, release: [String: Any])] = []
            for release in all {
                if release["draft"] as? Bool == true { continue }
                if !beta && release["prerelease"] as? Bool == true { continue }
                guard let tag = release["tag_name"] as? String, !tag.isEmpty else { continue }
                var version = tag
                if !prefix.isEmpty {
                    guard tag.hasPrefix(prefix) else { continue }
                    version = String(tag.dropFirst(prefix.count))
                } else if version.hasPrefix("v") {
                    version = String(version.dropFirst())
                }
                guard pickAsset(release) != nil else { continue }
                usable.append((version, release))
            }

            apps[i]["history"] = usable.prefix(6).map { entry -> [String] in
                let stamp = (entry.release["published_at"] as? String) ?? ""
                return [entry.version, shortDate(stamp)]
            }
            apps[i]["latest"] = ""
            apps[i]["size"] = ""
            apps[i]["published"] = ""
            apps[i]["notesBody"] = ""
            apps[i]["notes_en"] = []
            apps[i]["notes_ar"] = []
            latestRelease[id] = nil

            guard let newest = usable.max(by: { newer($1.version, than: $0.version) }) else {
                // Nothing installable on this Mac. Keep whatever is installed, offer no update.
                log("no installable Mac release for \(id) among \(all.count) releases from \(repo)")
                apps[i]["update"] = false
                continue
            }
            apps[i]["latest"] = newest.version
            latestRelease[id] = newest.release
            log("latest \(id) = \(newest.version) (\((pickAsset(newest.release)?["name"] as? String) ?? "no asset"))")
            if let asset = pickAsset(newest.release), let size = asset["size"] as? NSNumber {
                apps[i]["size"] = String(format: "%.1f MB", size.doubleValue / 1_048_576)
            }
            if let stamp = newest.release["published_at"] as? String {
                apps[i]["published"] = shortDate(stamp)
            }
            let body = (newest.release["body"] as? String) ?? ""
            let parsed = notes(from: body)
            apps[i]["notesBody"] = body
            apps[i]["notes_en"] = parsed.en
            apps[i]["notes_ar"] = parsed.ar

            let installed = apps[i]["inst"] as? String ?? ""
            apps[i]["update"] = (!installed.isEmpty && newer(newest.version, than: installed))
        }
    }

    /// The Mac download in a release: a zip. A name that says "mac" wins, a name that says
    /// "win" is never taken, and a plain zip is accepted when it is the only one.
    private func pickAsset(_ release: [String: Any]) -> [String: Any]? {
        guard let assets = release["assets"] as? [[String: Any]] else { return nil }
        let zips = assets.filter { (($0["name"] as? String) ?? "").lowercased().hasSuffix(".zip") }
            .filter { !((($0["name"] as? String) ?? "").lowercased().contains("win")) }
        return zips.first { (($0["name"] as? String) ?? "").lowercased().contains("mac") } ?? zips.first
    }

    /// Release notes: the bullets under the version heading, English first, then the Arabic
    /// section when the release carries one.
    private func notes(from body: String) -> (en: [String], ar: [String]) {
        var en: [String] = [], ar: [String] = []
        var inArabic = false
        for raw in body.components(separatedBy: .newlines) {
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.contains("بالعربي") { inArabic = true; continue }
            if line.hasPrefix("- ") || line.hasPrefix("• ") {
                let text = String(line.dropFirst(2)).trimmingCharacters(in: .whitespaces)
                guard !text.isEmpty else { continue }
                if inArabic { ar.append(text) } else { en.append(text) }
            }
        }
        return (Array(en.prefix(5)), Array(ar.prefix(5)))
    }

    private func shortDate(_ iso: String) -> String {
        let formatter = ISO8601DateFormatter()
        guard let date = formatter.date(from: iso) else { return iso }
        let out = DateFormatter()
        out.locale = Locale(identifier: "en_US_POSIX")
        out.dateFormat = "MMM d, yyyy"
        return out.string(from: date)
    }

    /// A byte count the way the strip prints it: the same text the bridge puts in an event, so a
    /// page that reads the list and a page that is listening see the same numbers.
    private func sizeText(_ bytes: Double) -> String {
        guard bytes > 0 else { return "0 MB" }
        if bytes >= 1_073_741_824 { return String(format: "%.1f GB", bytes / 1_073_741_824) }
        return String(format: "%.1f MB", bytes / 1_048_576)
    }

    private func versionParts(_ s: String) -> [Int] {
        let core = s.split(separator: "-").first.map(String.init) ?? s
        return core.split(separator: ".").map { Int($0) ?? 0 }
    }

    private func newer(_ a: String, than b: String) -> Bool {
        let x = versionParts(a), y = versionParts(b)
        for i in 0..<max(x.count, y.count) {
            let l = i < x.count ? x[i] : 0
            let r = i < y.count ? y[i] : 0
            if l != r { return l > r }
        }
        return false
    }

    // MARK: download

    private func download(appId: String?, done: @escaping (Any?, String?) -> Void) {
        guard let id = appId, let index = appIndex(id) else { done(nil, "Unknown app"); return }
        if downloaders[id]?.isRunning == true { done(nil, "Already downloading"); return }

        let version = apps[index]["latest"] as? String ?? ""
        guard !version.isEmpty, let release = latestRelease[id] else {
            done(nil, "There is no Mac download for this app yet."); return
        }
        guard let asset = pickAsset(release),
              let urlString = asset["browser_download_url"] as? String,
              let url = URL(string: urlString) else {
            let names = ((release["assets"] as? [[String: Any]]) ?? []).compactMap { $0["name"] as? String }
            log("no Mac asset in \(release["tag_name"] as? String ?? "the latest release"): \(names.joined(separator: ", "))")
            done(nil, HubError.noMacAsset.code); return
        }

        let name = (asset["name"] as? String) ?? "\(id)-\(version)-mac.zip"
        let destination = installer.downloadsFolder.appendingPathComponent(name)
        // The release's own digest first; a release that carries none falls back to the
        // SHA256SUMS.txt beside it, which is the file the Windows shell also reads.
        digests[id] = Engine.digestFrom(asset) ?? Engine.digestFromSums(release: release, assetName: name)
        if digests[id] == nil {
            log("no checksum published for \(name), so it will not be installed")
        }
        try? FileManager.default.removeItem(at: destination)
        let downloader = Downloader()
        downloaders[id] = downloader
        log("download \(id) \(version) from \(url.lastPathComponent)")

        downloader.start(url: url, destination: destination, progress: { p in
            let rate = p.rate > 0 ? String(format: "%.1f MB/s", p.rate / 1_048_576) : ""
            let text = p.total > 0 ? "\(rate) · \(Int(p.percent))%" : rate
            self.emit("download.progress", ["id": id, "pct": p.percent, "text": text,
                                            "bytes": p.received, "total": p.total, "rate": p.rate])
            let title = self.apps.first { ($0["id"] as? String) == id }?["name"] as? String ?? id
            let live: [String: Any] = ["id": id, "title": title,
                                       "percent": Int(p.percent.rounded()),
                                       "moved": self.sizeText(Double(p.received)),
                                       "total": self.sizeText(Double(p.total)),
                                       "rate": self.sizeText(p.rate),
                                       "movedBytes": Int(p.received), "totalBytes": Int(p.total),
                                       "rateBytes": Int(p.rate),
                                       "stage": "transfer", "running": true]
            DispatchQueue.main.async {
                self.transfers[id] = live
                self.onActivity?("arrow.down.circle", "MatboHub \u{00B7} \(title) \(Int(p.percent))%")
                // The Dock is the Mac's taskbar button: the badge is the same fact on the icon.
                NSApp.dockTile.badgeLabel = "\(Int(p.percent))%"
            }
        }, finish: { file, error in
            self.downloaders[id] = nil
            DispatchQueue.main.async {
                self.transfers[id] = nil
                NSApp.dockTile.badgeLabel = nil
            }
            if self.cancelled.remove(id) != nil { return }
            if let error = error {
                self.log("download failed \(id): \(error.localizedDescription)")
                self.emit("download.failed", ["id": id, "message": error.localizedDescription,
                                              "code": "download_failed"])
                return
            }
            guard let file = file else { return }
            self.archives[id] = file
            self.log("download finished \(id) \(version)")
            self.emit("download.done", ["id": id, "version": version])
            if self.installAfterDownload.remove(id) != nil { self.startInstall(id: id) }
        })
        done(true, nil)
    }

    private func cancel(appId: String?, done: @escaping (Any?, String?) -> Void) {
        guard let id = appId, let downloader = downloaders[id] else { done(nil, "Nothing to cancel"); return }
        cancelled.insert(id)
        downloader.cancel()
        downloaders[id] = nil
        transfers[id] = nil
        emit("download.failed", ["id": id, "message": "Cancelled", "cancelled": true])
        done(true, nil)
    }

    // MARK: install, rollback, remove

    private func install(appId: String?, done: @escaping (Any?, String?) -> Void) {
        guard let id = appId, appIndex(id) != nil else { done(nil, "Unknown app"); return }
        guard archives[id] != nil else { done(nil, "Download it first."); return }
        done(true, nil)
        startInstall(id: id)
    }

    /// The install itself, after the archive is on disk. The file is checked against the checksum
    /// the release publishes before a single byte of it is unpacked: a download that is not the
    /// bytes that were published is not installed, the same rule the Windows shell has.
    private func startInstall(id: String) {
        guard let index = appIndex(id) else { return }
        guard let archive = archives[id] else { return }

        Stages.shared.begin("install.check", wait: true)
        defer { Stages.shared.end("install.check") }

        guard let expected = digests[id], !expected.isEmpty else {
            archives[id] = nil
            try? FileManager.default.removeItem(at: archive)
            emit("install.failed", ["id": id, "message": "no checksum", "code": "no_checksum"])
            return
        }

        guard let actual = Engine.sha256(of: archive) else {
            emit("install.failed", ["id": id, "message": "the file could not be read", "code": "hash_mismatch"])
            return
        }

        if actual.caseInsensitiveCompare(expected) != .orderedSame {
            log("checksum mismatch for \(archive.lastPathComponent): expected \(expected), got \(actual)")
            archives[id] = nil
            try? FileManager.default.removeItem(at: archive)
            emit("install.failed", ["id": id, "message": "checksum mismatch", "code": "hash_mismatch"])
            return
        }

        log("checksum matches for \(archive.lastPathComponent)")
        onActivity?("arrow.down.circle", "MatboHub \u{00B7} installing \((apps[index]["name"] as? String) ?? id)")
        let appName = (apps[index]["name"] as? String) ?? id
        let version = apps[index]["latest"] as? String ?? ""
        let isHub = (id == "matbo-hub")

        DispatchQueue.global(qos: .userInitiated).async {
            do {
                let placed = try self.installer.install(archive: archive, appName: appName, newVersion: version) { pct, stage, _ in
                    self.emit("install.progress", ["id": id, "pct": pct * 100, "stage": stage])
                    // The strip keeps its place through the install: the transfer entry stays,
                    // with the stage named and no byte counts, which is what the Windows shell
                    // sends in the same phase.
                    let live: [String: Any] = ["id": id, "title": appName,
                                               "percent": Int((pct * 100).rounded()),
                                               "moved": self.sizeText(0), "total": self.sizeText(0),
                                               "rate": self.sizeText(0),
                                               "movedBytes": 0, "totalBytes": 0, "rateBytes": 0,
                                               "stage": stage, "running": true]
                    DispatchQueue.main.async { self.transfers[id] = live }
                }
                DispatchQueue.main.async {
                    self.archives[id] = nil
                    self.transfers[id] = nil
                    self.probeInstalled()
                    self.log("installed \(appName) \(version)")
                    // The page calls this "path": it is the folder the app actually went into, and
                    // a toast names it when that is not /Applications.
                    self.emit("install.done", ["id": id, "version": version, "restart": isHub,
                                               "path": placed.folder.path])
                    self.onStateChanged?(self.state())
                    if isHub { self.relaunchHub() }
                }
            } catch {
                self.log("install failed \(appName): \(error.localizedDescription)")
                DispatchQueue.main.async { self.transfers[id] = nil }
                AutoReport.failure(kind: "install", appId: id,
                                   detail: "install failed for \(appName) \(version): \(error.localizedDescription)",
                                   hub: self.hubVersion)
                self.emit("install.failed", ["id": id, "message": error.localizedDescription,
                                              "code": (error as? HubError)?.code ?? "install_failed"])
            }
        }
    }

    /// The Hub cannot replace itself in memory, so it opens the new copy and quits.
    private func relaunchHub() {
        guard let app = apps.first(where: { ($0["id"] as? String) == "matbo-hub" }),
              let bundle = bundleURL(app) else { return }
        let config = NSWorkspace.OpenConfiguration()
        config.createsNewApplicationInstance = true
        NSWorkspace.shared.openApplication(at: bundle, configuration: config) { _, _ in
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) { NSApp.terminate(nil) }
        }
    }

    private func rollback(appId: String?, done: @escaping (Any?, String?) -> Void) {
        guard let id = appId, let index = appIndex(id) else { done(nil, "Unknown app"); return }
        let appName = (apps[index]["name"] as? String) ?? id
        DispatchQueue.global(qos: .userInitiated).async {
            do {
                let restored = try self.installer.rollback(appName: appName)
                DispatchQueue.main.async {
                    self.probeInstalled()
                    self.log("rolled back \(appName) to \(restored.version)")
                    self.emit("install.done", ["id": id, "version": restored.version,
                                               "rolledBack": true, "path": restored.folder.path])
                    self.onStateChanged?(self.state())
                }
            } catch {
                self.log("rollback failed \(appName): \(error.localizedDescription)")
                AutoReport.failure(kind: "install", appId: id,
                                   detail: "rollback failed for \(appName): \(error.localizedDescription)",
                                   hub: self.hubVersion)
                self.emit("install.failed", ["id": id, "message": error.localizedDescription,
                                              "code": (error as? HubError)?.code ?? "install_failed"])
            }
        }
        done(true, nil)
    }

    /// Removing an app takes only its bundle, the way dragging it to the Trash would. Its data
    /// folders are left exactly where they are.
    private func uninstall(appId: String?, done: @escaping (Any?, String?) -> Void) {
        guard let id = appId, let index = appIndex(id) else { done(nil, "Unknown app"); return }
        let appName = (apps[index]["name"] as? String) ?? id
        do {
            let trashed = try installer.uninstall(appName: appName)
            probeInstalled()
            log("removed \(appName) to \(trashed.path)")
            emit("install.done", ["id": id, "removed": true])
            onStateChanged?(state())
            done(["trashed": trashed.path], nil)
        } catch {
            log("remove failed \(appName): \(error.localizedDescription)")
            done(nil, (error as? HubError)?.code ?? error.localizedDescription)
        }
    }

    // MARK: reports

    /// What a report would carry, listed before anything is sent: the same summary and the
    /// same log tail that would go, with their size, and what is deliberately left out.
    private func reportPreview() -> [String: Any] {
        let summary = LogReport.summary(appName: "MatboHub", appId: "matbo-hub", appVersion: hubVersion,
                                        hub: hubVersion, onDisk: hubVersion, detail: "")
        let log = Log.tail(maxChars: LogReport.maxLog)
        let lines = log.isEmpty ? 0 : log.split(separator: "\n", omittingEmptySubsequences: false).count
        let included: [String] = [
            "This Mac: \(LogReport.osText())",
            "Hub version: \(hubVersion)",
            "Apps in the catalog: \(apps.count)",
            "The last \(lines) lines of the log (\(log.count) characters)",
            "Nothing else: no machine name, no account name, no file names, no project names"
        ]
        let text = summary + "\n\nLog:\n" + log
        return ["included": included, "characters": text.count]
    }

    /// The button: the copy stays on disk, and the same report goes to the logs worker the
    /// Windows shell posts to. One log, one route, the same fields on both platforms.
    private func report(appId: String?, done: @escaping (Any?, String?) -> Void) {
        let id = appId ?? "matbo-hub"
        let app = apps.first(where: { ($0["id"] as? String) == id })
        let name = (app?["name"] as? String) ?? "MatboHub"
        let version = (app?["inst"] as? String) ?? (id == "matbo-hub" ? hubVersion : "")
        let onDisk = (app?["inst"] as? String) ?? ""

        DispatchQueue.global(qos: .userInitiated).async {
            let outcome = LogReport.send(appName: name, appId: id, appVersion: version, hub: self.hubVersion,
                                         kind: "report", detail: "Report from \(name) \(version)",
                                         onDisk: onDisk, keepCopy: true)
            DispatchQueue.main.async {
                self.log("report for \(name): \(outcome.ok ? "sent \(outcome.message)" : outcome.message)")
                done(["path": outcome.path, "ok": outcome.ok, "sent": outcome.ok, "number": outcome.number,
                      "url": outcome.issueURL, "message": outcome.message], nil)
            }
        }
    }

    // MARK: hardware

    private func hardware() -> [String: Any] {
        let v = ProcessInfo.processInfo.operatingSystemVersion
        let os = "\(v.majorVersion).\(v.minorVersion)" + (v.patchVersion > 0 ? ".\(v.patchVersion)" : "")
        let model = sysctl("hw.model") ?? "Mac"
        let cpu = sysctl("machdep.cpu.brand_string") ?? "Unknown"
        let memory = ProcessInfo.processInfo.physicalMemory / 1_073_741_824
        var gpu = "Unknown"
        if let device = MTLCreateSystemDefaultDevice() { gpu = device.name }
        return ["os": os, "machine": "\(model) · \(cpu)", "memory": "\(memory) GB",
                "graphics": gpu, "hub": hubVersion]
    }

    private func sysctl(_ name: String) -> String? {
        var size = 0
        guard sysctlbyname(name, nil, &size, nil, 0) == 0, size > 0 else { return nil }
        var buffer = [CChar](repeating: 0, count: size)
        guard sysctlbyname(name, &buffer, &size, nil, 0) == 0 else { return nil }
        return String(cString: buffer)
    }

    // MARK: the "..." menus

    /// Opens one of the three folders the menus name. The answer is data either way: `ok` when
    /// it opened, and otherwise a code the page turns into his own language, plus the path when
    /// there was one to look for. The log line stays English and carries the path and the
    /// reason, because the log is what a report is built from.
    private func openFolder(args: [String: Any], done: @escaping (Any?, String?) -> Void) {
        let which = args["which"] as? String ?? ""
        var folder: String?
        switch which {
        case "logs":
            folder = Log.folder.path
        case "data":
            folder = installer.supportFolder.path
        case "app":
            if let id = args["id"] as? String,
               let app = apps.first(where: { ($0["id"] as? String) == id }) {
                folder = appDataFolder(app)
            }
        default:
            folder = nil
        }

        guard let path = folder else {
            Log.warn("menu: asked for the \(which) folder and there is none for it")
            done(["ok": false, "code": "not_found"], nil)
            return
        }

        guard FileManager.default.fileExists(atPath: path) else {
            Log.warn("menu: the \(which) folder is not there (\(path))")
            done(["ok": false, "code": "not_found", "path": path], nil)
            return
        }

        if NSWorkspace.shared.open(URL(fileURLWithPath: path, isDirectory: true)) {
            log("menu: opened the \(which) folder (\(path))")
            done(["ok": true, "path": path], nil)
        } else {
            Log.warn("menu: the system would not open the \(which) folder (\(path))")
            done(["ok": false, "code": "not_permitted", "path": path], nil)
        }
    }

    /// The folder an app keeps its own data in, which is what "Open app folder" means here:
    /// on this side that is the app's Application Support folder. A path comes back even when
    /// nothing is there yet, so the menu can say which folder it looked for.
    private func appDataFolder(_ app: [String: Any]) -> String? {
        guard let name = (app["name"] as? String) ?? (app["id"] as? String), !name.isEmpty else { return nil }
        let home = NSHomeDirectory()
        let candidates = [home + "/Library/Application Support/" + name,
                          home + "/Library/Containers/" + name]
        return candidates.first { FileManager.default.fileExists(atPath: $0) } ?? candidates[0]
    }

    /// Opens a link, and only a web link. Anything else is refused by code rather than handed
    /// to the system to guess at, and the refused string goes into the log.
    private func openUrl(args: [String: Any], done: @escaping (Any?, String?) -> Void) {
        let raw = (args["url"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        guard let url = URL(string: raw), let scheme = url.scheme?.lowercased(),
              scheme == "http" || scheme == "https",
              let host = url.host, !host.isEmpty else {
            Log.warn("menu: refused to open \"\(raw)\", it is not a web address")
            done(["ok": false, "code": "not_web_address"], nil)
            return
        }
        if NSWorkspace.shared.open(url) {
            log("menu: opened \(url.absoluteString)")
            done(["ok": true], nil)
        } else {
            Log.warn("menu: the system would not open \(url.absoluteString)")
            done(["ok": false, "code": "not_permitted"], nil)
        }
    }

    /// Puts a line on the clipboard. Nothing to copy is an answer with a code, not a silent
    /// no-op, and the clipboard refusing the write is one too.
    private func copyToClipboard(args: [String: Any], done: @escaping (Any?, String?) -> Void) {
        let text = args["text"] as? String ?? ""
        guard !text.isEmpty else {
            Log.warn("menu: asked to copy nothing")
            done(["ok": false, "code": "nothing_to_copy"], nil)
            return
        }
        let board = NSPasteboard.general
        board.clearContents()
        if board.setString(text, forType: .string) {
            log("menu: copied \(text.count) characters to the clipboard")
            done(["ok": true], nil)
        } else {
            Log.warn("menu: the clipboard refused \(text.count) characters")
            done(["ok": false, "code": "not_permitted"], nil)
        }
    }

    /// About is data, not a window: the page draws the panel. The build is the commit the app
    /// was built from, stamped in by `build.sh`; a build with no stamp says so rather than
    /// showing a version number twice.
    private func about(done: @escaping (Any?, String?) -> Void) {
        log("menu: the About panel was opened")
        done(["version": hubVersion,
              "commit": buildStamp,
              "logPath": Log.file.path,
              "dataPath": installer.supportFolder.path], nil)
    }

    /// The strip at the top of the window that the traffic lights sit in. The page pads its
    /// sidebar and its toolbar by this, so nothing it draws ends up under the buttons. Measured
    /// from the window's own close button, and the standard title bar height when there is no
    /// window to measure.
    private var titlebarInset: Double {
        guard let window = NSApp.windows.first(where: { $0 is HubWindow }) ?? NSApp.keyWindow else { return 28 }
        if let button = window.standardWindowButton(.closeButton) {
            let inWindow = button.convert(button.bounds, to: nil)
            let fromTop = window.frame.height - inWindow.maxY
            if fromTop > 0 && fromTop < 60 { return (fromTop + 8).rounded() }
        }
        return 28
    }

    private var buildStamp: String {
        if !BuildStamp.commit.isEmpty { return BuildStamp.commit }
        return Bundle.main.infoDictionary?["CFBundleVersion"] as? String ?? ""
    }

    // MARK: plumbing

    /// "sha256:abc…" from the release, or nil. The prefix is dropped and the hex is what is compared.
    private static func digestFrom(_ asset: [String: Any]) -> String? {
        guard let raw = asset["digest"] as? String, !raw.isEmpty else { return nil }
        if let colon = raw.firstIndex(of: ":") {
            let kind = raw[raw.startIndex..<colon].lowercased()
            guard kind == "sha256" else { return nil }
            return String(raw[raw.index(after: colon)...])
        }
        return raw
    }

    /// The checksum from the release's SHA256SUMS.txt, for a release whose asset carries no digest
    /// of its own. This is the rare path, so it may wait a moment; a release without either file
    /// is a release the Hub will not install.
    private static func digestFromSums(release: [String: Any], assetName: String) -> String? {
        guard let assets = release["assets"] as? [[String: Any]],
              let sums = assets.first(where: { (($0["name"] as? String) ?? "").uppercased() == "SHA256SUMS.TXT" }),
              let urlString = sums["browser_download_url"] as? String,
              let url = URL(string: urlString) else { return nil }

        let semaphore = DispatchSemaphore(value: 0)
        var found: String?
        let task = URLSession.shared.dataTask(with: url) { data, _, _ in
            if let data = data, let text = String(data: data, encoding: .utf8) {
                for line in text.components(separatedBy: .newlines) {
                    let parts = line.split(separator: " ", omittingEmptySubsequences: true)
                    if parts.count >= 2, parts[1] == Substring(assetName) {
                        found = String(parts[0]).lowercased()
                        break
                    }
                }
            }
            semaphore.signal()
        }
        task.resume()
        _ = semaphore.wait(timeout: .now() + 10)
        return found
    }

    /// The SHA-256 of a file, read a megabyte at a time so a big download is not held in memory.
    private static func sha256(of url: URL) -> String? {
        guard let handle = try? FileHandle(forReadingFrom: url) else { return nil }
        defer { try? handle.close() }

        var hasher = SHA256()
        while true {
            let data = handle.readData(ofLength: 1 << 20)
            if data.isEmpty { break }
            hasher.update(data: data)
        }
        return hasher.finalize().map { String(format: "%02x", $0) }.joined()
    }

    private func emit(_ event: String, _ data: Any) { onEmit?(event, data) }

    /// One log, the contract's format, the file a report is built from.
    private func log(_ line: String) {
        Log.info(line)
        NSLog("MatboHub: \(line)")
    }
}
