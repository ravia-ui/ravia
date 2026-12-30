//! Tier 1 `SW3` panic-free, bit-exact CPU pixel blitters, glyph compositors, and format
//! converters for [`super::RaviaSoftware`].
//!
//! All inner loops avoid integer division (`div255_u16`, `UNPREMUL_RECIP`), hoist mask/fade/blend
//! checks out of hot loops, and use safe `bytemuck::try_cast_slice*` with `chunks_exact*`
//! fallbacks (zero `unsafe`, zero panics across FFI).

use ravia_frame::abi_m5b1::{
    CANVAS_BLEND_MULTIPLY, CANVAS_BLEND_PLUS, CANVAS_BLEND_SCREEN, CANVAS_BLEND_SRC_OVER,
};
use ravia_paint::transform::Transform2D;

use super::raster::{clamp_clip_bounds, transformed_rect_aabb};
use super::text::CpuGlyphAtlasSlot;

/// Bit-exact division by `255` with round-to-nearest for all `u8 × u8` products (`0..=65025`),
/// widened to `u32` so no `u16` input (`0..=65535`) can ever overflow in debug or release builds.
#[inline]
#[must_use]
pub const fn div255_u16(x: u16) -> u8 {
    let v = (x as u32) + 128;
    let r = (v + (v >> 8)) >> 8;
    if r > 255 {
        255
    } else {
        r as u8
    }
}

/// 16-bit fixed-point reciprocal table `ceil((255 << 16) / a)` for `a in 1..=255`.
///
/// For every `a in 1..=255` and `c in 0..=a`, `((u32::from(c) * UNPREMUL_RECIP[a] + 32768) >> 16)`
/// is bit-identical to `((u32::from(c) * 255 + (a / 2)) / a)` with zero divisions and zero overflow.
const UNPREMUL_RECIP: [u32; 256] = {
    let mut table = [0_u32; 256];
    let mut a = 1_u32;
    while a < 256 {
        table[a as usize] = (255_u32 << 16).div_ceil(a);
        a += 1;
    }
    table
};

/// Fast axis-aligned solid rectangle fill directly into `pixmap` (`0` path tessellation, zero
/// `unsafe`, panic-free `u32` word fill for opaque rows).
pub fn fill_solid_rect_fast(
    pixmap: &mut tiny_skia::Pixmap,
    rect: [f32; 4],
    clip_rect_px: [f32; 4],
    premul: [u8; 4],
) -> bool {
    if premul[3] == 0 {
        return false;
    }
    let w = pixmap.width();
    let h = pixmap.height();
    let x0 = (rect[0].max(clip_rect_px[0]).round().max(0.0) as u32).min(w);
    let y0 = (rect[1].max(clip_rect_px[1]).round().max(0.0) as u32).min(h);
    let x1 = ((rect[0] + rect[2]).min(clip_rect_px[2]).round().max(0.0) as u32).min(w);
    let y1 = ((rect[1] + rect[3]).min(clip_rect_px[3]).round().max(0.0) as u32).min(h);
    if x1 <= x0 || y1 <= y0 {
        return false;
    }
    let stride_bytes = (w as usize) * 4;
    let start_byte = (x0 as usize) * 4;
    let end_byte = (x1 as usize) * 4;
    let dst = pixmap.data_mut();

    if premul[3] == 255 {
        let packed = u32::from_ne_bytes(premul);
        for y in (y0 as usize)..(y1 as usize) {
            let row_off = y * stride_bytes;
            let row_bytes = &mut dst[row_off + start_byte..row_off + end_byte];
            if let Ok(u32_row) = bytemuck::try_cast_slice_mut::<u8, u32>(row_bytes) {
                u32_row.fill(packed);
            } else {
                for px in row_bytes.chunks_exact_mut(4) {
                    px.copy_from_slice(&premul);
                }
            }
        }
    } else {
        let inv_a = 255_u16 - u16::from(premul[3]);
        for y in (y0 as usize)..(y1 as usize) {
            let row_off = y * stride_bytes;
            let row_bytes = &mut dst[row_off + start_byte..row_off + end_byte];
            for px in row_bytes.chunks_exact_mut(4) {
                px[0] = premul[0].saturating_add(div255_u16(u16::from(px[0]) * inv_a));
                px[1] = premul[1].saturating_add(div255_u16(u16::from(px[1]) * inv_a));
                px[2] = premul[2].saturating_add(div255_u16(u16::from(px[2]) * inv_a));
                px[3] = premul[3].saturating_add(div255_u16(u16::from(px[3]) * inv_a));
            }
        }
    }
    true
}

