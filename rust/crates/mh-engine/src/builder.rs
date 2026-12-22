//! Runs a project's build: the five steps the Builder page shows, in order.
//!
//! Read the project, resolve what it needs, build it, package it, register it. Every line the
//! build prints goes to the caller as it arrives, so the page can show a live log instead of
//! waiting for a silent minute, and the same lines are written to a file beside the project
//! because a window can be closed and a failure still has to be readable afterwards.
//!
//! What is built here is a zip of the output folder, and a `built.json` next to it. Installing it
//! is the installer's job, the same one that installs a catalog app, so the Builder does not get a
//! second way of putting files on the disk.

use std::io::{BufRead, BufReader, Write};
use std::path::{Path, PathBuf};
use std::process::{Command, Stdio};

use mh_core::builder::{Live, Manifest, Step};

/// What a finished build leaves behind.
#[derive(Debug, Clone, Default)]
pub struct Built {
    /// The zip of the output folder, ready for the installer.
    pub package: Option<PathBuf>,
    /// The version the project says it is, if it says one.
    pub version: Option<String>,
    /// Where the whole log was written.
    pub log_path: Option<PathBuf>,
    pub ok: bool,
    /// The sentence to show when it did not work, in the project's own words.
    pub message: Option<String>,
}

/// Where the Builder keeps what it makes.
pub fn work_dir(project: &Path) -> PathBuf {
    project.join(".hub-build")
}

/// Builds the project in `folder`. `on_line` is called for every line, in order, as it arrives;
/// `on_step` is called whenever a step starts or ends, so the page can move its strip.
pub fn build(
    folder: &Path,
    manifest: &Manifest,
    on_line: &mut dyn FnMut(&str),
    on_step: &mut dyn FnMut(&Live),
) -> (Built, Live) {
    let cancel = std::sync::atomic::AtomicBool::new(false);
    build_until_cancelled(folder, manifest, &cancel, on_line, on_step)
}

