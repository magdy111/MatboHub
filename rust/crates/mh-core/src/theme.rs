//! The colours, straight out of the approved design's `tokens.css`. The Hub keeps its own copy
//! of the values rather than reading the stylesheet, because the WebView build will be deleted
//! once this one is proven, and a design that lives in two places drifts.

/// A colour, kept as plain numbers so this crate needs no graphics library.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Rgba {
    pub r: u8,
    pub g: u8,
    pub b: u8,
    pub a: f32,
}

impl Rgba {
    pub const fn rgb(hex: u32) -> Rgba {
        Rgba { r: ((hex >> 16) & 0xFF) as u8, g: ((hex >> 8) & 0xFF) as u8, b: (hex & 0xFF) as u8, a: 1.0 }
    }

    pub const fn alpha(hex: u32, a: f32) -> Rgba {
        Rgba { r: ((hex >> 16) & 0xFF) as u8, g: ((hex >> 8) & 0xFF) as u8, b: (hex & 0xFF) as u8, a }
    }

    /// The same colour at a different opacity, for a hover or a scrim.
    pub fn with_alpha(self, a: f32) -> Rgba {
        Rgba { a, ..self }
    }
}

/// Which palette the window is drawn in.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub enum Palette {
    #[default]
    Matbo,
    Paper,
    Midnight,
    Graphite,
    Amber,
    Ink,
}

impl Palette {
    /// The palette's name as the Themes page writes it.
    pub fn id(self) -> &'static str {
        match self {
            Palette::Matbo => "matbo",
            Palette::Paper => "paper",
            Palette::Midnight => "midnight",
            Palette::Graphite => "graphite",
            Palette::Amber => "amber",
            Palette::Ink => "ink",
        }
    }

    /// Every palette the Hub ships, in the order the Themes page shows them.
    pub const ALL: [Palette; 6] = [
        Palette::Matbo,
        Palette::Paper,
        Palette::Midnight,
        Palette::Graphite,
        Palette::Amber,
        Palette::Ink,
    ];

    /// The palette's name as a person reads it.
    pub fn title(self) -> &'static str {
        match self {
            Palette::Matbo => "Matbo",
            Palette::Paper => "Paper",
            Palette::Midnight => "Midnight",
            Palette::Graphite => "Graphite",
            Palette::Amber => "Amber",
            Palette::Ink => "Ink",
        }
    }

    pub fn is_light(self) -> bool {
        matches!(self, Palette::Paper)
    }
}

/// Every colour the window draws with.
#[derive(Debug, Clone, Copy)]
pub struct Tokens {
    pub content: Rgba,
    pub card: Rgba,
    pub text: Rgba,
    pub text2: Rgba,
    pub text3: Rgba,
    pub line: Rgba,
    pub fill: Rgba,
    pub fill2: Rgba,
    pub sel: Rgba,
    pub glass: Rgba,
    pub accent: Rgba,
    pub accent_ink: Rgba,
    /// The strip under a card's artwork. Black in every palette, on purpose.
    pub strip: Rgba,
    /// The four corner colours of the wall behind the window.
    pub wall: [Rgba; 4],
}

impl Rgba {
    /// A colour written the way the stylesheet and the settings file write it: `#RRGGBB`.
    pub fn from_hex(text: &str) -> Option<Rgba> {
        let hex = text.trim().trim_start_matches('#');
        if hex.len() != 6 || !hex.chars().all(|c| c.is_ascii_hexdigit()) {
            return None;
        }
        let value = u32::from_str_radix(hex, 16).ok()?;
        Some(Rgba::rgb(value))
    }

    /// The colour to write on top of this one: near-black on a light accent, white on a dark one.
    /// Uses the same weighting a screen does, so a mid blue gets white and a pale grey gets ink.
    pub fn ink_for(self) -> Rgba {
        let channel = |value: u8| {
            let v = value as f32 / 255.0;
            if v <= 0.039_28 { v / 12.92 } else { ((v + 0.055) / 1.055).powf(2.4) }
        };
        let luminance = 0.2126 * channel(self.r) + 0.7152 * channel(self.g) + 0.0722 * channel(self.b);
        if luminance > 0.40 { Rgba::rgb(0x14140F) } else { Rgba::rgb(0xFFFFFF) }
    }
}

/// The accent colours the Themes page offers, in the order the approved design lists them.
pub const ACCENTS: [&str; 7] = [
    "#C8703D", "#4C8DFF", "#3AAE7A", "#D9538A", "#8B6BE0", "#A9B0BC", "#D9503F",
];

impl Tokens {

    pub fn of(palette: Palette) -> Tokens {
        let mut tokens = match palette {
            Palette::Paper => Tokens::paper(),
            _ => Tokens::matbo(),
        };
        tokens.accent = match palette {
            Palette::Matbo | Palette::Paper => tokens.accent,
            Palette::Midnight => Rgba::rgb(0x5B8CFF),
            Palette::Graphite => Rgba::rgb(0xA9B0BC),
            Palette::Amber => Rgba::rgb(0xE0A33E),
            Palette::Ink => Rgba::rgb(0x38B2A3),
        };
        if palette != Palette::Matbo && palette != Palette::Paper {
            tokens.content = match palette {
                Palette::Midnight => Rgba::rgb(0x101827),
                Palette::Graphite => Rgba::rgb(0x232326),
                Palette::Amber => Rgba::rgb(0x211A12),
                Palette::Ink => Rgba::rgb(0x0D1416),
                _ => tokens.content,
            };
            tokens.card = match palette {
                Palette::Midnight => Rgba::rgb(0x18223A),
                Palette::Graphite => Rgba::rgb(0x2C2C31),
                Palette::Amber => Rgba::rgb(0x2C2317),
                Palette::Ink => Rgba::rgb(0x142023),
                _ => tokens.card,
            };
        }
        tokens
    }

