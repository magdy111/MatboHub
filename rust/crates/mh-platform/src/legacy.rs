//! Retiring what came before the Hub.
//!
//! The owner's rule, in his own words: any of our apps installed before the Hub is taken off in
//! the first run, its data and settings stay, and nothing is taken off before its replacement is
//! installed and working. The WebView Mac Hub already did this for its own old name in
//! `mac/Sources/MatboHub/Retire.swift`, and this follows it: the app is recognised by its bundle
//! identifier and never by its file name, it is moved rather than deleted, and its Application
//! Support, its preferences and its containers are not touched at all.
//!
//! What is different here is the scope: the old code retired older copies of the Hub, and this
//! retires every app of ours that the Hub now replaces.
//!
//! The decision is separated from the moving, so the rules can be tested on a machine that has no
//! Applications folder at all.

use std::collections::BTreeMap;
use std::path::{Path, PathBuf};

/// The apps of ours that can already be on a Mac, and the catalog entry that replaces each one.
/// The identifier is the whole test: a file called "FCP Archiver.app" that is somebody else's is
/// left exactly where it is.
pub const OUR_APPS: &[(&str, &str)] = &[
    // The Hub, and the two identifiers it carried under its old name.
    ("com.magdy.matbohub", "matbo-hub"),
    ("com.magdy.appshub", "matbo-hub"),
    ("com.matbo.appshub", "matbo-hub"),
    // FCP Archiver, read from the Info.plist inside its own published zip.
    ("local.projectarchiver", "fcp-archiver"),
];

/// Where a Windows machine keeps the Hub: the per-user folder the installer uses, and the shared
/// one when it was installed for everyone.
pub fn windows_folders(local_app_data: &Path, program_files: &Path) -> Vec<PathBuf> {
    vec![
        local_app_data.join("Programs").join("MatboHub"),
        program_files.join("MatboHub"),
    ]
}

/// An older Hub on this machine, when there is one that is not the copy running now.
///
/// Found, not removed: taking a program off a machine is the owner's decision, so this only says
/// where it is. The running copy is never reported, or the Hub would offer to remove itself.
pub fn old_windows_install(folders: &[PathBuf], running: &Path) -> Option<PathBuf> {
    folders
        .iter()
        .find(|folder| folder.join("MatboHub.exe").is_file() && !running.starts_with(folder))
        .cloned()
}

/// One `.app` bundle found in an Applications folder.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Bundle {
    pub path: PathBuf,
    pub name: String,
    pub identifier: Option<String>,
    pub version: String,
}

/// What to do with one bundle.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Verdict {
    /// Ours, replaced by a copy that is installed, and not running: move it aside.
    Move(&'static str),
    /// The copy that is running. Never moved, whatever else is on disk.
    KeepRunning,
    /// Ours, but the Hub has not installed its replacement yet. Left alone until it has.
    KeepNoReplacement(&'static str),
    /// Not one of ours: no identifier of ours. Left alone, and the log says which identifier it
    /// carried so a wrong guess can be corrected instead of repeated.
    NotOurs,
    /// A name that looks like one of ours with no identifier to prove it. Left alone.
    Unknown,
}

/// The catalog entry an identifier belongs to, when it is one of ours.
pub fn app_for(identifier: &str) -> Option<&'static str> {
    OUR_APPS
        .iter()
        .find(|(known, _)| known.eq_ignore_ascii_case(identifier))
        .map(|(_, app)| *app)
}

/// Names that are worth looking at closely. They never decide anything on their own: a bundle
/// whose identifier is not ours is left where it is even when it is called MatboHub.
fn name_looks_ours(name: &str) -> bool {
    let flat: String = name
        .to_lowercase()
        .chars()
        .filter(|c| !c.is_whitespace() && *c != '-')
        .collect();
    ["appshub", "matbohub", "fcparchiver", "videoassets"].iter().any(|hint| flat.contains(hint))
}

