//! One install, start to finish, in the order that keeps the machine usable at every step.
//!
//! The pieces are in `download` and `install`; this file is the order they run in and the one
//! place that knows where apps live. An install that fails anywhere leaves the version that was
//! already there exactly where it was.

use std::path::{Path, PathBuf};
use std::sync::atomic::AtomicBool;

use crate::download::{self, Progress};
use crate::http::Fetcher;
use crate::install::{self, Installed};
use crate::EngineError;

/// Everything needed to put one version of one app on the machine.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct InstallPlan {
    pub app_id: String,
    pub version: String,
    /// Where the file comes from.
    pub url: String,
    /// What the catalog says its SHA-256 is. An empty string means the catalog did not say, and
    /// the install is refused rather than trusted.
    pub sha256: String,
    /// The file's name on the release, used for the file on disk.
    pub asset_name: String,
}

impl InstallPlan {
    /// A plan that can actually be run: an id, a version, a place to fetch from and a checksum.
    pub fn is_runnable(&self) -> bool {
        !self.app_id.is_empty()
            && !self.version.is_empty()
            && !self.url.is_empty()
            && !self.sha256.is_empty()
    }

    /// The file name this download is kept under, with anything that could climb out of the
    /// downloads folder removed.
    pub fn safe_file_name(&self) -> String {
        let name = self
            .asset_name
            .rsplit(['/', '\\'])
            .next()
            .unwrap_or("download.zip")
            .to_string();
        if name.is_empty() || name == "." || name == ".." {
            format!("{}-{}.zip", self.app_id, self.version)
        } else {
            name
        }
    }
}

/// Where the install has got to. The window draws this, so every step has a name.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Stage {
    Downloading(Progress),
    Checking,
    Unpacking,
    Swapping,
    Done,
    /// Stopped at the person's request.
    Cancelled,
    Failed(String),
}

impl Stage {
    pub fn is_finished(&self) -> bool {
        matches!(self, Stage::Done | Stage::Cancelled | Stage::Failed(_))
    }
}

/// The folders an install needs.
#[derive(Debug, Clone)]
pub struct Locations {
    /// Where apps live: `<root>/apps/<id>` is one app, `<root>/apps/<id>.previous` the one it
    /// replaced. On Windows this is `C:\Program Files\MatboHub`, the same root the WebView build
    /// uses, so an install made by one is visible to the other.
    pub root: PathBuf,
    /// Where downloads wait, in the Hub's own data folder.
    pub downloads: PathBuf,
    /// Where a version is unpacked before it is swapped in. Must be on the same volume as `root`,
    /// because the swap is a rename and a rename cannot cross volumes.
    pub staging: PathBuf,
}

impl Locations {
    pub fn app_dir(&self, app_id: &str) -> PathBuf {
        self.root.join("apps").join(app_id)
    }

    pub fn previous_dir(&self, app_id: &str) -> PathBuf {
        self.root.join("apps").join(format!("{app_id}.previous"))
    }
}

/// Runs one install, reporting each stage as it starts.
pub fn install(
    plan: &InstallPlan,
    locations: &Locations,
    fetcher: &dyn Fetcher,
    cancel: &AtomicBool,
    on_stage: &mut dyn FnMut(Stage),
) -> Result<Installed, EngineError> {
    if !plan.is_runnable() {
        let why = "the catalog entry has no download, no version or no checksum".to_string();
        on_stage(Stage::Failed(why.clone()));
        return Err(EngineError::Archive(why));
    }

    let archive = locations.downloads.join(plan.safe_file_name());
    let downloaded = match download::download_many(
        fetcher,
        &plan.url,
        &archive,
        &plan.sha256,
        cancel,
        |progress| on_stage(Stage::Downloading(progress)),
    ) {
        Ok(path) => path,
        Err(EngineError::Cancelled) => {
            on_stage(Stage::Cancelled);
            return Err(EngineError::Cancelled);
        }
        Err(error) => {
            on_stage(Stage::Failed(error.to_string()));
            return Err(error);
        }
    };

    on_stage(Stage::Checking);
    if let Err(error) = download::sha256_file(&downloaded) {
        on_stage(Stage::Failed(error.to_string()));
        return Err(error);
    }

    on_stage(Stage::Unpacking);
    let staged = locations
        .staging
        .join(format!("{}-{}", plan.app_id, plan.version));
    if staged.exists() {
        let _ = std::fs::remove_dir_all(&staged);
    }
    if let Err(error) = install::extract_zip(&downloaded, &staged) {
        let _ = std::fs::remove_dir_all(&staged);
        on_stage(Stage::Failed(error.to_string()));
        return Err(error);
    }

    on_stage(Stage::Swapping);
    let target = locations.app_dir(&plan.app_id);
    let previous = locations.previous_dir(&plan.app_id);
    match install::swap_in(&staged, &target, &previous) {
        Ok(installed) => {
            let _ = std::fs::remove_file(&downloaded);
            on_stage(Stage::Done);
            Ok(installed)
        }
        Err(error) => {
            let _ = std::fs::remove_dir_all(&staged);
            on_stage(Stage::Failed(error.to_string()));
            Err(error)
        }
    }
}

