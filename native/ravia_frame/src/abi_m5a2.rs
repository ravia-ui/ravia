//! Exact `#[repr(C)]` ABI types, accessors, compile-time layout assertions, and `O(N)` validators
//! for `M5a.2` (`ImageCrop`, `GradientSpec`, custom float `AspectRatio`).

use std::mem::{align_of, offset_of, size_of};

use crate::abi::{ColorToken, FramePacket, RaviaStatus};
use crate::abi_m5a::{
    NodeExt, NODE_EXT_FLAG_HAS_CUSTOM_ASPECT_RATIO, NODE_EXT_FLAG_HAS_GRADIENT,
    NODE_EXT_FLAG_HAS_IMAGE_CROP,
};
use crate::abi_validate::ranges_overlap_or_wrap;

/// Maximum [`ImageCrop`] side-table entries per half-arena (`512 × 32 B = 16,384 B`).
pub const MAX_IMAGE_CROPS: usize = 512;

/// Maximum [`GradientSpec`] side-table entries per half-arena (`512 × 48 B = 24,576 B`).
pub const MAX_GRADIENTS: usize = 512;

/// [`ImageCrop::flags`] bit 0: normalized `SourceRect` (`src_x`, `src_y`, `src_w`, `src_h`) active.
pub const IMAGE_CROP_FLAG_HAS_SOURCE_RECT: u32 = 1 << 0;

/// Gradient kind: none / inactive.
pub const GRADIENT_KIND_NONE: u8 = 0;

/// Gradient kind: analytical CSS-compatible linear gradient.
pub const GRADIENT_KIND_LINEAR: u8 = 1;

/// Gradient kind: analytical radial gradient.
pub const GRADIENT_KIND_RADIAL: u8 = 2;

/// Blittable per-node `<Image>` / `<SvgImage>` focal-point, zoom, and optional normalized
/// `SourceRect` crop descriptor stored in `FrameArena` (`32` bytes, align `4`).
///
/// Referenced via 1-based low 16 bits of [`NodeExt::visual_ext_index`] (`0` = none, `1..=512`),
/// keeping `ElementNode == 256 B` and triggering `0` `taffy` relayouts when updated.
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct ImageCrop {
    /// Normalized horizontal focal point in `[0.0, 1.0]` (`0.5` = center, offset `0`).
    pub focal_x: f32,
    /// Normalized vertical focal point in `[0.0, 1.0]` (`0.5` = center, offset `4`).
    pub focal_y: f32,
    /// Zoom multiplier (`>= 1.0`, clamped `[1.0, 16.0]` in renderer, offset `8`).
    pub zoom: f32,
    /// Feature bitflags ([`IMAGE_CROP_FLAG_HAS_SOURCE_RECT`], offset `12`).
    pub flags: u32,
    /// Normalized source sub-rect left coordinate in `[0.0, 1.0]` (offset `16`).
    pub src_x: f32,
    /// Normalized source sub-rect top coordinate in `[0.0, 1.0]` (offset `20`).
    pub src_y: f32,
    /// Normalized source sub-rect width in `(0.0, 1.0]` (offset `24`).
    pub src_w: f32,
    /// Normalized source sub-rect height in `(0.0, 1.0]` (offset `28`).
    pub src_h: f32,
}

impl Default for ImageCrop {
    fn default() -> Self {
        Self {
            focal_x: 0.5,
            focal_y: 0.5,
            zoom: 1.0,
            flags: 0,
            src_x: 0.0,
            src_y: 0.0,
            src_w: 1.0,
            src_h: 1.0,
        }
    }
}

impl ImageCrop {
    /// Returns `true` when an explicit normalized `SourceRect` pre-crop is active.
    #[must_use]
    pub const fn has_source_rect(self) -> bool {
        (self.flags & IMAGE_CROP_FLAG_HAS_SOURCE_RECT) != 0
    }
}