    fn matbo() -> Tokens {
        Tokens {
            content: Rgba::rgb(0x1B1B1E),
            card: Rgba::rgb(0x242428),
            text: Rgba::rgb(0xEDEDF0),
            // Three greys only, and far enough apart that a heading never reads as body text.
            text2: Rgba::rgb(0xBABAC3),
            text3: Rgba::rgb(0x71717A),
            line: Rgba::alpha(0xFFFFFF, 0.09),
            fill: Rgba::alpha(0xFFFFFF, 0.075),
            fill2: Rgba::alpha(0xFFFFFF, 0.13),
            sel: Rgba::alpha(0xFFFFFF, 0.105),
            glass: Rgba::alpha(0x1E1F24, 0.72),
            accent: Rgba::rgb(0xD9824E),
            accent_ink: Rgba::rgb(0x1A1208),
            strip: Rgba::rgb(0x0E0E10),
            wall: [Rgba::rgb(0x1D2A52), Rgba::rgb(0x3A1F45), Rgba::rgb(0x0D2F36), Rgba::rgb(0x0B0D14)],
        }
    }

    fn paper() -> Tokens {
        Tokens {
            content: Rgba::rgb(0xF5F5F7),
            card: Rgba::rgb(0xFFFFFF),
            text: Rgba::rgb(0x191A1C),
            text2: Rgba::rgb(0x56565D),
            text3: Rgba::rgb(0x8A8A92),
            line: Rgba::alpha(0x000000, 0.09),
            fill: Rgba::alpha(0x000000, 0.055),
            fill2: Rgba::alpha(0x000000, 0.10),
            sel: Rgba::alpha(0x000000, 0.075),
            glass: Rgba::alpha(0xFAFAFC, 0.76),
            accent: Rgba::rgb(0xC8703D),
            accent_ink: Rgba::rgb(0xFFFFFF),
            strip: Rgba::rgb(0x0E0E10),
            wall: [Rgba::rgb(0xCFE0FF), Rgba::rgb(0xFFD9E6), Rgba::rgb(0xD8F2E8), Rgba::rgb(0xEEF2FB)],
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn every_palette_is_listed_once_and_has_a_name() {
        assert_eq!(Palette::ALL.len(), 6);
        let mut ids: Vec<&str> = Palette::ALL.iter().map(|palette| palette.id()).collect();
        ids.sort();
        ids.dedup();
        assert_eq!(ids.len(), 6, "a palette is listed twice");
        for palette in Palette::ALL {
            assert!(!palette.title().is_empty());
            assert_ne!(palette.title(), palette.id(), "{} has no name of its own", palette.id());
        }
    }

    #[test]
    fn a_hex_colour_reads_and_a_bad_one_does_not() {
        assert_eq!(Rgba::from_hex("#4C8DFF"), Some(Rgba::rgb(0x4C8DFF)));
        assert_eq!(Rgba::from_hex(" 4c8dff "), Some(Rgba::rgb(0x4C8DFF)));
        assert_eq!(Rgba::from_hex("#GGGGGG"), None);
        assert_eq!(Rgba::from_hex(""), None);
        assert_eq!(Rgba::from_hex("#12345"), None);
    }

    #[test]
    fn every_accent_in_the_list_is_a_real_colour_with_readable_ink() {
        for text in ACCENTS {
            let colour = Rgba::from_hex(text).unwrap_or_else(|| panic!("{text} is not a colour"));
            let ink = colour.ink_for();
            // White ink on a dark accent, dark ink on a light one: never the same colour twice.
            assert_ne!(ink, colour);
        }
        // A pale grey takes dark ink; a deep blue takes white.
        assert_eq!(Rgba::from_hex("#A9B0BC").unwrap().ink_for(), Rgba::rgb(0x14140F));
        assert_eq!(Rgba::from_hex("#4C8DFF").unwrap().ink_for(), Rgba::rgb(0xFFFFFF));
    }

    #[test]
    fn the_dark_palette_is_the_approved_one() {
        let t = Tokens::of(Palette::Matbo);
        assert_eq!(t.content, Rgba::rgb(0x1B1B1E));
        assert_eq!(t.card, Rgba::rgb(0x242428));
        assert_eq!(t.accent, Rgba::rgb(0xD9824E));
        assert_eq!(t.strip, Rgba::rgb(0x0E0E10));
    }

    #[test]
    fn every_palette_has_its_own_accent() {
        let accents: Vec<Rgba> = [
            Palette::Matbo,
            Palette::Paper,
            Palette::Midnight,
            Palette::Graphite,
            Palette::Amber,
            Palette::Ink,
        ]
        .iter()
        .map(|p| Tokens::of(*p).accent)
        .collect();
        assert_eq!(accents.len(), 6);
        assert!(accents.iter().all(|a| a.a == 1.0));
        assert_ne!(accents[0], accents[2]);
    }
}
