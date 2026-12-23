//! The Hub's window: the rail, the toolbar, the billboard, the cards, and the motion.
//!
//! Everything visual is here and nowhere else. The measurements come from `mh_core::layout`, the
//! timings from `mh_core::motion`, the colours from `mh_core::theme` and the words from
//! `mh_core::i18n`, so the same numbers describe the page on both platforms and a change to one of
//! them changes the window instead of drifting away from it.

use std::collections::{BTreeMap, HashMap};
use std::sync::Arc;
use std::time::Duration;

use gpui::prelude::*;
use gpui::{
    div, img, linear_color_stop, linear_gradient, px, Animation, AnimationExt, AnyElement, Context,
    ElementId, FontWeight, Image, ImageFormat, ImageSource, IntoElement, ObjectFit, Render,
    SharedString, Window,
};

use mh_core::catalog::{AppEntry, Catalog};
use mh_core::i18n::{Lang, Strings};
use mh_core::layout::Metrics;
use mh_core::motion;
use mh_core::platform::Platform;
use mh_core::theme::{Palette, Rgba, Tokens};

use crate::assets;
use crate::color::to_gpui;
use crate::fonts;

/// What a card's single button offers to do.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Action {
    Install,
    Update,
    Open,
}

/// Something the window has asked the rest of the app to do. The view collects them; the app
/// drains them and acts. The window never touches the disk or the network itself.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum HubEvent {
    /// One app's page was asked for.
    OpenApp(String),
    /// Stop the install that is running for this app.
    CancelInstall(String),
    /// Back to the home page.
    Back,
    Install(String),
    Open(String),
    Navigate(&'static str),
    /// The Interface size setting moved, as a percentage.
    UiScale(u16),
    /// A different palette was chosen, by palette id.
    Palette(&'static str),
    /// An accent colour was chosen, as `#RRGGBB`.
    Accent(String),
    /// The accent switch was turned on or off.
    AccentOn(bool),
    /// The animation switch was turned on or off.
    Motion(bool),
    /// The switch that lets a failure be reported by itself.
    AutoReport(bool),
    /// The channel: true shows the prerelease apps as well as the stable ones.
    Channel(bool),
    /// Put the version this one replaced back.
    RollBack(String),
    /// Write the report the person asked for.
    Report,
    CheckForUpdates,
    UpdateAll,
    Language(Lang),
    /// Build one project, by id.
    BuildProject(String),
    /// A folder the person picked for the Builder.
    AddProject(std::path::PathBuf),
    /// Open a file the Hub wrote, in whatever program this machine uses for it.
    OpenPath(std::path::PathBuf),
    /// Stop the build that is running.
    CancelBuild,
    /// Download the newer Hub and put it in place of this one.
    UpdateHub,
}

/// Which page the window is showing.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Route {
    Home,
    /// One app's own page, by catalog id.
    App(String),
    /// The settings page.
    Settings,
    /// The themes page.
    Themes,
    /// Every app in one list, without the billboard.
    Apps,
    /// What is waiting to be installed, which is what the billboard's second button opens.
    Updates,
    /// The Builder: build an app from a project folder on this machine.
    Builder,
}

/// What the window shows while an app is being installed or updated.
#[derive(Debug, Clone, PartialEq)]
pub struct InstallView {
    /// 0 to 100.
    pub percent: u8,
    /// One line under the bar, already in the page's language.
    pub line: String,
    /// Whether stopping it right now would work.
    pub cancellable: bool,
    /// True when the last attempt failed and the line says why.
    pub failed: bool,
}

/// Where the window asks how an install is doing. The engine answers; the window never runs one.
pub type InstallSource = Arc<dyn Fn(&str) -> Option<InstallView> + Send + Sync>;

/// Where the window asks which versions are on this machine now. An install that just finished
/// changes the cards without the window having to be told.
pub type InstalledSource = Arc<dyn Fn() -> BTreeMap<String, String> + Send + Sync>;
/// Where the window asks where the last report was written, so it can show the path.
pub type ReportSource = Arc<dyn Fn() -> Option<String> + Send + Sync>;
/// Where the window asks for an app's screenshots, by their catalog URL. The bytes come back
/// once the app has fetched them; until then the page draws without them.
pub type ScreenshotSource = Arc<dyn Fn(&str) -> Option<Vec<u8>> + Send + Sync>;
/// Where the window asks the Builder what it has: the projects, and the build running now.
pub type BuilderSource = Arc<
    dyn Fn() -> (Vec<mh_core::builder::Project>, Option<mh_core::builder::Live>) + Send + Sync,
>;
/// Where the window asks whether a fresher catalog has arrived while it was open.
pub type CatalogSource = Arc<dyn Fn() -> Option<Catalog> + Send + Sync>;
/// Where the window asks what the person should be told when it is not in front of them.
pub type NoticeSource = Arc<dyn Fn() -> Vec<mh_platform::notify::Notice> + Send + Sync>;

/// How many frames this window has drawn. A window that draws nothing at all and a window that
/// draws an empty page look the same to a person, and this is the number that tells them apart.
pub static FRAMES: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(0);

/// Frames drawn so far, for the log.
pub fn frames_drawn() -> u64 {
    FRAMES.load(std::sync::atomic::Ordering::Relaxed)
}

/// The gap between one drawn frame and the next, in milliseconds. The count alone cannot tell a
/// smooth window from one that drew two frames and stopped; the gaps can.
static FRAME_CLOCK: std::sync::Mutex<Option<FrameClock>> = std::sync::Mutex::new(None);

/// How many gaps are kept: a few seconds at the speed the window aims for.
const KEPT_INTERVALS: usize = 240;

struct FrameClock {
    last: std::time::Instant,
    intervals: Vec<f32>,
}

/// Writes down when this frame was drawn, next to the one before it.
fn note_frame() {
    let now = std::time::Instant::now();
    let Ok(mut clock) = FRAME_CLOCK.lock() else {
        return;
    };
    match clock.as_mut() {
        None => {
            *clock = Some(FrameClock {
                last: now,
                intervals: Vec::new(),
            })
        }
        Some(clock) => {
            let gap = now.duration_since(clock.last).as_secs_f32() * 1000.0;
            clock.last = now;
            clock.intervals.push(gap);
            if clock.intervals.len() > KEPT_INTERVALS {
                clock.intervals.remove(0);
            }
        }
    }
}

/// The gaps recorded so far, oldest first.
pub fn frame_intervals() -> Vec<f32> {
    match FRAME_CLOCK.lock() {
        Ok(clock) => clock
            .as_ref()
            .map(|clock| clock.intervals.clone())
            .unwrap_or_default(),
        Err(_) => Vec::new(),
    }
}

/// The gaps in one line: the middle one, the one nine frames in ten stay under, and the slowest.
/// `None` until there are enough frames to say anything about them.
pub fn frame_summary(intervals: &[f32]) -> Option<String> {
    if intervals.len() < 10 {
        return None;
    }
    let mut sorted: Vec<f32> = intervals.to_vec();
    sorted.sort_by(|a, b| a.partial_cmp(b).unwrap_or(std::cmp::Ordering::Equal));
    let median = sorted[sorted.len() / 2];
    let p95 = sorted[((sorted.len() * 95) / 100).min(sorted.len() - 1)];
    let slowest = sorted[sorted.len() - 1];
    Some(format!(
        "median {median:.1} ms · p95 {p95:.1} ms · slowest {slowest:.1} ms"
    ))
}

/// What the log writes about the frames: how many, and how evenly they came.
pub fn frame_report() -> Option<String> {
    let summary = frame_summary(&frame_intervals())?;
    Some(format!("frames {} · {summary}", frames_drawn()))
}

/// The Hub's one window.
pub struct Hub {
    /// Installs in flight, by app id.
    installs: Option<InstallSource>,
    /// What is on the machine right now, asked once per frame.
    installed_source: Option<InstalledSource>,
    /// The page's scroll position, so closing and reopening lands where it was.
    scroll: gpui::ScrollHandle,
    /// Where the page should start, from the last run. Applied once.
    restore_scroll: f32,
    restored: bool,
    route: Route,
    catalog: Catalog,
    platform: Option<Platform>,
    /// Installed apps and the versions on this machine, from the engine's registry.
    installed: BTreeMap<String, String>,
    lang: Lang,
    strings: Strings,
    palette: Palette,
    /// 0.8 to 1.25: the design's own measurements multiplied by the Interface size setting.
    ui_scale: f32,
    /// The accent colour the owner picked, when he picked one.
    accent: Option<Rgba>,
    /// Whether that colour is in use. Off means the palette's own accent.
    accent_on: bool,
    /// Whether things move. Off draws the same pages without the reveal and the hover.
    motion: bool,
    /// Whether a failure is reported by itself. Off means the Hub writes the report and stops
    /// there, and the person sends it if they want to.
    auto_report: bool,
    /// A word about where the list came from, when it is one the Hub could not check. The key of
    /// the sentence, so the page can say it in whichever language is on.
    catalog_note: Option<&'static str>,
    /// Whether the apps marked as prerelease are shown beside the stable ones.
    show_prerelease: bool,
    /// The version each installed app would return to, when it has an earlier one on disk.
    previous: BTreeMap<String, String>,
    /// The app whose roll back has been asked for once and is waiting to be confirmed.
    confirm_rollback: Option<String>,
    previous_source: Option<InstalledSource>,
    notice_source: Option<NoticeSource>,
    catalog_source: Option<CatalogSource>,
    report_source: Option<ReportSource>,
    /// What was typed into the search box. Empty means no filter at all.
    query: String,
    /// The keyboard focus for that box.
    search_focus: gpui::FocusHandle,
    /// Which app the billboard is showing.
    hero: usize,
    /// True while the pointer is over the billboard, which stops it turning: reading a slide
    /// should never be a race against the next one.
    hero_hover: bool,
    /// The Builder's projects, as the engine last reported them.
    builder_projects: Vec<mh_core::builder::Project>,
    /// The build running right now, if one is. The page draws its strip and its log from this.
    builder_live: Option<mh_core::builder::Live>,
    /// Where the page asks the Builder what it has, when the app has wired one up.
    builder_source: Option<BuilderSource>,
    /// Where the page asks for an app's screenshots.
    screenshot_source: Option<ScreenshotSource>,
    /// The family to draw English with, and the one to draw Arabic with, as this machine names
    /// them. Chosen once at startup from the families that are really there.
    family_en: String,
    family_ar: String,
    /// Pictures, decoded once and kept, keyed `"<app id>:card"`, `":hero"`, `":icon"`.
    images: HashMap<String, Arc<Image>>,
    /// True until the catalog has been read: the page draws skeletons at the real card size.
    loading: bool,
    /// Everything the window has asked for since the app last looked.
    events: Vec<HubEvent>,
    /// Where the app wants to hear about those requests as they happen.
    handler: Option<Arc<dyn Fn(HubEvent)>>,
}

impl Hub {
    pub fn new(cx: &mut Context<Self>) -> Hub {
        let mut hub = Hub {
            catalog: Catalog::default(),
            platform: Platform::current(),
            installed: BTreeMap::new(),
            lang: Lang::default(),
            strings: Strings::load(Lang::default()),
            palette: Palette::default(),
            ui_scale: 1.0,
            accent: None,
            accent_on: true,
            motion: true,
            auto_report: true,
            catalog_note: None,
            show_prerelease: false,
            previous: BTreeMap::new(),
            confirm_rollback: None,
            previous_source: None,
            notice_source: None,
            catalog_source: None,
            report_source: None,
            query: String::new(),
            search_focus: cx.focus_handle(),
            hero: 0,
            hero_hover: false,
            builder_projects: Vec::new(),
            builder_live: None,
            builder_source: None,
            screenshot_source: None,
            family_en: crate::fonts::FAMILY_EN.to_string(),
            family_ar: crate::fonts::FAMILY_AR.to_string(),
            installs: None,
            installed_source: None,
            scroll: gpui::ScrollHandle::new(),
            restore_scroll: 0.0,
            restored: false,
            route: Route::Home,
            images: HashMap::new(),
            loading: true,
            events: Vec::new(),
            handler: None,
        };
        hub.start_billboard_clock(cx);
        hub.load_built_in_catalog();
        hub.prepare_images();
        hub
    }

    /// The catalog that ships inside the app, so the first frame is a real page.
    pub fn load_built_in_catalog(&mut self) {
        match Catalog::parse(assets::CATALOG_JSON) {
            Ok(catalog) => {
                self.catalog = catalog;
            }
            Err(error) => {
                // A build whose own catalog will not parse is a build problem, not the user's:
                // the window says there are no apps and offers a check.
                self.catalog = Catalog::default();
                self.events.push(HubEvent::Navigate("catalog-parse-failed"));
                let _ = error;
            }
        }
        self.loading = false;
    }

    /// A newer catalog, already checked by the app.
    pub fn set_catalog(&mut self, catalog: Catalog) {
        // A catalog that arrived and was accepted is current, so the warning about an old list
        // goes away by itself.
        self.catalog_note = None;
        self.catalog = catalog;
        self.loading = false;
        self.prepare_images();
    }

    pub fn set_installed(&mut self, installed: BTreeMap<String, String>) {
        self.installed = installed;
    }

    pub fn set_language(&mut self, lang: Lang) {
        self.lang = lang;
        self.strings = Strings::load(lang);
    }

    pub fn set_palette(&mut self, palette: Palette) {
        self.palette = palette;
    }

    /// The accent colour, and whether it is in use.
    pub fn set_accent(&mut self, accent: Option<Rgba>) {
        self.accent = accent;
    }

    pub fn set_accent_on(&mut self, on: bool) {
        self.accent_on = on;
    }

    /// Whether the page is allowed to move.
    pub fn set_motion(&mut self, on: bool) {
        self.motion = on;
    }

