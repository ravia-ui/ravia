//! Exact `#[repr(C)]` ABI structs, enum discriminants, and compile-time layout parity assertions
//! for `M3a` `<GpuViewport>` offscreen textures, custom WGSL pipelines, and batched draw passes.

use std::mem::{align_of, offset_of, size_of};

/// Viewport depth format: color-only (`Rgba8Unorm`).
pub const VIEWPORT_DEPTH_NONE: u32 = 0;

/// Viewport depth format: `Depth24Plus` depth attachment alongside `Rgba8Unorm`.
pub const VIEWPORT_DEPTH_24_PLUS: u32 = 1;

/// Viewport option bitflag: offscreen color texture contains premultiplied alpha.
pub const VIEWPORT_FLAG_PREMULTIPLIED_ALPHA: u32 = 1 << 0;

/// Viewport option bitflag: invert vertical texture sampling (`v0 = 1.0, v1 = 0.0`).
pub const VIEWPORT_FLAG_FLIP_Y: u32 = 1 << 1;

/// Viewport option bitflag: backing texture is supplied externally.
///
/// Used with `import_apple_iosurface` or `upload_rgba8`, so `resize_viewport` records target
/// dimensions without pre-allocating a `RENDER_ATTACHMENT` texture.
pub const VIEWPORT_FLAG_EXTERNAL_BACKING: u32 = 1 << 2;

/// Viewport option bitflag: composite the backing texture at 1:1 physical pixels centered inside
/// the viewport rect (cropping when smaller, centering without stretching when larger).
pub const VIEWPORT_FLAG_PIXEL_CENTERED: u32 = 1 << 3;

/// Vertex attribute format discriminants (`GpuVertexFormat`).
pub const VERTEX_FORMAT_FLOAT32: u32 = 0;
/// Two 32-bit floats (`vec2<f32>`).
pub const VERTEX_FORMAT_FLOAT32X2: u32 = 1;
/// Three 32-bit floats (`vec3<f32>`).
pub const VERTEX_FORMAT_FLOAT32X3: u32 = 2;
/// Four 32-bit floats (`vec4<f32>`).
pub const VERTEX_FORMAT_FLOAT32X4: u32 = 3;
/// Single 32-bit unsigned integer (`u32`).
pub const VERTEX_FORMAT_UINT32: u32 = 4;
/// Two 32-bit unsigned integers (`vec2<u32>`).
pub const VERTEX_FORMAT_UINT32X2: u32 = 5;
/// Four 32-bit unsigned integers (`vec4<u32>`).
pub const VERTEX_FORMAT_UINT32X4: u32 = 6;
/// Four normalized unsigned bytes (`vec4<f32>` in shader).
pub const VERTEX_FORMAT_UNORM8X4: u32 = 7;

/// Primitive topology: triangle list.
pub const TOPOLOGY_TRIANGLE_LIST: u32 = 0;
/// Primitive topology: triangle strip.
pub const TOPOLOGY_TRIANGLE_STRIP: u32 = 1;
/// Primitive topology: line list.
pub const TOPOLOGY_LINE_LIST: u32 = 2;
/// Primitive topology: line strip.
pub const TOPOLOGY_LINE_STRIP: u32 = 3;
/// Primitive topology: point list.
pub const TOPOLOGY_POINT_LIST: u32 = 4;

/// Face culling disabled.
pub const CULL_MODE_NONE: u32 = 0;
/// Cull front-facing triangles.
pub const CULL_MODE_FRONT: u32 = 1;
/// Cull back-facing triangles.
pub const CULL_MODE_BACK: u32 = 2;

/// Blend mode: replace destination pixels.
pub const BLEND_MODE_REPLACE: u32 = 0;
/// Blend mode: straight alpha blending (`src_alpha`, `1 - src_alpha`).
pub const BLEND_MODE_ALPHA: u32 = 1;
/// Blend mode: premultiplied alpha blending (`one`, `1 - src_alpha`).
pub const BLEND_MODE_PREMULTIPLIED_ALPHA: u32 = 2;
/// Blend mode: additive blending (`src_alpha`, `one`).
pub const BLEND_MODE_ADDITIVE: u32 = 3;

