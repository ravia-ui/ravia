//! Safe monochrome SVG path parser and `swash::zeno::Mask` rasterizer packing crisp vector
//! `<Icon>` sprites directly into [`crate::atlas::GlyphAtlas`]'s `R8Unorm` shelf atlas.

use std::collections::BTreeMap;
use std::f32::consts::TAU;

use etagere::size2;
use swash::zeno::{
    Cap, Command, Fill, Format, Join, Mask, Origin, Stroke, Style as ZenoStyle, Transform, Vector,
};

use crate::atlas::{fnv1a_64, GlyphAtlas, GlyphSprite, PendingGlyphUpload, GLYPH_PADDING_PX};
use crate::icon_paths::lookup_builtin_icon;

/// Maximum accepted UTF-8 byte length for a custom `<Icon Path="...">` string.
pub const MAX_SVG_PATH_BYTES: usize = 8192;

/// Maximum emitted `zeno::Command` count per icon path (guards against adversarial curves/arcs).
pub const MAX_SVG_COMMANDS: usize = 1024;

/// Maximum rasterized icon bitmap dimension in physical pixels (`1..=256`).
pub const MAX_ICON_RASTER_PX: u32 = 256;

const MAX_ICON_CACHE_ENTRIES: usize = 512;
const MAX_ICON_PATH_ARENA_BYTES: usize = 65_536;

/// Deterministic cache key for a rasterized monochrome `<Icon>` inside [`GlyphAtlas`].
#[derive(Copy, Clone, Debug, Eq, PartialEq, Ord, PartialOrd)]
pub(crate) struct IconAtlasKey {
    path_hash: u64,
    builtin_id: u16,
    phys_w: u16,
    phys_h: u16,
    viewbox_bits: u32,
    stroke_bits: u32,
}

#[derive(Copy, Clone, Debug)]
struct CachedIconEntry {
    path_start: u32,
    path_len: u32,
    sprite: GlyphSprite,
}

/// Bounded monochrome icon cache stored inside [`GlyphAtlas`] and cleared on `grow_or_reset()`.
pub(crate) struct IconAtlasCache {
    entries: BTreeMap<IconAtlasKey, CachedIconEntry>,
    path_arena: String,
    commands_scratch: Vec<Command>,
    mask_scratch: Vec<u8>,
}

impl IconAtlasCache {
    /// Creates an empty pre-allocated icon atlas cache.
    #[must_use]
    pub(crate) fn new() -> Self {
        Self {
            entries: BTreeMap::new(),
            path_arena: String::with_capacity(2048),
            commands_scratch: Vec::with_capacity(128),
            mask_scratch: Vec::with_capacity(64 * 64),
        }
    }

    /// Clears all cached icon sprites (called when [`GlyphAtlas::grow_or_reset`] invalidates the shelf).
    pub(crate) fn clear(&mut self) {
        self.entries.clear();
        self.path_arena.clear();
    }
}

