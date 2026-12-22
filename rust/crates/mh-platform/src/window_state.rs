//! Where the window was when it was last closed, so it opens there again.
//!
//! The same file the WebView build writes, so the first run of the Rust build does not throw the
//! owner's window back to the middle of the screen.

use std::fs;
use std::path::Path;

use serde::{Deserialize, Serialize};

use crate::displays::{fit_to_displays, DisplayInfo, Rect};

#[derive(Debug, Clone, Copy, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct WindowState {
    pub x: f32,
    pub y: f32,
    pub width: f32,
    pub height: f32,
    pub maximized: bool,
}

impl Default for WindowState {
    fn default() -> Self {
        WindowState { x: 0.0, y: 0.0, width: 1256.0, height: 856.0, maximized: false }
    }
}

impl WindowState {
    pub fn rect(&self) -> Rect {
        Rect::new(self.x, self.y, self.width, self.height)
    }

    pub fn from_rect(rect: Rect, maximized: bool) -> WindowState {
        WindowState { x: rect.x, y: rect.y, width: rect.w, height: rect.h, maximized }
    }

    /// Reads the file, or the default when there is none or it will not parse. A window that
    /// remembers nothing opens at the design's size, which is always a usable window.
    pub fn load(path: &Path) -> WindowState {
        fs::read(path)
            .ok()
            .and_then(|bytes| serde_json::from_slice(&bytes).ok())
            .unwrap_or_default()
    }

    pub fn save(&self, path: &Path) -> std::io::Result<()> {
        if let Some(parent) = path.parent() {
            fs::create_dir_all(parent)?;
        }
        let bytes = serde_json::to_vec_pretty(self).map_err(std::io::Error::other)?;
        let temporary = path.with_extension("json.tmp");
        fs::write(&temporary, &bytes)?;
        fs::rename(&temporary, path)
    }

    /// The rectangle to actually open at, checked against the screens that exist now.
    pub fn resolved(&self, displays: &[DisplayInfo]) -> Rect {
        fit_to_displays(self.rect(), displays)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn temp(name: &str) -> std::path::PathBuf {
        let dir = std::env::temp_dir().join(format!("mh-window-{name}-{}", std::process::id()));
        let _ = fs::remove_dir_all(&dir);
        fs::create_dir_all(&dir).unwrap();
        dir
    }

    #[test]
    fn the_window_opens_where_it_closed() {
        let dir = temp("roundtrip");
        let path = dir.join("window.json");
        let state = WindowState { x: 120.0, y: 80.0, width: 1400.0, height: 900.0, maximized: true };
        state.save(&path).unwrap();
        assert_eq!(WindowState::load(&path), state);
    }

    #[test]
    fn nothing_remembered_means_the_design_size() {
        let dir = temp("empty");
        let state = WindowState::load(&dir.join("missing.json"));
        assert_eq!(state.width, 1256.0);
        assert_eq!(state.height, 856.0);
    }

    #[test]
    fn a_broken_file_is_ignored_rather_than_fatal() {
        let dir = temp("broken");
        let path = dir.join("window.json");
        fs::write(&path, b"nonsense").unwrap();
        assert_eq!(WindowState::load(&path).width, 1256.0);
    }
}
