//! Updating the Hub itself, from the catalog the Hub already reads.
//!
//! The download and the check are the ones used for any app, and the last step is the small
//! script in `mh_platform::self_update`: a running program cannot replace its own files, so it
//! leaves a script behind that does it once this process is gone.
//!
//! What this module adds is the part in between: unpacking the new build somewhere safe, and
//! deciding what the swap actually moves - a single file on Windows, a whole bundle on macOS.

use std::path::{Path, PathBuf};

use mh_core::catalog::{AppEntry, Download};
use mh_core::platform::Platform;

use crate::install::extract_zip;

/// What a finished staging leaves: the new build, ready to be moved into place.
#[derive(Debug, Clone)]
pub struct Staged {
    pub version: String,
    /// The folder the new build was unpacked into.
    pub folder: PathBuf,
    /// The thing that replaces the old one: the exe on Windows, the bundle on macOS.
    pub replacing: PathBuf,
    /// What to start afterwards.
    pub relaunch: PathBuf,
}

/// Where a download of this version is kept while it is being fetched.
pub fn archive_path(work: &Path, version: &str) -> PathBuf {
    work.join(format!("hub-{version}.zip"))
}

/// Where the new build is unpacked.
pub fn staging_path(work: &Path, version: &str) -> PathBuf {
    work.join(format!("staged-{version}"))
}

/// The download for this machine, if the catalog has one.
pub fn download_for<'a>(entry: &'a AppEntry, platform: Platform) -> Option<&'a Download> {
    entry.download_for(platform)
}

/// Unpacks a downloaded build and works out what the swap has to move.
///
/// The archive is a zip of the app folder the release published, so the exe is looked for inside
/// it rather than assumed to be at the top: a release that wraps everything in one folder is
/// still a release.
pub fn stage(zip: &Path, work: &Path, version: &str, exe: &str) -> Result<Staged, String> {
    let folder = staging_path(work, version);
    let _ = std::fs::remove_dir_all(&folder);
    extract_zip(zip, &folder).map_err(|e| e.to_string())?;

    let replacing = find(&folder, exe).ok_or_else(|| {
        format!("the new build has no {exe} in it, so there is nothing to put in place")
    })?;
    let relaunch = replacing.clone();
    Ok(Staged {
        version: version.to_string(),
        folder,
        replacing,
        relaunch,
    })
}

/// Finds a file by name anywhere inside `root`, shallowest first, so a build that wraps itself in
/// one folder is found before a copy that happens to sit deeper.
fn find(root: &Path, name: &str) -> Option<PathBuf> {
    let mut level = vec![root.to_path_buf()];
    while !level.is_empty() {
        let mut next = Vec::new();
        for folder in &level {
            let entries = std::fs::read_dir(folder).ok()?;
            for entry in entries.flatten() {
                let path = entry.path();
                if path.is_dir() {
                    next.push(path);
                } else if path
                    .file_name()
                    .map(|file| file.eq_ignore_ascii_case(name))
                    .unwrap_or(false)
                {
                    return Some(path);
                }
            }
        }
        level = next;
    }
    None
}

#[cfg(test)]
mod tests {
    use super::*;

    fn scratch(name: &str) -> PathBuf {
        let dir = std::env::temp_dir().join(format!("mh-selfupdate-{name}-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).unwrap();
        dir
    }

    fn zip_of(dir: &Path, inside: &str, file: &str) -> PathBuf {
        let path = dir.join("build.zip");
        let handle = std::fs::File::create(&path).unwrap();
        let mut zip = zip::ZipWriter::new(handle);
        let options = zip::write::SimpleFileOptions::default();
        zip.start_file(format!("{inside}{file}"), options).unwrap();
        use std::io::Write;
        zip.write_all(b"binary").unwrap();
        zip.finish().unwrap();
        path
    }

    #[test]
    fn a_build_that_wraps_itself_in_one_folder_is_still_found() {
        let dir = scratch("wrapped");
        let zip = zip_of(&dir, "MatboHub-win/", "matbohub.exe");
        let staged = stage(&zip, &dir, "0.3.0", "matbohub.exe").expect("a staged build");
        assert!(staged.replacing.is_file(), "the exe was not found");
        assert_eq!(staged.replacing.file_name().unwrap(), "matbohub.exe");
        assert!(staged.relaunch.is_file(), "nothing to start afterwards");
        assert_eq!(staged.version, "0.3.0");
    }

    #[test]
    fn a_build_without_the_program_is_refused_rather_than_staged() {
        let dir = scratch("missing");
        let zip = zip_of(&dir, "", "readme.txt");
        let error = stage(&zip, &dir, "0.3.0", "matbohub.exe").unwrap_err();
        assert!(error.contains("matbohub.exe"), "the message does not say what is missing: {error}");
    }

    #[test]
    fn the_places_are_named_after_the_version_so_two_builds_never_mix() {
        let work = Path::new("/tmp/work");
        assert_eq!(archive_path(work, "0.3.0"), Path::new("/tmp/work/hub-0.3.0.zip"));
        assert_ne!(staging_path(work, "0.3.0"), staging_path(work, "0.4.0"));
    }
}
