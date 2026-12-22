//! Where the Hub keeps its own files. One answer per platform, and the same one the WebView build
//! already uses, so an upgrade finds the settings that are already there.

use std::path::PathBuf;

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

/// The log folder, beside the data.
pub fn log_dir() -> PathBuf {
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
