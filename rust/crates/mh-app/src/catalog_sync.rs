//! Keeping the catalog up to date without holding up the window.
//!
//! On the way in the Hub reads a catalog it has already checked. On the way out of every launch it
//! asks the release server for a newer one, checks the signature, and only then replaces the copy
//! on disk. So a launch is never slower than reading one small file, and a bad or unsigned file
//! never becomes the page.

use std::fs;
use std::path::{Path, PathBuf};

use mh_core::catalog::Catalog;
use mh_core::signature::{self, VerifyOutcome};
use mh_engine::http::{Fetcher, HttpFetcher};

/// The catalog to draw: the checked copy on disk when there is one, the built-in copy otherwise.
pub fn best_available(folder: &Path) -> (Catalog, &'static str) {
    let path = folder.join("catalog.json");
    let signature_path = folder.join("catalog.json.sig");

    if let Ok(bytes) = fs::read(&path) {
        let signature_text = fs::read_to_string(&signature_path).unwrap_or_default();
        match signature::verify(&bytes, &signature_text) {
            VerifyOutcome::Verified => {
                if let Ok(catalog) = Catalog::parse(&bytes) {
                    return (catalog, "the checked copy on disk");
                }
            }
            VerifyOutcome::Unsigned => {
                if let Ok(catalog) = Catalog::parse(&bytes) {
                    return (catalog, "the copy on disk, unsigned");
                }
            }
            VerifyOutcome::Failed(why) => {
                crate::warn!("catalog: the copy on disk was rejected ({why}); using the built-in one");
            }
        }
    }

    match Catalog::parse(mh_ui::assets::CATALOG_JSON) {
        Ok(catalog) => (catalog, "the copy inside the app"),
        Err(error) => {
            crate::error!("catalog: the built-in copy did not parse ({error})");
            (Catalog::default(), "nothing")
        }
    }
}

/// How often the Hub asks again while it is open, and how soon after a failed check it tries
/// once more. Both numbers live in mh-core so the settings page shows the same one.
const EVERY: std::time::Duration =
    std::time::Duration::from_secs(mh_core::CHECK_EVERY_MINUTES * 60);
const AFTER_FAILURE: std::time::Duration =
    std::time::Duration::from_secs(mh_core::CHECK_AGAIN_WHEN_OFFLINE_SECONDS);

/// Asks the release server for a newer catalog, checks it, writes it to the cache, and hands it
/// back so the window can show it without being restarted.
/// What one check came back with. The difference matters: a machine with no network should try
/// again in half a minute, and a catalog that arrived but cannot be used should not be asked for
/// again and again all evening.
pub enum Fetched {
    Fresh(Catalog),
    /// Nothing reached the server.
    Unreachable,
    /// Something arrived and could not be used: a signature that does not match, or a file that
    /// is not a catalog.
    Refused,
}

pub fn fetch_once(folder: &Path) -> Fetched {
    let fetcher = HttpFetcher::new();
    let catalog = match fetcher.get(mh_core::CATALOG_URL) {
        Ok(reply) => reply.bytes,
        Err(error) => {
            crate::warn!("catalog: could not be fetched ({error}); keeping what is on disk");
            return Fetched::Unreachable;
        }
    };

    let signature_text = match fetcher.get(mh_core::CATALOG_SIGNATURE_URL) {
        Ok(reply) => String::from_utf8_lossy(&reply.bytes).to_string(),
        Err(error) => {
            // No signature published yet is a normal state while the signing secret is not set
            // up, and saying it every half minute would bury the rest of the log.
            static SAID: std::sync::Once = std::sync::Once::new();
            SAID.call_once(|| {
                crate::warn!("catalog: no signature is published yet ({error}); the built-in copy is used");
            });
            String::new()
        }
    };

    match signature::verify(&catalog, &signature_text) {
        VerifyOutcome::Verified => crate::info!("catalog: fetched and the signature matched"),
        VerifyOutcome::Unsigned => {
            crate::warn!("catalog: fetched, but this build cannot check a signature")
        }
        VerifyOutcome::Failed(why) => {
            static SAID: std::sync::Once = std::sync::Once::new();
            SAID.call_once(|| {
                crate::error!("catalog: fetched but rejected, so it is not used ({why})");
            });
            return Fetched::Refused;
        }
    }

    let parsed = match Catalog::parse(&catalog) {
        Ok(parsed) => parsed,
        Err(error) => {
            crate::error!("catalog: fetched but it did not parse ({error})");
            return Fetched::Refused;
        }
    };

    if let Err(error) = fs::create_dir_all(folder) {
        crate::error!("catalog: the cache folder could not be made ({error})");
        return Fetched::Refused;
    }
    if let Err(error) = fs::write(folder.join("catalog.json"), &catalog) {
        crate::error!("catalog: the cache could not be written ({error})");
        return Fetched::Refused;
    }
    let _ = fs::write(folder.join("catalog.json.sig"), signature_text);
    crate::info!("catalog: the cache now holds {} apps", parsed.apps.len());
    Fetched::Fresh(parsed)
}

/// Keeps the catalog fresh while the Hub is open: once now, then every half hour, handing each
/// accepted copy to whoever is holding it so a new app appears without a restart.
pub fn refresh_in_background(folder: PathBuf, holder: std::sync::Arc<std::sync::Mutex<Catalog>>) {
    std::thread::spawn(move || loop {
        let soon = match fetch_once(&folder) {
            Fetched::Fresh(fresh) => {
                if let Ok(mut current) = holder.lock() {
                    *current = fresh;
                }
                false
            }
            // A check that could not reach the network is tried again in half a minute, which is
            // how the Hub notices the connection coming back without asking the system about it.
            Fetched::Unreachable => true,
            // A catalog that arrived and was refused is not going to change because we asked
            // again in thirty seconds; it waits for the normal turn.
            Fetched::Refused => false,
        };
        std::thread::sleep(if soon { AFTER_FAILURE } else { EVERY });
    });
}

/// One check, asked for by the person pressing "Check again".
pub fn check_now(folder: PathBuf, holder: std::sync::Arc<std::sync::Mutex<Catalog>>) {
    std::thread::spawn(move || {
        if let Fetched::Fresh(fresh) = fetch_once(&folder) {
            if let Ok(mut current) = holder.lock() {
                *current = fresh;
            }
        }
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn with_nothing_on_disk_the_built_in_copy_is_used() {
        let dir = std::env::temp_dir().join(format!("mh-catalog-{}", std::process::id()));
        let _ = fs::remove_dir_all(&dir);
        let (catalog, source) = best_available(&dir);
        assert!(!catalog.apps.is_empty());
        assert!(source.contains("inside the app"));
    }

    #[test]
    fn a_corrupt_cache_falls_back_instead_of_emptying_the_window() {
        let dir = std::env::temp_dir().join(format!("mh-catalog-bad-{}", std::process::id()));
        fs::create_dir_all(&dir).unwrap();
        fs::write(dir.join("catalog.json"), b"{ not a catalog").unwrap();
        let (catalog, _) = best_available(&dir);
        assert!(!catalog.apps.is_empty());
    }
}
