// Ported from three.js r186 (src/renderers/common/Geometries.js `getWireframeIndex`,
// src/renderers/common/RenderObject.js `getDrawParameters`), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

//! Geometry/material slots, whole-attribute uploads, wireframe indices and releases (plan B7).

use crate::abi::{
    RaviaThreeMaterialRecord, RaviaThreeRelease, RaviaThreeUpload, ATTR_COLOR, ATTR_INDEX,
    ATTR_NORMAL, ATTR_POSITION, ATTR_UV, ATTR_UV1, COMPONENT_F32, COMPONENT_U16, COMPONENT_U32,
    DEPTH_PACKING_BASIC, DRAW_COUNT_ALL, MATERIAL_DEPTH, MATERIAL_MATCAP,
    MATERIAL_PARAMS_RESERVED_FROM, MATERIAL_PARAMS_USED, MAT_DEPTH_TEST, MAT_DEPTH_WRITE,
    MAT_FLAT_SHADING, MAT_FOG, MAT_SDF, MAT_TEXT_COLOR, MAT_TRANSPARENT, MAT_VERTEX_COLORS,
    MAT_VISIBLE, MAT_WIREFRAME, RELEASE_GEOMETRY, RELEASE_MATERIAL, SIDE_DOUBLE,
};

/// Highest slot id + 1 accepted for geometries and materials.
pub const MAX_SLOTS: u32 = 1 << 20;

/// One uploaded vertex attribute.
pub struct VertexAttr {
    pub buffer: wgpu::Buffer,
    pub count: u32,
    pub item_size: u32,
    pub version: u32,
}

/// The uploaded index (plus a CPU copy, the source of the lazily built wireframe index).
pub struct IndexAttr {
    pub buffer: wgpu::Buffer,
    pub count: u32,
    pub format: wgpu::IndexFormat,
    pub version: u32,
    cpu: Vec<u32>,
}

/// Line-list index over `a,b,b,c,c,a` per triangle (r186 `getWireframeIndex`).
pub struct WireIndex {
    pub buffer: wgpu::Buffer,
    pub format: wgpu::IndexFormat,
    /// `index.version` (indexed) or `position.version` (non-indexed) it was built from.
    source_version: u32,
    source_indexed: bool,
}

/// A resident geometry slot.
#[derive(Default)]
pub struct Geometry {
    pub position: Option<VertexAttr>,
    pub normal: Option<VertexAttr>,
    pub uv: Option<VertexAttr>,
    /// Second UV channel (`uv1`, plan F2b D5).
    pub uv1: Option<VertexAttr>,
    pub color: Option<VertexAttr>,
    pub index: Option<IndexAttr>,
    pub wire: Option<WireIndex>,
    /// Attributes (bit `1 << ATTR_*`) whose last upload exceeded `max_buffer_size`: their buffer
    /// was dropped and the geometry is not drawn until a smaller upload of each replaces it (or
    /// the slot is released).
    rejected: u8,
    /// `(source_version, source_indexed)` of a wireframe index that exceeded `max_buffer_size`
    /// (not rebuilt, nor counted again, until its source changes).
    wire_rejected: Option<(u32, bool)>,
}

/// Decoded material record.
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct Material {
    pub kind: u32,
    pub side: u32,
    pub flags: u32,
    pub color: [f32; 4],
    pub alpha_test: f32,
    /// `MeshDepthMaterial` packing (three.js `DepthPacking`); `0` for other kinds.
    pub depth_packing: u32,
    /// Lit parameters copied into `DrawUniform.pad` (plan m10b §6.2, floats 0–27).
    pub params: [f32; MATERIAL_PARAMS_USED],
}

