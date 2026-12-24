//! The MatboHub binary.
//!
//! Order matters here and it is deliberate: the log opens first, the crash hook goes in second,
//! the marker says "starting", and only then does anything else happen. If the window never
//! appears, the log says how far this run got.

// A window, not a terminal: without this Windows opens a console behind the Hub.
#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod autoreport;
mod catalog_sync;
mod crash;
mod installs;
mod tray;
mod logging;
mod settings;

use std::collections::BTreeMap;
use std::sync::{Arc, Mutex};
use std::time::Duration;

use gpui::prelude::*;
use gpui::{point, px, size, App, Bounds, TitlebarOptions, WindowBounds, WindowOptions};

use mh_core::i18n::Lang;
use mh_platform::{paths, WindowState};
use mh_engine::http::Fetcher as _;
use mh_engine::installer::Locations;
use mh_ui::{Hub, HubEvent, InstallSource, InstalledSource};

/// What the command line can change. Everything here is for testing and for CI; a person starting
/// the Hub from the Start menu or the Dock passes nothing.
#[derive(Debug, Default)]
struct Options {
    lang: Option<Lang>,
    palette: Option<String>,
    /// Quit after this many milliseconds, so a CI job can prove the window opened and then end.
    smoke_ms: Option<u64>,
    /// Open straight onto one app's page, so a CI job can photograph it.
    open_app: Option<String>,
    /// Open straight onto one of the other pages (settings, themes), for the same reason.
    open_page: Option<String>,
}

/// The newest crash file in the log folder, when the last run died rather than quit.
fn newest_crash(logs: &std::path::Path) -> Option<String> {
    let entries = std::fs::read_dir(logs).ok()?;
    let mut newest: Option<(std::time::SystemTime, std::path::PathBuf)> = None;
    for entry in entries.flatten() {
        let path = entry.path();
        let Some(name) = path.file_name().map(|name| name.to_string_lossy().to_string()) else {
            continue;
        };
        if !name.starts_with("crash-") {
            continue;
        }
        let when = entry.metadata().ok().and_then(|meta| meta.modified().ok())?;
        if newest.as_ref().map(|(seen, _)| when > *seen).unwrap_or(true) {
            newest = Some((when, path));
        }
    }
    let (_, path) = newest?;
    std::fs::read_to_string(path).ok()
}

/// Writes the report where the person can find it and, when this build carries the key, sends the
/// same thing the button sends to the log worker. Returns the path it wrote, when it wrote one.
#[allow(clippy::too_many_arguments)]
fn write_and_send(
    data: &std::path::Path,
    logs: &std::path::Path,
    table: &installs::Installs,
    install_root: &std::path::Path,
    official_root: bool,
    catalog_source: &str,
    last_report: &Arc<Mutex<Option<String>>>,
    kind: &str,
    problem: &str,
) {
    let material_installed: Vec<(String, String)> = table.installed().into_iter().collect();
    let today = logs.join(format!("hub-{}.log", logging::today()));
    let tail = mh_platform::report::tail(&today, 400);
    let crash = newest_crash(logs);
    let facts = mh_platform::hardware::facts();
    let material = mh_platform::report::Material {
        version: mh_core::APP_VERSION,
        facts,
        os: mh_platform::os_name(),
        install_root,
        official_root,
        catalog_source,
        installed: &material_installed,
        log_tail: &tail,
        crash: crash.as_deref(),
        problem: if problem.is_empty() { None } else { Some(problem) },
        kind,
    };
    let text = mh_platform::report::render(&material);
    match mh_platform::report::write(data, &text) {
        Ok(path) => {
            logging::info(format!("report: written to {}", path.display()));
            if let Ok(mut slot) = last_report.lock() {
                *slot = Some(path.display().to_string());
            }
        }
        Err(error) => logging::error(format!("report: could not be written ({error})")),
    }
    // The same destination the WebView build used: the log worker, which files the report as an
    // issue. A build made without the key does not send, so a developer build posts nothing.
    match mh_platform::report::report_key() {
        Some(key) => {
            let body = mh_platform::report::payload(&material).to_string();
            let url = "https://matbo-hub-logs.magdy-matbouly.workers.dev";
            match mh_engine::http::post_json(url, &[("x-report-key", key)], &body) {
                Ok(202 | 200) => logging::info("report: sent to the log worker"),
                Ok(code) => logging::warn(format!("report: the worker answered {code}")),
                Err(error) => logging::warn(format!("report: the send failed ({error})")),
            }
        }
        None => logging::info("report: this build carries no report key, so it stays on this machine"),
    }
}

