//! Per-frame GPU uniform side-table (`@group(0) @binding(7)`).
//!
//! Fits inside the `16,384 B` downlevel UBO limit (`16,320 B`), holding deduplicated analytical
//! gradients (`255 × 48 B`) and sheared/flipped 2×2 affine matrices (`255 × 16 B`). Performs `0`
//! GPU buffer uploads on frames with neither gradients nor sheared/flipped transforms.

use std::mem::{align_of, offset_of, size_of};

use ravia_frame::abi_m5a2::{GradientSpec, GRADIENT_KIND_LINEAR, GRADIENT_KIND_RADIAL};

/// Maximum unique GPU gradients per frame (`1..=255` stored in `PrimitiveInstance.packed_colors[0][24..31]`).
pub const MAX_GPU_GRADIENTS: usize = 255;

/// Maximum unique sheared/flipped 2×2 affine matrices per frame (`1..=255` stored in `packed_colors[3][16..30]` with bit 31 = `1`).
pub const MAX_GPU_AFFINES: usize = 255;

/// WGSL-aligned (`align(16)`, `size(48)`) gradient uniform entry (`3 × vec4`).
///
/// Stores [`ravia_frame::abi::ColorToken`] palette indices and literal/alpha-scale words directly so
/// Light/Dark `ThemePalette` switches resolve live in `primitives.wgsl` in `O(1)` with `0` rebuilds.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct GpuGradientEntry {
    /// `[pal0 | (pal1 << 8) | (pal2 << 16) | (kind << 24) | (stop_count << 28), lit0, lit1, lit2]`.
    pub packed_stops: [u32; 4],
    /// Linear: `[dir_x, dir_y, 0.0, 0.0]`; Radial: `[center_x, center_y, radius_x, radius_y]`.
    pub geom: [f32; 4],
    /// Normalized stop positions `[pos0, pos1, pos2, 0.0]`.
    pub positions: [f32; 4],
}

impl GpuGradientEntry {
    /// Packs a validated [`GradientSpec`] into a WGSL-ready [`Self`].
    #[must_use]
    pub fn from_spec(spec: &GradientSpec) -> Self {
        let pal0 = spec.stop0.gpu_palette_tag() & 0xFF;
        let pal1 = spec.stop1.gpu_palette_tag() & 0xFF;
        let pal2 = spec.stop2.gpu_palette_tag() & 0xFF;
        let kind = u32::from(spec.kind) & 0x0F;
        let stops = u32::from(spec.stop_count) & 0x0F;
        let meta = pal0 | (pal1 << 8) | (pal2 << 16) | (kind << 24) | (stops << 28);

        let geom = if spec.kind == GRADIENT_KIND_LINEAR {
            // CSS angle convention: 0 rad = to-top `(0, -1)`, pi/2 = to-right `(1, 0)`, pi = to-bottom `(0, 1)`.
            let (sin_a, cos_a) = spec.param0.sin_cos();
            [sin_a, -cos_a, 0.0, 0.0]
        } else if spec.kind == GRADIENT_KIND_RADIAL {
            [
                spec.param0,
                spec.param1,
                spec.param2.max(0.0),
                spec.param3.max(0.0),
            ]
        } else {
            [0.0; 4]
        };

        let [p0, p1, p2] = spec.stop_positions();
        Self {
            packed_stops: [
                meta,
                spec.stop0.literal_rgba8,
                spec.stop1.literal_rgba8,
                spec.stop2.literal_rgba8,
            ],
            geom,
            positions: [p0, p1, p2, 0.0],
        }
    }

    #[inline]
    fn bit_eq(&self, other: &Self) -> bool {
        self.packed_stops == other.packed_stops
            && self.geom[0].to_bits() == other.geom[0].to_bits()
            && self.geom[1].to_bits() == other.geom[1].to_bits()
            && self.geom[2].to_bits() == other.geom[2].to_bits()
            && self.geom[3].to_bits() == other.geom[3].to_bits()
            && self.positions[0].to_bits() == other.positions[0].to_bits()
            && self.positions[1].to_bits() == other.positions[1].to_bits()
            && self.positions[2].to_bits() == other.positions[2].to_bits()
    }
}

