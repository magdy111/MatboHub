import Cocoa
import WebKit

/// Owns the web view and serves the shared UI from the app bundle over a custom scheme.
/// The Windows shell maps the same folder through WebView2's virtual host, so both shells
/// load byte-identical files.
final class WebHost: NSObject {
    let web: WKWebView
    private let bridge: Bridge
    private let scheme = "app"
    private let handler: AppSchemeHandler

    init(bridge: Bridge, engine: Engine) {
        self.bridge = bridge
        let uiRoot = Bundle.main.resourceURL?.appendingPathComponent("ui")
            ?? URL(fileURLWithPath: "ui")
        handler = AppSchemeHandler(root: uiRoot)

        let config = WKWebViewConfiguration()
        config.setURLSchemeHandler(handler, forURLScheme: scheme)
        config.userContentController.add(bridge, name: "hub")
        // The shared UI asks the document which platform it is on before any script of its own
        // runs, and the Mac shell answers here rather than in the page.
        let platform = WKUserScript(source: "document.documentElement.classList.add('platform-mac');",
                                    injectionTime: .atDocumentStart, forMainFrameOnly: true)
        config.userContentController.addUserScript(platform)
        config.preferences.setValue(true, forKey: "developerExtrasEnabled")
        config.mediaTypesRequiringUserActionForPlayback = []

        web = WKWebView(frame: .zero, configuration: config)
        web.setValue(false, forKey: "drawsBackground")
        // Layer-backed so the page is composited by the GPU, the same path the Windows shell
        // uses, rather than redrawn by the CPU.
        web.wantsLayer = true
        web.allowsBackForwardNavigationGestures = false
        web.allowsMagnification = false
        if #available(macOS 12.0, *) { web.underPageBackgroundColor = .clear }
        web.translatesAutoresizingMaskIntoConstraints = false
        super.init()
    }

    lazy var view: NSView = {
        let container = NSView()
        container.addSubview(web)
        NSLayoutConstraint.activate([
            web.leadingAnchor.constraint(equalTo: container.leadingAnchor),
            web.trailingAnchor.constraint(equalTo: container.trailingAnchor),
            web.topAnchor.constraint(equalTo: container.topAnchor),
            web.bottomAnchor.constraint(equalTo: container.bottomAnchor)
        ])
        return container
    }()

    func load() {
        guard let url = URL(string: "\(scheme)://hub/index.html") else { return }
        web.load(URLRequest(url: url))
    }

    func navigate(_ page: String) {
        let js = "window.Hub && Hub.nav && Hub.nav('\(page)');"
        web.evaluateJavaScript(js, completionHandler: nil)
    }
}

/// Serves the bundled UI. A custom scheme rather than file:// so relative paths, fetch and
/// modules behave exactly as they do under the Windows shell's virtual host.
final class AppSchemeHandler: NSObject, WKURLSchemeHandler {
    private let root: URL

    init(root: URL) {
        self.root = root.standardizedFileURL
    }

    func webView(_ webView: WKWebView, start urlSchemeTask: WKURLSchemeTask) {
        guard let url = urlSchemeTask.request.url else { return }
        var path = url.path
        if path.isEmpty || path == "/" { path = "/index.html" }
        let file = root.appendingPathComponent(String(path.dropFirst())).standardizedFileURL

        // Never serve anything outside the bundled UI folder.
        guard file.path.hasPrefix(root.path) else {
            urlSchemeTask.didFailWithError(NSError(domain: "MatboHub", code: 403))
            return
        }
        guard let data = try? Data(contentsOf: file) else {
            urlSchemeTask.didFailWithError(NSError(domain: "MatboHub", code: 404))
            return
        }
        let response = URLResponse(url: url,
                                   mimeType: AppSchemeHandler.mime(for: file.pathExtension),
                                   expectedContentLength: data.count,
                                   textEncodingName: "utf-8")
        urlSchemeTask.didReceive(response)
        urlSchemeTask.didReceive(data)
        urlSchemeTask.didFinish()
    }

    func webView(_ webView: WKWebView, stop urlSchemeTask: WKURLSchemeTask) {}

    static func mime(for ext: String) -> String {
        switch ext.lowercased() {
        case "html": return "text/html"
        case "css": return "text/css"
        case "js": return "text/javascript"
        case "json": return "application/json"
        case "png": return "image/png"
        case "jpg", "jpeg": return "image/jpeg"
        case "svg": return "image/svg+xml"
        case "woff2": return "font/woff2"
        case "ttf": return "font/ttf"
        case "icns": return "image/icns"
        default: return "application/octet-stream"
        }
    }
}
