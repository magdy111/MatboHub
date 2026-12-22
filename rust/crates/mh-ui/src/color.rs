//! The one place a design colour becomes a colour GPUI can draw.

use mh_core::theme::Rgba;

/// GPUI writes colours as `0xRRGGBBAA`.
pub fn to_gpui(color: Rgba) -> gpui::Rgba {
    let alpha = (color.a.clamp(0.0, 1.0) * 255.0).round() as u32;
    gpui::rgba(
        ((color.r as u32) << 24) | ((color.g as u32) << 16) | ((color.b as u32) << 8) | alpha,
    )
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_solid_colour_keeps_its_bytes() {
        let color = to_gpui(Rgba::rgb(0x1B1B1E));
        assert_eq!(color, gpui::rgba(0x1B1B1EFF));
    }

    #[test]
    fn transparency_survives_the_trip() {
        let color = to_gpui(Rgba::alpha(0xFFFFFF, 0.5));
        assert_eq!(color, gpui::rgba(0xFFFFFF80));
    }
}
