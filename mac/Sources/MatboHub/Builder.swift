import AppKit
import CryptoKit
import Foundation
import UniformTypeIdentifiers

/// The Builder, Mac side. It is the same tool the Windows shell draws: one build at a time, the
/// same five steps on the page, every line of output shown and saved as it happens, and the
/// finished app installed through the same path a downloaded update takes. What differs is the
/// recipe. A Mac project answers with a command that makes a `.app` bundle, and the bundle is
/// what gets packaged and installed. There is no default recipe here, because a bare
/// `swift build` makes an executable and not something the Hub can install.
final class Builder {
    struct Project: Codable {
        var folder: String = ""
        var id: String = ""
        var name: String = ""
        var description: String = ""
        var icon: String = ""
        var version: String = ""
        var build: String = ""
        var workingDirectory: String = ""
        var output: String = ""
        var app: String = ""
        var launchAfterInstall: Bool = true
        var addedAt: String = ""
    }

    struct Failure: Codable {
        var projectId: String = ""
        var projectName: String = ""
        var step: String = ""
        var message: String = ""
        var logPath: String = ""
        var at: String = ""
        var duration: String = ""
    }

    struct Toolchain {
        var found: Bool
        var version: String
        var path: String
    }

    /// The five steps the page draws, in the order the Windows page draws them.
    static let steps = ["Read project", "Resolve", "Build", "Package", "Register"]

    /// The ids the Hub ships on either platform. The Builder never builds over one of them.
    static let shipped = ["matbo-hub", "fcp-archiver", "appshub", "project-archiver", "transfer", "video-assets"]

    var onEvent: ((String, Any) -> Void)?

    private let installer: Installer
    private let fm = FileManager.default
    private let queue = DispatchQueue(label: "com.matbohub.builder", qos: .userInitiated)
    private let logLock = NSLock()
    private var logHandle: FileHandle?
    private var runningId: String?
    private var process: Process?
    private var stopRequested = false
    private var warnings = 0
    private var errors = 0
    private var toolchainCache: (value: Toolchain, at: Date)?

    /// A build step may not run for ever. The same hour the Windows Builder allows.
    private static let stepLimit: TimeInterval = 60 * 60

    private static let clock: DateFormatter = {
        let formatter = DateFormatter()
        formatter.dateFormat = "HH:mm:ss"
        formatter.locale = Locale(identifier: "en_US_POSIX")
        return formatter
    }()

    init(installer: Installer) {
        self.installer = installer
    }

    // MARK: where the Builder keeps its things

    var root: URL { BuilderGate.supportFolder.appendingPathComponent("Builder", isDirectory: true) }
    var projectsFile: URL { root.appendingPathComponent("projects.json") }
    var failureFile: URL { root.appendingPathComponent("last-failure.json") }
    var iconsFolder: URL { root.appendingPathComponent("icons", isDirectory: true) }
    var logsRoot: URL { root.appendingPathComponent("builds", isDirectory: true) }

    private func staging(_ id: String, _ version: String) -> URL {
        logsRoot
            .appendingPathComponent(id, isDirectory: true)
            .appendingPathComponent(version.isEmpty ? "0.0.0" : version, isDirectory: true)
    }

    private func logPath(_ id: String, _ version: String) -> URL {
        staging(id, version).appendingPathComponent("build.log")
    }

    // MARK: what the page asks for

    /// One answer for the whole page: whether the Builder is switched on here, what compiler this
    /// Mac actually has, and the projects with what each one last did.
    func state() -> [String: Any] {
        let tool = toolchainInfo()
        return [
            "unlocked": BuilderGate.isUnlocked(),
            "toolchain": ["found": tool.found, "version": tool.version, "path": tool.path],
            "projects": projects().map { row($0) },
            "running": runningId ?? "",
            "steps": Builder.steps,
            "root": root.path,
            "logs": logsRoot.path,
            "installRoot": installer.destinationFolder().path
        ]
    }

    func projects() -> [Project] {
        guard let data = try? Data(contentsOf: projectsFile) else { return [] }
        return (try? JSONDecoder().decode([Project].self, from: data)) ?? []
    }

    private func save(_ list: [Project]) {
        do {
            try fm.createDirectory(at: root, withIntermediateDirectories: true)
            let encoder = JSONEncoder()
            encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
            try encoder.encode(list).write(to: projectsFile, options: .atomic)
        } catch {
            Log.warn("Builder: the project list could not be saved (\(error.localizedDescription))")
        }
    }

