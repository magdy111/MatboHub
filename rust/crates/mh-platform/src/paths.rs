//! Where the Hub keeps its own files. One answer per platform, and the same one the WebView build
//! already uses, so an upgrade finds the settings that are already there.

use std::path::{Path, PathBuf};

/// The folder for the Hub's own data: settings, the cached catalog, logs.
pub fn data_dir() -> PathBuf {
    #[cfg(target_os = "windows")]
    {
        if let Some(base) = std::env::var_os("LOCALAPPDATA") {
            return PathBuf::from(base).join("MatboHub");
        }
    }
    #[cfg(target_os = "macos")]
    {
        if let Some(home) = std::env::var_os("HOME") {
            return PathBuf::from(home)
                .join("Library")
                .join("Application Support")
                .join("MatboHub");
        }
    }
    if let Some(base) = std::env::var_os("XDG_DATA_HOME") {
        return PathBuf::from(base).join("MatboHub");
    }
    if let Some(home) = std::env::var_os("HOME") {
        return PathBuf::from(home).join(".local").join("share").join("MatboHub");
    }
    std::env::temp_dir().join("MatboHub")
}

/// The log folder.
///
/// On a Mac it is `~/Documents/Instinct Logs`, where a person can find it without knowing what a
/// Library folder is, and the same place the Swift build's own notes point at. Elsewhere it stays
/// beside the data, which is where the Windows build has always written.
pub fn log_dir() -> PathBuf {
    #[cfg(target_os = "macos")]
    {
        if let Some(home) = std::env::var_os("HOME") {
            return PathBuf::from(home)
                .join("Documents")
                .join("Instinct Logs");
        }
    }
    data_dir().join("logs")
}

/// The file the cached catalog lives in.
pub fn catalog_cache() -> PathBuf {
    data_dir().join("catalog.json")
}

/// The file the cached signature lives in.
pub fn catalog_signature_cache() -> PathBuf {
    data_dir().join("catalog.json.sig")
}

/// Where the window's own state is remembered.
pub fn window_state_file() -> PathBuf {
    data_dir().join("window.json")
}

/// Where apps are installed, and whether that is the place the WebView build uses.
///
/// Windows: `C:\Program Files\MatboHub`, the root the existing build installs into, so an app
/// installed by one build is visible to the other. That folder needs administrator rights and the
/// Hub has no helper service yet, so when it is not writable the Hub installs under
/// `%LOCALAPPDATA%\MatboHub` and says so in the log. macOS: `/Applications`, falling back to
/// `~/Applications`, which is what the Swift installer does.
pub fn install_root() -> (PathBuf, bool) {
    #[cfg(target_os = "windows")]
    {
        if let Some(program_files) = std::env::var_os("ProgramFiles") {
            let root = PathBuf::from(program_files).join("MatboHub");
            if is_writable(&root) {
                return (root, true);
            }
        }
        return (data_dir(), false);
    }
    #[cfg(target_os = "macos")]
    {
        let applications = PathBuf::from("/Applications");
        if is_writable(&applications) {
            return (applications, true);
        }
        if let Some(home) = std::env::var_os("HOME") {
            return (PathBuf::from(home).join("Applications"), false);
        }
    }
    (data_dir().join("apps"), false)
}

/// True when this process can create files in `folder`, which is the only question that matters
/// before an install starts.
pub fn is_writable(folder: &Path) -> bool {
    if !folder.exists() {
        return folder
            .parent()
            .map(|parent| parent.exists() && is_writable(parent))
            .unwrap_or(false);
    }
    let probe = folder.join(".matbohub-write-check");
    match std::fs::write(&probe, b"") {
        Ok(()) => {
            let _ = std::fs::remove_file(&probe);
            true
        }
        Err(_) => false,
    }
}

/// Where the app's own settings live.
pub fn settings_file() -> PathBuf {
    data_dir().join("settings.json")
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn every_path_is_under_one_folder() {
        let root = data_dir();
        assert!(log_dir().starts_with(&root));
        assert!(catalog_cache().starts_with(&root));
        assert!(window_state_file().starts_with(&root));
    }
}
