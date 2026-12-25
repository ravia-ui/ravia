//! Glyph tiles for 3D text: a signed distance field of a coverage mask, or a padded colour image.
//!
//! Every pixel on the outline gets an edge point: the place inside it where a straight edge with the pixel's
//! coverage and gradient would run. One pass then finds the nearest outline pixel in each column, a second pass
//! takes the lower envelope along each row, and the edge points around that pixel give the distance.

#![allow(clippy::cast_possible_wrap)] // tile sides are at most 512

/// Distance in pixels between the edge (128) and both ends of the 8-bit range.
pub const SPREAD_PX: f32 = 8.0;
/// Empty border of a distance tile; wider than [`SPREAD_PX`], so filtering never reaches a neighbour.
pub const DISTANCE_GUTTER_PX: u32 = 10;
/// Empty border of a colour tile.
pub const COLOR_GUTTER_PX: u32 = 2;
/// Side of a distance page (1 byte per texel) and largest distance tile.
pub const DISTANCE_PAGE_PX: u32 = 512;
/// Side of a colour page (4 bytes per texel) and largest colour tile.
pub const COLOR_PAGE_PX: u32 = 256;
/// Bytes of one page of either kind, and the largest tile.
pub const PAGE_BYTES: usize = 512 * 512;

const NO_SEED: i8 = i8::MIN;
/// Outline pixels further away than this cannot change a value.
const REACH_PX: i32 = SPREAD_PX as i32 + 4;
/// Below this distance all edge points around the pixel are compared, not only those around the nearest pixel.
const EXACT_PX: f32 = 2.5;
/// Steps per pixel of a stored edge point.
const POINT_STEPS: f32 = 10.0;

/// Reusable buffers of [`distance_tile`]; at most 512 KiB plus one row.
#[derive(Default)]
pub struct Scratch {
    /// Signed row offset to the nearest outline pixel of the same column, or [`NO_SEED`].
    rows: Vec<i8>,
    /// Edge point of an outline pixel, 4 bits per axis from its centre; 0 for every other pixel.
    points: Vec<u8>,
    /// Lower envelope of one row: the outline column and the first column it wins.
    envelope: Vec<(i32, i32)>,
}

impl Scratch {
    /// Bytes currently held.
    #[must_use]
    pub const fn capacity_bytes(&self) -> usize {
        self.rows.capacity()
            + self.points.capacity()
            + self.envelope.capacity() * size_of::<(i32, i32)>()
    }
}

/// Side lengths of the tile for a `w` × `h` image, or `None` when it does not fit on a page.
#[must_use]
pub const fn tile_size(w: u32, h: u32, gutter: u32, page: u32) -> Option<(u32, u32)> {
    let largest = page.saturating_sub(2 * gutter);
    if w == 0 || h == 0 || w > largest || h > largest {
        return None;
    }
    Some((w + 2 * gutter, h + 2 * gutter))
}

/// Writes the distance field of the `w` × `h` coverage `mask` with a [`DISTANCE_GUTTER_PX`] border.
///
/// 128 is the edge, larger values are inside. Returns the tile size, or `None` (nothing written) when the
/// mask is empty, too large, or a buffer is too short.
pub fn distance_tile(
    mask: &[u8],
    w: u32,
    h: u32,
    scratch: &mut Scratch,
    out: &mut [u8],
) -> Option<(u32, u32)> {
    let (tw, th) = tile_size(w, h, DISTANCE_GUTTER_PX, DISTANCE_PAGE_PX)?;
    let texels = (tw * th) as usize;
    if mask.len() < (w * h) as usize || out.len() < texels {
        return None;
    }
    let source = Mask {
        coverage: mask,
        w,
        h,
    };
    let out = &mut out[..texels];
    let (tw, th) = (tw as i32, th as i32);
    find_outline(&source, tw, th, scratch);
    for y in 0..th {
        build_envelope(tw, y, scratch);
        let mut next = 0;
        for x in 0..tw {
            while next + 1 < scratch.envelope.len() && scratch.envelope[next + 1].1 <= x {
                next += 1;
            }
            let far = scratch.envelope.get(next).map_or(f32::MAX, |&(seed, _)| {
                let row = i32::from(scratch.rows[(y * tw + seed) as usize]);
                let far = nearest_point(&scratch.points, (tw, th), (x, y), (seed, y + row), 1);
                if far < EXACT_PX {
                    // Both sides of a thin stroke can be equally near by pixel, but not by edge point.
                    far.min(nearest_point(&scratch.points, (tw, th), (x, y), (x, y), 2))
                } else {
                    far
                }
            });
            let inside = source.at(x, y) >= 128;
            out[(y * tw + x) as usize] = encode(if inside { -far } else { far });
        }
    }
    Some((tw as u32, th as u32))
}