    private func row(_ project: Project) -> [String: Any] {
        let built = LocalApps.find(project.id)
        let failure = lastFailure()
        let failed = failure != nil && failure?.projectId == project.id
        var out: [String: Any] = [
            "id": project.id,
            "name": project.name,
            "detail": project.folder,
            "version": project.version,
            "built": built?.version ?? "",
            "builtAt": built?.builtAt ?? "",
            "duration": built?.duration ?? "",
            "status": failed ? "failed" : (built == nil ? "never" : "built"),
            "logPath": logPath(project.id, project.version).path,
            "running": runningId == project.id
        ]
        if let failure = failure, failed {
            out["message"] = failure.message
            out["failedStep"] = failure.step
            out["at"] = failure.at
        }
        return out
    }

    func lastFailure() -> Failure? {
        guard let data = try? Data(contentsOf: failureFile) else { return nil }
        return try? JSONDecoder().decode(Failure.self, from: data)
    }

    private func saveFailure(_ failure: Failure) {
        do {
            try fm.createDirectory(at: root, withIntermediateDirectories: true)
            try JSONEncoder().encode(failure).write(to: failureFile, options: .atomic)
        } catch {
            Log.warn("Builder: the failure could not be written (\(error.localizedDescription))")
        }
    }

    // MARK: adding a project

    /// The folder picker or the zip picker. The page cannot open either one itself, so the shell
    /// does it and answers with the path, and the page sends that path straight back.
    func choose(kind: String) -> String? {
        let panel = NSOpenPanel()
        panel.allowsMultipleSelection = false
        panel.canChooseFiles = kind != "folder"
        panel.canChooseDirectories = kind == "folder"
        if kind == "zip" { panel.allowedContentTypes = [.zip] }
        panel.prompt = kind == "folder" ? "Add project" : "Add zip"
        guard panel.runModal() == .OK else { return nil }
        return panel.url?.path
    }

    func add(path: String, kind: String) -> ([String: Any]?, String?) {
        guard BuilderGate.isUnlocked() else { return (nil, "The Builder is not switched on for this Mac") }
        if kind == "zip" { return addZip(path: path) }
        return addFolder(path: path)
    }

    private func addFolder(path: String) -> ([String: Any]?, String?) {
        let (project, error) = read(folder: path)
        guard let project = project else { return (nil, error) }
        var all = projects()
        if let index = all.firstIndex(where: { $0.id == project.id }) {
            all[index] = project
        } else {
            all.append(project)
        }
        save(all)
        Log.info("Builder: added \(project.id) from \(path)")
        return (row(project), nil)
    }

    private func addZip(path: String) -> ([String: Any]?, String?) {
        guard runningId == nil else {
            return (nil, "A build is running. A zip is unpacked into the Builder's own folder, so add it when the build has finished")
        }
        let source = URL(fileURLWithPath: path)
        guard fm.fileExists(atPath: source.path) else { return (nil, "That file is not there") }
        let name = source.deletingPathExtension().lastPathComponent
        let target = root
            .appendingPathComponent("_staging", isDirectory: true)
            .appendingPathComponent(name, isDirectory: true)
        do {
            if fm.fileExists(atPath: target.path) { try fm.removeItem(at: target) }
            try fm.createDirectory(at: target, withIntermediateDirectories: true)
            let unzip = Process()
            unzip.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
            unzip.arguments = ["-x", "-k", source.path, target.path]
            try unzip.run()
            unzip.waitUntilExit()
            guard unzip.terminationStatus == 0 else { return (nil, "The zip could not be unpacked") }
        } catch {
            return (nil, "The zip could not be unpacked: \(error.localizedDescription)")
        }
        return addFolder(path: projectRoot(of: target).path)
    }

    /// A zip that holds one folder and nothing else is that folder, which is the path he would
    /// have picked by hand.
    private func projectRoot(of staging: URL) -> URL {
        if let items = try? fm.contentsOfDirectory(at: staging, includingPropertiesForKeys: [.isDirectoryKey]) {
            let folders = items.filter { (try? $0.resourceValues(forKeys: [.isDirectoryKey]).isDirectory) == true }
            let files = items.filter { (try? $0.resourceValues(forKeys: [.isDirectoryKey]).isDirectory) != true }
            if folders.count == 1 && files.isEmpty { return folders[0] }
        }
        return staging
    }

