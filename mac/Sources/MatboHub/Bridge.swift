import Cocoa
import WebKit

/// The bridge, contract `hub.bridge.v1`: the shared UI posts `{id, method, args}` to the
/// `hub` handler, and this answers on `window.hubReceive` with `{id, result}` or `{id, error}`,
/// and pushes `{event, data}` the same way. The Windows shell speaks these same three shapes,
/// so one page and one progress strip work on both platforms.
final class Bridge: NSObject, WKScriptMessageHandler {
    weak var web: WKWebView?
    private let engine: Engine

    init(engine: Engine) {
        self.engine = engine
        super.init()
    }

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        guard message.name == "hub" else { return }
        // A body is a dictionary here, but a WebKit configuration that hands the raw string
        // through would otherwise drop the request on the floor and leave the page waiting.
        var body: [String: Any]
        if let dictionary = message.body as? [String: Any] {
            body = dictionary
        } else if let text = message.body as? String,
                  let data = text.data(using: .utf8),
                  let parsed = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] {
            body = parsed
        } else {
            Log.error("bridge: a message arrived that is not a request")
            return
        }
        // The id keeps the type the page sent it with, number or string. The page holds its
        // promise under that exact value, so anything that turns it into a string never answers.
        let id: Any = body["id"] ?? NSNull()
        let method = (body["method"] as? String) ?? (body["cmd"] as? String)
        guard let method = method else {
            if !(id is NSNull) {
                Log.warn("bridge: a request arrived with no method, answering it rather than leaving the page waiting")
                push(["id": id, "error": "no method"])
            }
            return
        }
        let args = body["args"] as? [String: Any] ?? [:]

        // The page says "installing ..." from this, before the first byte moves.
        if method == "app:install" {
            let appId = args["id"] as? String ?? ""
            let row = engine.rowsV1().first { ($0["id"] as? String) == appId }
            push("update:started", ["id": appId, "version": row?["version"] as? String ?? ""])
        }

        engine.handle(cmd: method, args: args) { [weak self] data, error in
            guard let self = self else { return }
            if let error = error {
                self.push(["id": id, "error": error])
            } else {
                self.push(["id": id, "result": data ?? NSNull()])
            }
            // The motion switch is the shell's to apply: the page keeps its own state, and one
            // class on the root is what turns the shared animations off.
            if method == "settings:get", let d = data as? [String: Any], let on = d["animation"] as? Bool {
                self.setMotion(on)
            }
            if method == "settings:set", let on = args["animation"] as? Bool {
                self.setMotion(on)
            }
        }
    }

    /// Engine events, said in the shared UI's words.
    func emit(_ event: String, _ data: Any) {
        switch event {
        case "download.progress":
            let d = data as? [String: Any] ?? [:]
            let bytes = number(d["bytes"])
            let total = number(d["total"])
            let rate = number(d["rate"])
            // The bytes as well as the words: the page writes "12.4 MB" in its own language, and
            // a ready-made string is English units inside an Arabic line.
            push("transfer:progress", [
                "id": d["id"] as? String ?? "",
                "title": d["title"] as? String ?? "",
                "percent": Int((number(d["pct"])).rounded()),
                "moved": bytesText(bytes),
                "total": bytesText(total),
                "rate": bytesText(rate),
                "movedBytes": Int(bytes.rounded()),
                "totalBytes": Int(total.rounded()),
                "rateBytes": Int(rate.rounded()),
                "stage": d["stage"] as? String ?? "transfer",
                "running": true
            ])
        case "install.progress":
            // The same strip, in its install phase. The percent is the install's own, and the
            // byte fields are written the way the Windows shell writes them when there are no
            // bytes to count, so the line reads the same on both platforms.
            let d = data as? [String: Any] ?? [:]
            push("transfer:progress", [
                "id": d["id"] as? String ?? "",
                "percent": Int((number(d["pct"])).rounded()),
                "moved": bytesText(0),
                "total": bytesText(0),
                "rate": bytesText(0),
                "movedBytes": 0,
                "totalBytes": 0,
                "rateBytes": 0,
                "stage": d["stage"] as? String ?? "",
                "running": true
            ])
        case "install.done":
            let d = data as? [String: Any] ?? [:]
            push("update:result", ["ok": true, "id": d["id"] as? String ?? ""])
            push("catalog:rows", ["rows": engine.rowsV1()])
        case "install.failed":
            let d = data as? [String: Any] ?? [:]
            push("update:result", ["ok": false, "id": d["id"] as? String ?? "",
                                   "message": d["message"] as? String ?? "",
                                   "code": d["code"] as? String ?? "install_failed"])
        case "download.failed":
            let d = data as? [String: Any] ?? [:]
            push("update:result", ["ok": false, "id": d["id"] as? String ?? "",
                                   "message": d["message"] as? String ?? "",
                                   "cancelled": d["cancelled"] as? Bool ?? false,
                                   "code": d["code"] as? String ?? "download_failed"])
        case "state.changed":
            push("catalog:rows", ["rows": engine.rowsV1()])
        default:
            push(event, data)
        }
    }

    /// The page's own class, the same one it sets for a preview with motion=off.
    private func setMotion(_ on: Bool) {
        guard let web = web else { return }
        DispatchQueue.main.async {
            web.evaluateJavaScript("document.documentElement.classList.toggle('no-motion', \(!on));",
                                   completionHandler: nil)
        }
    }

    private func number(_ value: Any?) -> Double {
        if let d = value as? Double { return d }
        if let i = value as? Int { return Double(i) }
        if let i = value as? Int64 { return Double(i) }
        if let n = value as? NSNumber { return n.doubleValue }
        return 0
    }

    private func bytesText(_ bytes: Double) -> String {
        guard bytes > 0 else { return "0 MB" }
        if bytes >= 1_073_741_824 { return String(format: "%.1f GB", bytes / 1_073_741_824) }
        return String(format: "%.1f MB", bytes / 1_048_576)
    }

    private func push(_ event: String, _ data: Any) {
        push(["event": event, "data": data])
    }

    /// One message to the page, encoded as JSON so nothing is retyped by hand.
    private func push(_ message: [String: Any]) {
        guard let web = web else { return }
        guard JSONSerialization.isValidJSONObject(message),
              let data = try? JSONSerialization.data(withJSONObject: message),
              let json = String(data: data, encoding: .utf8) else {
            // Never silent: an answer that cannot be encoded is the same empty window as an
            // answer that was never sent.
            Log.error("bridge: an answer could not be encoded \(message.keys.sorted())")
            return
        }
        // The page's receiver takes a string, or a MessageEvent-shaped object, and it reads
        // `raw.data` off anything that is not a string. An object literal would therefore hand
        // it an event envelope's payload instead of the envelope, and the event would be dropped
        // without a word. So the JSON goes in as a string and the page parses it itself.
        guard let quoted = try? JSONSerialization.data(withJSONObject: [json]),
              let array = String(data: quoted, encoding: .utf8) else {
            Log.error("bridge: a message could not be quoted for the page")
            return
        }
        let literal = String(array.dropFirst().dropLast())
        DispatchQueue.main.async {
            web.evaluateJavaScript("window.hubReceive && window.hubReceive(\(literal));") { _, error in
                if let error = error {
                    NSLog("MatboHub bridge: \(error.localizedDescription)")
                    Log.error("bridge: the page could not take an answer", error)
                }
            }
        }
    }
}