struct Mask<'a> {
    coverage: &'a [u8],
    w: u32,
    h: u32,
}

impl Mask<'_> {
    /// Coverage at a tile position; the border is empty.
    fn at(&self, x: i32, y: i32) -> u8 {
        let gutter = DISTANCE_GUTTER_PX as i32;
        let (x, y) = (x - gutter, y - gutter);
        if x < 0 || y < 0 || x >= self.w as i32 || y >= self.h as i32 {
            return 0;
        }
        self.coverage[y as usize * self.w as usize + x as usize]
    }

    /// The packed edge point of an outline pixel: partly covered, or full next to an empty pixel.
    fn edge_point(&self, x: i32, y: i32) -> u8 {
        let own = self.at(x, y);
        let touches_empty = || {
            [(1, 0), (-1, 0), (0, 1), (0, -1)]
                .into_iter()
                .any(|(dx, dy)| self.at(x + dx, y + dy) == 0)
        };
        if own == 0 || (own == 255 && !touches_empty()) {
            return 0;
        }
        let c = |dx: i32, dy: i32| f32::from(self.at(x + dx, y + dy));
        let diagonal = std::f32::consts::SQRT_2;
        let (rising, falling) = (c(1, 1) - c(-1, -1), c(1, -1) - c(-1, 1));
        let gx = diagonal.mul_add(c(1, 0) - c(-1, 0), rising + falling);
        let gy = diagonal.mul_add(c(0, 1) - c(0, -1), rising - falling);
        let length = gx.hypot(gy);
        if length < 1.0 {
            return pack(0.0, 0.0);
        }
        let (nx, ny) = (gx / length, gy / length);
        let offset = edge_offset(
            nx.abs().max(ny.abs()),
            nx.abs().min(ny.abs()),
            f32::from(own) / 255.0,
        );
        pack(nx * offset, ny * offset)
    }
}

/// Distance from a pixel centre to the straight edge that covers `coverage` of the unit square, along the unit
/// normal (`major` >= `minor` >= 0) that points to the covered side. Positive when the centre is uncovered.
fn edge_offset(major: f32, minor: f32, coverage: f32) -> f32 {
    // Area behind the edge when it passes the nearer of the two middle corners: a triangle; between them it
    // grows linearly.
    let corner = 0.5 * minor / major;
    let half_width = 0.5 * (major + minor);
    let area = coverage.min(1.0 - coverage);
    let offset = if area < corner {
        half_width - (2.0 * major * minor * area).sqrt()
    } else {
        (0.5 - area) * major
    };
    if coverage > 0.5 {
        -offset
    } else {
        offset
    }
}

/// Packs a position within ±0.7 px; never 0, which marks "not on the outline".
fn pack(x: f32, y: f32) -> u8 {
    let steps = |v: f32| (v * POINT_STEPS).round().clamp(-7.0, 7.0) as i8 + 8;
    (steps(x) as u8) << 4 | steps(y) as u8
}

fn unpack(point: u8) -> (f32, f32) {
    let position = |bits: u8| (f32::from(bits) - 8.0) / POINT_STEPS;
    (position(point >> 4), position(point & 15))
}

/// Fills the edge points, and for every texel the row offset to the nearest one in its column.
fn find_outline(source: &Mask<'_>, tw: i32, th: i32, scratch: &mut Scratch) {
    let texels = (tw * th) as usize;
    scratch.points.clear();
    scratch.points.resize(texels, 0);
    scratch.rows.clear();
    scratch.rows.resize(texels, NO_SEED);
    let at = |x: i32, y: i32| (y * tw + x) as usize;
    let gutter = DISTANCE_GUTTER_PX as i32;
    for y in gutter..th - gutter {
        for x in gutter..tw - gutter {
            scratch.points[at(x, y)] = source.edge_point(x, y);
        }
    }
    for x in 0..tw {
        let mut seed = None;
        for y in 0..th {
            if scratch.points[at(x, y)] != 0 {
                seed = Some(y);
            }
            if let Some(s) = seed.filter(|s| y - s <= REACH_PX) {
                scratch.rows[at(x, y)] = (s - y) as i8;
            }
        }
        seed = None;
        for y in (0..th).rev() {
            if scratch.points[at(x, y)] != 0 {
                seed = Some(y);
            }
            let row = &mut scratch.rows[at(x, y)];
            if let Some(s) = seed.filter(|s| s - y <= REACH_PX) {
                if *row == NO_SEED || s - y < -i32::from(*row) {
                    *row = (s - y) as i8;
                }
            }
        }
    }
}

