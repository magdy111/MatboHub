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

impl Registry {
    pub fn load(path: &Path) -> Registry {
        match fs::read(path) {
            Ok(bytes) => serde_json::from_slice(&bytes).unwrap_or_default(),
            Err(_) => Registry::default(),
        }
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
    fn a_broken_file_is_an_empty_registry_not_a_crash() {
        let dir = temp("broken");
        let path = dir.join("installed.json");
        fs::write(&path, b"{not json").unwrap();
        let registry = Registry::load(&path);
        assert!(registry.apps.is_empty());
    }
}