    pub fn set_auto_report(&mut self, on: bool) {
        self.auto_report = on;
    }

    /// Whether the prerelease apps are shown. Stable is the default, the way the WebView build
    /// started: a channel is a choice, not something the page decides for the person.
    pub fn set_show_prerelease(&mut self, on: bool) {
        self.show_prerelease = on;
    }

    /// Says where the list came from, when it is a copy the Hub could not check. `None` takes the
    /// line away: a catalog that was just accepted is current.
    pub fn set_catalog_note(&mut self, note: Option<&'static str>) {
        self.catalog_note = note;
    }

    /// Whether an app matches what was typed. Matches the name and the id, in either language's
    /// spelling of the name, the way the WebView build's search did.
    fn matches_query(&self, app: &AppEntry) -> bool {
        let query = self.query.trim().to_lowercase();
        if query.is_empty() {
            return true;
        }
        app.title().to_lowercase().contains(&query)
            || app.id.to_lowercase().contains(&query)
            || app.name.to_lowercase().contains(&query)
    }

    /// The colour the buttons and the marks are drawn in: the owner's pick while its switch is on,
    /// otherwise the palette's own accent.
    pub fn accent_colour(&self, tokens: &Tokens) -> Rgba {
        match (self.accent_on, self.accent) {
            (true, Some(accent)) => accent,
            _ => tokens.accent,
        }
    }

    /// Draws the page at 80% to 125% of the design's own size.
    pub fn set_ui_scale(&mut self, scale: f32) {
        self.ui_scale = if scale.is_finite() { scale.clamp(0.8, 1.25) } else { 1.0 };
    }

    /// Opens one of the pages by the name the rail and the command line use. An unknown name
    /// leaves the page where it is, so a typo cannot land on a blank window.
    pub fn show_page(&mut self, name: &str) {
        self.route = match name {
            "settings" => Route::Settings,
            "themes" => Route::Themes,
            "apps" => Route::Apps,
            "updates" => Route::Updates,
            "builder" => Route::Builder,
            _ => Route::Home,
        };
    }

    /// Starts the page where the last run left it.
    /// Starts the page at the size the last run was left at.
    pub fn with_ui_scale(mut self, scale: f32) -> Hub {
        self.set_ui_scale(scale);
        self
    }

    pub fn with_restored_scroll(mut self, offset: f32) -> Hub {
        self.restore_scroll = offset.max(0.0);
        self
    }

    /// How far down the page is scrolled right now.
    pub fn scroll_offset(&self) -> f32 {
        f32::from(self.scroll.offset().y)
    }

    /// Hands the view a way to ask what is installed now.
    pub fn with_installed_source(mut self, source: InstalledSource) -> Hub {
        self.installed_source = Some(source);
        self
    }

    /// Hands the view somewhere to ask where the last report went.
    /// The families to draw with, as this machine names them.
    pub fn set_font_families(&mut self, english: String, arabic: String) {
        self.family_en = english;
        self.family_ar = arabic;
    }

    /// An app's screenshots, by catalog URL.
    pub fn with_screenshot_source(mut self, source: ScreenshotSource) -> Hub {
        self.screenshot_source = Some(source);
        self
    }

    /// The Builder's state, asked once per frame while its page is open.
    pub fn with_builder_source(mut self, source: BuilderSource) -> Hub {
        self.builder_source = Some(source);
        self
    }

    pub fn with_report_source(mut self, source: ReportSource) -> Hub {
        self.report_source = Some(source);
        self
    }

    /// Hands the view somewhere to look for a fresher catalog. A new app in the catalog then
    /// appears without the Hub being restarted.
    pub fn with_catalog_source(mut self, source: CatalogSource) -> Hub {
        self.catalog_source = Some(source);
        self
    }

    /// Hands the view somewhere to collect what should be said out loud.
    pub fn with_notice_source(mut self, source: NoticeSource) -> Hub {
        self.notice_source = Some(source);
        self
    }

    /// Hands the view a way to ask what version each app would roll back to.
    pub fn with_previous_source(mut self, source: InstalledSource) -> Hub {
        self.previous_source = Some(source);
        self
    }

    /// Hands the view a way to ask how an install is doing.
    pub fn with_installs(mut self, source: InstallSource) -> Hub {
        self.installs = Some(source);
        self
    }

    fn install_view(&self, app_id: &str) -> Option<InstallView> {
        self.installs.as_ref().and_then(|source| source(app_id))
    }

    /// Hands the view somewhere to send what it was asked to do. The view never acts on it.
    pub fn with_handler(mut self, handler: Arc<dyn Fn(HubEvent)>) -> Hub {
        self.handler = Some(handler);
        self
    }

    /// Notes something the window was asked to do, for the app and for the log.
    fn emit(&mut self, event: HubEvent) {
        if let Some(handler) = &self.handler {
            handler(event.clone());
        }
        self.events.push(event);
    }

    pub fn language(&self) -> Lang {
        self.lang
    }

    pub fn palette(&self) -> Palette {
        self.palette
    }

    pub fn catalog(&self) -> &Catalog {
        &self.catalog
    }

    /// True when the catalog carries this app.
    pub fn has_app(&self, id: &str) -> bool {
        self.catalog.apps.iter().any(|app| app.id == id)
    }

    /// Shows one app's page.
    pub fn show_app(&mut self, id: &str) {
        self.route = Route::App(id.to_string());
    }

    /// Back to the home page.
    pub fn show_home(&mut self) {
        self.route = Route::Home;
    }

    pub fn route(&self) -> &Route {
        &self.route
    }

    /// Takes everything the window asked for since the last call.
    pub fn drain_events(&mut self) -> Vec<HubEvent> {
        std::mem::take(&mut self.events)
    }

    /// Decodes the built-in art for every app in the catalog. Done once, not per frame.
    fn prepare_images(&mut self) {
        for app in &self.catalog.apps {
            for (kind, bytes) in [
                ("card", assets::card_art(&app.id)),
                ("hero", assets::hero_art(&app.id)),
                ("icon", assets::icon(&app.id)),
            ] {
                let Some(bytes) = bytes else { continue };
                let key = format!("{}:{kind}", app.id);
                if self.images.contains_key(&key) {
                    continue;
                }
                let image = Image::from_bytes(ImageFormat::Png, bytes.to_vec());
                self.images.insert(key, Arc::new(image));
            }
        }
    }

    /// Decodes an app's screenshots the first time their bytes are there, and keeps them: decoding
    /// a picture every frame would cost more than the whole page.
    fn prepare_screenshots(&mut self) {
        let Some(source) = self.screenshot_source.clone() else { return };
        let urls: Vec<String> = self
            .catalog
            .apps
            .iter()
            .flat_map(|app| app.screenshots.iter().cloned())
            .collect();
        for url in urls {
            let key = format!("shot:{url}");
            if self.images.contains_key(&key) {
                continue;
            }
            if let Some(bytes) = source(&url) {
                let image = Image::from_bytes(ImageFormat::Png, bytes);
                self.images.insert(key, Arc::new(image));
            }
        }
    }

    fn screenshot(&self, url: &str) -> Option<Arc<Image>> {
        self.images.get(&format!("shot:{url}")).cloned()
    }

    fn image(&self, app_id: &str, kind: &str) -> Option<Arc<Image>> {
        self.images.get(&format!("{app_id}:{kind}")).cloned()
    }

    /// The size of the file this machine would actually download, in words a person reads.
    /// Nothing when the catalog did not say, so the card can leave it out instead of guessing.
    fn size_label(&self, app: &AppEntry) -> Option<String> {
        self.platform
            .and_then(|platform| app.download_for(platform))
            .and_then(|download| download.size)
            .or(app.size)
            .map(human_size)
    }

    fn installed_version(&self, app: &AppEntry) -> Option<&str> {
        self.installed.get(&app.id).map(String::as_str)
    }

    fn has_update(&self, app: &AppEntry) -> bool {
        match self.installed_version(app) {
            Some(version) => app.has_update(version, self.platform),
            None => false,
        }
    }

    fn action_for(&self, app: &AppEntry) -> Action {
        match self.installed_version(app) {
            None => Action::Install,
            Some(_) if self.has_update(app) => Action::Update,
            Some(_) => Action::Open,
        }
    }

    /// The billboard's list: apps with an update first, because that is the one thing the top of
    /// the page is for, then everything else.
    /// Turns the billboard on its own, every few seconds, and stops while the pointer is on it.
    ///
    /// The clock is one task for the window's life rather than a timer per frame: it wakes, looks
    /// at whether the billboard is on screen and at rest, and does nothing otherwise.
    fn start_billboard_clock(&mut self, cx: &mut Context<Self>) {
        cx.spawn(async move |this, cx| loop {
            cx.background_executor()
                .timer(std::time::Duration::from_secs(6))
                .await;
            let _ = this.update(cx, |hub, cx| {
                if !hub.motion || hub.hero_hover || !matches!(hub.route, Route::Home) {
                    return;
                }
                let apps: Vec<AppEntry> = hub
                    .catalog
                    .visible(hub.platform)
                    .into_iter()
                    .cloned()
                    .collect();
                let count = hub.hero_list(&apps).len();
                if count > 1 {
                    hub.hero = (hub.hero + 1) % count;
                    cx.notify();
                }
            });
        })
        .detach();
    }

    fn hero_list(&self, apps: &[AppEntry]) -> Vec<AppEntry> {
        let mut ordered: Vec<AppEntry> = apps.iter().filter(|a| self.has_update(a)).cloned().collect();
        if ordered.is_empty() {
            return apps.to_vec();
        }
        for app in apps {
            if !self.has_update(app) {
                ordered.push(app.clone());
            }
        }
        ordered
    }
}

/// What a catalog looks like from the outside: the apps and their versions. Used to notice that a
/// fetched catalog is a different one without comparing every field.
fn catalog_stamp(catalog: &Catalog) -> String {
    catalog
        .apps
        .iter()
        .map(|app| format!("{}@{}", app.id, app.version))
        .collect::<Vec<_>>()
        .join(",")
}

impl Render for Hub {
    fn render(&mut self, window: &mut Window, cx: &mut Context<Self>) -> impl IntoElement {
        FRAMES.fetch_add(1, std::sync::atomic::Ordering::Relaxed);
        note_frame();
        self.prepare_screenshots();
        // The registry is the truth about what is installed, and it changes while the page is
        // open: an install that just finished turns its card into Open on the next frame.
        if let Some(source) = &self.installed_source {
            self.installed = source();
        }
        if let Some(source) = &self.previous_source {
            self.previous = source();
        }
        if let Some(source) = &self.catalog_source {
            if let Some(fresh) = source() {
                if catalog_stamp(&fresh) != catalog_stamp(&self.catalog) {
                    self.set_catalog(fresh);
                }
            }
        }
        if let Some(source) = &self.notice_source {
            for notice in source() {
                cx.show_system_notification(gpui::SystemNotification {
                    tag: notice.tag.clone().into(),
                    title: notice.title.clone().into(),
                    body: notice.body.clone().into(),
                    actions: Vec::new(),
                });
            }
        }
        // Put the page back where it was, once, after the first layout.
        if !self.restored {
            self.restored = true;
            if self.restore_scroll > 0.0 {
                self.scroll.set_offset(gpui::point(px(0.0), px(self.restore_scroll)));
            }
        }
        let mut tokens = Tokens::of(self.palette);
        let accent = self.accent_colour(&tokens);
        tokens.accent = accent;
        tokens.accent_ink = accent.ink_for();
        let metrics = Metrics::default().scaled(self.ui_scale);
        let width = f32::from(window.viewport_size().width);
        let card_width = metrics.card_width(width);
        let family_owned = if self.lang.is_rtl() {
            self.family_ar.clone()
        } else {
            self.family_en.clone()
        };
        let family = family_owned.as_str();

        let apps: Vec<AppEntry> = self
            .catalog
            .visible(self.platform)
            .into_iter()
            // The stable channel is the default, so a version marked experimental only appears
            // when the person asked for it.
            .filter(|app| self.show_prerelease || !app.prerelease)
            .filter(|app| self.matches_query(app))
            .cloned()
            .collect();

        let toolbar = self.toolbar(&tokens, family, cx);
        let page = match &self.route {
            Route::App(id) => match apps.iter().find(|app| &app.id == id) {
                Some(app) => self.app_page(app, &tokens, family, &metrics, cx),
                None => self.page(&apps, &tokens, family, &metrics, card_width, cx),
            },
            Route::Home => self.page(&apps, &tokens, family, &metrics, card_width, cx),
            Route::Settings => self.settings_page(&tokens, family, &metrics, cx),
            Route::Themes => self.themes_page(&tokens, family, &metrics, cx),
            Route::Apps => self.apps_page(&apps, &tokens, family, &metrics, card_width, cx),
            Route::Updates => self.updates_page(&apps, &tokens, family, &metrics, card_width, cx),
            Route::Builder => self.builder_page(&tokens, family, &metrics, cx),
        };
        let rail = self.rail(&tokens, family, cx);

        // A list the Hub could not check is worth one quiet line, not a banner: the apps are all
        // there, they may simply be a few days behind.
        let note: Option<AnyElement> = self.catalog_note.map(|key| {
            div()
                .px(px(16.0))
                .py(px(6.0))
                .text_size(px(11.5))
                .font_family(family)
                .text_color(to_gpui(tokens.text2))
                .bg(to_gpui(tokens.fill))
                .child(self.strings.get(key).to_string())
                .into_any_element()
        });

        let content = div()
            .flex()
            .flex_col()
            .flex_1()
            .min_w(px(0.0))
            .overflow_hidden()
            .child(toolbar)
            .children(note)
            .child(page);

        // Arabic reads right to left, so the rail changes sides and the page mirrors with it.
        let mut root = div()
            .flex()
            .size_full()
            .bg(to_gpui(tokens.content))
            .font_family(family)
            .text_color(to_gpui(tokens.text));
        if self.lang.is_rtl() {
            root = root.child(content).child(rail);
        } else {
            root = root.child(rail).child(content);
        }
        root
    }
}

