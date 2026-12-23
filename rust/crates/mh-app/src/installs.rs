//! Installs, on their own thread, with the window only ever asking how they are doing.
//!
//! The engine does the work and the window never waits for it: a thread downloads and installs,
//! the table below holds the last thing it said, and the window reads that table while it draws.
//! A slow connection therefore cannot freeze the page, and a failed install is a line on a card.

use std::collections::BTreeMap;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};
use std::time::Instant;

use mh_core::catalog::AppEntry;
use mh_core::platform::Platform;
use mh_engine::http::HttpFetcher;
use mh_engine::installer::{self, InstallPlan, Locations, Stage};
use mh_engine::state::{InstalledApp, Registry};
use mh_platform::notify::Notice;
use mh_ui::InstallView;

/// Where the Hub's releases live: the same repository the WebView build reads.
pub(crate) const REPO: &str = "magdy111/MatboHub";

struct Entry {
    view: InstallView,
    cancel: Arc<AtomicBool>,
    running: bool,
}

/// A failure the install thread saw, kept for the report the Hub may send by itself. The window
/// never shows this: the reporting thread takes it and the ledger decides whether it goes.
#[derive(Debug, Clone)]
pub struct Problem {
    /// "install" today; "crash" and "startup" come from elsewhere.
    pub kind: &'static str,
    pub app_id: String,
    pub detail: String,
}

struct Inner {
    entries: Mutex<BTreeMap<String, Entry>>,
    /// What the person should be told when the window is not in front of them. The window drains
    /// this and posts each one once.
    notices: Mutex<Vec<Notice>>,
    /// Failures waiting to be reported by themselves, if the person left that switched on.
    problems: Mutex<Vec<Problem>>,
    locations: Locations,
    registry_path: PathBuf,
    registry: Mutex<Registry>,
}

/// Everything the window needs to know about installs, and the registry they write to. Cloning it
/// shares the same table, which is how a thread and the window see the same install.
#[derive(Clone)]
pub struct Installs {
    inner: Arc<Inner>,
}

impl Installs {
    pub fn new(locations: Locations, registry_path: PathBuf, registry: Registry) -> Installs {
        Installs {
            inner: Arc::new(Inner {
                entries: Mutex::new(BTreeMap::new()),
                notices: Mutex::new(Vec::new()),
                problems: Mutex::new(Vec::new()),
                locations,
                registry_path,
                registry: Mutex::new(registry),
            }),
        }
    }

    /// What to draw on this app's card, or nothing when it is not being installed.
    pub fn view(&self, app_id: &str) -> Option<InstallView> {
        self.inner.entries.lock().ok()?.get(app_id).map(|entry| entry.view.clone())
    }

    /// Asks the install that is running to stop. Bytes already downloaded are kept for next time.
    pub fn cancel(&self, app_id: &str) {
        if let Ok(entries) = self.inner.entries.lock() {
            if let Some(entry) = entries.get(app_id) {
                entry.cancel.store(true, Ordering::Relaxed);
            }
        }
    }

    /// The versions on this machine, for the window's cards.
    pub fn installed(&self) -> BTreeMap<String, String> {
        match self.inner.registry.lock() {
            Ok(registry) => registry
                .apps
                .iter()
                .map(|(id, app)| (id.clone(), app.version.clone()))
                .collect(),
            Err(_) => BTreeMap::new(),
        }
    }

    /// Takes the notices that have not been shown yet. Taking them is what stops one being
    /// posted twice.
    pub fn take_notices(&self) -> Vec<Notice> {
        match self.inner.notices.lock() {
            Ok(mut waiting) => std::mem::take(&mut *waiting),
            Err(_) => Vec::new(),
        }
    }

    /// Takes the failures that have not been reported yet. Taking them is what stops one being
    /// sent twice.
    pub fn take_problems(&self) -> Vec<Problem> {
        match self.inner.problems.lock() {
            Ok(mut waiting) => std::mem::take(&mut *waiting),
            Err(_) => Vec::new(),
        }
    }

    /// The version each installed app would return to, for the page that offers the button.
    pub fn previous_versions(&self) -> BTreeMap<String, String> {
        match self.inner.registry.lock() {
            Ok(registry) => registry
                .apps
                .iter()
                .filter_map(|(id, app)| app.previous.clone().map(|version| (id.clone(), version)))
                .collect(),
            Err(_) => BTreeMap::new(),
        }
    }

