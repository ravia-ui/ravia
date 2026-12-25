// Ported from three.js r186 (src/nodes/accessors/MaterialNode.js and src/materials/nodes/*NodeMaterial.js:
// which maps each material kind samples; src/renderers/common/Sampler.js / Bindings.js: re-binding
// when a texture or its sampler state changes), MIT License, Copyright © 2010-2026 three.js authors.
// See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

//! Group 2 of the Basic and lit pipelines (plan F2b D2, D11, D12): material-maps records, the
//! per-mask bind group layouts, one bind group per (material, mask) with texture → bind-group
//! back references, a refcounted sampler cache keyed by sampler state, the 704-B maps uniform
//! buffers and the shared 1 × 1 default textures.

use std::collections::HashMap;

use crate::abi::{
    RaviaThreeMaterialMaps, MAP_ALPHA, MAP_AO, MAP_BUMP, MAP_CLEARCOAT, MAP_CLEARCOAT_NORMAL,
    MAP_CLEARCOAT_ROUGHNESS, MAP_COUNT, MAP_DISPLACEMENT, MAP_EMISSIVE, MAP_GRADIENT, MAP_LIGHT,
    MAP_MAP, MAP_MATCAP, MAP_METALNESS, MAP_NORMAL, MAP_NO_TEXTURE, MAP_ROUGHNESS, MAP_SHEEN_COLOR,
    MAP_SHEEN_ROUGHNESS, MAP_SPECULAR, MAP_SPECULAR_COLOR, MAP_SPECULAR_INTENSITY, MATERIAL_BASIC,
    MATERIAL_DEPTH, MATERIAL_LAMBERT, MATERIAL_MATCAP, MATERIAL_NORMAL, MATERIAL_PHONG,
    MATERIAL_PHYSICAL, MATERIAL_STANDARD, MATERIAL_TOON,
};
use crate::map_shader::texture_binding;
use crate::resources::MAX_SLOTS;
use crate::textures::{SamplerKey, Textures};

/// Group-2 textures (and samplers) allowed in the fragment stage (D12): 16 − the DFG LUT − 4
/// reserved for group 3 (`F2c` shadows, `F2d` environment).
pub const FRAGMENT_MAP_BUDGET: u32 = 11;

/// D12 drop order over the fragment budget (dropped first → last).
pub const DROP_ORDER: [u32; 15] = [
    MAP_SHEEN_ROUGHNESS,
    MAP_SHEEN_COLOR,
    MAP_SPECULAR_COLOR,
    MAP_SPECULAR_INTENSITY,
    MAP_CLEARCOAT_NORMAL,
    MAP_CLEARCOAT_ROUGHNESS,
    MAP_CLEARCOAT,
    MAP_LIGHT,
    MAP_ALPHA,
    MAP_EMISSIVE,
    MAP_AO,
    MAP_METALNESS,
    MAP_ROUGHNESS,
    MAP_NORMAL,
    MAP_MAP,
];

/// Most bindings of one mask: 11 fragment maps + displacement.
const MAX_BOUND: usize = FRAGMENT_MAP_BUDGET as usize + 1;
/// Bind groups kept per material (different masks); the oldest is evicted past it.
const GROUPS_PER_MATERIAL: usize = 4;
/// Byte size of the maps uniform.
const MAPS_SIZE: u64 = size_of::<RaviaThreeMaterialMaps>() as u64;
/// `RaviaThreeMaterialMaps::reserved[0]` of the GPU copy: the normal map is a two-channel texture.
const GPU_FLAG_NORMAL_RG: u32 = 1;
/// `RaviaThreeMaterialMaps::reserved[0]` of the GPU copy: `map` has no resident texture.
const GPU_FLAG_MAP_MISSING: u32 = 2;

const fn bits(maps: &[u32]) -> u32 {
    let mut mask = 0;
    let mut i = 0;
    while i < maps.len() {
        mask |= 1 << maps[i];
        i += 1;
    }
    mask
}

const BASIC_MAPS: u32 = bits(&[MAP_MAP, MAP_ALPHA, MAP_AO, MAP_LIGHT, MAP_SPECULAR]);
const LAMBERT_MAPS: u32 = bits(&[
    MAP_MAP,
    MAP_ALPHA,
    MAP_AO,
    MAP_BUMP,
    MAP_DISPLACEMENT,
    MAP_EMISSIVE,
    MAP_LIGHT,
    MAP_NORMAL,
]);
const STANDARD_MAPS: u32 = LAMBERT_MAPS | bits(&[MAP_METALNESS, MAP_ROUGHNESS]);

