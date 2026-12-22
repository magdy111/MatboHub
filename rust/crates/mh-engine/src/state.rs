//! What the Hub remembers about the machine: which app, which version, where it is, and what it
//! replaced. Written to one small JSON file, replaced atomically so a crash mid-write cannot
//! leave a file that will not parse.

use std::collections::BTreeMap;
use std::fs;
use std::path::{Path, PathBuf};

use serde::{Deserialize, Serialize};

use crate::EngineError;

/// One installed app.
#[derive(Debug, Clone, Default, Deserialize, Serialize)]
#[serde(rename_all = "camelCase", default)]
pub struct InstalledApp {
    pub id: String,
    pub version: String,
    pub path: PathBuf,
    /// The version this one replaced, still on disk.
    pub previous: Option<String>,
    /// Seconds since the Unix epoch, as text, so the file stays readable.
    pub installed_at: String,
}

/// Every app the Hub put on this machine.
#[derive(Debug, Clone, Default, Deserialize, Serialize)]
#[serde(default)]
pub struct Registry {
    pub apps: BTreeMap<String, InstalledApp>,
}

/// The shape the WebView build writes: a bare map of app id to its own record, with
/// `previousVersion` and an ISO `installedAt`. Reading it means the Rust Hub opens with the apps
/// the person already has instead of offering to install everything again.
#[derive(Debug, Clone, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
struct LegacyApp {
    version: String,
    path: String,
    sha256: String,
    previous_version: String,
    installed_at: Option<String>,
}

impl Registry {
    pub fn load(path: &Path) -> Registry {
        let Ok(bytes) = fs::read(path) else {
            return Registry::default();
        };
        // This build's own file first.
        if let Ok(registry) = serde_json::from_slice::<Registry>(&bytes) {
            if !registry.apps.is_empty() {
                return registry;
            }
        }
        // Then the WebView build's file, which is a bare map.
        if let Ok(legacy) = serde_json::from_slice::<BTreeMap<String, LegacyApp>>(&bytes) {
            let mut registry = Registry::default();
            for (id, app) in legacy {
                if id.is_empty() || app.version.is_empty() {
                    continue;
                }
                registry.apps.insert(
                    id.clone(),
                    InstalledApp {
                        id,
                        version: app.version,
                        path: PathBuf::from(app.path),
                        previous: Some(app.previous_version).filter(|version| !version.is_empty()),
                        installed_at: app.installed_at.unwrap_or_default(),
                    },
                );
            }
            return registry;
        }
        Registry::default()
    }

    pub fn save(&self, path: &Path) -> Result<(), EngineError> {
        if let Some(parent) = path.parent() {
            fs::create_dir_all(parent)?;
        }
        let bytes = serde_json::to_vec_pretty(self).map_err(|e| EngineError::Io(e.to_string()))?;
        let temporary = path.with_extension("json.tmp");
        fs::write(&temporary, &bytes)?;
        fs::rename(&temporary, path)?;
        Ok(())
    }

    pub fn version_of(&self, id: &str) -> Option<&str> {
        self.apps.get(id).map(|app| app.version.as_str())
    }

    pub fn is_installed(&self, id: &str) -> bool {
        self.apps.contains_key(id)
    }

    pub fn record(&mut self, app: InstalledApp) {
        self.apps.insert(app.id.clone(), app);
    }

    pub fn forget(&mut self, id: &str) {
        self.apps.remove(id);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn temp(name: &str) -> PathBuf {
        let dir = std::env::temp_dir().join(format!("mh-state-{name}-{}", std::process::id()));
        let _ = fs::remove_dir_all(&dir);
        fs::create_dir_all(&dir).unwrap();
        dir
    }

    #[test]
    fn what_is_written_is_read_back() {
        let dir = temp("roundtrip");
        let path = dir.join("installed.json");
        let mut registry = Registry::default();
        registry.record(InstalledApp {
            id: "teleport".into(),
            version: "1.0.9".into(),
            path: PathBuf::from("/apps/teleport"),
            previous: Some("1.0.7".into()),
            installed_at: "0".into(),
        });
        registry.save(&path).unwrap();

        let read = Registry::load(&path);
        assert_eq!(read.version_of("teleport"), Some("1.0.9"));
        assert!(read.is_installed("teleport"));
    }

    #[test]
    fn the_webview_builds_file_is_read_as_it_is() {
        let dir = temp("legacy");
        let path = dir.join("installed.json");
        fs::write(
            &path,
            br#"{
              "transfer": { "version": "1.0.9", "path": "C:/MatboHub/apps/transfer",
                            "sha256": "abc", "previousVersion": "1.0.7", "installedAt": "2026-12-07T09:00:00+00:00" },
              "video-assets": { "version": "0.1.8", "path": "C:/MatboHub/apps/video-assets" }
            }"#,
        )
        .unwrap();

        let registry = Registry::load(&path);
        assert_eq!(registry.version_of("transfer"), Some("1.0.9"));
        assert_eq!(registry.version_of("video-assets"), Some("0.1.8"));
        assert_eq!(registry.apps.get("transfer").unwrap().previous.as_deref(), Some("1.0.7"));
    }

    #[test]
    fn a_broken_file_is_an_empty_registry_not_a_crash() {
        let dir = temp("broken");
        let path = dir.join("installed.json");
        fs::write(&path, b"{not json").unwrap();
        let registry = Registry::load(&path);
        assert!(registry.apps.is_empty());
    }
}
