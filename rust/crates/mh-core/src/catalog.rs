//! The catalog the Hub reads: the same `catalog.json` the WebView build reads today, parsed
//! tolerantly. Every field the file might add later is kept in `extra` instead of failing the
//! parse, because a new catalog must never be able to empty the window.

use std::collections::BTreeMap;

use serde::{Deserialize, Serialize};

use crate::i18n::Lang;
use crate::platform::Platform;
use crate::version;

/// The whole file.
#[derive(Debug, Clone, Default, Deserialize, Serialize)]
pub struct Catalog {
    #[serde(default)]
    pub generated: String,
    #[serde(default)]
    pub apps: Vec<AppEntry>,
}

/// One app, as the release pipeline writes it.
#[derive(Debug, Clone, Default, Deserialize, Serialize)]
#[serde(rename_all = "camelCase", default)]
pub struct AppEntry {
    pub id: String,
    pub version: String,
    pub tag: String,
    pub name: String,
    pub description: String,
    pub category: String,
    pub category_ar: String,
    pub icon: String,
    pub card: String,
    pub hero_card: String,
    pub screenshots: Vec<String>,
    pub platforms: Vec<String>,
    pub downloads: BTreeMap<String, Download>,
    pub notes: String,
    pub notes_ar: String,
    pub prerelease: bool,
    pub published: String,
    pub glyph: String,
    pub data_folder: String,
    pub size: Option<u64>,
    pub sha256: String,
    #[serde(flatten)]
    pub extra: BTreeMap<String, serde_json::Value>,
}

/// One platform's files for one app.
#[derive(Debug, Clone, Default, Deserialize, Serialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Download {
    pub asset: String,
    pub size: Option<u64>,
    pub sha256: String,
    pub version: String,
    pub tag: String,
    pub setup: Option<String>,
    pub setup_size: Option<u64>,
    pub setup_sha256: Option<String>,
    pub public_asset: Option<String>,
    pub public_size: Option<u64>,
    pub public_sha256: Option<String>,
    pub public_setup: Option<String>,
    pub public_setup_size: Option<u64>,
    pub public_setup_sha256: Option<String>,
    #[serde(flatten)]
    pub extra: BTreeMap<String, serde_json::Value>,
}

/// Why a catalog could not be read. Kept as a string so the log line says what a person can act
/// on instead of a struct dump.
#[derive(Debug, Clone)]
pub struct CatalogError(pub String);

impl std::fmt::Display for CatalogError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str(&self.0)
    }
}

impl std::error::Error for CatalogError {}

impl Catalog {
    /// The Hub's own next version, when the catalog carries one newer than this build.
    ///
    /// The Hub updates itself the same way it updates an app: the catalog says what the newest
    /// version is and where its files are, so there is no second source to keep in step.
    pub fn hub_update(&self, platform: Platform, current: &str) -> Option<&AppEntry> {
        let entry = self.apps.iter().find(|app| app.id == crate::HUB_ID)?;
        if !crate::version::is_newer(&entry.version, current) {
            return None;
        }
        entry.download_for(platform)?;
        Some(entry)
    }


    /// Reads the bytes of a `catalog.json`.
    pub fn parse(bytes: &[u8]) -> Result<Catalog, CatalogError> {
        let catalog: Catalog = serde_json::from_slice(bytes)
            .map_err(|e| CatalogError(format!("catalog.json did not parse: {e}")))?;
        Ok(catalog)
    }

    /// The apps this build can actually show: it has an entry, and it either names this
    /// platform or names none at all (an app still being prepared for one machine).
    pub fn visible(&self, platform: Option<Platform>) -> Vec<&AppEntry> {
        let renamed = self.apps.iter().any(|app| app.id == "matbo-hub");
        self.apps
            .iter()
            .filter(|app| !app.id.is_empty())
            .filter(|app| !(renamed && app.id == "appshub"))
            .filter(|app| match platform {
                Some(p) => app.supports(p),
                // No known platform: show everything rather than an empty window.
                None => true,
            })
            .collect()
    }