/// Supported material-map bits before D12 filtering.
#[must_use]
pub const fn allowed_maps(kind: u32) -> u32 {
    match kind {
        MATERIAL_BASIC => BASIC_MAPS,
        MATERIAL_DEPTH => bits(&[MAP_MAP, MAP_ALPHA, MAP_DISPLACEMENT]),
        MATERIAL_NORMAL => bits(&[MAP_NORMAL, MAP_BUMP, MAP_DISPLACEMENT]),
        MATERIAL_LAMBERT | MATERIAL_PHONG => LAMBERT_MAPS | bits(&[MAP_SPECULAR]),
        MATERIAL_TOON => LAMBERT_MAPS | bits(&[MAP_GRADIENT]),
        MATERIAL_MATCAP => bits(&[
            MAP_MAP,
            MAP_ALPHA,
            MAP_BUMP,
            MAP_DISPLACEMENT,
            MAP_NORMAL,
            MAP_MATCAP,
        ]),
        MATERIAL_STANDARD => STANDARD_MAPS,
        MATERIAL_PHYSICAL => {
            STANDARD_MAPS
                | bits(&[
                    MAP_CLEARCOAT,
                    MAP_CLEARCOAT_ROUGHNESS,
                    MAP_CLEARCOAT_NORMAL,
                    MAP_SHEEN_COLOR,
                    MAP_SHEEN_ROUGHNESS,
                    MAP_SPECULAR_INTENSITY,
                    MAP_SPECULAR_COLOR,
                ])
        }
        _ => 0,
    }
}

/// The mask a material of `kind` binds for a record `mask`, and how many maps were not bound:
/// bits the kind does not sample, a bump map next to a normal map (r186 ignores it), then the
/// D12 drop order until at most [`FRAGMENT_MAP_BUDGET`] fragment maps remain.
#[must_use]
pub const fn effective_mask(kind: u32, mask: u32) -> (u32, u32) {
    let mut m = mask & allowed_maps(kind);
    if m & (1 << MAP_NORMAL) != 0 {
        m &= !(1 << MAP_BUMP);
    }
    let mut i = 0;
    while (m & !(1 << MAP_DISPLACEMENT)).count_ones() > FRAGMENT_MAP_BUDGET && i < DROP_ORDER.len()
    {
        m &= !(1 << DROP_ORDER[i]);
        i += 1;
    }
    (m, mask.count_ones() - m.count_ones())
}

/// Default texture bound for a missing image (D11).
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
enum Default1x1 {
    White = 0,
    Black = 1,
    Normal = 2,
    Bump = 3,
}

const fn default_for(map: u32) -> Default1x1 {
    match map {
        MAP_LIGHT | MAP_EMISSIVE | MAP_DISPLACEMENT => Default1x1::Black,
        MAP_NORMAL | MAP_CLEARCOAT_NORMAL => Default1x1::Normal,
        MAP_BUMP => Default1x1::Bump,
        _ => Default1x1::White,
    }
}

const DEFAULT_TEXELS: [[u8; 4]; 4] = [
    [255, 255, 255, 255],
    [0, 0, 0, 255],
    [128, 128, 255, 255],
    [128, 128, 128, 255],
];

/// Id space of the default textures (texture ids count up from 1).
const DEFAULT_ID_BASE: u64 = 1 << 63;

/// What one binding of a bind group was built from.
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
struct BindingSig {
    /// Texture slot, or [`MAP_NO_TEXTURE`] for a default texture.
    slot: u32,
    /// Texture (or default texture) id.
    id: u64,
    sampler: SamplerKey,
}

const EMPTY_SIG: BindingSig = BindingSig {
    slot: MAP_NO_TEXTURE,
    id: 0,
    sampler: SamplerKey::DEFAULT,
};

#[derive(Copy, Clone, Debug, PartialEq, Eq)]
struct Signature {
    len: usize,
    entries: [BindingSig; MAX_BOUND],
}

impl Signature {
    fn bindings(&self) -> &[BindingSig] {
        &self.entries[..self.len]
    }

    fn references(&self, slot: u32) -> bool {
        self.bindings().iter().any(|b| b.slot == slot)
    }
}

