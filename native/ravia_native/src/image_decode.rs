//! Stateless, zero-LOH image decoders (pure Rust `png` + `zune-jpeg` + `image-webp` plus
//! optional Apple `CGImageSource` subsampled fast-path) producing straight-alpha `RGBA8` buffers.

use std::io::Cursor;

use crate::abi::{RaviaDecodedImageInfo, RaviaStatus};

/// Maximum permitted natural image width or height (decompression-bomb guardrail).
pub const MAX_IMAGE_DIMENSION: u32 = 16_384;

/// Maximum permitted uncompressed `RGBA8` decode buffer size in bytes (`128 MiB`).
pub const MAX_DECODED_BYTES: usize = 128 * 1024 * 1024;

/// Default maximum target pixel size when caller passes `max_target_px == 0`.
pub const DEFAULT_MAX_TARGET_PX: u32 = 2048;

/// Decoder mode: prefer OS subsampled fast-path (`CGImageSource` on Apple) with pure Rust fallback.
pub const DECODER_MODE_AUTO: u32 = 0;

/// Decoder mode: force pure Rust decoders (`png` / `zune-jpeg` / `image-webp`) for deterministic cross-platform parity.
pub const DECODER_MODE_PURE_RUST: u32 = 1;

/// Owned, unmanaged straight-alpha `RGBA8` decoded image produced off-thread and transferred
/// to `RaviaContext` on the UI thread (zero `&mut RaviaContext` aliasing).
#[derive(Debug)]
pub struct RaviaDecodedImage {
    /// Original EXIF-oriented natural width in pixels.
    pub natural_width: u32,
    /// Original EXIF-oriented natural height in pixels.
    pub natural_height: u32,
    /// Decoded (possibly downsampled) width in pixels.
    pub decoded_width: u32,
    /// Decoded (possibly downsampled) height in pixels.
    pub decoded_height: u32,
    /// Straight-alpha `RGBA8` pixel buffer (`decoded_width * decoded_height * 4` bytes).
    pub rgba8: Vec<u8>,
}

impl RaviaDecodedImage {
    /// Builds the blittable [`RaviaDecodedImageInfo`] descriptor for FFI callers.
    #[must_use]
    pub const fn info(&self) -> RaviaDecodedImageInfo {
        RaviaDecodedImageInfo {
            natural_width: self.natural_width,
            natural_height: self.natural_height,
            decoded_width: self.decoded_width,
            decoded_height: self.decoded_height,
        }
    }
}

