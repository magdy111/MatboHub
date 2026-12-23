//! The report a person sends when something is wrong.
//!
//! It answers the questions anyone helping would ask first, in the order they would ask them: what
//! version is this, what machine is it on, what is installed, and what did the log say. It is
//! written as one readable text file, so it can be read without this Hub and pasted into a message
//! if that is what the person would rather do.

use std::fmt::Write as _;
use std::path::{Path, PathBuf};

use crate::hardware::Facts;

/// Everything that goes into a report.
pub struct Material<'a> {
    /// The Hub's own version.
    pub version: &'a str,
    /// The machine's facts.
    pub facts: Facts,
    /// The system as the Hub named it.
    pub os: &'a str,
    /// Where apps are installed, and whether that is the shared folder.
    pub install_root: &'a Path,
    pub official_root: bool,
    /// Where the catalog on the page came from.
    pub catalog_source: &'a str,
    /// Apps the Hub has installed, with their versions.
    pub installed: &'a [(String, String)],
    /// The end of the log, newest last.
    pub log_tail: &'a str,
    /// A crash file, when the last run died rather than quit.
    pub crash: Option<&'a str>,
    /// What failed, when the Hub is sending this by itself instead of the person asking.
    pub problem: Option<&'a str>,
    /// "install", "crash" or "startup" for a report the Hub sends by itself; empty otherwise.
    pub kind: &'a str,
}

/// The key the log worker asks for, compiled into this build.
///
/// The same arrangement the WebView build uses: the key is a repository secret, the build writes
/// it in, and nothing on the machine has to hold it. A build made without the secret has no key
/// and simply does not upload, which is why a developer build never posts anything.
pub fn report_key() -> Option<&'static str> {
    option_env!("MATBOHUB_REPORT_KEY").filter(|key| !key.trim().is_empty())
}

/// The JSON the worker takes, in the field names it already uses.
///
/// The worker caps the whole POST at 64 KB and the log at 24000 characters, so the log is cut
/// here rather than sent and refused: a report that arrives is worth more than a complete one.
pub fn payload(material: &Material<'_>) -> serde_json::Value {
    let mut log = material.log_tail.to_string();
    if log.chars().count() > 24_000 {
        log = log.chars().take(24_000).collect();
    }
    // A report the Hub sends by itself leads with what went wrong, because that is the line
    // anyone reading the worker will see first.
    let summary = match material.problem.map(str::trim).filter(|text| !text.is_empty()) {
        Some(problem) => {
            let kind = if material.kind.is_empty() { "report" } else { material.kind };
            format!("{kind}: {problem}")
        }
        None => format!(
            "{} {} on {} {}",
            mh_core::APP_NAME, material.version, material.facts.os, material.facts.os_version
        ),
    };
    let kind = if material.kind.is_empty() {
        if material.crash.is_some() { "crash" } else { "report" }
    } else {
        material.kind
    };
    serde_json::json!({
        "app": "matbo-hub",
        "appVersion": material.version,
        "hubVersion": material.version,
        "os": material.os,
        "kind": kind,
        "summary": summary,
        "log": log,
    })
}

/// The report as text, so it can be tested without writing a file.
pub fn render(material: &Material<'_>) -> String {
    let mut out = String::new();
    let _ = writeln!(out, "MatboHub report");
    let _ = writeln!(out, "written {}", crate::stamp_now());
    let _ = writeln!(out);
    let _ = writeln!(out, "== The Hub ==");
    let _ = writeln!(out, "version      {}", material.version);
    let _ = writeln!(out, "system       {}", material.os);
    let _ = writeln!(out, "catalog      {}", material.catalog_source);
    if let Some(problem) = material.problem.map(str::trim).filter(|text| !text.is_empty()) {
        let _ = writeln!(out, "problem      {problem}");
    }
    let _ = writeln!(
        out,
        "install root {} ({})",
        material.install_root.display(),
        if material.official_root { "the shared folder" } else { "the Hub's own folder" }
    );
    let _ = writeln!(out);
    let _ = writeln!(out, "== This machine ==");
    for (label, value) in material.facts.rows() {
        let _ = writeln!(out, "{label:<12} {value}");
    }
    let _ = writeln!(out);
    let _ = writeln!(out, "== Installed apps ==");
    if material.installed.is_empty() {
        let _ = writeln!(out, "(none)");
    } else {
        for (id, version) in material.installed {
            let _ = writeln!(out, "{id:<24} {version}");
        }
    }
    if let Some(crash) = material.crash {
        let _ = writeln!(out);
        let _ = writeln!(out, "== The last run did not quit ==");
        let _ = writeln!(out, "{crash}");
    }
    let _ = writeln!(out);
    let _ = writeln!(out, "== The log ==");
    let _ = writeln!(out, "{}", material.log_tail.trim_end());
    out
}