struct GroupEntry {
    mask: u32,
    sig: Signature,
    group: wgpu::BindGroup,
}

/// Maps state of one material slot.
struct MapsSlot {
    /// Sanitised record (channels 0/1, unknown texture slots → none).
    record: RaviaThreeMaterialMaps,
    buffer: Option<wgpu::Buffer>,
    /// `reserved[0]` of the uniform last written (native flags).
    gpu_flags: u32,
    dirty: bool,
    groups: Vec<GroupEntry>,
    /// Submit (`calls`) whose D12 / disallowed drops were last counted.
    counted_call: Option<u32>,
}

/// Group-2 needs of one draw.
#[derive(Copy, Clone, Debug, Default, PartialEq, Eq)]
pub struct DrawMaps {
    /// Post-D12 mask (`PipelineKey::maps`).
    pub mask: u32,
    /// The draw reads the raw channel-0 `uv` (a channel-0 map, or a normal / clearcoat-normal /
    /// bump map, whose frame uses channel 0).
    pub uv0: bool,
    /// The draw reads `uv1` (a channel-1 map).
    pub uv1: bool,
}

type DefaultTexture = (wgpu::Texture, wgpu::TextureView, u64);

/// Group-2 resources of one renderer.
#[derive(Default)]
pub struct MaterialMaps {
    pub creations: u64,
    slots: Vec<Option<MapsSlot>>,
    layouts: HashMap<u32, wgpu::BindGroupLayout>,
    samplers: HashMap<SamplerKey, (wgpu::Sampler, u32)>,
    /// Texture slot → material slots with a bind group referencing it.
    back_refs: HashMap<u32, Vec<u32>>,
    defaults: Option<[DefaultTexture; 4]>,
}

impl MaterialMaps {
    pub(crate) fn record(&self, slot: u32) -> Option<&RaviaThreeMaterialMaps> {
        self.slots.get(slot as usize)?.as_ref().map(|s| &s.record)
    }

    /// Group-2 bind groups alive.
    pub fn bind_group_count(&self) -> usize {
        self.slots.iter().flatten().map(|s| s.groups.len()).sum()
    }

    /// Cached samplers.
    pub fn sampler_count(&self) -> usize {
        self.samplers.len()
    }

    /// Cached group-2 layouts (one per mask).
    #[cfg(test)]
    pub fn layout_count(&self) -> usize {
        self.layouts.len()
    }

    /// Applies one material-maps record. Returns the number of errors: 1 for an invalid record
    /// (out-of-range material, unknown mask bits, non-zero reserved fields, non-finite values),
    /// which is skipped; otherwise one per channel other than 0/1 (read as 0) and per texture
    /// slot out of range (bound as the default).
    pub fn apply(&mut self, rec: &RaviaThreeMaterialMaps) -> u32 {
        let floats = [
            rec.normal_scale[0],
            rec.normal_scale[1],
            rec.clearcoat_normal_scale[0],
            rec.clearcoat_normal_scale[1],
            rec.bump_scale,
            rec.displacement_scale,
            rec.displacement_bias,
            rec.ao_map_intensity,
            rec.light_map_intensity,
        ];
        let valid = rec.material < MAX_SLOTS
            && rec.mask >> MAP_COUNT == 0
            && rec.reserved_f.iter().all(|f| f.to_bits() == 0)
            && rec.reserved[0] == 0
            && (rec.reserved[1] == 0
                || (rec.reserved[1] == 1 && rec.mask & (1 << MAP_NORMAL) != 0))
            && floats.iter().all(|f| f.is_finite())
            && rec
                .maps
                .iter()
                .all(|m| m.uv_matrix.iter().all(|f| f.is_finite()));
        if !valid {
            return 1;
        }
        let mut errors = 0;
        let mut record = *rec;
        for entry in &mut record.maps {
            if entry.channel > 1 {
                entry.channel = 0;
                errors += 1;
            }
            if entry.texture != MAP_NO_TEXTURE && entry.texture >= MAX_SLOTS {
                entry.texture = MAP_NO_TEXTURE;
                errors += 1;
            }
        }
        let index = rec.material as usize;
        if index >= self.slots.len() {
            self.slots.resize_with(index + 1, || None);
        }
        match &mut self.slots[index] {
            Some(slot) => {
                if slot.record != record {
                    slot.record = record;
                    slot.dirty = true;
                }
            }
            entry @ None => {
                *entry = Some(MapsSlot {
                    record,
                    buffer: None,
                    gpu_flags: 0,
                    dirty: true,
                    groups: Vec::new(),
                    counted_call: None,
                });
            }
        }
        errors
    }