    /// The app the billboard leads with: the Hub itself when it is there, otherwise the first
    /// entry, so the top of the page is never blank.
    pub fn featured(&self) -> Option<&AppEntry> {
        self.apps
            .iter()
            .find(|a| a.id == "matbo-hub")
            .or_else(|| self.apps.first())
    }
}

impl Download {
    /// The repository this file is published in. FCP Archiver lives in its own repository, so an
    /// entry may name one; everything else comes from the Hub's own releases.
    pub fn repo<'a>(&'a self, fallback: &'a str) -> &'a str {
        self.extra
            .get("repo")
            .and_then(|value| value.as_str())
            .unwrap_or(fallback)
    }
}

impl AppEntry {
    /// What the card and the billboard call this app.
    pub fn title(&self) -> String {
        if !self.name.is_empty() {
            return self.name.clone();
        }
        self.id
            .split(['-', '_'])
            .filter(|word| !word.is_empty())
            .map(|word| {
                let mut letters = word.chars();
                match letters.next() {
                    Some(first) => first.to_uppercase().collect::<String>() + letters.as_str(),
                    None => String::new(),
                }
            })
            .collect::<Vec<_>>()
            .join(" ")
    }

    /// The one line under the title.
    pub fn subtitle(&self, _lang: Lang) -> &str {
        &self.description
    }

    /// The category, in the page's language.
    pub fn category(&self, lang: Lang) -> &str {
        match lang {
            Lang::Ar if !self.category_ar.is_empty() => &self.category_ar,
            _ => &self.category,
        }
    }

    /// The artwork a card draws, falling back to the hero art and then to the icon, so a card is
    /// never an empty box.
    pub fn card_art(&self) -> &str {
        first_non_empty(&[&self.card, &self.hero_card, &self.icon])
    }

    /// The artwork the billboard draws.
    pub fn hero_art(&self) -> &str {
        first_non_empty(&[&self.hero_card, &self.card, &self.icon])
    }

    /// Whether the catalog offers this app for a platform.
    pub fn supports(&self, platform: Platform) -> bool {
        self.platforms.is_empty()
            || self.platforms.iter().any(|key| key == platform.key())
    }

    /// This platform's files, when the catalog has them.
    pub fn download_for(&self, platform: Platform) -> Option<&Download> {
        self.downloads.get(platform.key())
    }

    /// The version this platform would install. The per-platform block wins over the top-level
    /// one, the way the shell reads it.
    pub fn version_for(&self, platform: Option<Platform>) -> &str {
        platform
            .and_then(|p| self.download_for(p))
            .map(|d| d.version.as_str())
            .filter(|v| !v.is_empty())
            .unwrap_or(&self.version)
    }

    /// True when `installed` is behind what the catalog offers here.
    pub fn has_update(&self, installed: &str, platform: Option<Platform>) -> bool {
        version::is_newer(self.version_for(platform), installed)
    }
}

