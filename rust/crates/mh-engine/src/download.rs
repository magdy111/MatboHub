//! Getting the bytes and proving they are the right bytes.
//!
//! A download writes to `<file>.part` and only becomes `<file>` once its SHA-256 matches the one
//! in the catalog. A dropped connection leaves the `.part` behind on purpose: the next attempt
//! asks the server for the rest of it instead of starting again.

use std::fs::{self, File, OpenOptions};
use std::io::{Read, Write};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, AtomicU64, AtomicUsize, Ordering};
use std::sync::Mutex;
use std::time::Duration;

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

    finish(&part, destination, expected_sha256)
}

/// Below this size a file is fetched down one connection: opening several for a small file costs
/// more than it saves.
pub const PARALLEL_FROM: u64 = 4 * 1024 * 1024;

/// How much of a file one connection takes.
pub const PART_SIZE: u64 = 2 * 1024 * 1024;

/// The most connections one file is allowed. Eight is what the WebView Hub settled on after
/// trying more, and it is the point where a release server stops being the slow part.
pub const MAX_PARTS: usize = 8;

/// How many times one piece is tried before the whole transfer is called failed.
const PART_TRIES: u32 = 3;

/// One slice of a file, both ends included.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Part {
    pub index: usize,
    pub start: u64,
    pub end: u64,
}

impl Part {
    pub fn len(&self) -> u64 {
        self.end - self.start + 1
    }

    pub fn is_empty(&self) -> bool {
        false
    }
}

/// Cuts a file into the pieces that will be fetched side by side.
pub fn plan_parts(total: u64) -> Vec<Part> {
    if total < PARALLEL_FROM {
        return Vec::new();
    }
    let count = ((total / PART_SIZE) as usize).clamp(1, MAX_PARTS);
    let chunk = total.div_ceil(count as u64);
    let mut parts = Vec::with_capacity(count);
    let mut start = 0u64;
    let mut index = 0usize;
    while start < total {
        let end = (start + chunk - 1).min(total - 1);
        parts.push(Part { index, start, end });
        index += 1;
        start = end + 1;
    }
    parts
}

/// Where one piece is kept while it is arriving. A piece that stopped keeps its bytes, so the
/// next attempt carries on from its own last byte instead of starting the file again.
pub fn part_path_of(destination: &Path, index: usize) -> PathBuf {
    let mut name = destination.as_os_str().to_os_string();
    name.push(format!(".part{index}"));
    PathBuf::from(name)
}

/// Downloads a file, using several connections when the file is big enough and the server hands
/// out pieces. Anything it cannot do that way falls back to one connection, which is the same
/// code a resume already used.
pub fn download_many(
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

    // One byte, to learn how big the file is and whether the server deals in pieces at all.
    let head = fetcher.get_range(url, 0, 0).map_err(EngineError::Network)?;
    let parts = match (head.resumed, head.total) {
        (true, Some(total)) => plan_parts(total),
        _ => Vec::new(),
    };
    if parts.len() < 2 {
        return download(fetcher, url, destination, expected_sha256, cancel, on_progress);
    }
    let total = head.total.unwrap_or(0);

    // A half file from an older single-connection attempt is not one of the pieces, and leaving
    // it behind would only confuse the next run.
    let _ = fs::remove_file(part_path(destination));

    let done = AtomicU64::new(0);
    let finished = AtomicUsize::new(0);
    let stop = AtomicBool::new(false);
    let failure: Mutex<Option<EngineError>> = Mutex::new(None);

    let mut have = Vec::with_capacity(parts.len());
    for part in &parts {
        let existing = fs::metadata(part_path_of(destination, part.index))
            .map(|meta| meta.len())
            .unwrap_or(0)
            .min(part.len());
        done.fetch_add(existing, Ordering::Relaxed);
        have.push(existing);
    }
    on_progress(Progress { downloaded: done.load(Ordering::Relaxed), total: Some(total) });

    std::thread::scope(|scope| {
        for part in parts.iter() {
            let done = &done;
            let finished = &finished;
            let stop = &stop;
            let failure = &failure;
            scope.spawn(move || {
                let outcome = fetch_part(fetcher, url, destination, *part, cancel, stop, done);
                if let Err(error) = outcome {
                    if !matches!(error, EngineError::Cancelled) {
                        let mut slot = failure.lock().unwrap_or_else(|e| e.into_inner());
                        if slot.is_none() {
                            *slot = Some(error);
                        }
                        // One piece giving up stops the others: a file that cannot be finished
                        // should not keep eight connections busy.
                        stop.store(true, Ordering::Relaxed);
                    }
                }
                finished.fetch_add(1, Ordering::Relaxed);
            });
        }

        // The pieces report into one counter; this loop turns it into progress a bar can follow.
        while finished.load(Ordering::Relaxed) < parts.len() {
            on_progress(Progress { downloaded: done.load(Ordering::Relaxed), total: Some(total) });
            std::thread::sleep(Duration::from_millis(60));
        }
    });

    if let Some(error) = failure.into_inner().unwrap_or_else(|e| e.into_inner()) {
        return Err(error);
    }
    if cancel.load(Ordering::Relaxed) {
        return Err(EngineError::Cancelled);
    }
    let arrived: u64 = parts.iter().map(|part| part.len()).sum();
    if done.load(Ordering::Relaxed) < arrived {
        return Err(EngineError::Network("the file stopped before it was whole".to_string()));
    }

    // Putting the pieces together is its own step, and the bar says so.
    on_progress(Progress { downloaded: total, total: Some(total) });
    let part = part_path(destination);
    {
        let mut whole = File::create(&part)?;
        for piece in &parts {
            let mut file = File::open(part_path_of(destination, piece.index))?;
            std::io::copy(&mut file, &mut whole)?;
        }
        whole.sync_all()?;
    }
    for piece in &parts {
        let _ = fs::remove_file(part_path_of(destination, piece.index));
    }

    finish(&part, destination, expected_sha256)
}

