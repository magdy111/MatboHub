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
    /// The disk the Hub is installed on, and how much room is left on it. A build that fails with
    /// no room is the one failure a report can explain in a single line.
    pub disk_name: String,
    pub disk_total_bytes: u64,
    pub disk_free_bytes: u64,
    /// The graphics card, when the system will say. Empty when it will not, so the report can
    /// leave the row out instead of writing "unknown" as if that were a fact.
    pub gpu: String,
}

impl Facts {
    /// The facts as rows of a report, in the order a person reads them.
    pub fn rows(&self) -> Vec<(&'static str, String)> {
        vec![
            ("System", format!("{} {}", self.os, self.os_version).trim().to_string()),
            ("Processor", format!("{} ({} cores)", self.cpu, self.cores)),
            ("Memory", mh_core::human_size(self.memory_bytes)),
            ("Build", self.arch.clone()),
            (
                "Graphics",
                if self.gpu.is_empty() {
                    "not readable on this system".to_string()
                } else {
                    self.gpu.clone()
                },
            ),
            (
                "Disk",
                if self.disk_total_bytes == 0 {
                    "not readable".to_string()
                } else {
                    format!(
                        "{} - {} free of {}",
                        self.disk_name,
                        mh_core::human_size(self.disk_free_bytes),
                        mh_core::human_size(self.disk_total_bytes)
                    )
                },
            ),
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
            disk_name: String::new(),
            disk_total_bytes: 0,
            disk_free_bytes: 0,
            gpu: String::new(),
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

    let disk = disk();
    Facts {
        cpu,
        cores: system.cpus().len().max(1),
        memory_bytes: system.total_memory(),
        os: System::name().ok().unwrap_or_else(|| std::env::consts::OS.to_string()),
        os_version: System::os_version().ok().unwrap_or_default(),
        arch: std::env::consts::ARCH.to_string(),
        disk_name: disk.0,
        disk_total_bytes: disk.1,
        disk_free_bytes: disk.2,
        gpu: gpu_name(),
    }
}

/// The graphics card's name, from the record the driver writes.
///
/// Windows keeps the display adapter's description in the class key for display drivers; reading
/// it costs nothing and starts no program, which is the rule for everything in this Hub. On macOS
/// the system will not hand it over without asking a program that is not part of the app, so the
/// row says it could not be read rather than guessing.
#[cfg(target_os = "windows")]
fn gpu_name() -> String {
    const CLASS: &str = r"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
    let machine = windows_registry::LOCAL_MACHINE;
    let Ok(key) = machine.open(CLASS) else {
        return String::new();
    };
    let Ok(names) = key.keys() else {
        return String::new();
    };
    for name in names {
        // The instances are the four-digit folders; the key also holds values of its own.
        if name.len() != 4 || !name.chars().all(|c| c.is_ascii_digit()) {
            continue;
        }
        let Ok(instance) = key.open(&name) else { continue };
        let Ok(description) = instance.get_string("DriverDesc") else { continue };
        let description = description.trim().to_string();
        if !description.is_empty() {
            return description;
        }
    }
    String::new()
}

#[cfg(not(target_os = "windows"))]
fn gpu_name() -> String {
    String::new()
}

/// The room on the disk the Hub lives on: its name, its size, and what is left.
fn disk() -> (String, u64, u64) {
    let disks = match sysinfo::Disks::new_with_refreshed_list() {
        Ok(disks) => disks,
        Err(_) => return (String::new(), 0, 0),
    };
    // The disk the running program is on, so a report never describes a disk the Hub is not on.
    let here = std::env::current_exe().ok();
    let chosen = here
        .as_ref()
        .and_then(|exe| {
            disks.iter()
                .filter(|disk| exe.starts_with(disk.mount_point()))
                .max_by_key(|disk| disk.mount_point().as_os_str().len())
        })
        .or_else(|| disks.iter().next());
    match chosen {
        Some(disk) => (
            disk.mount_point().display().to_string(),
            disk.total_space(),
            disk.available_space(),
        ),
        None => (String::new(), 0, 0),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_disk_is_read_and_free_is_not_more_than_the_whole() {
        let (name, total, free) = disk();
        if total > 0 {
            assert!(free <= total, "more free space than the disk has: {free} of {total}");
            assert!(!name.is_empty(), "a disk with no name");
        }
        let rows = facts().rows();
        assert!(rows.iter().any(|(key, _)| *key == "Disk"), "the report has no disk row");
        assert!(
            rows.iter().any(|(key, _)| *key == "Graphics"),
            "the report has no graphics row"
        );
    }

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
        assert_eq!(rows.len(), 6, "the report has a row for each fact");
        for (label, value) in rows {
            assert!(!label.is_empty());
            assert!(!value.trim().is_empty(), "{label} has no value");
        }
    }
}

/// Whether this Mac can make a Metal device at all, and what it is called.
///
/// The window is drawn through Metal, so a machine where the device cannot be made shows an empty
/// window and says nothing. This asks the system the one question that separates "the driver will
/// not give us a device" from "we have a device and still draw nothing".
#[cfg(target_os = "macos")]
pub fn metal_device() -> Option<String> {
    use std::ffi::{c_char, c_void, CStr};

    #[link(name = "Metal", kind = "framework")]
    extern "C" {
        fn MTLCreateSystemDefaultDevice() -> *mut c_void;
    }
    #[link(name = "objc", kind = "dylib")]
    extern "C" {
        fn objc_msgSend() -> *mut c_void;
    }

    let device = unsafe { MTLCreateSystemDefaultDevice() };
    if device.is_null() {
        return None;
    }
    // `name` is the first selector every Metal device answers with a string.
    type NameFn = unsafe extern "C" fn(*mut c_void, *const c_char) -> *mut c_void;
    type Utf8Fn = unsafe extern "C" fn(*mut c_void) -> *const c_char;
    let send: NameFn = unsafe { std::mem::transmute(objc_msgSend as *const ()) };
    let text = unsafe { send(device, c"name".as_ptr()) };
    if text.is_null() {
        return Some("a Metal device with no name".to_string());
    }
    let utf8: Utf8Fn = unsafe { std::mem::transmute(objc_msgSend as *const ()) };
    let bytes = unsafe { utf8(text) };
    if bytes.is_null() {
        return Some("a Metal device with no name".to_string());
    }
    Some(unsafe { CStr::from_ptr(bytes) }.to_string_lossy().to_string())
}

#[cfg(not(target_os = "macos"))]
pub fn metal_device() -> Option<String> {
    None
}