/// Swaps premultiplied `RGBA8` bytes into premultiplied `BGRA8` bytes using word swizzling when
/// 4-byte aligned, with a safe `chunks_exact(4)` fallback.
pub fn convert_premul_rgba_to_bgra(src: &[u8], dst: &mut [u8]) {
    let len = src.len().min(dst.len()) & !3;
    let src_s = &src[..len];
    let dst_s = &mut dst[..len];
    if let (Ok(su), Ok(du)) = (
        bytemuck::try_cast_slice::<u8, u32>(src_s),
        bytemuck::try_cast_slice_mut::<u8, u32>(dst_s),
    ) {
        if cfg!(target_endian = "little") {
            for (&s, d) in su.iter().zip(du.iter_mut()) {
                *d = (s & 0xFF00_FF00) | ((s & 0x00FF_0000) >> 16) | ((s & 0x0000_00FF) << 16);
            }
        } else {
            for (&s, d) in su.iter().zip(du.iter_mut()) {
                let b = s.to_ne_bytes();
                *d = u32::from_ne_bytes([b[2], b[1], b[0], b[3]]);
            }
        }
        return;
    }
    for (s, d) in src_s.chunks_exact(4).zip(dst_s.chunks_exact_mut(4)) {
        d[0] = s[2];
        d[1] = s[1];
        d[2] = s[0];
        d[3] = s[3];
    }
}

/// Converts a sub-rectangle `[x0, y0, x1, y1]` of premultiplied `RGBA8` rows into `BGRA8`.
pub fn convert_premul_rgba_to_bgra_rect(src: &[u8], dst: &mut [u8], width: u32, rect: [u32; 4]) {
    let [x0, y0, x1, y1] = rect;
    if x1 <= x0 || y1 <= y0 || width == 0 {
        return;
    }
    let stride = (width as usize) * 4;
    let start = (x0 as usize) * 4;
    let end = (x1 as usize) * 4;
    let limit = src.len().min(dst.len());
    for y in (y0 as usize)..(y1 as usize) {
        let row = y * stride;
        if row + end > limit {
            break;
        }
        convert_premul_rgba_to_bgra(
            &src[row + start..row + end],
            &mut dst[row + start..row + end],
        );
    }
}

