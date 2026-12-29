//! Exact `#[repr(C)]` ABI structs, enum discriminants, and compile-time layout parity assertions
//! for `M3b` `<Video>` single-pass YUV (`NV12`/`P010`) playback and `<NativeHost>` underlays.

use std::ffi::c_void;
use std::mem::{align_of, offset_of, size_of};

/// Video pixel format: 8-bit semi-planar `NV12` (`R8Unorm` Y + `Rg8Unorm` interleaved UV).
pub const VIDEO_PIXEL_FORMAT_NV12: u32 = 0;

/// Video pixel format: 10-bit semi-planar `P010` (`R16Unorm` Y + `Rg16Unorm` interleaved UV, upper 10 bits).
pub const VIDEO_PIXEL_FORMAT_P010: u32 = 1;

/// Video color space: auto-detect from `CoreVideo` attachments (Apple) or resolution heuristic (CPU).
pub const VIDEO_COLOR_SPACE_AUTO: u32 = 0;

/// Video color space: ITU-R BT.601 (SD).
pub const VIDEO_COLOR_SPACE_BT601: u32 = 1;

/// Video color space: ITU-R BT.709 (HD).
pub const VIDEO_COLOR_SPACE_BT709: u32 = 2;

/// Video color space: ITU-R BT.2020 (UHD / HDR).
pub const VIDEO_COLOR_SPACE_BT2020: u32 = 3;

/// Video color range: auto-detect from pixel format (`'420v'`/`'x420'` → Limited, `'420f'`/`'xf20'` → Full).
pub const VIDEO_COLOR_RANGE_AUTO: u32 = 0;

/// Video color range: studio / limited range (`16..235` Y, `16..240` UV).
pub const VIDEO_COLOR_RANGE_LIMITED: u32 = 1;

/// Video color range: full range (`0..255`).
pub const VIDEO_COLOR_RANGE_FULL: u32 = 2;

/// Video transfer function: auto-detect from `CoreVideo` attachments (defaults to SDR).
pub const VIDEO_TRANSFER_AUTO: u32 = 0;

/// Video transfer function: standard dynamic range (Rec.709 / perceptual sRGB).
pub const VIDEO_TRANSFER_SDR: u32 = 1;

/// Video transfer function: HDR10 Perceptual Quantizer (SMPTE ST 2084).
pub const VIDEO_TRANSFER_PQ_HDR10: u32 = 2;

/// Video transfer function: Hybrid Log-Gamma (ITU-R BT.2100 HLG).
pub const VIDEO_TRANSFER_HLG: u32 = 3;

/// Video frame bitflag: invert vertical texture sampling (`v0 = 1.0, v1 = 0.0`).
pub const VIDEO_FRAME_FLAG_FLIP_Y: u32 = 1 << 0;

/// Generation-tagged native `<Video>` handle (`8` bytes, align `4`) packed into
/// [`crate::abi::ElementNode::text_utf8_offset`] (`id`) and `text_utf8_length` (`generation`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq, Hash, Ord, PartialOrd)]
pub struct RaviaVideoHandle {
    /// Non-zero slot identifier (`0` = none).
    pub id: u32,
    /// Monotonic generation tag preventing stale-handle aliasing across destroys.
    pub generation: u32,
}

impl RaviaVideoHandle {
    /// Sentinel empty handle denoting no active video surface.
    pub const NONE: Self = Self {
        id: 0,
        generation: 0,
    };

    /// Returns `true` when both `id` and `generation` are non-zero.
    #[must_use]
    pub const fn is_valid(self) -> bool {
        self.id != 0 && self.generation != 0
    }
}

/// Blittable metadata describing a decoded YUV video frame (`32` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaVideoFrameMeta {
    /// Coded display width in pixels (must be non-zero and even for 4:2:0 chroma).
    pub width: u32,
    /// Coded display height in pixels (must be non-zero and even for 4:2:0 chroma).
    pub height: u32,
    /// Pixel layout (`0` = `NV12`, `1` = `P010`).
    pub pixel_format: u32,
    /// Color matrix (`0` = Auto, `1` = BT.601, `2` = BT.709, `3` = BT.2020).
    pub color_space: u32,
    /// Quantization range (`0` = Auto, `1` = Limited, `2` = Full).
    pub color_range: u32,
    /// Electro-optical transfer (`0` = Auto, `1` = SDR, `2` = PQ HDR10, `3` = HLG).
    pub transfer_fn: u32,
    /// Orientation bitflags ([`VIDEO_FRAME_FLAG_FLIP_Y`]).
    pub flags: u32,
    /// Reserved alignment padding (always `0`).
    pub reserved: u32,
}

