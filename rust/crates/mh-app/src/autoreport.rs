//! The reports the Hub sends by itself: the ledger on disk, and the one place that decides
//! whether a failure goes now, waits for a later start, or is dropped as already reported.
//!
//! What goes is exactly what the button sends, plus one line saying what failed. Nothing here
//! reads anything about any other program.

use std::path::{Path, PathBuf};

use mh_core::autoreport::Ledger;

/// Where the ledger lives, beside the settings.
pub fn ledger_path(data: &Path) -> PathBuf {
    data.join("autoreport.json")
}

pub fn load(path: &Path) -> Ledger {
    std::fs::read(path)
        .ok()
        .and_then(|bytes| serde_json::from_slice(&bytes).ok())
        .unwrap_or_default()
}

pub fn save(path: &Path, ledger: &Ledger) {
    if let Some(parent) = path.parent() {
        let _ = std::fs::create_dir_all(parent);
    }
    match serde_json::to_vec_pretty(ledger) {
        Ok(bytes) => {
            let temporary = path.with_extension("json.tmp");
            if std::fs::write(&temporary, &bytes).is_ok() {
                if let Err(error) = std::fs::rename(&temporary, path) {
                    crate::logging::warn(format!("reports: the ledger was not written ({error})"));
                }
            }
        }
        Err(error) => crate::logging::warn(format!("reports: the ledger was not written ({error})")),
    }
}

/// The key a failure is remembered by. The same failure twice is one report, so the key has to be
/// the failure itself: the kind, the app, and the line that says what went wrong.
pub fn key(kind: &str, app_id: &str, detail: &str) -> String {
    let detail: String = detail.trim().chars().take(120).collect();
    format!("{kind}:{app_id}:{detail}")
}
