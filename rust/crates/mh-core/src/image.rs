//! Turning the Hub's own artwork into the one shape a tray icon has to be.
//!
//! The systems want straight (unpremultiplied) RGBA at a fixed size, and the artwork in the repo is
//! a 256-pixel PNG. Nothing here draws anything: it reads the file the Hub already carries and
//! averages it down, so the icon beside the clock is the same picture the window shows.

/// Reads a PNG and averages it down to `side` by `side` straight RGBA.
///
/// Averaging rather than picking one pixel keeps the small icon from coming out speckled, and the
/// colour is weighted by opacity so a soft edge does not go dark.
pub fn shrink_to_rgba(png: &[u8], side: u32) -> Result<Vec<u8>, String> {
    let side = side.max(1);
    let decoder = png::Decoder::new(png);
    let mut reader = decoder.read_info().map_err(|error| error.to_string())?;
    let mut source = vec![0; reader.output_buffer_size()];
    let info = reader.next_frame(&mut source).map_err(|error| error.to_string())?;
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

    let mut out = Vec::with_capacity((side * side * 4) as usize);
    for ty in 0..side {
        for tx in 0..side {
            let x0 = tx * width / side;
            let x1 = (((tx + 1) * width + side - 1) / side).min(width).max(x0 + 1);
            let y0 = ty * height / side;
            let y1 = (((ty + 1) * height + side - 1) / side).min(height).max(y0 + 1);
            let (mut r, mut g, mut b, mut a, mut count) = (0u32, 0u32, 0u32, 0u32, 0u32);
            for y in y0..y1 {
                for x in x0..x1 {
                    let (pr, pg, pb, pa) = pixel(x, y);
                    r += pr * pa;
                    g += pg * pa;
                    b += pb * pa;
                    a += pa;
                    count += 1;
                }
            }
            // Four bytes per pixel, always: three colours and an opacity. A see-through pixel gets
            // the same four as any other, with nothing in the colours.
            if a > 0 {
                out.push((r / a) as u8);
                out.push((g / a) as u8);
                out.push((b / a) as u8);
            } else {
                out.extend_from_slice(&[0, 0, 0]);
            }
            out.push((a / count.max(1)) as u8);
        }
    }
    Ok(out)
}

#[cfg(test)]
mod tests {
    use super::*;

    /// A PNG made in the test, so the reading path is exercised without a file on disk.
    fn sample(side: u32, corner_clear: bool) -> Vec<u8> {
        let mut pixels = Vec::with_capacity((side * side * 4) as usize);
        for y in 0..side {
            for x in 0..side {
                let clear = corner_clear && x == 0 && y == 0;
                pixels.extend_from_slice(&[200, 40, 40, if clear { 0 } else { 255 }]);
            }
        }
        let mut out = Vec::new();
        {
            let mut encoder = png::Encoder::new(&mut out, side, side);
            encoder.set_color(png::ColorType::Rgba);
            encoder.set_depth(png::BitDepth::Eight);
            let mut writer = encoder.write_header().unwrap();
            writer.write_image_data(&pixels).unwrap();
        }
        out
    }

    #[test]
    fn a_shrunk_icon_is_exactly_four_bytes_a_pixel() {
        for clear in [false, true] {
            let rgba = shrink_to_rgba(&sample(8, clear), 4).unwrap();
            assert_eq!(rgba.len(), 4 * 4 * 4, "one see-through pixel must not add a byte");
            // Each small pixel averages the four source pixels under it, so a clear corner makes
            // its small pixel fainter rather than empty.
            if clear {
                assert!(rgba[3] < 255, "the clear corner did not survive the shrink");
            } else {
                assert_eq!(rgba[3], 255);
            }
        }
    }

    #[test]
    fn the_colour_survives_the_shrink() {
        let rgba = shrink_to_rgba(&sample(16, false), 4).unwrap();
        assert_eq!(&rgba[0..3], &[200, 40, 40]);
        assert_eq!(rgba[3], 255);
    }

    #[test]
    fn something_that_is_not_a_png_says_so() {
        assert!(shrink_to_rgba(b"not a png", 32).is_err());
    }
}
