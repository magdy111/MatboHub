//! Getting the bytes and proving they are the right bytes.
//!
//! A download writes to `<file>.part` and only becomes `<file>` once its SHA-256 matches the one
//! in the catalog. A dropped connection leaves the `.part` behind on purpose: the next attempt
//! asks the server for the rest of it instead of starting again.

use std::fs::{self, File, OpenOptions};
use std::io::{Read, Write};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};

use sha2::{Digest, Sha256};

use crate::http::Fetcher;
use crate::EngineError;

/// How far along a transfer is.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Progress {
    pub downloaded: u64,
    pub total: Option<u64>,
}

impl Progress {
    /// 0 to 100, for a bar. Answers 0 when the server never said how big the file is.
    pub fn percent(&self) -> u8 {
        match self.total {
            Some(total) if total > 0 => ((self.downloaded.min(total) * 100) / total) as u8,
            _ => 0,
        }
    }
}

/// The SHA-256 of a file, read in blocks so a 200 MB download does not have to fit in memory.
pub fn sha256_file(path: &Path) -> Result<String, EngineError> {
    let mut file = File::open(path)?;
    let mut hasher = Sha256::new();
    let mut buffer = vec![0u8; 256 * 1024];
    loop {
        let read = file.read(&mut buffer)?;
        if read == 0 {
            break;
        }
        hasher.update(&buffer[..read]);
    }
    Ok(hex(&hasher.finalize()))
}

pub fn sha256_bytes(bytes: &[u8]) -> String {
    let mut hasher = Sha256::new();
    hasher.update(bytes);
    hex(&hasher.finalize())
}

fn hex(bytes: &[u8]) -> String {
    let mut out = String::with_capacity(bytes.len() * 2);
    for byte in bytes {
        out.push_str(&format!("{byte:02x}"));
    }
    out
}

/// The path a download in progress lives at.
pub fn part_path(destination: &Path) -> PathBuf {
    let mut name = destination.as_os_str().to_os_string();
    name.push(".part");
    PathBuf::from(name)
}

