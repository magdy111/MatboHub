//! The two typefaces, carried inside the app so the window looks the same on a machine that has
//! never seen them. Inter for English, IBM Plex Sans Arabic for Arabic; both are open fonts, and
//! both are compiled into the binary rather than downloaded at run time.

use std::borrow::Cow;

use gpui::App;
use mh_core::i18n::Lang;

/// The English face. The same variable font the WebView build uses.
pub const INTER: &[u8] = include_bytes!("../assets/fonts/InterVariable.ttf");
/// The Arabic face, regular and semibold. Arabic has no synthetic bold worth looking at.
pub const PLEX_AR_REGULAR: &[u8] = include_bytes!("../assets/fonts/IBMPlexSansArabic-Regular.ttf");
pub const PLEX_AR_SEMIBOLD: &[u8] = include_bytes!("../assets/fonts/IBMPlexSansArabic-SemiBold.ttf");

/// The family the Inter file really declares. It is "Inter Variable", not "Inter": asking for a
/// family that does not exist draws no text at all on a Mac, where the name has to match.
pub const FAMILY_EN: &str = "Inter Variable";
pub const FAMILY_AR: &str = "IBM Plex Sans Arabic";

/// The family name to ask for in a given language.
pub fn family(lang: Lang) -> &'static str {
    match lang {
        Lang::En => FAMILY_EN,
        Lang::Ar => FAMILY_AR,
    }
}

/// Hands the fonts to the text system. Called once, before the first window opens.
/// The family to draw with, chosen from the families this machine actually has.
///
/// A family name that is not there draws nothing at all, and a window of empty text looks like a
/// broken app rather than a missing font. So the name the code would like is checked against the
/// system's own list, then against anything that starts the same way, and only then against a
/// family the system is known to ship.
pub fn resolve(names: &[String], lang: mh_core::i18n::Lang) -> String {
    let (wanted, fallback) = if lang.is_rtl() {
        (FAMILY_AR, if cfg!(target_os = "macos") { "Geeza Pro" } else { "Segoe UI" })
    } else {
        (FAMILY_EN, if cfg!(target_os = "macos") { "Helvetica Neue" } else { "Segoe UI" })
    };
    let lower = wanted.to_lowercase();
    if let Some(exact) = names.iter().find(|name| name.eq_ignore_ascii_case(wanted)) {
        return exact.clone();
    }
    if let Some(starts) = names
        .iter()
        .find(|name| name.to_lowercase().starts_with(&lower))
    {
        return starts.clone();
    }
    fallback.to_string()
}

pub fn register(cx: &mut App) -> Result<(), String> {
    cx.text_system()
        .add_fonts(vec![
            Cow::Borrowed(INTER),
            Cow::Borrowed(PLEX_AR_REGULAR),
            Cow::Borrowed(PLEX_AR_SEMIBOLD),
        ])
        .map_err(|error| format!("the built-in fonts could not be loaded: {error}"))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_fonts_are_real_truetype_files() {
        for font in [INTER, PLEX_AR_REGULAR, PLEX_AR_SEMIBOLD] {
            assert!(font.len() > 1000, "a font this small is not a font");
            assert!(font.starts_with(&[0x00, 0x01, 0x00, 0x00]), "not a TrueType file");
        }
    }

    #[test]
    fn each_language_asks_for_its_own_face() {
        // The name the file itself carries, not the one it is usually called: a family the system
        // does not have draws nothing at all, and "Inter Variable" is what InterVariable.ttf
        // calls itself.
        assert_eq!(family(Lang::En), "Inter Variable");
        assert_eq!(family(Lang::Ar), "IBM Plex Sans Arabic");
    }
}