/// Depth test disabled (for color-only viewports).
pub const DEPTH_MODE_NONE: u32 = 0;
/// Depth compare `Less`, depth write enabled (for `Depth24Plus` viewports).
pub const DEPTH_MODE_LESS_WRITE: u32 = 1;
/// Depth compare `LessEqual`, depth write enabled (for `Depth24Plus` viewports).
pub const DEPTH_MODE_LESS_EQUAL_WRITE: u32 = 2;
/// Depth compare `Less`, depth write disabled (for `Depth24Plus` viewports).
pub const DEPTH_MODE_LESS_READ_ONLY: u32 = 3;
/// Depth compare `Always`, depth write disabled (fullscreen backgrounds inside `Depth24Plus` viewports).
pub const DEPTH_MODE_ALWAYS_NO_WRITE: u32 = 4;

/// GPU buffer usage bitflags: vertex buffer (`VERTEX | COPY_DST`).
pub const GPU_BUFFER_USAGE_VERTEX: u32 = 1;
/// GPU buffer usage bitflags: index buffer (`INDEX | COPY_DST`).
pub const GPU_BUFFER_USAGE_INDEX: u32 = 2;
/// GPU buffer usage bitflags: compute/shader storage buffer (`STORAGE | COPY_DST`).
pub const GPU_BUFFER_USAGE_STORAGE: u32 = 4;
/// GPU buffer usage bitflags: uniform buffer (`UNIFORM | COPY_DST`).
pub const GPU_BUFFER_USAGE_UNIFORM: u32 = 8;
/// GPU buffer usage bitflags: copy source (`COPY_SRC`).
pub const GPU_BUFFER_USAGE_COPY_SRC: u32 = 16;
/// GPU buffer usage bitflags: copy destination (`COPY_DST`).
pub const GPU_BUFFER_USAGE_COPY_DST: u32 = 32;
/// Valid bitmask for `GPU_BUFFER_USAGE_*` combinations.
pub const GPU_BUFFER_USAGE_VALID_MASK: u32 = 0x3F;
/// Maximum storage buffers bound in a single WGSL compute dispatch (`@binding(1..=4)`).
pub const MAX_COMPUTE_STORAGE_BUFFERS: u32 = 4;
/// Valid bitmask for [`RaviaGpuComputePipelineDesc::storage_buffer_read_only_mask`].
pub const COMPUTE_READ_ONLY_VALID_MASK: u32 = 0x0F;

/// Index buffer element format: 16-bit unsigned integer (`u16`).
pub const INDEX_FORMAT_UINT16: u32 = 0;
/// Index buffer element format: 32-bit unsigned integer (`u32`).
pub const INDEX_FORMAT_UINT32: u32 = 1;

/// Color attachment load op: clear to pass clear color.
pub const LOAD_OP_CLEAR: u32 = 0;
/// Color attachment load op: preserve existing offscreen pixels.
pub const LOAD_OP_LOAD: u32 = 1;

/// Depth attachment load op: clear to `clear_depth`.
pub const DEPTH_LOAD_OP_CLEAR: u32 = 0;
/// Depth attachment load op: preserve existing depth values.
pub const DEPTH_LOAD_OP_LOAD: u32 = 1;
/// Depth attachment load op: no depth attachment (color-only viewport).
pub const DEPTH_LOAD_OP_NONE: u32 = 2;

/// Generation-tagged native `<GpuViewport>` handle (`8` bytes, align `4`) packed into
/// [`crate::abi::ElementNode::text_utf8_offset`] (`id`) and `text_utf8_length` (`generation`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq, Hash, Ord, PartialOrd)]
pub struct RaviaViewportHandle {
    /// Non-zero slot identifier (`0` = none).
    pub id: u32,
    /// Monotonic generation tag preventing stale-handle aliasing across destroys.
    pub generation: u32,
}