/// Converts premultiplied sRGB `RGBA8` bytes in `src` to straight sRGB `RGBA8` bytes in `dst`
/// using the exact division-free [`UNPREMUL_RECIP`] lookup table and a 4-pixel opaque word fast
/// path.
pub fn unpremultiply_rgba8(src: &[u8], dst: &mut [u8]) {
    let len = src.len().min(dst.len()) & !3;
    let src_s = &src[..len];
    let dst_s = &mut dst[..len];
    if cfg!(target_endian = "little") {
        if let (Ok(su), Ok(du)) = (
            bytemuck::try_cast_slice::<u8, u32>(src_s),
            bytemuck::try_cast_slice_mut::<u8, u32>(dst_s),
        ) {
            let mut i = 0_usize;
            while i + 4 <= su.len() {
                let p0 = su[i];
                let p1 = su[i + 1];
                let p2 = su[i + 2];
                let p3 = su[i + 3];
                if (p0 & p1 & p2 & p3) >= 0xFF00_0000 {
                    du[i] = p0;
                    du[i + 1] = p1;
                    du[i + 2] = p2;
                    du[i + 3] = p3;
                } else {
                    for k in 0..4 {
                        du[i + k] = unpremul_le_u32(su[i + k]);
                    }
                }
                i += 4;
            }
            while i < su.len() {
                du[i] = unpremul_le_u32(su[i]);
                i += 1;
            }
            return;
        }
    }
    for (s, d) in src_s.chunks_exact(4).zip(dst_s.chunks_exact_mut(4)) {
        let a = s[3];
        if a == 255 {
            d.copy_from_slice(s);
        } else if a == 0 {
            d[0] = 0;
            d[1] = 0;
            d[2] = 0;
            d[3] = 0;
        } else {
            let recip = UNPREMUL_RECIP[usize::from(a)];
            d[0] = ((u32::from(s[0].min(a)) * recip + 32_768) >> 16) as u8;
            d[1] = ((u32::from(s[1].min(a)) * recip + 32_768) >> 16) as u8;
            d[2] = ((u32::from(s[2].min(a)) * recip + 32_768) >> 16) as u8;
            d[3] = a;
        }
    }
}

#[inline]
const fn unpremul_le_u32(px: u32) -> u32 {
    let a = px >> 24;
    if a == 255 {
        return px;
    }
    if a == 0 {
        return 0;
    }
    let recip = UNPREMUL_RECIP[a as usize];
    let r_in = px & 0xFF;
    let g_in = (px >> 8) & 0xFF;
    let b_in = (px >> 16) & 0xFF;
    let r = (((if r_in < a { r_in } else { a }) * recip + 32_768) >> 16) & 0xFF;
    let g = (((if g_in < a { g_in } else { a }) * recip + 32_768) >> 16) & 0xFF;
    let b = (((if b_in < a { b_in } else { a }) * recip + 32_768) >> 16) & 0xFF;
    r | (g << 8) | (b << 16) | (a << 24)
}

/// Converts a sub-rectangle `[x0, y0, x1, y1]` of premultiplied `RGBA8` rows into straight `RGBA8`.
pub fn unpremultiply_rgba8_rect(src: &[u8], dst: &mut [u8], width: u32, rect: [u32; 4]) {
    let [x0, y0, x1, y1] = rect;
    if x1 <= x0 || y1 <= y0 || width == 0 {
        return;
    }
    let stride = (width as usize) * 4;
    let start = (x0 as usize) * 4;
    let end = (x1 as usize) * 4;
    let limit = src.len().min(dst.len());
    for y in (y0 as usize)..(y1 as usize) {
        let row = y * stride;
        if row + end > limit {
            break;
        }
        unpremultiply_rgba8(
            &src[row + start..row + end],
            &mut dst[row + start..row + end],
        );
    }
}

/// Clears a sub-rectangle `[x0, y0, x1, y1]` of `pixmap` to transparent black (`0`).
pub fn clear_pixmap_rect(pixmap: &mut tiny_skia::Pixmap, rect: [u32; 4]) {
    let w = pixmap.width();
    let h = pixmap.height();
    let x0 = rect[0].min(w);
    let y0 = rect[1].min(h);
    let x1 = rect[2].min(w);
    let y1 = rect[3].min(h);
    if x1 <= x0 || y1 <= y0 {
        return;
    }
    if x0 == 0 && y0 == 0 && x1 == w && y1 == h {
        pixmap.data_mut().fill(0);
        return;
    }
    let stride = (w as usize) * 4;
    let start = (x0 as usize) * 4;
    let end = (x1 as usize) * 4;
    let data = pixmap.data_mut();
    for y in (y0 as usize)..(y1 as usize) {
        let row = y * stride;
        data[row + start..row + end].fill(0);
    }
}

