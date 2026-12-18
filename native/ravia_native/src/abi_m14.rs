//! `M14` Software Rendering Fallback `#[repr(C)]` ABI types, checked CPU buffer math,
//! adapter-selection report structs, and compile-time layout assertions shared with `Ravia.Gpu`.

use std::mem::{align_of, offset_of, size_of};

use crate::abi::{RaviaStatus, SURFACE_FLAG_ENABLE_EDR};

/// Current C-ABI version reported by [`RaviaNativeRendererCapabilities`].
pub const RENDERER_CAP_ABI_VERSION: u32 = 1;

/// Bitflag in [`RaviaNativeRendererCapabilities::flags`]: built-in CPU renderer is compiled in.
pub const NATIVE_RENDERER_CAP_SOFTWARE_COMPILED: u32 = 1 << 0;

/// Bitflag in [`RaviaNativeRendererCapabilities::flags`]: hardware GPU probing is supported.
pub const NATIVE_RENDERER_CAP_HARDWARE_PROBE_SUPPORTED: u32 = 1 << 1;

/// Bitflag in [`RaviaNativeRendererCapabilities::flags`]: system software GPU adapter probing is supported.
pub const NATIVE_RENDERER_CAP_SYSTEM_SOFTWARE_PROBE_SUPPORTED: u32 = 1 << 2;

/// Bitflag in `RaviaSurfaceDesc::flags`: request a system software GPU adapter (`wgpu` fallback).
pub const SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER: u32 = 1 << 1;

/// Bitflag in `RaviaSurfaceDesc::flags`: reject `wgpu::DeviceType::Cpu` adapters (`HardwareOnly`).
pub const SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER: u32 = 1 << 2;

/// Mask of all recognized `RaviaSurfaceFlags` bits.
pub const SURFACE_FLAGS_VALID_MASK: u32 = SURFACE_FLAG_ENABLE_EDR
    | SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER
    | SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER;

/// Maximum permitted physical width or height in pixels for a CPU framebuffer.
pub const CPU_MAX_DIMENSION: u32 = 16_384;

/// Maximum permitted single CPU framebuffer size in MiB.
pub const CPU_MAX_BUFFER_MIB: u32 = 128;

/// Maximum permitted single CPU framebuffer size in bytes (`128 MiB`).
pub const CPU_MAX_BUFFER_BYTES: u64 = 128 * 1024 * 1024;

/// Default CPU image cache budget in MiB (`48 MiB`).
pub const CPU_DEFAULT_IMAGE_CACHE_MIB: u32 = 48;

/// Default CPU image cache budget in bytes (`48 MiB`).
pub const CPU_DEFAULT_IMAGE_CACHE_BYTES: u64 = 48 * 1024 * 1024;

/// Premultiplied `RGBA8` pixel layout (`tiny-skia` native order).
pub const CPU_PIXEL_FORMAT_RGBA8_PREMUL: u32 = 0;

/// Premultiplied `BGRA8` pixel layout (native Apple `CoreGraphics` / `Quartz` fast path).
pub const CPU_PIXEL_FORMAT_BGRA8_PREMUL: u32 = 1;

/// Straight (unpremultiplied) `RGBA8` pixel layout (PNG / golden-test parity).
pub const CPU_PIXEL_FORMAT_RGBA8_STRAIGHT: u32 = 2;

/// Perceptual sRGB color space (`0`).
pub const CPU_COLOR_SPACE_SRGB: u32 = 0;

/// Renderer backend kind: unknown / uninitialized.
pub const RENDERER_BACKEND_UNKNOWN: u32 = 0;

/// Renderer backend kind: hardware GPU (`wgpu`).
pub const RENDERER_BACKEND_HARDWARE_GPU: u32 = 1;

/// Renderer backend kind: system software GPU adapter (e.g. WARP / Lavapipe via `wgpu`).
pub const RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU: u32 = 2;

/// Renderer backend kind: built-in `tiny-skia` CPU renderer (zero `wgpu` initialization).
pub const RENDERER_BACKEND_BUILT_IN_CPU: u32 = 3;

/// Failure stage: none (succeeded).
pub const FAILURE_STAGE_NONE: u32 = 0;

/// Failure stage: requested mode unsupported on this build or platform.
pub const FAILURE_STAGE_UNSUPPORTED_MODE: u32 = 1;

/// Failure stage: conflicting environment/app renderer policy.
pub const FAILURE_STAGE_ENVIRONMENT_POLICY_CONFLICT: u32 = 2;

