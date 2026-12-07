import Cocoa
import WebKit

/// The bridge: the UI asks, the engine answers, and the UI is told when something changes.
/// Contract hub.bridge.v1. Requests arrive as {id, cmd, args}; answers go back through
/// window.__hub.resolve(id, ok, data); pushes go through window.__hub.emit(event, data).
final class Bridge: NSObject, WKScriptMessageHandler {
    weak var web: WKWebView?
    private let engine: Engine

    init(engine: Engine) {
        self.engine = engine
        super.init()
    }

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        guard message.name == "hub",
              let body = message.body as? [String: Any],
              let id = body["id"] as? String,
              let cmd = body["cmd"] as? String else { return }
        let args = body["args"] as? [String: Any] ?? [:]
        engine.handle(cmd: cmd, args: args) { [weak self] data, error in
            if let error = error {
                self?.reply(id: id, ok: false, data: ["message": error])
            } else {
                self?.reply(id: id, ok: true, data: data ?? NSNull())
            }
        }
    }

    func reply(id: String, ok: Bool, data: Any) {
        emitCall("window.__hub && window.__hub.resolve(\(json(id)), \(ok ? "true" : "false"), \(json(data)))")
    }

    func emit(_ event: String, _ data: Any) {
        emitCall("window.__hub && window.__hub.emit(\(json(event)), \(json(data)))")
    }

    private func emitCall(_ js: String) {
        guard let web = web else { return }
        DispatchQueue.main.async {
            web.evaluateJavaScript(js) { _, error in
                if let error = error { NSLog("MatboHub bridge: \(error.localizedDescription)") }
            }
        }
    }

    /// JSON-encodes a value so it can be dropped straight into JavaScript.
    private func json(_ value: Any) -> String {
        if value is NSNull { return "null" }
        if JSONSerialization.isValidJSONObject(value),
           let data = try? JSONSerialization.data(withJSONObject: value),
           let text = String(data: data, encoding: .utf8) {
            return text
        }
        if let s = value as? String {
            if let data = try? JSONSerialization.data(withJSONObject: [s]),
               var text = String(data: data, encoding: .utf8) {
                text.removeFirst(); text.removeLast()
                return text
            }
        }
        if let n = value as? NSNumber { return n.stringValue }
        if let b = value as? Bool { return b ? "true" : "false" }
        return "null"
    }
}