impl Material {
    pub const fn transparent(&self) -> bool {
        self.flags & MAT_TRANSPARENT != 0
    }
    pub const fn depth_test(&self) -> bool {
        self.flags & MAT_DEPTH_TEST != 0
    }
    pub const fn depth_write(&self) -> bool {
        self.flags & MAT_DEPTH_WRITE != 0
    }
    pub const fn wireframe(&self) -> bool {
        self.flags & MAT_WIREFRAME != 0
    }
    pub const fn vertex_colors(&self) -> bool {
        self.flags & MAT_VERTEX_COLORS != 0
    }
    pub const fn flat_shading(&self) -> bool {
        self.flags & MAT_FLAT_SHADING != 0
    }
    /// `material.fog`: scene fog applies to this material.
    pub const fn fog(&self) -> bool {
        self.flags & MAT_FOG != 0
    }
    /// `visible` and renderable: `MeshDepthMaterial` renders only `BasicDepthPacking` (plan Q3);
    /// other packings are skipped (C# logs once).
    pub const fn drawable(&self) -> bool {
        self.flags & MAT_VISIBLE != 0
            && (self.kind != MATERIAL_DEPTH || self.depth_packing == DEPTH_PACKING_BASIC)
    }
    /// r186: a transparent `DoubleSide` material draws a back pass then a front pass. 3D text is flat: one pass.
    pub const fn double_pass(&self) -> bool {
        self.transparent()
            && self.side == SIDE_DOUBLE
            && self.flags & (MAT_SDF | MAT_TEXT_COLOR) == 0
    }
    /// `params.z` of the draw: 1 opaque, 0 transparent, -1 distance text, -2 colour text.
    pub const fn blend_mode(&self) -> f32 {
        if self.flags & MAT_SDF != 0 {
            -1.0
        } else if self.flags & MAT_TEXT_COLOR != 0 {
            -2.0
        } else if self.transparent() {
            0.0
        } else {
            1.0
        }
    }
}

/// Resolved vertex/index range of one draw (r186 `getDrawParameters`).
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub struct DrawRange {
    pub first: u32,
    pub count: u32,
}

/// Geometry and material tables of one renderer.
#[derive(Default)]
pub struct Resources {
    geometries: Vec<Option<Geometry>>,
    materials: Vec<Option<Material>>,
    geometry_count: u32,
    material_count: u32,
    /// Reused padding buffer for uploads whose length is not a multiple of 4.
    scratch: Vec<u8>,
}

impl Resources {
    pub const fn geometry_count(&self) -> u32 {
        self.geometry_count
    }

    pub const fn material_count(&self) -> u32 {
        self.material_count
    }

    pub fn geometry(&self, slot: u32) -> Option<&Geometry> {
        self.geometries.get(slot as usize)?.as_ref()
    }

    pub fn material(&self, slot: u32) -> Option<&Material> {
        self.materials.get(slot as usize)?.as_ref()
    }

    /// Drops every GPU object (device change / reset). Materials are CPU-only and survive.
    pub fn drop_gpu(&mut self) {
        self.geometries.clear();
        self.geometry_count = 0;
    }

    /// Applies one material record. Returns `false` (error) for invalid records; a record whose
    /// `params` are non-finite or use floats 25–35 also clears its slot (plan m10b §6.2).
    pub fn apply_material(&mut self, rec: &RaviaThreeMaterialRecord) -> bool {
        let params = rec.params.as_flattened();
        let params_ok = params.iter().all(|v| v.is_finite())
            && params[MATERIAL_PARAMS_RESERVED_FROM..]
                .iter()
                .all(|v| *v == 0.0);
        if !params_ok {
            if let Some(slot) = self.materials.get_mut(rec.slot as usize) {
                if slot.take().is_some() {
                    self.material_count -= 1;
                }
            }
            return false;
        }
        let valid = rec.slot < MAX_SLOTS
            && rec.kind <= MATERIAL_MATCAP
            && rec.side <= SIDE_DOUBLE
            && rec.reserved == 0
            && rec.color.iter().all(|c| c.is_finite())
            && rec.alpha_test.is_finite();
        if !valid {
            return false;
        }
        let slot = rec.slot as usize;
        if slot >= self.materials.len() {
            self.materials.resize_with(slot + 1, || None);
        }
        if self.materials[slot].is_none() {
            self.material_count += 1;
        }
        self.materials[slot] = Some(Material {
            kind: rec.kind,
            side: rec.side,
            flags: rec.flags,
            color: rec.color,
            alpha_test: rec.alpha_test,
            depth_packing: if rec.kind == MATERIAL_DEPTH {
                rec.depth_packing
            } else {
                0
            },
            params: params[..MATERIAL_PARAMS_USED]
                .try_into()
                .unwrap_or([0.0; MATERIAL_PARAMS_USED]),
        });
        true
    }