/// What should happen to one bundle.
///
/// `running` is the path of the Hub that is running now, and `installed` says, for each catalog
/// entry, whether the Hub has a working copy of it on this machine.
pub fn verdict(bundle: &Bundle, running: &Path, installed: &BTreeMap<String, bool>) -> Verdict {
    let identifier = match &bundle.identifier {
        Some(identifier) if !identifier.trim().is_empty() => identifier.trim(),
        _ => return Verdict::Unknown,
    };
    let app = match app_for(identifier) {
        Some(app) => app,
        None => return Verdict::NotOurs,
    };
    if bundle.path == running {
        return Verdict::KeepRunning;
    }
    if installed.get(app).copied().unwrap_or(false) {
        Verdict::Move(app)
    } else {
        Verdict::KeepNoReplacement(app)
    }
}

/// One line for the log, in the words the rest of the Hub uses.
pub fn explain(bundle: &Bundle, verdict: &Verdict) -> String {
    let path = bundle.path.display();
    match verdict {
        Verdict::Move(app) => format!("legacy: moving {path} aside; the Hub's own {app} replaces it"),
        Verdict::KeepRunning => format!("legacy: {path} is the copy that is running"),
        Verdict::KeepNoReplacement(app) => format!(
            "legacy: leaving {path} where it is - the Hub has no working {app} yet, and nothing goes before its replacement does"
        ),
        Verdict::NotOurs => format!(
            "legacy: leaving {path} alone, its identifier is {}",
            bundle.identifier.as_deref().unwrap_or("missing")
        ),
        Verdict::Unknown => format!(
            "legacy: leaving {path} alone, it looks like one of ours but carries no identifier"
        ),
    }
}

/// Where a retired bundle goes: beside the versions the Hub itself has replaced, so it can be put
/// back by hand and nothing is ever deleted.
pub fn store_folder(data_dir: &Path) -> PathBuf {
    data_dir.join("Replaced Apps")
}

/// The whole decision, without touching the disk.
pub fn plan(
    bundles: &[Bundle],
    running: &Path,
    installed: &BTreeMap<String, bool>,
) -> Vec<(Bundle, Verdict)> {
    bundles
        .iter()
        .filter(|bundle| {
            // Cheap first pass: only things that could be ours are examined closely.
            bundle.identifier.as_deref().map(|id| app_for(id).is_some()).unwrap_or(false)
                || name_looks_ours(&bundle.name)
        })
        .map(|bundle| (bundle.clone(), verdict(bundle, running, installed)))
        .collect()
}

/// A name for the retired bundle that cannot collide with what is already in the folder.
pub fn destination_for(store: &Path, bundle: &Bundle, stamp: u64) -> PathBuf {
    let version = if bundle.version.is_empty() { "unknown".to_string() } else { bundle.version.clone() };
    let mut candidate = store.join(format!("{}-{version}-{stamp}.app", bundle.name));
    let mut counter = 2;
    while candidate.exists() {
        candidate = store.join(format!("{}-{version}-{stamp}-{counter}.app", bundle.name));
        counter += 1;
    }
    candidate
}

/// Reads the two values this needs out of an XML `Info.plist`. A binary plist answers `None`,
/// which leaves the bundle alone - the safe answer.
pub fn read_info_plist(plist: &str) -> (Option<String>, String) {
    let value_after = |key: &str| -> Option<String> {
        let at = plist.find(&format!("<key>{key}</key>"))?;
        let rest = &plist[at..];
        let start = rest.find("<string>")? + "<string>".len();
        let end = rest[start..].find("</string>")? + start;
        Some(rest[start..end].trim().to_string())
    };
    (value_after("CFBundleIdentifier"), value_after("CFBundleShortVersionString").unwrap_or_default())
}