    /// Puts the version this one replaced back, for a build that will not start. The version being
    /// replaced is kept beside it rather than deleted, so a roll back is not a one-way door.
    pub fn roll_back(&self, app_id: &str) -> Result<(), String> {
        let locations = &self.inner.locations;
        if !installer::can_roll_back(app_id, locations) {
            return Err(format!("{app_id} has no earlier version on this machine"));
        }
        installer::roll_back(app_id, locations).map_err(|error| error.to_string())?;
        if let Ok(mut registry) = self.inner.registry.lock() {
            if let Some(app) = registry.apps.get_mut(app_id) {
                let back_to = app.previous.take();
                if let Some(version) = back_to {
                    app.version = version;
                }
                if let Err(error) = registry.save(&self.inner.registry_path) {
                    crate::logging::warn(format!("roll back: the registry was not saved ({error})"));
                }
            }
        }
        crate::logging::info(format!("roll back: {app_id} is back on the version it replaced"));
        Ok(())
    }

    /// Where each installed app actually is, so anything that has to check a replacement is really
    /// on the machine reads the registry rather than guessing a folder name.
    pub fn installed_paths(&self) -> BTreeMap<String, PathBuf> {
        match self.inner.registry.lock() {
            Ok(registry) => registry
                .apps
                .iter()
                .map(|(id, app)| (id.clone(), app.path.clone()))
                .collect(),
            Err(_) => BTreeMap::new(),
        }
    }

    /// Builds the plan for one app from the catalog and starts it on its own thread.
    pub fn start(&self, app: &AppEntry, platform: Option<Platform>) -> Result<(), String> {
        let Some(platform) = platform else {
            return Err("this build does not know which platform it is for".to_string());
        };
        let Some(download) = app.download_for(platform) else {
            return Err(format!("{} has no files for {}", app.id, platform.key()));
        };
        let tag = if download.tag.is_empty() { app.tag.clone() } else { download.tag.clone() };
        if tag.is_empty() || download.asset.is_empty() {
            return Err(format!("{} has no release to download", app.id));
        }
        let plan = InstallPlan {
            app_id: app.id.clone(),
            version: if download.version.is_empty() {
                app.version.clone()
            } else {
                download.version.clone()
            },
            // Most apps are published in the Hub's own releases; one that lives in its own
            // repository says so in its catalog entry.
            url: format!(
                "https://github.com/{}/releases/download/{tag}/{}",
                download.repo(REPO),
                download.asset
            ),
            sha256: download.sha256.clone(),
            asset_name: download.asset.clone(),
        };

        {
            let entries = self.inner.entries.lock().map_err(|_| "the install table is locked".to_string())?;
            if entries.get(&plan.app_id).map(|entry| entry.running).unwrap_or(false) {
                return Err(format!("{} is already being installed", plan.app_id));
            }
        }

        // What is on the machine now, read before anything changes: if the install replaces it,
        // this is the version the Roll back button brings back.
        let replacing = self
            .inner
            .registry
            .lock()
            .ok()
            .and_then(|registry| registry.apps.get(&plan.app_id).map(|app| app.version.clone()));

        let cancel = Arc::new(AtomicBool::new(false));
        if let Ok(mut entries) = self.inner.entries.lock() {
            entries.insert(
                plan.app_id.clone(),
                Entry {
                    view: InstallView {
                        percent: 0,
                        line: "Starting".to_string(),
                        cancellable: true,
                        failed: false,
                    },
                    cancel: cancel.clone(),
                    running: true,
                },
            );
        }

        crate::logging::info(format!(
            "install: {} {} from {}",
            plan.app_id, plan.version, plan.url
        ));

        let shown_name = app.title().to_string();
        let inner = Arc::clone(&self.inner);
        std::thread::spawn(move || {
            let fetcher = HttpFetcher::new();
            let mut last = String::new();
            let mut meter = Meter::new();
            let outcome = installer::install(&plan, &inner.locations, &fetcher, &cancel, &mut |stage| {
                let speed = match &stage {
                    Stage::Downloading(progress) => meter.sample(progress.downloaded),
                    _ => 0.0,
                };
                let (line, percent, cancellable) = describe(&stage, speed);
                if line != last {
                    crate::logging::info(format!("install: {} {line}", plan.app_id));
                    last = line.clone();
                }
                if let Ok(mut entries) = inner.entries.lock() {
                    if let Some(entry) = entries.get_mut(&plan.app_id) {
                        entry.view = InstallView {
                            percent,
                            line,
                            cancellable,
                            failed: matches!(stage, Stage::Failed(_)),
                        };
                        if stage.is_finished() {
                            entry.running = false;
                        }
                    }
                }
            });

            match outcome {
                Ok(installed) => {
                    crate::logging::info(format!(
                        "install: {} landed in {}",
                        plan.app_id,
                        installed.target.display()
                    ));
                    if let Ok(mut waiting) = inner.notices.lock() {
                        waiting.push(Notice::installed(&shown_name, &plan.version));
                    }
                    if let Ok(mut registry) = inner.registry.lock() {
                        registry.record(InstalledApp {
                            id: plan.app_id.clone(),
                            version: plan.version.clone(),
                            path: installed.target.clone(),
                            // The version this one replaced, not this one: a roll back returns to
                            // it, and the page has to be able to say what it will return to.
                            previous: if installed.previous.is_some() { replacing.clone() } else { None },
                            installed_at: crate::logging::stamp(),
                        });
                        if let Err(error) = registry.save(&inner.registry_path) {
                            crate::logging::warn(format!("install: the registry was not saved ({error})"));
                        }
                    }
                }
                Err(error) => {
                    crate::logging::error(format!("install: {} failed: {error}", plan.app_id));
                    // Stopping it on purpose is not a fault, so it is not reported as one.
                    if !matches!(error, mh_engine::EngineError::Cancelled) {
                        if let Ok(mut waiting) = inner.notices.lock() {
                            waiting.push(Notice::failed(&shown_name, &error.to_string()));
                        }
                        if let Ok(mut waiting) = inner.problems.lock() {
                            waiting.push(Problem {
                                kind: "install",
                                app_id: plan.app_id.clone(),
                                detail: format!("{shown_name} {} would not install: {error}", plan.version),
                            });
                        }
                    }
                }
            }

            // The line stays on the card for a moment, then the card goes back to normal.
            std::thread::sleep(std::time::Duration::from_millis(2500));
            if let Ok(mut entries) = inner.entries.lock() {
                if let Some(entry) = entries.get(&plan.app_id) {
                    if !entry.running {
                        entries.remove(&plan.app_id);
                    }
                }
            }
        });

        Ok(())
    }
}

