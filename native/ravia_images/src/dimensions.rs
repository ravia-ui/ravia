//! Image safety limits and aspect-preserving decode dimensions.

use ravia_frame::abi::RaviaStatus;

/// Maximum permitted natural image width or height (decompression-bomb guardrail).
pub const MAX_IMAGE_DIMENSION: u32 = 16_384;

/// Maximum permitted uncompressed `RGBA8` decode buffer size in bytes (`128 MiB`).
pub const MAX_DECODED_BYTES: usize = 128 * 1024 * 1024;

/// Default maximum target pixel size when caller passes `max_target_px == 0`.
pub const DEFAULT_MAX_TARGET_PX: u32 = 2048;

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