    func remove(id: String) {
        save(projects().filter { $0.id != id })
        Log.info("Builder: removed the project \(id)")
    }

    func openLog(id: String) -> String? {
        guard let project = projects().first(where: { $0.id == id }) else { return "Unknown project" }
        var path = logPath(project.id, project.version)
        if !fm.fileExists(atPath: path.path), let built = LocalApps.find(id) {
            path = logPath(built.id, built.version)
        }
        if !fm.fileExists(atPath: path.path), let failure = lastFailure(), failure.projectId == id {
            path = URL(fileURLWithPath: failure.logPath)
        }
        guard fm.fileExists(atPath: path.path) else { return "There is no log for this project yet" }
        NSWorkspace.shared.open(path)
        return nil
    }

    // MARK: the compiler this Mac actually has

    /// Read fresh on the page's first ask, then kept for half a minute: this runs two small
    /// processes, and the answer only changes when someone installs Apple's tools.
    func toolchainInfo() -> Toolchain {
        if let cached = toolchainCache, Date().timeIntervalSince(cached.at) < 30 { return cached.value }
        let value = probeToolchain()
        toolchainCache = (value, Date())
        return value
    }

    private func probeToolchain() -> Toolchain {
        // `xcode-select -p` answers without opening anything. Asking xcrun for a compiler on a Mac
        // with no tools is what pops Apple's installer, and a probe must never do that.
        let developer = Builder.output("/usr/bin/xcode-select", ["-p"]).trimmingCharacters(in: .whitespacesAndNewlines)
        var candidates: [String] = []
        if !developer.isEmpty { candidates.append(developer + "/usr/bin/swift") }
        candidates.append("/usr/bin/swift")
        var swiftPath = ""
        for candidate in candidates where fm.isExecutableFile(atPath: candidate) {
            swiftPath = candidate
            break
        }
        guard !swiftPath.isEmpty else { return Toolchain(found: false, version: "", path: "") }
        let text = Builder.output(swiftPath, ["--version"])
        let first = text.split(separator: "\n").first.map(String.init) ?? ""
        return Toolchain(found: true, version: Builder.shortVersion(first), path: swiftPath)
    }

    /// "Apple Swift version 6.2 (swiftlang-…)" is 6.2 on the page, the way "SDK 10.0.100" is on
    /// Windows.
    private static func shortVersion(_ text: String) -> String {
        guard let range = text.range(of: "[0-9]+(\\.[0-9]+)+", options: .regularExpression) else {
            return text.trimmingCharacters(in: .whitespacesAndNewlines)
        }
        return String(text[range])
    }

    /// The one download this page can start, and only when there is no compiler at all: Apple's
    /// own installer. It is a system dialog with his password, not something the Hub installs.
    func installTools() -> String? {
        guard BuilderGate.isUnlocked() else { return "The Builder is not switched on for this Mac" }
        guard !toolchainInfo().found else { return nil }
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/xcode-select")
        process.arguments = ["--install"]
        do {
            try process.run()
        } catch {
            return "Apple's installer could not be opened: \(error.localizedDescription)"
        }
        process.waitUntilExit()
        guard process.terminationStatus == 0 else {
            return "Apple's installer did not open (exit \(process.terminationStatus))"
        }
        toolchainCache = nil
        Log.info("Builder: Apple's Command Line Tools installer was opened")
        return nil
    }

    // MARK: reading a project

