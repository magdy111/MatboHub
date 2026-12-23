//! Screens, and the rule that a window has to be visible on one of them.
//!
//! The Hub is used on a 4K monitor that gets resized all day, and on a laptop that gets unplugged.
//! A remembered window position is only a guess until it is checked against the screens that are
//! actually there now, which is what this file does.

/// A rectangle in screen coordinates.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Rect {
    pub x: f32,
    pub y: f32,
    pub w: f32,
    pub h: f32,
}

impl Rect {
    pub fn new(x: f32, y: f32, w: f32, h: f32) -> Rect {
        Rect { x, y, w, h }
    }

    pub fn right(&self) -> f32 {
        self.x + self.w
    }

    pub fn bottom(&self) -> f32 {
        self.y + self.h
    }

    /// How much of `self` is inside `other`, as a fraction of `self`'s area.
    pub fn overlap_fraction(&self, other: &Rect) -> f32 {
        let w = (self.right().min(other.right()) - self.x.max(other.x)).max(0.0);
        let h = (self.bottom().min(other.bottom()) - self.y.max(other.y)).max(0.0);
        if self.w <= 0.0 || self.h <= 0.0 {
            return 0.0;
        }
        (w * h) / (self.w * self.h)
    }

    pub fn clamp_into(&self, bounds: &Rect) -> Rect {
        let w = self.w.min(bounds.w).max(1.0);
        let h = self.h.min(bounds.h).max(1.0);
        let x = self.x.min(bounds.right() - w).max(bounds.x);
        let y = self.y.min(bounds.bottom() - h).max(bounds.y);
        Rect::new(x, y, w, h)
    }
}

/// One screen.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct DisplayInfo {
    pub id: u64,
    /// The whole screen.
    pub bounds: Rect,
    /// The part windows may use, which is smaller when there is a menu bar or a dock.
    pub visible: Rect,
    pub scale: f32,
}

impl DisplayInfo {
    /// The UI's own pixels per point, which is what the design's numbers are written in.
    pub fn scale_percent(&self) -> u32 {
        (self.scale * 100.0).round() as u32
    }
}

/// The window's remembered rectangle, moved and shrunk until it is comfortably on a screen.
///
/// "Comfortably" means at least a third of it visible: a window with one corner on a screen is
/// still a window the owner cannot use.
pub fn fit_to_displays(wanted: Rect, displays: &[DisplayInfo]) -> Rect {
    if displays.is_empty() {
        return wanted;
    }
    // A window remembered at exactly (0,0) was never really placed: that is what the default
    // rectangle says, and on a Mac it puts the title bar under the menu bar. It is centred
    // instead, which is where a window nobody has moved belongs.
    if wanted.x == 0.0 && wanted.y == 0.0 {
        let main = displays[0].visible;
        let w = wanted.w.min(main.w * 0.9).max(480.0);
        let h = wanted.h.min(main.h * 0.9).max(360.0);
        return Rect::new(main.x + (main.w - w) / 2.0, main.y + (main.h - h) / 2.0, w, h);
    }
    let best = displays
        .iter()
        .map(|display| (display, wanted.overlap_fraction(&display.visible)))
        .max_by(|a, b| a.1.partial_cmp(&b.1).unwrap_or(std::cmp::Ordering::Equal));

    match best {
        Some((display, overlap)) if overlap >= 0.34 => wanted.clamp_into(&display.visible),
        // The screen it was last on is gone, or it is almost entirely off-screen: put it on the
        // main screen, centred, at the size it had.
        _ => {
            let main = displays[0].visible;
            let w = wanted.w.min(main.w * 0.9).max(480.0);
            let h = wanted.h.min(main.h * 0.9).max(360.0);
            Rect::new(main.x + (main.w - w) / 2.0, main.y + (main.h - h) / 2.0, w, h)
        }
    }
}

/// The window a first run should open: the design's own size, in the middle of the main screen.
///
/// The default rectangle sits at (0,0), which every screen counts as "on screen", so a Hub that
/// has never been placed would open in the corner and stay there. This is the answer for a
/// machine with nothing remembered: middle, not corner.
pub fn first_window(displays: &[DisplayInfo]) -> crate::WindowState {
    let design = crate::WindowState::default();
    if displays.is_empty() {
        return design;
    }
    let main = displays[0].visible;
    let w = design.width.min(main.w * 0.9).max(480.0);
    let h = design.height.min(main.h * 0.9).max(360.0);
    crate::WindowState {
        x: main.x + (main.w - w) / 2.0,
        y: main.y + (main.h - h) / 2.0,
        width: w,
        height: h,
        maximized: false,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn display(id: u64, x: f32, y: f32, w: f32, h: f32) -> DisplayInfo {
        DisplayInfo { id, bounds: Rect::new(x, y, w, h), visible: Rect::new(x, y, w, h), scale: 1.0 }
    }

    #[test]
    fn a_window_on_a_screen_stays_where_it_is() {
        let screens = vec![display(1, 0.0, 0.0, 1920.0, 1080.0)];
        let wanted = Rect::new(100.0, 100.0, 1256.0, 856.0);
        assert_eq!(fit_to_displays(wanted, &screens), wanted);
    }

    #[test]
    fn a_window_from_a_screen_that_is_gone_comes_home() {
        let screens = vec![display(1, 0.0, 0.0, 1920.0, 1080.0)];
        let wanted = Rect::new(3000.0, 200.0, 1200.0, 800.0);
        let fitted = fit_to_displays(wanted, &screens);
        assert!(fitted.x < 1920.0 && fitted.x >= 0.0);
        assert!(fitted.overlap_fraction(&screens[0].visible) > 0.9);
    }

    #[test]
    fn a_window_bigger_than_the_screen_is_shrunk_to_fit() {
        let screens = vec![display(1, 0.0, 0.0, 1280.0, 720.0)];
        let wanted = Rect::new(0.0, 0.0, 3000.0, 2000.0);
        let fitted = fit_to_displays(wanted, &screens);
        assert!(fitted.w <= 1280.0 && fitted.h <= 720.0);
    }

    #[test]
    fn with_no_screens_the_guess_is_kept() {
        let wanted = Rect::new(10.0, 20.0, 800.0, 600.0);
        assert_eq!(fit_to_displays(wanted, &[]), wanted);
    }

    #[test]
    fn a_window_remembered_at_nothing_is_centred_instead_of_left_in_the_corner() {
        let screens = vec![display(1, 0.0, 25.0, 1920.0, 1055.0)];
        let wanted = Rect::new(0.0, 0.0, 1256.0, 856.0);
        let fitted = fit_to_displays(wanted, &screens);
        assert!(fitted.x > 0.0 && fitted.y > 25.0, "still in the corner: {fitted:?}");
        assert!((fitted.x + fitted.w / 2.0 - 960.0).abs() < 1.0, "not centred: {fitted:?}");
    }
}