/// Evaluates `TextOverflow::Fade` local-space edge attenuation (`[rx0, rx1, by0, by1]`) matching
/// `shaders/primitives.wgsl:507-519`.
#[inline]
#[must_use]
fn eval_fade_u8(fade_params: [f32; 4], local_x: f32, local_y: f32) -> u8 {
    let mut fade = 1.0_f32;
    if fade_params[1] > fade_params[0] {
        fade *= ((fade_params[1] - local_x) / (fade_params[1] - fade_params[0])).clamp(0.0, 1.0);
    } else if fade_params[0] > fade_params[1] {
        fade *= ((local_x - fade_params[1]) / (fade_params[0] - fade_params[1])).clamp(0.0, 1.0);
    }
    if fade_params[3] > fade_params[2] {
        fade *= ((fade_params[3] - local_y) / (fade_params[3] - fade_params[2])).clamp(0.0, 1.0);
    }
    (fade * 255.0).round().clamp(0.0, 255.0) as u8
}

#[inline]
fn fade_is_active(fade_params: [f32; 4]) -> bool {
    (fade_params[0] - fade_params[1]).abs() > 1e-4 || (fade_params[3] > fade_params[2])
}

#[inline]
fn blend_premul_src_over(dst: &mut [u8], src: [u8; 4]) {
    if src[3] == 255 {
        dst.copy_from_slice(&src);
        return;
    }
    let inv_a = 255_u16 - u16::from(src[3]);
    dst[0] = src[0].saturating_add(div255_u16(u16::from(dst[0]) * inv_a));
    dst[1] = src[1].saturating_add(div255_u16(u16::from(dst[1]) * inv_a));
    dst[2] = src[2].saturating_add(div255_u16(u16::from(dst[2]) * inv_a));
    dst[3] = src[3].saturating_add(div255_u16(u16::from(dst[3]) * inv_a));
}

#[inline]
fn blend_premul_mode(dst: &mut [u8], src: [u8; 4], blend_mode: u8) {
    match blend_mode {
        CANVAS_BLEND_MULTIPLY => {
            let inv_src_a = 255_u16 - u16::from(src[3]);
            let inv_dst_a = 255_u16 - u16::from(dst[3]);
            for ch in 0..3 {
                let s = u16::from(src[ch]);
                let d = u16::from(dst[ch]);
                let prod = div255_u16(s * d);
                let s_over = div255_u16(s * inv_dst_a);
                let d_over = div255_u16(d * inv_src_a);
                dst[ch] = prod.saturating_add(s_over).saturating_add(d_over);
            }
            dst[3] = src[3].saturating_add(div255_u16(u16::from(dst[3]) * inv_src_a));
        }
        CANVAS_BLEND_SCREEN => {
            for ch in 0..4 {
                let s = src[ch];
                let d = dst[ch];
                let prod = div255_u16(u16::from(s) * u16::from(d));
                dst[ch] = s.saturating_add(d).saturating_sub(prod);
            }
        }
        CANVAS_BLEND_PLUS => {
            dst[0] = dst[0].saturating_add(src[0]);
            dst[1] = dst[1].saturating_add(src[1]);
            dst[2] = dst[2].saturating_add(src[2]);
            dst[3] = dst[3].saturating_add(src[3]);
        }
        _ => blend_premul_src_over(dst, src),
    }
}

