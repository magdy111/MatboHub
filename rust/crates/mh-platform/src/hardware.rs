//! The machine's own facts, for the report a person can send when something goes wrong.
//!
//! These are the questions a report has to answer before anyone can help: which processor, how
//! much memory, which version of the system. They are read from the system in-process - no
//! external program is started, which is the rule for everything in this Hub.

use sysinfo::System;

/// What the Hub knows about the machine it is running on.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Facts {
    /// The processor's own name, as the system reports it.
    pub cpu: String,
    /// How many logical processors.
    pub cores: usize,
    /// Total memory, in bytes.
    pub memory_bytes: u64,
    /// The system's name: "Windows", "macOS".
    pub os: String,
    /// The system's version string.
    pub os_version: String,
    /// The processor architecture this build was made for.
    pub arch: String,
}

impl Facts {
    /// The facts as rows of a report, in the order a person reads them.
    pub fn rows(&self) -> Vec<(&'static str, String)> {
        vec![
            ("System", format!("{} {}", self.os, self.os_version).trim().to_string()),
            ("Processor", format!("{} ({} cores)", self.cpu, self.cores)),
            ("Memory", mh_core::human_size(self.memory_bytes)),
            ("Build", self.arch.clone()),
        ]
    }
}

/// Reads the machine's facts once. Cheap enough to call when a report is asked for.
pub fn facts() -> Facts {
    let Ok(mut system) = System::new() else {
        return Facts {
            cpu: "an unnamed processor".to_string(),
            cores: 1,
            memory_bytes: 0,
            os: std::env::consts::OS.to_string(),
            os_version: String::new(),
            arch: std::env::consts::ARCH.to_string(),
        };
    };
    system.refresh_cpu_all();
    system.refresh_memory();

    let cpu = system
        .cpus()
        .first()
        .map(|cpu| cpu.brand().trim().to_string())
        .filter(|brand| !brand.is_empty())
        .unwrap_or_else(|| "an unnamed processor".to_string());

    Facts {
        cpu,
        cores: system.cpus().len().max(1),
        memory_bytes: system.total_memory(),
        os: System::name().ok().unwrap_or_else(|| std::env::consts::OS.to_string()),
        os_version: System::os_version().ok().unwrap_or_default(),
        arch: std::env::consts::ARCH.to_string(),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_facts_are_real_numbers() {
        let facts = facts();
        assert!(!facts.cpu.is_empty());
        assert!(facts.cores >= 1, "a machine with no cores");
        // Bytes, not kilobytes: a wrong unit here would put a 16 GB machine in the report as
        // 16 MB, and every reader of that report would be misled.
        assert!(
            facts.memory_bytes > 512 * 1024 * 1024,
            "memory came back as {} - that is not a plausible number of bytes",
            facts.memory_bytes
        );
        assert!(facts.memory_bytes < 4 * 1024 * 1024 * 1024 * 1024, "more memory than exists");
        assert!(!facts.os.is_empty());
        assert!(!facts.arch.is_empty());
    }

    #[test]
    fn the_report_rows_say_something() {
        let facts = facts();
        let rows = facts.rows();
        assert_eq!(rows.len(), 4);
        for (label, value) in rows {
            assert!(!label.is_empty());
            assert!(!value.trim().is_empty(), "{label} has no value");
        }
    }
}