impl GlyphAtlas {
    /// Rasterizes or fetches a cached monochrome `<Icon>` sprite from the shared `R8Unorm` shelf atlas.
    ///
    /// - Built-in icon: pass `builtin_id > 0` and `custom_path = ""`.
    /// - Custom SVG path: pass `builtin_id = 0` and non-empty `custom_path`.
    /// - `view_box <= 0.0` defaults to `24.0`.
    /// - `stroke_width <= 0.0` uses the built-in icon's canonical style (or `Fill::NonZero` for custom paths).
    pub fn get_or_rasterize_icon(
        &mut self,
        builtin_id: u32,
        custom_path: &str,
        phys_w: u32,
        phys_h: u32,
        view_box: f32,
        stroke_width: f32,
    ) -> Option<GlyphSprite> {
        let clamped_w = phys_w.clamp(1, MAX_ICON_RASTER_PX);
        let clamped_h = phys_h.clamp(1, MAX_ICON_RASTER_PX);
        let safe_viewbox = if view_box.is_finite() && view_box > 0.0 {
            view_box.clamp(1.0, 4096.0)
        } else {
            24.0
        };

        let (path_str, is_custom, effective_stroke) =
            resolve_icon_source(builtin_id, custom_path, safe_viewbox, stroke_width)?;

        let key = IconAtlasKey {
            path_hash: if is_custom {
                fnv1a_64(path_str.as_bytes())
            } else {
                0
            },
            builtin_id: if is_custom { 0 } else { builtin_id as u16 },
            phys_w: clamped_w as u16,
            phys_h: clamped_h as u16,
            viewbox_bits: safe_viewbox.to_bits(),
            stroke_bits: effective_stroke.to_bits(),
        };

        if let Some(cached) = self.icon_cache.entries.get(&key).copied() {
            let matches = !is_custom
                || self.icon_cache.path_arena.get(
                    (cached.path_start as usize)
                        ..(cached.path_start as usize + cached.path_len as usize),
                ) == Some(path_str);
            if matches {
                return Some(cached.sprite);
            }
        }

        self.icon_cache.commands_scratch.clear();
        if !parse_svg_path(path_str, &mut self.icon_cache.commands_scratch)
            || self.icon_cache.commands_scratch.is_empty()
        {
            return None;
        }

        let sprite =
            self.rasterize_icon_to_shelf(clamped_w, clamped_h, safe_viewbox, effective_stroke)?;

        if self.icon_cache.entries.len() >= MAX_ICON_CACHE_ENTRIES
            || (is_custom
                && self.icon_cache.path_arena.len() + path_str.len() > MAX_ICON_PATH_ARENA_BYTES)
        {
            self.icon_cache.entries.clear();
            self.icon_cache.path_arena.clear();
        }
        let (path_start, path_len) = if is_custom {
            let start = self.icon_cache.path_arena.len() as u32;
            self.icon_cache.path_arena.push_str(path_str);
            (start, path_str.len() as u32)
        } else {
            (0, 0)
        };
        self.icon_cache.entries.insert(
            key,
            CachedIconEntry {
                path_start,
                path_len,
                sprite,
            },
        );
        Some(sprite)
    }

    fn rasterize_icon_to_shelf(
        &mut self,
        clamped_w: u32,
        clamped_h: u32,
        safe_viewbox: f32,
        effective_stroke: f32,
    ) -> Option<GlyphSprite> {
        let transform = Transform::scale(
            (clamped_w as f32) / safe_viewbox,
            (clamped_h as f32) / safe_viewbox,
        );
        let zeno_style = if effective_stroke > 0.0 {
            let mut stroke = Stroke::new(effective_stroke);
            stroke.cap(Cap::Round).join(Join::Round);
            ZenoStyle::Stroke(stroke)
        } else {
            ZenoStyle::Fill(Fill::NonZero)
        };

        let total_px = (clamped_w as usize) * (clamped_h as usize);
        self.icon_cache.mask_scratch.clear();
        self.icon_cache.mask_scratch.resize(total_px, 0);

        let placement = Mask::new(&self.icon_cache.commands_scratch)
            .style(zeno_style)
            .transform(Some(transform))
            .origin(Origin::TopLeft)
            .format(Format::Alpha)
            .size(clamped_w, clamped_h)
            .render_into(&mut self.icon_cache.mask_scratch, None);

        if placement.width.min(clamped_w) == 0 || placement.height.min(clamped_h) == 0 {
            return None;
        }

        let alloc_w = clamped_w.cast_signed() + GLYPH_PADDING_PX * 2;
        let alloc_h = clamped_h.cast_signed() + GLYPH_PADDING_PX * 2;
        let allocation = if let Some(alloc) = self.allocator.allocate(size2(alloc_w, alloc_h)) {
            alloc
        } else {
            self.grow_or_reset();
            self.allocator.allocate(size2(alloc_w, alloc_h))?
        };

        let dst_x = (allocation.rectangle.min.x + GLYPH_PADDING_PX) as u32;
        let dst_y = (allocation.rectangle.min.y + GLYPH_PADDING_PX) as u32;
        self.uploads.push(PendingGlyphUpload {
            dst_x,
            dst_y,
            width: clamped_w,
            height: clamped_h,
            data: self.icon_cache.mask_scratch.clone(),
        });
        self.used_bytes = self.used_bytes.saturating_add(clamped_w * clamped_h);

        let inv_w = 1.0 / (self.width as f32);
        let inv_h = 1.0 / (self.height as f32);
        Some(GlyphSprite {
            uv: [
                (dst_x as f32) * inv_w,
                (dst_y as f32) * inv_h,
                ((dst_x + clamped_w) as f32) * inv_w,
                ((dst_y + clamped_h) as f32) * inv_h,
            ],
            placement_left: 0,
            placement_top: 0,
            width: clamped_w,
            height: clamped_h,
        })
    }
}