    /// Texture → material back-references alive (tests: no stale entries).
    #[cfg(test)]
    pub fn back_ref_count(&self) -> usize {
        self.back_refs.values().map(Vec::len).sum()
    }

    /// `RELEASE_MATERIAL`: drops the material's record, maps buffer and bind groups, and removes
    /// the material from the back-references of every texture those groups bound.
    pub fn release_material(&mut self, material: u32) {
        let Some(slot) = self.slots.get_mut(material as usize).and_then(Option::take) else {
            return;
        };
        for group in &slot.groups {
            release_samplers(&mut self.samplers, &group.sig);
            unref(&mut self.back_refs, material, &group.sig, &[]);
        }
    }

    /// Drops every bind group referencing texture `slot` (released, re-created or purged), and
    /// the samplers only they used.
    pub fn forget_texture(&mut self, slot: u32) {
        let Some(materials) = self.back_refs.remove(&slot) else {
            return;
        };
        for material in materials {
            let Some(Some(maps)) = self.slots.get_mut(material as usize) else {
                continue;
            };
            let samplers = &mut self.samplers;
            let mut dropped = Vec::new();
            maps.groups.retain(|g| {
                let keep = !g.sig.references(slot);
                if !keep {
                    release_samplers(samplers, &g.sig);
                    dropped.push(g.sig);
                }
                keep
            });
            // The dropped groups' other textures no longer reach this material through them.
            for sig in &dropped {
                unref(&mut self.back_refs, material, sig, &maps.groups);
            }
        }
    }

    /// Drops every texture-bearing object: all bind groups, samplers and default textures (purge);
    /// records, layouts and maps buffers stay.
    pub fn purge(&mut self) {
        for slot in self.slots.iter_mut().flatten() {
            slot.groups.clear();
        }
        self.samplers.clear();
        self.back_refs.clear();
        self.defaults = None;
    }

    /// Drops every GPU object (device change / reset); records stay and are rewritten lazily.
    pub fn drop_gpu(&mut self) {
        self.purge();
        self.layouts.clear();
        for slot in self.slots.iter_mut().flatten() {
            slot.buffer = None;
            slot.dirty = true;
        }
    }

    /// Maps the material binds and the UV channels it reads (pipeline key and vertex layout).
    pub fn draw_maps(&self, material: u32, kind: u32) -> DrawMaps {
        let Some(Some(slot)) = self.slots.get(material as usize) else {
            return DrawMaps::default();
        };
        let (mask, _) = effective_mask(kind, slot.record.mask);
        let mut out = DrawMaps {
            mask,
            ..DrawMaps::default()
        };
        let frame_maps = (1 << MAP_NORMAL) | (1 << MAP_CLEARCOAT_NORMAL) | (1 << MAP_BUMP);
        out.uv0 = mask & frame_maps != 0;
        for (i, entry) in slot.record.maps.iter().enumerate() {
            let i = i as u32;
            // Matcap and gradient maps read derived coordinates, not a mesh UV channel.
            if mask & (1 << i) == 0 || i == MAP_MATCAP || i == MAP_GRADIENT {
                continue;
            }
            if entry.channel == 1 {
                out.uv1 = true;
            } else {
                out.uv0 = true;
            }
        }
        out
    }

    /// Counts the maps of `material` that are not bound (disallowed for `kind`, or dropped by
    /// D12), once per submit `call`; 0 when already counted in this submit.
    pub fn count_drops(&mut self, material: u32, kind: u32, call: u32) -> u32 {
        let Some(Some(slot)) = self.slots.get_mut(material as usize) else {
            return 0;
        };
        if slot.counted_call == Some(call) {
            return 0;
        }
        slot.counted_call = Some(call);
        effective_mask(kind, slot.record.mask).1
    }