    private func read(folder path: String) -> (Project?, String) {
        var isDirectory: ObjCBool = false
        guard fm.fileExists(atPath: path, isDirectory: &isDirectory), isDirectory.boolValue else {
            return (nil, "That folder is not there")
        }
        let root = URL(fileURLWithPath: path).standardizedFileURL
        let manifest = root.appendingPathComponent("hubbuild.json")
        guard fm.fileExists(atPath: manifest.path) else {
            if fm.fileExists(atPath: root.appendingPathComponent("Package.swift").path) {
                return (nil, "This folder has no hubbuild.json. A Swift package builds an executable, not an app bundle, so the Builder needs a hubbuild.json that says how the .app is made")
            }
            return (nil, "This folder has no hubbuild.json in it")
        }
        guard let data = try? Data(contentsOf: manifest),
              let body = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else {
            return (nil, "hubbuild.json could not be read")
        }

        let id = (body["id"] as? String ?? "").trimmingCharacters(in: .whitespaces).lowercased()
        guard BuilderRules.usableId(id) else {
            return (nil, "The id in hubbuild.json must be lowercase letters, digits and dashes, up to 41 characters")
        }
        if Builder.shipped.contains(id) {
            return (nil, "The id \"\(id)\" belongs to an app the Hub ships, so the Builder will not build it. Give the project its own id in hubbuild.json")
        }

        let build = (body["build"] as? String ?? "").trimmingCharacters(in: .whitespaces)
        guard !build.isEmpty else { return (nil, "hubbuild.json does not say how to build the project (\"build\")") }
        let output = (body["output"] as? String ?? "").trimmingCharacters(in: .whitespaces)
        guard !output.isEmpty else { return (nil, "hubbuild.json does not say what to take from the build (\"output\")") }

        var version = (body["version"] as? String ?? "").trimmingCharacters(in: .whitespaces)
        if !version.isEmpty && !BuilderRules.usableVersion(version) {
            return (nil, "The version in hubbuild.json is not usable. " + BuilderRules.versionRule)
        }
        if version.lowercased() == "app" || version.lowercased() == "exe" { version = "" }

        let working = resolve(root, body["workingDirectory"] as? String) ?? root
        let outputURL = resolve(root, output) ?? root.appendingPathComponent(output)
        let project = Project(
            folder: root.path,
            id: id,
            name: (body["name"] as? String).flatMap { $0.trimmingCharacters(in: .whitespaces).isEmpty ? nil : $0 } ?? id,
            description: (body["description"] as? String ?? "").trimmingCharacters(in: .whitespaces),
            icon: resolve(root, body["icon"] as? String)?.path ?? "",
            version: version,
            build: build,
            workingDirectory: working.path,
            output: outputURL.standardizedFileURL.path,
            app: Builder.bundleName(body["app"] as? String ?? body["exe"] as? String ?? ""),
            launchAfterInstall: (body["launchAfterInstall"] as? Bool) ?? true,
            addedAt: ISO8601DateFormatter().string(from: Date())
        )
        return (project, "")
    }

    private func resolve(_ root: URL, _ value: String?) -> URL? {
        let text = (value ?? "").trimmingCharacters(in: .whitespaces)
        guard !text.isEmpty else { return nil }
        if text.hasPrefix("/") { return URL(fileURLWithPath: text).standardizedFileURL }
        return root.appendingPathComponent(text).standardizedFileURL
    }

    private static func bundleName(_ value: String) -> String {
        let text = value.trimmingCharacters(in: .whitespaces)
        return text.hasSuffix(".app") ? String(text.dropLast(4)) : text
    }

    // MARK: building

    /// Answers straight away and reports on the page as it goes, so a long build never looks like
    /// a dead button. One build at a time for the whole Hub, the same rule as Windows.
    func build(id: String) -> String? {
        guard BuilderGate.isUnlocked() else { return "The Builder is not switched on for this Mac" }
        guard runningId == nil else { return "Another build is already running. One build runs at a time" }
        guard let project = projects().first(where: { $0.id == id }) else { return "Unknown project" }

        runningId = id
        stopRequested = false
        warnings = 0
        errors = 0
        for index in Builder.steps.indices { step(id: id, index: index, state: "waiting") }
        queue.async { [weak self] in self?.runCore(project) }
        return nil
    }

    func cancel(id: String) {
        guard runningId == id else { return }
        stopRequested = true
        guard let process = process, process.isRunning else { return }
        write(id, "Stopping the build...")
        // The build runs under /bin/sh and the compilers are its children: they are asked to stop
        // first, so nothing keeps compiling after the page says it stopped.
        let killer = Process()
        killer.executableURL = URL(fileURLWithPath: "/usr/bin/pkill")
        killer.arguments = ["-TERM", "-P", String(process.processIdentifier)]
        try? killer.run()
        killer.waitUntilExit()
        process.terminate()
    }