impl RaviaViewportHandle {
    /// Sentinel empty handle denoting no offscreen viewport target.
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

/// Generation-tagged custom WGSL render pipeline handle (`8` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq, Hash, Ord, PartialOrd)]
pub struct RaviaGpuPipelineHandle {
    /// Non-zero slot identifier (`0` = none).
    pub id: u32,
    /// Monotonic generation tag preventing stale-handle aliasing.
    pub generation: u32,
}

impl RaviaGpuPipelineHandle {
    /// Sentinel empty pipeline handle.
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

/// Generation-tagged GPU vertex/index buffer handle (`8` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq, Hash, Ord, PartialOrd)]
pub struct RaviaGpuBufferHandle {
    /// Non-zero slot identifier (`0` = none).
    pub id: u32,
    /// Monotonic generation tag preventing stale-handle aliasing.
    pub generation: u32,
}

impl RaviaGpuBufferHandle {
    /// Sentinel empty buffer handle.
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

/// Offscreen viewport target configuration (`16` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaViewportOptions {
    /// Depth attachment format (`0` = None, `1` = `Depth24Plus`).
    pub depth_format: u32,
    /// MSAA sample count: `0` or `1` => single-sample, `4` => 4× MSAA color (+ depth) attachments
    /// resolved into the composited single-sample texture. Not combinable with
    /// [`VIEWPORT_FLAG_EXTERNAL_BACKING`].
    pub sample_count: u32,
    /// Bitflags ([`VIEWPORT_FLAG_PREMULTIPLIED_ALPHA`], [`VIEWPORT_FLAG_FLIP_Y`]).
    pub flags: u32,
    /// Reserved alignment padding (must be `0`).
    pub reserved: u32,
}

/// Native producer kind: detach any producer from the viewport.
pub const PRODUCER_KIND_NONE: u32 = 0;
/// Native producer kind: built-in producer clearing color (and depth) to [`RaviaNativeProducerArgs::clear`].
pub const PRODUCER_KIND_CLEAR: u32 = 1;
/// Native producer kind: `ravia_three` renderer referenced by [`RaviaNativeProducerArgs::handle`]
/// (requires a native build with `--features three`).
pub const PRODUCER_KIND_THREE: u32 = 2;

/// Arguments for attaching a native viewport producer (`32` bytes, align `8`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq)]
pub struct RaviaNativeProducerArgs {
    /// Linear RGBA clear color used by [`PRODUCER_KIND_CLEAR`] (must be finite).
    pub clear: [f32; 4],
    /// Opaque renderer pointer for [`PRODUCER_KIND_THREE`]; must be `0` for every other kind.
    pub handle: u64,
    /// Reserved flags (must be `0`).
    pub flags: u32,
    /// Reserved alignment padding (must be `0`).
    pub reserved: u32,
}

/// Telemetry returned by viewport registry queries (`32` bytes, align `8`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaViewportStats {
    /// Total resident GPU offscreen viewport texture bytes (color + optional depth).
    pub resident_bytes: u64,
    /// Configured viewport VRAM byte budget (`MaxViewportBytes`).
    pub budget_bytes: u64,
    /// Number of live logical viewport handles currently registered.
    pub active_viewport_count: u32,
    /// Number of viewports currently backed by allocated offscreen GPU textures.
    pub allocated_texture_count: u32,
    /// Number of live compiled custom WGSL render pipelines.
    pub pipeline_count: u32,
    /// Number of live persistent GPU vertex/index buffers.
    pub buffer_count: u32,
}

/// Single vertex buffer attribute descriptor (`16` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaVertexAttrDesc {
    /// Attribute format discriminant (`0..=7`).
    pub format: u32,
    /// Byte offset within the vertex struct.
    pub offset: u32,
    /// WGSL `@location(N)` index.
    pub shader_location: u32,
    /// Reserved alignment padding (must be `0`).
    pub reserved: u32,
}

/// Custom WGSL render pipeline descriptor (`72` bytes, align `8`, zero padding).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct RaviaGpuPipelineDesc {
    /// UTF-8 WGSL shader module source bytes.
    pub wgsl_utf8: *const u8,
    /// UTF-8 vertex shader entry point name.
    pub vertex_entry_utf8: *const u8,
    /// UTF-8 fragment shader entry point name.
    pub fragment_entry_utf8: *const u8,
    /// Optional array of vertex attribute descriptors (null when `vertex_attr_count == 0`).
    pub vertex_attrs: *const RaviaVertexAttrDesc,
    /// Byte length of `wgsl_utf8`.
    pub wgsl_len: u32,
    /// Byte length of `vertex_entry_utf8`.
    pub vertex_entry_len: u32,
    /// Byte length of `fragment_entry_utf8`.
    pub fragment_entry_len: u32,
    /// Number of entries in `vertex_attrs`.
    pub vertex_attr_count: u32,
    /// Vertex stride in bytes (`0` when `vertex_attr_count == 0`).
    pub vertex_stride: u32,
    /// Primitive topology discriminant (`0..=4`).
    pub topology: u32,
    /// Face cull mode discriminant (`0..=2`).
    pub cull_mode: u32,
    /// Color blend mode discriminant (`0..=3`).
    pub blend_mode: u32,
    /// Depth test/write mode discriminant (`0..=4`).
    pub depth_mode: u32,
    /// `@group(0) @binding(0)` uniform buffer size in bytes (`0` = no uniform binding; `<= 16384`).
    pub uniform_binding_size: u32,
    /// MSAA sample count the pipeline renders with (`0` or `1` => `1`, or `4`); must equal the
    /// sample count of every viewport it draws into.
    pub sample_count: u32,
    /// Reserved alignment padding (must be `0`).
    pub reserved: u32,
}