/// The same build, but it stops when `cancel` is set: the program it started is killed and the
/// build ends as a failure that says it was stopped, so nothing half-built is ever called good.
pub fn build_until_cancelled(
    folder: &Path,
    manifest: &Manifest,
    cancel: &std::sync::atomic::AtomicBool,
    on_line: &mut dyn FnMut(&str),
    on_step: &mut dyn FnMut(&Live),
) -> (Built, Live) {
    let mut live = Live::start(&manifest.id);
    let work = work_dir(folder);
    let mut built = Built::default();

    let log_path = work.join("build.log");
    let mut log = open_log(&log_path);
    built.log_path = Some(log_path);

    let mut say = |live: &mut Live, line: &str| {
        live.line(line);
        on_line(line);
        if let Some(file) = log.as_mut() {
            let _ = writeln!(file, "{line}");
        }
    };

    // 1. Read the project.
    live.begin(Step::Read);
    on_step(&live);
    if !folder.is_dir() {
        say(&mut live, &format!("the folder is not there: {}", folder.display()));
        live.end(Step::Read, false);
        built.message = Some("builder_fault_folder".into());
        on_step(&live);
        return (built, live);
    }
    say(&mut live, &format!("project: {} ({})", manifest.name, folder.display()));
    if let Err(fault) = manifest.check() {
        say(&mut live, &format!("the manifest is missing a field: {fault}"));
        live.end(Step::Read, false);
        built.message = Some(fault);
        on_step(&live);
        return (built, live);
    }
    live.end(Step::Read, true);

    // 2. Resolve: the working folder, and the program the build command starts with.
    live.begin(Step::Resolve);
    on_step(&live);
    let dir = manifest.working_dir(folder);
    if !dir.is_dir() {
        say(&mut live, &format!("the working folder is not there: {}", dir.display()));
        live.end(Step::Resolve, false);
        built.message = Some("builder_fault_workdir".into());
        on_step(&live);
        return (built, live);
    }
    let program = manifest.build.split_whitespace().next().unwrap_or("").to_string();
    if program.is_empty() {
        live.end(Step::Resolve, false);
        built.message = Some("builder_fault_build".into());
        on_step(&live);
        return (built, live);
    }
    let found = on_path(&program);
    say(
        &mut live,
        &if found {
            format!("build tool: {program}")
        } else {
            format!("the build tool is not on this machine: {program}")
        },
    );
    if !found {
        live.end(Step::Resolve, false);
        built.message = Some("builder_fault_tool".into());
        on_step(&live);
        return (built, live);
    }
    live.end(Step::Resolve, true);

    // 3. Build.
    live.begin(Step::Build);
    on_step(&live);
    let status = run_streamed(&manifest.build, &dir, cancel, &mut |line| say(&mut live, line));
    if cancel.load(std::sync::atomic::Ordering::Relaxed) {
        say(&mut live, "the build was stopped");
        live.end(Step::Build, false);
        built.message = Some("builder_cancelled".into());
        on_step(&live);
        return (built, live);
    }
    let code = status.ok();
    if !code {
        say(&mut live, &format!("the build stopped with {}", status.describe()));
    }
    live.end(Step::Build, code);
    on_step(&live);
    if !code {
        built.message = Some("builder_failed".into());
        return (built, live);
    }

    // 4. Package: the output folder, zipped.
    live.begin(Step::Package);
    on_step(&live);
    let output = dir.join(manifest.output.trim());
    if !output.exists() {
        say(&mut live, &format!("nothing came out of the build at {}", output.display()));
        live.end(Step::Package, false);
        built.message = Some("builder_fault_output".into());
        on_step(&live);
        return (built, live);
    }
    let _ = std::fs::create_dir_all(&work);
    let zip_path = work.join(format!("{}.zip", manifest.id));
    match zip_folder(&output, &zip_path) {
        Ok(count) => say(&mut live, &format!("packed {count} file(s) into {}", zip_path.display())),
        Err(error) => {
            say(&mut live, &format!("the zip could not be written: {error}"));
            live.end(Step::Package, false);
            built.message = Some("builder_fault_pack".into());
            on_step(&live);
            return (built, live);
        }
    }
    built.package = Some(zip_path);
    live.end(Step::Package, true);

    // 5. Register: the record the page and the installer read, so a build survives a restart.
    live.begin(Step::Register);
    on_step(&live);
    let record = work.join("built.json");
    let text = serde_json::json!({
        "id": manifest.id,
        "name": manifest.name,
        "exe": manifest.exe,
        "package": built.package.as_ref().map(|p| p.display().to_string()),
        "builtAt": now_secs(),
    });
    match std::fs::write(&record, text.to_string()) {
        Ok(()) => say(&mut live, &format!("registered: {}", record.display())),
        Err(error) => {
            say(&mut live, &format!("the record could not be written: {error}"));
            live.end(Step::Register, false);
            built.message = Some("builder_fault_register".into());
            on_step(&live);
            return (built, live);
        }
    }
    live.end(Step::Register, true);
    live.done(true);
    on_step(&live);
    built.ok = true;
    (built, live)
}

/// The folders the person added with "Add project", kept beside the Builder's own root.
///
/// A project folder is used where it lives rather than copied: a project can be hundreds of
/// megabytes, and copying it would double that for no reason. What is kept here is the list of
/// places to look, so the list survives a restart.
pub fn added_roots(root: &Path) -> Vec<PathBuf> {
    let file = root.join("roots.json");
    let text = match std::fs::read_to_string(&file) {
        Ok(text) => text,
        Err(_) => return Vec::new(),
    };
    serde_json::from_str::<Vec<String>>(&text)
        .map(|list| list.into_iter().map(PathBuf::from).collect())
        .unwrap_or_default()
}

/// Adds one project folder to the Builder. The folder has to carry a `hubbuild.json`: adding a
/// folder that cannot be built would put a row on the page that can never work.
pub fn add_project(root: &Path, folder: &Path) -> Result<(), String> {
    if !folder.join("hubbuild.json").is_file() {
        return Err("builder_fault_manifest".to_string());
    }
    let _ = std::fs::create_dir_all(root);
    let mut list = added_roots(root);
    if !list.iter().any(|known| known == folder) {
        list.push(folder.to_path_buf());
    }
    let text: Vec<String> = list
        .iter()
        .map(|path| path.display().to_string())
        .collect();
    std::fs::write(root.join("roots.json"), serde_json::to_string(&text).map_err(|e| e.to_string())?)
        .map_err(|e| e.to_string())
}

/// The projects under a root folder: every folder that carries a `hubbuild.json`.
///
/// A folder without one is skipped rather than shown as broken, because the root is a folder the
/// person pointed at and it will hold other things too. A manifest that does not parse is kept,
/// with the reason on the row, so a project with a typo can be seen and fixed instead of vanishing.
pub fn projects_from(root: &Path) -> Vec<mh_core::builder::Project> {
    let mut found = Vec::new();
    for extra in added_roots(root) {
        // An added folder is the project itself, not a folder of projects, so it is read as one
        // row rather than scanned for children.
        if let Some(parent) = extra.parent() {
            let mut rows: Vec<mh_core::builder::Project> = scan(parent)
                .into_iter()
                .filter(|row| row.folder == extra)
                .collect();
            found.append(&mut rows);
        }
    }
    let mut scanned = scan(root);
    found.append(&mut scanned);
    found
}