    private func runCore(_ project: Project) {
        let started = Date()

        // 1. Read project
        step(id: project.id, index: 0, state: "running")
        openLog(logPath(project.id, project.version))
        write(project.id, "Reading \(project.folder)")
        let (fresh, error) = read(folder: project.folder)
        guard let project = fresh else {
            return finish(project, ok: false, cancelled: false, failedStep: 0, message: error,
                          version: "", logPath: logPath(project.id, project.version), started: started)
        }
        var version = project.version
        closeLog()
        openLog(logPath(project.id, version))
        write(project.id, "Read hubbuild.json  id=\(project.id)  version=\(version.isEmpty ? "from the built app" : version)")
        step(id: project.id, index: 0, state: "done")
        if stopRequested { return finish(project, ok: false, cancelled: true, failedStep: 0, message: "Cancelled", version: version, logPath: logPath(project.id, version), started: started) }

        // 2. Resolve
        let working = URL(fileURLWithPath: project.workingDirectory)
        let hasPackage = fm.fileExists(atPath: working.appendingPathComponent("Package.swift").path)
        let resolveCommand = hasPackage ? "swift package resolve" : nil
        if resolveCommand == nil { write(project.id, "No Package.swift here, resolve is part of the build command") }
        let (resolveStatus, resolveStopped) = runStep(project, index: 1, command: resolveCommand, cwd: working)
        if resolveStopped { return finish(project, ok: false, cancelled: true, failedStep: 1, message: "Cancelled", version: version, logPath: logPath(project.id, version), started: started) }
        if resolveStatus != 0 { return finish(project, ok: false, cancelled: false, failedStep: 1, message: "Resolve failed · exit code \(resolveStatus)", version: version, logPath: logPath(project.id, version), started: started) }
        step(id: project.id, index: 1, state: "done")

        // 3. Build
        let (buildStatus, buildStopped) = runStep(project, index: 2, command: project.build, cwd: working)
        if buildStopped { return finish(project, ok: false, cancelled: true, failedStep: 2, message: "Cancelled", version: version, logPath: logPath(project.id, version), started: started) }
        if buildStatus != 0 { return finish(project, ok: false, cancelled: false, failedStep: 2, message: "Build failed · exit code \(buildStatus)", version: version, logPath: logPath(project.id, version), started: started) }
        step(id: project.id, index: 2, state: "done")

        // 4. Package
        step(id: project.id, index: 3, state: "running")
        let outputURL = URL(fileURLWithPath: project.output)
        guard fm.fileExists(atPath: outputURL.path) else {
            return finish(project, ok: false, cancelled: false, failedStep: 3, message: "The build finished but there is nothing at \(project.output)", version: version, logPath: logPath(project.id, version), started: started)
        }
        guard let bundle = findApp(in: outputURL, name: project.app) else {
            return finish(project, ok: false, cancelled: false, failedStep: 3, message: "No .app bundle in \(project.output)", version: version, logPath: logPath(project.id, version), started: started)
        }
        if version.isEmpty {
            version = bundleVersion(bundle)
            write(project.id, "Version from the built app: \(version)")
        }
        guard BuilderRules.usableVersion(version) else {
            return finish(project, ok: false, cancelled: false, failedStep: 3, message: "The version \"\(version)\" cannot be used as a folder name. \(BuilderRules.versionRule). Set \"version\" in hubbuild.json", version: version, logPath: logPath(project.id, version), started: started)
        }
        if let installed = LocalApps.find(project.id)?.version, !installed.isEmpty {
            if BuilderRules.compare(version, installed) < 0 {
                write(project.id, "Note: \(installed) is installed and this build is older (\(version)), the older one becomes the current one")
            } else if installed == version {
                write(project.id, "Note: \(version) is already installed and will be replaced. It has to be closed for that")
            }
        }
        let folder = staging(project.id, version)
        let zip = folder.appendingPathComponent("\(project.id)-mac-\(version).zip")
        do {
            try fm.createDirectory(at: folder, withIntermediateDirectories: true)
            if fm.fileExists(atPath: zip.path) { try fm.removeItem(at: zip) }
            let pack = Process()
            pack.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
            pack.arguments = ["-c", "-k", "--sequesterRsrc", "--keepParent", bundle.path, zip.path]
            try pack.run()
            pack.waitUntilExit()
            guard pack.terminationStatus == 0 else {
                return finish(project, ok: false, cancelled: false, failedStep: 3, message: "Could not zip the app bundle", version: version, logPath: logPath(project.id, version), started: started)
            }
        } catch {
            return finish(project, ok: false, cancelled: false, failedStep: 3, message: "Could not zip the app bundle: \(error.localizedDescription)", version: version, logPath: logPath(project.id, version), started: started)
        }
        let size = (try? fm.attributesOfItem(atPath: zip.path)[.size] as? Int) ?? 0
        let sha = Builder.sha256(zip)
        write(project.id, "Packaged \(bundle.lastPathComponent) into \(zip.lastPathComponent)")
        write(project.id, "\(size) bytes  sha256 \(sha)")
        step(id: project.id, index: 3, state: "done")
        if stopRequested { return finish(project, ok: false, cancelled: true, failedStep: 3, message: "Cancelled", version: version, logPath: logPath(project.id, version), started: started) }

        // 5. Register: the app installs the way a downloaded update does, then appears in the
        // Hub's list. Nothing is listed before the install is on the disk.
        step(id: project.id, index: 4, state: "running")
        let appName = bundle.deletingPathExtension().lastPathComponent
        write(project.id, "Installing into \(installer.destinationFolder().path)...")
        do {
            let installed = try installer.install(archive: zip, appName: appName, newVersion: version) { [weak self] percent, stage, code in
                // The sentence is for a shell that has no words of its own for the step; the code is
                // what the page translates, so an Arabic page never prints an English stage.
                self?.onEvent?("builder:install", ["id": project.id, "percent": Int((percent * 100).rounded()),
                                                   "stage": stage, "stageCode": code])
            }
            write(project.id, "Installed in \(installed.appName)")
        } catch {
            return finish(project, ok: false, cancelled: false, failedStep: 4, message: "Install failed: \(error.localizedDescription)", version: version, logPath: logPath(project.id, version), started: started)
        }

        copyIcon(id: project.id, bundle: bundle, declared: project.icon)
        let elapsed = Date().timeIntervalSince(started)
        let duration = Builder.duration(elapsed)
        LocalApps.upsert(LocalApps.Built(
            id: project.id,
            name: project.name,
            description: project.description,
            version: version,
            folder: project.folder,
            builtAt: ISO8601DateFormatter().string(from: Date()),
            duration: duration,
            icon: iconName(project.id)
        ))
        write(project.id, "\(project.name) \(version) added to the Hub's app list")
        step(id: project.id, index: 4, state: "done")

        if project.launchAfterInstall {
            let app = installer.destinationFolder().appendingPathComponent(appName + ".app")
            NSWorkspace.shared.openApplication(at: app, configuration: NSWorkspace.OpenConfiguration()) { _, error in
                if let error = error { Log.warn("Builder: the app installed but did not start (\(error.localizedDescription))") }
            }
            write(project.id, "Launched \(appName).app")
        }

        try? fm.removeItem(at: failureFile)
        finish(project, ok: true, cancelled: false, failedStep: 4, message: "Built", version: version, logPath: logPath(project.id, version), started: started)
    }

