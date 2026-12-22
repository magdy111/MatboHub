//! The Builder: the Hub builds an app from a project folder on this machine.
//!
//! Five steps, in this order, exactly as the WebView build names them: read the project, resolve
//! what it needs, build it, package it, register it. The step names are the same keys the old
//! build uses (`builder_step_*`), so the page reads the same in Arabic and in English.
//!
//! This module is the part that can be reasoned about without a compiler or a disk: the steps and
//! their states, the live log with its counts, and the `hubbuild.json` a project has to carry.
//! Running the commands lives in `mh-engine`, and drawing it lives in `mh-ui`.

use std::collections::VecDeque;

use serde::{Deserialize, Serialize};

/// How many log lines are kept for the page. A build can print tens of thousands; the page shows
/// the tail, and the whole log is written to a file beside the project.
pub const KEEP_LINES: usize = 400;

/// The five steps, in the order they run.
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord)]
pub enum Step {
    Read,
    Resolve,
    Build,
    Package,
    Register,
}

impl Step {
    /// The step list, in order. The page draws its strip from this and never from a count it was
    /// told, so a step added here appears there.
    pub const ALL: [Step; 5] = [Step::Read, Step::Resolve, Step::Build, Step::Package, Step::Register];

    /// Where the step sits in the strip.
    pub fn index(self) -> usize {
        match self {
            Step::Read => 0,
            Step::Resolve => 1,
            Step::Build => 2,
            Step::Package => 3,
            Step::Register => 4,
        }
    }

    /// The name the page shows, in the language it is reading.
    pub fn key(self) -> &'static str {
        match self {
            Step::Read => "builder_step_read",
            Step::Resolve => "builder_step_resolve",
            Step::Build => "builder_step_build",
            Step::Package => "builder_step_package",
            Step::Register => "builder_step_register",
        }
    }
}

/// What a step is doing right now.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub enum StepState {
    /// Not reached yet. Drawn as waiting, never left out, so the strip keeps its width.
    #[default]
    Waiting,
    Running,
    Done,
    Failed,
}

/// A line of the live log, counted as it arrives.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum LineKind {
    Plain,
    Warning,
    Error,
}

impl LineKind {
    /// Reads a line the way a compiler writes it. Both rustc and dotnet put the word at the start
    /// of the line, sometimes after a path, so the marker is looked for at the start of a line or
    /// after `: ` and never in the middle of a sentence.
    pub fn of(line: &str) -> LineKind {
        let text = line.trim_start();
        let lower = text.to_ascii_lowercase();
        let marked = |word: &str| {
            lower.starts_with(word)
                || lower.contains(&format!(": {word}"))
                || lower.contains(&format!(": {word}["))
        };
        if marked("error") || lower.contains("error[") || lower.starts_with("!!") {
            LineKind::Error
        } else if marked("warning") || lower.contains("warning[") {
            LineKind::Warning
        } else {
            LineKind::Plain
        }
    }
}

/// One build that is running, as the page sees it.
#[derive(Debug, Clone, Default)]
pub struct Live {
    /// Which project this is, so a log never lands on the wrong row.
    pub project: String,
    steps: [StepState; 5],
    lines: VecDeque<String>,
    pub warnings: u32,
    pub errors: u32,
    /// The stage of the install that follows a good build, and how far it is.
    pub stage: Option<(String, u8)>,
    pub finished: bool,
}

impl Live {
    pub fn start(project: &str) -> Live {
        Live { project: project.to_string(), ..Live::default() }
    }

    /// The state of a step.
    pub fn step(&self, step: Step) -> StepState {
        self.steps[step.index()]
    }

    /// All five states, in order, for the strip.
    pub fn steps(&self) -> [StepState; 5] {
        self.steps
    }

    /// A step begins. Anything still running before it is treated as done: the steps are a line,
    /// and a build that skipped ahead (because there was nothing to resolve) must not leave a pill
    /// spinning for ever.
    pub fn begin(&mut self, step: Step) {
        for state in self.steps.iter_mut() {
            if *state == StepState::Running {
                *state = StepState::Done;
            }
        }
        self.steps[step.index()] = StepState::Running;
    }