/// Runs the first-run cleanup on this machine. Off the Mac there is nothing to retire yet: the
/// Windows build's own old folders are a separate job.
pub fn first_run(
    installed: &BTreeMap<String, bool>,
    running: &Path,
    data_dir: &Path,
    mut log: impl FnMut(String),
) -> Vec<PathBuf> {
    #[cfg(not(target_os = "macos"))]
    {
        let _ = (installed, running, data_dir, &mut log);
        Vec::new()
    }
    #[cfg(target_os = "macos")]
    {
        let bundles = scan();
        let mut moved = Vec::new();
        for (bundle, verdict) in plan(&bundles, running, installed) {
            log(explain(&bundle, &verdict));
            if !matches!(verdict, Verdict::Move(_)) {
                continue;
            }
            let store = store_folder(data_dir);
            if let Err(error) = std::fs::create_dir_all(&store) {
                log(format!("legacy: could not make {} ({error})", store.display()));
                continue;
            }
            let stamp = std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .map(|elapsed| elapsed.as_secs())
                .unwrap_or(0);
            let destination = destination_for(&store, &bundle, stamp);
            // Only the bundle moves. Its Application Support, its preferences and its containers
            // are not touched, so the app's own data is where it always was if it comes back.
            match std::fs::rename(&bundle.path, &destination) {
                Ok(()) => {
                    log(format!("legacy: moved {} to {}", bundle.path.display(), destination.display()));
                    moved.push(destination);
                }
                Err(error) => log(format!("legacy: could not move {} ({error})", bundle.path.display())),
            }
        }
        moved
    }
}

/// The `.app` this Hub is running from, so it is never mistaken for an old copy of itself.
pub fn running_bundle() -> PathBuf {
    let exe = std::env::current_exe().unwrap_or_default();
    // .../MatboHub.app/Contents/MacOS/matbohub -> .../MatboHub.app
    let mut path = exe.as_path();
    if let Some(bundle) = path
        .ancestors()
        .find(|step| step.extension().and_then(|ext| ext.to_str()) == Some("app"))
    {
        path = bundle;
    }
    path.to_path_buf()
}

/// Every `.app` in the two folders a Mac keeps apps a person installed by dragging.
#[cfg(target_os = "macos")]
pub fn scan() -> Vec<Bundle> {
    let mut folders = vec![PathBuf::from("/Applications")];
    if let Some(home) = std::env::var_os("HOME") {
        let mine = PathBuf::from(home).join("Applications");
        if mine.is_dir() {
            folders.push(mine);
        }
    }
    let mut found = Vec::new();
    for folder in folders {
        let Ok(entries) = std::fs::read_dir(&folder) else { continue };
        for entry in entries.flatten() {
            let path = entry.path();
            if path.extension().and_then(|ext| ext.to_str()) != Some("app") {
                continue;
            }
            let name = path
                .file_stem()
                .and_then(|stem| stem.to_str())
                .unwrap_or_default()
                .to_string();
            let plist = path.join("Contents/Info.plist");
            let (identifier, version) = match std::fs::read_to_string(&plist) {
                Ok(text) => read_info_plist(&text),
                Err(_) => (None, String::new()),
            };
            found.push(Bundle { path, name, identifier, version });
        }
    }
    found
}

#[cfg(test)]
mod tests {
    use super::*;

    fn bundle(name: &str, identifier: Option<&str>) -> Bundle {
        Bundle {
            path: PathBuf::from(format!("/Applications/{name}.app")),
            name: name.to_string(),
            identifier: identifier.map(|id| id.to_string()),
            version: "1.0".to_string(),
        }
    }

    fn installed(pairs: &[(&str, bool)]) -> BTreeMap<String, bool> {
        pairs.iter().map(|(id, ok)| (id.to_string(), *ok)).collect()
    }

    #[test]
    fn an_old_app_moves_once_its_replacement_is_installed() {
        let old = bundle("FCP Archiver", Some("local.projectarchiver"));
        let table = installed(&[("fcp-archiver", true)]);
        assert_eq!(
            verdict(&old, Path::new("/Applications/MatboHub.app"), &table),
            Verdict::Move("fcp-archiver")
        );
    }

    #[test]
    fn nothing_moves_before_its_replacement_works() {
        let old = bundle("FCP Archiver", Some("local.projectarchiver"));
        for table in [installed(&[("fcp-archiver", false)]), installed(&[])] {
            assert_eq!(
                verdict(&old, Path::new("/Applications/MatboHub.app"), &table),
                Verdict::KeepNoReplacement("fcp-archiver")
            );
        }
    }