    /// Applies one release. Returns `false` (error) for an unknown kind or out-of-range slot;
    /// releasing an empty slot is a no-op.
    pub fn apply_release(&mut self, rel: RaviaThreeRelease) -> bool {
        if rel.slot >= MAX_SLOTS {
            return false;
        }
        let slot = rel.slot as usize;
        match rel.kind {
            RELEASE_GEOMETRY => {
                if let Some(entry) = self.geometries.get_mut(slot) {
                    if entry.take().is_some() {
                        self.geometry_count -= 1;
                    }
                }
                true
            }
            RELEASE_MATERIAL => {
                if let Some(entry) = self.materials.get_mut(slot) {
                    if entry.take().is_some() {
                        self.material_count -= 1;
                    }
                }
                true
            }
            _ => false,
        }
    }

    /// Uploads one whole attribute with `queue.write_buffer`. Returns `false` (error) when the
    /// record is invalid (layout, length, slot) or its data pointer is null.
    pub fn upload(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        rec: &RaviaThreeUpload,
        data: Option<&[u8]>,
    ) -> bool {
        let Some(component_size) = validate_upload(rec) else {
            return false;
        };
        let Some(data) = data else {
            return false;
        };
        let expected = u64::from(rec.count) * u64::from(rec.item_size) * component_size;
        if expected != rec.byte_len || data.len() as u64 != expected {
            return false;
        }
        let slot = rec.geometry as usize;
        if slot >= self.geometries.len() {
            self.geometries.resize_with(slot + 1, || None);
        }
        if self.geometries[slot].is_none() {
            self.geometries[slot] = Some(Geometry::default());
            self.geometry_count += 1;
        }
        let Some(geometry) = self.geometries[slot].as_mut() else {
            return false;
        };
        let bit = 1u8 << rec.attribute;
        if !fits_buffer(expected, device.limits().max_buffer_size) {
            // Creating the buffer would raise an uncaptured validation error (wgpu's default
            // handler panics): reject the upload and stop drawing the geometry instead.
            geometry.rejected |= bit;
            match rec.attribute {
                ATTR_POSITION => geometry.position = None,
                ATTR_NORMAL => geometry.normal = None,
                ATTR_UV => geometry.uv = None,
                ATTR_UV1 => geometry.uv1 = None,
                ATTR_INDEX => geometry.index = None,
                _ => geometry.color = None,
            }
            return false;
        }
        geometry.rejected &= !bit;
        let bytes = padded(&mut self.scratch, data);
        if rec.attribute == ATTR_INDEX {
            let format = if rec.component == COMPONENT_U16 {
                wgpu::IndexFormat::Uint16
            } else {
                wgpu::IndexFormat::Uint32
            };
            let buffer = ensure_buffer(
                device,
                geometry.index.take().map(|i| i.buffer),
                bytes.len() as u64,
                wgpu::BufferUsages::INDEX,
            );
            queue.write_buffer(&buffer, 0, bytes);
            let mut cpu = Vec::with_capacity(rec.count as usize);
            if format == wgpu::IndexFormat::Uint16 {
                cpu.extend(
                    data.chunks_exact(2)
                        .map(|c| u32::from(u16::from_le_bytes([c[0], c[1]]))),
                );
            } else {
                cpu.extend(
                    data.chunks_exact(4)
                        .map(|c| u32::from_le_bytes([c[0], c[1], c[2], c[3]])),
                );
            }
            geometry.index = Some(IndexAttr {
                buffer,
                count: rec.count,
                format,
                version: rec.version,
                cpu,
            });
            return true;
        }
        let target = match rec.attribute {
            ATTR_POSITION => &mut geometry.position,
            ATTR_NORMAL => &mut geometry.normal,
            ATTR_UV => &mut geometry.uv,
            ATTR_UV1 => &mut geometry.uv1,
            _ => &mut geometry.color,
        };
        let buffer = ensure_buffer(
            device,
            target.take().map(|a| a.buffer),
            bytes.len() as u64,
            wgpu::BufferUsages::VERTEX,
        );
        queue.write_buffer(&buffer, 0, bytes);
        *target = Some(VertexAttr {
            buffer,
            count: rec.count,
            item_size: rec.item_size,
            version: rec.version,
        });
        true
    }

