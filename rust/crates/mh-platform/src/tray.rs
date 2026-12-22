//! The icon beside the clock.
//!
//! The owner asked for the Hub to keep running in the tray when its window is closed, and for that
//! icon to light up when an update is waiting. The window framework has no tray at all: on Windows
//! it is a `Shell_NotifyIcon` message loop, on macOS an `NSStatusItem` that has to be created on
//! the main thread that the framework already owns. Both need a hook the framework does not give
//! us today.
//!
//! So the shape is here and the drawing is not. `NoTray` keeps the window code honest: the Hub can
//! already ask "is there a tray?" and behave like a normal window when the answer is no, and the
//! day a real one exists nothing above this file changes.

/// What the tray icon shows at a glance.
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct TrayState {
    /// The line under the pointer.
    pub tooltip: String,
    /// A number drawn on the icon: updates waiting.
    pub badge: Option<u32>,
}

/// The icon beside the clock.
pub trait Tray: Send + Sync {
    fn set(&self, state: TrayState);
    fn is_supported(&self) -> bool;
}

/// The implementation used until a real tray exists.
pub struct NoTray;

impl Tray for NoTray {
    fn set(&self, _state: TrayState) {}
    fn is_supported(&self) -> bool {
        false
    }
}

impl TrayState {
    /// The tooltip for a Hub with `updates` waiting.
    pub fn for_updates(updates: usize) -> TrayState {
        match updates {
            0 => TrayState { tooltip: "MatboHub".to_string(), badge: None },
            1 => TrayState { tooltip: "MatboHub · one update ready".to_string(), badge: Some(1) },
            n => TrayState { tooltip: format!("MatboHub · {n} updates ready"), badge: Some(n as u32) },
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_tooltip_counts_what_is_waiting() {
        assert_eq!(TrayState::for_updates(0).badge, None);
        assert_eq!(TrayState::for_updates(2).badge, Some(2));
        assert!(TrayState::for_updates(2).tooltip.contains('2'));
    }

    #[test]
    fn the_placeholder_admits_there_is_no_icon() {
        assert!(!NoTray.is_supported());
    }
}