    #[test]
    fn a_name_alone_decides_nothing() {
        // Somebody else's app that happens to be called MatboHub stays exactly where it is.
        let stranger = bundle("MatboHub", Some("com.example.notours"));
        let table = installed(&[("matbo-hub", true)]);
        assert_eq!(verdict(&stranger, Path::new("/Applications/Other.app"), &table), Verdict::NotOurs);
        // And one with no identifier at all is left alone too.
        let nameless = bundle("MatboHub", None);
        assert_eq!(verdict(&nameless, Path::new("/Applications/Other.app"), &table), Verdict::Unknown);
    }

    #[test]
    fn the_copy_that_is_running_is_never_moved() {
        let hub = bundle("MatboHub", Some("com.magdy.matbohub"));
        let table = installed(&[("matbo-hub", true)]);
        assert_eq!(verdict(&hub, &hub.path, &table), Verdict::KeepRunning);
    }

    #[test]
    fn a_second_copy_of_the_hub_is_retired() {
        let other = bundle("MatboHub 2", Some("com.magdy.matbohub"));
        let table = installed(&[("matbo-hub", true)]);
        assert_eq!(
            verdict(&other, Path::new("/Applications/MatboHub.app"), &table),
            Verdict::Move("matbo-hub")
        );
    }

    #[test]
    fn only_our_apps_are_examined_and_the_rest_are_ignored() {
        let bundles = vec![
            bundle("Safari", Some("com.apple.Safari")),
            bundle("FCP Archiver", Some("local.projectarchiver")),
            bundle("MatboHub", Some("com.example.notours")),
        ];
        let planned = plan(&bundles, Path::new("/Applications/MatboHub.app"), &installed(&[("fcp-archiver", true)]));
        assert_eq!(planned.len(), 2, "Safari is not this code's business: {planned:?}");
        assert!(planned.iter().any(|(bundle, _)| bundle.name == "FCP Archiver"));
        assert!(planned.iter().any(|(bundle, verdict)| bundle.name == "MatboHub" && *verdict == Verdict::NotOurs));
    }

    #[test]
    fn a_retired_bundle_gets_a_name_that_is_not_taken() {
        let dir = std::env::temp_dir().join(format!("mh-legacy-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).unwrap();
        let old = bundle("FCP Archiver", Some("local.projectarchiver"));
        let first = destination_for(&dir, &old, 7);
        std::fs::write(&first, b"x").unwrap();
        let second = destination_for(&dir, &old, 7);
        assert_ne!(first, second);
        assert!(second.to_string_lossy().contains("-2.app"));
    }

    #[test]
    fn the_plist_reader_finds_the_two_values_it_needs() {
        let plist = r#"<?xml version="1.0"?>
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>local.projectarchiver</string>
<key>CFBundleShortVersionString</key><string>1.1</string>
</dict></plist>"#;
        assert_eq!(
            read_info_plist(plist),
            (Some("local.projectarchiver".to_string()), "1.1".to_string())
        );
        assert_eq!(read_info_plist("bplist00binary"), (None, String::new()));
    }

    #[test]
    fn the_log_says_why_something_was_left_alone() {
        let old = bundle("FCP Archiver", Some("local.projectarchiver"));
        let line = explain(&old, &Verdict::KeepNoReplacement("fcp-archiver"));
        assert!(line.contains("no working fcp-archiver"), "{line}");
        let line = explain(&old, &Verdict::NotOurs);
        assert!(line.contains("local.projectarchiver"), "{line}");
    }

    #[test]
    fn an_older_hub_on_windows_is_found_and_never_the_one_running() {
        let base = std::env::temp_dir().join(format!("mh-old-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&base);
        let local = base.join("local");
        let programs = base.join("programs");
        let old = local.join("Programs").join("MatboHub");
        std::fs::create_dir_all(&old).unwrap();
        std::fs::write(old.join("MatboHub.exe"), b"old").unwrap();

        let folders = windows_folders(&local, &programs);
        assert_eq!(folders.len(), 2);
        assert_eq!(old_windows_install(&folders, &base.join("elsewhere")).as_deref(), Some(old.as_path()));
        // The copy that is running is not an older copy to remove.
        assert_eq!(old_windows_install(&folders, &old.join("MatboHub.exe")), None);
    }
}
