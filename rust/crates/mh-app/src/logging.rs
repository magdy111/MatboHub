//! The log. One file per day under the Hub's own folder, written line by line and flushed as it
//! goes, because the interesting line is always the one before a crash.
//!
//! Nothing here uses a logging framework: the Hub needs three levels, a timestamp and a file, and
//! that is small enough to own outright.

use std::fs::{self, File, OpenOptions};
use std::io::Write;
use std::path::{Path, PathBuf};
use std::sync::{Mutex, OnceLock};
use std::time::{SystemTime, UNIX_EPOCH};

/// A log line's importance.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Level {
    Info,
    Warn,
    Error,
}

impl Level {
    fn word(self) -> &'static str {
        match self {
            Level::Info => "info",
            Level::Warn => "warn",
            Level::Error => "error",
        }
    }
}

struct Sink {
    file: File,
    path: PathBuf,
    written: u64,
}

static SINK: OnceLock<Mutex<Sink>> = OnceLock::new();

/// Starts the log for today. Called once, first thing.
pub fn init(folder: &Path) -> std::io::Result<PathBuf> {
    fs::create_dir_all(folder)?;
    let path = folder.join(format!("hub-{}.log", today()));
    let file = OpenOptions::new().create(true).append(true).open(&path)?;
    let written = file.metadata().map(|m| m.len()).unwrap_or(0);
    let _ = SINK.set(Mutex::new(Sink { file, path: path.clone(), written }));
    Ok(path)
}

/// A second copy in the system's temporary folder, so a start that never reaches the Hub's own
/// folder still leaves a trace somewhere a person can find without knowing where we keep things.
pub fn trace_to_tmp(line: &str) {
    use std::io::Write as _;
    let path = std::env::temp_dir().join("matbohub-startup.log");
    if let Ok(mut file) = OpenOptions::new().create(true).append(true).open(path) {
        let _ = writeln!(file, "{} {line}", stamp());
    }
}

/// Writes one line, and makes sure it reached the disk before returning.
pub fn write(level: Level, message: &str) {
    let line = format!("{} [{}] {}\n", stamp(), level.word(), message);
    if let Some(sink) = SINK.get() {
        if let Ok(mut sink) = sink.lock() {
            let _ = sink.file.write_all(line.as_bytes());
            let _ = sink.file.flush();
            sink.written += line.len() as u64;
            if sink.written > 8 * 1024 * 1024 {
                rotate(&mut sink);
            }
        }
    }
    // Also to the terminal, which is what a CI run and a developer sees.
    eprint!("{line}");
}

fn rotate(sink: &mut Sink) {
    let old = sink.path.with_extension("log.1");
    let _ = fs::rename(&sink.path, &old);
    if let Ok(file) = OpenOptions::new().create(true).append(true).open(&sink.path) {
        sink.file = file;
        sink.written = 0;
    }
}

pub fn info(message: impl AsRef<str>) {
    write(Level::Info, message.as_ref());
}

pub fn warn(message: impl AsRef<str>) {
    write(Level::Warn, message.as_ref());
}

pub fn error(message: impl AsRef<str>) {
    write(Level::Error, message.as_ref());
}

#[macro_export]
macro_rules! info {
    ($($arg:tt)*) => { $crate::logging::info(format!($($arg)*)) };
}

#[macro_export]
macro_rules! warn {
    ($($arg:tt)*) => { $crate::logging::warn(format!($($arg)*)) };
}

#[macro_export]
macro_rules! error {
    ($($arg:tt)*) => { $crate::logging::error(format!($($arg)*)) };
}

/// `YYYY-MM-DD` in local time, from the system clock.
pub fn today() -> String {
    let (year, month, day, _, _, _) = now_parts();
    format!("{year:04}-{month:02}-{day:02}")
}

/// `YYYY-MM-DD HH:MM:SS.mmm`, in local time.
pub fn stamp() -> String {
    let (year, month, day, hour, minute, second) = now_parts();
    let millis = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.subsec_millis())
        .unwrap_or(0);
    format!("{year:04}-{month:02}-{day:02} {hour:02}:{minute:02}:{second:02}.{millis:03}")
}

/// The clock, broken into the pieces a log line needs.
fn now_parts() -> (i32, u32, u32, u32, u32, u32) {
    let seconds = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs() as i64)
        .unwrap_or(0)
        + local_offset_seconds();
    let days = seconds.div_euclid(86_400);
    let rest = seconds.rem_euclid(86_400);
    let (year, month, day) = civil_from_days(days);
    (
        year,
        month,
        day,
        (rest / 3600) as u32,
        ((rest % 3600) / 60) as u32,
        (rest % 60) as u32,
    )
}

fn local_offset_seconds() -> i64 {
    std::env::var("MH_UTC_OFFSET_SECONDS")
        .ok()
        .and_then(|value| value.parse::<i64>().ok())
        .unwrap_or(0)
}

/// Days since 1970-01-01 to a calendar date, by Howard Hinnant's algorithm.
fn civil_from_days(days: i64) -> (i32, u32, u32) {
    let z = days + 719_468;
    let era = if z >= 0 { z } else { z - 146_096 } / 146_097;
    let doe = z - era * 146_097;
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let y = yoe + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = doy - (153 * mp + 2) / 5 + 1;
    let m = if mp < 10 { mp + 3 } else { mp - 9 };
    let year = if m <= 2 { y + 1 } else { y };
    (year as i32, m as u32, d as u32)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn dates_come_out_right() {
        assert_eq!(civil_from_days(0), (1970, 1, 1));
        assert_eq!(civil_from_days(19_723), (2024, 1, 1));
        assert_eq!(civil_from_days(20_543), (2026, 3, 31));
    }

    #[test]
    fn a_log_line_reaches_the_file() {
        let dir = std::env::temp_dir().join(format!("mh-log-{}", std::process::id()));
        let path = init(&dir).unwrap();
        info("hello from the test");
        let text = fs::read_to_string(&path).unwrap();
        assert!(text.contains("hello from the test"));
        assert!(text.contains("[info]"));
    }
}