/// Blits a monochrome or premultiplied color-emoji glyph quad from `slot` into `pixmap`.
///
/// Honors `color_rgba[3]` alpha on color emoji (`primitives.wgsl:526`), `TextOverflow::Fade`
/// ramps, optional rounded-clip masks, `CanvasBlendMode`, and arbitrary 2D affine transforms.
#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
pub(super) fn blit_glyph_quad(
    pixmap: &mut tiny_skia::Pixmap,
    slot: &CpuGlyphAtlasSlot,
    rect_px: [f32; 4],
    uv: [f32; 4],
    is_color: bool,
    color_rgba: [u8; 4],
    clip_rect_px: [f32; 4],
    mask_data: Option<&[u8]>,
    transform: Transform2D,
    fade_params: [f32; 4],
    blend_mode: u8,
) -> bool {
    if !rect_px[0].is_finite()
        || !rect_px[1].is_finite()
        || !rect_px[2].is_finite()
        || !rect_px[3].is_finite()
        || !transform.tx.is_finite()
        || !transform.ty.is_finite()
        || rect_px[2] <= 0.0
        || rect_px[3] <= 0.0
        || color_rgba[3] == 0
    {
        return false;
    }

    let (sheet_w, sheet_h) = if is_color {
        (slot.color_width, slot.color_height)
    } else {
        (slot.width, slot.height)
    };
    if sheet_w == 0 || sheet_h == 0 {
        return false;
    }

    let sheet_width_f = sheet_w as f32;
    let sheet_height_f = sheet_h as f32;
    let sx0 = (uv[0] * sheet_width_f).round().clamp(0.0, sheet_width_f) as u32;
    let sy0 = (uv[1] * sheet_height_f).round().clamp(0.0, sheet_height_f) as u32;
    let sx1 = (uv[2] * sheet_width_f).round().clamp(0.0, sheet_width_f) as u32;
    let sy1 = (uv[3] * sheet_height_f).round().clamp(0.0, sheet_height_f) as u32;
    let src_w = sx1.saturating_sub(sx0);
    let src_h = sy1.saturating_sub(sy0);
    if src_w == 0 || src_h == 0 {
        return false;
    }

    let pm_w = pixmap.width();
    let pm_h = pixmap.height();
    let Some([cx0, cy0, cx1, cy1]) = clamp_clip_bounds(clip_rect_px, pm_w, pm_h) else {
        return false;
    };

    let is_1to1 = transform.is_axis_aligned()
        && (transform.a - 1.0).abs() <= 1e-4
        && (transform.d - 1.0).abs() <= 1e-4
        && (rect_px[2] - src_w as f32).abs() <= 0.5
        && (rect_px[3] - src_h as f32).abs() <= 0.5;

    if is_1to1 {
        let dst_left_f = (rect_px[0] + transform.tx).round();
        let dst_top_f = (rect_px[1] + transform.ty).round();
        if !dst_left_f.is_finite()
            || !dst_top_f.is_finite()
            || dst_left_f >= cx1 as f32
            || dst_left_f + src_w as f32 <= cx0 as f32
            || dst_top_f >= cy1 as f32
            || dst_top_f + src_h as f32 <= cy0 as f32
        {
            return false;
        }
        let clip_left = i64::from(cx0);
        let clip_top = i64::from(cy0);
        let clip_right = i64::from(cx1);
        let clip_bottom = i64::from(cy1);
        let glyph_w = i64::from(src_w);
        let glyph_h = i64::from(src_h);
        let dst_left = dst_left_f as i64;
        let dst_top = dst_top_f as i64;
        if dst_left >= clip_right
            || dst_left + glyph_w <= clip_left
            || dst_top >= clip_bottom
            || dst_top + glyph_h <= clip_top
        {
            return false;
        }
        let start_x = (clip_left - dst_left).max(0) as u32;
        let start_y = (clip_top - dst_top).max(0) as u32;
        let end_x = (clip_right - dst_left).clamp(0, glyph_w) as u32;
        let end_y = (clip_bottom - dst_top).clamp(0, glyph_h) as u32;
        if end_x <= start_x || end_y <= start_y {
            return false;
        }

        let pm_stride = pm_w as usize;
        let sheet_stride = sheet_w as usize;
        let dst = pixmap.data_mut();
        let has_fade = fade_is_active(fade_params);
        let is_src_over = blend_mode == CANVAS_BLEND_SRC_OVER;

        // Hoist the overwhelmingly common unmasked, non-faded, SrcOver monochrome fast path.
        if !is_color && mask_data.is_none() && !has_fade && is_src_over {
            let [cr, cg, cb, ca] = color_rgba;
            let ca16 = u16::from(ca);
            let r16 = u16::from(cr);
            let g16 = u16::from(cg);
            let b16 = u16::from(cb);
            for gy in start_y..end_y {
                let dy = (dst_top + i64::from(gy)) as usize;
                let sy = (sy0 + gy) as usize;
                let dst_row = dy * pm_stride;
                let src_row = sy * sheet_stride;
                for gx in start_x..end_x {
                    let cov = slot.mono_pixels[src_row + (sx0 + gx) as usize];
                    if cov == 0 {
                        continue;
                    }
                    let eff_a = if ca == 255 {
                        cov
                    } else {
                        div255_u16(ca16 * u16::from(cov))
                    };
                    if eff_a == 0 {
                        continue;
                    }
                    let eff16 = u16::from(eff_a);
                    let sr = div255_u16(r16 * eff16);
                    let sg = div255_u16(g16 * eff16);
                    let sb = div255_u16(b16 * eff16);
                    let off = (dst_row + (dst_left + i64::from(gx)) as usize) * 4;
                    blend_premul_src_over(&mut dst[off..off + 4], [sr, sg, sb, eff_a]);
                }
            }
            return true;
        }

        if is_color {
            let base_a16 = u16::from(color_rgba[3]);
            for gy in start_y..end_y {
                let dy = (dst_top + i64::from(gy)) as usize;
                let sy = (sy0 + gy) as usize;
                let dst_row = dy * pm_stride;
                let src_row = sy * sheet_stride;
                let ly = (dy as f32 + 0.5) - transform.ty;
                for gx in start_x..end_x {
                    let s_off = (src_row + (sx0 + gx) as usize) * 4;
                    let sa = slot.color_pixels[s_off + 3];
                    if sa == 0 {
                        continue;
                    }
                    let dx = (dst_left + i64::from(gx)) as usize;
                    let pix_idx = dst_row + dx;
                    let mut scale_a = base_a16;
                    if let Some(m) = mask_data {
                        let ma = m[pix_idx];
                        if ma == 0 {
                            continue;
                        }
                        scale_a = u16::from(div255_u16(scale_a * u16::from(ma)));
                    }
                    if has_fade {
                        let lx = (dx as f32 + 0.5) - transform.tx;
                        let fa = eval_fade_u8(fade_params, lx, ly);
                        if fa == 0 {
                            continue;
                        }
                        scale_a = u16::from(div255_u16(scale_a * u16::from(fa)));
                    }
                    if scale_a == 0 {
                        continue;
                    }
                    let sr = div255_u16(u16::from(slot.color_pixels[s_off]) * scale_a);
                    let sg = div255_u16(u16::from(slot.color_pixels[s_off + 1]) * scale_a);
                    let sb = div255_u16(u16::from(slot.color_pixels[s_off + 2]) * scale_a);
                    let eff_a = div255_u16(u16::from(sa) * scale_a);
                    let off = pix_idx * 4;
                    if is_src_over {
                        blend_premul_src_over(&mut dst[off..off + 4], [sr, sg, sb, eff_a]);
                    } else {
                        blend_premul_mode(&mut dst[off..off + 4], [sr, sg, sb, eff_a], blend_mode);
                    }
                }
            }
        } else {
            let [cr, cg, cb, ca] = color_rgba;
            let ca16 = u16::from(ca);
            let r16 = u16::from(cr);
            let g16 = u16::from(cg);
            let b16 = u16::from(cb);
            for gy in start_y..end_y {
                let dy = (dst_top + i64::from(gy)) as usize;
                let sy = (sy0 + gy) as usize;
                let dst_row = dy * pm_stride;
                let src_row = sy * sheet_stride;
                let ly = (dy as f32 + 0.5) - transform.ty;
                for gx in start_x..end_x {
                    let cov = slot.mono_pixels[src_row + (sx0 + gx) as usize];
                    if cov == 0 {
                        continue;
                    }
                    let dx = (dst_left + i64::from(gx)) as usize;
                    let pix_idx = dst_row + dx;
                    let mut eff_a = div255_u16(ca16 * u16::from(cov));
                    if let Some(m) = mask_data {
                        let ma = m[pix_idx];
                        if ma == 0 {
                            continue;
                        }
                        eff_a = div255_u16(u16::from(eff_a) * u16::from(ma));
                    }
                    if has_fade {
                        let lx = (dx as f32 + 0.5) - transform.tx;
                        let fa = eval_fade_u8(fade_params, lx, ly);
                        if fa == 0 {
                            continue;
                        }
                        eff_a = div255_u16(u16::from(eff_a) * u16::from(fa));
                    }
                    if eff_a == 0 {
                        continue;
                    }
                    let eff16 = u16::from(eff_a);
                    let sr = div255_u16(r16 * eff16);
                    let sg = div255_u16(g16 * eff16);
                    let sb = div255_u16(b16 * eff16);
                    let off = pix_idx * 4;
                    if is_src_over {
                        blend_premul_src_over(&mut dst[off..off + 4], [sr, sg, sb, eff_a]);
                    } else {
                        blend_premul_mode(&mut dst[off..off + 4], [sr, sg, sb, eff_a], blend_mode);
                    }
                }
            }
        }
        return true;
    }

    blit_glyph_transformed(
        pixmap,
        slot,
        rect_px,
        [sx0, sy0, src_w, src_h],
        is_color,
        color_rgba,
        [cx0, cy0, cx1, cy1],
        mask_data,
        transform,
        fade_params,
        blend_mode,
    )
}

