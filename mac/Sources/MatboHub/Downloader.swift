import Foundation

/// Downloads a release asset and reports a real rate and percentage while it runs.
/// One downloader per download; the engine keeps a table of them so cancel works.
final class Downloader: NSObject, URLSessionDownloadDelegate {
    struct Progress {
        let received: Int64
        let total: Int64
        let rate: Double          // bytes per second
        var percent: Double { total > 0 ? min(100, Double(received) / Double(total) * 100) : 0 }
    }

    private var session: URLSession!
    private var task: URLSessionDownloadTask?
    private var destination: URL?
    private var onProgress: ((Progress) -> Void)?
    private var onFinish: ((URL?, Error?) -> Void)?
    private var lastBytes: Int64 = 0
    private var lastStamp = Date()
    private var smoothedRate: Double = 0
    private(set) var isRunning = false

    override init() {
        super.init()
        let config = URLSessionConfiguration.default
        config.timeoutIntervalForRequest = 30
        config.waitsForConnectivity = true
        session = URLSession(configuration: config, delegate: self, delegateQueue: nil)
    }

    func start(url: URL,
               destination: URL,
               progress: @escaping (Progress) -> Void,
               finish: @escaping (URL?, Error?) -> Void) {
        self.destination = destination
        self.onProgress = progress
        self.onFinish = finish
        lastBytes = 0
        lastStamp = Date()
        smoothedRate = 0
        var request = URLRequest(url: url)
        request.setValue("MatboHub-mac", forHTTPHeaderField: "User-Agent")
        let t = session.downloadTask(with: request)
        task = t
        isRunning = true
        t.resume()
    }

    func cancel() {
        task?.cancel()
        isRunning = false
    }

    // MARK: URLSessionDownloadDelegate

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask,
                    didWriteData bytesWritten: Int64, totalBytesWritten: Int64,
                    totalBytesExpectedToWrite: Int64) {
        let now = Date()
        let dt = now.timeIntervalSince(lastStamp)
        if dt >= 0.35 {
            let instant = Double(totalBytesWritten - lastBytes) / dt
            smoothedRate = smoothedRate == 0 ? instant : smoothedRate * 0.6 + instant * 0.4
            lastBytes = totalBytesWritten
            lastStamp = now
        }
        var total = totalBytesExpectedToWrite
        if total <= 0, let response = downloadTask.response as? HTTPURLResponse,
           let length = response.value(forHTTPHeaderField: "Content-Length"), let n = Int64(length) {
            total = n
        }
        let p = Progress(received: totalBytesWritten, total: total, rate: smoothedRate)
        DispatchQueue.main.async { self.onProgress?(p) }
    }

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask,
                    didFinishDownloadingTo location: URL) {
        guard let destination = destination else { return }
        do {
            try? FileManager.default.removeItem(at: destination)
            try FileManager.default.createDirectory(at: destination.deletingLastPathComponent(),
                                                    withIntermediateDirectories: true)
            try FileManager.default.moveItem(at: location, to: destination)
        } catch {
            DispatchQueue.main.async { self.onFinish?(nil, error) }
            isRunning = false
            return
        }
        DispatchQueue.main.async { self.onFinish?(destination, nil) }
        isRunning = false
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        guard let error = error else { return }   // success already reported
        DispatchQueue.main.async { self.onFinish?(nil, error) }
        isRunning = false
    }
}
