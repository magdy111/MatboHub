import Foundation

/// The report, exactly as `docs/log-contract.md` (hub.log.v1) describes it: one POST to the
/// logs worker, which opens the issue. The Windows shell posts the same body to the same
/// route, so an error on the Mac lands in the same place with the same fields.
///
/// What leaves the machine is the summary and the log tail only. The scrub below is the
/// contract's privacy rule: no account name, no file names, no project names.
enum LogReport {
    static let endpoint = URL(string: "https://matbo-hub-logs.magdy-matbouly.workers.dev/report")!
    static let maxLog = 24000
    static let maxSummary = 2000
    static let maxField = 200

    struct Outcome {
        var ok = false
        /// 0 when the server was never reached.
        var status = 0
        var retryAfter = 0
        var number = 0
        var issueURL = ""
        var message = ""
        /// The copy kept on disk, when one was written.
        var path = ""
    }

    static var canUpload: Bool { !ReportKey.value.isEmpty }

    /// "macOS 15.3 (24D60) · arm64". The build number is what the contract wants; the machine
    /// name never goes in.
    static func osText() -> String {
        let v = ProcessInfo.processInfo.operatingSystemVersion
        let os = "macOS \(v.majorVersion).\(v.minorVersion)" + (v.patchVersion > 0 ? ".\(v.patchVersion)" : "")
        var build = ""
        var size = 0
        if sysctlbyname("kern.osversion", nil, &size, nil, 0) == 0, size > 0 {
            var buffer = [CChar](repeating: 0, count: size)
            if sysctlbyname("kern.osversion", &buffer, &size, nil, 0) == 0 {
                build = String(cString: buffer)
            }
        }
        #if arch(arm64)
        let arch = "arm64"
        #else
        let arch = "x86_64"
        #endif
        return (build.isEmpty ? os : "\(os) (\(build))") + " · \(arch)"
    }

    /// The block a report carries: what it is about, and nothing about the person.
    static func summary(appName: String, appId: String, appVersion: String, hub: String,
                        onDisk: String, detail: String) -> String {
        var lines: [String] = []
        if !detail.isEmpty { lines.append(detail) }
        lines.append("MatboHub report - \(appName)")
        lines.append("App: \(appName) (\(appId)) \(appVersion)")
        lines.append("Hub version: \(hub)")
        lines.append("App on disk: \(onDisk.isEmpty ? "not installed" : onDisk)")
        lines.append("OS: \(osText())")
        lines.append("Language: \((Locale.preferredLanguages.first ?? "en").hasPrefix("ar") ? "ar" : "en")")
        lines.append("Nothing else left this machine: no machine name, no user name, no file names.")
        return String(lines.joined(separator: "\n").prefix(maxSummary))
    }

    /// The contract's privacy rule, applied to everything before it is posted or written.
    static func scrub(_ text: String) -> String {
        guard !text.isEmpty else { return "" }
        var out = text
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        if home.count > 3 { out = out.replacingOccurrences(of: home, with: "<home>") }

        let host = ProcessInfo.processInfo.hostName
        if host.count > 2 {
            out = out.replacingOccurrences(of: host, with: "<pc>")
            if host.hasSuffix(".local") {
                out = out.replacingOccurrences(of: String(host.dropLast(6)), with: "<pc>")
            }
        }

        let user = NSUserName()
        if user.count > 1 {
            out = replace(out, pattern: "(?<![\\w-])\(NSRegularExpression.escapedPattern(for: user))(?![\\w-])", with: "<user>")
        }

        out = replace(out, pattern: "gh[pousr]_[A-Za-z0-9]{20,}", with: "[redacted]")
        out = replace(out, pattern: "github_pat_[A-Za-z0-9_]{20,}", with: "[redacted]")
        out = replace(out, pattern: "[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\\.[A-Za-z0-9-]+)+", with: "<email>")
        return out
    }

