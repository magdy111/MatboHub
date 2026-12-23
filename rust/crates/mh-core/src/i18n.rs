//! The words. Arabic and English from the first line of the rebuild, taken from the same
//! `ui/i18n/*.json` the WebView build uses, so the new window cannot invent a different name for
//! something the old one already names. Arabic is Modern Standard, and the interface is mirrored
//! when it is chosen.

use std::collections::BTreeMap;

use serde_json::Value;

/// The two languages the Hub speaks.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub enum Lang {
    #[default]
    En,
    Ar,
}

impl Lang {
    pub fn code(self) -> &'static str {
        match self {
            Lang::En => "en",
            Lang::Ar => "ar",
        }
    }

    /// True when the whole window has to mirror itself.
    pub fn is_rtl(self) -> bool {
        matches!(self, Lang::Ar)
    }

    pub fn other(self) -> Lang {
        match self {
            Lang::En => Lang::Ar,
            Lang::Ar => Lang::En,
        }
    }

    /// The label of the switch, in the language you are not currently reading.
    pub fn other_label(self) -> &'static str {
        match self {
            Lang::En => "العربية",
            Lang::Ar => "English",
        }
    }

    pub fn parse(text: &str) -> Option<Lang> {
        match text.trim().to_ascii_lowercase().as_str() {
            "ar" | "ar-eg" | "arabic" => Some(Lang::Ar),
            "en" | "en-us" | "english" => Some(Lang::En),
            _ => None,
        }
    }
}

const EN: &str = include_str!("../../../../ui/i18n/en.json");
const AR: &str = include_str!("../../../../ui/i18n/ar.json");

/// One language's strings, ready to ask for by key.
#[derive(Debug, Clone)]
pub struct Strings {
    lang: Lang,
    map: BTreeMap<String, String>,
}

impl Strings {
    pub fn load(lang: Lang) -> Strings {
        let raw = match lang {
            Lang::En => EN,
            Lang::Ar => AR,
        };
        let mut map = BTreeMap::new();
        if let Ok(Value::Object(entries)) = serde_json::from_str::<Value>(raw) {
            for (key, value) in entries {
                if let Some(text) = value.as_str() {
                    map.insert(key, text.to_string());
                }
            }
        }
        Strings { lang, map }
    }

    pub fn lang(&self) -> Lang {
        self.lang
    }

    /// The string for `key`. A key that is not there answers itself, which shows up in the window
    /// as an obviously wrong word rather than as a blank, and is logged once at startup.
    pub fn get<'a>(&'a self, key: &'a str) -> &'a str {
        self.map.get(key).map(String::as_str).unwrap_or(key)
    }

    /// A string with `{placeholders}` filled in, e.g. `minutes` → "{n} minutes".
    pub fn tf(&self, key: &str, pairs: &[(&str, &str)]) -> String {
        let mut text = self.get(key).to_string();
        for (name, value) in pairs {
            text = text.replace(&format!("{{{name}}}"), value);
        }
        text
    }

    /// The keys a screen asks for that this language does not have. Used by a test, not by the
    /// window: a missing word is a release problem, not a runtime one.
    pub fn missing(&self, keys: &[&str]) -> Vec<String> {
        keys.iter()
            .filter(|k| !self.map.contains_key(**k))
            .map(|k| (*k).to_string())
            .collect()
    }
}

/// Every word the home page asks for. A test keeps this list honest against both languages.
pub const HOME_KEYS: &[&str] = &[
    "nav_home",
    "nav_apps",
    "nav_settings",
    "nav_themes",
    "eyebrow",
    "hero_cta2",
    "install",
    "update",
    "open",
    "uptodate",
    "not_installed",
    "update_all",
    "check_again",
    "sec_updates",
    "sec_installed",
    "sec_available",
    "apps_word",
    "empty_no_apps",
    "empty_no_apps_body",
    "hero_prev",
    "hero_next",
    // The app's own page.
    "back",
    "current",
    "latest",
    "published",
    "size",
    "notes_label",
    "details_label",
    "category_label",
    // The channel row.
    "channel",
    "channel_hint",
    "stable",
    "beta",
    // The line that says the list may be old.
    "catalog_old_builtin",
    "catalog_old_unsigned",
    // The version history at the foot of the app's page.
    "version_history",
    "downloaded",
    "installed_tag",
    "restore",
];

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn both_languages_carry_every_word_the_home_page_needs() {
        for lang in [Lang::En, Lang::Ar] {
            let strings = Strings::load(lang);
            let missing = strings.missing(HOME_KEYS);
            assert!(missing.is_empty(), "{} is missing {missing:?}", lang.code());
        }
    }

    #[test]
    fn arabic_is_not_english() {
        let en = Strings::load(Lang::En);
        let ar = Strings::load(Lang::Ar);
        assert_ne!(en.get("nav_home"), ar.get("nav_home"));
        assert!(Lang::Ar.is_rtl());
        assert!(!Lang::En.is_rtl());
    }

    #[test]
    fn a_missing_key_answers_itself() {
        let en = Strings::load(Lang::En);
        assert_eq!(en.get("no_such_key"), "no_such_key");
    }

    #[test]
    fn placeholders_are_filled() {
        let en = Strings::load(Lang::En);
        let text = en.tf("minutes", &[("n", "5")]);
        assert!(text.contains('5'), "got {text}");
        assert!(!text.contains("{n}"), "got {text}");
    }
}
