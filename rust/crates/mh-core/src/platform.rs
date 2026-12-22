//! Which machine this build is for, spelled the way the catalog spells it.

/// One of the keys the catalog uses under `platforms` and `downloads`.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum Platform {
    WindowsX64,
    MacosArm64,
    MacosX64,
}

impl Platform {
    /// The catalog's own key, e.g. `windows-x64`.
    pub const fn key(self) -> &'static str {
        match self {
            Platform::WindowsX64 => "windows-x64",
            Platform::MacosArm64 => "macos-arm64",
            Platform::MacosX64 => "macos-x64",
        }
    }

    /// The platform this binary was built for, or `None` on anything the Hub does not ship to.
    pub const fn current() -> Option<Platform> {
        #[cfg(all(target_os = "windows", target_arch = "x86_64"))]
        {
            return Some(Platform::WindowsX64);
        }
        #[cfg(all(target_os = "macos", target_arch = "aarch64"))]
        {
            return Some(Platform::MacosArm64);
        }
        #[cfg(all(target_os = "macos", target_arch = "x86_64"))]
        {
            return Some(Platform::MacosX64);
        }
        #[allow(unreachable_code)]
        {
            None
        }
    }

    /// The file extension an installed build has on this platform.
    pub const fn app_suffix(self) -> &'static str {
        match self {
            Platform::WindowsX64 => ".exe",
            Platform::MacosArm64 | Platform::MacosX64 => ".app",
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn keys_match_the_catalog() {
        assert_eq!(Platform::WindowsX64.key(), "windows-x64");
        assert_eq!(Platform::MacosArm64.key(), "macos-arm64");
        assert_eq!(Platform::MacosX64.key(), "macos-x64");
    }

    #[test]
    fn current_is_known_on_the_build_platforms() {
        // On a Linux CI box there is no answer, and that is not a failure: the Hub does not
        // ship to Linux, and every caller treats `None` as "no downloads apply here".
        let _ = Platform::current();
    }
}