/// Puts the version that was replaced back, for a build that will not start.
pub fn roll_back(app_id: &str, locations: &Locations) -> Result<(), EngineError> {
    install::roll_back(&locations.app_dir(app_id), &locations.previous_dir(app_id))
}

/// True when this app already has a previous version on disk that could be restored.
pub fn can_roll_back(app_id: &str, locations: &Locations) -> bool {
    locations.previous_dir(app_id).exists()
}

/// The path an installed app's folder should have.
pub fn app_folder(app_id: &str, locations: &Locations) -> PathBuf {
    locations.app_dir(app_id)
}

/// Reads a folder name out of a path, for a log line.
pub fn folder_name(path: &Path) -> String {
    path.file_name()
        .map(|name| name.to_string_lossy().to_string())
        .unwrap_or_default()
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::download::sha256_bytes;
    use crate::http::testing::MemoryFetcher;
    use std::fs;
    use std::io::Write;
    use zip::write::SimpleFileOptions;

    fn temp(name: &str) -> PathBuf {
        let dir = std::env::temp_dir().join(format!("mh-installer-{name}-{}", std::process::id()));
        let _ = fs::remove_dir_all(&dir);
        fs::create_dir_all(&dir).unwrap();
        dir
    }

    fn zip_bytes(entries: &[(&str, &str)]) -> Vec<u8> {
        let mut buffer = std::io::Cursor::new(Vec::new());
        {
            let mut writer = zip::ZipWriter::new(&mut buffer);
            let options = SimpleFileOptions::default();
            for (name, body) in entries {
                writer.start_file(*name, options).unwrap();
                writer.write_all(body.as_bytes()).unwrap();
            }
            writer.finish().unwrap();
        }
        buffer.into_inner()
    }

    fn locations(dir: &Path) -> Locations {
        Locations {
            root: dir.join("root"),
            downloads: dir.join("downloads"),
            staging: dir.join("staging"),
        }
    }

    fn plan(bytes: &[u8]) -> InstallPlan {
        InstallPlan {
            app_id: "transfer".into(),
            version: "1.0.9".into(),
            url: "https://example.test/transfer.zip".into(),
            sha256: sha256_bytes(bytes),
            asset_name: "transfer.zip".into(),
        }
    }

    #[test]
    fn an_install_lands_in_the_apps_folder_and_says_so() {
        let dir = temp("happy");
        let bytes = zip_bytes(&[("Transfer.exe", "binary"), ("readme.txt", "hello")]);
        let fetcher = MemoryFetcher::new().with("https://example.test/transfer.zip", bytes.clone());
        let plan = plan(&bytes);
        let places = locations(&dir);
        let mut stages = Vec::new();

        let installed = install(&plan, &places, &fetcher, &AtomicBool::new(false), &mut |stage| {
            stages.push(stage)
        })
        .unwrap();

        assert_eq!(fs::read_to_string(installed.target.join("Transfer.exe")).unwrap(), "binary");
        assert!(installed.previous.is_none(), "the first install replaces nothing");
        assert!(stages.iter().any(|s| matches!(s, Stage::Downloading(_))));
        assert_eq!(stages.last(), Some(&Stage::Done));
        assert!(!places.downloads.join("transfer.zip").exists(), "the download is cleaned up");
    }

    #[test]
    fn a_second_install_keeps_the_one_it_replaced() {
        let dir = temp("upgrade");
        let places = locations(&dir);
        let first = zip_bytes(&[("app.exe", "old")]);
        let second = zip_bytes(&[("app.exe", "new")]);

        let fetcher = MemoryFetcher::new()
            .with("https://example.test/old.zip", first.clone())
            .with("https://example.test/new.zip", second.clone());

        let mut old_plan = plan(&first);
        old_plan.url = "https://example.test/old.zip".into();
        install(&old_plan, &places, &fetcher, &AtomicBool::new(false), &mut |_| {}).unwrap();

        let mut new_plan = plan(&second);
        new_plan.url = "https://example.test/new.zip".into();
        new_plan.version = "1.1.0".into();
        install(&new_plan, &places, &fetcher, &AtomicBool::new(false), &mut |_| {}).unwrap();

        assert_eq!(fs::read_to_string(places.app_dir("transfer").join("app.exe")).unwrap(), "new");
        assert_eq!(
            fs::read_to_string(places.previous_dir("transfer").join("app.exe")).unwrap(),
            "old"
        );
        assert!(can_roll_back("transfer", &places));

        roll_back("transfer", &places).unwrap();
        assert_eq!(fs::read_to_string(places.app_dir("transfer").join("app.exe")).unwrap(), "old");
    }

    #[test]
    fn a_file_that_fails_its_check_never_touches_the_installed_app() {
        let dir = temp("tampered");
        let places = locations(&dir);
        let good = zip_bytes(&[("app.exe", "old")]);
        let fetcher = MemoryFetcher::new()
            .with("https://example.test/old.zip", good.clone())
            .with("https://example.test/bad.zip", b"not the file".to_vec());
        let mut old_plan = plan(&good);
        old_plan.url = "https://example.test/old.zip".into();
        install(&old_plan, &places, &fetcher, &AtomicBool::new(false), &mut |_| {}).unwrap();

        let mut bad_plan = plan(&good);
        bad_plan.url = "https://example.test/bad.zip".into();
        let outcome = install(&bad_plan, &places, &fetcher, &AtomicBool::new(false), &mut |_| {});

        assert!(outcome.is_err());
        assert_eq!(fs::read_to_string(places.app_dir("transfer").join("app.exe")).unwrap(), "old");
    }

    #[test]
    fn stopping_the_download_stops_the_install() {
        let dir = temp("cancel");
        let bytes = zip_bytes(&[("app.exe", "new")]);
        let fetcher = MemoryFetcher::new().with("https://example.test/transfer.zip", bytes.clone());
        let plan = plan(&bytes);
        let places = locations(&dir);
        let mut last = None;

        let outcome = install(&plan, &places, &fetcher, &AtomicBool::new(true), &mut |stage| {
            last = Some(stage)
        });

        assert!(matches!(outcome, Err(EngineError::Cancelled)));
        assert_eq!(last, Some(Stage::Cancelled));
        assert!(!places.app_dir("transfer").exists());
    }

    #[test]
    fn a_plan_without_a_checksum_is_refused() {
        let dir = temp("nochecksum");
        let places = locations(&dir);
        let mut plan = plan(b"x");
        plan.sha256 = String::new();
        let fetcher = MemoryFetcher::new();
        let outcome = install(&plan, &places, &fetcher, &AtomicBool::new(false), &mut |_| {});
        assert!(outcome.is_err());
        assert!(!places.app_dir("transfer").exists());
    }

    #[test]
    fn a_download_name_cannot_climb_out_of_its_folder() {
        let mut plan = plan(b"x");
        plan.asset_name = "../../evil.zip".into();
        assert_eq!(plan.safe_file_name(), "evil.zip");
        plan.asset_name = String::new();
        assert_eq!(plan.safe_file_name(), "transfer-1.0.9.zip");
    }
}