impl Hub {
    // ---- the rail down the side -------------------------------------------------------------

    fn rail(&self, tokens: &Tokens, family: &str, cx: &mut Context<Self>) -> AnyElement {
        let metrics = Metrics::default().scaled(self.ui_scale);
        let updates = self
            .catalog
            .visible(self.platform)
            .into_iter()
            .filter(|app| self.has_update(app))
            .count();

        let on_settings = matches!(self.route, Route::Settings);
        let on_themes = matches!(self.route, Route::Themes);
        let on_apps = matches!(self.route, Route::Apps | Route::Updates);
        let on_builder = matches!(self.route, Route::Builder);
        let mut nav = div().flex().flex_col().gap(px(1.0));
        for (key, active, badge) in [
            ("home", !on_settings && !on_themes && !on_apps && !on_builder, None),
            ("apps", on_apps, if updates > 0 { Some(updates) } else { None }),
            ("builder", on_builder, None),
            ("themes", on_themes, None),
            ("settings", on_settings, None),
        ] {
            let label = match key {
                "home" => self.strings.get("nav_home").to_string(),
                "apps" => self.strings.get("nav_apps").to_string(),
                "builder" => self.strings.get("nav_builder").to_string(),
                "themes" => self.strings.get("nav_themes").to_string(),
                _ => self.strings.get("nav_settings").to_string(),
            };
            let id: &'static str = match key {
                "home" => "nav-home",
                "apps" => "nav-apps",
                "builder" => "nav-builder",
                "themes" => "nav-themes",
                _ => "nav-settings",
            };
            let mut row = div()
                .id(id)
                .h(px(29.0))
                .px(px(9.0))
                .rounded(px(7.0))
                .flex()
                .items_center()
                .gap(px(9.0))
                .text_size(px(13.0))
                .cursor_pointer()
                .text_color(to_gpui(if active { tokens.text } else { tokens.text2 }))
                .hover(|style| style.bg(to_gpui(tokens.fill)))
                .on_click(cx.listener(move |this, _event, _window, cx| {
                    // The pages that exist move; the ones that do not yet stay where they are,
                    // so a click never lands the person on an empty screen.
                    match id {
                        "nav-home" => this.route = Route::Home,
                        "nav-settings" => this.route = Route::Settings,
                        "nav-themes" => this.route = Route::Themes,
                        "nav-apps" => this.route = Route::Apps,
                        "nav-builder" => this.route = Route::Builder,
                        _ => {}
                    }
                    this.emit(HubEvent::Navigate(id));
                    cx.notify();
                }))
                .child(label);
            if active {
                row = row.bg(to_gpui(tokens.sel)).font_weight(FontWeight::SEMIBOLD);
            }
            if let Some(count) = badge {
                row = row.child(
                    div()
                        .h(px(17.0))
                        .px(px(5.0))
                        .rounded(px(9.0))
                        .bg(to_gpui(tokens.accent))
                        .text_color(to_gpui(tokens.accent_ink))
                        .text_size(px(10.5))
                        .font_weight(FontWeight::BOLD)
                        .flex()
                        .items_center()
                        .child(count.to_string()),
                );
            }
            nav = nav.child(row);
        }

        let other = self.lang.other();
        let switch = div()
            .id("language")
            .h(px(29.0))
            .px(px(9.0))
            .rounded(px(7.0))
            .flex()
            .items_center()
            .text_size(px(12.5))
            .text_color(to_gpui(tokens.text2))
            .cursor_pointer()
            .hover(|style| style.bg(to_gpui(tokens.fill)))
            .on_click(cx.listener(move |this, _event, _window, cx| {
                this.emit(HubEvent::Language(other));
                cx.notify();
            }))
            .child(self.lang.other_label());