/// Downloads `url` to `destination`, resuming a `.part` if one is there, and returns only when the
/// file's SHA-256 matches `expected_sha256`. An empty `expected_sha256` skips the check, which is
/// only ever right for a file the caller has already checked some other way.
pub fn download(
    fetcher: &dyn Fetcher,
    url: &str,
    destination: &Path,
    expected_sha256: &str,
    cancel: &AtomicBool,
    mut on_progress: impl FnMut(Progress),
) -> Result<PathBuf, EngineError> {
    if let Some(parent) = destination.parent() {
        fs::create_dir_all(parent)?;
    }
    let part = part_path(destination);
    let already = fs::metadata(&part).map(|m| m.len()).unwrap_or(0);

    let reply = if already > 0 {
        fetcher.get_from(url, already).map_err(EngineError::Network)?
    } else {
        fetcher.get(url).map_err(EngineError::Network)?
    };

    // The server either gave us the rest or started again; the file has to agree with whichever.
    let mut written = if reply.resumed { already } else { 0 };
    let mut file = if reply.resumed {
        OpenOptions::new().append(true).open(&part)?
    } else {
        File::create(&part)?
    };

    let total = reply.total.or(if reply.resumed { None } else { Some(reply.bytes.len() as u64) });
    on_progress(Progress { downloaded: written, total });

    for block in reply.bytes.chunks(256 * 1024) {
        if cancel.load(Ordering::Relaxed) {
            file.flush()?;
            return Err(EngineError::Cancelled);
        }
        file.write_all(block)?;
        written += block.len() as u64;
        on_progress(Progress { downloaded: written, total });
    }
    file.flush()?;
    file.sync_all()?;
    drop(file);

    if !expected_sha256.is_empty() {
        let actual = sha256_file(&part)?;
        if !actual.eq_ignore_ascii_case(expected_sha256.trim()) {
            // A file that failed its check must not be resumed from: the next attempt starts clean.
            let _ = fs::remove_file(&part);
            return Err(EngineError::Checksum {
                expected: expected_sha256.to_string(),
                actual,
            });
        }
    }

    fs::rename(&part, destination)?;
    Ok(destination.to_path_buf())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::http::testing::MemoryFetcher;
    use std::sync::atomic::AtomicBool;

    fn temp(name: &str) -> PathBuf {
        let dir = std::env::temp_dir().join(format!("mh-engine-test-{name}-{}", std::process::id()));
        let _ = fs::remove_dir_all(&dir);
        fs::create_dir_all(&dir).unwrap();
        dir
    }

    #[test]
    fn a_good_download_lands_and_checks_out() {
        let dir = temp("good");
        let payload = b"matbohub payload".to_vec();
        let sum = sha256_bytes(&payload);
        let fetcher = MemoryFetcher::new().with("https://example.test/app.zip", payload.clone());
        let mut seen = Vec::new();

        let path = download(
            &fetcher,
            "https://example.test/app.zip",
            &dir.join("app.zip"),
            &sum,
            &AtomicBool::new(false),
            |p| seen.push(p.percent()),
        )
        .unwrap();

        assert_eq!(fs::read(&path).unwrap(), payload);
        assert!(!part_path(&path).exists(), "the .part file is gone once the file lands");
        assert_eq!(seen.last().copied(), Some(100));
    }

    #[test]
    fn a_resume_appends_only_the_rest() {
        let dir = temp("resume");
        let payload = b"0123456789".to_vec();
        let sum = sha256_bytes(&payload);
        let destination = dir.join("app.zip");
        let part = part_path(&destination);
        fs::write(&part, &payload[..4]).unwrap();

        let fetcher = MemoryFetcher::new().with("https://example.test/app.zip", payload.clone());
        let path = download(&fetcher, "https://example.test/app.zip", &destination, &sum, &AtomicBool::new(false), |_| {}).unwrap();

        assert_eq!(fs::read(&path).unwrap(), payload);
        let calls = fetcher.calls.lock().unwrap().clone();
        assert!(calls[0].contains("@4"), "the engine asked for the rest, not the whole file: {calls:?}");
    }

    #[test]
    fn a_server_without_ranges_starts_the_file_again() {
        let dir = temp("noranges");
        let payload = b"abcdefghij".to_vec();
        let sum = sha256_bytes(&payload);
        let destination = dir.join("app.zip");
        fs::write(part_path(&destination), b"xxxxx").unwrap();

        let mut fetcher = MemoryFetcher::new().with("https://example.test/app.zip", payload.clone());
        fetcher.ignore_ranges = true;
        let path = download(&fetcher, "https://example.test/app.zip", &destination, &sum, &AtomicBool::new(false), |_| {}).unwrap();

        assert_eq!(fs::read(&path).unwrap(), payload, "the half-written file was replaced, not appended to");
    }

    #[test]
    fn a_wrong_file_is_never_kept() {
        let dir = temp("bad");
        let destination = dir.join("app.zip");
        let fetcher = MemoryFetcher::new().with("https://example.test/app.zip", b"tampered".to_vec());
        let outcome = download(&fetcher, "https://example.test/app.zip", &destination, &"0".repeat(64), &AtomicBool::new(false), |_| {});

        match outcome {
            Err(EngineError::Checksum { .. }) => {}
            other => panic!("expected a checksum failure, got {other:?}"),
        }
        assert!(!destination.exists());
        assert!(!part_path(&destination).exists(), "a failed file is deleted so the next try starts clean");
    }

    #[test]
    fn cancelling_stops_and_keeps_the_part_for_next_time() {
        let dir = temp("cancel");
        let destination = dir.join("app.zip");
        let fetcher = MemoryFetcher::new().with("https://example.test/app.zip", vec![7u8; 1024 * 1024]);
        let cancel = AtomicBool::new(true);

        let outcome = download(&fetcher, "https://example.test/app.zip", &destination, "", &cancel, |_| {});
        assert!(matches!(outcome, Err(EngineError::Cancelled)));
        assert!(!destination.exists());
    }

    #[test]
    fn percent_is_a_percentage() {
        assert_eq!(Progress { downloaded: 50, total: Some(200) }.percent(), 25);
        assert_eq!(Progress { downloaded: 50, total: None }.percent(), 0);
        assert_eq!(Progress { downloaded: 900, total: Some(200) }.percent(), 100);
    }
}