/// Failure stage: GPU adapter enumeration failed.
pub const FAILURE_STAGE_ADAPTER_ENUMERATION: u32 = 3;

/// Failure stage: GPU logical device creation failed.
pub const FAILURE_STAGE_DEVICE_CREATION: u32 = 4;

/// Failure stage: OS swapchain surface creation or configuration failed.
pub const FAILURE_STAGE_SURFACE_CREATION: u32 = 5;

/// Failure stage: built-in CPU renderer initialization failed.
pub const FAILURE_STAGE_SOFTWARE_INIT: u32 = 6;

/// Failure stage: OS bitmap presenter initialization failed.
pub const FAILURE_STAGE_PRESENTER_INIT: u32 = 7;

/// Failure stage: every permitted fallback path failed.
pub const FAILURE_STAGE_ALL_BACKENDS_FAILED: u32 = 8;

/// Bitflag in [`RaviaAdapterAttemptInfo::flags`]: attempt succeeded.
pub const ADAPTER_ATTEMPT_FLAG_SUCCEEDED: u32 = 1 << 0;

/// Bitflag in [`RaviaAdapterAttemptInfo::flags`]: adapter was a `wgpu` fallback adapter.
pub const ADAPTER_ATTEMPT_FLAG_FALLBACK_ADAPTER: u32 = 1 << 1;

/// Returns `true` when Ravia's built-in CPU software renderer module is compiled into this binary.
#[must_use]
pub const fn is_software_renderer_compiled() -> bool {
    cfg!(any(
        all(
            feature = "software-renderer",
            not(any(target_os = "ios", target_os = "android"))
        ),
        feature = "mobile-software-renderer"
    ))
}

/// Validates CPU framebuffer dimensions and returns `(stride_bytes, byte_len)` using checked math.
///
/// # Errors
/// - [`RaviaStatus::InvalidArgument`] when `width` or `height` is `0`, exceeds [`CPU_MAX_DIMENSION`],
///   or overflows arithmetic.
/// - [`RaviaStatus::BudgetExceeded`] when valid dimensions exceed [`CPU_MAX_BUFFER_BYTES`] (`128 MiB`).
pub const fn checked_cpu_buffer_bytes(width: u32, height: u32) -> Result<(u32, u64), RaviaStatus> {
    if width == 0 || height == 0 || width > CPU_MAX_DIMENSION || height > CPU_MAX_DIMENSION {
        return Err(RaviaStatus::InvalidArgument);
    }
    let Some(stride) = width.checked_mul(4) else {
        return Err(RaviaStatus::InvalidArgument);
    };
    let Some(total_bytes) = (stride as u64).checked_mul(height as u64) else {
        return Err(RaviaStatus::InvalidArgument);
    };
    if total_bytes > CPU_MAX_BUFFER_BYTES {
        return Err(RaviaStatus::BudgetExceeded);
    }
    Ok((stride, total_bytes))
}

/// Validates [`RaviaSoftwareRendererOptions`] scalar bounds, pixel format, flags, and byte budget.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`] or [`RaviaStatus::BudgetExceeded`].
pub const fn validate_software_renderer_options(
    options: &RaviaSoftwareRendererOptions,
) -> Result<(u32, u64), RaviaStatus> {
    if options.preferred_format > CPU_PIXEL_FORMAT_RGBA8_STRAIGHT || options.flags != 0 {
        return Err(RaviaStatus::InvalidArgument);
    }
    checked_cpu_buffer_bytes(options.width, options.height)
}

/// Validates `RaviaSurfaceDesc::flags` / headless creation flags for unknown or conflicting adapter bits.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`] when unrecognized bits or both
/// [`SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER`] and
/// [`SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER`] are set simultaneously.
pub const fn validate_surface_adapter_flags(flags: u32) -> Result<(), RaviaStatus> {
    if (flags & !SURFACE_FLAGS_VALID_MASK) != 0 {
        return Err(RaviaStatus::InvalidArgument);
    }
    let force_sw = (flags & SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER) != 0;
    let disallow_sw = (flags & SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER) != 0;
    if force_sw && disallow_sw {
        return Err(RaviaStatus::InvalidArgument);
    }
    Ok(())
}