fn build_envelope(tw: i32, y: i32, scratch: &mut Scratch) {
    let start_of_row = (y * tw) as usize;
    let rows = &scratch.rows[start_of_row..start_of_row + tw as usize];
    let squared = |x: i32, seed: i32| {
        let (dx, dy) = (x - seed, i32::from(rows[seed as usize]));
        dx * dx + dy * dy
    };
    scratch.envelope.clear();
    for seed in 0..tw {
        if rows[seed as usize] == NO_SEED {
            continue;
        }
        // Drop every earlier column that loses already where it would start to win.
        while let Some(&(last, start)) = scratch.envelope.last() {
            if squared(start, last) <= squared(start, seed) {
                break;
            }
            scratch.envelope.pop();
        }
        let start = scratch.envelope.last().map_or(0, |&(last, _)| {
            (squared(0, seed) - squared(0, last)).div_euclid(2 * (seed - last)) + 1
        });
        if start < tw {
            scratch.envelope.push((seed, start));
        }
    }
}

/// Distance from the centre of `from` to the closest edge point at most `reach` pixels around `middle`.
fn nearest_point(
    points: &[u8],
    (tw, th): (i32, i32),
    from: (i32, i32),
    middle: (i32, i32),
    reach: i32,
) -> f32 {
    let mut best = f32::MAX;
    for y in (middle.1 - reach).max(0)..=(middle.1 + reach).min(th - 1) {
        for x in (middle.0 - reach).max(0)..=(middle.0 + reach).min(tw - 1) {
            let point = points[(y * tw + x) as usize];
            if point != 0 {
                let (px, py) = unpack(point);
                let (dx, dy) = ((x - from.0) as f32 + px, (y - from.1) as f32 + py);
                best = best.min(dx.mul_add(dx, dy * dy));
            }
        }
    }
    best.sqrt()
}

/// Distance in pixels (negative inside) to 8 bits: 128 at the edge, 0 and 255 at [`SPREAD_PX`].
fn encode(distance: f32) -> u8 {
    distance
        .mul_add(-127.5 / SPREAD_PX, 128.0)
        .round()
        .clamp(0.0, 255.0) as u8
}

/// Writes an RGBA8 glyph with straight alpha and a [`COLOR_GUTTER_PX`] border.
///
/// Transparent pixels next to the image take the colour of a neighbour, so that filtering does not
/// darken the rim. Returns the tile size, or `None` (nothing written) on an empty, too large or short buffer.
pub fn color_tile(
    rgba: &[u8],
    w: u32,
    h: u32,
    premultiplied: bool,
    out: &mut [u8],
) -> Option<(u32, u32)> {
    let (tw, th) = tile_size(w, h, COLOR_GUTTER_PX, COLOR_PAGE_PX)?;
    let bytes = (tw * th * 4) as usize;
    if rgba.len() < (w * h * 4) as usize || out.len() < bytes {
        return None;
    }
    let out = &mut out[..bytes];
    out.fill(0);
    let (width, stride) = (w as usize * 4, tw as usize * 4);
    for (y, row) in rgba.chunks_exact(width).take(h as usize).enumerate() {
        let start = (y + COLOR_GUTTER_PX as usize) * stride + COLOR_GUTTER_PX as usize * 4;
        let target = &mut out[start..start + width];
        target.copy_from_slice(row);
        if premultiplied {
            for texel in target.chunks_exact_mut(4) {
                let alpha = u32::from(texel[3]);
                for channel in &mut texel[..3] {
                    let scaled = u32::from(*channel) * 255 + alpha / 2;
                    *channel = scaled.checked_div(alpha).unwrap_or(0).min(255) as u8;
                }
            }
        }
    }
    // An alpha this low (under 1 %) counts as transparent: its colour is rounding noise, and the rings below are
    // marked with the same values.
    for texel in out.chunks_exact_mut(4) {
        if texel[3] <= COLOR_GUTTER_PX as u8 {
            texel.fill(0);
        }
    }
    for ring in 0..COLOR_GUTTER_PX as u8 {
        bleed(out, tw as i32, th as i32, ring);
    }
    // The rings were marked in the alpha of transparent texels.
    for texel in out.chunks_exact_mut(4) {
        if texel[3] <= COLOR_GUTTER_PX as u8 {
            texel[3] = 0;
        }
    }
    Some((tw, th))
}