    /// The group-2 layout of `mask`: b0 the maps uniform, then texture `b(1 + 2k)` / sampler
    /// `b(2 + 2k)` for the present map of rank `k` (displacement in the vertex stage only).
    pub fn layout(&mut self, device: &wgpu::Device, mask: u32) -> &wgpu::BindGroupLayout {
        self.layouts.entry(mask).or_insert_with(|| {
            let mut entries = vec![wgpu::BindGroupLayoutEntry {
                binding: 0,
                visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                ty: wgpu::BindingType::Buffer {
                    ty: wgpu::BufferBindingType::Uniform,
                    has_dynamic_offset: false,
                    min_binding_size: wgpu::BufferSize::new(MAPS_SIZE),
                },
                count: None,
            }];
            for (rank, map) in present(mask).enumerate() {
                let visibility = if map == MAP_DISPLACEMENT {
                    wgpu::ShaderStages::VERTEX
                } else {
                    wgpu::ShaderStages::FRAGMENT
                };
                let binding = texture_binding(rank as u32);
                entries.push(wgpu::BindGroupLayoutEntry {
                    binding,
                    visibility,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                });
                entries.push(wgpu::BindGroupLayoutEntry {
                    binding: binding + 1,
                    visibility,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Filtering),
                    count: None,
                });
            }
            device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("ravia_three_maps_layout"),
                entries: &entries,
            })
        })
    }

    /// Returns the group-2 bind group of `material` for its post-D12 mask (`None` when the
    /// material binds no maps), writing its maps uniform when the record changed and (re)building
    /// the bind group when the mask, a referenced texture or a sampler state changed. A map whose
    /// texture is not resident binds a 1 × 1 default (D11).
    pub fn bind(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        textures: &Textures,
        material: u32,
        kind: u32,
    ) -> Option<&wgpu::BindGroup> {
        let record = self.slots.get(material as usize)?.as_ref()?.record;
        let (mask, _) = effective_mask(kind, record.mask);
        if mask == 0 {
            return None;
        }
        let defaults = self
            .defaults
            .get_or_insert_with(|| create_defaults(device, queue));
        let (sig, gpu_flags) = signature(&record, mask, textures, defaults);
        self.layout(device, mask);
        let Self {
            slots,
            layouts,
            samplers,
            back_refs,
            defaults,
            creations,
        } = self;
        let slot = slots.get_mut(material as usize)?.as_mut()?;
        let buffer = slot.buffer.get_or_insert_with(|| {
            device.create_buffer(&wgpu::BufferDescriptor {
                label: Some("ravia_three_maps_uniform"),
                size: MAPS_SIZE,
                usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
                mapped_at_creation: false,
            })
        });
        if slot.dirty || slot.gpu_flags != gpu_flags {
            let mut gpu = slot.record;
            gpu.reserved[0] = gpu_flags;
            queue.write_buffer(buffer, 0, bytemuck::bytes_of(&gpu));
            slot.dirty = false;
            slot.gpu_flags = gpu_flags;
        }
        let found = slot.groups.iter().position(|g| g.mask == mask);
        if let Some(i) = found {
            if slot.groups[i].sig == sig {
                return Some(&slot.groups[i].group);
            }
            let old = slot.groups.remove(i);
            release_samplers(samplers, &old.sig);
            unref(back_refs, material, &old.sig, &slot.groups);
        }
        let defaults = defaults.as_ref()?;
        let layout = layouts.get(&mask)?;
        let mut acquired = [const { None }; MAX_BOUND];
        for (i, binding) in sig.bindings().iter().enumerate() {
            let cached = samplers
                .entry(binding.sampler)
                .or_insert_with(|| (device.create_sampler(&binding.sampler.descriptor()), 0));
            cached.1 += 1;
            acquired[i] = Some(cached.0.clone());
        }
        let mut entries = Vec::with_capacity(1 + 2 * sig.len);
        entries.push(wgpu::BindGroupEntry {
            binding: 0,
            resource: buffer.as_entire_binding(),
        });
        for (rank, (map, binding)) in present(mask).zip(sig.bindings()).enumerate() {
            let view = textures
                .get(binding.slot)
                .map_or_else(|| &defaults[default_for(map) as usize].1, |t| &t.view);
            let texture_binding = texture_binding(rank as u32);
            entries.push(wgpu::BindGroupEntry {
                binding: texture_binding,
                resource: wgpu::BindingResource::TextureView(view),
            });
            if let Some(sampler) = &acquired[rank] {
                entries.push(wgpu::BindGroupEntry {
                    binding: texture_binding + 1,
                    resource: wgpu::BindingResource::Sampler(sampler),
                });
            }
        }
        *creations += 1;
        let group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("ravia_three_maps_group"),
            layout,
            entries: &entries,
        });
        for binding in sig.bindings() {
            if binding.slot != MAP_NO_TEXTURE {
                let list = back_refs.entry(binding.slot).or_default();
                if !list.contains(&material) {
                    list.push(material);
                }
            }
        }
        if slot.groups.len() >= GROUPS_PER_MATERIAL {
            let old = slot.groups.remove(0);
            release_samplers(samplers, &old.sig);
            unref(back_refs, material, &old.sig, &slot.groups);
        }
        slot.groups.push(GroupEntry { mask, sig, group });
        slot.groups.last().map(|g| &g.group)
    }
}

