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

use std::cell::RefCell;

use tray_icon::{Icon, TrayIcon, TrayIconBuilder};

use mh_core::image::shrink_to_rgba;

// Both systems build the icon out of a pointer that only its own thread may touch, so it lives
// in the thread that made it rather than in a global. Everything here is called from the
// framework's main thread, which is the same thread the window runs on.
thread_local! {
    static TRAY: RefCell<Option<TrayIcon>> = const { RefCell::new(None) };
}

/// The size both systems show beside the clock. The Hub's own icon is 256 pixels, so it is
/// shrunk here rather than handed over at full size and left for the system to guess.
const SIDE: u32 = 32;

/// Puts the Hub's icon beside the clock. `png` is the same 256-pixel icon the window uses.
pub fn start(png: &[u8]) -> Result<(), String> {
    if TRAY.with(|slot| slot.borrow().is_some()) {
        return Ok(());
    }
    let rgba = shrink_to_rgba(png, SIDE)?;
    let icon = Icon::from_rgba(rgba, SIDE, SIDE).map_err(|error| error.to_string())?;
    let tray = TrayIconBuilder::new()
        .with_tooltip(mh_core::APP_NAME)
        .with_icon(icon)
        .build()
        .map_err(|error| error.to_string())?;

    TRAY.with(|slot| *slot.borrow_mut() = Some(tray));
    Ok(())
}

/// Says how many updates are waiting, in the line under the pointer.
pub fn set_updates(count: usize) {
    let text = match count {
        0 => mh_core::APP_NAME.to_string(),
        1 => format!("{} · one update ready", mh_core::APP_NAME),
        many => format!("{} · {many} updates ready", mh_core::APP_NAME),
    };
    TRAY.with(|slot| {
        if let Some(tray) = slot.borrow().as_ref() {
            let _ = tray.set_tooltip(Some(text));
        }
    });
}

/// True when this machine gave us a tray icon.
pub fn is_up() -> bool {
    TRAY.with(|slot| slot.borrow().is_some())
}