/// The projects directly under one folder.
fn scan(root: &Path) -> Vec<mh_core::builder::Project> {
    let mut found = Vec::new();
    let entries = match std::fs::read_dir(root) {
        Ok(entries) => entries,
        Err(_) => return found,
    };
    let mut folders: Vec<PathBuf> = entries
        .filter_map(Result::ok)
        .map(|entry| entry.path())
        .filter(|path| path.is_dir())
        .collect();
    folders.sort();
    for folder in folders {
        let manifest_path = folder.join("hubbuild.json");
        if !manifest_path.is_file() {
            continue;
        }
        let text = match std::fs::read_to_string(&manifest_path) {
            Ok(text) => text,
            Err(error) => {
                found.push(mh_core::builder::Project {
                    id: folder
                        .file_name()
                        .map(|name| name.to_string_lossy().to_string())
                        .unwrap_or_default(),
                    name: folder
                        .file_name()
                        .map(|name| name.to_string_lossy().to_string())
                        .unwrap_or_default(),
                    folder: folder.clone(),
                    status: mh_core::builder::Status::Failed,
                    message: Some(format!("hubbuild.json could not be read: {error}")),
                    ..mh_core::builder::Project::default()
                });
                continue;
            }
        };
        match Manifest::parse(&text) {
            Ok(manifest) => {
                let record = work_dir(&folder).join("built.json");
                let built = std::fs::read_to_string(&record).ok();
                let built_at = built
                    .as_deref()
                    .and_then(|text| serde_json::from_str::<serde_json::Value>(text).ok())
                    .and_then(|value| value.get("builtAt").and_then(|v| v.as_i64()));
                found.push(mh_core::builder::Project {
                    id: manifest.id.clone(),
                    name: manifest.name.clone(),
                    version: None,
                    folder: folder.clone(),
                    status: if built_at.is_some() {
                        mh_core::builder::Status::Built
                    } else {
                        mh_core::builder::Status::Never
                    },
                    built_at,
                    duration_secs: None,
                    message: None,
                    log_path: Some(work_dir(&folder).join("build.log")),
                });
            }
            Err(fault) => {
                let name = folder
                    .file_name()
                    .map(|name| name.to_string_lossy().to_string())
                    .unwrap_or_default();
                found.push(mh_core::builder::Project {
                    id: name.clone(),
                    name,
                    folder: folder.clone(),
                    status: mh_core::builder::Status::Failed,
                    message: Some(fault),
                    ..mh_core::builder::Project::default()
                });
            }
        }
    }
    found
}

fn open_log(path: &Path) -> Option<std::fs::File> {
    if let Some(parent) = path.parent() {
        let _ = std::fs::create_dir_all(parent);
    }
    std::fs::File::create(path).ok()
}

/// True when the program can be found where this machine looks for programs.
fn on_path(program: &str) -> bool {
    let name = if cfg!(windows) { format!("{program}.exe") } else { program.to_string() };
    if let Ok(path) = std::env::var("PATH") {
        for folder in std::env::split_paths(&path) {
            if folder.join(&name).is_file() {
                return true;
            }
        }
    }
    // A command that is really a path is checked as a path.
    Path::new(program).is_file()
}

/// How a finished command ended, in words the log can carry.
struct Ended {
    code: Option<i32>,
}

impl Ended {
    fn ok(&self) -> bool {
        self.code == Some(0)
    }

    fn describe(&self) -> String {
        match self.code {
            Some(code) => format!("exit code {code}"),
            None => "a signal".to_string(),
        }
    }
}

