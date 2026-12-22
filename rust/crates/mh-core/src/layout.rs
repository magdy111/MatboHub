//! The page's measurements. Every number here comes from the approved design: the sidebar, the
//! toolbar, the billboard, the card, and the grid that lays them out at any window width.
//!
//! The grid is the one rule the owner stated for this rebuild: auto-fit with a ceiling of four
//! columns, so a wide window gets four, a narrow one gets three, then two, then one, and the
//! cards keep the same shape all the way down.

/// The fixed measurements of the frame and the cards.
#[derive(Debug, Clone, Copy)]
pub struct Metrics {
    /// The rail down the side.
    pub sidebar_w: f32,
    /// The bar across the top of the content.
    pub toolbar_h: f32,
    /// The page's own left and right padding, inside the content area.
    pub page_pad_x: f32,
    /// Between two cards, and between two rows of them.
    pub gap: f32,
    /// The most columns the grid may ever draw.
    pub max_cols: usize,
    /// Under this width a column is too narrow to read, so the grid drops one.
    pub min_card_w: f32,
    /// The artwork on top of a card.
    pub card_art_h: f32,
    /// The app's strip under the artwork: icon, name, version, button.
    pub card_strip_h: f32,
    /// The billboard at the top of the page.
    pub hero_h: f32,
    pub radius_window: f32,
    pub radius_card: f32,
    pub radius_hero: f32,
}

impl Default for Metrics {
    fn default() -> Self {
        Metrics {
            sidebar_w: 240.0,
            toolbar_h: 52.0,
            page_pad_x: 26.0,
            gap: 18.0,
            max_cols: 4,
            min_card_w: 232.0,
            card_art_h: 130.0,
            card_strip_h: 60.0,
            hero_h: 214.0,
            radius_window: 12.0,
            radius_card: 13.0,
            radius_hero: 16.0,
        }
    }
}

impl Metrics {
    /// The same page at a different size. Every pixel the design fixes is multiplied by the same
    /// number, which is how the Interface size setting works: the window framework has no zoom of
    /// its own, so the page is drawn bigger instead of being scaled afterwards.
    pub fn scaled(self, factor: f32) -> Metrics {
        let factor = if factor.is_finite() { factor.clamp(0.8, 1.25) } else { 1.0 };
        Metrics {
            sidebar_w: self.sidebar_w * factor,
            toolbar_h: self.toolbar_h * factor,
            page_pad_x: self.page_pad_x * factor,
            gap: self.gap * factor,
            min_card_w: self.min_card_w * factor,
            card_art_h: self.card_art_h * factor,
            card_strip_h: self.card_strip_h * factor,
            hero_h: self.hero_h * factor,
            radius_window: self.radius_window * factor,
            radius_card: self.radius_card * factor,
            radius_hero: self.radius_hero * factor,
            ..self
        }
    }

    /// The width the grid itself has to fill: the window minus the rail and the page padding.
    pub fn content_width(&self, window_w: f32) -> f32 {
        (window_w - self.sidebar_w - self.page_pad_x * 2.0).max(1.0)
    }

    /// How many cards fit across at this window width, never fewer than one and never more than
    /// four.
    pub fn columns(&self, window_w: f32) -> usize {
        let width = self.content_width(window_w);
        // n cards and n-1 gaps have to fit: n * min + (n - 1) * gap <= width.
        let fit = ((width + self.gap) / (self.min_card_w + self.gap)).floor();
        let fit = if fit.is_finite() && fit > 0.0 { fit as usize } else { 1 };
        fit.clamp(1, self.max_cols)
    }

    /// One card's width at this window width.
    pub fn card_width(&self, window_w: f32) -> f32 {
        let cols = self.columns(window_w) as f32;
        let width = self.content_width(window_w);
        ((width - self.gap * (cols - 1.0)) / cols).max(1.0)
    }

    /// A card's whole height: artwork plus strip.
    pub fn card_height(&self) -> f32 {
        self.card_art_h + self.card_strip_h
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_page_can_be_drawn_larger_or_smaller() {
        let normal = Metrics::default();
        let big = normal.scaled(1.25);
        assert_eq!(big.sidebar_w, 300.0);
        assert_eq!(big.card_art_h, 162.5);
        assert_eq!(big.max_cols, 4, "the ceiling on columns does not change with size");
        let small = normal.scaled(0.8);
        assert!(small.card_height() < normal.card_height());
        // A factor outside the allowed range is pulled back to it rather than trusted.
        assert_eq!(normal.scaled(3.0).sidebar_w, normal.scaled(1.25).sidebar_w);
        assert_eq!(normal.scaled(f32::NAN).sidebar_w, normal.sidebar_w);
    }

    #[test]
    fn the_grid_goes_four_three_two_one() {
        let m = Metrics::default();
        // Wide windows get four, the design's own width gets three, and it keeps stepping down.
        assert_eq!(m.columns(1600.0), 4);
        assert_eq!(m.columns(1256.0), 3);
        assert_eq!(m.columns(1000.0), 2);
        assert_eq!(m.columns(760.0), 1);
        assert_eq!(m.columns(480.0), 1);
        // Never more than four, however wide the screen is.
        assert_eq!(m.columns(3840.0), 4);
        // Never zero, however narrow.
        assert_eq!(m.columns(120.0), 1);
    }

    #[test]
    fn cards_fill_the_row_exactly() {
        let m = Metrics::default();
        for window in [1256.0_f32, 1000.0, 900.0, 760.0, 600.0] {
            let cols = m.columns(window) as f32;
            let total = m.card_width(window) * cols + m.gap * (cols - 1.0);
            let expected = m.content_width(window);
            assert!((total - expected).abs() < 0.5, "row {total} vs content {expected} at {window}");
        }
    }
}