/// One connection's share of a file, retried a few times so a single dropped connection does not
/// fail a whole download.
fn fetch_part(
    fetcher: &dyn Fetcher,
    url: &str,
    destination: &Path,
    part: Part,
    cancel: &AtomicBool,
    stop: &AtomicBool,
    done: &AtomicU64,
) -> Result<(), EngineError> {
    let path = part_path_of(destination, part.index);
    let mut attempt = 0;
    loop {
        attempt += 1;
        let have = fs::metadata(&path).map(|meta| meta.len()).unwrap_or(0).min(part.len());
        if have == part.len() {
            return Ok(());
        }
        let from = part.start + have;
        let outcome = fetcher.get_range(url, from, part.end);
        match outcome {
            Ok(reply) => {
                let mut file = if have > 0 {
                    OpenOptions::new().append(true).open(&path)?
                } else {
                    File::create(&path)?
                };
                let mut written = have;
                for block in reply.bytes.chunks(64 * 1024) {
                    if cancel.load(Ordering::Relaxed) || stop.load(Ordering::Relaxed) {
                        file.flush()?;
                        return Err(EngineError::Cancelled);
                    }
                    let room = part.len() - written;
                    if room == 0 {
                        break;
                    }
                    let take = (block.len() as u64).min(room) as usize;
                    file.write_all(&block[..take])?;
                    written += take as u64;
                    done.fetch_add(take as u64, Ordering::Relaxed);
                }
                file.flush()?;
                file.sync_all()?;
                if written >= part.len() {
                    return Ok(());
                }
                // The server stopped early; the next attempt asks for what is missing.
            }
            Err(message) => {
                if attempt >= PART_TRIES {
                    return Err(EngineError::Network(message));
                }
                std::thread::sleep(Duration::from_millis(250 * attempt as u64));
            }
        }
        if cancel.load(Ordering::Relaxed) || stop.load(Ordering::Relaxed) {
            return Err(EngineError::Cancelled);
        }
        if attempt >= PART_TRIES {
            return Err(EngineError::Network(format!(
                "piece {} of the file could not be fetched",
                part.index + 1
            )));
        }
    }
}