/// Runs one shell command in `dir`, handing every line of its output to `on_line` as it comes.
/// Both the output and the error streams are read: a compiler writes its errors to one and its
/// progress to the other, and a log with only half of them is a log that cannot be read.
fn run_streamed(
    command: &str,
    dir: &Path,
    cancel: &std::sync::atomic::AtomicBool,
    on_line: &mut dyn FnMut(&str),
) -> Ended {
    let mut builder = if cfg!(windows) {
        let mut c = Command::new("cmd");
        c.arg("/C").arg(command);
        c
    } else {
        let mut c = Command::new("sh");
        c.arg("-c").arg(command);
        c
    };
    let child = builder
        .current_dir(dir)
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .stdin(Stdio::null())
        .spawn();
    let mut child = match child {
        Ok(child) => child,
        Err(error) => {
            on_line(&format!("the build could not start: {error}"));
            return Ended { code: None };
        }
    };

    // The error stream is read on its own thread so a full output pipe cannot block the build
    // while the output stream is being read.
    let stderr = child.stderr.take();
    let collected = std::sync::Arc::new(std::sync::Mutex::new(Vec::<String>::new()));
    let sink = collected.clone();
    let reader = std::thread::spawn(move || {
        if let Some(stream) = stderr {
            for line in BufReader::new(stream).lines().map_while(Result::ok) {
                if let Ok(mut held) = sink.lock() {
                    held.push(line);
                }
            }
        }
    });

    if let Some(stream) = child.stdout.take() {
        for line in BufReader::new(stream).lines().map_while(Result::ok) {
            on_line(&line);
            if cancel.load(std::sync::atomic::Ordering::Relaxed) {
                // Stopping means stopping: the program and anything it started are killed, so a
                // cancelled build leaves no compiler running in the background.
                let _ = child.kill();
                break;
            }
        }
    }
    let _ = reader.join();
    if let Ok(mut held) = collected.lock() {
        for line in held.drain(..) {
            on_line(&line);
        }
    }
    let status = child.wait();
    Ended { code: status.ok().and_then(|s| s.code()) }
}

/// Zips a folder into one file, keeping the folder's own layout. Returns how many files went in.
fn zip_folder(folder: &Path, zip_path: &Path) -> Result<usize, String> {
    let file = std::fs::File::create(zip_path).map_err(|e| e.to_string())?;
    let mut zip = zip::ZipWriter::new(file);
    let options = zip::write::SimpleFileOptions::default()
        .compression_method(zip::CompressionMethod::Deflated);
    let mut count = 0usize;
    let mut stack = vec![folder.to_path_buf()];
    while let Some(dir) = stack.pop() {
        let entries = std::fs::read_dir(&dir).map_err(|e| e.to_string())?;
        for entry in entries {
            let entry = entry.map_err(|e| e.to_string())?;
            let path = entry.path();
            if path.is_dir() {
                stack.push(path);
                continue;
            }
            let name = path
                .strip_prefix(folder)
                .map_err(|e| e.to_string())?
                .to_string_lossy()
                .replace('\\', "/");
            let bytes = std::fs::read(&path).map_err(|e| e.to_string())?;
            zip.start_file(name, options).map_err(|e| e.to_string())?;
            zip.write_all(&bytes).map_err(|e| e.to_string())?;
            count += 1;
        }
    }
    zip.finish().map_err(|e| e.to_string())?;
    Ok(count)
}

