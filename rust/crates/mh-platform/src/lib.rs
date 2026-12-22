//! Everything the Hub asks the operating system for, kept in one place so the window code never
//! has to know whether it is running on Windows or macOS.
//!
//! Two of the things the design calls for are not in the window framework at all: a tray icon and
//! a progress bar on the taskbar or the dock. Both are declared here as traits with an honest
//! "not yet" implementation, so the rest of the Hub can be written against them today and the
//! real ones can land without touching the UI. See `tray.rs` and `progress.rs`.

pub mod displays;
pub mod hardware;
pub mod legacy;
pub mod notify;
pub mod paths;
pub mod progress;
pub mod tray;
pub mod window_state;

pub use displays::{DisplayInfo, Rect};
pub use window_state::WindowState;

/// The OS this build runs on, as a word for the log.
pub fn os_name() -> &'static str {
    std::env::consts::OS
}
