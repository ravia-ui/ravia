//! Multi-frame animated image decoders (GIF via `gif`, APNG via `png`, Animated WebP via
//! `image-webp`) with fast header sniffing, disposal/blend compositing, and strict memory/frame caps.

use std::io::Cursor;

use crate::image_decode::{
    compute_subsampled_size_fit, downsample_rgba8_box, validate_image_dimensions,
    DEFAULT_MAX_TARGET_PX, MAX_IMAGE_DIMENSION,
};
use ravia_frame::abi::{RaviaAnimatedFrameInfo, RaviaAnimatedImageInfo, RaviaStatus};

/// Maximum frames decoded per animated image (decompression-bomb guardrail).
pub const MAX_ANIMATED_FRAMES: usize = 256;

/// Maximum cumulative uncompressed RGBA8 bytes across all frames (`64 MiB`).
pub const MAX_ANIMATED_TOTAL_BYTES: usize = 64 * 1024 * 1024;

/// Minimum normalized display duration per frame in milliseconds (~60 Hz ceiling).
pub const MIN_FRAME_DELAY_MS: u32 = 16;

/// Single composited straight-alpha `RGBA8` frame of an animated image.
#[derive(Debug)]
pub struct AnimatedFrame {
    /// Straight-alpha `RGBA8` pixels (`decoded_width * decoded_height * 4` bytes).
    pub rgba8: Vec<u8>,
    /// Normalized display duration in milliseconds (`>= MIN_FRAME_DELAY_MS`).
    pub delay_ms: u32,
}

/// Owned decoded multi-frame animated image kept in unmanaged Rust memory (`0 B` managed LOH).
#[derive(Debug)]
pub struct RaviaAnimatedImage {
    /// Natural canvas width in pixels.
    pub natural_width: u32,
    /// Natural canvas height in pixels.
    pub natural_height: u32,
    /// Decoded (possibly downsampled) frame width in pixels.
    pub decoded_width: u32,
    /// Decoded (possibly downsampled) frame height in pixels.
    pub decoded_height: u32,
    /// Loop count (`0` = infinite, `> 0` = finite iterations).
    pub loop_count: u32,
    /// Composited frames ready for in-place Tier-2 standalone GPU texture upload.
    pub frames: Vec<AnimatedFrame>,
}

impl RaviaAnimatedImage {
    /// Returns blittable summary metadata for FFI callers.
    #[must_use]
    pub const fn info(&self) -> RaviaAnimatedImageInfo {
        RaviaAnimatedImageInfo {
            natural_width: self.natural_width,
            natural_height: self.natural_height,
            decoded_width: self.decoded_width,
            decoded_height: self.decoded_height,
            frame_count: self.frames.len() as u32,
            loop_count: self.loop_count,
        }
    }

    /// Returns per-frame timing and dimensions for `frame_index`.
    #[must_use]
    pub fn frame_info(&self, frame_index: usize) -> Option<RaviaAnimatedFrameInfo> {
        let frame = self.frames.get(frame_index)?;
        Some(RaviaAnimatedFrameInfo {
            delay_ms: frame.delay_ms,
            width: self.decoded_width,
            height: self.decoded_height,
        })
    }
}

/// Normalizes GIF/APNG/WebP frame delays: browser-convention `<= 10 ms` (including `0 ms`) maps to
/// `100 ms`; all other delays clamp to `>= 16 ms`.
#[must_use]
pub const fn normalize_frame_delay_ms(raw_ms: u32) -> u32 {
    if raw_ms <= 10 {
        100
    } else if raw_ms < MIN_FRAME_DELAY_MS {
        MIN_FRAME_DELAY_MS
    } else {
        raw_ms
    }
}

/// Fast zero-allocation sniffer returning `true` for multi-frame GIF, APNG, or animated WebP.
///
/// Must run **before** static `decode_image_fit` / Apple `CGImageSource` to prevent frame-0 flattening.
#[must_use]
pub fn is_animated_image_payload(encoded: &[u8]) -> bool {
    if is_multi_frame_gif(encoded) {
        return true;
    }
    if is_apng(encoded) {
        return true;
    }
    is_animated_webp(encoded)
}