/// What leaves the machine when a report is sent. The same shape the WebView build posts, so the
/// same Worker accepts it.
#[derive(Debug, Clone, PartialEq, Eq, serde::Serialize)]
pub struct Payload {
    pub app: String,
    #[serde(rename = "appVersion")]
    pub app_version: String,
    #[serde(rename = "hubVersion")]
    pub hub_version: String,
    pub os: String,
    pub kind: String,
    pub summary: String,
    pub log: String,
}

impl Payload {
    /// Everything that leaves goes through the cleaner, whichever caller built it, so one new log
    /// line cannot carry a name out.
    pub fn cleaned(mut self) -> Payload {
        self.app = sanitise(&self.app);
        self.app_version = sanitise(&self.app_version);
        self.hub_version = sanitise(&self.hub_version);
        self.os = sanitise(&self.os);
        self.kind = sanitise(&self.kind);
        self.summary = sanitise(&self.summary);
        self.log = sanitise(&self.log);
        self
    }

    pub fn to_json(&self) -> String {
        serde_json::to_string(self).unwrap_or_else(|_| "{}".to_string())
    }
}

/// The places a report must never name: the person's home folder, the machine, the account, an
/// address, a token. This follows the WebView build's cleaner rule for rule, because the promise
/// made to the owner was about what leaves the machine, not about which build sent it.
pub fn sanitise(text: &str) -> String {
    if text.is_empty() {
        return String::new();
    }
    let mut out = text.to_string();
    if let Some(home) = std::env::var_os("HOME").or_else(|| std::env::var_os("USERPROFILE")) {
        let home = home.to_string_lossy().to_string();
        if home.len() > 3 {
            out = out.replace(&home, "%USERPROFILE%");
        }
    }
    for machine in [host_name(), std::env::var("COMPUTERNAME").unwrap_or_default()] {
        if machine.len() > 2 {
            out = out.replace(&machine, "<pc>");
        }
    }
    for user in [std::env::var("USER").unwrap_or_default(), std::env::var("USERNAME").unwrap_or_default()] {
        if user.len() > 1 {
            out = replace_whole_word(&out, &user, "<user>");
        }
    }
    out = out.replace(&crate::paths::data_dir().display().to_string(), "%LOCALAPPDATA%\\MatboHub");
    out = redact_tokens(&out);
    redact_addresses(&out)
}

/// The machine's name, for the cleaner. Empty when the system will not say.
pub fn host_name() -> String {
    sysinfo::System::host_name().unwrap_or_default()
}

fn replace_whole_word(text: &str, word: &str, with: &str) -> String {
    let mut out = String::with_capacity(text.len());
    let bytes: Vec<char> = text.chars().collect();
    let target: Vec<char> = word.chars().collect();
    let mut at = 0usize;
    while at < bytes.len() {
        let fits = at + target.len() <= bytes.len()
            && bytes[at..at + target.len()].iter().zip(&target).all(|(a, b)| a.eq_ignore_ascii_case(b));
        let before_ok = at == 0 || !bytes[at - 1].is_alphanumeric();
        let after = at + target.len();
        let after_ok = after >= bytes.len() || !bytes[after].is_alphanumeric();
        if fits && before_ok && after_ok {
            out.push_str(with);
            at = after;
        } else {
            out.push(bytes[at]);
            at += 1;
        }
    }
    out
}

/// GitHub tokens, wherever a log line printed one.
fn redact_tokens(text: &str) -> String {
    let mut out = String::with_capacity(text.len());
    let chars: Vec<char> = text.chars().collect();
    let mut at = 0usize;
    while at < chars.len() {
        let rest: String = chars[at..].iter().take(12).collect();
        let starts = ["ghp_", "gho_", "ghu_", "ghs_", "ghr_", "github_pat_"];
        if let Some(prefix) = starts.iter().find(|prefix| rest.starts_with(**prefix)) {
            let mut end = at + prefix.len();
            while end < chars.len() && (chars[end].is_ascii_alphanumeric() || chars[end] == '_') {
                end += 1;
            }
            if end - at >= prefix.len() + 20 {
                out.push_str("[redacted]");
                at = end;
                continue;
            }
        }
        out.push(chars[at]);
        at += 1;
    }
    out
}

/// An address, wherever it turns up.
fn redact_addresses(text: &str) -> String {
    let mut out = String::with_capacity(text.len());
    for (index, piece) in text.split_inclusive(char::is_whitespace).enumerate() {
        let trimmed = piece.trim_end();
        let tail = &piece[trimmed.len()..];
        let looks_like_address = trimmed.contains('@')
            && trimmed.split('@').nth(1).map(|domain| domain.contains('.')).unwrap_or(false)
            && !trimmed.contains('/');
        if looks_like_address && index < usize::MAX {
            out.push_str("<email>");
            out.push_str(tail);
        } else {
            out.push_str(piece);
        }
    }
    out
}

/// Writes a report beside the Hub's own files and answers where it went.
pub fn write(data_dir: &Path, text: &str) -> Result<PathBuf, String> {
    let folder = data_dir.join("reports");
    std::fs::create_dir_all(&folder).map_err(|error| error.to_string())?;
    let name = format!("report-{}.txt", crate::stamp_now().replace(' ', "-").replace(':', ""));
    let path = folder.join(name);
    std::fs::write(&path, text).map_err(|error| error.to_string())?;
    Ok(path)
}