/// Compile-time and runtime capabilities reported by `ravia_renderer_query_capabilities` (`24 B`, align `4`).
#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct RaviaNativeRendererCapabilities {
    /// ABI version (`1`).
    pub abi_version: u32,
    /// Bitflags (`NATIVE_RENDERER_CAP_*`).
    pub flags: u32,
    /// Maximum supported CPU framebuffer width in physical pixels (`16384`).
    pub max_cpu_width: u32,
    /// Maximum supported CPU framebuffer height in physical pixels (`16384`).
    pub max_cpu_height: u32,
    /// Maximum supported single CPU framebuffer allocation in MiB (`128`).
    pub max_cpu_buffer_mib: u32,
    /// Default CPU image cache budget in MiB (`48`).
    pub default_cpu_image_cache_mib: u32,
}

impl RaviaNativeRendererCapabilities {
    /// Builds the current binary's static native renderer capability report.
    #[must_use]
    pub const fn current() -> Self {
        let mut flags = NATIVE_RENDERER_CAP_HARDWARE_PROBE_SUPPORTED
            | NATIVE_RENDERER_CAP_SYSTEM_SOFTWARE_PROBE_SUPPORTED;
        if is_software_renderer_compiled() {
            flags |= NATIVE_RENDERER_CAP_SOFTWARE_COMPILED;
        }
        Self {
            abi_version: RENDERER_CAP_ABI_VERSION,
            flags,
            max_cpu_width: CPU_MAX_DIMENSION,
            max_cpu_height: CPU_MAX_DIMENSION,
            max_cpu_buffer_mib: CPU_MAX_BUFFER_MIB,
            default_cpu_image_cache_mib: CPU_DEFAULT_IMAGE_CACHE_MIB,
        }
    }
}

/// Creation options for `ravia_software_create` (`24 B`, align `8`).
#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct RaviaSoftwareRendererOptions {
    /// Initial physical width in pixels (`1..=16384`).
    pub width: u32,
    /// Initial physical height in pixels (`1..=16384`).
    pub height: u32,
    /// Preferred CPU pixel layout (`CPU_PIXEL_FORMAT_*`).
    pub preferred_format: u32,
    /// Reserved flags (must be `0`).
    pub flags: u32,
    /// Maximum CPU image cache budget in bytes (`0` selects default `48 MiB`).
    pub max_image_cache_bytes: u64,
}

/// Borrowed read-only view over a native CPU renderer's pixel buffer (`40 B`, align `8`).
#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct RaviaCpuPixelBufferView {
    /// Pointer to the first byte of the pixel buffer (valid until `ravia_software_release_pixels`).
    pub data_ptr: *const u8,
    /// Total valid byte length (`>= (height as usize) * (stride_bytes as usize)`).
    pub byte_length: usize,
    /// Physical framebuffer width in pixels.
    pub width: u32,
    /// Physical framebuffer height in pixels.
    pub height: u32,
    /// Row pitch in bytes (`>= width * 4`, 4-byte aligned).
    pub stride_bytes: u32,
    /// Pixel byte order and alpha convention (`CPU_PIXEL_FORMAT_*`).
    pub pixel_format: u32,
    /// Color space (`CPU_COLOR_SPACE_SRGB`).
    pub color_space: u32,
    /// Monotonic rendered frame generation (`>= 1` after first render).
    pub generation: u32,
}

/// Per-attempt GPU adapter/device creation telemetry (`32 B`, align `4`).
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct RaviaAdapterAttemptInfo {
    /// Zero-based attempt index within the bounded startup budget.
    pub attempt_index: u32,
    /// Backend class attempted (`RENDERER_BACKEND_*`).
    pub backend_kind: u32,
    /// Failure stage (`FAILURE_STAGE_NONE` when succeeded).
    pub failure_stage: u32,
    /// Structured [`RaviaStatus`] numeric code.
    pub status: u32,
    /// `wgpu::DeviceType` code (`0=Other`, `1=IntegratedGpu`, `2=DiscreteGpu`, `3=VirtualGpu`, `4=Cpu`).
    pub wgpu_device_type: u32,
    /// Adapter PCI vendor ID (`0` when unavailable).
    pub vendor_id: u32,
    /// Adapter PCI device ID (`0` when unavailable).
    pub device_id: u32,
    /// Attempt flags (`ADAPTER_ATTEMPT_FLAG_*`).
    pub flags: u32,
}