fn parse_options() -> Options {    let mut options = Options::default();
    let mut args = std::env::args().skip(1);
    while let Some(arg) = args.next() {
        match arg.as_str() {
            "--lang" => options.lang = args.next().as_deref().and_then(Lang::parse),
            "--palette" => options.palette = args.next(),
            "--smoke" => options.smoke_ms = args.next().and_then(|value| value.parse().ok()),
            "--open-app" => options.open_app = args.next(),
            "--open-page" => options.open_page = args.next(),
            other => logging::warn(format!("ignoring an argument it does not know: {other}")),
        }
    }
    options
}

fn main() {
    // Before anything can fail: one line to the system's temporary folder, which needs no
    // permission and no existing folder. If the Hub never reaches its own log, this is where the
    // start is still written down.
    logging::trace_to_tmp("1 start");
    let data = paths::data_dir();
    let logs = paths::log_dir();
    logging::trace_to_tmp(&format!("2 data {} logs {}", data.display(), logs.display()));
    let _ = logging::init(&logs);
    logging::trace_to_tmp("3 log opened");
    crash::install(logs.clone());
    let unfinished = crash::note_start(&logs);
    // A panic has to leave a line behind: a window that stops drawing and says nothing is the
    // hardest kind of bug to hear about.
    let previous_hook = std::panic::take_hook();
    std::panic::set_hook(Box::new(move |info| {
        logging::error(format!("panic: {info}"));
        previous_hook(info);
    }));

    logging::info(format!(
        "MatboHub {} starting on {} {}",
        mh_core::APP_VERSION,
        std::env::consts::OS,
        std::env::consts::ARCH
    ));
    if unfinished {
        logging::warn("the previous run never finished starting: something stopped it early");
    }
    logging::info(format!(
        "paths: program {}, data {}, logs {}",
        std::env::current_exe()
            .map(|path| path.display().to_string())
            .unwrap_or_else(|_| "unknown".to_string()),
        paths::data_dir().display(),
        logs.display()
    ));

    logging::trace_to_tmp("4 settings next");
    let options = parse_options();
    let mut settings = settings::Settings::load(&paths::settings_file());
    if let Some(lang) = options.lang {
        settings.set_lang(lang);
    }
    if let Some(palette) = options.palette.clone() {
        settings.palette = palette;
    }

    let (catalog, source) = catalog_sync::best_available(&data);
    // A list the Hub could not check is still shown, with one quiet line saying so: the apps are
    // all there, they may simply be a few days behind.
    let catalog_note: Option<&'static str> = match source {
        "the copy inside the app" => Some("catalog_old_builtin"),
        "the copy on disk, unsigned" => Some("catalog_old_unsigned"),
        _ => None,
    };
    // One copy of the catalog that the refresh thread can replace and the window can read.
    let live_catalog = std::sync::Arc::new(std::sync::Mutex::new(catalog.clone()));
    let last_report: std::sync::Arc<std::sync::Mutex<Option<String>>> =
        std::sync::Arc::new(std::sync::Mutex::new(None));
    logging::info(format!("catalog: {} apps from {source}", catalog.apps.len()));

    let registry = mh_engine::state::Registry::load(&data.join("installed.json"));
    let installed: BTreeMap<String, String> = registry
        .apps
        .iter()
        .map(|(id, app)| (id.clone(), app.version.clone()))
        .collect();
    logging::info(format!("registry: {} apps installed", installed.len()));

    // A machine that has never opened the Hub gets the window in the middle of the screen, not in
    // the corner: the default rectangle is at (0,0), which every screen counts as on screen.
    let window_state_file = paths::window_state_file();
    let first_run = !window_state_file.exists();
    let window_state = if window_state_file.exists() {
        WindowState::load(&window_state_file)
    } else {
        WindowState::default()
    };
    logging::info(format!(
        "window: {}x{} at {},{}",
        window_state.width, window_state.height, window_state.x, window_state.y
    ));

    // Where apps live, and the table the window reads while an install runs.
    let (install_root, official_root) = paths::install_root();
    if official_root {
        logging::info(format!(
            "install root: {} (the same one the current build uses)",
            install_root.display()
        ));
    } else {
        logging::warn(format!(
            "install root: {} (the shared one is not writable without the helper, so apps go in the Hub's own folder)",
            install_root.display()
        ));
    }
    let locations = Locations {
        root: install_root.clone(),
        downloads: data.join("downloads"),
        // Beside the apps on purpose: the swap is a rename, and a rename cannot cross a volume.
        staging: install_root.join(".staging"),
    };
    let installs = installs::Installs::new(locations, data.join("installed.json"), registry);
    logging::info(format!("installed: {} apps", installs.installed().len()));

    // First run, and every run after it: any of our apps that was on this machine before the Hub
    // is moved aside, but only once the Hub's own copy of it is installed and working. Nothing is
    // deleted and no app's data is touched. Off the Mac this does nothing yet.
    {
        let mut working: BTreeMap<String, bool> = BTreeMap::new();
        // The Hub replaces itself by running, so it counts as installed wherever it is.
        working.insert("matbo-hub".to_string(), true);
        for (id, path) in installs.installed_paths() {
            working.insert(id, path.exists());
        }
        mh_platform::legacy::first_run(
            &working,
            &mh_platform::legacy::running_bundle(),
            &data,
            |line| logging::info(line),
        );
    }

    // An older Hub on this machine is found and named, never removed: taking a program off the
    // machine is the owner's decision, and the log is where he can read where it is.
    #[cfg(target_os = "windows")]
    if let Some(local) = std::env::var_os("LOCALAPPDATA") {
        let folders = mh_platform::legacy::windows_folders(
            std::path::Path::new(&local),
            std::path::Path::new("C:\\Program Files"),
        );
        let running = std::env::current_exe().unwrap_or_default();
        match mh_platform::legacy::old_windows_install(&folders, &running) {
            Some(old) => logging::info(format!(
                "legacy: an older Hub is here at {} and was left alone",
                old.display()
            )),
            None => logging::info("legacy: no older Hub on this machine"),
        }
    }

    let lang = settings.lang();
    let palette = settings.palette();
    // The page and the scroll position to come back to.
    let ui_scale = settings.ui_scale();
    let accent = settings.accent();
    let accent_on = settings.accent_on;
    let motion_on = settings.motion;
    let auto_report_on = settings.auto_report;
    let beta_on = settings.beta();
    // Whether the palette is the system's to choose, or the person's.
    let follow_system = settings.follow_system;
    let restore_app = settings.last_app.clone();
    let restore_scroll = settings.scroll;
    let settings_path = paths::settings_file();
    let shared_settings = Arc::new(Mutex::new(settings));
    let installs_for_view = installs.clone();
    let installs_for_handler = installs.clone();
    let catalog_for_handler = catalog.clone();
    let platform_for_handler = mh_core::platform::Platform::current();
    let smoke_ms = options.smoke_ms;
    let open_app = options.open_app.clone();
    let open_page = options.open_page.clone();
    let data_for_thread = data.clone();
    let data_for_handler = data.clone();
    let live_catalog_for_handler = live_catalog.clone();
    let last_report_for_handler = last_report.clone();
    let logs_for_handler = logs.clone();
    let install_root_for_handler = install_root.clone();
    let official_root_for_handler = official_root;
    let catalog_source_for_handler = source;
    let logs_for_ui = logs.clone();

    gpui_platform::application().run(move |cx: &mut App| {
        // Windows will not show a notification from a program it cannot name, and the Mac wants
        // the same identity the bundle carries.
        cx.set_app_identity("com.magdy.matbohub", mh_core::APP_NAME);
        logging::trace_to_tmp("5 fonts next");
        match mh_ui::fonts::register(cx) {
            Ok(()) => logging::info("fonts: Inter and IBM Plex Sans Arabic are loaded"),
            Err(error) => logging::warn(format!("fonts: {error}; the system fonts will be used")),
        }
        // The names the system really has, not the names the code asked for: a family that is
        // missing draws nothing at all, and this is the line that says so.
        let names = cx.text_system().all_font_names();
        let ours: Vec<&String> = names
            .iter()
            .filter(|name| {
                let lower = name.to_lowercase();
                lower.contains("inter") || lower.contains("plex")
            })
            .collect();
        logging::info(format!(
            "fonts: {} families on this machine; ours: {:?}",
            names.len(),
            ours
        ));

        // The Builder's projects and the build running now, shared with the thread that builds.
        // The page asks this once per frame, so a line written by the build shows up as it comes.
        let builder_cell: Arc<Mutex<(Vec<mh_core::builder::Project>, Option<mh_core::builder::Live>)>> =
            Arc::new(Mutex::new((Vec::new(), None)));
        {
            let root = paths::data_dir().join("builder");
            let _ = std::fs::create_dir_all(&root);
            let projects = mh_engine::builder::projects_from(&root);
            if let Ok(mut held) = builder_cell.lock() {
                held.0 = projects;
            }
        }
        let builder_source: mh_ui::BuilderSource = {
            let cell = builder_cell.clone();
            Arc::new(move || cell.lock().map(|held| held.clone()).unwrap_or_default())
        };

        let builder_cancel = Arc::new(std::sync::atomic::AtomicBool::new(false));
        let builder_for_handler = builder_cell.clone();
        let cancel_for_handler = builder_cancel.clone();

        // The report: written where the person can find it and sent to the log worker when this
        // build carries the key. The button always sends. A report the Hub sends by itself asks
        // the ledger first, so a broken release cannot turn into a flood.
        let report_now: Arc<dyn Fn(&str, &str, bool) + Send + Sync> = {
            let data = data_for_handler.clone();
            let logs = logs_for_handler.clone();
            let installs = installs_for_handler.clone();
            let install_root = install_root_for_handler.clone();
            let official_root = official_root_for_handler;
            let catalog_source = catalog_source_for_handler;
            let last_report = last_report_for_handler.clone();
            let shared = shared_settings.clone();
            let ledger_path = autoreport::ledger_path(&data);
            Arc::new(move |kind: &str, problem: &str, by_itself: bool| {
                let send = |kind: &str, problem: &str| {
                    write_and_send(
                        &data,
                        &logs,
                        &installs,
                        &install_root,
                        official_root,
                        catalog_source,
                        &last_report,
                        kind,
                        problem,
                    );
                };
                if !by_itself {
                    send(kind, problem);
                    return;
                }
                let allowed = shared.lock().map(|settings| settings.auto_report).unwrap_or(false);
                if !allowed {
                    logging::info("report: switched off in the settings, so nothing goes by itself");
                    return;
                }
                let today = logging::today();
                let mut ledger = autoreport::load(&ledger_path);
                if problem.is_empty() {
                    // A later start: what could not go last time gets its turn now, once.
                    let waiting = ledger.take_pending();
                    autoreport::save(&ledger_path, &ledger);
                    for item in waiting {
                        let key = autoreport::key(&item.kind, mh_core::HUB_ID, &item.summary);
                        if ledger.consider(&today, &key, &item.kind, &item.summary)
                            == mh_core::autoreport::Verdict::SendNow
                        {
                            send(&item.kind, &item.summary);
                            ledger.sent(&today, &key);
                        }
                        autoreport::save(&ledger_path, &ledger);
                    }
                    return;
                }
                let key = autoreport::key(kind, mh_core::HUB_ID, problem);
                match ledger.consider(&today, &key, kind, problem) {
                    mh_core::autoreport::Verdict::SendNow => {}
                    mh_core::autoreport::Verdict::Keep => {
                        logging::info(format!("report: kept for a later start ({problem})"));
                        autoreport::save(&ledger_path, &ledger);
                        return;
                    }
                    mh_core::autoreport::Verdict::AlreadySent => {
                        logging::info(format!("report: this one was reported already ({problem})"));
                        return;
                    }
                }
                send(kind, problem);
                ledger.sent(&today, &key);
                autoreport::save(&ledger_path, &ledger);
            })
        };
        let report_for_handler = report_now.clone();
        let handler = {
            let shared = shared_settings.clone();
            let path = settings_path.clone();
            Arc::new(move |event: HubEvent| {
                logging::info(format!("event: {event:?}"));
                match &event {
                    HubEvent::Install(id) => {
                        let found = catalog_for_handler
                            .apps
                            .iter()
                            .find(|app| &app.id == id)
                            .cloned();
                        match found {
                            Some(app) => {
                                if let Err(error) =
                                    installs_for_handler.start(&app, platform_for_handler)
                                {
                                    logging::error(format!("install: {error}"));
                                }
                            }
                            None => logging::error(format!("install: no app called {id}")),
                        }
                    }
                    HubEvent::OpenApp(id) => {
                        if let Ok(mut settings) = shared.lock() {
                            settings.last_app = Some(id.clone());
                            let _ = settings.save(&path);
                        }
                    }
                    HubEvent::Back => {
                        if let Ok(mut settings) = shared.lock() {
                            settings.last_app = None;
                            settings.scroll = 0.0;
                            let _ = settings.save(&path);
                        }
                    }
                    HubEvent::Report => {
                        report_for_handler("", "", false);
                    }
                    HubEvent::CheckForUpdates => {
                        logging::info("catalog: checking now, because the person asked");
                        catalog_sync::check_now(data_for_handler.clone(), live_catalog_for_handler.clone());
                    }
                    HubEvent::RollBack(id) => {
                        if let Err(error) = installs_for_handler.roll_back(id) {
                            logging::error(format!("roll back: {error}"));
                        }
                    }
                    HubEvent::CancelInstall(id) => {
                        logging::info(format!("install: stopping {id}"));
                        installs_for_handler.cancel(id);
                    }
                    _ => {}
                }
                if let HubEvent::Accent(text) = &event {
                    if let Ok(mut settings) = shared.lock() {
                        settings.set_accent(text);
                        let _ = settings.save(&path);
                    }
                }
                if let HubEvent::AccentOn(on) = &event {
                    if let Ok(mut settings) = shared.lock() {
                        settings.accent_on = *on;
                        let _ = settings.save(&path);
                    }
                }
                if let HubEvent::Motion(on) = &event {
                    if let Ok(mut settings) = shared.lock() {
                        settings.set_motion(*on);
                        let _ = settings.save(&path);
                    }
                }
                if let HubEvent::Channel(on) = &event {
                    if let Ok(mut settings) = shared.lock() {
                        settings.set_beta(*on);
                        if let Err(error) = settings.save(&path) {
                            logging::warn(format!("settings: the channel was not saved ({error})"));
                        }
                    }
                }
                if let HubEvent::AutoReport(on) = &event {
                    if let Ok(mut settings) = shared.lock() {
                        settings.set_auto_report(*on);
                        if let Err(error) = settings.save(&path) {
                            logging::warn(format!("settings: the report switch was not saved ({error})"));
                        }
                    }
                }
                if let HubEvent::Palette(id) = &event {
                    if let Ok(mut settings) = shared.lock() {
                        settings.set_palette(id);
                        // Picking a palette by hand is a decision: the system stops choosing it.
                        settings.follow_system = false;
                        if let Err(error) = settings.save(&path) {
                            logging::warn(format!("settings: the palette was not saved ({error})"));
                        }
                    }
                }
                if let HubEvent::UiScale(percent) = &event {
                    if let Ok(mut settings) = shared.lock() {
                        settings.set_ui_scale(*percent);
                        if let Err(error) = settings.save(&path) {
                            logging::warn(format!("settings: the interface size was not saved ({error})"));
                        }
                    }
                }
                if let HubEvent::AddProject(folder) = &event {
                    let root = paths::data_dir().join("builder");
                    match mh_engine::builder::add_project(&root, folder) {
                        Ok(()) => {
                            logging::info(format!("builder: added {}", folder.display()));
                            let projects = mh_engine::builder::projects_from(&root);
                            if let Ok(mut held) = builder_for_handler.lock() {
                                held.0 = projects;
                            }
                        }
                        Err(fault) => {
                            logging::warn(format!("builder: {} was not added ({fault})", folder.display()));
                        }
                    }
                }
                if let HubEvent::UpdateHub = &event {
                    let catalog = catalog_for_handler.clone();
                    let Some(platform) = platform_for_handler else {
                        logging::warn("update: this build does not know which machine it is for");
                        return;
                    };
                    std::thread::spawn(move || {
                        let entry = catalog
                            .hub_update(platform, mh_core::APP_VERSION)
                            .cloned();
                        let Some(entry) = entry else {
                            logging::warn("update: the catalog carries no newer Hub");
                            return;
                        };
                        let Some(download) = entry.download_for(platform).cloned() else {
                            logging::warn(format!("update: {} has no files for this machine", entry.version));
                            return;
                        };
                        let work = paths::data_dir().join("update");
                        let archive = mh_engine::self_update::archive_path(&work, &entry.version);
                        let cancel = std::sync::atomic::AtomicBool::new(false);
                        let fetcher = mh_engine::http::HttpFetcher::new();
                        logging::info(format!("update: downloading the Hub {}", entry.version));
                        let tag = if download.tag.is_empty() {
                            entry.tag.clone()
                        } else {
                            download.tag.clone()
                        };
                        let url = format!(
                            "https://github.com/{}/releases/download/{tag}/{}",
                            download.repo(crate::installs::REPO),
                            download.asset
                        );
                        if let Err(error) = mh_engine::download::download(
                            &fetcher,
                            &url,
                            &archive,
                            &download.sha256,
                            &cancel,
                            |_| {},
                        ) {
                            logging::error(format!("update: the download failed ({error})"));
                            return;
                        }
                        let staged = match mh_engine::self_update::stage(
                            &archive,
                            &work,
                            &entry.version,
                            // The program inside the archive: the exe on Windows, the bundle on a Mac.
                            if cfg!(windows) { "matbohub.exe" } else { "MatboHub" },
                        ) {
                            Ok(staged) => staged,
                            Err(error) => {
                                logging::error(format!("update: {error}"));
                                return;
                            }
                        };
                        // What gets replaced: this build, wherever it is running from.
                        let current = std::env::current_exe().unwrap_or_else(|_| staged.relaunch.clone());
                        let swap = mh_platform::self_update::Swap {
                            target: current,
                            staged: staged.replacing,
                            relaunch: staged.relaunch,
                        };
                        let script = match swap.write() {
                            Ok(path) => path,
                            Err(error) => {
                                logging::error(format!("update: the swap could not be written ({error})"));
                                return;
                            }
                        };
                        logging::info(format!("update: ready, handing over to {}", script.display()));
                        let (program, args) = swap.command();
                        match std::process::Command::new(program).args(args).spawn() {
                            Ok(_) => {
                                logging::info("update: the Hub is closing so it can be replaced");
                                std::process::exit(0);
                            }
                            Err(error) => {
                                logging::error(format!("update: the swap could not start ({error})"))
                            }
                        }
                    });
                }
                if let HubEvent::OpenPath(path) = &event {
                    // The machine opens it: a log is a text file, and the person already has a
                    // program they read text files with.
                    let opened = if cfg!(windows) {
                        std::process::Command::new("cmd")
                            .arg("/C")
                            .arg("start")
                            .arg("")
                            .arg(path)
                            .spawn()
                    } else {
                        std::process::Command::new("open").arg(path).spawn()
                    };
                    match opened {
                        Ok(_) => logging::info(format!("opened {}", path.display())),
                        Err(error) => {
                            logging::warn(format!("could not open {} ({error})", path.display()))
                        }
                    }
                }
                if let HubEvent::CancelBuild = &event {
                    cancel_for_handler.store(true, std::sync::atomic::Ordering::Relaxed);
                    logging::info("builder: the running build was asked to stop");
                }
                if let HubEvent::BuildProject(id) = &event {
                    let id = id.clone();
                    let cancel = cancel_for_handler.clone();
                    cancel.store(false, std::sync::atomic::Ordering::Relaxed);
                    let cell = builder_for_handler.clone();
                    std::thread::spawn(move || {
                        // The project's folder comes from the list the page is showing, so the
                        // build is of the thing the person pressed, not of a name that looks like it.
                        let folder = cell
                            .lock()
                            .ok()
                            .and_then(|held| held.0.iter().find(|p| p.id == id).map(|p| p.folder.clone()));
                        let Some(folder) = folder else {
                            logging::warn(format!("builder: no project called {id}"));
                            return;
                        };
                        let manifest_path = folder.join("hubbuild.json");
                        let manifest = match std::fs::read_to_string(&manifest_path)
                            .map_err(|e| e.to_string())
                            .and_then(|text| mh_core::builder::Manifest::parse(&text))
                        {
                            Ok(manifest) => manifest,
                            Err(fault) => {
                                logging::warn(format!("builder: {} cannot be built ({fault})", folder.display()));
                                if let Ok(mut held) = cell.lock() {
                                    if let Some(row) = held.0.iter_mut().find(|p| p.id == id) {
                                        row.status = mh_core::builder::Status::Failed;
                                        row.message = Some(fault);
                                    }
                                }
                                return;
                            }
                        };
                        logging::info(format!("builder: building {} from {}", manifest.name, folder.display()));
                        let (built, live) = mh_engine::builder::build_until_cancelled(
                            &folder,
                            &manifest,
                            &cancel,
                            &mut |line| {
                                if let Ok(mut held) = cell.lock() {
                                    if let Some(running) = held.1.as_mut() {
                                        running.line(line);
                                    }
                                }
                            },
                            &mut |live| {
                                if let Ok(mut held) = cell.lock() {
                                    held.1 = Some(live.clone());
                                }
                            },
                        );
                        if let Ok(mut held) = cell.lock() {
                            held.1 = Some(live);
                            if let Some(row) = held.0.iter_mut().find(|p| p.id == id) {
                                row.status = if built.ok {
                                    mh_core::builder::Status::Built
                                } else {
                                    mh_core::builder::Status::Failed
                                };
                                row.message = built.message.clone();
                                row.built_at = if built.ok {
                                    Some(
                                        std::time::SystemTime::now()
                                            .duration_since(std::time::UNIX_EPOCH)
                                            .map(|d| d.as_secs() as i64)
                                            .unwrap_or(0),
                                    )
                                } else {
                                    row.built_at
                                };
                                row.log_path = built.log_path.clone();
                            }
                        }
                        logging::info(format!("builder: {} finished, ok = {}", manifest.name, built.ok));
                    });
                }
                if let HubEvent::Language(lang) = &event {
                    if let Ok(mut settings) = shared.lock() {
                        settings.set_lang(*lang);
                        if let Err(error) = settings.save(&path) {
                            logging::warn(format!("settings: could not be saved ({error})"));
                        }
                    }
                }
            })
        };

        // An app's screenshots are pictures on the internet, so they are fetched once, in the
        // background, and kept in memory: the page draws them as soon as they are there.
        let shots_cell: Arc<Mutex<std::collections::HashMap<String, Vec<u8>>>> =
            Arc::new(Mutex::new(std::collections::HashMap::new()));
        {
            let cell = shots_cell.clone();
            let catalog = live_catalog.clone();
            std::thread::spawn(move || {
                let urls: Vec<String> = catalog
                    .lock()
                    .map(|catalog| {
                        catalog
                            .apps
                            .iter()
                            .flat_map(|app| app.screenshots.iter().cloned())
                            .collect()
                    })
                    .unwrap_or_default();
                if urls.is_empty() {
                    return;
                }
                let fetcher = mh_engine::http::HttpFetcher::new();
                for url in urls {
                    match fetcher.get(&url) {
                        Ok(reply) => {
                            if let Ok(mut held) = cell.lock() {
                                held.insert(url.clone(), reply.bytes);
                            }
                        }
                        Err(error) => logging::warn(format!("screenshots: {url} did not arrive ({error})")),
                    }
                }
                logging::info("screenshots: ready");
            });
        }
        let screenshot_source: mh_ui::ScreenshotSource = {
            let cell = shots_cell.clone();
            Arc::new(move |url: &str| cell.lock().ok().and_then(|held| held.get(url).cloned()))
        };

        let catalog_for_view = catalog.clone();
        let ui_scale_for_view = ui_scale;
        let accent_for_view = accent;
        let installed_for_view = installed.clone();
        let report_source: mh_ui::ReportSource = {
            let cell = last_report.clone();
            Arc::new(move || cell.lock().ok().and_then(|path| path.clone()))
        };
        let catalog_source: mh_ui::CatalogSource = {
            let cell = live_catalog.clone();
            Arc::new(move || cell.lock().ok().map(|catalog| catalog.clone()))
        };
        let notice_source: mh_ui::NoticeSource = {
            let table = installs_for_view.clone();
            Arc::new(move || table.take_notices())
        };
        let previous_source: InstalledSource = {
            let table = installs_for_view.clone();
            Arc::new(move || table.previous_versions())
        };
        let install_source: InstallSource = {
            let table = installs_for_view.clone();
            Arc::new(move |id: &str| table.view(id))
        };
        let installed_source: InstalledSource = {
            let table = installs_for_view.clone();
            Arc::new(move || table.installed())
        };
        let hub = cx.new(move |cx| {
            let mut hub = Hub::new(cx);
            // The families this machine really has, so a missing font cannot leave the window
            // full of nothing.
            let available = cx.text_system().all_font_names();
            hub.set_font_families(
                mh_ui::fonts::resolve(&available, Lang::En),
                mh_ui::fonts::resolve(&available, Lang::Ar),
            );
            hub.set_catalog(catalog_for_view);
            hub.set_installed(installed_for_view);
            hub = hub.with_installs(install_source);
            hub = hub.with_installed_source(installed_source);
            hub = hub.with_previous_source(previous_source);
            hub = hub.with_notice_source(notice_source);
            hub = hub.with_catalog_source(catalog_source);
            hub = hub.with_report_source(report_source);
            hub = hub.with_builder_source(builder_source);
            hub = hub.with_screenshot_source(screenshot_source);
            hub.set_language(lang);
            hub.set_palette(palette);
            hub.set_ui_scale(ui_scale_for_view);
            hub.set_accent(accent_for_view);
            hub.set_accent_on(accent_on);
            hub.set_motion(motion_on);
            hub.set_auto_report(auto_report_on);
            hub.set_show_prerelease(beta_on);
            hub.set_catalog_note(catalog_note);
            hub = hub.with_restored_scroll(restore_scroll);
            if let Some(app_id) = restore_app.clone() {
                if hub.has_app(&app_id) {
                    logging::info(format!("window: back on the {app_id} page"));
                    hub.show_app(&app_id);
                }
            }
            hub.with_handler(handler)
        });

        // A remembered window is a guess until it is checked against the screens that are here
        // now: a laptop that was on a 4K monitor yesterday has a smaller screen today, and a
        // window that opens half off it is one the person has to fix by hand.
        let displays: Vec<mh_platform::DisplayInfo> = cx
            .displays()
            .iter()
            .map(|display| {
                let full = display.bounds();
                let visible = display.visible_bounds();
                mh_platform::DisplayInfo {
                    id: 0,
                    bounds: mh_platform::Rect::new(
                        f32::from(full.origin.x),
                        f32::from(full.origin.y),
                        f32::from(full.size.width),
                        f32::from(full.size.height),
                    ),
                    visible: mh_platform::Rect::new(
                        f32::from(visible.origin.x),
                        f32::from(visible.origin.y),
                        f32::from(visible.size.width),
                        f32::from(visible.size.height),
                    ),
                    scale: 1.0,
                }
            })
            .collect();
        // A first run has nothing remembered, and the default rectangle sits at (0,0), which every
        // screen counts as on screen. So a first run is placed in the middle instead.
        let fitted = if first_run {
            let first = mh_platform::displays::first_window(&displays);
            first.resolved(&displays)
        } else {
            window_state.resolved(&displays)
        };
        logging::info(format!(
            "window: opening at {}x{} with {} screen(s)",
            fitted.w,
            fitted.h,
            displays.len()
        ));
        let bounds = Bounds::new(point(px(fitted.x), px(fitted.y)), size(px(fitted.w), px(fitted.h)));
        let window_options = WindowOptions {
            window_bounds: Some(WindowBounds::Windowed(bounds)),
            titlebar: Some(TitlebarOptions {
                title: Some(mh_core::APP_NAME.into()),
                appears_transparent: false,
                traffic_light_position: None,
            }),
            window_min_size: Some(size(px(760.0), px(560.0))),
            app_id: Some(mh_core::APP_NAME.to_string()),
            ..Default::default()
        };

        // A second handle to the same view, so a launch can start on an app's page and so the
        // scroll position can be read on the way out.
        let handle = hub.clone();
        let handle_for_quit = hub.clone();
        logging::trace_to_tmp("6 window next");
        let appearance_hub = hub.clone();
        cx.open_window(window_options, move |window, cx| {
            // The system's light or dark setting, unless the person has picked a palette of their
            // own: a choice they made is not overridden on the next start.
            if follow_system {
                let dark = window.appearance() == gpui::WindowAppearance::Dark;
                appearance_hub.update(cx, |hub, cx| {
                    hub.set_palette(if dark {
                        mh_core::theme::Palette::Matbo
                    } else {
                        mh_core::theme::Palette::Paper
                    });
                    cx.notify();
                });
            }
            hub
        })
            .detach_and_log_err(cx);
        logging::trace_to_tmp("7 window opened");
        cx.activate(true);
        logging::info("window: the app asked to come to the front");
        // Three seconds later: how many frames were drawn, and how big the window thinks it is.
        std::thread::spawn(move || {
            std::thread::sleep(Duration::from_secs(3));
            logging::info(format!(
                "draw: {} frames so far",
                mh_ui::frames_drawn()
            ));
            match mh_ui::frame_report() {
                Some(report) => logging::info(format!("frames: {report}")),
                None => logging::info("frames: too few to measure yet".to_string()),
            }
            // Asked from this thread, not from the window's: on a Mac making the device from
            // inside the window's own update brought the app down.
            logging::info(format!(
                "metal: {}",
                mh_platform::hardware::metal_device().unwrap_or_else(|| "no device".to_string())
            ));
            logging::trace_to_tmp(&format!("8 frames {}", mh_ui::frames_drawn()));
        });
        if let Some(page) = open_page {
            logging::info(format!("window: opening on the {page} page"));
            handle.update(cx, |hub, cx| {
                hub.show_page(&page);
                cx.notify();
            });
        }
        if let Some(app_id) = open_app {
            logging::info(format!("window: opening on the {app_id} page"));
            handle.update(cx, |hub, cx| {
                hub.show_app(&app_id);
                cx.notify();
            });
        }
        // Where the page was is written down on the way out, not while scrolling: a file write
        // per frame would be a silly way to spend a disk.
        {
            let handle = handle_for_quit.clone();
            let shared = shared_settings.clone();
            let path = settings_path.clone();
            cx.on_app_quit(move |cx| {
                let offset = handle.read_with(cx, |hub, _| hub.scroll_offset());
                if let Ok(mut settings) = shared.lock() {
                    settings.scroll = offset;
                    let _ = settings.save(&path);
                }
                async {}
            })
            .detach();
        }
        // The tray is created here, on the main thread, because that is where both systems
        // require it. Failing to create one is logged and otherwise ignored.
        logging::trace_to_tmp("9 tray next");
        match mh_ui::assets::icon("matbo-hub") {
            Some(png) => match tray::start(png) {
                Ok(()) => {
                    let waiting = catalog
                        .apps
                        .iter()
                        .filter(|app| {
                            installed
                                .get(&app.id)
                                .map(|version| app.has_update(version, platform_for_handler))
                                .unwrap_or(false)
                        })
                        .count();
                    tray::set_updates(waiting);
                    logging::info(format!("tray: icon is up, {waiting} updates waiting"));
                    logging::trace_to_tmp("10 tray up");
                }
                Err(error) => logging::warn(format!("tray: no icon on this machine ({error})")),
            },
            None => logging::warn("tray: the icon is missing from the build"),
        }

        cx.activate(true);
        crash::note_running(&logs_for_ui);
        logging::info("window: open");

        // What failed while there was no window to say it in: a run that died, a run that never
        // opened, and anything that was kept because that day's allowance was used up. The ledger
        // decides, so this cannot become a flood, and the switch in the settings can stop it.
        {
            let report = report_now.clone();
            let logs = logs_for_ui.clone();
            std::thread::spawn(move || {
                if let Some(crash) = newest_crash(&logs) {
                    let first = crash
                        .lines()
                        .map(str::trim)
                        .find(|line| !line.is_empty() && !line.starts_with("MatboHub "))
                        .unwrap_or("the last run did not quit");
                    report("crash", first, true);
                }
                if unfinished {
                    report("startup", "the last run never opened its window", true);
                }
                // An empty problem means: give what was kept for a later start its turn.
                report("", "", true);
            });
        }

        // A failed install is reported as it happens, while the window is up: the card says the
        // line, and the ledger decides whether the same line also goes to the worker.
        {
            let table = installs_for_view.clone();
            let report = report_now.clone();
            std::thread::spawn(move || loop {
                std::thread::sleep(Duration::from_secs(5));
                for problem in table.take_problems() {
                    report(problem.kind, &problem.detail, true);
                }
            });
        }

        catalog_sync::refresh_in_background(data_for_thread, live_catalog.clone());

        if let Some(milliseconds) = smoke_ms {
            std::thread::spawn(move || {
                std::thread::sleep(Duration::from_millis(milliseconds));
                logging::info("smoke: the window stayed open, quitting");
                std::process::exit(0);
            });
        }
    });
}