/// Gives every untouched texel the colour of a neighbour that is opaque or filled by an earlier ring.
fn bleed(out: &mut [u8], tw: i32, th: i32, ring: u8) {
    let at = |x: i32, y: i32| ((y * tw + x) * 4) as usize;
    let filled = |alpha: u8| alpha > COLOR_GUTTER_PX as u8 || (alpha > 0 && alpha <= ring);
    for y in 0..th {
        for x in 0..tw {
            if out[at(x, y) + 3] != 0 {
                continue;
            }
            let neighbour = [
                (1, 0),
                (-1, 0),
                (0, 1),
                (0, -1),
                (1, 1),
                (-1, 1),
                (1, -1),
                (-1, -1),
            ]
            .into_iter()
            .map(|(dx, dy)| (x + dx, y + dy))
            .find(|&(nx, ny)| {
                nx >= 0 && ny >= 0 && nx < tw && ny < th && filled(out[at(nx, ny) + 3])
            });
            if let Some((nx, ny)) = neighbour {
                let from = at(nx, ny);
                out.copy_within(from..from + 3, at(x, y));
                out[at(x, y) + 3] = ring + 1;
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const G: i32 = DISTANCE_GUTTER_PX as i32;

    fn field(mask: &[u8], w: u32, h: u32) -> (Vec<u8>, i32, i32) {
        let mut out = vec![7; PAGE_BYTES];
        let (tw, th) = distance_tile(mask, w, h, &mut Scratch::default(), &mut out).unwrap();
        (out, tw as i32, th as i32)
    }

    /// Coverage of a disc, 16 × 16 samples per pixel.
    fn disc(size: u32, radius: f32) -> Vec<u8> {
        let centre = size as f32 / 2.0;
        let mut mask = Vec::new();
        for y in 0..size {
            for x in 0..size {
                let inside = (0..256)
                    .filter(|i| {
                        let sx = x as f32 + ((i % 16) as f32 + 0.5) / 16.0 - centre;
                        let sy = y as f32 + ((i / 16) as f32 + 0.5) / 16.0 - centre;
                        sx.hypot(sy) <= radius
                    })
                    .count();
                mask.push((inside * 255 / 256) as u8);
            }
        }
        mask
    }

    #[test]
    fn disc_matches_the_true_distance() {
        let (out, tw, th) = field(&disc(48, 20.3), 48, 48);
        for y in 0..th {
            for x in 0..tw {
                let px = (x - G) as f32 + 0.5 - 24.0;
                let py = (y - G) as f32 + 0.5 - 24.0;
                let want = i32::from(encode(px.hypot(py) - 20.3));
                let got = i32::from(out[(y * tw + x) as usize]);
                // 4 levels are a quarter of a pixel.
                assert!((want - got).abs() <= 4, "{x},{y}: {got} instead of {want}");
            }
        }
    }

    #[test]
    fn irregular_hard_pixels_match_brute_force() {
        let (w, h) = (23_i32, 17_i32);
        let mask: Vec<u8> = (0..w * h)
            .map(|i| if (i * i + 3 * i) % 11 < 3 { 255 } else { 0 })
            .collect();
        let (out, tw, th) = field(&mask, w as u32, h as u32);
        let source = Mask {
            coverage: &mask,
            w: w as u32,
            h: h as u32,
        };
        let edges: Vec<(f32, f32)> = (0..tw * th)
            .map(|i| (i % tw, i / tw))
            .filter(|&(x, y)| source.edge_point(x, y) != 0)
            .map(|(x, y)| {
                let (px, py) = unpack(source.edge_point(x, y));
                (x as f32 + px, y as f32 + py)
            })
            .collect();
        for y in 0..th {
            for x in 0..tw {
                let far = edges
                    .iter()
                    .map(|&(ex, ey)| (ex - x as f32).hypot(ey - y as f32))
                    .fold(f32::MAX, f32::min);
                let want = encode(if source.at(x, y) == 255 { -far } else { far });
                let got = out[(y * tw + x) as usize];
                // Exact near an edge. Further away only the pixels around the nearest outline pixel are searched,
                // which can miss the closest edge point of such noise by less than a pixel.
                let limit = if far < 1.5 { 2 } else { 16 };
                assert!(
                    got.abs_diff(want) <= limit,
                    "{x},{y}: {got} instead of {want}"
                );
            }
        }
    }

    #[test]
    fn edge_offset_inverts_the_covered_area() {
        for degrees in 0..=45 {
            let (minor, major) = (degrees as f32).to_radians().sin_cos();
            for step in 1..20 {
                let coverage = step as f32 / 20.0;
                let offset = edge_offset(major, minor, coverage);
                let covered = (0..10_000)
                    .filter(|i| {
                        let x = ((i % 100) as f32 + 0.5) / 100.0 - 0.5;
                        let y = ((i / 100) as f32 + 0.5) / 100.0 - 0.5;
                        x.mul_add(major, y * minor) >= offset
                    })
                    .count();
                assert!(
                    (covered as f32 / 10_000.0 - coverage).abs() < 0.012,
                    "{degrees}° {coverage}"
                );
            }
        }
    }

    #[test]
    fn half_covered_edge_sits_in_the_pixel_centre() {
        let mask = [255, 255, 128, 0, 0].repeat(9);
        let (out, tw, _) = field(&mask, 5, 9);
        let row = ((G + 4) * tw + G) as usize;
        for (x, want) in [(2, 0.0), (3, 1.0), (4, 2.0), (1, -1.0)] {
            assert!(out[row + x].abs_diff(encode(want)) <= 1, "{x}");
        }
    }

    #[test]
    fn blank_full_and_single_pixel_masks() {
        let (blank, tw, th) = field(&[0; 12], 4, 3);
        assert!(blank[..(tw * th) as usize].iter().all(|&v| v == 0));
        let (full, tw, _) = field(&[255; 900], 30, 30);
        assert_eq!(full[((G + 15) * tw + G + 15) as usize], 255);
        assert_eq!(full[0], 0);
        let (one, tw, _) = field(&[255], 1, 1);
        assert!(one[(G * tw + G) as usize] >= 128);
        assert!(one[(G * tw + G + 3) as usize] < 128);
    }

    #[test]
    fn border_is_far_outside() {
        let (out, tw, th) = field(&[255; 64], 8, 8);
        for i in 0..tw {
            assert_eq!(out[i as usize], 0);
            assert_eq!(out[((th - 1) * tw + i) as usize], 0);
        }
    }

    #[test]
    fn sizes_and_short_buffers_are_refused() {
        let mut scratch = Scratch::default();
        let mut out = vec![7; PAGE_BYTES];
        assert_eq!(distance_tile(&[], 0, 5, &mut scratch, &mut out), None);
        assert_eq!(distance_tile(&[255; 3], 2, 2, &mut scratch, &mut out), None);
        assert_eq!(
            distance_tile(&[255; 4], 2, 2, &mut scratch, &mut out[..99]),
            None
        );
        assert_eq!(
            distance_tile(&[255; 493], 493, 1, &mut scratch, &mut out),
            None
        );
        assert_eq!(color_tile(&[0; 4], u32::MAX, 1, true, &mut out), None);
        assert_eq!(tile_size(1, 1, 10, 8), None);
        assert_eq!(color_tile(&[0; 3], 1, 1, true, &mut out), None);
        assert!(out.iter().all(|&v| v == 7));
        let largest = vec![255; 492 * 492];
        assert_eq!(
            distance_tile(&largest, 492, 492, &mut scratch, &mut out),
            Some((512, 512))
        );
        assert!(scratch.capacity_bytes() <= 512 * 1024 + 8 * 1024);
    }

    #[test]
    fn colour_is_straight_and_bleeds_into_the_border() {
        // Half-transparent premultiplied red next to a transparent texel.
        let rgba = [100, 0, 0, 128, 0, 0, 0, 0];
        let mut out = vec![9; PAGE_BYTES];
        assert_eq!(color_tile(&rgba, 2, 1, true, &mut out), Some((6, 5)));
        let texel = |x: usize, y: usize| <[u8; 4]>::try_from(&out[(y * 6 + x) * 4..][..4]).unwrap();
        assert_eq!(texel(2, 2), [199, 0, 0, 128]);
        assert_eq!(texel(3, 2), [199, 0, 0, 0]);
        assert_eq!(texel(0, 0), [199, 0, 0, 0]);
        assert_eq!(texel(5, 2), [0; 4]);
        assert_eq!(color_tile(&rgba, 2, 1, false, &mut out), Some((6, 5)));
        assert_eq!(out[(2 * 6 + 2) * 4], 100);
    }

    #[test]
    fn nearly_transparent_pixels_take_the_colour_of_a_neighbour() {
        for alpha in 1..=COLOR_GUTTER_PX as u8 {
            // Blue next to a pixel whose own colour is only rounding noise.
            let rgba = [0, 0, 255, 255, 1, 0, 0, alpha];
            let mut out = vec![9; PAGE_BYTES];
            assert_eq!(color_tile(&rgba, 2, 1, true, &mut out), Some((6, 5)));
            for x in 0..5 {
                let texel = &out[(2 * 6 + x) * 4..][..4];
                assert_eq!(texel[..3], [0, 0, 255], "alpha {alpha}, x {x}");
            }
        }
    }
}
