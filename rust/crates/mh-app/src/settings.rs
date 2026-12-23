//! The handful of choices the Hub remembers between runs. Small on purpose: everything else the
//! window shows comes from the catalog or from the machine.

use std::fs;
use std::path::Path;

use serde::{Deserialize, Serialize};

use mh_core::i18n::Lang;
use mh_core::theme::Palette;

#[derive(Debug, Clone, Deserialize, Serialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Settings {
    /// `en` or `ar`.
    pub language: String,
    /// One of the palette ids.
    pub palette: String,
    /// The app whose page was open when the Hub was last closed, if any.
    pub last_app: Option<String>,
    /// How far down the page was scrolled.
    pub scroll: f32,
    /// The Interface size setting, as a percentage: 80 to 125, 100 being the design's own size.
    pub ui_scale: u16,
    /// The accent colour the owner picked, as `#RRGGBB`. Empty means the palette's own.
    pub accent: String,
    /// Whether that colour is used. Off means the palette's own accent, the choice kept.
    pub accent_on: bool,
    /// Whether the pages are allowed to move.
    pub motion: bool,
    /// Whether the palette follows the system's light or dark setting. The person's own pick in
    /// the themes page turns this off, so a choice they made is never overridden on the next start.
    pub follow_system: bool,
    /// `stable` or `beta`: whether the prerelease apps are shown beside the stable ones.
    pub channel: String,
    /// Whether a failure is reported by itself. On by default, the way the WebView build had it:
    /// the person can switch it off, and then nothing leaves the machine without being asked.
    pub auto_report: bool,
}

impl Default for Settings {
    fn default() -> Self {
        Settings {
            language: "en".to_string(),
            palette: "matbo".to_string(),
            last_app: None,
            scroll: 0.0,
            ui_scale: 100,
            accent: String::new(),
            accent_on: true,
            motion: true,
            follow_system: true,
            channel: "stable".to_string(),
            auto_report: true,
        }
    }
}

impl Settings {
    pub fn load(path: &Path) -> Settings {
        fs::read(path)
            .ok()
            .and_then(|bytes| serde_json::from_slice(&bytes).ok())
            .unwrap_or_default()
    }

    pub fn save(&self, path: &Path) -> std::io::Result<()> {
        if let Some(parent) = path.parent() {
            fs::create_dir_all(parent)?;
        }
        let bytes = serde_json::to_vec_pretty(self).map_err(std::io::Error::other)?;
        let temporary = path.with_extension("json.tmp");
        fs::write(&temporary, &bytes)?;
        fs::rename(&temporary, path)
    }

    pub fn lang(&self) -> Lang {
        Lang::parse(&self.language).unwrap_or_default()
    }

    pub fn palette(&self) -> Palette {
        match self.palette.as_str() {
            "paper" => Palette::Paper,
            "midnight" => Palette::Midnight,
            "graphite" => Palette::Graphite,
            "amber" => Palette::Amber,
            "ink" => Palette::Ink,
            _ => Palette::Matbo,
        }
    }

    /// The accent colour as the window wants it, when one was picked.
    pub fn accent(&self) -> Option<mh_core::theme::Rgba> {
        if self.accent.trim().is_empty() {
            None
        } else {
            mh_core::theme::Rgba::from_hex(&self.accent)
        }
    }

    pub fn set_accent(&mut self, text: &str) {
        self.accent = mh_core::theme::Rgba::from_hex(text)
            .map(|_| text.trim().trim_start_matches('#').to_uppercase())
            .unwrap_or_default();
    }

    pub fn set_motion(&mut self, on: bool) {
        self.motion = on;
    }

    /// True when the channel is the one that shows prerelease versions.
    pub fn beta(&self) -> bool {
        self.channel == "beta"
    }

    pub fn set_beta(&mut self, on: bool) {
        self.channel = if on { "beta".to_string() } else { "stable".to_string() };
    }

    pub fn set_auto_report(&mut self, on: bool) {
        self.auto_report = on;
    }

    /// The Interface size setting as a factor the window can multiply its measurements by.
    pub fn ui_scale(&self) -> f32 {
        self.ui_scale.clamp(80, 125) as f32 / 100.0
    }

    pub fn set_palette(&mut self, id: &str) {
        self.palette = match id {
            "paper" | "midnight" | "graphite" | "amber" | "ink" => id.to_string(),
            _ => "matbo".to_string(),
        };
    }

    pub fn set_ui_scale(&mut self, percent: u16) {
        self.ui_scale = percent.clamp(80, 125);
    }

    pub fn set_lang(&mut self, lang: Lang) {
        self.language = lang.code().to_string();
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_fresh_install_speaks_english_in_the_dark_palette() {
        let settings = Settings::default();
        assert_eq!(settings.lang(), Lang::En);
        assert_eq!(settings.palette(), Palette::Matbo);
    }

    #[test]
    fn a_choice_survives_a_restart() {
        let dir = std::env::temp_dir().join(format!("mh-settings-{}", std::process::id()));
        let path = dir.join("settings.json");
        let mut settings = Settings::default();
        settings.set_lang(Lang::Ar);
        settings.palette = "ink".to_string();
        settings.save(&path).unwrap();

        let read = Settings::load(&path);
        assert_eq!(read.lang(), Lang::Ar);
        assert_eq!(read.palette(), Palette::Ink);
    }
}