/// The binding signature of `mask` for `record` (resident texture id + sampler state, or the D11
/// default) and the native GPU flags (bit 0: the normal map is a two-channel texture; bit 1: `map` has no texture
/// on the GPU, which 3D text must not draw as the white default).
fn signature(
    record: &RaviaThreeMaterialMaps,
    mask: u32,
    textures: &Textures,
    defaults: &[DefaultTexture; 4],
) -> (Signature, u32) {
    let mut sig = Signature {
        len: 0,
        entries: [EMPTY_SIG; MAX_BOUND],
    };
    let mut gpu_flags = 0;
    for map in present(mask) {
        let entry = &record.maps[map as usize];
        let resident = textures.get(entry.texture);
        if map == MAP_NORMAL
            && resident.is_some_and(|t| t.texture.format() == wgpu::TextureFormat::Rg8Unorm)
        {
            gpu_flags |= GPU_FLAG_NORMAL_RG;
        }
        if map == MAP_MAP && resident.is_none() {
            gpu_flags |= GPU_FLAG_MAP_MISSING;
        }
        sig.entries[sig.len] = resident.map_or_else(
            || BindingSig {
                slot: MAP_NO_TEXTURE,
                id: defaults[default_for(map) as usize].2,
                sampler: SamplerKey::DEFAULT,
            },
            |t| BindingSig {
                slot: entry.texture,
                id: t.id,
                sampler: t.sampler,
            },
        );
        sig.len += 1;
    }
    (sig, gpu_flags)
}

/// Map indices set in `mask`, in `MAP_*` (rank) order.
fn present(mask: u32) -> impl Iterator<Item = u32> {
    (0..MAP_COUNT as u32).filter(move |i| mask & (1 << i) != 0)
}

/// Removes `material` from the back-references of the textures `removed` bound, unless one of
/// its `remaining` groups still binds them (empty lists are dropped).
fn unref(
    back_refs: &mut HashMap<u32, Vec<u32>>,
    material: u32,
    removed: &Signature,
    remaining: &[GroupEntry],
) {
    for binding in removed.bindings() {
        if binding.slot == MAP_NO_TEXTURE
            || remaining.iter().any(|g| g.sig.references(binding.slot))
        {
            continue;
        }
        if let Some(list) = back_refs.get_mut(&binding.slot) {
            list.retain(|&m| m != material);
            if list.is_empty() {
                back_refs.remove(&binding.slot);
            }
        }
    }
}

fn release_samplers(samplers: &mut HashMap<SamplerKey, (wgpu::Sampler, u32)>, sig: &Signature) {
    for binding in sig.bindings() {
        if let Some(cached) = samplers.get_mut(&binding.sampler) {
            cached.1 -= 1;
            if cached.1 == 0 {
                samplers.remove(&binding.sampler);
            }
        }
    }
}

fn create_defaults(device: &wgpu::Device, queue: &wgpu::Queue) -> [DefaultTexture; 4] {
    std::array::from_fn(|i| {
        let size = wgpu::Extent3d {
            width: 1,
            height: 1,
            depth_or_array_layers: 1,
        };
        let texture = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("ravia_three_default_texture"),
            size,
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::Rgba8Unorm,
            usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
            view_formats: &[],
        });
        queue.write_texture(
            texture.as_image_copy(),
            &DEFAULT_TEXELS[i],
            wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(4),
                rows_per_image: Some(1),
            },
            size,
        );
        let view = texture.create_view(&wgpu::TextureViewDescriptor::default());
        (texture, view, DEFAULT_ID_BASE + i as u64)
    })
}