    /// Builds (or rebuilds when its source version changed) the wireframe index of `slot`.
    /// Returns the number of new errors: `1` when the index would exceed `max_buffer_size` (it is
    /// not built and the wireframe draw is skipped; counted once per source version), else `0`.
    pub fn ensure_wire(&mut self, device: &wgpu::Device, queue: &wgpu::Queue, slot: u32) -> u32 {
        let Some(Some(geometry)) = self.geometries.get_mut(slot as usize) else {
            return 0;
        };
        let Some(position) = geometry.position.as_ref() else {
            return 0;
        };
        let (source_version, source_indexed) = geometry
            .index
            .as_ref()
            .map_or((position.version, false), |i| (i.version, true));
        if let Some(wire) = &geometry.wire {
            if wire.source_version == source_version && wire.source_indexed == source_indexed {
                return 0;
            }
        }
        if geometry.wire_rejected == Some((source_version, source_indexed)) {
            return 0;
        }
        let use_u32 = position.count >= 65535;
        let count = wireframe_count(geometry.index.as_ref().map(|i| i.count), position.count);
        let wire_bytes = u64::from(count) * if use_u32 { 4 } else { 2 };
        if !fits_buffer(wire_bytes, device.limits().max_buffer_size) {
            geometry.wire = None;
            geometry.wire_rejected = Some((source_version, source_indexed));
            return 1;
        }
        geometry.wire_rejected = None;
        let indices = wireframe_indices(
            geometry.index.as_ref().map(|i| i.cpu.as_slice()),
            position.count,
        );
        let bytes: Vec<u8> = if use_u32 {
            indices.iter().flat_map(|i| i.to_le_bytes()).collect()
        } else {
            indices
                .iter()
                .flat_map(|&i| (i as u16).to_le_bytes())
                .collect()
        };
        let bytes = padded(&mut self.scratch, &bytes);
        let buffer = ensure_buffer(
            device,
            geometry.wire.take().map(|w| w.buffer),
            bytes.len() as u64,
            wgpu::BufferUsages::INDEX,
        );
        queue.write_buffer(&buffer, 0, bytes);
        geometry.wire = Some(WireIndex {
            buffer,
            format: if use_u32 {
                wgpu::IndexFormat::Uint32
            } else {
                wgpu::IndexFormat::Uint16
            },
            source_version,
            source_indexed,
        });
        0
    }
}

impl Geometry {
    /// Whether the geometry can be drawn: it has a position attribute and no attribute upload
    /// was rejected for exceeding `max_buffer_size`.
    pub const fn drawable(&self) -> bool {
        self.position.is_some() && self.rejected == 0
    }

    /// r186 `getDrawParameters` for one draw: `wireframe` uses the wireframe index (range × 2).
    /// Returns `None` when the range starts past the end (an invalid range) or nothing is
    /// drawable (no position attribute).
    pub fn draw_range(&self, start: u32, count: u32, wireframe: bool) -> Option<DrawRange> {
        let position = self.position.as_ref()?;
        let item_count = if wireframe {
            u64::from(wireframe_count(
                self.index.as_ref().map(|i| i.count),
                position.count,
            ))
        } else {
            self.index
                .as_ref()
                .map_or_else(|| u64::from(position.count), |i| u64::from(i.count))
        };
        let factor = if wireframe { 2 } else { 1 };
        let first = u64::from(start) * factor;
        let last = if count == DRAW_COUNT_ALL {
            item_count
        } else {
            ((u64::from(start) + u64::from(count)) * factor).min(item_count)
        };
        if first > item_count || last < first {
            return None;
        }
        Some(DrawRange {
            first: first as u32,
            count: (last - first) as u32,
        })
    }
}