/// Batched offscreen render-pass draw command (`72` bytes, align `4`, zero padding).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaGpuDrawCmd {
    /// Compiled custom WGSL pipeline handle.
    pub pipeline: RaviaGpuPipelineHandle,
    /// Optional vertex buffer handle (`NONE` for vertex-less procedural draws).
    pub vertex_buffer: RaviaGpuBufferHandle,
    /// Optional index buffer handle (`NONE` for non-indexed `draw`, valid for `draw_indexed`).
    pub index_buffer: RaviaGpuBufferHandle,
    /// Byte offset into `RaviaViewportPassDesc::inline_uniform_bytes`.
    pub uniform_offset: u32,
    /// Byte length of inline uniform data (`0` when pipeline has no uniform binding).
    pub uniform_len: u32,
    /// Number of vertices (non-indexed) or indices (indexed) to draw.
    pub vertex_or_index_count: u32,
    /// Number of instances to draw (`>= 1`).
    pub instance_count: u32,
    /// First vertex or first index offset.
    pub first_vertex_or_index: u32,
    /// First instance index.
    pub first_instance: u32,
    /// Signed base vertex offset applied to indexed draws.
    pub base_vertex: i32,
    /// Index buffer format (`0` = `Uint16`, `1` = `Uint32`).
    pub index_format: u32,
    /// Optional scissor rectangle X in physical pixels.
    pub scissor_x: u32,
    /// Optional scissor rectangle Y in physical pixels.
    pub scissor_y: u32,
    /// Optional scissor rectangle width (`0` = full viewport).
    pub scissor_w: u32,
    /// Optional scissor rectangle height (`0` = full viewport).
    pub scissor_h: u32,
}

/// Zero-GC offscreen viewport render-pass submission descriptor (`56` bytes, align `8`, zero padding).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct RaviaViewportPassDesc {
    /// Pointer to contiguous `RaviaGpuDrawCmd[command_count]` (may be null when `command_count == 0`).
    pub commands: *const RaviaGpuDrawCmd,
    /// Pointer to contiguous inline uniform staging bytes (may be null when `inline_uniform_len == 0`).
    pub inline_uniform_bytes: *const u8,
    /// Number of draw commands to execute in this pass.
    pub command_count: u32,
    /// Total byte length of `inline_uniform_bytes`.
    pub inline_uniform_len: u32,
    /// Clear color red channel (`0.0..=1.0`, perceptual sRGB).
    pub clear_r: f32,
    /// Clear color green channel (`0.0..=1.0`, perceptual sRGB).
    pub clear_g: f32,
    /// Clear color blue channel (`0.0..=1.0`, perceptual sRGB).
    pub clear_b: f32,
    /// Clear color alpha channel (`0.0..=1.0`).
    pub clear_a: f32,
    /// Clear depth value (`0.0..=1.0`, typically `1.0`).
    pub clear_depth: f32,
    /// Color attachment load operation (`0` = Clear, `1` = Load).
    pub load_op: u32,
    /// Depth attachment load operation (`0` = Clear, `1` = Load, `2` = None).
    pub depth_load_op: u32,
    /// Reserved alignment padding (must be `0`).
    pub reserved: u32,
}

/// Generation-tagged custom WGSL compute pipeline handle (`8` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq, Hash, Ord, PartialOrd)]
pub struct RaviaGpuComputePipelineHandle {
    /// Non-zero slot identifier (`0` = none).
    pub id: u32,
    /// Monotonic generation tag preventing stale-handle aliasing.
    pub generation: u32,
}