/// Complete `@group(0) @binding(7)` uniform buffer layout (`16,320 B <= 16,384 B` downlevel UBO limit).
#[repr(C)]
#[derive(Copy, Clone, Debug, bytemuck::Pod, bytemuck::Zeroable)]
pub struct FrameExtrasUniform {
    pub gradients: [GpuGradientEntry; MAX_GPU_GRADIENTS],
    pub affines: [[f32; 4]; MAX_GPU_AFFINES],
}

impl Default for FrameExtrasUniform {
    fn default() -> Self {
        Self {
            gradients: [GpuGradientEntry::default(); MAX_GPU_GRADIENTS],
            affines: [[1.0, 0.0, 0.0, 1.0]; MAX_GPU_AFFINES],
        }
    }
}

const _: () = {
    assert!(size_of::<GpuGradientEntry>() == 48);
    assert!(align_of::<GpuGradientEntry>() == 4);
    assert!(size_of::<FrameExtrasUniform>() == 16_320);
    assert!(size_of::<FrameExtrasUniform>() <= 16_384);
    assert!(offset_of!(FrameExtrasUniform, gradients) == 0);
    assert!(offset_of!(FrameExtrasUniform, affines) == 12_240);
};

/// Reusable per-frame deduplicating CPU+GPU side-table for gradients and sheared/flipped affines.
pub(super) struct FrameExtrasTable {
    buffer: wgpu::Buffer,
    gradients: Vec<GpuGradientEntry>,
    affines: Vec<[f32; 4]>,
}

impl FrameExtrasTable {
    #[must_use]
    pub fn new(device: &wgpu::Device) -> Self {
        let buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia_frame_extras_ubo"),
            size: size_of::<FrameExtrasUniform>() as wgpu::BufferAddress,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        Self {
            buffer,
            gradients: Vec::with_capacity(16),
            affines: Vec::with_capacity(8),
        }
    }

    #[must_use]
    pub const fn buffer(&self) -> &wgpu::Buffer {
        &self.buffer
    }

    /// Resets per-frame deduplication lists in `O(1)` without freeing heap capacity.
    pub fn clear(&mut self) {
        self.gradients.clear();
        self.affines.clear();
    }

    /// Deduplicates `spec` and returns a 1-based gradient slot (`1..=255`), or `0` if capacity is full.
    pub fn push_gradient(&mut self, spec: &GradientSpec) -> u32 {
        let entry = GpuGradientEntry::from_spec(spec);
        for (i, existing) in self.gradients.iter().enumerate() {
            if existing.bit_eq(&entry) {
                return (i as u32) + 1;
            }
        }
        if self.gradients.len() >= MAX_GPU_GRADIENTS {
            return 0;
        }
        self.gradients.push(entry);
        self.gradients.len() as u32
    }

    /// Deduplicates a sheared/flipped 2×2 affine matrix `[a, b, c, d]` and returns a 1-based slot
    /// (`1..=255`), or `0` if capacity is full (caller falls back to nearest orthogonal `rot_u15`).
    pub fn push_affine(&mut self, matrix: [f32; 4]) -> u32 {
        for (i, existing) in self.affines.iter().enumerate() {
            if existing[0].to_bits() == matrix[0].to_bits()
                && existing[1].to_bits() == matrix[1].to_bits()
                && existing[2].to_bits() == matrix[2].to_bits()
                && existing[3].to_bits() == matrix[3].to_bits()
            {
                return (i as u32) + 1;
            }
        }
        if self.affines.len() >= MAX_GPU_AFFINES {
            return 0;
        }
        self.affines.push(matrix);
        self.affines.len() as u32
    }

    /// Uploads only the active non-empty gradient and affine prefixes to the GPU UBO (`0 B` when unused).
    pub fn upload(&self, queue: &wgpu::Queue) {
        if !self.gradients.is_empty() {
            queue.write_buffer(&self.buffer, 0, bytemuck::cast_slice(&self.gradients));
        }
        if !self.affines.is_empty() {
            let offset = offset_of!(FrameExtrasUniform, affines) as wgpu::BufferAddress;
            queue.write_buffer(&self.buffer, offset, bytemuck::cast_slice(&self.affines));
        }
    }
}