    /// Runs one step, or says it was skipped when the project has nothing for it to do.
    private func runStep(_ project: Project, index: Int, command: String?, cwd: URL) -> (Int32, Bool) {
        guard let command = command else {
            write(project.id, "\(Builder.steps[index]) has nothing to do here")
            step(id: project.id, index: index, state: "skipped")
            return (0, false)
        }
        step(id: project.id, index: index, state: "running")
        write(project.id, "Running: \(command)")
        let semaphore = DispatchSemaphore(value: 0)
        var status: Int32 = -1
        var stopped = false
        run(command, cwd: cwd, onLine: { [weak self] line in self?.write(project.id, line) }, done: { code, cancelled in
            status = code
            stopped = cancelled
            semaphore.signal()
        })
        semaphore.wait()
        return (status, stopped)
    }

    private func run(_ command: String, cwd: URL, onLine: @escaping (String) -> Void, done: @escaping (Int32, Bool) -> Void) {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/sh")
        // A login shell, so a compiler the person installed on their own PATH is found the way it
        // is found in their terminal.
        process.arguments = ["-lc", command]
        process.currentDirectoryURL = cwd
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = pipe
        process.standardInput = FileHandle.nullDevice
        let buffer = LineBuffer()
        pipe.fileHandleForReading.readabilityHandler = { handle in
            let data = handle.availableData
            if data.isEmpty {
                handle.readabilityHandler = nil
                return
            }
            for line in buffer.append(data) { onLine(line) }
        }
        process.terminationHandler = { [weak self] finished in
            pipe.fileHandleForReading.readabilityHandler = nil
            for line in buffer.flush() { onLine(line) }
            done(finished.terminationStatus, self?.stopRequested ?? false)
        }
        do {
            try process.run()
            self.process = process
        } catch {
            onLine("Could not run the build: \(error.localizedDescription)")
            done(-1, false)
        }
    }