#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
fn blit_glyph_transformed(
    pixmap: &mut tiny_skia::Pixmap,
    slot: &CpuGlyphAtlasSlot,
    rect_px: [f32; 4],
    src_rect: [u32; 4],
    is_color: bool,
    color_rgba: [u8; 4],
    clip_bounds: [u32; 4],
    mask_data: Option<&[u8]>,
    transform: Transform2D,
    fade_params: [f32; 4],
    blend_mode: u8,
) -> bool {
    let aabb = transformed_rect_aabb(rect_px, transform);
    let x0 = (aabb[0].floor().max(0.0) as u32).max(clip_bounds[0]);
    let y0 = (aabb[1].floor().max(0.0) as u32).max(clip_bounds[1]);
    let x1 = (aabb[2].ceil().max(0.0) as u32).min(clip_bounds[2]);
    let y1 = (aabb[3].ceil().max(0.0) as u32).min(clip_bounds[3]);
    if x1 <= x0 || y1 <= y0 {
        return false;
    }

    let det = transform
        .a
        .mul_add(transform.d, -(transform.b * transform.c));
    if !det.is_finite() || det.abs() <= 1e-8 {
        return false;
    }
    let inv_det = 1.0 / det;
    let ia = transform.d * inv_det;
    let ib = -transform.b * inv_det;
    let ic = -transform.c * inv_det;
    let id = transform.a * inv_det;

    let [sx0, sy0, src_w, src_h] = src_rect;
    let pm_stride = pixmap.width() as usize;
    let dst = pixmap.data_mut();
    let base_a16 = u16::from(color_rgba[3]);
    let max_u = (src_w - 1) as f32;
    let max_v = (src_h - 1) as f32;
    let has_fade = fade_is_active(fade_params);
    let is_src_over = blend_mode == CANVAS_BLEND_SRC_OVER;

    for py in y0..y1 {
        let fy = (py as f32 + 0.5) - transform.ty;
        let dst_row = (py as usize) * pm_stride;
        for px in x0..x1 {
            let fx = (px as f32 + 0.5) - transform.tx;
            let lx = ia.mul_add(fx, ib * fy);
            let ly = ic.mul_add(fx, id * fy);
            let u = (lx - rect_px[0]) / rect_px[2];
            let v = (ly - rect_px[1]) / rect_px[3];
            if !(0.0..=1.0).contains(&u) || !(0.0..=1.0).contains(&v) {
                continue;
            }
            let pix_idx = dst_row + (px as usize);
            let mut mod_a = base_a16;
            if let Some(m) = mask_data {
                let ma = m[pix_idx];
                if ma == 0 {
                    continue;
                }
                mod_a = u16::from(div255_u16(mod_a * u16::from(ma)));
            }
            if has_fade {
                let fa = eval_fade_u8(fade_params, lx, ly);
                if fa == 0 {
                    continue;
                }
                mod_a = u16::from(div255_u16(mod_a * u16::from(fa)));
            }
            if mod_a == 0 {
                continue;
            }

            let su = (u * src_w as f32 - 0.5).clamp(0.0, max_u);
            let sv = (v * src_h as f32 - 0.5).clamp(0.0, max_v);
            let ix0 = su.floor() as u32;
            let iy0 = sv.floor() as u32;
            let ix1 = (ix0 + 1).min(src_w - 1);
            let iy1 = (iy0 + 1).min(src_h - 1);
            let tx = su - ix0 as f32;
            let ty = sv - iy0 as f32;

            let off = pix_idx * 4;
            if is_color {
                let cw = slot.color_width as usize;
                let i00 = ((sy0 + iy0) as usize * cw + (sx0 + ix0) as usize) * 4;
                let i10 = ((sy0 + iy0) as usize * cw + (sx0 + ix1) as usize) * 4;
                let i01 = ((sy0 + iy1) as usize * cw + (sx0 + ix0) as usize) * 4;
                let i11 = ((sy0 + iy1) as usize * cw + (sx0 + ix1) as usize) * 4;
                let mut sample = [0_u8; 4];
                for (ch, out_ch) in sample.iter_mut().enumerate() {
                    let v00 = f32::from(slot.color_pixels[i00 + ch]);
                    let v10 = f32::from(slot.color_pixels[i10 + ch]);
                    let v01 = f32::from(slot.color_pixels[i01 + ch]);
                    let v11 = f32::from(slot.color_pixels[i11 + ch]);
                    let top = tx.mul_add(v10 - v00, v00);
                    let bot = tx.mul_add(v11 - v01, v01);
                    let val = ty.mul_add(bot - top, top).round().clamp(0.0, 255.0) as u16;
                    *out_ch = div255_u16(val * mod_a);
                }
                if sample[3] != 0 {
                    if is_src_over {
                        blend_premul_src_over(&mut dst[off..off + 4], sample);
                    } else {
                        blend_premul_mode(&mut dst[off..off + 4], sample, blend_mode);
                    }
                }
            } else {
                let sw = slot.width as usize;
                let c00 =
                    f32::from(slot.mono_pixels[(sy0 + iy0) as usize * sw + (sx0 + ix0) as usize]);
                let c10 =
                    f32::from(slot.mono_pixels[(sy0 + iy0) as usize * sw + (sx0 + ix1) as usize]);
                let c01 =
                    f32::from(slot.mono_pixels[(sy0 + iy1) as usize * sw + (sx0 + ix0) as usize]);
                let c11 =
                    f32::from(slot.mono_pixels[(sy0 + iy1) as usize * sw + (sx0 + ix1) as usize]);
                let top = tx.mul_add(c10 - c00, c00);
                let bot = tx.mul_add(c11 - c01, c01);
                let cov = ty.mul_add(bot - top, top).round().clamp(0.0, 255.0) as u16;
                if cov == 0 {
                    continue;
                }
                let eff_a = div255_u16(mod_a * cov);
                if eff_a == 0 {
                    continue;
                }
                let eff16 = u16::from(eff_a);
                let sr = div255_u16(u16::from(color_rgba[0]) * eff16);
                let sg = div255_u16(u16::from(color_rgba[1]) * eff16);
                let sb = div255_u16(u16::from(color_rgba[2]) * eff16);
                if is_src_over {
                    blend_premul_src_over(&mut dst[off..off + 4], [sr, sg, sb, eff_a]);
                } else {
                    blend_premul_mode(&mut dst[off..off + 4], [sr, sg, sb, eff_a], blend_mode);
                }
            }
        }
    }
    true
}