    /// A step ends. A failure stops the line: the steps after it stay waiting.
    pub fn end(&mut self, step: Step, ok: bool) {
        self.steps[step.index()] = if ok { StepState::Done } else { StepState::Failed };
        if !ok {
            self.finished = true;
        }
    }

    /// One line of output, counted and kept. The oldest line falls off the top once the page has
    /// more than it can show, because a long build must not grow without a limit.
    pub fn line(&mut self, text: &str) {
        let text = text.trim_end();
        if text.is_empty() {
            return;
        }
        match LineKind::of(text) {
            LineKind::Error => self.errors += 1,
            LineKind::Warning => self.warnings += 1,
            LineKind::Plain => {}
        }
        self.lines.push_back(text.to_string());
        while self.lines.len() > KEEP_LINES {
            self.lines.pop_front();
        }
    }

    /// The lines the page shows, oldest first.
    pub fn lines(&self) -> Vec<String> {
        self.lines.iter().cloned().collect()
    }

    /// The build is over: whatever was running is not running any more.
    pub fn done(&mut self, ok: bool) {
        for state in self.steps.iter_mut() {
            if *state == StepState::Running {
                *state = if ok { StepState::Done } else { StepState::Failed };
            }
        }
        self.finished = true;
    }

    /// True while the strip has something moving, which is when the page asks for a new frame.
    pub fn is_running(&self) -> bool {
        !self.finished && self.steps.contains(&StepState::Running)
    }
}

/// How a project's last build went.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub enum Status {
    #[default]
    Never,
    Built,
    Failed,
}

impl Status {
    pub fn id(self) -> &'static str {
        match self {
            Status::Never => "never",
            Status::Built => "built",
            Status::Failed => "failed",
        }
    }
}

/// One project in the list.
#[derive(Debug, Clone, Default)]
pub struct Project {
    pub id: String,
    pub name: String,
    pub version: Option<String>,
    /// The folder the project lives in, as the person chose it.
    pub folder: std::path::PathBuf,
    pub status: Status,
    /// When the last good build finished, as seconds since the epoch: the page writes the date,
    /// in its own language, rather than being handed a sentence in someone else's.
    pub built_at: Option<i64>,
    pub duration_secs: Option<u64>,
    pub message: Option<String>,
    pub log_path: Option<std::path::PathBuf>,
}

/// What a project folder has to carry: `hubbuild.json`.
#[derive(Debug, Clone, Default, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Manifest {
    #[serde(default)]
    pub id: String,
    #[serde(default)]
    pub name: String,
    #[serde(default)]
    pub description: String,
    #[serde(default)]
    pub icon: String,
    /// The command that builds it.
    #[serde(default)]
    pub build: String,
    #[serde(default)]
    pub working_directory: String,
    /// Where the build leaves the app.
    #[serde(default)]
    pub output: String,
    #[serde(default)]
    pub exe: String,
    #[serde(default)]
    pub launch_after_install: bool,
}

/// Why a manifest cannot be built.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ManifestFault {
    NoId,
    NoName,
    NoBuild,
    NoOutput,
    NoExe,
}

impl ManifestFault {
    /// The sentence the page shows, as a key of its own words.
    pub fn key(self) -> &'static str {
        match self {
            ManifestFault::NoId => "builder_fault_id",
            ManifestFault::NoName => "builder_fault_name",
            ManifestFault::NoBuild => "builder_fault_build",
            ManifestFault::NoOutput => "builder_fault_output",
            ManifestFault::NoExe => "builder_fault_exe",
        }
    }
}

impl Manifest {
    /// Reads the manifest out of the text of `hubbuild.json`. A field the file does not carry is
    /// reported as a fault rather than quietly filled in: a build that cannot say where its app
    /// comes out cannot be packaged, and the person should hear that before it starts.
    pub fn parse(text: &str) -> Result<Manifest, String> {
        let manifest: Manifest = serde_json::from_str(text).map_err(|error| error.to_string())?;
        manifest.check()?;
        Ok(manifest)
    }