fn resolve_icon_source(
    builtin_id: u32,
    custom_path: &str,
    safe_viewbox: f32,
    stroke_width: f32,
) -> Option<(&str, bool, f32)> {
    if custom_path.is_empty() {
        let spec = lookup_builtin_icon(builtin_id)?;
        let stroke = if stroke_width.is_finite() && stroke_width > 0.0 {
            stroke_width.clamp(0.1, safe_viewbox)
        } else {
            spec.default_stroke
        };
        Some((spec.path, false, stroke))
    } else {
        if custom_path.len() > MAX_SVG_PATH_BYTES {
            return None;
        }
        let stroke = if stroke_width.is_finite() && stroke_width > 0.0 {
            stroke_width.clamp(0.1, safe_viewbox)
        } else {
            0.0
        };
        Some((custom_path, true, stroke))
    }
}

/// Panic-free SVG path tokenizer supporting `M/m`, `L/l`, `H/h`, `V/v`, `C/c`, `S/s`, `Q/q`,
/// `T/t`, `A/a`, and `Z/z` with strict command and finite-number caps.
pub fn parse_svg_path(input: &str, out: &mut Vec<Command>) -> bool {
    if input.len() > MAX_SVG_PATH_BYTES {
        return false;
    }
    let mut parser = SvgPathParser::new(input.as_bytes());
    let mut state = SvgPathState::default();
    let mut active_cmd: Option<u8> = None;

    while let Some(cmd) = parser.next_command(&mut active_cmd) {
        if out.len() >= MAX_SVG_COMMANDS {
            return false;
        }
        if !state.apply_command(cmd, &mut parser, &mut active_cmd, out) {
            return false;
        }
    }

    parser.is_eof()
}

#[derive(Default)]
struct SvgPathState {
    cur: Vector,
    subpath_start: Vector,
    last_cubic_ctrl: Option<Vector>,
    last_quad_ctrl: Option<Vector>,
}

impl SvgPathState {
    fn apply_command(
        &mut self,
        cmd: u8,
        parser: &mut SvgPathParser<'_>,
        active_cmd: &mut Option<u8>,
        out: &mut Vec<Command>,
    ) -> bool {
        match cmd {
            b'M' | b'm' | b'L' | b'l' | b'H' | b'h' | b'V' | b'v' | b'Z' | b'z' => {
                self.apply_linear(cmd, parser, active_cmd, out)
            }
            b'C' | b'c' | b'S' | b's' => self.apply_cubic(cmd, parser, out),
            b'Q' | b'q' | b'T' | b't' => self.apply_quad(cmd, parser, out),
            b'A' | b'a' => self.apply_arc(cmd, parser, out),
            _ => false,
        }
    }

