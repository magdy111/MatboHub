//! Version numbers as the Hub compares them: `major.minor.patch`, an optional pre-release tail,
//! and the rule that a pre-release is older than the release it leads to.

use std::cmp::Ordering;
use std::fmt;

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Version {
    pub major: u64,
    pub minor: u64,
    pub patch: u64,
    /// Everything after the first `-`, e.g. `beta.2`. `None` on a release.
    pub pre: Option<String>,
}

impl Version {
    /// Reads `1.2.3` or `1.2.3-beta.2`. Returns `None` for anything that is not a version, so a
    /// catalog entry with a typo is skipped rather than compared as zero.
    pub fn parse(text: &str) -> Option<Version> {
        let text = text.trim();
        let text = text.strip_prefix('v').unwrap_or(text);
        let (core, pre) = match text.split_once('-') {
            Some((core, pre)) => (core, Some(pre.to_string())),
            None => (text, None),
        };
        let mut parts = core.split('.');
        let major = parts.next()?.parse::<u64>().ok()?;
        let minor = parts.next().unwrap_or("0").parse::<u64>().ok()?;
        let patch = parts.next().unwrap_or("0").parse::<u64>().ok()?;
        if parts.next().is_some() {
            return None;
        }
        Some(Version { major, minor, patch, pre })
    }
}

impl fmt::Display for Version {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{}.{}.{}", self.major, self.minor, self.patch)?;
        if let Some(pre) = &self.pre {
            write!(f, "-{pre}")?;
        }
        Ok(())
    }
}

impl Ord for Version {
    fn cmp(&self, other: &Self) -> Ordering {
        self.major
            .cmp(&other.major)
            .then(self.minor.cmp(&other.minor))
            .then(self.patch.cmp(&other.patch))
            .then_with(|| match (&self.pre, &other.pre) {
                (None, None) => Ordering::Equal,
                // A release is newer than any pre-release of the same numbers.
                (None, Some(_)) => Ordering::Greater,
                (Some(_), None) => Ordering::Less,
                (Some(a), Some(b)) => a.cmp(b),
            })
    }
}

impl PartialOrd for Version {
    fn partial_cmp(&self, other: &Self) -> Option<Ordering> {
        Some(self.cmp(other))
    }
}

/// True only when `candidate` is strictly newer than `installed`. An unreadable version on
/// either side answers false: the Hub never offers an update it cannot justify.
pub fn is_newer(candidate: &str, installed: &str) -> bool {
    match (Version::parse(candidate), Version::parse(installed)) {
        (Some(a), Some(b)) => a > b,
        _ => false,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_plain_and_tagged() {
        assert_eq!(Version::parse("0.2.15").unwrap().to_string(), "0.2.15");
        assert_eq!(Version::parse("v1.0.9").unwrap().to_string(), "1.0.9");
        assert_eq!(Version::parse("2.1").unwrap().to_string(), "2.1.0");
        assert!(Version::parse("").is_none());
        assert!(Version::parse("one.two.three").is_none());
    }

    #[test]
    fn a_release_beats_its_own_prerelease() {
        assert!(Version::parse("0.3.0").unwrap() > Version::parse("0.3.0-beta.2").unwrap());
        assert!(Version::parse("0.3.0-beta.2").unwrap() > Version::parse("0.3.0-beta.1").unwrap());
    }

    #[test]
    fn updates_only_go_forward() {
        assert!(is_newer("0.2.15", "0.2.9"));
        assert!(!is_newer("0.2.9", "0.2.15"));
        assert!(!is_newer("0.2.15", "0.2.15"));
        assert!(!is_newer("garbage", "0.2.15"));
    }
}
