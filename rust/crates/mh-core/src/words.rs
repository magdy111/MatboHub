//! The few words the Rust Hub needs that the WebView Hub never had.
//!
//! The rest of the page's language lives in `ui/i18n/*.json`, the file the old build still reads,
//! and this build shares it rather than forking it. Words for things only this build has - the
//! settings page, for one - live here instead, so the old build's files stay exactly as they are.

use crate::i18n::Lang;

/// One word, in the language the window is in. A key with no entry comes back as the key, which
/// is the same rule the shared strings use: a missing word is visible, not silent.
pub fn word(lang: Lang, key: &'static str) -> &'static str {
    match (key, lang) {
        ("settings_title", Lang::En) => "Settings",
        ("settings_title", Lang::Ar) => "الإعدادات",
        ("interface_size", Lang::En) => "Interface size",
        ("interface_size", Lang::Ar) => "حجم الواجهة",
        ("interface_size_note", Lang::En) => {
            "Everything in the window grows together. The window itself stays where it is."
        }
        ("interface_size_note", Lang::Ar) => {
            "كل حاجة في النافذة بتكبر مع بعضها. النافذة نفسها بتفضل زي ما هي."
        }
        ("coming_next", Lang::En) => "Accent colour, themes and the animation switch come next.",
        ("coming_next", Lang::Ar) => "الأكسنت والثيمات وزر الحركة هييجوا بعد كده.",
        (other, _) => other,
    }
}

/// Every key [`word`] knows, so a test can check both languages have all of them.
pub const KEYS: &[&str] = &[
    "settings_title",
    "interface_size",
    "interface_size_note",
    "coming_next",
];

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn both_languages_have_every_word() {
        for lang in [Lang::En, Lang::Ar] {
            for key in KEYS {
                assert_ne!(word(lang, key), *key, "{} has no word for {key}", lang.code());
            }
        }
    }

    #[test]
    fn arabic_is_not_english() {
        for key in KEYS {
            assert_ne!(word(Lang::Ar, key), word(Lang::En, key), "{key} was copied, not translated");
        }
    }
}