/// Decodes a multi-frame GIF, APNG, or animated WebP into composited straight-alpha `RGBA8` frames
/// respecting `(max_width_px, max_height_px, max_edge_px)` and `256`-frame / `64 MiB` safety caps.
///
/// # Errors
/// Returns [`RaviaStatus::ImageDecodeFailed`] or [`RaviaStatus::ImageTooLarge`].
pub fn decode_animated_image(
    encoded: &[u8],
    max_width_px: u32,
    max_height_px: u32,
    max_edge_px: u32,
) -> Result<RaviaAnimatedImage, RaviaStatus> {
    if encoded.len() < 8 {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    let eff_edge = if max_width_px == 0 && max_height_px == 0 && max_edge_px == 0 {
        DEFAULT_MAX_TARGET_PX
    } else if max_edge_px == 0 {
        0
    } else {
        max_edge_px.min(MAX_IMAGE_DIMENSION)
    };
    let eff_w = max_width_px.min(MAX_IMAGE_DIMENSION);
    let eff_h = max_height_px.min(MAX_IMAGE_DIMENSION);

    if encoded.starts_with(b"GIF87a") || encoded.starts_with(b"GIF89a") {
        return decode_animated_gif(encoded, eff_w, eff_h, eff_edge);
    }
    if encoded.starts_with(b"\x89PNG\r\n\x1a\n") {
        return decode_apng(encoded, eff_w, eff_h, eff_edge);
    }
    if encoded.len() >= 12 && &encoded[0..4] == b"RIFF" && &encoded[8..12] == b"WEBP" {
        return decode_animated_webp(encoded, eff_w, eff_h, eff_edge);
    }
    Err(RaviaStatus::ImageDecodeFailed)
}

fn is_multi_frame_gif(data: &[u8]) -> bool {
    if data.len() < 14 || (!data.starts_with(b"GIF87a") && !data.starts_with(b"GIF89a")) {
        return false;
    }
    let packed = data[10];
    let mut pos = 13_usize;
    if (packed & 0x80) != 0 {
        let gct_entries = 1_usize << ((packed & 0x07) + 1);
        pos = pos.saturating_add(gct_entries * 3);
    }
    let mut image_count = 0_u32;
    while pos < data.len() {
        match data[pos] {
            0x2C => {
                image_count += 1;
                if image_count >= 2 {
                    return true;
                }
                if pos + 10 >= data.len() {
                    break;
                }
                let img_packed = data[pos + 9];
                pos += 10;
                if (img_packed & 0x80) != 0 {
                    let lct_entries = 1_usize << ((img_packed & 0x07) + 1);
                    pos = pos.saturating_add(lct_entries * 3);
                }
                if pos >= data.len() {
                    break;
                }
                // LZW minimum code size + sub-blocks
                pos += 1;
                pos = skip_gif_sub_blocks(data, pos);
            }
            0x21 => {
                if pos + 2 > data.len() {
                    break;
                }
                pos = skip_gif_sub_blocks(data, pos + 2);
            }
            _ => break,
        }
    }
    false
}

fn skip_gif_sub_blocks(data: &[u8], mut pos: usize) -> usize {
    while pos < data.len() {
        let len = usize::from(data[pos]);
        pos += 1;
        if len == 0 {
            break;
        }
        pos = pos.saturating_add(len);
    }
    pos
}

fn is_apng(data: &[u8]) -> bool {
    if data.len() < 33 || !data.starts_with(b"\x89PNG\r\n\x1a\n") {
        return false;
    }
    let mut pos = 8_usize;
    while pos + 12 <= data.len() {
        let chunk_len =
            u32::from_be_bytes([data[pos], data[pos + 1], data[pos + 2], data[pos + 3]]) as usize;
        let chunk_type = &data[pos + 4..pos + 8];
        let payload_start = pos + 8;
        let Some(payload_end) = payload_start.checked_add(chunk_len) else {
            return false;
        };
        if payload_end + 4 > data.len() {
            return false;
        }
        if chunk_type == b"acTL" && chunk_len == 8 {
            let num_frames = u32::from_be_bytes([
                data[payload_start],
                data[payload_start + 1],
                data[payload_start + 2],
                data[payload_start + 3],
            ]);
            return num_frames > 1;
        }
        if chunk_type == b"IDAT" || chunk_type == b"IEND" {
            return false;
        }
        pos = payload_end + 4;
    }
    false
}

fn is_animated_webp(data: &[u8]) -> bool {
    if data.len() < 20 || &data[0..4] != b"RIFF" || &data[8..12] != b"WEBP" {
        return false;
    }
    let mut pos = 12_usize;
    while pos + 8 <= data.len() {
        let tag = &data[pos..pos + 4];
        let chunk_len =
            u32::from_le_bytes([data[pos + 4], data[pos + 5], data[pos + 6], data[pos + 7]])
                as usize;
        let payload_start = pos + 8;
        let Some(payload_end) = payload_start.checked_add(chunk_len) else {
            return false;
        };
        if payload_end > data.len() {
            return false;
        }
        if tag == b"VP8X" && chunk_len >= 10 {
            return (data[payload_start] & 0x02) != 0;
        }
        if tag == b"ANIM" {
            return true;
        }
        pos = payload_end + (chunk_len & 1);
    }
    false
}

#[allow(clippy::too_many_lines)]
fn decode_animated_gif(
    encoded: &[u8],
    max_w: u32,
    max_h: u32,
    max_edge: u32,
) -> Result<RaviaAnimatedImage, RaviaStatus> {
    const GIF_MEM_LIMIT: std::num::NonZeroU64 =
        match std::num::NonZeroU64::new(MAX_ANIMATED_TOTAL_BYTES as u64) {
            Some(v) => v,
            None => unreachable!(),
        };
    let mut opts = gif::DecodeOptions::new();
    opts.set_color_output(gif::ColorOutput::RGBA);
    opts.set_memory_limit(gif::MemoryLimit::Bytes(GIF_MEM_LIMIT));
    let mut decoder = opts
        .read_info(Cursor::new(encoded))
        .map_err(|_| RaviaStatus::ImageDecodeFailed)?;
    let nat_w = u32::from(decoder.width());
    let nat_h = u32::from(decoder.height());
    let canvas_bytes = validate_image_dimensions(nat_w, nat_h)?;
    if canvas_bytes > MAX_ANIMATED_TOTAL_BYTES {
        return Err(RaviaStatus::ImageTooLarge);
    }
    let (dst_w, dst_h) = compute_subsampled_size_fit(nat_w, nat_h, max_w, max_h, max_edge);
    let frame_bytes = (dst_w as usize)
        .checked_mul(dst_h as usize)
        .and_then(|px| px.checked_mul(4))
        .ok_or(RaviaStatus::ImageTooLarge)?;

    let loop_count = match decoder.repeat() {
        gif::Repeat::Infinite => 0,
        gif::Repeat::Finite(n) => u32::from(n),
    };

    let mut canvas = vec![0_u8; canvas_bytes];
    let mut prev_canvas = Vec::new();
    let mut frames = Vec::new();
    let mut total_bytes = 0_usize;

    while let Some(frame) = decoder
        .read_next_frame()
        .map_err(|_| RaviaStatus::ImageDecodeFailed)?
    {
        if frames.len() >= MAX_ANIMATED_FRAMES {
            return Err(RaviaStatus::ImageTooLarge);
        }
        total_bytes = total_bytes
            .checked_add(frame_bytes)
            .ok_or(RaviaStatus::ImageTooLarge)?;
        if total_bytes > MAX_ANIMATED_TOTAL_BYTES {
            return Err(RaviaStatus::ImageTooLarge);
        }

        if frame.dispose == gif::DisposalMethod::Previous {
            prev_canvas.clear();
            prev_canvas.extend_from_slice(&canvas);
        }

        let fx = usize::from(frame.left);
        let fy = usize::from(frame.top);
        let fw = usize::from(frame.width);
        let fh = usize::from(frame.height);
        let cw = nat_w as usize;
        let ch = nat_h as usize;

        for row in 0..fh {
            let dy = fy + row;
            if dy >= ch {
                break;
            }
            for col in 0..fw {
                let dx = fx + col;
                if dx >= cw {
                    break;
                }
                let src_idx = (row * fw + col) * 4;
                if src_idx + 4 > frame.buffer.len() {
                    break;
                }
                let a = frame.buffer[src_idx + 3];
                if a != 0 {
                    let dst_idx = (dy * cw + dx) * 4;
                    canvas[dst_idx..dst_idx + 4]
                        .copy_from_slice(&frame.buffer[src_idx..src_idx + 4]);
                }
            }
        }

        let rgba8 = if dst_w == nat_w && dst_h == nat_h {
            canvas.clone()
        } else {
            downsample_rgba8_box(&canvas, nat_w, nat_h, dst_w, dst_h)
        };
        let delay_ms = normalize_frame_delay_ms(u32::from(frame.delay).saturating_mul(10));
        frames.push(AnimatedFrame { rgba8, delay_ms });

        match frame.dispose {
            gif::DisposalMethod::Background => {
                clear_rect(&mut canvas, cw, ch, fx, fy, fw, fh);
            }
            gif::DisposalMethod::Previous => {
                if prev_canvas.len() == canvas.len() {
                    canvas.copy_from_slice(&prev_canvas);
                }
            }
            gif::DisposalMethod::Any | gif::DisposalMethod::Keep => {}
        }
    }

    if frames.is_empty() {
        return Err(RaviaStatus::ImageDecodeFailed);
    }

    Ok(RaviaAnimatedImage {
        natural_width: nat_w,
        natural_height: nat_h,
        decoded_width: dst_w,
        decoded_height: dst_h,
        loop_count,
        frames,
    })
}

#[allow(clippy::too_many_lines)]
fn decode_apng(
    encoded: &[u8],
    max_w: u32,
    max_h: u32,
    max_edge: u32,
) -> Result<RaviaAnimatedImage, RaviaStatus> {
    let mut decoder = png::Decoder::new(Cursor::new(encoded));
    decoder.set_transformations(
        png::Transformations::EXPAND | png::Transformations::STRIP_16 | png::Transformations::ALPHA,
    );
    let mut reader = decoder
        .read_info()
        .map_err(|_| RaviaStatus::ImageDecodeFailed)?;
    let nat_w = reader.info().width;
    let nat_h = reader.info().height;
    let canvas_bytes = validate_image_dimensions(nat_w, nat_h)?;
    let (dst_w, dst_h) = compute_subsampled_size_fit(nat_w, nat_h, max_w, max_h, max_edge);
    let frame_bytes = (dst_w as usize)
        .checked_mul(dst_h as usize)
        .and_then(|px| px.checked_mul(4))
        .ok_or(RaviaStatus::ImageTooLarge)?;

    let (num_frames, loop_count) = reader
        .info()
        .animation_control()
        .map_or((1_usize, 0_u32), |ac| {
            (ac.num_frames as usize, ac.num_plays)
        });
    if num_frames == 0 {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    if num_frames > MAX_ANIMATED_FRAMES {
        return Err(RaviaStatus::ImageTooLarge);
    }
    let projected = num_frames
        .checked_mul(frame_bytes)
        .ok_or(RaviaStatus::ImageTooLarge)?;
    if projected > MAX_ANIMATED_TOTAL_BYTES {
        return Err(RaviaStatus::ImageTooLarge);
    }

    let out_buf_size = reader
        .output_buffer_size()
        .ok_or(RaviaStatus::ImageTooLarge)?;
    if out_buf_size > MAX_ANIMATED_TOTAL_BYTES {
        return Err(RaviaStatus::ImageTooLarge);
    }

    let mut raw = vec![0_u8; out_buf_size];
    let mut canvas = vec![0_u8; canvas_bytes];
    let mut prev_canvas = Vec::new();
    let mut frames = Vec::with_capacity(num_frames);
    let cw = nat_w as usize;
    let ch = nat_h as usize;

    for _ in 0..num_frames {
        let out_info = reader
            .next_frame(&mut raw)
            .map_err(|_| RaviaStatus::ImageDecodeFailed)?;
        let fc = reader.info().frame_control().copied();
        let (fx, fy, fw, fh, delay_ms, dispose_op, blend_op) = fc.map_or(
            (
                0,
                0,
                out_info.width as usize,
                out_info.height as usize,
                100,
                png::DisposeOp::None,
                png::BlendOp::Source,
            ),
            |fc| {
                let den = if fc.delay_den == 0 { 100 } else { fc.delay_den };
                let raw_ms = (u32::from(fc.delay_num) * 1000 + u32::from(den) / 2) / u32::from(den);
                (
                    fc.x_offset as usize,
                    fc.y_offset as usize,
                    fc.width as usize,
                    fc.height as usize,
                    normalize_frame_delay_ms(raw_ms),
                    fc.dispose_op,
                    fc.blend_op,
                )
            },
        );

        if dispose_op == png::DisposeOp::Previous {
            prev_canvas.clear();
            prev_canvas.extend_from_slice(&canvas);
        }

        let sub_rgba = expand_png_frame_to_rgba(&raw[..out_info.buffer_size()], &out_info)?;
        for row in 0..fh {
            let dy = fy + row;
            if dy >= ch {
                break;
            }
            for col in 0..fw {
                let dx = fx + col;
                if dx >= cw {
                    break;
                }
                let src_idx = (row * fw + col) * 4;
                if src_idx + 4 > sub_rgba.len() {
                    break;
                }
                let dst_idx = (dy * cw + dx) * 4;
                if blend_op == png::BlendOp::Source {
                    canvas[dst_idx..dst_idx + 4].copy_from_slice(&sub_rgba[src_idx..src_idx + 4]);
                } else {
                    blend_over_rgba8(
                        &mut canvas[dst_idx..dst_idx + 4],
                        &sub_rgba[src_idx..src_idx + 4],
                    );
                }
            }
        }

        let rgba8 = if dst_w == nat_w && dst_h == nat_h {
            canvas.clone()
        } else {
            downsample_rgba8_box(&canvas, nat_w, nat_h, dst_w, dst_h)
        };
        frames.push(AnimatedFrame { rgba8, delay_ms });

        match dispose_op {
            png::DisposeOp::Background => clear_rect(&mut canvas, cw, ch, fx, fy, fw, fh),
            png::DisposeOp::Previous => {
                if prev_canvas.len() == canvas.len() {
                    canvas.copy_from_slice(&prev_canvas);
                }
            }
            png::DisposeOp::None => {}
        }
    }

    Ok(RaviaAnimatedImage {
        natural_width: nat_w,
        natural_height: nat_h,
        decoded_width: dst_w,
        decoded_height: dst_h,
        loop_count,
        frames,
    })
}

fn decode_animated_webp(
    encoded: &[u8],
    max_w: u32,
    max_h: u32,
    max_edge: u32,
) -> Result<RaviaAnimatedImage, RaviaStatus> {
    let mut decoder = image_webp::WebPDecoder::new(Cursor::new(encoded))
        .map_err(|_| RaviaStatus::ImageDecodeFailed)?;
    let (nat_w, nat_h) = decoder.dimensions();
    let canvas_bytes = validate_image_dimensions(nat_w, nat_h)?;
    if canvas_bytes > MAX_ANIMATED_TOTAL_BYTES {
        return Err(RaviaStatus::ImageTooLarge);
    }
    let (dst_w, dst_h) = compute_subsampled_size_fit(nat_w, nat_h, max_w, max_h, max_edge);
    let frame_bytes = (dst_w as usize)
        .checked_mul(dst_h as usize)
        .and_then(|px| px.checked_mul(4))
        .ok_or(RaviaStatus::ImageTooLarge)?;

    let num_frames = decoder.num_frames() as usize;
    if num_frames == 0 {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    if num_frames > MAX_ANIMATED_FRAMES {
        return Err(RaviaStatus::ImageTooLarge);
    }
    let projected = num_frames
        .checked_mul(frame_bytes)
        .ok_or(RaviaStatus::ImageTooLarge)?;
    if projected > MAX_ANIMATED_TOTAL_BYTES {
        return Err(RaviaStatus::ImageTooLarge);
    }

    let loop_count = match decoder.loop_count() {
        image_webp::LoopCount::Forever => 0,
        image_webp::LoopCount::Times(nz) => u32::from(nz.get()),
    };
    let has_alpha = decoder.has_alpha();
    let out_size = decoder
        .output_buffer_size()
        .ok_or(RaviaStatus::ImageTooLarge)?;
    if out_size > MAX_ANIMATED_TOTAL_BYTES {
        return Err(RaviaStatus::ImageTooLarge);
    }
    let mut raw = vec![0_u8; out_size];
    let mut frames = Vec::with_capacity(num_frames);

    for _ in 0..num_frames {
        let raw_delay = decoder
            .read_frame(&mut raw)
            .map_err(|_| RaviaStatus::ImageDecodeFailed)?;
        let rgba8 = if has_alpha {
            if dst_w == nat_w && dst_h == nat_h {
                raw.clone()
            } else {
                downsample_rgba8_box(&raw, nat_w, nat_h, dst_w, dst_h)
            }
        } else {
            let px_count = (nat_w as usize) * (nat_h as usize);
            let mut full_rgba = vec![255_u8; px_count * 4];
            for i in 0..px_count {
                full_rgba[i * 4] = raw[i * 3];
                full_rgba[i * 4 + 1] = raw[i * 3 + 1];
                full_rgba[i * 4 + 2] = raw[i * 3 + 2];
            }
            if dst_w == nat_w && dst_h == nat_h {
                full_rgba
            } else {
                downsample_rgba8_box(&full_rgba, nat_w, nat_h, dst_w, dst_h)
            }
        };
        frames.push(AnimatedFrame {
            rgba8,
            delay_ms: normalize_frame_delay_ms(raw_delay),
        });
    }

    Ok(RaviaAnimatedImage {
        natural_width: nat_w,
        natural_height: nat_h,
        decoded_width: dst_w,
        decoded_height: dst_h,
        loop_count,
        frames,
    })
}

fn expand_png_frame_to_rgba(raw: &[u8], info: &png::OutputInfo) -> Result<Vec<u8>, RaviaStatus> {
    let px_count = (info.width as usize)
        .checked_mul(info.height as usize)
        .ok_or(RaviaStatus::ImageTooLarge)?;
    match info.color_type {
        png::ColorType::Rgba => {
            if raw.len() != px_count * 4 {
                return Err(RaviaStatus::ImageDecodeFailed);
            }
            Ok(raw.to_vec())
        }
        png::ColorType::Rgb => {
            if raw.len() != px_count * 3 {
                return Err(RaviaStatus::ImageDecodeFailed);
            }
            let mut out = vec![255_u8; px_count * 4];
            for i in 0..px_count {
                out[i * 4] = raw[i * 3];
                out[i * 4 + 1] = raw[i * 3 + 1];
                out[i * 4 + 2] = raw[i * 3 + 2];
            }
            Ok(out)
        }
        png::ColorType::GrayscaleAlpha => {
            if raw.len() != px_count * 2 {
                return Err(RaviaStatus::ImageDecodeFailed);
            }
            let mut out = vec![0_u8; px_count * 4];
            for i in 0..px_count {
                let g = raw[i * 2];
                out[i * 4] = g;
                out[i * 4 + 1] = g;
                out[i * 4 + 2] = g;
                out[i * 4 + 3] = raw[i * 2 + 1];
            }
            Ok(out)
        }
        png::ColorType::Grayscale => {
            if raw.len() != px_count {
                return Err(RaviaStatus::ImageDecodeFailed);
            }
            let mut out = vec![255_u8; px_count * 4];
            for i in 0..px_count {
                let g = raw[i];
                out[i * 4] = g;
                out[i * 4 + 1] = g;
                out[i * 4 + 2] = g;
            }
            Ok(out)
        }
        png::ColorType::Indexed => Err(RaviaStatus::ImageDecodeFailed),
    }
}

fn clear_rect(canvas: &mut [u8], cw: usize, ch: usize, fx: usize, fy: usize, fw: usize, fh: usize) {
    for row in 0..fh {
        let dy = fy + row;
        if dy >= ch {
            break;
        }
        let x0 = fx.min(cw);
        let x1 = fx.saturating_add(fw).min(cw);
        if x1 > x0 {
            let start = (dy * cw + x0) * 4;
            let end = (dy * cw + x1) * 4;
            canvas[start..end].fill(0);
        }
    }
}

#[inline]
fn blend_over_rgba8(dst: &mut [u8], src: &[u8]) {
    let sa = u32::from(src[3]);
    if sa == 0 {
        return;
    }
    if sa == 255 {
        dst.copy_from_slice(src);
        return;
    }
    let da = u32::from(dst[3]);
    let inv_sa = 255 - sa;
    let out_a = sa + (da * inv_sa + 127) / 255;
    if out_a == 0 {
        dst.fill(0);
        return;
    }
    for c in 0..3 {
        let num = u32::from(src[c]) * sa * 255 + u32::from(dst[c]) * da * inv_sa;
        dst[c] = ((num + out_a * 127) / (out_a * 255)).min(255) as u8;
    }
    dst[3] = out_a.min(255) as u8;
}
