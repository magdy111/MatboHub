//! Everything the Hub knows that is not a window and not an operating system: the catalog it
//! reads, the version rules it compares with, the grid and motion the approved design fixes,
//! the colours and the words. Nothing here draws, downloads or asks the OS for anything, so it
//! is the part that can be tested on any machine in a second.

pub mod autoreport;
pub mod builder;
pub mod catalog;
pub mod i18n;
pub mod image;
pub mod layout;
pub mod motion;
pub mod platform;
pub mod signature;
pub mod theme;
pub mod version;
pub mod words;

/// Bytes written as a person reads them, in the language's own units.
pub fn human_size(bytes: u64) -> String {
    const UNITS: [&str; 5] = ["B", "KB", "MB", "GB", "TB"];
    let mut value = bytes as f64;
    let mut unit = 0;
    while value >= 1024.0 && unit < UNITS.len() - 1 {
        value /= 1024.0;
        unit += 1;
    }
    if unit == 0 {
        format!("{} {}", bytes, UNITS[0])
    } else {
        format!("{value:.1} {}", UNITS[unit])
    }
}

/// The name that goes in the title bar, the install folder and the Start menu.
pub const APP_NAME: &str = "MatboHub";
/// This build's own version, from the crate version the workspace sets.
pub const HUB_ID: &str = "matbo-hub";

pub const APP_VERSION: &str = env!("CARGO_PKG_VERSION");

/// How often the Hub asks for a newer catalog while it is open. The owner asked for a live check
/// every five minutes on 5 December, and the settings page reads this number rather than repeating
/// it, so the page can never promise something the thread does not do.
pub const CHECK_EVERY_MINUTES: u64 = 5;

/// How long it waits before trying again after a check that could not reach the network. Short on
/// purpose: it is how the Hub notices the connection coming back without asking the system.
pub const CHECK_AGAIN_WHEN_OFFLINE_SECONDS: u64 = 30;

/// Where the catalog is published. The same file the WebView build reads today.
pub const CATALOG_URL: &str =
    "https://raw.githubusercontent.com/magdy111/MatboHub/main/catalog.json";
/// The signature that belongs to [`CATALOG_URL`], written by tools/catalog/sign.mjs.
pub const CATALOG_SIGNATURE_URL: &str =
    "https://raw.githubusercontent.com/magdy111/MatboHub/main/catalog.json.sig";