    /// The fields a build needs, in the order the page should complain about them.
    pub fn check(&self) -> Result<(), String> {
        for (fault, empty) in [
            (ManifestFault::NoId, self.id.trim().is_empty()),
            (ManifestFault::NoName, self.name.trim().is_empty()),
            (ManifestFault::NoBuild, self.build.trim().is_empty()),
            (ManifestFault::NoOutput, self.output.trim().is_empty()),
            (ManifestFault::NoExe, self.exe.trim().is_empty()),
        ] {
            if empty {
                return Err(fault.key().to_string());
            }
        }
        Ok(())
    }

    /// Where the build runs: the folder itself unless the manifest names a subfolder.
    pub fn working_dir(&self, folder: &std::path::Path) -> std::path::PathBuf {
        if self.working_directory.trim().is_empty() || self.working_directory.trim() == "." {
            folder.to_path_buf()
        } else {
            folder.join(self.working_directory.trim())
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_steps_are_five_and_in_order() {
        assert_eq!(Step::ALL.len(), 5);
        for (i, step) in Step::ALL.iter().enumerate() {
            assert_eq!(step.index(), i, "{step:?} is in the wrong place");
            assert!(step.key().starts_with("builder_step_"));
        }
    }

    #[test]
    fn a_step_that_starts_closes_the_one_before_it() {
        let mut live = Live::start("matbo-hub");
        live.begin(Step::Read);
        assert_eq!(live.step(Step::Read), StepState::Running);
        live.begin(Step::Build);
        assert_eq!(live.step(Step::Read), StepState::Done);
        assert_eq!(live.step(Step::Resolve), StepState::Waiting);
        assert_eq!(live.step(Step::Build), StepState::Running);
        assert!(live.is_running());
    }

    #[test]
    fn a_failure_stops_the_line() {
        let mut live = Live::start("matbo-hub");
        live.begin(Step::Build);
        live.end(Step::Build, false);
        assert_eq!(live.step(Step::Build), StepState::Failed);
        assert_eq!(live.step(Step::Package), StepState::Waiting);
        assert!(!live.is_running());
    }

    #[test]
    fn the_log_counts_what_a_compiler_says() {
        let mut live = Live::start("x");
        live.line("warning: unused import");
        live.line("error[E0308]: mismatched types");
        live.line("C:\\src\\main.rs:12:3: error: cannot find value `a`");
        live.line("finished in 3.2s");
        assert_eq!(live.warnings, 1);
        assert_eq!(live.errors, 2);
        assert_eq!(live.lines().len(), 4);
    }

    #[test]
    fn the_log_keeps_only_what_the_page_can_show() {
        let mut live = Live::start("x");
        for i in 0..(KEEP_LINES + 50) {
            live.line(&format!("line {i}"));
        }
        let lines = live.lines();
        assert_eq!(lines.len(), KEEP_LINES);
        assert_eq!(lines[0], "line 50");
    }

    #[test]
    fn a_manifest_needs_the_five_things_a_build_needs() {
        let text = r#"{"id":"matbo-hub","name":"MatboHub","build":"cargo build","output":"target","exe":"MatboHub.exe"}"#;
        let manifest = Manifest::parse(text).expect("a complete manifest");
        assert_eq!(manifest.id, "matbo-hub");
        assert!(manifest.working_dir(std::path::Path::new("/p")) == std::path::Path::new("/p"));

        let missing = Manifest::parse(r#"{"id":"x","name":"X","output":"o","exe":"e"}"#);
        assert_eq!(missing.unwrap_err(), ManifestFault::NoBuild.key());
    }

    #[test]
    fn a_manifest_can_point_at_a_subfolder() {
        let manifest = Manifest {
            working_directory: "app".into(),
            ..Manifest::default()
        };
        assert_eq!(
            manifest.working_dir(std::path::Path::new("/p")),
            std::path::Path::new("/p/app")
        );
    }
}
