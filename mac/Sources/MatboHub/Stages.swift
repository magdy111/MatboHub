import Foundation

/// The step the Hub is on, said out loud while it runs, and the one thread that asks whether a
/// step has been running too long. A window that stops answering leaves no trace of what it was
/// doing; with this the log names the step instead of leaving a guess. A step marked as a wait -
/// a download, a check over the network, an install - is skipped: those are supposed to take
/// longer than a couple of seconds.
final class Stages {
    static let shared = Stages()

    struct Current {
        let name: String
        let seconds: Double
        let wait: Bool
        let sequence: Int
    }

    private let lock = NSLock()
    private var name = ""
    private var since = Date()
    private var wait = false
    private var sequence = 0

    func begin(_ step: String, wait isWait: Bool = false) {
        lock.lock()
        name = step
        since = Date()
        wait = isWait
        sequence += 1
        lock.unlock()
    }

    func end(_ step: String) {
        lock.lock()
        guard name == step else { lock.unlock(); return }
        let took = Date().timeIntervalSince(since)
        name = ""
        wait = false
        lock.unlock()

        if took >= HangWatch.slowSeconds {
            Log.info(String(format: "stage: '%@' finished after %.1f s", step, took))
        }
    }

    func note(_ step: String) { Log.info("stage: \(step)") }

    func current() -> Current? {
        lock.lock()
        defer { lock.unlock() }
        guard !name.isEmpty else { return nil }
        return Current(name: name, seconds: Date().timeIntervalSince(since), wait: wait, sequence: sequence)
    }
}

/// One queue of its own, once a second, asking whether the Hub has been on the same step for more
/// than two seconds. Written once when it crosses the line and then every ten seconds.
enum HangWatch {
    static let slowSeconds: Double = 2
    private static let repeatSeconds: Double = 10
    private static var timer: DispatchSourceTimer?

    static func start() {
        guard timer == nil else { return }

        let source = DispatchSource.makeTimerSource(queue: DispatchQueue(label: "com.matbohub.hangwatch", qos: .utility))
        source.schedule(deadline: .now() + 1, repeating: 1)
        source.setEventHandler {
            guard let step = Stages.shared.current() else { return }
            if step.wait || step.seconds < slowSeconds { return }

            let bucket = Int(step.seconds / repeatSeconds)
            let key = "\(step.sequence):\(bucket)"
            guard key != lastWritten else { return }
            lastWritten = key

            Log.warn(String(format: "hang watch: '%@' has been running for %.1f s%@",
                            step.name, step.seconds, bucket == 0 ? "" : " (still)"))
        }
        source.resume()
        timer = source
        Log.info("hang watch: one queue, one question a second")
    }

    private static var lastWritten = ""
}