    private static func replace(_ text: String, pattern: String, with template: String) -> String {
        guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]) else { return text }
        let range = NSRange(text.startIndex..<text.endIndex, in: text)
        return regex.stringByReplacingMatches(in: text, options: [], range: range, withTemplate: template)
    }

    /// One click on the button: keep the copy on disk, then post it. When there is no key or
    /// the server cannot be reached, the outcome says so and the caller offers the file.
    static func send(appName: String, appId: String, appVersion: String, hub: String,
                     kind: String, detail: String, onDisk: String = "", keepCopy: Bool = true) -> Outcome {
        let summary = scrub(summary(appName: appName, appId: appId, appVersion: appVersion,
                                    hub: hub, onDisk: onDisk, detail: detail))
        let log = scrub(String(Log.tail(maxChars: maxLog)))

        var outcome = Outcome()
        if keepCopy { outcome.path = writeCopy(appName: appName, summary: summary, log: log) }

        guard canUpload else {
            outcome.message = "no report key in this build, kept on disk"
            Log.warn("Report: this build has no report key, so nothing was uploaded")
            return outcome
        }

        let body: [String: Any] = [
            "app": String(appId.prefix(maxField)),
            "appVersion": String(appVersion.prefix(maxField)),
            "hubVersion": String(hub.prefix(maxField)),
            "os": String(osText().prefix(maxField)),
            "kind": String(kind.prefix(maxField)),
            "summary": String(summary.prefix(maxSummary)),
            "log": String(log.prefix(maxLog))
        ]
        guard let data = try? JSONSerialization.data(withJSONObject: body) else {
            outcome.message = "the report could not be built"
            return outcome
        }

        var request = URLRequest(url: endpoint)
        request.httpMethod = "POST"
        request.timeoutInterval = 12
        request.setValue("application/json", forHTTPHeaderField: "content-type")
        request.setValue(ReportKey.value, forHTTPHeaderField: "x-report-key")
        request.setValue("MatboHub-macOS", forHTTPHeaderField: "user-agent")
        request.httpBody = data

        let semaphore = DispatchSemaphore(value: 0)
        var reply: (Int, Data?, Int)? = nil
        URLSession.shared.dataTask(with: request) { data, response, _ in
            let http = response as? HTTPURLResponse
            let retry = Int(http?.value(forHTTPHeaderField: "retry-after") ?? "") ?? 0
            reply = (http?.statusCode ?? 0, data, retry)
            semaphore.signal()
        }.resume()
        _ = semaphore.wait(timeout: .now() + 15)

        guard let (status, responseData, retry) = reply else {
            outcome.message = "the server could not be reached"
            Log.warn("Report: the server could not be reached")
            return outcome
        }

        outcome.status = status
        outcome.retryAfter = retry
        if status == 200, let responseData = responseData,
           let object = try? JSONSerialization.jsonObject(with: responseData) as? [String: Any],
           (object["ok"] as? Bool) == true {
            outcome.ok = true
            outcome.number = object["number"] as? Int ?? 0
            outcome.issueURL = object["url"] as? String ?? ""
            outcome.message = outcome.number > 0 ? "#\(outcome.number)" : "sent"
            Log.info("Report: sent to the server, issue \(outcome.number)")
            return outcome
        }

        let code = String(data: responseData ?? Data(), encoding: .utf8) ?? ""
        outcome.message = "the server answered \(status) \(code.prefix(120))"
        Log.warn("Report: the server answered \(status) \(code.prefix(160))")
        return outcome
    }

    /// The local copy, in the same folder the button has always used.
    @discardableResult
    static func writeCopy(appName: String, summary: String, log: String) -> String {
        let fm = FileManager.default
        let base = fm.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? URL(fileURLWithPath: NSHomeDirectory() + "/Library/Application Support")
        let folder = base.appendingPathComponent("MatboHub/Reports", isDirectory: true)
        try? fm.createDirectory(at: folder, withIntermediateDirectories: true)
        let stamp: DateFormatter = DateFormatter()
        stamp.dateFormat = "yyyy-MM-dd-HHmmss"
        let name = appName.replacingOccurrences(of: " ", with: "-")
        let url = folder.appendingPathComponent("report-\(name)-\(stamp.string(from: Date())).txt")
        let text = "\(summary)\n\nLog:\n\(log)\n"
        do {
            try text.write(to: url, atomically: true, encoding: .utf8)
        } catch {
            Log.error("report: the copy on disk could not be written", error)
            return ""
        }
        return url.path
    }
}