fn first_non_empty<'a>(candidates: &[&'a str]) -> &'a str {
    candidates
        .iter()
        .copied()
        .find(|s| !s.is_empty())
        .unwrap_or("")
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_download_may_name_its_own_repository() {
        let json = br#"{"apps":[{"id":"fcp-archiver","version":"1.1","downloads":{
            "macos-arm64":{"asset":"FCP-Archiver-1.1.zip","sha256":"aa","repo":"magdy111/FCP-Archiver"}}}]}"#;
        let catalog = Catalog::parse(json).unwrap();
        let download = catalog.apps[0].downloads.get("macos-arm64").unwrap();
        assert_eq!(download.repo("magdy111/MatboHub"), "magdy111/FCP-Archiver");
        // An entry that names nothing is fetched from the Hub's own releases.
        let plain = br#"{"apps":[{"id":"transfer","version":"1.0.9","downloads":{
            "windows-x64":{"asset":"transfer-win-x64-1.0.9.zip","sha256":"bb"}}}]}"#;
        let catalog = Catalog::parse(plain).unwrap();
        let download = catalog.apps[0].downloads.get("windows-x64").unwrap();
        assert_eq!(download.repo("magdy111/MatboHub"), "magdy111/MatboHub");
    }

    const REAL: &str = include_str!("../../mh-ui/assets/catalog.json");

    #[test]
    fn the_real_catalog_parses() {
        let catalog = Catalog::parse(REAL.as_bytes()).expect("the published catalog must parse");
        assert!(catalog.apps.len() >= 4, "the catalog carries the Hub's apps");
        assert!(catalog.apps.iter().any(|a| a.id == "matbo-hub"));
    }

    #[test]
    fn windows_and_mac_see_different_apps() {
        let catalog = Catalog::parse(REAL.as_bytes()).unwrap();
        let win = catalog.visible(Some(Platform::WindowsX64));
        let mac = catalog.visible(Some(Platform::MacosArm64));
        assert!(win.iter().any(|a| a.id == "project-archiver"));
        assert!(mac.iter().any(|a| a.id == "matbo-hub"));
        // The Mac build of the Hub is listed for arm64 and nothing else in this catalog.
        let hub = catalog.apps.iter().find(|a| a.id == "matbo-hub").unwrap();
        assert!(hub.supports(Platform::MacosArm64));
    }

    #[test]
    fn an_unknown_field_does_not_break_the_parse() {
        let json = br#"{"generated":"x","apps":[{"id":"a","name":"A","version":"1.0.0","somethingNew":true}]}"#;
        let catalog = Catalog::parse(json).unwrap();
        assert_eq!(catalog.apps[0].title(), "A");
        assert!(catalog.apps[0].extra.contains_key("somethingNew"));
    }

    #[test]
    fn a_nameless_entry_still_reads_like_a_name() {
        let app = AppEntry { id: "video-assets".into(), ..Default::default() };
        assert_eq!(app.title(), "Video Assets");
        let named = AppEntry { id: "teleport".into(), name: "Teleport".into(), ..Default::default() };
        assert_eq!(named.title(), "Teleport");
    }

    #[test]
    fn the_hub_is_not_shown_twice_under_its_old_name() {
        let catalog = Catalog::parse(REAL.as_bytes()).unwrap();
        let ids: Vec<&str> = catalog.visible(None).iter().map(|a| a.id.as_str()).collect();
        assert!(ids.contains(&"matbo-hub"));
        assert!(!ids.contains(&"appshub"), "the legacy entry must step aside: {ids:?}");
    }

    #[test]
    fn art_falls_back_instead_of_going_blank() {
        let mut app = AppEntry { icon: "icon.png".into(), ..Default::default() };
        assert_eq!(app.card_art(), "icon.png");
        app.card = "card.png".into();
        assert_eq!(app.card_art(), "card.png");
        assert_eq!(app.hero_art(), "card.png");
    }

    #[test]
    fn updates_compare_against_the_platform_version() {
        let app = AppEntry {
            version: "9.9.9".into(),
            downloads: BTreeMap::from([(
                "windows-x64".to_string(),
                Download { version: "0.2.15".into(), ..Default::default() },
            )]),
            ..Default::default()
        };
        assert_eq!(app.version_for(Some(Platform::WindowsX64)), "0.2.15");
        assert!(app.has_update("0.2.14", Some(Platform::WindowsX64)));
        assert!(!app.has_update("0.2.15", Some(Platform::WindowsX64)));
    }

    #[test]
    fn the_hub_updates_itself_from_the_same_catalog() {
        let text = r#"{"apps":[
          {"id":"matbo-hub","version":"0.3.0","platforms":["windows-x64"],
           "downloads":{"windows-x64":{"asset":"hub-0.3.0.zip","url":"https://example/hub.zip","sha256":"ab"}}}
        ]}"#;
        let catalog = Catalog::parse(text.as_bytes()).expect("a catalog");
        let found = catalog.hub_update(Platform::WindowsX64, "0.2.19").expect("an update");
        assert_eq!(found.version, "0.3.0");
        // The same version, or an older one, is not an update.
        assert!(catalog.hub_update(Platform::WindowsX64, "0.3.0").is_none());
        assert!(catalog.hub_update(Platform::WindowsX64, "0.4.0").is_none());
        // A platform with no files is not an update either: there would be nothing to install.
        assert!(catalog.hub_update(Platform::MacosArm64, "0.2.19").is_none());
    }
}