impl RaviaGpuComputePipelineHandle {
    /// Sentinel empty compute pipeline handle.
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

/// Custom WGSL compute pipeline descriptor (`40` bytes, align `8`, zero padding).
///
/// Fixed `@group(0)` binding layout:
/// - `@binding(0)`: optional `var<uniform>` buffer (present iff `uniform_binding_size > 0`).
/// - `@binding(1..=storage_buffer_count)`: `var<storage, read|read_write>` buffers where bit `i`
///   of `storage_buffer_read_only_mask` marks `@binding(i + 1)` read-only (`1`) vs read-write (`0`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct RaviaGpuComputePipelineDesc {
    /// UTF-8 WGSL compute shader source bytes (offset `0`).
    pub wgsl_utf8: *const u8,
    /// UTF-8 compute entry point function name (offset `8`).
    pub entry_utf8: *const u8,
    /// Byte length of `wgsl_utf8` (offset `16`).
    pub wgsl_len: u32,
    /// Byte length of `entry_utf8` (offset `20`).
    pub entry_len: u32,
    /// Number of `@group(0) @binding(1..=N)` storage buffer bindings (`0..=4`, offset `24`).
    pub storage_buffer_count: u32,
    /// Per-binding read-only bitmask (bit `i` = `@binding(i + 1)` read-only, bits `4..31` must be `0`, offset `28`).
    pub storage_buffer_read_only_mask: u32,
    /// `@group(0) @binding(0)` uniform buffer size in bytes (`0` = no uniform binding; `<= 16384`, offset `32`).
    pub uniform_binding_size: u32,
    /// Reserved alignment padding (must be `0`, offset `36`).
    pub reserved: u32,
}

/// Zero-GC WGSL compute dispatch command (`64` bytes, align `4`, zero padding).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaGpuComputeDispatchCmd {
    /// Compiled custom WGSL compute pipeline handle (offset `0`).
    pub pipeline: RaviaGpuComputePipelineHandle,
    /// Storage buffer bound at `@group(0) @binding(1)` (offset `8`).
    pub storage_buffer0: RaviaGpuBufferHandle,
    /// Storage buffer bound at `@group(0) @binding(2)` (offset `16`).
    pub storage_buffer1: RaviaGpuBufferHandle,
    /// Storage buffer bound at `@group(0) @binding(3)` (offset `24`).
    pub storage_buffer2: RaviaGpuBufferHandle,
    /// Storage buffer bound at `@group(0) @binding(4)` (offset `32`).
    pub storage_buffer3: RaviaGpuBufferHandle,
    /// Active storage buffer count (`0..=4`, offset `40`).
    pub storage_buffer_count: u32,
    /// Byte offset into the inline uniform staging slice (offset `44`).
    pub uniform_offset: u32,
    /// Byte length of inline uniform data (`0` when no uniform binding, offset `48`).
    pub uniform_len: u32,
    /// Number of X workgroups to dispatch (offset `52`).
    pub workgroups_x: u32,
    /// Number of Y workgroups to dispatch (offset `56`).
    pub workgroups_y: u32,
    /// Number of Z workgroups to dispatch (offset `60`).
    pub workgroups_z: u32,
}

