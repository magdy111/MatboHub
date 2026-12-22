//! The motion the owner approved, as numbers: one curve, five timings, nothing that snaps.
//!
//! Every animation in the Hub is expressed here and nowhere else, so the window, the cards and
//! the page all move at the same speed and on the same curve. `cubic-bezier(.22, 1, .36, 1)` is
//! the curve from the approved clip; 200ms is the grid's arrival, 20ms the gap between one card
//! and the next, 280ms the artwork and 180ms the words under it.

use std::time::Duration;

/// The grid's arrival.
pub const REVEAL_MS: u64 = 200;
/// The gap between one card landing and the next.
pub const STAGGER_MS: u64 = 20;
/// The artwork, which travels further and so takes longer than the words.
pub const ICON_MS: u64 = 280;
/// The words and the strip under the artwork.
pub const CONTENT_MS: u64 = 180;
/// The card under the pointer.
pub const HOVER_MS: u64 = 140;
/// The billboard's own cross-fade.
pub const HERO_MS: u64 = 400;

/// The approved curve: `cubic-bezier(.22, 1, .36, 1)`. Fast away from the start, long and soft
/// at the end, which is what makes the cards look like they settle rather than stop.
pub const EASE_X1: f32 = 0.22;
pub const EASE_Y1: f32 = 1.0;
pub const EASE_X2: f32 = 0.36;
pub const EASE_Y2: f32 = 1.0;

/// A cubic Bézier easing function, the same maths a browser runs for `cubic-bezier()`.
///
/// The curve is defined by two control points; `x` is time and `y` is progress. Solving it means
/// finding the curve parameter whose `x` equals the time we were given, which is what the
/// Newton steps below do. Eight steps is far past what the eye can see at these durations.
pub fn cubic_bezier(x1: f32, y1: f32, x2: f32, y2: f32) -> impl Fn(f32) -> f32 {
    let cx = 3.0 * x1;
    let bx = 3.0 * (x2 - x1) - cx;
    let ax = 1.0 - cx - bx;
    let cy = 3.0 * y1;
    let by = 3.0 * (y2 - y1) - cy;
    let ay = 1.0 - cy - by;

    move |time: f32| {
        let x = time.clamp(0.0, 1.0);
        let sample_x = |t: f32| ((ax * t + bx) * t + cx) * t;
        let sample_dx = |t: f32| (3.0 * ax * t + 2.0 * bx) * t + cx;

        let mut t = x;
        for _ in 0..8 {
            let error = sample_x(t) - x;
            if error.abs() < 1e-5 {
                break;
            }
            let slope = sample_dx(t);
            if slope.abs() < 1e-6 {
                break;
            }
            t = (t - error / slope).clamp(0.0, 1.0);
        }
        ((ay * t + by) * t + cy) * t
    }
}

/// The approved curve, ready to use.
pub fn approved(t: f32) -> f32 {
    cubic_bezier(EASE_X1, EASE_Y1, EASE_X2, EASE_Y2)(t)
}

/// The delay before block `index` starts arriving: 20ms per place in the grid, so a row of four
/// lands as a wave and not as one flash.
pub fn stagger(index: usize) -> Duration {
    Duration::from_millis(STAGGER_MS * index as u64)
}

/// How far a block has travelled, 0 to 1, `elapsed` into a reveal that started `delay` late and
/// runs for `duration`. Before its delay it is at zero; after the end it is exactly one, so
/// nothing is ever left a pixel short of its resting place.
pub fn progress(elapsed: Duration, delay: Duration, duration: Duration) -> f32 {
    let start = delay.as_secs_f32();
    let now = elapsed.as_secs_f32();
    let length = duration.as_secs_f32().max(f32::EPSILON);
    if now <= start {
        return 0.0;
    }
    approved(((now - start) / length).clamp(0.0, 1.0))
}

/// A card's reveal: 200ms, offset by its place in the row.
pub fn card_progress(elapsed: Duration, index: usize) -> f32 {
    progress(
        elapsed,
        stagger(index),
        Duration::from_millis(REVEAL_MS),
    )
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_curve_starts_and_ends_where_it_must() {
        assert!((approved(0.0) - 0.0).abs() < 1e-4);
        assert!((approved(1.0) - 1.0).abs() < 1e-4);
    }

    #[test]
    fn the_curve_only_ever_goes_forward() {
        let mut last = -1.0;
        for step in 0..=100 {
            let value = approved(step as f32 / 100.0);
            assert!(value >= last - 1e-5, "the curve went backwards at {step}");
            assert!((-0.001..=1.001).contains(&value), "the curve left 0..1 at {step}: {value}");
            last = value;
        }
    }

    #[test]
    fn a_stagger_is_twenty_milliseconds() {
        assert_eq!(stagger(0), Duration::ZERO);
        assert_eq!(stagger(3), Duration::from_millis(60));
    }

    #[test]
    fn a_card_waits_for_its_turn_and_then_lands() {
        let one = Duration::from_millis(1);
        assert_eq!(card_progress(Duration::ZERO, 2), 0.0);
        assert_eq!(card_progress(one, 2), 0.0, "the third card has not started yet");
        let landed = card_progress(Duration::from_millis(REVEAL_MS + STAGGER_MS * 2), 2);
        assert!((landed - 1.0).abs() < 1e-4, "the third card is at rest when its turn is over");
        let mid = card_progress(Duration::from_millis(REVEAL_MS / 2), 0);
        assert!(mid > 0.0 && mid < 1.0);
    }
}
