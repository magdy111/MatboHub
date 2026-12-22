//! The icon beside the clock.
//!
//! The window framework has no tray at all, so this is the one place the Hub reaches for a
//! library instead of drawing something itself. `tray-icon` is small, MIT/Apache-2.0, and talks to
//! the two systems natively: `Shell_NotifyIcon` on Windows, `NSStatusItem` on the Mac.
//!
//! What it does today is what the tray was asked for first: it is there while the Hub runs, and
//! the line under the pointer says how many updates are waiting. A click and a right-click menu
//! need the framework's event loop to hand us the event, which is the next step; until then the
//! tray is a status light, not a menu.
//!
//! Creating it is allowed to fail. A machine with no tray, a locked-down session, a Mac that
//! refuses the status item: none of those are reasons for the Hub not to open.

use std::cell::RefCell;

use tray_icon::{Icon, TrayIcon, TrayIconBuilder};

// Both systems build the icon out of a pointer that only its own thread may touch, so it lives
// in the thread that made it rather than in a global. Everything here is called from the
// framework's main thread, which is the same thread the window runs on.
thread_local! {
    static TRAY: RefCell<Option<TrayIcon>> = const { RefCell::new(None) };
}

/// The size both systems show beside the clock. The Hub's own icon is 256 pixels, so it is
/// shrunk here rather than handed over at full size and left for the system to guess.
const SIDE: u32 = 32;

/// Puts the Hub's icon beside the clock. `png` is the same 256-pixel icon the window uses.
pub fn start(png: &[u8]) -> Result<(), String> {
    if TRAY.with(|slot| slot.borrow().is_some()) {
        return Ok(());
    }
    let icon = Icon::from_rgba(shrink(png)?, SIDE, SIDE).map_err(|error| error.to_string())?;
    let tray = TrayIconBuilder::new()
        .with_tooltip(mh_core::APP_NAME)
        .with_icon(icon)
        .build()
        .map_err(|error| error.to_string())?;

    TRAY.with(|slot| *slot.borrow_mut() = Some(tray));
    Ok(())
}

/// Says how many updates are waiting, in the line under the pointer.
pub fn set_updates(count: usize) {
    let text = match count {
        0 => mh_core::APP_NAME.to_string(),
        1 => format!("{} · one update ready", mh_core::APP_NAME),
        many => format!("{} · {many} updates ready", mh_core::APP_NAME),
    };
    TRAY.with(|slot| {
        if let Some(tray) = slot.borrow().as_ref() {
            let _ = tray.set_tooltip(Some(text));
        }
    });
}

/// True when this machine gave us a tray icon.
pub fn is_up() -> bool {
    TRAY.with(|slot| slot.borrow().is_some())
}

/// Reads a PNG and averages it down to 32 by 32 straight (unpremultiplied) RGBA, which is the
/// one shape both systems accept. Averaging rather than picking one pixel keeps the icon from
/// coming out speckled.
fn shrink(png: &[u8]) -> Result<Vec<u8>, String> {
    let decoder = png::Decoder::new(png);
    let mut reader = decoder.read_info().map_err(|error| error.to_string())?;
    let mut source = vec![0; reader.output_buffer_size()];
    let info = reader
        .next_frame(&mut source)
        .map_err(|error| error.to_string())?;
    let (width, height) = (info.width.max(1), info.height.max(1));
    let channels = match info.color_type {
        png::ColorType::Rgba => 4,
        png::ColorType::Rgb => 3,
        png::ColorType::GrayscaleAlpha => 2,
        _ => 1,
    };
    let pixel = |x: u32, y: u32| -> (u32, u32, u32, u32) {
        let at = ((y * width + x) as usize) * channels;
        let row = &source[at..at + channels];
        match channels {
            4 => (row[0] as u32, row[1] as u32, row[2] as u32, row[3] as u32),
            3 => (row[0] as u32, row[1] as u32, row[2] as u32, 255),
            2 => (row[0] as u32, row[0] as u32, row[0] as u32, row[1] as u32),
            _ => {
                let value = row[0] as u32;
                (value, value, value, 255)
            }
        }
    };

    let mut out = Vec::with_capacity((SIDE * SIDE * 4) as usize);
    for ty in 0..SIDE {
        for tx in 0..SIDE {
            let x0 = tx * width / SIDE;
            let x1 = (((tx + 1) * width + SIDE - 1) / SIDE).min(width).max(x0 + 1);
            let y0 = ty * height / SIDE;
            let y1 = (((ty + 1) * height + SIDE - 1) / SIDE)
                .min(height)
                .max(y0 + 1);
            let (mut r, mut g, mut b, mut a, mut n) = (0u32, 0u32, 0u32, 0u32, 0u32);
            for y in y0..y1 {
                for x in x0..x1 {
                    let (pr, pg, pb, pa) = pixel(x, y);
                    r += pr * pa;
                    g += pg * pa;
                    b += pb * pa;
                    a += pa;
                    n += 1;
                }
            }
            if a > 0 {
                out.push((r / a) as u8);
                out.push((g / a) as u8);
                out.push((b / a) as u8);
            } else {
                out.extend_from_slice(&[0, 0, 0, 0]);
            }
            out.push((a / n.max(1)) as u8);
        }
    }
    Ok(out)
}

#[cfg(test)]
mod tests {
    #[test]
    fn the_icon_comes_out_square_and_the_right_size() {
        let png = mh_ui::assets::icon("matbo-hub").expect("the Hub has an icon");
        let rgba = super::shrink(png).unwrap();
        assert_eq!(rgba.len(), (super::SIDE * super::SIDE * 4) as usize);
        // The Hub's icon is opaque artwork, so the middle pixel must have colour in it.
        let middle = ((super::SIDE / 2 * super::SIDE + super::SIDE / 2) * 4) as usize;
        assert!(rgba[middle + 3] > 0, "the middle of the icon is invisible");
    }
}