        div()
            .w(px(metrics.sidebar_w))
            .h_full()
            .flex()
            .flex_col()
            .pt(px(20.0))
            .pb(px(12.0))
            .px(px(10.0))
            .child(
                div()
                    .px(px(9.0))
                    .pb(px(14.0))
                    .text_size(px(12.5))
                    .font_weight(FontWeight::SEMIBOLD)
                    .text_color(to_gpui(tokens.text2))
                    .font_family(family)
                    .child(mh_core::APP_NAME),
            )
            .child(nav)
            .child(div().flex_1())
            .child(div().h(px(1.0)).mx(px(9.0)).bg(to_gpui(tokens.line)))
            .child(switch)
            .into_any_element()
    }

    // ---- the bar across the top ------------------------------------------------------------

    fn toolbar(&self, tokens: &Tokens, family: &str, cx: &mut Context<Self>) -> AnyElement {
        let metrics = Metrics::default().scaled(self.ui_scale);
        // The search box lives on the home page and the apps page, where there is a list to
        // narrow. Settings and the themes have nothing to search, so it stays away.
        let search_here = matches!(self.route, Route::Home | Route::Apps);
        let typed = !self.query.is_empty();
        let mut search = div()
            .id("search-box")
            .w(px(300.0))
            .h(px(28.0))
            .px(px(9.0))
            .rounded(px(8.0))
            .bg(to_gpui(tokens.fill))
            .flex()
            .items_center()
            .gap(px(6.0))
            .text_size(px(12.5))
            .text_color(to_gpui(if typed { tokens.text } else { tokens.text3 }))
            .cursor_pointer()
            .focusable()
            .tab_stop(true)
            .track_focus(&self.search_focus)
            .on_click(cx.listener(|this, _event, window, cx| {
                window.focus(&this.search_focus, cx);
                cx.notify();
            }))
            .on_key_down(cx.listener(|this, event: &gpui::KeyDownEvent, _window, cx| {
                let keystroke = &event.keystroke;
                if keystroke.modifiers.control {
                    return;
                }
                match keystroke.key.as_str() {
                    "backspace" => {
                        this.query.pop();
                    }
                    "escape" => this.query.clear(),
                    _ => {
                        if let Some(text) = &keystroke.key_char {
                            this.query.push_str(text);
                        }
                    }
                }
                cx.notify();
                cx.stop_propagation();
            }))
            .child(if typed {
                self.query.clone()
            } else {
                self.strings.get("search").to_string()
            });
        if typed {
            search = search.child(div().flex_1()).child(
                div()
                    .id("search-clear")
                    .text_size(px(11.0))
                    .text_color(to_gpui(tokens.text3))
                    .cursor_pointer()
                    .on_click(cx.listener(|this, _event, _window, cx| {
                        cx.stop_propagation();
                        this.query.clear();
                        cx.notify();
                    }))
                    .child("×"),
            );
        }

        let check = div()
            .id("check")
            .h(px(28.0))
            .px(px(12.0))
            .rounded(px(8.0))
            .flex()
            .items_center()
            .text_size(px(12.5))
            .font_weight(FontWeight::SEMIBOLD)
            .text_color(to_gpui(tokens.text))
            .bg(to_gpui(tokens.fill))
            .cursor_pointer()
            .hover(|style| style.opacity(0.9))
            .on_click(cx.listener(|this, _event, _window, cx| {
                this.emit(HubEvent::CheckForUpdates);
                cx.notify();
            }))
            .child(self.strings.get("check_again").to_string());

        div()
            .h(px(metrics.toolbar_h))
            .px(px(16.0))
            .flex()
            .items_center()
            .justify_between()
            .child(
                div()
                    .text_size(px(12.5))
                    .font_weight(FontWeight::SEMIBOLD)
                    .text_color(to_gpui(tokens.text2))
                    .font_family(family)
                    .child(mh_core::APP_NAME),
            )
            .child(if search_here {
                search.into_any_element()
            } else {
                div().w(px(300.0)).into_any_element()
            })
            .child(check)
            .into_any_element()
    }

    // ---- the page --------------------------------------------------------------------------

    fn page(
        &self,
        apps: &[AppEntry],
        tokens: &Tokens,
        family: &str,
        metrics: &Metrics,
        card_width: f32,
        cx: &mut Context<Self>,
    ) -> AnyElement {
        let mut blocks: Vec<AnyElement> = Vec::new();
        let mut index = 0usize;

        if self.loading {
            blocks.push(self.skeleton_grid(tokens, metrics, card_width));
        } else if apps.is_empty() {
            blocks.push(self.empty_state(tokens, family, cx));
        } else {
            blocks.push(self.billboard(apps, tokens, family, cx));

            let mut updates = Vec::new();
            let mut installed = Vec::new();
            let mut available = Vec::new();
            for app in apps {
                match (self.installed_version(app), self.has_update(app)) {
                    (Some(_), true) => updates.push(app.clone()),
                    (Some(_), false) => installed.push(app.clone()),
                    (None, _) => available.push(app.clone()),
                }
            }

            for (key, list) in [
                ("sec_updates", updates),
                ("sec_installed", installed),
                ("sec_available", available),
            ] {
                if list.is_empty() {
                    continue;
                }
                blocks.push(self.section_head(key, list.len(), tokens, family, cx));
                blocks.push(self.grid(&list, &mut index, tokens, family, metrics, card_width, cx));
            }
        }

        div()
            .id("page")
            .flex()
            .flex_col()
            .flex_1()
            .min_h(px(0.0))
            .overflow_y_scroll()
            .track_scroll(&self.scroll)
            .px(px(metrics.page_pad_x))
            .pt(px(6.0))
            .pb(px(22.0))
            .children(blocks)
            .into_any_element()
    }

    fn section_head(
        &self,
        key: &str,
        count: usize,
        tokens: &Tokens,
        family: &str,
        cx: &mut Context<Self>,
    ) -> AnyElement {
        let words = self.strings.get("apps_word").to_string();
        let mut tools = div().flex().items_center().gap(px(8.0));
        if key == "sec_updates" {
            tools = tools.child(
                div()
                    .id("update-all")
                    .h(px(28.0))
                    .px(px(12.0))
                    .rounded(px(8.0))
                    .flex()
                    .items_center()
                    .text_size(px(12.5))
                    .font_weight(FontWeight::SEMIBOLD)
                    .bg(to_gpui(tokens.accent))
                    .text_color(to_gpui(tokens.accent_ink))
                    .cursor_pointer()
                    .hover(|style| style.opacity(0.9))
                    .on_click(cx.listener(|this, _event, _window, cx| {
                        this.emit(HubEvent::UpdateAll);
                        cx.notify();
                    }))
                    .child(self.strings.get("update_all").to_string()),
            );
        }

        div()
            .mt(px(24.0))
            .mb(px(12.0))
            .flex()
            .items_center()
            .gap(px(9.0))
            .child(
                div()
                    .text_size(px(16.0))
                    .font_weight(FontWeight::SEMIBOLD)
                    .font_family(family)
                    .child(self.strings.get(key).to_string()),
            )
            .child(
                div()
                    .text_size(px(12.0))
                    .text_color(to_gpui(tokens.text3))
                    .child(format!("{count} {words}")),
            )
            .child(div().flex_1())
            .child(tools)
            .into_any_element()
    }

    fn grid(
        &self,
        apps: &[AppEntry],
        index: &mut usize,
        tokens: &Tokens,
        family: &str,
        metrics: &Metrics,
        card_width: f32,
        cx: &mut Context<Self>,
    ) -> AnyElement {
        let mut cards: Vec<AnyElement> = Vec::new();
        for app in apps {
            cards.push(self.card(app, *index, card_width, tokens, family, metrics, cx));
            *index += 1;
        }
        div()
            .flex()
            .flex_wrap()
            .gap(px(metrics.gap))
            .children(cards)
            .into_any_element()
    }

    fn card(
        &self,
        app: &AppEntry,
        index: usize,
        width: f32,
        tokens: &Tokens,
        family: &str,
        metrics: &Metrics,
        cx: &mut Context<Self>,
    ) -> AnyElement {
        let action = self.action_for(app);
        let label = match action {
            Action::Install => self.strings.get("install").to_string(),
            Action::Update => self.strings.get("update").to_string(),
            Action::Open => self.strings.get("open").to_string(),
        };
        let version = app.version_for(self.platform).to_string();
        // The button already says Install or Update, so the line under the name does not repeat
        // it: it says the version, and how much is about to be downloaded.
        let line = match (self.installed_version(app), action) {
            (Some(installed), Action::Update) => format!("{installed} → {version}"),
            (Some(_), _) => format!("{version} · {}", self.strings.get("uptodate")),
            (None, _) => version.clone(),
        };
        // How much is about to be downloaded, on the card, before anyone presses the button.
        let line = match self.size_label(app) {
            Some(size) => format!("{line} · {size}"),
            None => line,
        };

        let mut holder = div()
            .relative()
            .w_full()
            .h(px(metrics.card_art_h))
            .overflow_hidden();
        match self.image(&app.id, "card") {
            Some(image) => {
                holder = holder.child(
                    img(ImageSource::Image(image))
                        .w_full()
                        .h(px(metrics.card_art_h))
                        .object_fit(ObjectFit::Cover),
                );
            }
            None => {
                let initial: SharedString = app
                    .title()
                    .chars()
                    .next()
                    .map(|c| c.to_uppercase().collect::<String>())
                    .unwrap_or_default()
                    .into();
                holder = holder
                    .bg(to_gpui(tokens.accent.with_alpha(0.16)))
                    .flex()
                    .items_center()
                    .justify_center()
                    .child(
                        div()
                            .text_size(px(30.0))
                            .font_weight(FontWeight::BOLD)
                            .text_color(to_gpui(tokens.accent))
                            .child(initial),
                    );
            }
        }
        // The design's veil: the foot of the artwork darkens so the strip reads as part of it.
        let art = holder.child(
            div()
                .absolute()
                .top(px(0.0))
                .left(px(0.0))
                .right(px(0.0))
                .bottom(px(0.0))
                .bg(linear_gradient(
                    180.0,
                    linear_color_stop(to_gpui(tokens.strip.with_alpha(0.0)), 55.0),
                    linear_color_stop(gpui::rgba(0x00000059), 100.0),
                )),
        );

        let icon = match self.image(&app.id, "icon") {
            Some(image) => img(ImageSource::Image(image))
                .w(px(24.0))
                .h(px(24.0))
                .rounded(px(6.0))
                .into_any_element(),
            None => div()
                .w(px(24.0))
                .h(px(24.0))
                .rounded(px(6.0))
                .bg(to_gpui(tokens.accent.with_alpha(0.3)))
                .into_any_element(),
        };

        let app_id = app.id.clone();
        let pill = div()
            .id(ElementId::Name(format!("pill-{}", app.id).into()))
            .h(px(24.0))
            .px(px(10.0))
            .rounded(px(7.0))
            .flex()
            .items_center()
            .text_size(px(11.5))
            .font_weight(FontWeight::SEMIBOLD)
            .cursor_pointer()
            .hover(|style| style.opacity(0.88))
            .bg(match action {
                Action::Open => gpui::rgba(0xFFFFFF24),
                _ => to_gpui(tokens.accent),
            })
            .text_color(match action {
                Action::Open => gpui::rgba(0xFFFFFFFF),
                _ => to_gpui(tokens.accent_ink),
            })
            .on_click(cx.listener(move |this, _event, _window, cx| {
                cx.stop_propagation();
                this.emit(match action {
                    Action::Open => HubEvent::Open(app_id.clone()),
                    _ => HubEvent::Install(app_id.clone()),
                });
                cx.notify();
            }))
            .child(label);

        // While an install is running the strip says what it is doing instead of offering the
        // button again, and a repeating animation keeps the window drawing so the percentage
        // actually moves.
        let action_element: AnyElement = match self.install_view(&app.id) {
            Some(view) => {
                let cancel_id = app.id.clone();
                let mut column = div()
                    .flex()
                    .flex_col()
                    .gap(px(4.0))
                    .child(
                        div()
                            .text_size(px(10.5))
                            .text_color(gpui::rgba(0xFFFFFFD9))
                            .child(view.line.clone()),
                    )
                    .child(
                        div()
                            .w(px(110.0))
                            .h(px(4.0))
                            .rounded(px(2.0))
                            .bg(gpui::rgba(0xFFFFFF4D))
                            .child(
                                div()
                                    .w(px(110.0 * (view.percent.min(100) as f32) / 100.0))
                                    .h(px(4.0))
                                    .rounded(px(2.0))
                                    .bg(gpui::rgba(0xFFFFFFFF)),
                            ),
                    );
                if view.cancellable {
                    column = column.child(
                        div()
                            .id(ElementId::Name(format!("cancel-{}", app.id).into()))
                            .h(px(20.0))
                            .px(px(8.0))
                            .rounded(px(6.0))
                            .flex()
                            .items_center()
                            .text_size(px(10.5))
                            .font_weight(FontWeight::SEMIBOLD)
                            .bg(gpui::rgba(0xFFFFFF24))
                            .text_color(gpui::rgba(0xFFFFFFFF))
                            .cursor_pointer()
                            .on_click(cx.listener(move |this, _event, _window, cx| {
                                cx.stop_propagation();
                                this.emit(HubEvent::CancelInstall(cancel_id.clone()));
                                cx.notify();
                            }))
                            .child(self.strings.get("cancel").to_string()),
                    );
                }
                column
                    .with_animation(
                        ElementId::Name(format!("tick-{}", app.id).into()),
                        Animation::new(Duration::from_millis(120)).repeat(),
                        move |element, _| element,
                    )
                    .into_any_element()
            }
            None => pill.into_any_element(),
        };

        let strip = div()
            .w_full()
            .h(px(metrics.card_strip_h))
            .bg(to_gpui(tokens.strip))
            .flex()
            .items_center()
            .gap(px(10.0))
            .px(px(12.0))
            .child(icon)
            .child(
                div()
                    .flex()
                    .flex_col()
                    .flex_1()
                    .min_w(px(0.0))
                    .child(
                        div()
                            .text_size(px(13.0))
                            .font_weight(FontWeight::SEMIBOLD)
                            .text_color(gpui::rgba(0xFFFFFFFF))
                            .child(app.title()),
                    )
                    .child(
                        // One line: the strip has a fixed height, and a line that wraps pushes the
                        // size onto a second row and crowds the button.
                        div()
                            .text_size(px(11.0))
                            .text_color(gpui::rgba(0xFFFFFF85))
                            .child(line),
                    ),
            )
            .child(action_element);

        let open_id = app.id.clone();
        // The cards do not arrive one after another any more: that held the content back. Two
        // motions only, as asked: the page transition, and the small grow on hover.
        let _ = index;

        let card = div()
            .id(ElementId::Name(format!("card-{}", app.id).into()))
            .w(px(width))
            .h(px(metrics.card_height()))
            .rounded(px(metrics.radius_card))
            .overflow_hidden()
            .flex()
            .flex_col()
            .bg(to_gpui(tokens.card))
            .cursor_pointer()
            .font_family(family)
            .focusable()
            .tab_stop(true)
            .focus_visible(|style| style.border_2().border_color(to_gpui(tokens.accent)))
            .hover(|style| style.bg(to_gpui(tokens.card.with_alpha(0.94))))
            .on_click(cx.listener(move |this, _event, _window, cx| {
                this.emit(HubEvent::OpenApp(open_id.clone()));
                this.show_app(&open_id);
                cx.notify();
            }))
            .child(art)
            .child(strip);
        card.into_any_element()
    }

    // ---- the billboard ---------------------------------------------------------------------

    fn billboard(
        &self,
        apps: &[AppEntry],
        tokens: &Tokens,
        family: &str,
        cx: &mut Context<Self>,
    ) -> AnyElement {
        let metrics = Metrics::default().scaled(self.ui_scale);
        let list = self.hero_list(apps);
        if list.is_empty() {
            return div().into_any_element();
        }
        let index = self.hero % list.len();
        let app = list[index].clone();
        let action = self.action_for(&app);
        let label = match action {
            Action::Install => self.strings.get("install").to_string(),
            Action::Update => self.strings.get("update").to_string(),
            Action::Open => self.strings.get("open").to_string(),
        };
        let version = app.version_for(self.platform).to_string();
        let cta_id = app.id.clone();

        let art = match self.image(&app.id, "hero") {
            Some(image) => img(ImageSource::Image(image))
                .absolute()
                .top(px(0.0))
                .left(px(0.0))
                .w_full()
                .h(px(metrics.hero_h))
                .object_fit(ObjectFit::Cover)
                .into_any_element(),
            None => div()
                .absolute()
                .top(px(0.0))
                .left(px(0.0))
                .w_full()
                .h(px(metrics.hero_h))
                .bg(to_gpui(tokens.card))
                .into_any_element(),
        };

        // The scrim the design draws from the left, so the words sit on their own darkness.
        let scrim = div()
            .absolute()
            .top(px(0.0))
            .left(px(0.0))
            .right(px(0.0))
            .bottom(px(0.0))
            .bg(linear_gradient(
                90.0,
                linear_color_stop(gpui::rgba(0x04060AD1), 0.0),
                linear_color_stop(gpui::rgba(0x04060A00), 82.0),
            ));

        let mut dots = div()
            .absolute()
            .bottom(px(11.0))
            .left(px(0.0))
            .right(px(0.0))
            .flex()
            .items_center()
            .justify_center()
            .gap(px(7.0));
        for (i, entry) in list.iter().enumerate() {
            let on = i == index;
            let mut dot = div()
                .id(ElementId::Name(format!("dot-{i}").into()))
                .h(px(if on { 18.0 } else { 6.0 }))
                .rounded(px(9.0))
                .flex()
                .items_center()
                .justify_center()
                .text_size(px(10.5))
                .font_weight(FontWeight::SEMIBOLD)
                .cursor_pointer()
                .bg(if on { gpui::rgba(0xFFFFFF33) } else { gpui::rgba(0xFFFFFF61) })
                .text_color(gpui::rgba(0xFFFFFFFF))
                .on_click(cx.listener(move |this, _event, _window, cx| {
                    this.hero = i;
                    cx.notify();
                }));
            dot = if on {
                dot.px(px(9.0)).child(entry.title().to_string())
            } else {
                dot.w(px(6.0))
            };
            dots = dots.child(dot);
        }

        let body = div()
            .absolute()
            .left(px(58.0))
            .bottom(px(22.0))
            .w(px(400.0))
            .flex()
            .flex_col()
            .text_color(gpui::rgba(0xFFFFFFFF))
            .font_family(family)
            .child(
                div()
                    .text_size(px(10.5))
                    .font_weight(FontWeight::BOLD)
                    .text_color(gpui::rgba(0xFFFFFFB8))
                    .child(self.strings.get("eyebrow").to_string()),
            )
            .child(
                div()
                    .mt(px(7.0))
                    .text_size(px(26.0))
                    .font_weight(FontWeight::BOLD)
                    .child(format!("{} {}", app.title(), version)),
            )
            .child(
                div()
                    .mt(px(7.0))
                    .text_size(px(12.5))
                    .text_color(gpui::rgba(0xFFFFFFCC))
                    .child(app.subtitle(self.lang).to_string()),
            )
            .child(
                div()
                    .mt(px(14.0))
                    .flex()
                    .gap(px(8.0))
                    .child(
                        div()
                            .id(ElementId::Name(format!("hero-cta-{}", app.id).into()))
                            .h(px(28.0))
                            .px(px(12.0))
                            .rounded(px(8.0))
                            .flex()
                            .items_center()
                            .text_size(px(12.5))
                            .font_weight(FontWeight::SEMIBOLD)
                            .bg(to_gpui(tokens.accent))
                            .text_color(to_gpui(tokens.accent_ink))
                            .cursor_pointer()
                            .hover(|style| style.opacity(0.9))
                            .on_click(cx.listener(move |this, _event, _window, cx| {
                                this.emit(match action {
                                    Action::Open => HubEvent::Open(cta_id.clone()),
                                    _ => HubEvent::Install(cta_id.clone()),
                                });
                                cx.notify();
                            }))
                            .child(label),
                    )
                    .child(
                        div()
                            .id(ElementId::Name(format!("hero-more-{}", app.id).into()))
                            .h(px(28.0))
                            .px(px(12.0))
                            .rounded(px(8.0))
                            .flex()
                            .items_center()
                            .text_size(px(12.5))
                            .font_weight(FontWeight::SEMIBOLD)
                            .bg(gpui::rgba(0xFFFFFF33))
                            .text_color(gpui::rgba(0xFFFFFFFF))
                            .cursor_pointer()
                            .hover(|style| style.opacity(0.9))
                            .on_click(cx.listener(move |this, _event, _window, cx| {
                                // "What's new" is the updates page: what this build can install or
                                // replace, in one place.
                                this.route = Route::Updates;
                                this.emit(HubEvent::Navigate("nav-updates"));
                                cx.notify();
                            }))
                            .child(self.strings.get("hero_cta2").to_string()),
                    ),
            );

        let arrow = |forward: bool, cx: &mut Context<Self>| -> AnyElement {
            let mut button = div()
                .id(if forward { "hero-next" } else { "hero-prev" })
                .absolute()
                .top(px(metrics.hero_h / 2.0 - 15.0))
                .w(px(30.0))
                .h(px(30.0))
                .rounded(px(15.0))
                .flex()
                .items_center()
                .justify_center()
                .bg(gpui::rgba(0xFFFFFF29))
                .text_color(gpui::rgba(0xFFFFFFFF))
                .text_size(px(15.0))
                .cursor_pointer()
                .hover(|style| style.bg(gpui::rgba(0xFFFFFF40)))
                .child(if forward { "›" } else { "‹" })
                .on_click(cx.listener(move |this, _event, _window, cx| {
                    let count = this.catalog.apps.len().max(1);
                    this.hero = if forward {
                        (this.hero + 1) % count
                    } else {
                        (this.hero + count - 1) % count
                    };
                    cx.notify();
                }));
            button = if forward {
                button.right(px(12.0))
            } else {
                button.left(px(12.0))
            };
            button.into_any_element()
        };

        div()
            .id("billboard")
            .relative()
            .w_full()
            .h(px(metrics.hero_h))
            .rounded(px(metrics.radius_hero))
            .overflow_hidden()
            .bg(gpui::rgba(0x0B0B0CFF))
            // The pointer resting on the billboard stops it turning.
            .on_hover(cx.listener(|this, hovered: &bool, _window, cx| {
                if this.hero_hover != *hovered {
                    this.hero_hover = *hovered;
                    cx.notify();
                }
            }))
            .child(art)
            .child(scrim)
            .child(body)
            .child(arrow(false, cx))
            .child(arrow(true, cx))
            .child(dots)
            .with_animation(
                ElementId::Name("billboard-in".into()),
                Animation::new(Duration::from_millis(motion::HERO_MS)),
                move |element, t| element.opacity(motion::approved(t)),
            )
            .into_any_element()
    }

    // ---- one app's page ---------------------------------------------------------------------

    /// How often the Hub looks, and the button that makes it look now. The number is the one the
    /// refresh thread really uses, not a label that promises something else.
    fn updates_card(&self, tokens: &Tokens, family: &str, cx: &mut Context<Self>) -> AnyElement {
        let every = self
            .strings
            .tf("minutes", &[("n", &mh_core::CHECK_EVERY_MINUTES.to_string())]);
        let row = |label: String, hint: String, control: AnyElement| -> AnyElement {
            div()
                .flex()
                .items_center()
                .gap(px(14.0))
                .child(
                    div()
                        .flex()
                        .flex_col()
                        .gap(px(3.0))
                        .flex_1()
                        .min_w(px(0.0))
                        .child(
                            div()
                                .text_size(px(13.0))
                                .font_family(family)
                                .text_color(to_gpui(tokens.text))
                                .child(label),
                        )
                        .child(
                            div()
                                .text_size(px(11.5))
                                .font_family(family)
                                .text_color(to_gpui(tokens.text3))
                                .child(hint),
                        ),
                )
                .child(control)
                .into_any_element()
        };

        let meta = |text: String| -> AnyElement {
            div()
                .text_size(px(12.0))
                .font_family(family)
                .text_color(to_gpui(tokens.text2))
                .child(text)
                .into_any_element()
        };

        // A newer Hub, when the catalog carries one.
        let hub_update = self
            .platform
            .and_then(|platform| self.catalog.hub_update(platform, mh_core::APP_VERSION))
            .map(|entry| format!("{} {}", self.strings.get("update"), entry.version));

        let check_now = div()
            .id("settings-check-now")
            .h(px(28.0))
            .px(px(12.0))
            .rounded(px(8.0))
            .flex()
            .items_center()
            .text_size(px(12.5))
            .font_weight(FontWeight::SEMIBOLD)
            .bg(to_gpui(tokens.fill))
            .text_color(to_gpui(tokens.text))
            .cursor_pointer()
            .hover(|style| style.opacity(0.9))
            .on_click(cx.listener(|this, _event, _window, cx| {
                this.emit(HubEvent::CheckForUpdates);
                cx.notify();
            }))
            .child(self.strings.get("check_now").to_string())
            .into_any_element();

        div()
            .flex()
            .flex_col()
            .gap(px(12.0))
            .p(px(18.0))
            .rounded(px(12.0))
            .bg(to_gpui(tokens.card))
            .border_1()
            .border_color(to_gpui(tokens.line))
            .child(
                div()
                    .text_size(px(14.0))
                    .font_weight(FontWeight::SEMIBOLD)
                    .font_family(family)
                    .text_color(to_gpui(tokens.text))
                    .child(self.strings.get("g_updates").to_string()),
            )
            .child(row(
                self.strings.get("check_every").to_string(),
                self.strings.get("check_every_hint").to_string(),
                div()
                    .flex()
                    .items_center()
                    .gap(px(10.0))
                    .child(meta(every))
                    .child(check_now)
                    .into_any_element(),
            ))
            .child(row(
                self.strings.get("channel").to_string(),
                self.strings.get("channel_hint").to_string(),
                {
                    let mut pills = div().flex().items_center().gap(px(4.0));
                    for (on, key) in [(false, "stable"), (true, "beta")] {
                        let selected = self.show_prerelease == on;
                        pills = pills.child(
                            div()
                                .id(ElementId::Name(
                                    format!("channel-{}", if on { "beta" } else { "stable" }).into(),
                                ))
                                .h(px(26.0))
                                .px(px(11.0))
                                .rounded(px(7.0))
                                .flex()
                                .items_center()
                                .text_size(px(12.0))
                                .font_weight(if selected {
                                    FontWeight::SEMIBOLD
                                } else {
                                    FontWeight::NORMAL
                                })
                                .bg(to_gpui(if selected { tokens.accent } else { tokens.fill }))
                                .text_color(to_gpui(if selected {
                                    tokens.accent_ink
                                } else {
                                    tokens.text2
                                }))
                                .cursor_pointer()
                                .hover(|style| style.opacity(0.9))
                                .on_click(cx.listener(move |this, _event, _window, cx| {
                                    this.set_show_prerelease(on);
                                    this.emit(HubEvent::Channel(on));
                                    cx.notify();
                                }))
                                .child(self.strings.get(key).to_string()),
                        );
                    }
                    pills.into_any_element()
                },
            ))
            .when_some(hub_update, |card, version| {
                // The Hub updates itself the same way it updates an app: the catalog says what
                // the newest version is, so the button only appears when there is one.
                let button = div()
                    .id("update-hub")
                    .h(px(28.0))
                    .px(px(12.0))
                    .rounded(px(8.0))
                    .flex()
                    .items_center()
                    .text_size(px(12.5))
                    .font_weight(FontWeight::SEMIBOLD)
                    .bg(to_gpui(tokens.accent))
                    .text_color(to_gpui(tokens.accent_ink))
                    .cursor_pointer()
                    .hover(|style| style.opacity(0.9))
                    .on_click(cx.listener(|this, _event, _window, cx| {
                        this.emit(HubEvent::UpdateHub);
                        cx.notify();
                    }))
                    .child(self.strings.get("update").to_string());
                card.child(row(
                    self.strings.get("nav_updates").to_string(),
                    version,
                    button.into_any_element(),
                ))
            })
            .into_any_element()
    }

    /// The report: one file with the version, the machine and the log, written where the person
    /// can find it and send it themselves. Nothing leaves the machine on its own.
    fn reports_card(&self, tokens: &Tokens, family: &str, cx: &mut Context<Self>) -> AnyElement {
        let last = self.report_source.as_ref().and_then(|source| source());
        let button = div()
            .id("write-report")
            .h(px(28.0))
            .px(px(12.0))
            .rounded(px(8.0))
            .flex()
            .items_center()
            .text_size(px(12.5))
            .font_weight(FontWeight::SEMIBOLD)
            .bg(to_gpui(tokens.fill))
            .text_color(to_gpui(tokens.text))
            .cursor_pointer()
            .hover(|style| style.opacity(0.9))
            .on_click(cx.listener(|this, _event, _window, cx| {
                this.emit(HubEvent::Report);
                cx.notify();
            }))
            .child(self.strings.get("send_report").to_string());

        let mut card = div()
            .flex()
            .flex_col()
            .gap(px(8.0))
            .p(px(18.0))
            .rounded(px(12.0))
            .bg(to_gpui(tokens.card))
            .border_1()
            .border_color(to_gpui(tokens.line))
            .child(
                div()
                    .flex()
                    .items_center()
                    .gap(px(14.0))
                    .child(
                        div()
                            .flex()
                            .flex_col()
                            .gap(px(4.0))
                            .flex_1()
                            .min_w(px(0.0))
                            .child(
                                div()
                                    .text_size(px(14.0))
                                    .font_weight(FontWeight::SEMIBOLD)
                                    .font_family(family)
                                    .text_color(to_gpui(tokens.text))
                                    .child(self.strings.get("report_includes").to_string()),
                            )
                            .child(
                                div()
                                    .text_size(px(12.0))
                                    .font_family(family)
                                    .text_color(to_gpui(tokens.text3))
                                    .child(self.strings.get("report_note").to_string()),
                            ),
                    )
                    .child(button),
            );
        // The switch that lets a failure go by itself. Off is the person saying: write it down
        // and let me send it. On is the default, the way the WebView build had it.
        let auto_on = self.auto_report;
        let auto_switch = div()
            .id("auto-report-switch")
            .w(px(38.0))
            .h(px(22.0))
            .rounded(px(11.0))
            .flex()
            .items_center()
            .px(px(2.0))
            .cursor_pointer()
            .bg(to_gpui(if auto_on { tokens.accent } else { tokens.fill2 }))
            .on_click(cx.listener(move |this, _event, _window, cx| {
                this.set_auto_report(!auto_on);
                this.emit(HubEvent::AutoReport(!auto_on));
                cx.notify();
            }))
            .child(
                div()
                    .w(px(18.0))
                    .h(px(18.0))
                    .rounded(px(9.0))
                    .bg(to_gpui(if auto_on { tokens.accent_ink } else { tokens.text3 }))
                    .ml(if auto_on { px(16.0) } else { px(0.0) }),
            );
        card = card.child(
            div()
                .flex()
                .items_center()
                .gap(px(14.0))
                .child(
                    div()
                        .flex()
                        .flex_col()
                        .gap(px(4.0))
                        .flex_1()
                        .min_w(px(0.0))
                        .child(
                            div()
                                .text_size(px(13.0))
                                .font_weight(FontWeight::SEMIBOLD)
                                .font_family(family)
                                .text_color(to_gpui(tokens.text))
                                .child(self.strings.get("auto_report").to_string()),
                        )
                        .child(
                            div()
                                .text_size(px(11.5))
                                .font_family(family)
                                .text_color(to_gpui(tokens.text3))
                                .child(self.strings.get("auto_report_hint").to_string()),
                        ),
                )
                .child(auto_switch),
        );
        if let Some(path) = last {
            card = card.child(
                div()
                    .text_size(px(11.5))
                    .font_family(family)
                    .text_color(to_gpui(tokens.text3))
                    .child(path),
            );
        }
        card.into_any_element()
    }

    /// The animation switch. Off is not a different design: the same pages, drawn without the
    /// reveal and the hover, for a machine that struggles or a person who would rather it held
    /// still.
    fn motion_card(&self, tokens: &Tokens, family: &str, cx: &mut Context<Self>) -> AnyElement {
        let on = self.motion;
        let switch = div()
            .id("motion-switch")
            .w(px(38.0))
            .h(px(22.0))
            .rounded(px(11.0))
            .flex()
            .items_center()
            .px(px(2.0))
            .cursor_pointer()
            .bg(to_gpui(if on { tokens.accent } else { tokens.fill2 }))
            .on_click(cx.listener(move |this, _event, _window, cx| {
                this.set_motion(!on);
                this.emit(HubEvent::Motion(!on));
                cx.notify();
            }))
            .child(
                div()
                    .w(px(18.0))
                    .h(px(18.0))
                    .rounded(px(9.0))
                    .bg(to_gpui(if on { tokens.accent_ink } else { tokens.text3 }))
                    .ml(if on { px(16.0) } else { px(0.0) }),
            );

        div()
            .flex()
            .items_center()
            .gap(px(14.0))
            .p(px(18.0))
            .rounded(px(12.0))
            .bg(to_gpui(tokens.card))
            .border_1()
            .border_color(to_gpui(tokens.line))
            .child(
                div()
                    .flex()
                    .flex_col()
                    .gap(px(4.0))
                    .flex_1()
                    .min_w(px(0.0))
                    .child(
                        div()
                            .text_size(px(14.0))
                            .font_weight(FontWeight::SEMIBOLD)
                            .font_family(family)
                            .text_color(to_gpui(tokens.text))
                            .child(self.strings.get("anim").to_string()),
                    )
                    .child(
                        div()
                            .text_size(px(12.0))
                            .font_family(family)
                            .text_color(to_gpui(tokens.text3))
                            .child(self.strings.get("anim_hint").to_string()),
                    ),
            )
            .child(switch)
            .into_any_element()
    }

    // ---- the updates page -----------------------------------------------------------------

    /// What is waiting to be installed, which is the page the billboard's second button opens.
    fn updates_page(
        &self,
        apps: &[AppEntry],
        tokens: &Tokens,
        family: &str,
        metrics: &Metrics,
        card_width: f32,
        cx: &mut Context<Self>,
    ) -> AnyElement {
        let updates: Vec<AppEntry> = apps.iter().filter(|app| self.has_update(app)).cloned().collect();
        let words = self.strings.get("apps_word").to_string();
        let mut index = 0usize;
        let mut blocks: Vec<AnyElement> = vec![
            div()
                .flex()
                .flex_col()
                .gap(px(4.0))
                .child(
                    div()
                        .text_size(px(24.0))
                        .font_weight(FontWeight::BOLD)
                        .font_family(family)
                        .text_color(to_gpui(tokens.text))
                        .child(self.strings.get("nav_updates").to_string()),
                )
                .child(
                    div()
                        .text_size(px(12.0))
                        .font_family(family)
                        .text_color(to_gpui(tokens.text3))
                        .child(format!("{} {} {}", updates.len(), words, self.strings.get("with_updates"))),
                )
                .into_any_element(),
        ];
        blocks.push(self.section_head("sec_updates", updates.len(), tokens, family, cx));
        if updates.is_empty() {
            blocks.push(
                div()
                    .py(px(8.0))
                    .text_size(px(12.0))
                    .font_family(family)
                    .text_color(to_gpui(tokens.text3))
                    .child(self.strings.get("empty_no_updates").to_string())
                    .into_any_element(),
            );
        } else {
            blocks.push(self.grid(&updates, &mut index, tokens, family, metrics, card_width, cx));
        }

        div()
            .id("updates-page")
            .flex()
            .flex_col()
            .flex_1()
            .min_h(px(0.0))
            .overflow_y_scroll()
            .px(px(metrics.page_pad_x))
            .pt(px(10.0))
            .pb(px(22.0))
            .children(blocks)
            .into_any_element()
    }

    // ---- the apps page --------------------------------------------------------------------

    /// Every app, grouped the way the WebView build grouped them, with the billboard left off so
    /// the list starts at the top of the page.
    fn apps_page(
        &self,
        apps: &[AppEntry],
        tokens: &Tokens,
        family: &str,
        metrics: &Metrics,
        card_width: f32,
        cx: &mut Context<Self>,
    ) -> AnyElement {
        let mut updates = Vec::new();
        let mut installed = Vec::new();
        let mut available = Vec::new();
        for app in apps {
            match (self.installed_version(app), self.has_update(app)) {
                (Some(_), true) => updates.push(app.clone()),
                (Some(_), false) => installed.push(app.clone()),
                (None, _) => available.push(app.clone()),
            }
        }
        let words = self.strings.get("apps_word").to_string();
        let mut blocks: Vec<AnyElement> = vec![
            div()
                .flex()
                .flex_col()
                .gap(px(4.0))
                .child(
                    div()
                        .text_size(px(24.0))
                        .font_weight(FontWeight::BOLD)
                        .font_family(family)
                        .text_color(to_gpui(tokens.text))
                        .child(self.strings.get("nav_apps").to_string()),
                )
                .child(
                    div()
                        .text_size(px(12.0))
                        .font_family(family)
                        .text_color(to_gpui(tokens.text3))
                        .child(format!(
                            "{} {words} · {} {}",
                            apps.len(),
                            updates.len(),
                            self.strings.get("with_updates")
                        )),
                )
                .into_any_element(),
        ];

        let mut index = 0usize;
        for (key, list) in [
            ("sec_updates", updates),
            ("sec_installed", installed),
            ("sec_available", available),
        ] {
            blocks.push(self.section_head(key, list.len(), tokens, family, cx));
            if list.is_empty() {
                let key = if key == "sec_updates" { "empty_no_updates" } else { "empty_no_apps" };
                blocks.push(
                    div()
                        .py(px(8.0))
                        .text_size(px(12.0))
                        .font_family(family)
                        .text_color(to_gpui(tokens.text3))
                        .child(self.strings.get(key).to_string())
                        .into_any_element(),
                );
            } else {
                blocks.push(self.grid(&list, &mut index, tokens, family, metrics, card_width, cx));
            }
        }

        div()
            .id("apps-page")
            .flex()
            .flex_col()
            .flex_1()
            .min_h(px(0.0))
            .overflow_y_scroll()
            .px(px(metrics.page_pad_x))
            .pt(px(10.0))
            .pb(px(22.0))
            .children(blocks)
            .into_any_element()
    }

    // ---- the themes page ------------------------------------------------------------------

    fn themes_page(
        &self,
        tokens: &Tokens,
        family: &str,
        metrics: &Metrics,
        cx: &mut Context<Self>,
    ) -> AnyElement {
        let mut cards = div().flex().flex_wrap().gap(px(14.0));
        for palette in Palette::ALL {
            let look = Tokens::of(palette);
            let chosen = palette == self.palette;
            // The preview is the palette itself: the page colour, a card on it, the text colour
            // and the accent. Six of them side by side answer "what will it look like" without
            // anyone having to switch to find out.
            let preview = div()
                .w_full()
                .h(px(78.0))
                .rounded(px(metrics.radius_card))
                .bg(to_gpui(look.content))
                .p(px(10.0))
                .flex()
                .flex_col()
                .gap(px(6.0))
                .child(
                    div()
                        .w_full()
                        .flex_1()
                        .rounded(px(8.0))
                        .bg(to_gpui(look.card))
                        .p(px(7.0))
                        .flex()
                        .items_center()
                        .gap(px(6.0))
                        .child(div().w(px(16.0)).h(px(16.0)).rounded(px(5.0)).bg(to_gpui(look.accent)))
                        .child(div().w(px(46.0)).h(px(5.0)).rounded(px(3.0)).bg(to_gpui(look.text)))
                        .child(div().w(px(24.0)).h(px(5.0)).rounded(px(3.0)).bg(to_gpui(look.text3))),
                )
                .child(
                    div()
                        .w(px(70.0))
                        .h(px(5.0))
                        .rounded(px(3.0))
                        .bg(to_gpui(look.text2)),
                );

            cards = cards.child(
                div()
                    .id(ElementId::Name(format!("palette-{}", palette.id()).into()))
                    .w(px(210.0))
                    .p(px(8.0))
                    .rounded(px(metrics.radius_card))
                    .flex()
                    .flex_col()
                    .gap(px(8.0))
                    .cursor_pointer()
                    .border_1()
                    .border_color(to_gpui(if chosen { tokens.accent } else { tokens.line }))
                    .bg(to_gpui(if chosen { tokens.fill } else { tokens.card }))
                    .hover(|style| style.opacity(0.94))
                    .on_click(cx.listener(move |this, _event, _window, cx| {
                        this.set_palette(palette);
                        this.emit(HubEvent::Palette(palette.id()));
                        cx.notify();
                    }))
                    .child(preview)
                    .child(
                        div()
                            .px(px(2.0))
                            .text_size(px(12.5))
                            .font_family(family)
                            .font_weight(if chosen { FontWeight::SEMIBOLD } else { FontWeight::NORMAL })
                            .text_color(to_gpui(tokens.text))
                            .child(palette.title()),
                    ),
            );
        }

        div()
            .id("themes-page")
            .flex()
            .flex_col()
            .flex_1()
            .min_h(px(0.0))
            .overflow_y_scroll()
            .px(px(metrics.page_pad_x))
            .pt(px(10.0))
            .pb(px(22.0))
            .gap(px(14.0))
            .child(
                div()
                    .text_size(px(24.0))
                    .font_weight(FontWeight::BOLD)
                    .font_family(family)
                    .text_color(to_gpui(tokens.text))
                    .child(self.strings.get("themes_title").to_string()),
            )
            .child(
                div()
                    .text_size(px(12.0))
                    .font_family(family)
                    .text_color(to_gpui(tokens.text3))
                    .child(self.strings.get("themes_sub").to_string()),
            )
            .child(cards)
            .child(self.accent_row(tokens, family, cx))
            .into_any_element()
    }

    /// The accent colours, and the switch that decides whether the owner's pick is used at all.
    fn accent_row(&self, tokens: &Tokens, family: &str, cx: &mut Context<Self>) -> AnyElement {
        let chosen = self.accent;
        let mut swatches = div().flex().items_center().gap(px(8.0));
        for text in mh_core::theme::ACCENTS {
            let Some(colour) = Rgba::from_hex(text) else { continue };
            let on = self.accent_on && chosen == Some(colour);
            swatches = swatches.child(
                div()
                    .id(ElementId::Name(format!("accent-{text}").into()))
                    .w(px(24.0))
                    .h(px(24.0))
                    .rounded(px(12.0))
                    .bg(to_gpui(colour))
                    .border_2()
                    .border_color(to_gpui(if on { tokens.text } else { tokens.line }))
                    .cursor_pointer()
                    .hover(|style| style.opacity(0.85))
                    .on_click(cx.listener(move |this, _event, _window, cx| {
                        this.set_accent(Some(colour));
                        this.set_accent_on(true);
                        this.emit(HubEvent::Accent(text.to_string()));
                        this.emit(HubEvent::AccentOn(true));
                        cx.notify();
                    })),
            );
        }

        let switch_on = self.accent_on;
        let switch = div()
            .id("accent-switch")
            .w(px(38.0))
            .h(px(22.0))
            .rounded(px(11.0))
            .flex()
            .items_center()
            .px(px(2.0))
            .cursor_pointer()
            .bg(to_gpui(if switch_on { tokens.accent } else { tokens.fill2 }))
            .on_click(cx.listener(move |this, _event, _window, cx| {
                this.set_accent_on(!switch_on);
                this.emit(HubEvent::AccentOn(!switch_on));
                cx.notify();
            }))
            .child(
                div()
                    .w(px(18.0))
                    .h(px(18.0))
                    .rounded(px(9.0))
                    .bg(to_gpui(if switch_on { tokens.accent_ink } else { tokens.text3 }))
                    .ml(if switch_on { px(16.0) } else { px(0.0) }),
            );

        div()
            .flex()
            .items_center()
            .gap(px(14.0))
            .p(px(14.0))
            .rounded(px(12.0))
            .bg(to_gpui(tokens.card))
            .border_1()
            .border_color(to_gpui(tokens.line))
            .child(
                div()
                    .text_size(px(12.5))
                    .font_family(family)
                    .font_weight(FontWeight::SEMIBOLD)
                    .text_color(to_gpui(tokens.text))
                    .child(self.strings.get("accent").to_string()),
            )
            .child(swatches)
            .child(div().flex_1())
            .child(
                div()
                    .text_size(px(12.0))
                    .font_family(family)
                    .text_color(to_gpui(tokens.text3))
                    .child(self.strings.get("accent_toggle").to_string()),
            )
            .child(switch)
            .into_any_element()
    }

    // ---- the settings page ---------------------------------------------------------------

    fn settings_page(
        &self,
        tokens: &Tokens,
        family: &str,
        metrics: &Metrics,
        cx: &mut Context<Self>,
    ) -> AnyElement {
        let word = |key: &'static str| mh_core::words::word(self.lang, key);
        let current = (self.ui_scale * 100.0).round() as u16;

        let mut sizes = div().flex().items_center().gap(px(8.0));
        for percent in [80u16, 90, 100, 110, 125] {
            let chosen = current == percent;
            sizes = sizes.child(
                div()
                    .id(ElementId::Name(format!("ui-size-{percent}").into()))
                    .h(px(30.0))
                    .px(px(14.0))
                    .rounded(px(8.0))
                    .flex()
                    .items_center()
                    .text_size(px(12.5))
                    .font_weight(if chosen { FontWeight::SEMIBOLD } else { FontWeight::NORMAL })
                    .cursor_pointer()
                    .bg(to_gpui(if chosen { tokens.accent } else { tokens.fill }))
                    .text_color(to_gpui(if chosen { tokens.accent_ink } else { tokens.text }))
                    .hover(|style| style.opacity(0.9))
                    .on_click(cx.listener(move |this, _event, _window, cx| {
                        this.set_ui_scale(percent as f32 / 100.0);
                        this.emit(HubEvent::UiScale(percent));
                        cx.notify();
                    }))
                    .child(format!("{percent}%")),
            );
        }

        let card = div()
            .flex()
            .flex_col()
            .gap(px(10.0))
            .p(px(18.0))
            .rounded(px(metrics.radius_card))
            .bg(to_gpui(tokens.card))
            .border_1()
            .border_color(to_gpui(tokens.line))
            .child(
                div()
                    .text_size(px(14.0))
                    .font_weight(FontWeight::SEMIBOLD)
                    .font_family(family)
                    .text_color(to_gpui(tokens.text))
                    .child(word("interface_size")),
            )
            .child(
                div()
                    .text_size(px(12.0))
                    .font_family(family)
                    .text_color(to_gpui(tokens.text3))
                    .child(word("interface_size_note")),
            )
            .child(sizes);

        div()
            .id("settings-page")
            .flex()
            .flex_col()
            .flex_1()
            .min_h(px(0.0))
            .overflow_y_scroll()
            .px(px(metrics.page_pad_x))
            .pt(px(10.0))
            .pb(px(22.0))
            .gap(px(16.0))
            .child(
                div()
                    .text_size(px(24.0))
                    .font_weight(FontWeight::BOLD)
                    .font_family(family)
                    .text_color(to_gpui(tokens.text))
                    .child(word("settings_title")),
            )
            .child(card)
            .child(self.motion_card(tokens, family, cx))
            .child(self.updates_card(tokens, family, cx))
            .child(self.reports_card(tokens, family, cx))
            .into_any_element()
    }

    fn app_page(
        &self,
        app: &AppEntry,
        tokens: &Tokens,
        family: &str,
        metrics: &Metrics,
        cx: &mut Context<Self>,
    ) -> AnyElement {
        let action = self.action_for(app);
        let label = match action {
            Action::Install => self.strings.get("install").to_string(),
            Action::Update => self.strings.get("update").to_string(),
            Action::Open => self.strings.get("open").to_string(),
        };
        let version = app.version_for(self.platform).to_string();
        let installed = self.installed_version(app).unwrap_or("—").to_string();
        let size = self.size_label(app).unwrap_or_else(|| "—".to_string());
        let category = {
            let name = app.category(self.lang).to_string();
            if name.is_empty() { "—".to_string() } else { name }
        };
        let published = app.published.chars().take(10).collect::<String>();
        let published = if published.is_empty() { "—".to_string() } else { published };

        let back = div()
            .id("back")
            .flex()
            .items_center()
            .gap(px(6.0))
            .text_size(px(12.5))
            .text_color(to_gpui(tokens.text2))
            .cursor_pointer()
            .hover(|style| style.text_color(to_gpui(tokens.text)))
            .on_click(cx.listener(|this, _event, _window, cx| {
                this.emit(HubEvent::Back);
                this.show_home();
                cx.notify();
            }))
            .child(format!("‹ {}", self.strings.get("back")));

        let icon = match self.image(&app.id, "icon") {
            Some(image) => img(ImageSource::Image(image))
                .w(px(74.0))
                .h(px(74.0))
                .rounded(px(17.0))
                .into_any_element(),
            None => div()
                .w(px(74.0))
                .h(px(74.0))
                .rounded(px(17.0))
                .bg(to_gpui(tokens.accent.with_alpha(0.25)))
                .into_any_element(),
        };

        let action_id = app.id.clone();
        let primary = div()
            .id(ElementId::Name(format!("page-cta-{}", app.id).into()))
            .h(px(28.0))
            .px(px(14.0))
            .rounded(px(8.0))
            .flex()
            .items_center()
            .text_size(px(12.5))
            .font_weight(FontWeight::SEMIBOLD)
            .bg(to_gpui(tokens.accent))
            .text_color(to_gpui(tokens.accent_ink))
            .cursor_pointer()
            .hover(|style| style.opacity(0.9))
            .on_click(cx.listener(move |this, _event, _window, cx| {
                this.emit(match action {
                    Action::Open => HubEvent::Open(action_id.clone()),
                    _ => HubEvent::Install(action_id.clone()),
                });
                cx.notify();
            }))
            .child(label);

        // A version that was replaced is still on disk, so it can be put back. The button says
        // which version, because "Roll back" alone does not tell anyone what they will get.
        let roll_back: Option<AnyElement> = self.previous.get(&app.id).map(|version| {
            let id = app.id.clone();
            let asking = self.confirm_rollback.as_deref() == Some(app.id.as_str());
            // Replacing a working version is not something to do on one stray click, so the first
            // press asks and the second one does it.
            let text = match (asking, self.lang) {
                (true, Lang::Ar) => "متأكد؟ اضغط تاني".to_string(),
                (true, Lang::En) => "Sure? Press again".to_string(),
                (false, Lang::Ar) => format!("ارجع لـ{version}"),
                (false, Lang::En) => format!("Roll back to {version}"),
            };
            div()
                .id(ElementId::Name(format!("roll-back-{}", app.id).into()))
                .h(px(28.0))
                .px(px(12.0))
                .rounded(px(8.0))
                .flex()
                .items_center()
                .text_size(px(12.0))
                .text_color(to_gpui(tokens.text2))
                .bg(to_gpui(tokens.fill))
                .cursor_pointer()
                .hover(|style| style.opacity(0.9))
                .on_click(cx.listener(move |this, _event, _window, cx| {
                    if this.confirm_rollback.as_deref() == Some(id.as_str()) {
                        this.confirm_rollback = None;
                        this.emit(HubEvent::RollBack(id.clone()));
                    } else {
                        this.confirm_rollback = Some(id.clone());
                    }
                    cx.notify();
                }))
                .child(text)
                .into_any_element()
        });

        let check = div()
            .id(ElementId::Name(format!("page-check-{}", app.id).into()))
            .h(px(28.0))
            .px(px(12.0))
            .rounded(px(8.0))
            .flex()
            .items_center()
            .text_size(px(12.5))
            .font_weight(FontWeight::SEMIBOLD)
            .bg(to_gpui(tokens.fill))
            .text_color(to_gpui(tokens.text))
            .cursor_pointer()
            .hover(|style| style.opacity(0.9))
            .on_click(cx.listener(|this, _event, _window, cx| {
                this.emit(HubEvent::CheckForUpdates);
                cx.notify();
            }))
            .child(self.strings.get("check_again").to_string());

        let header = div()
            .flex()
            .items_center()
            .gap(px(16.0))
            .mb(px(14.0))
            .child(icon)
            .child(
                div()
                    .flex()
                    .flex_col()
                    .min_w(px(0.0))
                    .child(
                        div()
                            .text_size(px(24.0))
                            .font_weight(FontWeight::BOLD)
                            .font_family(family)
                            .child(app.title()),
                    )
                    .child(
                        div()
                            .mt(px(5.0))
                            .text_size(px(12.0))
                            .text_color(to_gpui(tokens.text3))
                            .child(format!("{} · {}", category, version)),
                    ),
            )
            .child(div().flex_1())
            .child(
                div()
                    .flex()
                    .items_center()
                    .gap(px(8.0))
                    .children(roll_back)
                    .child(primary)
                    .child(check),
            );

        let fact = |key: &str, value: String, tokens: &Tokens| {
            div()
                .flex()
                .flex_col()
                .flex_1()
                .min_w(px(0.0))
                .child(
                    div()
                        .text_size(px(11.0))
                        .text_color(to_gpui(tokens.text3))
                        .child(key.to_string()),
                )
                .child(
                    div()
                        .mt(px(3.0))
                        .text_size(px(14.0))
                        .font_weight(FontWeight::SEMIBOLD)
                        .child(value),
                )
                .into_any_element()
        };

        let version_card = div()
            .rounded(px(14.0))
            .bg(to_gpui(tokens.card))
            .p(px(16.0))
            .mb(px(16.0))
            .flex()
            .gap(px(14.0))
            .child(fact(self.strings.get("current"), installed, tokens))
            .child(fact(self.strings.get("latest"), version.clone(), tokens))
            .child(fact(self.strings.get("size"), size, tokens))
            .child(fact(self.strings.get("published"), published, tokens));

        // The app's own screenshots, the way the WebView build showed them: a row of pictures
        // under the facts, each one its own card.
        let mut shots: Vec<AnyElement> = Vec::new();
        for url in &app.screenshots {
            if let Some(image) = self.screenshot(url) {
                shots.push(
                    div()
                        .w(px(250.0))
                        .h(px(145.0))
                        .rounded(px(10.0))
                        .overflow_hidden()
                        .border_1()
                        .border_color(to_gpui(tokens.line))
                        .child(
                            img(ImageSource::Image(image))
                                .w_full()
                                .h_full()
                                .object_fit(ObjectFit::Cover),
                        )
                        .into_any_element(),
                );
            }
        }
        let shots_block: AnyElement = if shots.is_empty() {
            div().into_any_element()
        } else {
            div()
                .flex()
                .flex_col()
                .gap(px(8.0))
                .mb(px(16.0))
                .child(
                    div()
                        .text_size(px(14.0))
                        .font_weight(FontWeight::SEMIBOLD)
                        .font_family(family)
                        .text_color(to_gpui(tokens.text))
                        .child(self.strings.get("screenshots").to_string()),
                )
                .child(div().flex().flex_wrap().gap(px(10.0)).children(shots))
                .into_any_element()
        };

        // The notes, one line at a time: the catalog writes them as plain lines with a leading
        // dash, and a line that starts with a hash is a heading.
        let notes_text = if self.lang.is_rtl() && !app.notes_ar.is_empty() {
            app.notes_ar.clone()
        } else {
            app.notes.clone()
        };
        let mut notes = div().flex().flex_col().gap(px(8.0));
        for line in notes_text.lines() {
            let line = line.trim();
            if line.is_empty() {
                continue;
            }
            if let Some(heading) = line.strip_prefix("## ") {
                notes = notes.child(
                    div()
                        .text_size(px(12.5))
                        .font_weight(FontWeight::SEMIBOLD)
                        .text_color(to_gpui(tokens.text2))
                        .child(heading.to_string()),
                );
                continue;
            }
            if let Some(heading) = line.strip_prefix("# ") {
                notes = notes.child(
                    div()
                        .text_size(px(14.0))
                        .font_weight(FontWeight::SEMIBOLD)
                        .child(heading.to_string()),
                );
                continue;
            }
            // One block per line, full width, with the bullet in the text: a line that is its own
            // paragraph wraps inside the column, where a row of two boxes would rather clip.
            let bullet = line.strip_prefix("- ").unwrap_or(line);
            notes = notes.child(
                div()
                    .w_full()
                    .text_size(px(12.5))
                    .text_color(to_gpui(tokens.text))
                    .child(format!("•  {bullet}")),
            );
        }

        let notes_block = div()
            .flex()
            .flex_col()
            .flex_1()
            .min_w(px(0.0))
            .overflow_hidden()
            .child(
                div()
                    .mb(px(9.0))
                    .text_size(px(13.5))
                    .font_weight(FontWeight::SEMIBOLD)
                    .child(self.strings.get("notes_label").to_string()),
            )
            .child(notes);

        let platforms = if app.platforms.is_empty() {
            "—".to_string()
        } else {
            app.platforms.join(", ")
        };
        let side = div()
            .flex_none()
            .w(px(260.0))
            .rounded(px(14.0))
            .bg(to_gpui(tokens.card))
            .p(px(14.0))
            .flex()
            .flex_col()
            .gap(px(6.0))
            .child(
                div()
                    .text_size(px(12.0))
                    .text_color(to_gpui(tokens.text3))
                    .child(self.strings.get("details_label").to_string()),
            )
            .child(
                div()
                    .text_size(px(12.0))
                    .child(format!("{}: {}", self.strings.get("category_label"), category)),
            )
            .child(div().text_size(px(12.0)).child(format!("platforms: {platforms}")))
            .child(div().text_size(px(12.0)).child(format!("id: {}", app.id)));

        let body = div()
            .w_full()
            .flex()
            .gap(px(24.0))
            .child(div().flex_1().min_w(px(0.0)).flex().flex_col().child(shots_block).child(notes_block))
            .child(side);

        // The versions this machine knows about, newest first: the one the catalog names, the one
        // installed here, and the one it replaced that is still on disk. A date appears only where
        // the catalog gives one, instead of a date made up for the row.
        // The facts card above took `installed` and `published` by value, so the history asks the
        // same two questions again rather than reaching for what was moved.
        let here = self.installed_version(app).is_some();
        let installed_now = self.installed_version(app).unwrap_or("").to_string();
        let published_date: String = app.published.chars().take(10).collect();
        let latest_chip = if here && installed_now == version { "installed_tag" } else { "downloaded" };
        let mut known: Vec<(String, String, String)> = vec![(
            version.clone(),
            self.strings.get(latest_chip).to_string(),
            published_date,
        )];
        if here && installed_now != version {
            known.push((
                installed_now.clone(),
                self.strings.get("installed_tag").to_string(),
                String::new(),
            ));
        }
        if let Some(previous) = self.previous.get(&app.id) {
            if *previous != installed_now && *previous != version {
                known.push((previous.clone(), String::new(), String::new()));
            }
        }

        let mut history_list = div().flex().flex_col();
        for (index, (row_version, chip, date)) in known.into_iter().enumerate() {
            if index > 0 {
                history_list = history_list.child(div().h(px(1.0)).w_full().bg(to_gpui(tokens.line)));
            }
            let chip: Option<AnyElement> = if chip.is_empty() {
                None
            } else {
                let ink = if index == 0 { tokens.text } else { tokens.text2 };
                let back = if index == 0 {
                    tokens.accent.with_alpha(0.18)
                } else {
                    tokens.fill
                };
                Some(
                    div()
                        .px(px(8.0))
                        .h(px(20.0))
                        .rounded(px(6.0))
                        .flex()
                        .items_center()
                        .bg(to_gpui(back))
                        .text_size(px(10.5))
                        .text_color(to_gpui(ink))
                        .child(chip)
                        .into_any_element(),
                )
            };
            let date: Option<AnyElement> = if date.is_empty() {
                None
            } else {
                Some(
                    div()
                        .text_size(px(11.0))
                        .text_color(to_gpui(tokens.text3))
                        .child(date)
                        .into_any_element(),
                )
            };
            // A version that was replaced is still on disk, so it can be put back. The same second
            // press as the button above guards it, so neither place restores on one stray click.
            let restore: Option<AnyElement> = if index == 0 {
                None
            } else {
                let id = app.id.clone();
                let asking = self.confirm_rollback.as_deref() == Some(app.id.as_str());
                let text = match (asking, self.lang) {
                    (true, Lang::Ar) => "متأكد؟ اضغط تاني".to_string(),
                    (true, Lang::En) => "Sure? Press again".to_string(),
                    (false, _) => self.strings.get("restore").to_string(),
                };
                Some(
                    div()
                        .id(ElementId::Name(
                            format!("restore-{}-{index}", app.id).into(),
                        ))
                        .h(px(26.0))
                        .px(px(10.0))
                        .rounded(px(7.0))
                        .flex()
                        .items_center()
                        .text_size(px(11.5))
                        .text_color(to_gpui(tokens.text2))
                        .bg(to_gpui(tokens.fill))
                        .cursor_pointer()
                        .hover(|style| style.opacity(0.9))
                        .on_click(cx.listener(move |this, _event, _window, cx| {
                            if this.confirm_rollback.as_deref() == Some(id.as_str()) {
                                this.confirm_rollback = None;
                                this.emit(HubEvent::RollBack(id.clone()));
                            } else {
                                this.confirm_rollback = Some(id.clone());
                            }
                            cx.notify();
                        }))
                        .child(text)
                        .into_any_element(),
                )
            };
            history_list = history_list.child(
                div()
                    .flex()
                    .items_center()
                    .gap(px(10.0))
                    .py(px(8.0))
                    .child(
                        div()
                            .text_size(px(13.0))
                            .font_weight(FontWeight::SEMIBOLD)
                            .child(row_version),
                    )
                    .children(chip)
                    .child(div().flex_1())
                    .children(date)
                    .children(restore),
            );
        }

        let history_card = div()
            .rounded(px(14.0))
            .bg(to_gpui(tokens.card))
            .p(px(14.0))
            .mt(px(16.0))
            .flex()
            .flex_col()
            .child(
                div()
                    .mb(px(2.0))
                    .text_size(px(13.5))
                    .font_weight(FontWeight::SEMIBOLD)
                    .font_family(family)
                    .text_color(to_gpui(tokens.text))
                    .child(self.strings.get("version_history").to_string()),
            )
            .child(history_list);

        div()
            .id("app-page")
            .flex()
            .flex_col()
            .flex_1()
            .min_h(px(0.0))
            .overflow_y_scroll()
            .px(px(metrics.page_pad_x))
            .pt(px(8.0))
            .pb(px(22.0))
            .child(back)
            .child(div().mt(px(10.0)).child(header))
            .child(version_card)
            .child(body)
            .child(history_card)
            .into_any_element()
    }

    // ---- the builder -----------------------------------------------------------------------

    /// The Builder: the projects on this machine, the five steps of the build that is running, and
    /// the log as it is written. Nothing here runs a build; the page asks, and the engine answers.
    fn builder_page(
        &self,
        tokens: &Tokens,
        family: &str,
        metrics: &Metrics,
        cx: &mut Context<Self>,
    ) -> AnyElement {
        // What the Builder has, asked now rather than remembered: a build that is running writes
        // its lines from another thread, and the page must show them as they arrive.
        let (projects, live_now) = match &self.builder_source {
            Some(source) => source(),
            None => (self.builder_projects.clone(), self.builder_live.clone()),
        };
        let mut blocks: Vec<AnyElement> = vec![
            div()
                .flex()
                .flex_col()
                .gap(px(4.0))
                .child(
                    div()
                        .flex()
                        .items_center()
                        .gap(px(8.0))
                        .child(
                            div()
                                .text_size(px(24.0))
                                .font_weight(FontWeight::BOLD)
                                .font_family(family)
                                .text_color(to_gpui(tokens.text))
                                .child(self.strings.get("builder_title").to_string()),
                        )
                        .child(
                            div()
                                .px(px(7.0))
                                .py(px(2.0))
                                .rounded(px(6.0))
                                .bg(to_gpui(tokens.fill))
                                .text_size(px(10.5))
                                .font_weight(FontWeight::SEMIBOLD)
                                .text_color(to_gpui(tokens.text2))
                                .child(self.strings.get("builder_beta").to_string()),
                        ),
                )
                .child(
                    div()
                        .text_size(px(12.5))
                        .font_family(family)
                        .text_color(to_gpui(tokens.text2))
                        .child(self.strings.get("builder_line").to_string()),
                )
                .child(
                    div()
                        .mt(px(12.0))
                        .flex()
                        .gap(px(8.0))
                        .child(
                            div()
                                .id("builder-add")
                                .h(px(30.0))
                                .px(px(14.0))
                                .rounded(px(8.0))
                                .flex()
                                .items_center()
                                .bg(to_gpui(tokens.accent))
                                .text_color(to_gpui(tokens.accent_ink))
                                .text_size(px(12.0))
                                .font_weight(FontWeight::SEMIBOLD)
                                .cursor_pointer()
                                .on_click(cx.listener(|this, _event, window, cx| {
                                    // The machine's own folder picker, so the person chooses the
                                    // project where it already lives instead of moving it.
                                    let picked = cx.prompt_for_paths(gpui::PathPromptOptions {
                                        files: false,
                                        directories: true,
                                        multiple: false,
                                        prompt: Some(gpui::SharedString::from(
                                            "Choose a project folder",
                                        )),
                                    });
                                    let view = cx.entity();
                                    window
                                        .spawn(cx, async move |cx| {
                                            if let Ok(Ok(Some(paths))) = picked.await {
                                                if let Some(path) = paths.into_iter().next() {
                                                    let _ = cx.update(|_, cx| {
                                                        cx.update_entity(&view, |hub: &mut Hub, cx| {
                                                            hub.emit(HubEvent::AddProject(
                                                                path.clone(),
                                                            ));
                                                            cx.notify();
                                                        });
                                                    });
                                                }
                                            }
                                        })
                                        .detach();
                                    let _ = this;
                                }))
                                .child(self.strings.get("builder_add").to_string()),
                        ),
                )
                .into_any_element(),
        ];

        // The build that is running: its strip of five steps, and its log.
        if let Some(live) = &live_now {
            let mut strip = div().flex().items_center().gap(px(6.0)).mt(px(14.0));
            for step in mh_core::builder::Step::ALL {
                let state = live.step(step);
                let (bg, ink) = match state {
                    mh_core::builder::StepState::Waiting => (tokens.fill, tokens.text3),
                    mh_core::builder::StepState::Running => (tokens.accent, tokens.accent_ink),
                    mh_core::builder::StepState::Done => (tokens.fill2, tokens.text2),
                    mh_core::builder::StepState::Failed => (tokens.accent, tokens.text),
                };
                strip = strip.child(
                    div()
                        .px(px(9.0))
                        .h(px(22.0))
                        .rounded(px(6.0))
                        .flex()
                        .items_center()
                        .bg(to_gpui(bg))
                        .text_size(px(11.0))
                        .font_family(family)
                        .text_color(to_gpui(ink))
                        .child(self.strings.get(step.key()).to_string()),
                );
            }
            blocks.push(strip.into_any_element());

            let lines = live.lines();
            let tail: Vec<&String> = lines.iter().rev().take(14).rev().collect();
            let mut log = div()
                .id("builder-log")
                .mt(px(10.0))
                .p(px(10.0))
                .rounded(px(10.0))
                .bg(to_gpui(tokens.strip))
                .flex()
                .flex_col()
                .gap(px(1.0))
                .font_family(family)
                .text_size(px(11.0))
                .text_color(to_gpui(tokens.text2));
            for line in tail {
                log = log.child(div().child(line.clone()));
            }
            blocks.push(log.into_any_element());
            blocks.push(
                div()
                    .mt(px(6.0))
                    .flex()
                    .gap(px(12.0))
                    .text_size(px(11.0))
                    .font_family(family)
                    .text_color(to_gpui(tokens.text3))
                    .child(format!(
                        "{} {} · {} {}",
                        live.warnings,
                        self.strings.get("builder_warnings"),
                        live.errors,
                        self.strings.get("builder_errors")
                    ))
                    .into_any_element(),
            );
        }

        // A build writes its lines from another thread, and a window only redraws when something
        // moves. So while one is running, one nearly invisible line keeps a frame coming: that is
        // what makes the log live rather than a log that appears when the mouse moves.
        if live_now.as_ref().map(|live| live.is_running()).unwrap_or(false) {
            blocks.push(
                div()
                    .h(px(1.0))
                    .with_animation(
                        ElementId::Name("builder-tick".into()),
                        Animation::new(Duration::from_millis(500)).repeat(),
                        |element, t| element.opacity(0.02 + 0.03 * t),
                    )
                    .into_any_element(),
            );
        }

        // The projects, each with the button that builds it.
        if projects.is_empty() {
            blocks.push(
                div()
                    .mt(px(24.0))
                    .p(px(26.0))
                    .rounded(px(14.0))
                    .border_1()
                    .border_color(to_gpui(tokens.line))
                    .flex()
                    .flex_col()
                    .gap(px(6.0))
                    .child(
                        div()
                            .text_size(px(14.0))
                            .font_weight(FontWeight::SEMIBOLD)
                            .font_family(family)
                            .text_color(to_gpui(tokens.text))
                            .child(self.strings.get("builder_empty").to_string()),
                    )
                    .child(
                        div()
                            .text_size(px(12.0))
                            .font_family(family)
                            .text_color(to_gpui(tokens.text2))
                            .child(self.strings.get("builder_empty_sub").to_string()),
                    )
                    .into_any_element(),
            );
        } else {
            let mut list = div().mt(px(18.0)).flex().flex_col().gap(px(8.0));
            for project in &projects {
                let id = project.id.clone();
                let running = live_now
                    .as_ref()
                    .map(|live| live.is_running() && live.project == project.id)
                    .unwrap_or(false);
                let status = match project.status {
                    mh_core::builder::Status::Never => self.strings.get("builder_status_never").to_string(),
                    mh_core::builder::Status::Built => self.strings.get("builder_status_built").to_string(),
                    mh_core::builder::Status::Failed => self.strings.get("builder_status_failed").to_string(),
                };
                list = list.child(
                    div()
                        .p(px(12.0))
                        .rounded(px(12.0))
                        .bg(to_gpui(tokens.card))
                        .flex()
                        .items_center()
                        .justify_between()
                        .child(
                            div()
                                .flex()
                                .flex_col()
                                .gap(px(2.0))
                                .child(
                                    div()
                                        .text_size(px(13.0))
                                        .font_weight(FontWeight::SEMIBOLD)
                                        .font_family(family)
                                        .text_color(to_gpui(tokens.text))
                                        .child(project.name.clone()),
                                )
                                .child(
                                    div()
                                        .text_size(px(11.0))
                                        .font_family(family)
                                        .text_color(to_gpui(tokens.text3))
                                        .child(status),
                                ),
                        )
                        .child(
                            div()
                                .flex()
                                .gap(px(6.0))
                                .when_some(project.log_path.clone(), |row, path| {
                                    let open = path.clone();
                                    row.child(
                                        div()
                                            .id(ElementId::Name(
                                                format!("open-log-{}", project.id).into(),
                                            ))
                                            .h(px(28.0))
                                            .px(px(10.0))
                                            .rounded(px(7.0))
                                            .flex()
                                            .items_center()
                                            .bg(to_gpui(tokens.fill))
                                            .text_color(to_gpui(tokens.text2))
                                            .text_size(px(12.0))
                                            .cursor_pointer()
                                            .on_click(cx.listener(move |this, _event, _window, cx| {
                                                this.emit(HubEvent::OpenPath(open.clone()));
                                                cx.notify();
                                            }))
                                            .child(self.strings.get("builder_openlog").to_string()),
                                    )
                                })
                                .child(
                            div()
                                .id(ElementId::Name(format!(
                                    "{}-{}",
                                    if running { "cancel" } else { "build" },
                                    project.id
                                ).into()))
                                .h(px(28.0))
                                .px(px(12.0))
                                .rounded(px(7.0))
                                .flex()
                                .items_center()
                                .bg(to_gpui(if running { tokens.fill } else { tokens.accent }))
                                .text_color(to_gpui(if running { tokens.text } else { tokens.accent_ink }))
                                .text_size(px(12.0))
                                .font_weight(FontWeight::SEMIBOLD)
                                .cursor_pointer()
                                .on_click(cx.listener(move |this, _event, _window, cx| {
                                    if running {
                                        this.emit(HubEvent::CancelBuild);
                                    } else {
                                        this.emit(HubEvent::BuildProject(id.clone()));
                                    }
                                    cx.notify();
                                }))
                                .child(if running {
                                    self.strings.get("builder_cancel").to_string()
                                } else {
                                    self.strings.get("builder_build").to_string()
                                }),
                                ),
                        ),
                );
            }
            blocks.push(list.into_any_element());
        }

        div()
            .id("builder-page")
            .flex()
            .flex_col()
            .flex_1()
            .min_h(px(0.0))
            .overflow_y_scroll()
            .px(px(metrics.page_pad_x))
            .pt(px(8.0))
            .pb(px(22.0))
            .children(blocks)
            .into_any_element()
    }

    // ---- the states with nothing to show yet -----------------------------------------------

    /// The page before the catalog has been read: the same cards in the same places, breathing,
    /// so nothing jumps when the real ones arrive.
    fn skeleton_grid(&self, tokens: &Tokens, metrics: &Metrics, card_width: f32) -> AnyElement {
        let mut cards: Vec<AnyElement> = Vec::new();
        for i in 0..8usize {
            let _ = i;
            cards.push(
                div()
                    .w(px(card_width))
                    .h(px(metrics.card_height()))
                    .rounded(px(metrics.radius_card))
                    .bg(to_gpui(tokens.card))
                    .flex()
                    .flex_col()
                    .child(
                        div()
                            .w_full()
                            .h(px(metrics.card_art_h))
                            .bg(to_gpui(tokens.fill)),
                    )
                    .child(
                        div()
                            .w_full()
                            .h(px(metrics.card_strip_h))
                            .bg(to_gpui(tokens.strip)),
                    )
                    .into_any_element(),
            );
        }
        div()
            .mt(px(24.0))
            .flex()
            .flex_wrap()
            .gap(px(metrics.gap))
            .children(cards)
            .into_any_element()
    }

    fn empty_state(&self, tokens: &Tokens, family: &str, cx: &mut Context<Self>) -> AnyElement {
        div()
            .mt(px(24.0))
            .p(px(26.0))
            .rounded(px(14.0))
            .bg(to_gpui(tokens.fill))
            .flex()
            .flex_col()
            .items_center()
            .gap(px(6.0))
            .font_family(family)
            .child(
                div()
                    .text_size(px(15.0))
                    .font_weight(FontWeight::SEMIBOLD)
                    .child(self.strings.get("empty_no_apps").to_string()),
            )
            .child(
                div()
                    .text_size(px(12.5))
                    .text_color(to_gpui(tokens.text3))
                    .child(self.strings.get("empty_no_apps_body").to_string()),
            )
            .child(
                div()
                    .id("check-empty")
                    .mt(px(10.0))
                    .h(px(28.0))
                    .px(px(12.0))
                    .rounded(px(8.0))
                    .flex()
                    .items_center()
                    .text_size(px(12.5))
                    .font_weight(FontWeight::SEMIBOLD)
                    .bg(to_gpui(tokens.accent))
                    .text_color(to_gpui(tokens.accent_ink))
                    .cursor_pointer()
                    .on_click(cx.listener(|this, _event, _window, cx| {
                        this.emit(HubEvent::CheckForUpdates);
                        cx.notify();
                    }))
                    .child(self.strings.get("check_again").to_string()),
            )
            .into_any_element()
    }
}