    fn apply_linear(
        &mut self,
        cmd: u8,
        parser: &mut SvgPathParser<'_>,
        active_cmd: &mut Option<u8>,
        out: &mut Vec<Command>,
    ) -> bool {
        match cmd {
            b'M' | b'm' => {
                let (Some(x), Some(y)) = (parser.next_number(), parser.next_number()) else {
                    return false;
                };
                self.cur = if cmd == b'm' {
                    Vector::new(self.cur.x + x, self.cur.y + y)
                } else {
                    Vector::new(x, y)
                };
                if !is_finite_vec(self.cur) {
                    return false;
                }
                self.subpath_start = self.cur;
                out.push(Command::MoveTo(self.cur));
                *active_cmd = Some(if cmd == b'm' { b'l' } else { b'L' });
            }
            b'L' | b'l' => {
                let (Some(x), Some(y)) = (parser.next_number(), parser.next_number()) else {
                    return false;
                };
                self.cur = if cmd == b'l' {
                    Vector::new(self.cur.x + x, self.cur.y + y)
                } else {
                    Vector::new(x, y)
                };
                if !is_finite_vec(self.cur) {
                    return false;
                }
                out.push(Command::LineTo(self.cur));
            }
            b'H' | b'h' => {
                let Some(x) = parser.next_number() else {
                    return false;
                };
                self.cur = Vector::new(if cmd == b'h' { self.cur.x + x } else { x }, self.cur.y);
                if !is_finite_vec(self.cur) {
                    return false;
                }
                out.push(Command::LineTo(self.cur));
            }
            b'V' | b'v' => {
                let Some(y) = parser.next_number() else {
                    return false;
                };
                self.cur = Vector::new(self.cur.x, if cmd == b'v' { self.cur.y + y } else { y });
                if !is_finite_vec(self.cur) {
                    return false;
                }
                out.push(Command::LineTo(self.cur));
            }
            b'Z' | b'z' => {
                out.push(Command::Close);
                self.cur = self.subpath_start;
                *active_cmd = None;
            }
            _ => return false,
        }
        self.last_cubic_ctrl = None;
        self.last_quad_ctrl = None;
        true
    }

    fn apply_cubic(
        &mut self,
        cmd: u8,
        parser: &mut SvgPathParser<'_>,
        out: &mut Vec<Command>,
    ) -> bool {
        match cmd {
            b'C' | b'c' => {
                let (Some(x1), Some(y1), Some(x2), Some(y2), Some(x), Some(y)) = (
                    parser.next_number(),
                    parser.next_number(),
                    parser.next_number(),
                    parser.next_number(),
                    parser.next_number(),
                    parser.next_number(),
                ) else {
                    return false;
                };
                let (p1, p2, p3) = if cmd == b'c' {
                    (
                        Vector::new(self.cur.x + x1, self.cur.y + y1),
                        Vector::new(self.cur.x + x2, self.cur.y + y2),
                        Vector::new(self.cur.x + x, self.cur.y + y),
                    )
                } else {
                    (Vector::new(x1, y1), Vector::new(x2, y2), Vector::new(x, y))
                };
                if !is_finite_vec(p1) || !is_finite_vec(p2) || !is_finite_vec(p3) {
                    return false;
                }
                out.push(Command::CurveTo(p1, p2, p3));
                self.last_cubic_ctrl = Some(p2);
                self.last_quad_ctrl = None;
                self.cur = p3;
            }
            b'S' | b's' => {
                let (Some(x2), Some(y2), Some(x), Some(y)) = (
                    parser.next_number(),
                    parser.next_number(),
                    parser.next_number(),
                    parser.next_number(),
                ) else {
                    return false;
                };
                let p1 = reflect_point(self.cur, self.last_cubic_ctrl);
                let (p2, p3) = if cmd == b's' {
                    (
                        Vector::new(self.cur.x + x2, self.cur.y + y2),
                        Vector::new(self.cur.x + x, self.cur.y + y),
                    )
                } else {
                    (Vector::new(x2, y2), Vector::new(x, y))
                };
                if !is_finite_vec(p1) || !is_finite_vec(p2) || !is_finite_vec(p3) {
                    return false;
                }
                out.push(Command::CurveTo(p1, p2, p3));
                self.last_cubic_ctrl = Some(p2);
                self.last_quad_ctrl = None;
                self.cur = p3;
            }
            _ => return false,
        }
        true
    }