/// How fast the bytes are arriving, measured over the last moment rather than averaged since the
/// start: an average hides exactly the stall that makes a download look dead.
struct Meter {
    last_bytes: u64,
    last_at: Instant,
    speed: f64,
}

impl Meter {
    fn new() -> Meter {
        Meter { last_bytes: 0, last_at: Instant::now(), speed: 0.0 }
    }

    /// Bytes per second, updated at most a few times a second so the number is readable.
    fn sample(&mut self, downloaded: u64) -> f64 {
        let now = Instant::now();
        let elapsed = now.duration_since(self.last_at).as_secs_f64();
        if elapsed >= 0.4 {
            self.speed = downloaded.saturating_sub(self.last_bytes) as f64 / elapsed;
            self.last_bytes = downloaded;
            self.last_at = now;
        }
        self.speed
    }
}

/// Seconds written the way a clock writes them: 0:12, 3:40.
fn clock(seconds: u64) -> String {
    format!("{}:{:02}", seconds / 60, seconds % 60)
}

fn describe(stage: &Stage, speed: f64) -> (String, u8, bool) {
    match stage {
        Stage::Downloading(progress) => {
            let total = progress.total.map(mh_engine::human_size).unwrap_or_else(|| "?".to_string());
            let mut line = format!(
                "Downloading · {} of {}",
                mh_engine::human_size(progress.downloaded),
                total
            );
            if speed >= 1.0 {
                line.push_str(&format!(" · {}/s", mh_engine::human_size(speed as u64)));
                if let Some(total) = progress.total {
                    if total > progress.downloaded {
                        line.push_str(&format!(
                            " · {} left",
                            clock(((total - progress.downloaded) as f64 / speed).ceil() as u64)
                        ));
                    }
                }
            }
            (line, progress.percent(), true)
        }
        Stage::Checking => ("Checking the file".to_string(), 100, false),
        Stage::Unpacking => ("Unpacking".to_string(), 100, false),
        Stage::Swapping => ("Putting it in place".to_string(), 100, false),
        Stage::Done => ("Installed".to_string(), 100, false),
        Stage::Cancelled => ("Stopped".to_string(), 0, false),
        Stage::Failed(why) => (why.clone(), 0, false),
    }
}