/// Bytes as a person reads them. Kept here rather than in a dependency because the window only
/// ever shows the number.
fn human_size(bytes: u64) -> String {
    const UNITS: [&str; 4] = ["B", "KB", "MB", "GB"];
    let mut value = bytes as f64;
    let mut unit = 0;
    while value >= 1024.0 && unit < UNITS.len() - 1 {
        value /= 1024.0;
        unit += 1;
    }
    if unit == 0 {
        format!("{bytes} {}", UNITS[0])
    } else {
        format!("{value:.1} {}", UNITS[unit])
    }
}

#[cfg(test)]
mod frame_tests {
    use super::*;

    #[test]
    fn too_few_frames_say_nothing() {
        assert!(frame_summary(&[16.0; 9]).is_none());
    }

    #[test]
    fn the_summary_names_the_middle_the_ninety_fifth_and_the_slowest() {
        let mut gaps: Vec<f32> = (0..100).map(|n| n as f32).collect();
        gaps.reverse();
        let line = frame_summary(&gaps).unwrap();
        assert!(line.contains("median 50.0 ms"), "got {line}");
        assert!(line.contains("p95 95.0 ms"), "got {line}");
        assert!(line.contains("slowest 99.0 ms"), "got {line}");
    }

    #[test]
    fn a_window_that_drew_two_frames_and_stopped_shows_one_enormous_gap() {
        let mut gaps = vec![16.0; 20];
        gaps.push(30_000.0);
        let line = frame_summary(&gaps).unwrap();
        assert!(line.contains("slowest 30000.0 ms"), "got {line}");
    }
}
