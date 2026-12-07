import Foundation

/// The key the logs worker checks. It is written from the repository secret when the build
/// runs (`MATBOHUB_REPORT_KEY`), never committed with a value: this file ships empty, and
/// `build.sh` puts the key in for the length of one build and puts the empty one back.
///
/// With no key the app still writes its log and keeps a copy of a report on disk; only the
/// upload is skipped, and it says so in the log rather than failing.
enum ReportKey {
    static let value = ""
}