    fn apply_quad(
        &mut self,
        cmd: u8,
        parser: &mut SvgPathParser<'_>,
        out: &mut Vec<Command>,
    ) -> bool {
        match cmd {
            b'Q' | b'q' => {
                let (Some(x1), Some(y1), Some(x), Some(y)) = (
                    parser.next_number(),
                    parser.next_number(),
                    parser.next_number(),
                    parser.next_number(),
                ) else {
                    return false;
                };
                let (p1, p2) = if cmd == b'q' {
                    (
                        Vector::new(self.cur.x + x1, self.cur.y + y1),
                        Vector::new(self.cur.x + x, self.cur.y + y),
                    )
                } else {
                    (Vector::new(x1, y1), Vector::new(x, y))
                };
                if !is_finite_vec(p1) || !is_finite_vec(p2) {
                    return false;
                }
                out.push(Command::QuadTo(p1, p2));
                self.last_quad_ctrl = Some(p1);
                self.last_cubic_ctrl = None;
                self.cur = p2;
            }
            b'T' | b't' => {
                let (Some(x), Some(y)) = (parser.next_number(), parser.next_number()) else {
                    return false;
                };
                let p1 = reflect_point(self.cur, self.last_quad_ctrl);
                let p2 = if cmd == b't' {
                    Vector::new(self.cur.x + x, self.cur.y + y)
                } else {
                    Vector::new(x, y)
                };
                if !is_finite_vec(p1) || !is_finite_vec(p2) {
                    return false;
                }
                out.push(Command::QuadTo(p1, p2));
                self.last_quad_ctrl = Some(p1);
                self.last_cubic_ctrl = None;
                self.cur = p2;
            }
            _ => return false,
        }
        true
    }

    fn apply_arc(
        &mut self,
        cmd: u8,
        parser: &mut SvgPathParser<'_>,
        out: &mut Vec<Command>,
    ) -> bool {
        let (
            Some(rad_x),
            Some(rad_y),
            Some(rot_deg),
            Some(large_arc),
            Some(sweep),
            Some(x),
            Some(y),
        ) = (
            parser.next_number(),
            parser.next_number(),
            parser.next_number(),
            parser.next_flag(),
            parser.next_flag(),
            parser.next_number(),
            parser.next_number(),
        )
        else {
            return false;
        };
        let end = if cmd == b'a' {
            Vector::new(self.cur.x + x, self.cur.y + y)
        } else {
            Vector::new(x, y)
        };
        if !is_finite_vec(end)
            || !arc_to_cubics(self.cur, rad_x, rad_y, rot_deg, large_arc, sweep, end, out)
        {
            return false;
        }
        self.cur = end;
        self.last_cubic_ctrl = None;
        self.last_quad_ctrl = None;
        true
    }
}

#[inline]
const fn is_finite_vec(v: Vector) -> bool {
    v.x.is_finite() && v.y.is_finite()
}

#[inline]
fn reflect_point(cur: Vector, prev_ctrl: Option<Vector>) -> Vector {
    prev_ctrl.map_or(cur, |c| {
        Vector::new(2.0_f32.mul_add(cur.x, -c.x), 2.0_f32.mul_add(cur.y, -c.y))
    })
}

struct SvgPathParser<'a> {
    bytes: &'a [u8],
    pos: usize,
}

impl<'a> SvgPathParser<'a> {
    const fn new(bytes: &'a [u8]) -> Self {
        Self { bytes, pos: 0 }
    }

    fn skip_separators(&mut self) {
        while self.pos < self.bytes.len() {
            match self.bytes[self.pos] {
                b' ' | b'\t' | b'\n' | b'\r' | b',' => self.pos += 1,
                _ => break,
            }
        }
    }

    fn is_eof(&mut self) -> bool {
        self.skip_separators();
        self.pos >= self.bytes.len()
    }