/// The last step either path shares: check the bytes, then give the file its real name.
fn finish(part: &Path, destination: &Path, expected_sha256: &str) -> Result<PathBuf, EngineError> {
    if !expected_sha256.is_empty() {
        let actual = sha256_file(part)?;
        if !actual.eq_ignore_ascii_case(expected_sha256.trim()) {
            // A file that failed its check must not be resumed from: the next attempt starts clean.
            let _ = fs::remove_file(part);
            return Err(EngineError::Checksum { expected: expected_sha256.to_string(), actual });
        }
    }
    fs::rename(part, destination)?;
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


    fn big_payload(size: usize) -> Vec<u8> {
        (0..size).map(|index| (index % 251) as u8).collect()
    }

    #[test]
    fn a_big_file_is_fetched_over_several_connections() {
        let dir = temp("many");
        let payload = big_payload(9 * 1024 * 1024);
        let sum = sha256_bytes(&payload);
        let fetcher = MemoryFetcher::new().with("https://example.test/big.zip", payload.clone());
        let mut seen = Vec::new();

        let path = download_many(
            &fetcher,
            "https://example.test/big.zip",
            &dir.join("big.zip"),
            &sum,
            &AtomicBool::new(false),
            |progress| seen.push(progress.percent()),
        )
        .unwrap();

        assert_eq!(fs::read(&path).unwrap().len(), payload.len());
        let calls = fetcher.calls.lock().unwrap().clone();
        let ranges = calls.iter().filter(|call| call.starts_with("get_range")).count();
        assert!(ranges >= 4, "the file came down over one connection: {calls:?}");
        assert!(!super::part_path_of(&path, 0).exists(), "the pieces are gone once the file lands");
        assert!(!part_path(&path).exists());
        assert_eq!(seen.last().copied(), Some(100));
    }

    #[test]
    fn a_small_file_stays_on_one_connection() {
        let dir = temp("small");
        let payload = big_payload(1024 * 1024);
        let sum = sha256_bytes(&payload);
        let fetcher = MemoryFetcher::new().with("https://example.test/small.zip", payload.clone());

        download_many(&fetcher, "https://example.test/small.zip", &dir.join("small.zip"), &sum, &AtomicBool::new(false), |_| {}).unwrap();

        let calls = fetcher.calls.lock().unwrap().clone();
        assert_eq!(calls.iter().filter(|call| call.contains("get ")).count(), 1, "{calls:?}");
        assert!(!calls.iter().any(|call| call.starts_with("get_range")), "no pieces for a small file: {calls:?}");
    }

    #[test]
    fn a_server_that_refuses_pieces_falls_back_to_one_connection() {
        let dir = temp("nopieces");
        let payload = big_payload(9 * 1024 * 1024);
        let sum = sha256_bytes(&payload);
        let mut fetcher = MemoryFetcher::new().with("https://example.test/big.zip", payload.clone());
        fetcher.ignore_ranges = true;

        let path = download_many(&fetcher, "https://example.test/big.zip", &dir.join("big.zip"), &sum, &AtomicBool::new(false), |_| {}).unwrap();

        assert_eq!(fs::read(&path).unwrap().len(), payload.len());
        let calls = fetcher.calls.lock().unwrap().clone();
        assert!(calls.iter().any(|call| call.starts_with("get ")), "{calls:?}");
    }

    #[test]
    fn a_piece_that_drops_is_tried_again() {
        let dir = temp("retry");
        let payload = big_payload(9 * 1024 * 1024);
        let sum = sha256_bytes(&payload);
        let fetcher = MemoryFetcher::new().with("https://example.test/big.zip", payload.clone());
        *fetcher.fail_next.lock().unwrap() = 2;

        let path = download_many(&fetcher, "https://example.test/big.zip", &dir.join("big.zip"), &sum, &AtomicBool::new(false), |_| {}).unwrap();

        assert_eq!(fs::read(&path).unwrap().len(), payload.len());
    }

    #[test]
    fn stopping_leaves_the_file_unfinished() {
        let dir = temp("stopmany");
        let payload = big_payload(9 * 1024 * 1024);
        let fetcher = MemoryFetcher::new().with("https://example.test/big.zip", payload.clone());
        let cancel = AtomicBool::new(true);

        let outcome = download_many(&fetcher, "https://example.test/big.zip", &dir.join("big.zip"), "", &cancel, |_| {});
        assert!(matches!(outcome, Err(EngineError::Cancelled)));
        assert!(!dir.join("big.zip").exists());
    }

    #[test]
    fn a_file_is_cut_into_pieces_of_a_sensible_size() {
        assert!(plan_parts(1024).is_empty(), "a small file is not cut up");
        let parts = plan_parts(9 * 1024 * 1024);
        assert_eq!(parts.len(), 4);
        assert_eq!(parts[0].start, 0);
        assert_eq!(parts[parts.len() - 1].end, 9 * 1024 * 1024 - 1);
        for pair in parts.windows(2) {
            assert_eq!(pair[0].end + 1, pair[1].start, "the pieces leave no gap");
        }
        assert_eq!(plan_parts(200 * 1024 * 1024).len(), MAX_PARTS, "a huge file stops at eight");
    }

    #[test]
    fn percent_is_a_percentage() {
        assert_eq!(Progress { downloaded: 50, total: Some(200) }.percent(), 25);
        assert_eq!(Progress { downloaded: 50, total: None }.percent(), 0);
        assert_eq!(Progress { downloaded: 900, total: Some(200) }.percent(), 100);
    }
}