/// Blittable 2- or 3-stop GPU linear/radial gradient descriptor stored in `FrameArena`
/// (`48` bytes, align `4`).
///
/// Referenced via 1-based high 16 bits of [`NodeExt::visual_ext_index`] (`0` = none, `1..=512`),
/// preserving `O(1)` theme switching via live [`ColorToken`] palette lookups in `primitives.wgsl`
/// and triggering `0` `taffy` relayouts when updated.
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct GradientSpec {
    /// First stop color token (`from-*`, offset `0`).
    pub stop0: ColorToken,
    /// Second stop color token (`via-*` for 3-stop or `to-*` for 2-stop, offset `8`).
    pub stop1: ColorToken,
    /// Third stop color token (`to-*` for 3-stop, offset `16`).
    pub stop2: ColorToken,
    /// Linear: clockwise CSS angle in radians (`0` = to-top, `π/2` = to-right); Radial: `center_x` (`[0, 1]`, offset `24`).
    pub param0: f32,
    /// Linear: `0.0`; Radial: `center_y` (`[0, 1]`, offset `28`).
    pub param1: f32,
    /// Linear: `0.0`; Radial: `radius_x` (`<= 0.0` = auto farthest-corner circle, offset `32`).
    pub param2: f32,
    /// Linear: `0.0`; Radial: `radius_y` (`<= 0.0` = match `radius_x`, offset `36`).
    pub param3: f32,
    /// Gradient kind ([`GRADIENT_KIND_LINEAR`] = `1`, [`GRADIENT_KIND_RADIAL`] = `2`, offset `40`).
    pub kind: u8,
    /// Active stop count (`2` or `3`, offset `41`).
    pub stop_count: u8,
    /// First stop normalized position quantized over `0..=65535` (offset `42`).
    pub stop0_pos_u16: u16,
    /// Second stop normalized position quantized over `0..=65535` (offset `44`).
    pub stop1_pos_u16: u16,
    /// Third stop normalized position quantized over `0..=65535` (offset `46`).
    pub stop2_pos_u16: u16,
}

impl Default for GradientSpec {
    fn default() -> Self {
        Self {
            stop0: ColorToken {
                palette_index: 0,
                reserved: 0,
                literal_rgba8: 0,
            },
            stop1: ColorToken {
                palette_index: 0,
                reserved: 0,
                literal_rgba8: 0,
            },
            stop2: ColorToken {
                palette_index: 0,
                reserved: 0,
                literal_rgba8: 0,
            },
            param0: 0.0,
            param1: 0.0,
            param2: 0.0,
            param3: 0.0,
            kind: GRADIENT_KIND_NONE,
            stop_count: 0,
            stop0_pos_u16: 0,
            stop1_pos_u16: 65535,
            stop2_pos_u16: 65535,
        }
    }
}

impl GradientSpec {
    /// Decodes quantized `[stop0_pos, stop1_pos, stop2_pos]` into `[0.0, 1.0]`.
    #[must_use]
    pub fn stop_positions(self) -> [f32; 3] {
        [
            f32::from(self.stop0_pos_u16) / 65535.0,
            f32::from(self.stop1_pos_u16) / 65535.0,
            f32::from(self.stop2_pos_u16) / 65535.0,
        ]
    }
}