    fn next_command(&mut self, active: &mut Option<u8>) -> Option<u8> {
        self.skip_separators();
        if self.pos >= self.bytes.len() {
            return None;
        }
        let b = self.bytes[self.pos];
        if b.is_ascii_alphabetic() {
            self.pos += 1;
            *active = Some(b);
            return Some(b);
        }
        *active
    }

    fn next_flag(&mut self) -> Option<bool> {
        self.skip_separators();
        if self.pos >= self.bytes.len() {
            return None;
        }
        match self.bytes[self.pos] {
            b'0' => {
                self.pos += 1;
                Some(false)
            }
            b'1' => {
                self.pos += 1;
                Some(true)
            }
            _ => None,
        }
    }

    fn next_number(&mut self) -> Option<f32> {
        self.skip_separators();
        if self.pos >= self.bytes.len() {
            return None;
        }
        let start = self.pos;
        if matches!(self.bytes[self.pos], b'+' | b'-') {
            self.pos += 1;
        }
        let mut has_digits = false;
        while self.pos < self.bytes.len() && self.bytes[self.pos].is_ascii_digit() {
            self.pos += 1;
            has_digits = true;
        }
        if self.pos < self.bytes.len() && self.bytes[self.pos] == b'.' {
            self.pos += 1;
            while self.pos < self.bytes.len() && self.bytes[self.pos].is_ascii_digit() {
                self.pos += 1;
                has_digits = true;
            }
        }
        if !has_digits {
            return None;
        }
        if self.pos < self.bytes.len() && matches!(self.bytes[self.pos], b'e' | b'E') {
            let exp_start = self.pos;
            self.pos += 1;
            if self.pos < self.bytes.len() && matches!(self.bytes[self.pos], b'+' | b'-') {
                self.pos += 1;
            }
            let mut has_exp_digits = false;
            while self.pos < self.bytes.len() && self.bytes[self.pos].is_ascii_digit() {
                self.pos += 1;
                has_exp_digits = true;
            }
            if !has_exp_digits {
                self.pos = exp_start;
            }
        }
        let slice = std::str::from_utf8(&self.bytes[start..self.pos]).ok()?;
        let val: f32 = slice.parse().ok()?;
        val.is_finite().then_some(val)
    }
}

