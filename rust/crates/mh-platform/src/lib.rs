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
pub mod report;
pub mod self_update;
pub mod tray;
pub mod window_state;

pub use displays::{DisplayInfo, Rect};
pub use window_state::WindowState;

/// The moment, written the way the log writes it: readable, sortable, no timezone maths.
pub fn stamp_now() -> String {
    let now = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|elapsed| elapsed.as_secs())
        .unwrap_or(0);
    // Days since the epoch to a date, so the report needs no calendar library.
    let days = now / 86_400;
    let seconds = now % 86_400;
    let (year, month, day) = civil_from_days(days as i64);
    format!(
        "{year:04}-{month:02}-{day:02} {:02}:{:02}:{:02}",
        seconds / 3600,
        (seconds % 3600) / 60,
        seconds % 60
    )
}

/// Howard Hinnant's days-to-civil conversion, which is exact for every date this will ever see.
fn civil_from_days(days: i64) -> (i64, u32, u32) {
    let z = days + 719_468;
    let era = if z >= 0 { z } else { z - 146_096 } / 146_097;
    let doe = z - era * 146_097;
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let y = yoe + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = (doy - (153 * mp + 2) / 5 + 1) as u32;
    let m = if mp < 10 { mp + 3 } else { mp - 9 } as u32;
    (if m <= 2 { y + 1 } else { y }, m, d)
}

/// The OS this build runs on, as a word for the log.
pub fn os_name() -> &'static str {
    std::env::consts::OS
}
