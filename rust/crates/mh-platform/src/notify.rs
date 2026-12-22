//! What the Hub is allowed to say to the person when the window is not in front of them: an app
//! finished installing, an update is waiting, something failed.
//!
//! The words are built here, the showing is the window framework's job (it has a native
//! notification path on both platforms). Keeping the two apart means the wording is testable and
//! the notification cannot grow a second vocabulary.

/// The one line a notification carries.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Notice {
    pub title: String,
    pub body: String,
    /// The same tag replaces the earlier notification instead of stacking a second one.
    pub tag: String,
}

impl Notice {
    pub fn new(tag: &str, title: impl Into<String>, body: impl Into<String>) -> Notice {
        Notice { title: title.into(), body: body.into(), tag: tag.to_string() }
    }

    /// An app finished installing.
    pub fn installed(name: &str, version: &str) -> Notice {
        Notice::new(
            "installed",
            format!("{name} {version}"),
            "Installed. It starts on its own.".to_string(),
        )
    }

    /// An app has an update waiting. One notification for all of them, not one each.
    pub fn updates_waiting(count: usize) -> Notice {
        let body = if count == 1 {
            "One app has an update ready.".to_string()
        } else {
            format!("{count} apps have updates ready.")
        };
        Notice::new("updates", "MatboHub", body)
    }

    /// Something failed, in words that do not blame the person.
    pub fn failed(name: &str, why: &str) -> Notice {
        Notice::new("failed", format!("{name} did not install"), why.to_string())
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn one_update_says_one() {
        assert_eq!(Notice::updates_waiting(1).body, "One app has an update ready.");
        assert_eq!(Notice::updates_waiting(3).body, "3 apps have updates ready.");
    }

    #[test]
    fn the_tag_is_what_replaces_an_earlier_notice() {
        assert_eq!(Notice::installed("Teleport", "1.0.9").tag, "installed");
        assert_eq!(Notice::updates_waiting(2).tag, "updates");
    }
}
