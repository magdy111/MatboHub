//! Recording a crash before the process goes down.
//!
//! Two things happen here. A panic hook writes the message, the place in the code and a backtrace
//! to a file and flushes it, so the reason survives the exit. And a small marker file is written
//! at startup and removed once the window is up, so a run that dies without a panic at all - a
//! driver fault, a kill - is still visible on the next start.

use std::fs::{self, File};
use std::io::Write;
use std::panic;
use std::path::{Path, PathBuf};

/// The file that exists only while the Hub is starting up.
pub fn marker_path(folder: &Path) -> PathBuf {
    folder.join("starting")
}

/// Writes the marker. If it was already there, the last run never finished starting.
pub fn note_start(folder: &Path) -> bool {
    let marker = marker_path(folder);
    let unfinished = marker.exists();
    let _ = fs::create_dir_all(folder);
    let _ = fs::write(&marker, crate::logging::stamp());
    unfinished
}

/// Removes the marker: this run got as far as a window.
pub fn note_running(folder: &Path) {
    let _ = fs::remove_file(marker_path(folder));
}

/// Installs the panic hook. Every panic, on any thread, is written down before the process ends.
pub fn install(folder: PathBuf) {
    let previous = panic::take_hook();
    panic::set_hook(Box::new(move |info| {
        let place = info
            .location()
            .map(|location| format!("{}:{}:{}", location.file(), location.line(), location.column()))
            .unwrap_or_else(|| "unknown place".to_string());
        let message = if let Some(text) = info.payload().downcast_ref::<&str>() {
            (*text).to_string()
        } else if let Some(text) = info.payload().downcast_ref::<String>() {
            text.clone()
        } else {
            "a panic with no message".to_string()
        };
        let backtrace = std::backtrace::Backtrace::force_capture();

        crate::logging::error(format!("crash: {message} at {place}"));
        let path = folder.join(format!("crash-{}.log", crate::logging::stamp().replace(' ', "-").replace(':', "")));
        if let Ok(mut file) = File::create(&path) {
            let _ = writeln!(file, "MatboHub {} crashed", mh_core::APP_VERSION);
            let _ = writeln!(file, "when: {}", crate::logging::stamp());
            let _ = writeln!(file, "where: {place}");
            let _ = writeln!(file, "what: {message}");
            let _ = writeln!(file, "thread: {}", std::thread::current().name().unwrap_or("unnamed"));
            let _ = writeln!(file, "\n{backtrace}");
            let _ = file.flush();
            // The file has to be on the disk before the process goes away.
            let _ = file.sync_all();
        }
        previous(info);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_marker_reports_an_unfinished_run() {
        let dir = std::env::temp_dir().join(format!("mh-crash-{}", std::process::id()));
        let _ = fs::remove_dir_all(&dir);
        assert!(!note_start(&dir), "the first run has nothing before it");
        assert!(note_start(&dir), "a marker that is still there means the last run died");
        note_running(&dir);
        assert!(!note_start(&dir));
    }
}