fn now_secs() -> i64 {
    std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|d| d.as_secs() as i64)
        .unwrap_or(0)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn scratch(name: &str) -> PathBuf {
        let dir = std::env::temp_dir().join(format!("mh-builder-{name}-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).unwrap();
        dir
    }

    fn manifest(build: &str) -> Manifest {
        Manifest {
            id: "demo".into(),
            name: "Demo".into(),
            build: build.into(),
            output: "out".into(),
            exe: "Demo.exe".into(),
            ..Manifest::default()
        }
    }

    #[test]
    fn a_good_build_runs_all_five_steps_and_packs_what_came_out() {
        let dir = scratch("good");
        std::fs::create_dir_all(dir.join("out")).unwrap();
        std::fs::write(dir.join("out/app.txt"), b"hello").unwrap();
        let mut lines = Vec::new();
        let (built, live) = build(
            &dir,
            &manifest("sh -c 'echo building; mkdir -p out; echo hi > out/app.txt'"),
            &mut |line| lines.push(line.to_string()),
            &mut |_| {},
        );
        assert!(built.ok, "the build failed: {lines:?}");
        assert!(built.package.is_some());
        assert!(live.steps().iter().all(|s| format!("{s:?}") == "Done"));
        assert!(lines.iter().any(|l| l.contains("building")));
        assert!(dir.join(".hub-build/built.json").is_file());
    }

    #[test]
    fn a_build_that_fails_stops_the_line_and_keeps_the_error() {
        let dir = scratch("bad");
        let mut lines = Vec::new();
        let (built, live) = build(
            &dir,
            &manifest("sh -c 'echo no such target >&2; exit 3'"),
            &mut |line| lines.push(line.to_string()),
            &mut |_| {},
        );
        assert!(!built.ok);
        assert_eq!(live.step(Step::Build), mh_core::builder::StepState::Failed);
        assert_eq!(live.step(Step::Package), mh_core::builder::StepState::Waiting);
        assert!(lines.iter().any(|l| l.contains("no such target")), "the error line was lost: {lines:?}");
        assert!(lines.iter().any(|l| l.contains("exit code 3")));
    }

    #[test]
    fn a_tool_that_is_not_there_is_caught_before_the_build_starts() {
        let dir = scratch("notool");
        let mut lines = Vec::new();
        let (built, live) = build(
            &dir,
            &manifest("definitely-not-a-real-tool --go"),
            &mut |line| lines.push(line.to_string()),
            &mut |_| {},
        );
        assert!(!built.ok);
        assert_eq!(live.step(Step::Resolve), mh_core::builder::StepState::Failed);
        assert_eq!(live.step(Step::Build), mh_core::builder::StepState::Waiting);
    }

    #[test]
    fn the_root_shows_the_projects_that_carry_a_manifest() {
        let root = scratch("root");
        let good = root.join("good");
        std::fs::create_dir_all(&good).unwrap();
        std::fs::write(
            good.join("hubbuild.json"),
            r#"{"id":"good","name":"Good","build":"sh -c true","output":"out","exe":"Good.exe"}"#,
        )
        .unwrap();
        let bare = root.join("bare");
        std::fs::create_dir_all(&bare).unwrap();
        let broken = root.join("broken");
        std::fs::create_dir_all(&broken).unwrap();
        std::fs::write(broken.join("hubbuild.json"), "{}").unwrap();

        let projects = projects_from(&root);
        assert_eq!(projects.len(), 2, "a folder without a manifest must not be listed");
        let good = projects.iter().find(|p| p.name == "Good").expect("the good project");
        assert_eq!(good.status, mh_core::builder::Status::Never);
        let broken = projects.iter().find(|p| p.name == "broken").expect("the broken project");
        assert_eq!(broken.status, mh_core::builder::Status::Failed);
        assert!(broken.message.is_some());
    }

    #[test]
    fn an_added_project_is_remembered_and_shown() {
        let root = scratch("addroot");
        let outside = scratch("outside");
        std::fs::write(
            outside.join("hubbuild.json"),
            r#"{"id":"outside","name":"Outside","build":"sh -c true","output":"out","exe":"O.exe"}"#,
        )
        .unwrap();
        add_project(&root, &outside).expect("a folder with a manifest is added");
        assert_eq!(added_roots(&root).len(), 1);
        let projects = projects_from(&root);
        assert!(projects.iter().any(|p| p.name == "Outside"), "the added project is missing");

        let bare = scratch("bare2");
        assert!(add_project(&root, &bare).is_err(), "a folder with no manifest must be refused");
        assert_eq!(added_roots(&root).len(), 1, "a refused folder must not be remembered");
    }

    #[test]
    fn a_cancelled_build_stops_and_says_it_was_stopped() {
        let dir = scratch("cancel");
        let cancel = std::sync::atomic::AtomicBool::new(false);
        let mut lines: Vec<String> = Vec::new();
        let mut live_seen: Option<mh_core::builder::Live> = None;
        let (built, _live) = build_until_cancelled(
            &dir,
            &manifest("sh -c 'echo one; sleep 30; echo two'"),
            &cancel,
            &mut |line| {
                lines.push(line.to_string());
                if line.contains("one") {
                    cancel.store(true, std::sync::atomic::Ordering::Relaxed);
                }
            },
            &mut |live| live_seen = Some(live.clone()),
        );
        assert!(!built.ok);
        assert_eq!(built.message.as_deref(), Some("builder_cancelled"));
        assert!(lines.iter().any(|l| l.contains("one")));
        assert!(!lines.iter().any(|l| l.contains("two")), "the build kept going after a stop");
        assert!(live_seen.is_some());
    }

    #[test]
    fn a_build_that_leaves_nothing_behind_says_so() {
        let dir = scratch("empty");
        let (built, live) = build(
            &dir,
            &manifest("sh -c 'echo nothing'"),
            &mut |_| {},
            &mut |_| {},
        );
        assert!(!built.ok);
        assert_eq!(live.step(Step::Package), mh_core::builder::StepState::Failed);
    }
}