/// Number of wireframe indices r186 produces for an index of `index_count` or, non-indexed,
/// `position_count` vertices.
#[must_use]
pub const fn wireframe_count(index_count: Option<u32>, position_count: u32) -> u32 {
    match index_count {
        Some(n) => n.div_ceil(3) * 6,
        None => {
            if position_count < 2 {
                0
            } else {
                // `for (i = 0; i < count - 1; i += 3)`
                (position_count - 1).div_ceil(3) * 6
            }
        }
    }
}

/// r186 `getWireframeIndex`: `a,b,b,c,c,a` per triangle, no dedup.
#[must_use]
pub fn wireframe_indices(index: Option<&[u32]>, position_count: u32) -> Vec<u32> {
    let mut out =
        Vec::with_capacity(wireframe_count(index.map(|i| i.len() as u32), position_count) as usize);
    if let Some(index) = index {
        let mut i = 0;
        while i < index.len() {
            // r186 reads `array[i + 1]`/`array[i + 2]` (undefined → 0 past the end).
            let a = index[i];
            let b = index.get(i + 1).copied().unwrap_or(0);
            let c = index.get(i + 2).copied().unwrap_or(0);
            out.extend_from_slice(&[a, b, b, c, c, a]);
            i += 3;
        }
    } else if position_count >= 2 {
        let mut i = 0;
        while i < position_count - 1 {
            out.extend_from_slice(&[i, i + 1, i + 1, i + 2, i + 2, i]);
            i += 3;
        }
    }
    out
}

/// Validates an upload's layout; returns the component size in bytes.
fn validate_upload(rec: &RaviaThreeUpload) -> Option<u64> {
    if rec.geometry >= MAX_SLOTS {
        return None;
    }
    let component_size = match rec.component {
        COMPONENT_F32 | COMPONENT_U32 => 4,
        COMPONENT_U16 => 2,
        _ => return None,
    };
    let ok = match rec.attribute {
        ATTR_POSITION | ATTR_NORMAL => rec.component == COMPONENT_F32 && rec.item_size == 3,
        ATTR_UV | ATTR_UV1 => rec.component == COMPONENT_F32 && rec.item_size == 2,
        ATTR_COLOR => rec.component == COMPONENT_F32 && matches!(rec.item_size, 3 | 4),
        ATTR_INDEX => rec.component != COMPONENT_F32 && rec.item_size == 1,
        _ => false,
    };
    ok.then_some(component_size)
}

/// Whether a buffer holding `byte_len` bytes (padded to `wgpu::COPY_BUFFER_ALIGNMENT`, at least
/// one alignment unit, like `ensure_buffer`) fits the device's `max_buffer_size`.
#[must_use]
pub const fn fits_buffer(byte_len: u64, max_buffer_size: u64) -> bool {
    let align = wgpu::COPY_BUFFER_ALIGNMENT;
    let padded = if byte_len < align {
        align
    } else {
        match byte_len.checked_next_multiple_of(align) {
            Some(v) => v,
            None => return false,
        }
    };
    padded <= max_buffer_size
}

/// Returns `data`, or a copy padded with zeros to a multiple of `wgpu::COPY_BUFFER_ALIGNMENT`.
fn padded<'a>(scratch: &'a mut Vec<u8>, data: &'a [u8]) -> &'a [u8] {
    let align = wgpu::COPY_BUFFER_ALIGNMENT as usize;
    if data.len().is_multiple_of(align) {
        return data;
    }
    scratch.clear();
    scratch.extend_from_slice(data);
    scratch.resize(data.len().next_multiple_of(align), 0);
    scratch
}

/// Reuses `old` when it holds at least `size` bytes, else creates a new buffer.
fn ensure_buffer(
    device: &wgpu::Device,
    old: Option<wgpu::Buffer>,
    size: u64,
    usage: wgpu::BufferUsages,
) -> wgpu::Buffer {
    let size = size.max(wgpu::COPY_BUFFER_ALIGNMENT);
    if let Some(buffer) = old {
        if buffer.size() >= size {
            return buffer;
        }
    }
    device.create_buffer(&wgpu::BufferDescriptor {
        label: Some("ravia_three_geometry"),
        size,
        usage: usage | wgpu::BufferUsages::COPY_DST,
        mapped_at_creation: false,
    })
}