    private func finish(_ project: Project, ok: Bool, cancelled: Bool, failedStep: Int, message: String,
                        version: String, logPath: URL, started: Date) {
        let elapsed = Date().timeIntervalSince(started)
        let duration = Builder.duration(elapsed)
        if ok {
            write(project.id, "Done in \(duration)")
        } else if cancelled {
            write(project.id, "Cancelled")
        } else {
            write(project.id, message)
            saveFailure(Failure(
                projectId: project.id,
                projectName: project.name,
                step: (failedStep >= 0 && failedStep < Builder.steps.count) ? Builder.steps[failedStep] : "",
                message: message,
                logPath: logPath.path,
                at: ISO8601DateFormatter().string(from: Date()),
                duration: duration
            ))
            step(id: project.id, index: failedStep, state: "failed")
        }
        closeLog()
        runningId = nil
        process = nil
        onEvent?("builder:done", [
            "id": project.id,
            "ok": ok,
            "cancelled": cancelled,
            "version": version,
            "message": message,
            "failedStep": (failedStep >= 0 && failedStep < Builder.steps.count) ? Builder.steps[failedStep] : "",
            "duration": duration,
            "logPath": logPath.path
        ])
        if ok {
            Log.info("Builder: \(project.id) \(version) built in \(duration)")
        } else {
            Log.warn("Builder: \(project.id) failed at \(message)")
        }
    }

    // MARK: talking to the page

    private func step(id: String, index: Int, state: String) {
        onEvent?("builder:step", [
            "id": id,
            "step": index,
            "name": (index >= 0 && index < Builder.steps.count) ? Builder.steps[index] : "",
            "state": state
        ])
    }

    /// Every line goes to the page and to the log file as it happens, so a crash loses nothing.
    private func write(_ id: String, _ text: String) {
        let time = Builder.clock.string(from: Date())
        onEvent?("builder:line", ["id": id, "time": time, "text": text])
        let lowered = text.lowercased()
        if lowered.contains(" warning ") || lowered.hasPrefix("warning ") { warnings += 1 }
        if lowered.contains(" error ") || lowered.hasPrefix("error ") { errors += 1 }
        onEvent?("builder:counts", ["id": id, "warnings": warnings, "errors": errors])
        logLock.lock()
        defer { logLock.unlock() }
        guard let handle = logHandle else { return }
        if let data = "\(time)  \(text)\n".data(using: .utf8) {
            try? handle.write(contentsOf: data)
        }
    }

    private func openLog(_ url: URL) {
        logLock.lock()
        defer { logLock.unlock() }
        logHandle = nil
        do {
            try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            if !fm.fileExists(atPath: url.path) { fm.createFile(atPath: url.path, contents: nil) }
            logHandle = try FileHandle(forWritingTo: url)
            try logHandle?.seekToEnd()
        } catch {
            Log.warn("Builder: the log could not be opened (\(error.localizedDescription))")
        }
    }

    private func closeLog() {
        logLock.lock()
        defer { logLock.unlock() }
        try? logHandle?.close()
        logHandle = nil
    }

    // MARK: the pieces the steps need