/// Blittable descriptor for submitting semi-planar CPU/direct-buffer YUV frames (`64` bytes, align `8`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct RaviaVideoYuvPlanesDesc {
    /// Frame dimensions, pixel format, and color-space metadata (`32` bytes).
    pub meta: RaviaVideoFrameMeta,
    /// Pointer to luma (Y) plane bytes.
    pub y_ptr: *const u8,
    /// Pointer to interleaved chroma (UV) plane bytes.
    pub uv_ptr: *const u8,
    /// Row stride of the Y plane in bytes.
    pub y_stride_bytes: u32,
    /// Row stride of the UV plane in bytes.
    pub uv_stride_bytes: u32,
    /// Total readable byte length of `y_ptr`.
    pub y_byte_len: u32,
    /// Total readable byte length of `uv_ptr`.
    pub uv_byte_len: u32,
}

/// Blittable telemetry returned by native video registry queries (`32` bytes, align `8`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaVideoStats {
    /// Total resident GPU video texture bytes accounted against `budget_bytes`.
    pub resident_bytes: u64,
    /// Configured video VRAM byte budget (`MaxVideoBytes`).
    pub budget_bytes: u64,
    /// Number of currently registered logical video handles.
    pub active_video_count: u32,
    /// Number of video handles currently holding a resident GPU frame.
    pub resident_frame_count: u32,
    /// Monotonic count of zero-copy hardware imports (e.g., `CVMetalTextureCache`).
    pub zero_copy_import_count: u32,
    /// `1` when the GPU device supports native `R16Unorm` / `Rg16Unorm` (`P010`), `0` otherwise.
    pub supports_16bit_norm: u32,
}

/// Opaque native platform buffer handle alias (`CVPixelBufferRef` on Apple, `AHardwareBuffer*` on Android).
pub type RaviaNativeVideoBufferPtr = *const c_void;

// Compile-time 64-bit ABI layout parity assertions against C# `[StructLayout(LayoutKind.Sequential)]`.
const _: () = {
    assert!(size_of::<RaviaVideoHandle>() == 8);
    assert!(align_of::<RaviaVideoHandle>() == 4);
    assert!(offset_of!(RaviaVideoHandle, id) == 0);
    assert!(offset_of!(RaviaVideoHandle, generation) == 4);

    assert!(size_of::<RaviaVideoFrameMeta>() == 32);
    assert!(align_of::<RaviaVideoFrameMeta>() == 4);
    assert!(offset_of!(RaviaVideoFrameMeta, width) == 0);
    assert!(offset_of!(RaviaVideoFrameMeta, height) == 4);
    assert!(offset_of!(RaviaVideoFrameMeta, pixel_format) == 8);
    assert!(offset_of!(RaviaVideoFrameMeta, color_space) == 12);
    assert!(offset_of!(RaviaVideoFrameMeta, color_range) == 16);
    assert!(offset_of!(RaviaVideoFrameMeta, transfer_fn) == 20);
    assert!(offset_of!(RaviaVideoFrameMeta, flags) == 24);
    assert!(offset_of!(RaviaVideoFrameMeta, reserved) == 28);

    assert!(size_of::<RaviaVideoYuvPlanesDesc>() == 64);
    assert!(align_of::<RaviaVideoYuvPlanesDesc>() == 8);
    assert!(offset_of!(RaviaVideoYuvPlanesDesc, meta) == 0);
    assert!(offset_of!(RaviaVideoYuvPlanesDesc, y_ptr) == 32);
    assert!(offset_of!(RaviaVideoYuvPlanesDesc, uv_ptr) == 40);
    assert!(offset_of!(RaviaVideoYuvPlanesDesc, y_stride_bytes) == 48);
    assert!(offset_of!(RaviaVideoYuvPlanesDesc, uv_stride_bytes) == 52);
    assert!(offset_of!(RaviaVideoYuvPlanesDesc, y_byte_len) == 56);
    assert!(offset_of!(RaviaVideoYuvPlanesDesc, uv_byte_len) == 60);

    assert!(size_of::<RaviaVideoStats>() == 32);
    assert!(align_of::<RaviaVideoStats>() == 8);
    assert!(offset_of!(RaviaVideoStats, resident_bytes) == 0);
    assert!(offset_of!(RaviaVideoStats, budget_bytes) == 8);
    assert!(offset_of!(RaviaVideoStats, active_video_count) == 16);
    assert!(offset_of!(RaviaVideoStats, resident_frame_count) == 20);
    assert!(offset_of!(RaviaVideoStats, zero_copy_import_count) == 24);
    assert!(offset_of!(RaviaVideoStats, supports_16bit_norm) == 28);
};