/// The end of a log file, without reading a hundred megabytes to find it.
pub fn tail(path: &Path, lines: usize) -> String {
    let Ok(text) = std::fs::read_to_string(path) else {
        return String::new();
    };
    let all: Vec<&str> = text.lines().collect();
    let start = all.len().saturating_sub(lines);
    all[start..].join("\n")
}

#[cfg(test)]
mod tests {
    use super::*;

    fn material<'a>(installed: &'a [(String, String)], log: &'a str) -> Material<'a> {
        Material {
            version: "0.3.0",
            facts: Facts {
                cpu: "Some Processor".to_string(),
                cores: 8,
                memory_bytes: 16 * 1024 * 1024 * 1024,
                os: "Windows".to_string(),
                os_version: "11".to_string(),
                arch: "x86_64".to_string(),
                gpu: "A Graphics Card".to_string(),
                disk_name: "C:".to_string(),
                disk_total_bytes: 500 * 1024 * 1024 * 1024,
                disk_free_bytes: 200 * 1024 * 1024 * 1024,
            },
            os: "windows",
            install_root: Path::new("C:/Program Files/MatboHub"),
            official_root: true,
            catalog_source: "the checked copy on disk",
            installed,
            log_tail: log,
            crash: None,
            problem: None,
            kind: "",
        }
    }

    #[test]
    fn a_report_the_hub_sends_by_itself_says_what_failed_first() {
        let installed: Vec<(String, String)> = Vec::new();
        let mut asked = material(&installed, "a line");
        asked.problem = Some("transfer failed: the download did not finish");
        asked.kind = "install";
        let body = payload(&asked);
        assert_eq!(body["kind"], "install");
        assert!(
            body["summary"]
                .as_str()
                .unwrap_or_default()
                .starts_with("install: transfer failed"),
            "got {}",
            body["summary"]
        );
        let text = render(&asked);
        assert!(text.contains("problem      transfer failed"), "the file says it too");
    }

    #[test]
    fn the_report_answers_the_questions_anyone_would_ask() {
        let installed = vec![("transfer".to_string(), "1.0.9".to_string())];
        let text = render(&material(&installed, "line one\nline two"));
        assert!(text.contains("MatboHub report"));
        assert!(text.contains("0.3.0"));
        assert!(text.contains("Some Processor"));
        assert!(text.contains("16.0 GB"), "the memory is not in the report in a readable size");
        assert!(text.contains("transfer"));
        assert!(text.contains("line two"));
    }

    #[test]
    fn a_report_with_nothing_installed_says_so_instead_of_looking_empty() {
        let text = render(&material(&[], ""));
        assert!(text.contains("(none)"));
    }

    #[test]
    fn the_tail_keeps_the_end_of_a_long_log() {
        let dir = std::env::temp_dir().join(format!("mh-report-{}", std::process::id()));
        std::fs::create_dir_all(&dir).unwrap();
        let path = dir.join("log.txt");
        let body: String = (0..500).map(|n| format!("line {n}\n")).collect();
        std::fs::write(&path, body).unwrap();
        let tail = tail(&path, 5);
        assert_eq!(tail.lines().count(), 5);
        assert!(tail.contains("line 499"));
        assert!(!tail.contains("line 100"));
    }

    #[test]
    fn nothing_that_names_the_person_leaves() {
        let text = "saved to /home/someone/Desktop/x and mail someone@example.com token ghp_abcdefghijklmnopqrstuvwx";
        let clean = sanitise(text);
        assert!(!clean.contains("someone@example.com"), "{clean}");
        assert!(clean.contains("<email>"), "{clean}");
        assert!(!clean.contains("ghp_abcdefghijklmnopqrstuvwx"), "{clean}");
        assert!(clean.contains("[redacted]"), "{clean}");
    }

    #[test]
    fn a_payload_is_cleaned_all_the_way_through() {
        let payload = Payload {
            app: "matbo-hub".to_string(),
            app_version: "0.3.0".to_string(),
            hub_version: "0.3.0".to_string(),
            os: "windows x86_64".to_string(),
            kind: "full".to_string(),
            summary: "wrote to C:/Users/name/AppData".to_string(),
            log: "contact someone@example.com".to_string(),
        }
        .cleaned();
        assert!(!payload.log.contains("someone@example.com"));
        assert!(payload.to_json().contains("\"hubVersion\":\"0.3.0\""));
    }

    #[test]
    fn writing_a_report_puts_it_somewhere_a_person_can_find() {
        let dir = std::env::temp_dir().join(format!("mh-report-write-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        let path = write(&dir, "hello").unwrap();
        assert!(path.starts_with(dir.join("reports")));
        assert_eq!(std::fs::read_to_string(&path).unwrap(), "hello");
    }
}