    private func findApp(in folder: URL, name: String) -> URL? {
        let direct = folder.appendingPathComponent(name.isEmpty ? "" : name + ".app")
        if !name.isEmpty && fm.fileExists(atPath: direct.path) { return direct }
        guard let items = try? fm.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.isDirectoryKey]) else {
            return nil
        }
        let apps = items.filter { $0.pathExtension == "app" }
        if let named = apps.first(where: { $0.deletingPathExtension().lastPathComponent == name }), !name.isEmpty {
            return named
        }
        return apps.sorted { $0.lastPathComponent < $1.lastPathComponent }.first
    }

    private func bundleVersion(_ bundle: URL) -> String {
        let plist = bundle.appendingPathComponent("Contents/Info.plist")
        guard let data = try? Data(contentsOf: plist),
              let parsed = try? PropertyListSerialization.propertyList(from: data, options: [], format: nil),
              let info = parsed as? [String: Any] else { return "0.0.0" }
        let version = (info["CFBundleShortVersionString"] as? String) ?? (info["CFBundleVersion"] as? String) ?? ""
        return version.isEmpty ? "0.0.0" : version.trimmingCharacters(in: .whitespaces)
    }

    /// The app's own icon for the Hub's list: the one the project names, or the bundle's own
    /// icns turned into a png. No icon at all is a real answer, and the page draws its fallback.
    private func copyIcon(id: String, bundle: URL, declared: String) {
        try? fm.createDirectory(at: iconsFolder, withIntermediateDirectories: true)
        let target = iconsFolder.appendingPathComponent("\(id).png")
        if !declared.isEmpty, fm.fileExists(atPath: declared) {
            if declared.lowercased().hasSuffix(".png") {
                try? fm.removeItem(at: target)
                try? fm.copyItem(at: URL(fileURLWithPath: declared), to: target)
            } else {
                _ = Builder.convert(declared, to: target)
            }
            return
        }
        let resources = bundle.appendingPathComponent("Contents/Resources")
        guard let items = try? fm.contentsOfDirectory(at: resources, includingPropertiesForKeys: nil),
              let icns = items.first(where: { $0.pathExtension.lowercased() == "icns" }) else { return }
        _ = Builder.convert(icns.path, to: target)
    }

    private func iconName(_ id: String) -> String {
        fm.fileExists(atPath: iconsFolder.appendingPathComponent("\(id).png").path) ? "local/\(id).png" : ""
    }

    private static func convert(_ source: String, to target: URL) -> Bool {
        guard FileManager.default.isExecutableFile(atPath: "/usr/bin/sips") else { return false }
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/sips")
        process.arguments = ["-s", "format", "png", "-Z", "256", source, "--out", target.path]
        do {
            try process.run()
            process.waitUntilExit()
            return process.terminationStatus == 0
        } catch {
            return false
        }
    }

    private static func sha256(_ url: URL) -> String {
        guard let handle = try? FileHandle(forReadingFrom: url) else { return "" }
        defer { try? handle.close() }
        var hasher = SHA256()
        while let chunk = try? handle.read(upToCount: 1 << 20), !chunk.isEmpty {
            hasher.update(data: chunk)
        }
        return hasher.finalize().map { String(format: "%02x", $0) }.joined()
    }

    private static func duration(_ seconds: TimeInterval) -> String {
        if seconds < 60 { return "\(max(1, Int(seconds.rounded()))) s" }
        let minutes = Int(seconds) / 60
        let rest = Int(seconds) % 60
        return "\(minutes) min \(String(format: "%02d", rest)) s"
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

    /// Collects what a pipe hands over into whole lines, whichever thread the chunks arrive on.
    private final class LineBuffer {
        private var data = Data()
        private let lock = NSLock()

        func append(_ chunk: Data) -> [String] {
            lock.lock()
            defer { lock.unlock() }
            data.append(chunk)
            var lines: [String] = []
            while let index = data.firstIndex(of: 0x0A) {
                let slice = data.subdata(in: data.startIndex..<index)
                data.removeSubrange(data.startIndex...index)
                if let text = String(data: slice, encoding: .utf8) { lines.append(text) }
            }
            return lines
        }

        func flush() -> [String] {
            lock.lock()
            defer { lock.unlock() }
            guard !data.isEmpty, let text = String(data: data, encoding: .utf8) else {
                data.removeAll()
                return []
            }
            data.removeAll()
            return [text]
        }
    }
}

/// The rules a project has to pass before anything is built, kept apart so they can be read on
/// their own. The same shapes the Windows Builder enforces, so one manifest reads on both.
enum BuilderRules {
    static let versionRule = "The version can only use letters, digits and . + _ - (up to 32 characters)"

    static func usableId(_ id: String) -> Bool {
        id.range(of: "^[a-z0-9][a-z0-9-]{0,40}$", options: .regularExpression) != nil
    }

    static func usableVersion(_ version: String) -> Bool {
        version.range(of: "^[0-9A-Za-z][0-9A-Za-z.+_-]{0,31}$", options: .regularExpression) != nil
    }

    /// Newest first, the way the Windows Builder orders build folders before it prunes them.
    static func compare(_ left: String, _ right: String) -> Int {
        let a = left.split(whereSeparator: { $0 == "." || $0 == "-" }).map { Int($0) ?? 0 }
        let b = right.split(whereSeparator: { $0 == "." || $0 == "-" }).map { Int($0) ?? 0 }
        for index in 0..<max(a.count, b.count) {
            let x = index < a.count ? a[index] : 0
            let y = index < b.count ? b[index] : 0
            if x != y { return x < y ? -1 : 1 }
        }
        return 0
    }
}