/// Summary report returned by `ravia_{surface,headless}_create_with_report` (`24 B`, align `4`).
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct RaviaGpuSelectionReport {
    /// Selected backend class (`RENDERER_BACKEND_*`).
    pub selected_backend_kind: u32,
    /// Terminal failure stage (`FAILURE_STAGE_NONE` on success).
    pub failure_stage: u32,
    /// Number of [`RaviaAdapterAttemptInfo`] records written to the caller buffer.
    pub attempt_count: u32,
    /// Selected `wgpu::DeviceType` code (`0` on failure).
    pub selected_wgpu_device_type: u32,
    /// Selected adapter vendor ID (`0` on failure).
    pub selected_vendor_id: u32,
    /// Selected adapter device ID (`0` on failure).
    pub selected_device_id: u32,
}

// Compile-time C-ABI layout parity assertions matching `src/Ravia.Gpu/SoftwareRendererContracts.cs`.
const _: () = {
    assert!(size_of::<RaviaNativeRendererCapabilities>() == 24);
    assert!(align_of::<RaviaNativeRendererCapabilities>() == 4);
    assert!(offset_of!(RaviaNativeRendererCapabilities, abi_version) == 0);
    assert!(offset_of!(RaviaNativeRendererCapabilities, flags) == 4);
    assert!(offset_of!(RaviaNativeRendererCapabilities, max_cpu_width) == 8);
    assert!(offset_of!(RaviaNativeRendererCapabilities, max_cpu_height) == 12);
    assert!(offset_of!(RaviaNativeRendererCapabilities, max_cpu_buffer_mib) == 16);
    assert!(offset_of!(RaviaNativeRendererCapabilities, default_cpu_image_cache_mib) == 20);

    assert!(size_of::<RaviaSoftwareRendererOptions>() == 24);
    assert!(align_of::<RaviaSoftwareRendererOptions>() == 8);
    assert!(offset_of!(RaviaSoftwareRendererOptions, width) == 0);
    assert!(offset_of!(RaviaSoftwareRendererOptions, height) == 4);
    assert!(offset_of!(RaviaSoftwareRendererOptions, preferred_format) == 8);
    assert!(offset_of!(RaviaSoftwareRendererOptions, flags) == 12);
    assert!(offset_of!(RaviaSoftwareRendererOptions, max_image_cache_bytes) == 16);

    assert!(size_of::<RaviaCpuPixelBufferView>() == 40);
    assert!(align_of::<RaviaCpuPixelBufferView>() == 8);
    assert!(offset_of!(RaviaCpuPixelBufferView, data_ptr) == 0);
    assert!(offset_of!(RaviaCpuPixelBufferView, byte_length) == 8);
    assert!(offset_of!(RaviaCpuPixelBufferView, width) == 16);
    assert!(offset_of!(RaviaCpuPixelBufferView, height) == 20);
    assert!(offset_of!(RaviaCpuPixelBufferView, stride_bytes) == 24);
    assert!(offset_of!(RaviaCpuPixelBufferView, pixel_format) == 28);
    assert!(offset_of!(RaviaCpuPixelBufferView, color_space) == 32);
    assert!(offset_of!(RaviaCpuPixelBufferView, generation) == 36);

    assert!(size_of::<RaviaAdapterAttemptInfo>() == 32);
    assert!(align_of::<RaviaAdapterAttemptInfo>() == 4);
    assert!(offset_of!(RaviaAdapterAttemptInfo, attempt_index) == 0);
    assert!(offset_of!(RaviaAdapterAttemptInfo, backend_kind) == 4);
    assert!(offset_of!(RaviaAdapterAttemptInfo, failure_stage) == 8);
    assert!(offset_of!(RaviaAdapterAttemptInfo, status) == 12);
    assert!(offset_of!(RaviaAdapterAttemptInfo, wgpu_device_type) == 16);
    assert!(offset_of!(RaviaAdapterAttemptInfo, vendor_id) == 20);
    assert!(offset_of!(RaviaAdapterAttemptInfo, device_id) == 24);
    assert!(offset_of!(RaviaAdapterAttemptInfo, flags) == 28);

    assert!(size_of::<RaviaGpuSelectionReport>() == 24);
    assert!(align_of::<RaviaGpuSelectionReport>() == 4);
    assert!(offset_of!(RaviaGpuSelectionReport, selected_backend_kind) == 0);
    assert!(offset_of!(RaviaGpuSelectionReport, failure_stage) == 4);
    assert!(offset_of!(RaviaGpuSelectionReport, attempt_count) == 8);
    assert!(offset_of!(RaviaGpuSelectionReport, selected_wgpu_device_type) == 12);
    assert!(offset_of!(RaviaGpuSelectionReport, selected_vendor_id) == 16);
    assert!(offset_of!(RaviaGpuSelectionReport, selected_device_id) == 20);
};
