//! The Hub's engine: the part that fetches a file, proves it is the file the catalog promised,
//! puts it where it belongs, and can put the previous version back if the new one will not start.
//!
//! Nothing here draws anything, and nothing here shells out to another program: the download is
//! an HTTP request, the check is SHA-256, the unpacking is done in-process, and the swap is a
//! rename. That is what "no external tools" means in practice.

pub mod download;
pub mod http;
pub mod install;
pub mod installer;
pub mod state;

use std::fmt;

/// Everything that can go wrong in the engine, in words a log line can carry.
#[derive(Debug)]
pub enum EngineError {
    Network(String),
    /// The bytes on disk are not the bytes the catalog promised.
    Checksum { expected: String, actual: String },
    Io(String),
    Archive(String),
    /// The caller asked to stop, and the work stopped.
    Cancelled,
}

impl fmt::Display for EngineError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            EngineError::Network(why) => write!(f, "network: {why}"),
            EngineError::Checksum { expected, actual } => {
                write!(f, "the file does not match the catalog (wanted {expected}, got {actual})")
            }
            EngineError::Io(why) => write!(f, "disk: {why}"),
            EngineError::Archive(why) => write!(f, "the download could not be unpacked: {why}"),
            EngineError::Cancelled => write!(f, "stopped at the request of the user"),
        }
    }
}

impl std::error::Error for EngineError {}

impl From<std::io::Error> for EngineError {
    fn from(error: std::io::Error) -> Self {
        EngineError::Io(error.to_string())
    }
}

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

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn sizes_read_like_a_person_wrote_them() {
        assert_eq!(human_size(999), "999 B");
        assert_eq!(human_size(2048), "2.0 KB");
        assert_eq!(human_size(22_586_366), "21.5 MB");
    }

    #[test]
    fn an_error_says_what_happened() {
        let text = EngineError::Checksum { expected: "aa".into(), actual: "bb".into() }.to_string();
        assert!(text.contains("aa") && text.contains("bb"));
    }
}
