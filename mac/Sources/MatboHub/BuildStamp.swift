import Foundation

/// The commit this build came from, so the About panel can say which build a person is on
/// instead of showing the version number twice. `build.sh` stamps it in from the checkout it
/// is building, the same way it stamps the report key: this file ships empty, and a build with
/// no git checkout leaves it empty and the panel says the build is not recorded.
enum BuildStamp {
    static let commit = ""
}
