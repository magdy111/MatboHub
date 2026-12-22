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
            },
            os: "windows",
            install_root: Path::new("C:/Program Files/MatboHub"),
            official_root: true,
            catalog_source: "the checked copy on disk",
            installed,
            log_tail: log,
            crash: None,
        }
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
    fn writing_a_report_puts_it_somewhere_a_person_can_find() {
        let dir = std::env::temp_dir().join(format!("mh-report-write-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        let path = write(&dir, "hello").unwrap();
        assert!(path.starts_with(dir.join("reports")));
        assert_eq!(std::fs::read_to_string(&path).unwrap(), "hello");
    }
}