/// Validates natural dimensions against decompression-bomb limits.
///
/// # Errors
/// Returns [`RaviaStatus::ImageDecodeFailed`] for zero dimensions or [`RaviaStatus::ImageTooLarge`]
/// when dimensions or total RGBA8 byte size exceed safety bounds.
pub fn validate_image_dimensions(width: u32, height: u32) -> Result<usize, RaviaStatus> {
    if width == 0 || height == 0 {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    if width > MAX_IMAGE_DIMENSION || height > MAX_IMAGE_DIMENSION {
        return Err(RaviaStatus::ImageTooLarge);
    }
    let bytes = (width as usize)
        .checked_mul(height as usize)
        .and_then(|px| px.checked_mul(4))
        .ok_or(RaviaStatus::ImageTooLarge)?;
    if bytes > MAX_DECODED_BYTES {
        return Err(RaviaStatus::ImageTooLarge);
    }
    Ok(bytes)
}

/// Computes target `(width, height)` preserving aspect ratio without ever upscaling.
#[must_use]
pub fn compute_subsampled_size(natural_w: u32, natural_h: u32, max_target_px: u32) -> (u32, u32) {
    compute_subsampled_size_fit(natural_w, natural_h, 0, 0, max_target_px)
}

/// Computes target `(width, height)` enforcing optional width, height, and longest-edge physical
/// pixel ceilings while preserving aspect ratio and never upscaling past `(natural_w, natural_h)`.
#[must_use]
pub fn compute_subsampled_size_fit(
    natural_w: u32,
    natural_h: u32,
    max_width_px: u32,
    max_height_px: u32,
    max_edge_px: u32,
) -> (u32, u32) {
    if natural_w == 0 || natural_h == 0 {
        return (natural_w, natural_h);
    }

    let clamp_opt = |v: u32| -> u32 {
        if v == 0 {
            0
        } else {
            v.min(MAX_IMAGE_DIMENSION)
        }
    };
    let min_nonzero = |a: u32, b: u32| -> u32 {
        match (a, b) {
            (0, x) | (x, 0) => x,
            (x, y) => x.min(y),
        }
    };

    let raw_w = clamp_opt(max_width_px);
    let raw_h = clamp_opt(max_height_px);
    let raw_edge = if raw_w == 0 && raw_h == 0 && max_edge_px == 0 {
        DEFAULT_MAX_TARGET_PX
    } else {
        clamp_opt(max_edge_px)
    };

    let eff_w = min_nonzero(raw_w, raw_edge);
    let eff_h = min_nonzero(raw_h, raw_edge);

    let mut scale = 1.0_f64;
    if eff_w > 0 && natural_w > eff_w {
        scale = scale.min(f64::from(eff_w) / f64::from(natural_w));
    }
    if eff_h > 0 && natural_h > eff_h {
        scale = scale.min(f64::from(eff_h) / f64::from(natural_h));
    }
    if scale >= 1.0 {
        return (natural_w, natural_h);
    }

    let mut out_w = ((f64::from(natural_w) * scale).round() as u32).max(1);
    let mut out_h = ((f64::from(natural_h) * scale).round() as u32).max(1);
    if eff_w > 0 {
        out_w = out_w.min(eff_w);
    }
    if eff_h > 0 {
        out_h = out_h.min(eff_h);
    }
    (out_w.min(natural_w), out_h.min(natural_h))
}

/// Decodes compressed image bytes into straight-alpha `RGBA8`, downsampling to `max_target_px`
/// (never upscaling). Safe to call concurrently from background worker threads.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`], [`RaviaStatus::ImageDecodeFailed`], or
/// [`RaviaStatus::ImageTooLarge`].
pub fn decode_image(
    encoded: &[u8],
    max_target_px: u32,
    decoder_mode: u32,
) -> Result<RaviaDecodedImage, RaviaStatus> {
    decode_image_fit(encoded, 0, 0, max_target_px, decoder_mode)
}

/// Detects ISO-BMFF `ftyp` containers carrying HEIC/HEIF or AVIF brands (`heic`, `heix`, `hevc`,
/// `hevx`, `mif1`, `msf1`, `avif`, `avis`).
#[must_use]
pub fn is_heic_or_avif_payload(encoded: &[u8]) -> bool {
    if encoded.len() < 12 || &encoded[4..8] != b"ftyp" {
        return false;
    }
    let is_brand = |b: &[u8]| {
        matches!(
            b,
            b"heic" | b"heix" | b"hevc" | b"hevx" | b"mif1" | b"msf1" | b"avif" | b"avis"
        )
    };
    if is_brand(&encoded[8..12]) {
        return true;
    }
    let box_size = u32::from_be_bytes([encoded[0], encoded[1], encoded[2], encoded[3]]) as usize;
    let limit = if box_size >= 16 {
        box_size.min(encoded.len()).min(256)
    } else {
        encoded.len().min(64)
    };
    let mut pos = 16_usize;
    while pos + 4 <= limit {
        if is_brand(&encoded[pos..pos + 4]) {
            return true;
        }
        pos += 4;
    }
    false
}

/// Decodes compressed image bytes into straight-alpha `RGBA8` with optional pixel ceilings.
///
/// Enforces `(max_width_px, max_height_px, max_edge_px)` without ever upscaling raster images.
/// Safe to call concurrently from background worker threads.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`], [`RaviaStatus::ImageDecodeFailed`], or
/// [`RaviaStatus::ImageTooLarge`].
pub fn decode_image_fit(
    encoded: &[u8],
    max_width_px: u32,
    max_height_px: u32,
    max_edge_px: u32,
    decoder_mode: u32,
) -> Result<RaviaDecodedImage, RaviaStatus> {
    if encoded.is_empty() {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    if decoder_mode != DECODER_MODE_AUTO && decoder_mode != DECODER_MODE_PURE_RUST {
        return Err(RaviaStatus::InvalidArgument);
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

    if crate::svg_raster::is_svg_payload(encoded) {
        if eff_w == 0 && eff_h == 0 {
            let target = if eff_edge == 0 {
                DEFAULT_MAX_TARGET_PX
            } else {
                eff_edge
            };
            return crate::svg_raster::rasterize_svg(encoded, target);
        }
        let cap_w = match (eff_w, eff_edge) {
            (w, e) if w > 0 && e > 0 => w.min(e),
            (w, _) if w > 0 => w,
            (_, e) if e > 0 => e,
            _ => DEFAULT_MAX_TARGET_PX,
        };
        let cap_h = match (eff_h, eff_edge) {
            (h, e) if h > 0 && e > 0 => h.min(e),
            (h, _) if h > 0 => h,
            (_, e) if e > 0 => e,
            _ => DEFAULT_MAX_TARGET_PX,
        };
        return crate::svg_raster::rasterize_svg_fit(encoded, cap_w, cap_h);
    }

    if is_heic_or_avif_payload(encoded) {
        #[cfg(target_vendor = "apple")]
        if decoder_mode == DECODER_MODE_AUTO {
            return match crate::image_decode_apple::decode_apple_fit(
                encoded, eff_w, eff_h, eff_edge,
            ) {
                Ok(img) => Ok(img),
                Err(RaviaStatus::ImageTooLarge) => Err(RaviaStatus::ImageTooLarge),
                Err(_) => Err(RaviaStatus::UnsupportedFormat),
            };
        }
        return Err(RaviaStatus::UnsupportedFormat);
    }

    #[cfg(target_vendor = "apple")]
    if decoder_mode == DECODER_MODE_AUTO {
        match crate::image_decode_apple::decode_apple_fit(encoded, eff_w, eff_h, eff_edge) {
            Ok(img) => return Ok(img),
            Err(RaviaStatus::ImageTooLarge) => return Err(RaviaStatus::ImageTooLarge),
            Err(_) => {
                // Fall back to pure Rust decoders (e.g., WebP variants unsupported by older ImageIO).
            }
        }
    }

    decode_pure_rust_fit(encoded, eff_w, eff_h, eff_edge)
}

fn decode_pure_rust_fit(
    encoded: &[u8],
    max_width_px: u32,
    max_height_px: u32,
    max_edge_px: u32,
) -> Result<RaviaDecodedImage, RaviaStatus> {
    if encoded.len() >= 8 && encoded.starts_with(b"\x89PNG\r\n\x1a\n") {
        return decode_png(encoded, max_width_px, max_height_px, max_edge_px);
    }
    if encoded.len() >= 3 && encoded[0] == 0xFF && encoded[1] == 0xD8 && encoded[2] == 0xFF {
        return decode_jpeg(encoded, max_width_px, max_height_px, max_edge_px);
    }
    if encoded.len() >= 12 && &encoded[0..4] == b"RIFF" && &encoded[8..12] == b"WEBP" {
        return decode_webp(encoded, max_width_px, max_height_px, max_edge_px);
    }
    Err(RaviaStatus::ImageDecodeFailed)
}

fn decode_png(
    encoded: &[u8],
    max_width_px: u32,
    max_height_px: u32,
    max_edge_px: u32,
) -> Result<RaviaDecodedImage, RaviaStatus> {
    let mut decoder = png::Decoder::new(Cursor::new(encoded));
    decoder.set_transformations(
        png::Transformations::EXPAND | png::Transformations::STRIP_16 | png::Transformations::ALPHA,
    );
    let mut reader = decoder
        .read_info()
        .map_err(|_| RaviaStatus::ImageDecodeFailed)?;
    let info = reader.info();
    let natural_w = info.width;
    let natural_h = info.height;
    let expected_rgba_bytes = validate_image_dimensions(natural_w, natural_h)?;

    let out_buf_size = reader
        .output_buffer_size()
        .ok_or(RaviaStatus::ImageTooLarge)?;
    if out_buf_size > MAX_DECODED_BYTES {
        return Err(RaviaStatus::ImageTooLarge);
    }
    let mut raw = vec![0_u8; out_buf_size];
    let frame_info = reader
        .next_frame(&mut raw)
        .map_err(|_| RaviaStatus::ImageDecodeFailed)?;
    let frame_size = frame_info.buffer_size();

    let rgba = match frame_info.color_type {
        png::ColorType::Rgba => {
            if frame_size != expected_rgba_bytes {
                return Err(RaviaStatus::ImageDecodeFailed);
            }
            raw.truncate(frame_size);
            raw
        }
        png::ColorType::Rgb => expand_rgb_to_rgba(&raw[..frame_size], natural_w, natural_h)?,
        png::ColorType::GrayscaleAlpha => {
            expand_ga_to_rgba(&raw[..frame_size], natural_w, natural_h)?
        }
        png::ColorType::Grayscale => expand_gray_to_rgba(&raw[..frame_size], natural_w, natural_h)?,
        png::ColorType::Indexed => return Err(RaviaStatus::ImageDecodeFailed),
    };

    Ok(finalize_decoded(
        natural_w,
        natural_h,
        rgba,
        max_width_px,
        max_height_px,
        max_edge_px,
    ))
}

fn decode_jpeg(
    encoded: &[u8],
    max_width_px: u32,
    max_height_px: u32,
    max_edge_px: u32,
) -> Result<RaviaDecodedImage, RaviaStatus> {
    let options = zune_jpeg::zune_core::options::DecoderOptions::default()
        .jpeg_set_out_colorspace(zune_jpeg::zune_core::colorspace::ColorSpace::RGBA)
        .set_max_width(MAX_IMAGE_DIMENSION as usize)
        .set_max_height(MAX_IMAGE_DIMENSION as usize);
    let mut decoder = zune_jpeg::JpegDecoder::new_with_options(encoded, options);
    decoder
        .decode_headers()
        .map_err(|_| RaviaStatus::ImageDecodeFailed)?;
    let (w_usize, h_usize) = decoder.dimensions().ok_or(RaviaStatus::ImageDecodeFailed)?;
    let natural_w = u32::try_from(w_usize).map_err(|_| RaviaStatus::ImageTooLarge)?;
    let natural_h = u32::try_from(h_usize).map_err(|_| RaviaStatus::ImageTooLarge)?;
    let expected_rgba_bytes = validate_image_dimensions(natural_w, natural_h)?;

    let rgba = decoder
        .decode()
        .map_err(|_| RaviaStatus::ImageDecodeFailed)?;
    if rgba.len() != expected_rgba_bytes {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    Ok(finalize_decoded(
        natural_w,
        natural_h,
        rgba,
        max_width_px,
        max_height_px,
        max_edge_px,
    ))
}

fn decode_webp(
    encoded: &[u8],
    max_width_px: u32,
    max_height_px: u32,
    max_edge_px: u32,
) -> Result<RaviaDecodedImage, RaviaStatus> {
    let mut decoder = image_webp::WebPDecoder::new(Cursor::new(encoded))
        .map_err(|_| RaviaStatus::ImageDecodeFailed)?;
    let (natural_w, natural_h) = decoder.dimensions();
    let expected_rgba_bytes = validate_image_dimensions(natural_w, natural_h)?;
    let output_len = decoder
        .output_buffer_size()
        .ok_or(RaviaStatus::ImageTooLarge)?;
    if output_len > MAX_DECODED_BYTES {
        return Err(RaviaStatus::ImageTooLarge);
    }

    let mut raw = vec![0_u8; output_len];
    decoder
        .read_image(&mut raw)
        .map_err(|_| RaviaStatus::ImageDecodeFailed)?;

    let rgba = if decoder.has_alpha() {
        if raw.len() != expected_rgba_bytes {
            return Err(RaviaStatus::ImageDecodeFailed);
        }
        raw
    } else {
        expand_rgb_to_rgba(&raw, natural_w, natural_h)?
    };

    Ok(finalize_decoded(
        natural_w,
        natural_h,
        rgba,
        max_width_px,
        max_height_px,
        max_edge_px,
    ))
}

fn expand_rgb_to_rgba(rgb: &[u8], w: u32, h: u32) -> Result<Vec<u8>, RaviaStatus> {
    let pixel_count = (w as usize) * (h as usize);
    if rgb.len() != pixel_count * 3 {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    let mut out = vec![255_u8; pixel_count * 4];
    for (src, dst) in rgb.chunks_exact(3).zip(out.chunks_exact_mut(4)) {
        dst[0] = src[0];
        dst[1] = src[1];
        dst[2] = src[2];
        dst[3] = 255;
    }
    Ok(out)
}

fn expand_ga_to_rgba(ga: &[u8], w: u32, h: u32) -> Result<Vec<u8>, RaviaStatus> {
    let pixel_count = (w as usize) * (h as usize);
    if ga.len() != pixel_count * 2 {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    let mut out = vec![0_u8; pixel_count * 4];
    for (src, dst) in ga.chunks_exact(2).zip(out.chunks_exact_mut(4)) {
        dst[0] = src[0];
        dst[1] = src[0];
        dst[2] = src[0];
        dst[3] = src[1];
    }
    Ok(out)
}

fn expand_gray_to_rgba(gray: &[u8], w: u32, h: u32) -> Result<Vec<u8>, RaviaStatus> {
    let pixel_count = (w as usize) * (h as usize);
    if gray.len() != pixel_count {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    let mut out = vec![255_u8; pixel_count * 4];
    for (&g, dst) in gray.iter().zip(out.chunks_exact_mut(4)) {
        dst[0] = g;
        dst[1] = g;
        dst[2] = g;
        dst[3] = 255;
    }
    Ok(out)
}

fn finalize_decoded(
    natural_w: u32,
    natural_h: u32,
    rgba: Vec<u8>,
    max_width_px: u32,
    max_height_px: u32,
    max_edge_px: u32,
) -> RaviaDecodedImage {
    let (dst_w, dst_h) = compute_subsampled_size_fit(
        natural_w,
        natural_h,
        max_width_px,
        max_height_px,
        max_edge_px,
    );
    if dst_w == natural_w && dst_h == natural_h {
        return RaviaDecodedImage {
            natural_width: natural_w,
            natural_height: natural_h,
            decoded_width: natural_w,
            decoded_height: natural_h,
            rgba8: rgba,
        };
    }

    let downsampled = downsample_rgba8_box(&rgba, natural_w, natural_h, dst_w, dst_h);
    RaviaDecodedImage {
        natural_width: natural_w,
        natural_height: natural_h,
        decoded_width: dst_w,
        decoded_height: dst_h,
        rgba8: downsampled,
    }
}

/// Premultiplied-aware box-area downsampler producing clean straight-alpha `RGBA8` without dark halos.
#[must_use]
pub fn downsample_rgba8_box(src: &[u8], src_w: u32, src_h: u32, dst_w: u32, dst_h: u32) -> Vec<u8> {
    let sw = src_w as usize;
    let sh = src_h as usize;
    let dw = dst_w as usize;
    let dh = dst_h as usize;
    let mut dst = vec![0_u8; dw * dh * 4];

    for dy in 0..dh {
        let y0 = (dy * sh) / dh;
        let y1 = (((dy + 1) * sh) / dh).max(y0 + 1).min(sh);
        for dx in 0..dw {
            let x0 = (dx * sw) / dw;
            let x1 = (((dx + 1) * sw) / dw).max(x0 + 1).min(sw);

            let mut sum_r = 0_u64;
            let mut sum_g = 0_u64;
            let mut sum_b = 0_u64;
            let mut sum_a = 0_u64;
            let mut count = 0_u64;

            for sy in y0..y1 {
                let row_offset = sy * sw * 4;
                for sx in x0..x1 {
                    let idx = row_offset + sx * 4;
                    let a = u64::from(src[idx + 3]);
                    sum_r += u64::from(src[idx]) * a;
                    sum_g += u64::from(src[idx + 1]) * a;
                    sum_b += u64::from(src[idx + 2]) * a;
                    sum_a += a;
                    count += 1;
                }
            }

            let out_idx = (dy * dw + dx) * 4;
            let avg_a = (sum_a + count / 2).checked_div(count).unwrap_or(0);
            if let (Some(r), Some(g), Some(b)) = (
                (sum_r + sum_a / 2).checked_div(sum_a),
                (sum_g + sum_a / 2).checked_div(sum_a),
                (sum_b + sum_a / 2).checked_div(sum_a),
            ) {
                dst[out_idx] = r.min(255) as u8;
                dst[out_idx + 1] = g.min(255) as u8;
                dst[out_idx + 2] = b.min(255) as u8;
                dst[out_idx + 3] = avg_a.min(255) as u8;
            }
        }
    }

    dst
}
