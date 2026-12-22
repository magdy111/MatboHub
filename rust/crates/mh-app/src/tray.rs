//! The icon beside the clock.
//!
//! The window framework has no tray at all, so this is the one place the Hub reaches for a
//! library instead of drawing something itself. `tray-icon` is small, MIT/Apache-2.0, and talks to
//! the two systems natively: `Shell_NotifyIcon` on Windows, `NSStatusItem` on the Mac.
//!
//! What it does today is what the tray was asked for first: it is there while the Hub runs, and
//! the line under the pointer says how many updates are waiting. A click and a right-click menu
//! need the framework's event loop to hand us the event, which is the next step; until then the
//! tray is a status light, not a menu.
//!
//! Creating it is allowed to fail. A machine with no tray, a locked-down session, a Mac that
//! refuses the status item: none of those are reasons for the Hub not to open.

use std::path::Path;
use std::sync::OnceLock;

use tray_icon::{Icon, TrayIcon, TrayIconBuilder};

static TRAY: OnceLock<TrayIcon> = OnceLock::new();

/// Puts the Hub's icon beside the clock. `png` is the same icon the window uses.
pub fn start(png: &[u8], folder: &Path) -> Result<(), String> {
    if TRAY.get().is_some() {
        return Ok(());
    }
    // The icon is written beside the Hub's own files rather than kept in memory: both systems
    // read it from a path.
    let path = folder.join("tray-icon.png");
    std::fs::create_dir_all(folder).map_err(|error| error.to_string())?;
    std::fs::write(&path, png).map_err(|error| error.to_string())?;

    let icon = Icon::from_path(&path, None).map_err(|error| error.to_string())?;
    let tray = TrayIconBuilder::new()
        .with_tooltip(mh_core::APP_NAME)
        .with_icon(icon)
        .build()
        .map_err(|error| error.to_string())?;

    let _ = TRAY.set(tray);
    Ok(())
}

/// Says how many updates are waiting, in the line under the pointer.
pub fn set_updates(count: usize) {
    let Some(tray) = TRAY.get() else { return };
    let text = match count {
        0 => mh_core::APP_NAME.to_string(),
        1 => format!("{} · one update ready", mh_core::APP_NAME),
        many => format!("{} · {many} updates ready", mh_core::APP_NAME),
    };
    let _ = tray.set_tooltip(Some(text));
}

/// True when this machine gave us a tray icon.
pub fn is_up() -> bool {
    TRAY.get().is_some()
}
