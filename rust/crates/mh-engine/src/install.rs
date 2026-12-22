//! Putting an app on the disk, and taking it back off again.
//!
//! The order matters and it is always the same: unpack beside the target, check what came out,
//! move the current version aside, move the new one in, and only then delete the old one. If any
//! step fails the previous version is put back, because a machine with the old app is worth more
//! than a machine with half of a new one.

use std::fs::{self, File};
use std::io;
use std::path::{Path, PathBuf};

use crate::EngineError;

/// What an install left behind.
#[derive(Debug, Clone)]
pub struct Installed {
    /// Where the app now lives.
    pub target: PathBuf,
    /// The version it replaced, kept so a bad build can be undone.
    pub previous: Option<PathBuf>,
}

/// Unpacks a zip into `destination`, refusing anything that would write outside it.
pub fn extract_zip(archive: &Path, destination: &Path) -> Result<(), EngineError> {
    let file = File::open(archive).map_err(|e| EngineError::Io(format!("{}: {e}", archive.display())))?;
    let mut zip = zip::ZipArchive::new(file).map_err(|e| EngineError::Archive(e.to_string()))?;
    fs::create_dir_all(destination)?;

    for index in 0..zip.len() {
        let mut entry = zip.by_index(index).map_err(|e| EngineError::Archive(e.to_string()))?;
        // `enclosed_name` is the guard: an entry called `../../windows/system32/x.dll` answers
        // None here and is skipped rather than written.
        let Some(relative) = entry.enclosed_name() else {
            return Err(EngineError::Archive(format!(
                "the archive carries an entry that points outside the app folder: {}",
                entry.name()
            )));
        };
        let out = destination.join(relative);
        if entry.is_dir() {
            fs::create_dir_all(&out)?;
            continue;
        }
        if let Some(parent) = out.parent() {
            fs::create_dir_all(parent)?;
        }
        let mut writer = File::create(&out)?;
        io::copy(&mut entry, &mut writer).map_err(|e| EngineError::Io(e.to_string()))?;
    }
    Ok(())
}

/// Moves the staged build into place, keeping the one that was there under `keep_at`.
pub fn swap_in(staged: &Path, target: &Path, keep_at: &Path) -> Result<Installed, EngineError> {
    if !staged.exists() {
        return Err(EngineError::Io(format!("nothing to install at {}", staged.display())));
    }
    if let Some(parent) = target.parent() {
        fs::create_dir_all(parent)?;
    }

    let previous = if target.exists() {
        if keep_at.exists() {
            fs::remove_dir_all(keep_at)?;
        }
        fs::rename(target, keep_at)?;
        Some(keep_at.to_path_buf())
    } else {
        None
    };

    if let Err(error) = fs::rename(staged, target) {
        // Put the old one back before reporting: a failed update must not leave a gap.
        if let Some(previous_path) = &previous {
            let _ = fs::rename(previous_path, target);
        }
        return Err(EngineError::Io(format!("could not move the new version into place: {error}")));
    }

    Ok(Installed { target: target.to_path_buf(), previous })
}

/// Puts the previous version back, for when the new one will not start.
pub fn roll_back(target: &Path, previous: &Path) -> Result<(), EngineError> {
    if !previous.exists() {
        return Err(EngineError::Io(format!("there is no previous version at {}", previous.display())));
    }
    let failed = target.with_extension("failed");
    if failed.exists() {
        fs::remove_dir_all(&failed)?;
    }
    if target.exists() {
        fs::rename(target, &failed)?;
    }
    fs::rename(previous, target)?;
    Ok(())
}

/// The folder name an app's versions live under, e.g. `MatboHub/apps/teleport/1.0.9`.
pub fn version_dir(root: &Path, app_id: &str, version: &str) -> PathBuf {
    root.join("apps").join(app_id).join(version)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::io::Write;
    use zip::write::SimpleFileOptions;

    fn temp(name: &str) -> PathBuf {
        let dir = std::env::temp_dir().join(format!("mh-install-{name}-{}", std::process::id()));
        let _ = fs::remove_dir_all(&dir);
        fs::create_dir_all(&dir).unwrap();
        dir
    }

    fn make_zip(path: &Path, entries: &[(&str, &str)]) {
        let file = File::create(path).unwrap();
        let mut writer = zip::ZipWriter::new(file);
        let options = SimpleFileOptions::default();
        for (name, body) in entries {
            writer.start_file(*name, options).unwrap();
            writer.write_all(body.as_bytes()).unwrap();
        }
        writer.finish().unwrap();
    }

    #[test]
    fn a_zip_unpacks_where_it_should() {
        let dir = temp("unpack");
        let archive = dir.join("app.zip");
        make_zip(&archive, &[("MatboHub.exe", "binary"), ("ui/app.css", "body{}")]);

        let out = dir.join("out");
        extract_zip(&archive, &out).unwrap();
        assert_eq!(fs::read_to_string(out.join("MatboHub.exe")).unwrap(), "binary");
        assert!(out.join("ui/app.css").exists());
    }

    #[test]
    fn an_entry_that_climbs_out_is_refused() {
        let dir = temp("escape");
        let archive = dir.join("evil.zip");
        make_zip(&archive, &[("../escaped.txt", "nope")]);

        let out = dir.join("out");
        let outcome = extract_zip(&archive, &out);
        assert!(outcome.is_err(), "a path that leaves the app folder must fail the install");
        assert!(!dir.join("escaped.txt").exists());
    }

    #[test]
    fn a_swap_keeps_the_version_it_replaced() {
        let dir = temp("swap");
        let target = dir.join("app");
        fs::create_dir_all(&target).unwrap();
        fs::write(target.join("old.txt"), "old").unwrap();

        let staged = dir.join("staged");
        fs::create_dir_all(&staged).unwrap();
        fs::write(staged.join("new.txt"), "new").unwrap();

        let keep = dir.join("app.previous");
        let installed = swap_in(&staged, &target, &keep).unwrap();

        assert!(target.join("new.txt").exists());
        assert!(installed.previous.unwrap().join("old.txt").exists());
    }

    #[test]
    fn rolling_back_puts_the_old_one_where_the_new_one_was() {
        let dir = temp("rollback");
        let target = dir.join("app");
        let previous = dir.join("app.previous");
        fs::create_dir_all(&target).unwrap();
        fs::write(target.join("broken.txt"), "broken").unwrap();
        fs::create_dir_all(&previous).unwrap();
        fs::write(previous.join("good.txt"), "good").unwrap();

        roll_back(&target, &previous).unwrap();
        assert!(target.join("good.txt").exists());
        assert!(!target.join("broken.txt").exists());
    }

    #[test]
    fn versions_live_in_their_own_folder() {
        let path = version_dir(Path::new("C:/MatboHub"), "teleport", "1.0.9");
        assert!(path.ends_with("apps/teleport/1.0.9") || path.ends_with("apps\\teleport\\1.0.9"));
    }
}