/// Converts an SVG elliptical arc (W3C F.6.5 / F.6.6 parameterization) into `1..=4` cubic Bézier
/// segments.
#[allow(clippy::too_many_arguments, clippy::similar_names)]
fn arc_to_cubics(
    start: Vector,
    rad_x: f32,
    rad_y: f32,
    rot_deg: f32,
    large_arc: bool,
    sweep: bool,
    end: Vector,
    out: &mut Vec<Command>,
) -> bool {
    if (start.x - end.x).abs() < 1e-6 && (start.y - end.y).abs() < 1e-6 {
        return true;
    }
    let mut rx = rad_x.abs();
    let mut ry = rad_y.abs();
    if rx < 1e-5 || ry < 1e-5 {
        out.push(Command::LineTo(end));
        return true;
    }
    if rx > 1e6 || ry > 1e6 {
        return false;
    }

    let phi = rot_deg.to_radians();
    let (sin_phi, cos_phi) = phi.sin_cos();
    let dx2 = (start.x - end.x) * 0.5;
    let dy2 = (start.y - end.y) * 0.5;
    let x1p = cos_phi.mul_add(dx2, sin_phi * dy2);
    let y1p = (-sin_phi).mul_add(dx2, cos_phi * dy2);

    let mut sq_x = rx * rx;
    let mut sq_y = ry * ry;
    let x1p_sq = x1p * x1p;
    let y1p_sq = y1p * y1p;
    if !sq_x.is_finite() || !sq_y.is_finite() || !x1p_sq.is_finite() || !y1p_sq.is_finite() {
        return false;
    }
    let lambda = x1p_sq / sq_x + y1p_sq / sq_y;
    if !lambda.is_finite() {
        return false;
    }
    if lambda > 1.0 {
        let s = lambda.sqrt();
        rx *= s;
        ry *= s;
        sq_x = rx * rx;
        sq_y = ry * ry;
        if !sq_x.is_finite() || !sq_y.is_finite() {
            return false;
        }
    }

    let num = sq_y
        .mul_add(-x1p_sq, sq_x.mul_add(sq_y, -(sq_x * y1p_sq)))
        .max(0.0);
    let den = sq_x.mul_add(y1p_sq, sq_y * x1p_sq).max(1e-12);
    let sign = if large_arc == sweep { -1.0 } else { 1.0 };
    let coef = sign * (num / den).sqrt();
    let cxp = coef * ((rx * y1p) / ry);
    let cyp = coef * (-(ry * x1p) / rx);

    let cx = (start.x + end.x).mul_add(0.5, cos_phi.mul_add(cxp, -(sin_phi * cyp)));
    let cy = (start.y + end.y).mul_add(0.5, sin_phi.mul_add(cxp, cos_phi * cyp));

    let ux = (x1p - cxp) / rx;
    let uy = (y1p - cyp) / ry;
    let vx = (-x1p - cxp) / rx;
    let vy = (-y1p - cyp) / ry;

    let theta1 = vec_angle(1.0, 0.0, ux, uy);
    let mut dtheta = vec_angle(ux, uy, vx, vy);
    if !sweep && dtheta > 0.0 {
        dtheta -= TAU;
    } else if sweep && dtheta < 0.0 {
        dtheta += TAU;
    }

    let segments = ((dtheta.abs() / std::f32::consts::FRAC_PI_2).ceil() as usize).clamp(1, 4);
    if out.len() + segments > MAX_SVG_COMMANDS {
        return false;
    }
    let delta = dtheta / (segments as f32);
    let t = (4.0 / 3.0) * (delta * 0.25).tan();

    let mut angle = theta1;
    for _ in 0..segments {
        let next_angle = angle + delta;
        let (sin1, cos1) = angle.sin_cos();
        let (sin2, cos2) = next_angle.sin_cos();
        let p1 = map_ellipse(
            cx,
            cy,
            rx,
            ry,
            cos_phi,
            sin_phi,
            (-t).mul_add(sin1, cos1),
            t.mul_add(cos1, sin1),
        );
        let p2 = map_ellipse(
            cx,
            cy,
            rx,
            ry,
            cos_phi,
            sin_phi,
            t.mul_add(sin2, cos2),
            (-t).mul_add(cos2, sin2),
        );
        let p3 = map_ellipse(cx, cy, rx, ry, cos_phi, sin_phi, cos2, sin2);
        if !is_finite_vec(p1) || !is_finite_vec(p2) || !is_finite_vec(p3) {
            return false;
        }
        out.push(Command::CurveTo(p1, p2, p3));
        angle = next_angle;
    }
    true
}

#[inline]
fn vec_angle(ux: f32, uy: f32, vx: f32, vy: f32) -> f32 {
    let dot = ux.mul_add(vx, uy * vy);
    let len = (ux.mul_add(ux, uy * uy) * vx.mul_add(vx, vy * vy))
        .sqrt()
        .max(1e-12);
    let cos_v = (dot / len).clamp(-1.0, 1.0);
    let sign = if ux.mul_add(vy, -(uy * vx)) < 0.0 {
        -1.0
    } else {
        1.0
    };
    sign * cos_v.acos()
}

#[inline]
#[allow(clippy::too_many_arguments)]
fn map_ellipse(
    cx: f32,
    cy: f32,
    rx: f32,
    ry: f32,
    cos_phi: f32,
    sin_phi: f32,
    x: f32,
    y: f32,
) -> Vector {
    Vector::new(
        (sin_phi * ry).mul_add(-y, (cos_phi * rx).mul_add(x, cx)),
        (cos_phi * ry).mul_add(y, (sin_phi * rx).mul_add(x, cy)),
    )
}