/// Validates and slices `image_crops[..count]` and checks every entry's scalar bounds.
///
/// # Safety
/// When `count > 0`, `ptr` must point to `count` valid [`ImageCrop`] entries for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] or [`RaviaStatus::NullPointer`].
pub unsafe fn validate_image_crops<'a>(
    ptr: *const ImageCrop,
    count: u32,
) -> Result<&'a [ImageCrop], RaviaStatus> {
    let len = count as usize;
    if len > MAX_IMAGE_CROPS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<ImageCrop>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned `ptr` with `len <= MAX_IMAGE_CROPS` verified above.
    let slice = unsafe { std::slice::from_raw_parts(ptr, len) };
    for crop in slice {
        if !crop.focal_x.is_finite()
            || !crop.focal_y.is_finite()
            || !crop.zoom.is_finite()
            || crop.zoom <= 0.0
        {
            return Err(RaviaStatus::InvalidPacket);
        }
        if crop.has_source_rect()
            && (!crop.src_x.is_finite()
                || !crop.src_y.is_finite()
                || !crop.src_w.is_finite()
                || !crop.src_h.is_finite()
                || crop.src_x < 0.0
                || crop.src_y < 0.0
                || crop.src_w <= 0.0
                || crop.src_h <= 0.0
                || crop.src_x + crop.src_w > 1.0 + 1e-5
                || crop.src_y + crop.src_h > 1.0 + 1e-5)
        {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(slice)
}

/// Validates and slices `gradients[..count]` and checks every entry's kind, stop count, and params.
///
/// # Safety
/// When `count > 0`, `ptr` must point to `count` valid [`GradientSpec`] entries for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] or [`RaviaStatus::NullPointer`].
pub unsafe fn validate_gradients<'a>(
    ptr: *const GradientSpec,
    count: u32,
) -> Result<&'a [GradientSpec], RaviaStatus> {
    let len = count as usize;
    if len > MAX_GRADIENTS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<GradientSpec>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned `ptr` with `len <= MAX_GRADIENTS` verified above.
    let slice = unsafe { std::slice::from_raw_parts(ptr, len) };
    for grad in slice {
        if (grad.kind != GRADIENT_KIND_LINEAR && grad.kind != GRADIENT_KIND_RADIAL)
            || (grad.stop_count != 2 && grad.stop_count != 3)
            || !grad.param0.is_finite()
            || !grad.param1.is_finite()
            || !grad.param2.is_finite()
            || !grad.param3.is_finite()
        {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(slice)
}

/// Verifies `M5a.2` side-table buffers (`image_crops`, `gradients`) do not overlap `layout_boxes_out`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if any byte range overlaps or wraps.
pub fn validate_m5a2_buffers_disjoint(
    raw: &FramePacket,
    layout_addr: usize,
    layout_bytes: usize,
    image_crop_count: usize,
    gradient_count: usize,
) -> Result<(), RaviaStatus> {
    if image_crop_count > 0 {
        let bytes = image_crop_count
            .checked_mul(size_of::<ImageCrop>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(layout_addr, layout_bytes, raw.image_crops as usize, bytes) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    if gradient_count > 0 {
        let bytes = gradient_count
            .checked_mul(size_of::<GradientSpec>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(layout_addr, layout_bytes, raw.gradients as usize, bytes) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(())
}

/// Validates `M5a.2` fields on a [`NodeExt`] entry (`custom_aspect_ratio`, `image_crop_index`,
/// `gradient_index`) against the active side-table counts.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if flags and side-table indices or aspect ratios disagree.
pub fn validate_node_ext_m5a2(
    ext: &NodeExt,
    image_crop_count: usize,
    gradient_count: usize,
) -> Result<(), RaviaStatus> {
    if (ext.flags & NODE_EXT_FLAG_HAS_CUSTOM_ASPECT_RATIO) != 0
        && (!ext.custom_aspect_ratio.is_finite() || ext.custom_aspect_ratio <= 0.0)
    {
        return Err(RaviaStatus::InvalidPacket);
    }

    let crop_idx = ext.image_crop_index() as usize;
    let has_crop_flag = (ext.flags & NODE_EXT_FLAG_HAS_IMAGE_CROP) != 0;
    if has_crop_flag {
        if crop_idx == 0 || crop_idx > image_crop_count {
            return Err(RaviaStatus::InvalidPacket);
        }
    } else if crop_idx != 0 {
        return Err(RaviaStatus::InvalidPacket);
    }

    let grad_idx = ext.gradient_index() as usize;
    let has_grad_flag = (ext.flags & NODE_EXT_FLAG_HAS_GRADIENT) != 0;
    if has_grad_flag {
        if grad_idx == 0 || grad_idx > gradient_count {
            return Err(RaviaStatus::InvalidPacket);
        }
    } else if grad_idx != 0 {
        return Err(RaviaStatus::InvalidPacket);
    }

    Ok(())
}

const _: () = {
    assert!(size_of::<ImageCrop>() == 32);
    assert!(align_of::<ImageCrop>() == 4);
    assert!(offset_of!(ImageCrop, focal_x) == 0);
    assert!(offset_of!(ImageCrop, focal_y) == 4);
    assert!(offset_of!(ImageCrop, zoom) == 8);
    assert!(offset_of!(ImageCrop, flags) == 12);
    assert!(offset_of!(ImageCrop, src_x) == 16);
    assert!(offset_of!(ImageCrop, src_y) == 20);
    assert!(offset_of!(ImageCrop, src_w) == 24);
    assert!(offset_of!(ImageCrop, src_h) == 28);

    assert!(size_of::<GradientSpec>() == 48);
    assert!(align_of::<GradientSpec>() == 4);
    assert!(offset_of!(GradientSpec, stop0) == 0);
    assert!(offset_of!(GradientSpec, stop1) == 8);
    assert!(offset_of!(GradientSpec, stop2) == 16);
    assert!(offset_of!(GradientSpec, param0) == 24);
    assert!(offset_of!(GradientSpec, param1) == 28);
    assert!(offset_of!(GradientSpec, param2) == 32);
    assert!(offset_of!(GradientSpec, param3) == 36);
    assert!(offset_of!(GradientSpec, kind) == 40);
    assert!(offset_of!(GradientSpec, stop_count) == 41);
    assert!(offset_of!(GradientSpec, stop0_pos_u16) == 42);
    assert!(offset_of!(GradientSpec, stop1_pos_u16) == 44);
    assert!(offset_of!(GradientSpec, stop2_pos_u16) == 46);
};