// Compile-time ABI parity assertions matching C# `[StructLayout(LayoutKind.Sequential)]` on 64-bit targets.
const _: () = {
    assert!(size_of::<RaviaViewportHandle>() == 8);
    assert!(align_of::<RaviaViewportHandle>() == 4);
    assert!(offset_of!(RaviaViewportHandle, id) == 0);
    assert!(offset_of!(RaviaViewportHandle, generation) == 4);

    assert!(size_of::<RaviaGpuPipelineHandle>() == 8);
    assert!(align_of::<RaviaGpuPipelineHandle>() == 4);
    assert!(offset_of!(RaviaGpuPipelineHandle, id) == 0);
    assert!(offset_of!(RaviaGpuPipelineHandle, generation) == 4);

    assert!(size_of::<RaviaGpuBufferHandle>() == 8);
    assert!(align_of::<RaviaGpuBufferHandle>() == 4);
    assert!(offset_of!(RaviaGpuBufferHandle, id) == 0);
    assert!(offset_of!(RaviaGpuBufferHandle, generation) == 4);

    assert!(size_of::<RaviaViewportOptions>() == 16);
    assert!(align_of::<RaviaViewportOptions>() == 4);
    assert!(offset_of!(RaviaViewportOptions, depth_format) == 0);
    assert!(offset_of!(RaviaViewportOptions, sample_count) == 4);
    assert!(offset_of!(RaviaViewportOptions, flags) == 8);
    assert!(offset_of!(RaviaViewportOptions, reserved) == 12);

    assert!(size_of::<RaviaViewportStats>() == 32);
    assert!(align_of::<RaviaViewportStats>() == 8);
    assert!(offset_of!(RaviaViewportStats, resident_bytes) == 0);
    assert!(offset_of!(RaviaViewportStats, budget_bytes) == 8);
    assert!(offset_of!(RaviaViewportStats, active_viewport_count) == 16);
    assert!(offset_of!(RaviaViewportStats, allocated_texture_count) == 20);
    assert!(offset_of!(RaviaViewportStats, pipeline_count) == 24);
    assert!(offset_of!(RaviaViewportStats, buffer_count) == 28);

    assert!(size_of::<RaviaVertexAttrDesc>() == 16);
    assert!(align_of::<RaviaVertexAttrDesc>() == 4);
    assert!(offset_of!(RaviaVertexAttrDesc, format) == 0);
    assert!(offset_of!(RaviaVertexAttrDesc, offset) == 4);
    assert!(offset_of!(RaviaVertexAttrDesc, shader_location) == 8);
    assert!(offset_of!(RaviaVertexAttrDesc, reserved) == 12);

    assert!(size_of::<RaviaGpuPipelineDesc>() == 80);
    assert!(align_of::<RaviaGpuPipelineDesc>() == 8);
    assert!(offset_of!(RaviaGpuPipelineDesc, wgsl_utf8) == 0);
    assert!(offset_of!(RaviaGpuPipelineDesc, vertex_entry_utf8) == 8);
    assert!(offset_of!(RaviaGpuPipelineDesc, fragment_entry_utf8) == 16);
    assert!(offset_of!(RaviaGpuPipelineDesc, vertex_attrs) == 24);
    assert!(offset_of!(RaviaGpuPipelineDesc, wgsl_len) == 32);
    assert!(offset_of!(RaviaGpuPipelineDesc, vertex_entry_len) == 36);
    assert!(offset_of!(RaviaGpuPipelineDesc, fragment_entry_len) == 40);
    assert!(offset_of!(RaviaGpuPipelineDesc, vertex_attr_count) == 44);
    assert!(offset_of!(RaviaGpuPipelineDesc, vertex_stride) == 48);
    assert!(offset_of!(RaviaGpuPipelineDesc, topology) == 52);
    assert!(offset_of!(RaviaGpuPipelineDesc, cull_mode) == 56);
    assert!(offset_of!(RaviaGpuPipelineDesc, blend_mode) == 60);
    assert!(offset_of!(RaviaGpuPipelineDesc, depth_mode) == 64);
    assert!(offset_of!(RaviaGpuPipelineDesc, uniform_binding_size) == 68);
    assert!(offset_of!(RaviaGpuPipelineDesc, sample_count) == 72);
    assert!(offset_of!(RaviaGpuPipelineDesc, reserved) == 76);

    assert!(size_of::<RaviaNativeProducerArgs>() == 32);
    assert!(align_of::<RaviaNativeProducerArgs>() == 8);
    assert!(offset_of!(RaviaNativeProducerArgs, clear) == 0);
    assert!(offset_of!(RaviaNativeProducerArgs, handle) == 16);
    assert!(offset_of!(RaviaNativeProducerArgs, flags) == 24);
    assert!(offset_of!(RaviaNativeProducerArgs, reserved) == 28);

    assert!(size_of::<RaviaGpuDrawCmd>() == 72);
    assert!(align_of::<RaviaGpuDrawCmd>() == 4);
    assert!(offset_of!(RaviaGpuDrawCmd, pipeline) == 0);
    assert!(offset_of!(RaviaGpuDrawCmd, vertex_buffer) == 8);
    assert!(offset_of!(RaviaGpuDrawCmd, index_buffer) == 16);
    assert!(offset_of!(RaviaGpuDrawCmd, uniform_offset) == 24);
    assert!(offset_of!(RaviaGpuDrawCmd, uniform_len) == 28);
    assert!(offset_of!(RaviaGpuDrawCmd, vertex_or_index_count) == 32);
    assert!(offset_of!(RaviaGpuDrawCmd, instance_count) == 36);
    assert!(offset_of!(RaviaGpuDrawCmd, first_vertex_or_index) == 40);
    assert!(offset_of!(RaviaGpuDrawCmd, first_instance) == 44);
    assert!(offset_of!(RaviaGpuDrawCmd, base_vertex) == 48);
    assert!(offset_of!(RaviaGpuDrawCmd, index_format) == 52);
    assert!(offset_of!(RaviaGpuDrawCmd, scissor_x) == 56);
    assert!(offset_of!(RaviaGpuDrawCmd, scissor_y) == 60);
    assert!(offset_of!(RaviaGpuDrawCmd, scissor_w) == 64);
    assert!(offset_of!(RaviaGpuDrawCmd, scissor_h) == 68);

    assert!(size_of::<RaviaViewportPassDesc>() == 56);
    assert!(align_of::<RaviaViewportPassDesc>() == 8);
    assert!(offset_of!(RaviaViewportPassDesc, commands) == 0);
    assert!(offset_of!(RaviaViewportPassDesc, inline_uniform_bytes) == 8);
    assert!(offset_of!(RaviaViewportPassDesc, command_count) == 16);
    assert!(offset_of!(RaviaViewportPassDesc, inline_uniform_len) == 20);
    assert!(offset_of!(RaviaViewportPassDesc, clear_r) == 24);
    assert!(offset_of!(RaviaViewportPassDesc, clear_g) == 28);
    assert!(offset_of!(RaviaViewportPassDesc, clear_b) == 32);
    assert!(offset_of!(RaviaViewportPassDesc, clear_a) == 36);
    assert!(offset_of!(RaviaViewportPassDesc, clear_depth) == 40);
    assert!(offset_of!(RaviaViewportPassDesc, load_op) == 44);
    assert!(offset_of!(RaviaViewportPassDesc, depth_load_op) == 48);
    assert!(offset_of!(RaviaViewportPassDesc, reserved) == 52);

    assert!(size_of::<RaviaGpuComputePipelineHandle>() == 8);
    assert!(align_of::<RaviaGpuComputePipelineHandle>() == 4);
    assert!(offset_of!(RaviaGpuComputePipelineHandle, id) == 0);
    assert!(offset_of!(RaviaGpuComputePipelineHandle, generation) == 4);

    assert!(size_of::<RaviaGpuComputePipelineDesc>() == 40);
    assert!(align_of::<RaviaGpuComputePipelineDesc>() == 8);
    assert!(offset_of!(RaviaGpuComputePipelineDesc, wgsl_utf8) == 0);
    assert!(offset_of!(RaviaGpuComputePipelineDesc, entry_utf8) == 8);
    assert!(offset_of!(RaviaGpuComputePipelineDesc, wgsl_len) == 16);
    assert!(offset_of!(RaviaGpuComputePipelineDesc, entry_len) == 20);
    assert!(offset_of!(RaviaGpuComputePipelineDesc, storage_buffer_count) == 24);
    assert!(offset_of!(RaviaGpuComputePipelineDesc, storage_buffer_read_only_mask) == 28);
    assert!(offset_of!(RaviaGpuComputePipelineDesc, uniform_binding_size) == 32);
    assert!(offset_of!(RaviaGpuComputePipelineDesc, reserved) == 36);

    assert!(size_of::<RaviaGpuComputeDispatchCmd>() == 64);
    assert!(align_of::<RaviaGpuComputeDispatchCmd>() == 4);
    assert!(offset_of!(RaviaGpuComputeDispatchCmd, pipeline) == 0);
    assert!(offset_of!(RaviaGpuComputeDispatchCmd, storage_buffer0) == 8);
    assert!(offset_of!(RaviaGpuComputeDispatchCmd, storage_buffer1) == 16);
    assert!(offset_of!(RaviaGpuComputeDispatchCmd, storage_buffer2) == 24);
    assert!(offset_of!(RaviaGpuComputeDispatchCmd, storage_buffer3) == 32);
    assert!(offset_of!(RaviaGpuComputeDispatchCmd, storage_buffer_count) == 40);
    assert!(offset_of!(RaviaGpuComputeDispatchCmd, uniform_offset) == 44);
    assert!(offset_of!(RaviaGpuComputeDispatchCmd, uniform_len) == 48);
    assert!(offset_of!(RaviaGpuComputeDispatchCmd, workgroups_x) == 52);
    assert!(offset_of!(RaviaGpuComputeDispatchCmd, workgroups_y) == 56);
    assert!(offset_of!(RaviaGpuComputeDispatchCmd, workgroups_z) == 60);
};
