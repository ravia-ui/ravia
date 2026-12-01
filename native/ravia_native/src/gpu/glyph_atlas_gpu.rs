//! Bounded per-context GPU glyph atlas cache with explicit capacity policy and in-place texture reuse.
//!
//! Capacity policy:
//! - Retains up to [`MAX_CACHED_CONTEXT_ATLASES`] (`16`) warm per-context GPU glyph atlas textures
//!   within [`MAX_CACHED_GLYPH_ATLAS_BYTES`] (`16 MiB`, keeping at least 1 active slot).
//! - Alternating renders across up to `16` standard contexts (`512×512` `R8Unorm` = `256 KiB` each,
//!   `4 MiB` total) or up to `4` grown contexts (`2048×2048` `R8Unorm` = `4 MiB` each, `16 MiB`
//!   total) perform **0 texture creations**, **0 clears**, **0 bind-group rebuilds**, and **0 glyph
//!   re-uploads**.
//! - When active contexts exceed the capacity policy, suitably sized LRU slots reuse their existing
//!   `wgpu::Texture` and `@group(0)` `wgpu::BindGroup` in-place (clearing texels via banded
//!   `queue.write_texture`) rather than churning GPU texture/bind-group allocations.

use crate::atlas::INITIAL_ATLAS_DIM;
use crate::layout::RaviaContext;

use super::pipeline::{create_atlas_texture, create_bind_group};

/// Maximum number of warm per-context GPU glyph atlas slots kept resident per shared renderer.
pub const MAX_CACHED_CONTEXT_ATLASES: usize = 16;

/// Fixed VRAM ceiling across all resident per-context GPU glyph atlas textures (`16 MiB`:
/// holds up to `16` `512×512` atlases or `4` grown `2048×2048` atlases without eviction churn).
pub const MAX_CACHED_GLYPH_ATLAS_BYTES: u64 = 16 * 1024 * 1024;

const CLEAR_BAND_ROWS: u32 = 64;

/// Shared `@group(0)` resources required to build a context atlas bind group.
pub(super) struct PrimaryBindGroupResources<'a> {
    pub bind_group_layout: &'a wgpu::BindGroupLayout,
    pub viewport_buffer: &'a wgpu::Buffer,
    pub theme_buffer: &'a wgpu::Buffer,
    pub atlas_sampler: &'a wgpu::Sampler,
    pub image_atlas_texture: &'a wgpu::Texture,
    pub image_sampler: &'a wgpu::Sampler,
}

struct ContextGlyphAtlasSlot {
    context_id: u64,
    texture: wgpu::Texture,
    bind_group: wgpu::BindGroup,
    width: u32,
    height: u32,
    synced_epoch: u64,
    synced_upload_count: usize,
    last_used_frame: u64,
}

impl ContextGlyphAtlasSlot {
    const fn byte_size(&self) -> u64 {
        (self.width as u64) * (self.height as u64)
    }
}

/// LRU-bounded per-context GPU glyph atlas cache owned by [`super::SharedRenderer`].
pub(super) struct GlyphAtlasGpuCache {
    slots: Vec<ContextGlyphAtlasSlot>,
    active_slot: usize,
    zero_clear_scratch: Vec<u8>,
    recreation_count: u64,
    reused_slot_count: u64,
    uploaded_glyph_count: u64,
}

impl GlyphAtlasGpuCache {
    /// Initializes with a single pre-allocated `INITIAL_ATLAS_DIM × INITIAL_ATLAS_DIM` unclaimed slot
    /// so single-context apps perform zero extra texture allocations on Frame 1.
    #[must_use]
    pub fn new(device: &wgpu::Device, resources: &PrimaryBindGroupResources<'_>) -> Self {
        let width = INITIAL_ATLAS_DIM;
        let height = INITIAL_ATLAS_DIM;
        let texture = create_atlas_texture(device, width, height);
        let bind_group = build_bind_group(device, resources, &texture);
        let mut slots = Vec::with_capacity(4);
        slots.push(ContextGlyphAtlasSlot {
            context_id: 0,
            texture,
            bind_group,
            width,
            height,
            synced_epoch: u64::MAX,
            synced_upload_count: 0,
            last_used_frame: 0,
        });
        Self {
            slots,
            active_slot: 0,
            zero_clear_scratch: Vec::new(),
            recreation_count: 0,
            reused_slot_count: 0,
            uploaded_glyph_count: 0,
        }
    }

    /// Active `@group(0)` bind group for the most recently prepared context.
    #[must_use]
    pub fn active_bind_group(&self) -> &wgpu::BindGroup {
        &self.slots[self.active_slot].bind_group
    }

    /// Physical `(width, height)` of the active glyph atlas texture.
    #[must_use]
    pub fn active_dimensions(&self) -> (u32, u32) {
        let slot = &self.slots[self.active_slot];
        (slot.width, slot.height)
    }

    /// Rebuilds `@group(0)` bind groups for every resident context atlas (called when the image
    /// shelf atlas texture is allocated or reset to its `1×1` placeholder).
    pub fn rebuild_all_bind_groups(
        &mut self,
        device: &wgpu::Device,
        resources: &PrimaryBindGroupResources<'_>,
    ) {
        for slot in &mut self.slots {
            slot.bind_group = build_bind_group(device, resources, &slot.texture);
        }
    }

    /// Synchronizes `ctx`'s glyph atlas into its warm GPU slot (reusing texture + bind group with
    /// 0 recreations and 0 re-uploads when switching between cached contexts whose atlases have
    /// not grown or added new glyphs, and reusing suitably sized evicted textures in-place when
    /// active contexts exceed the capacity policy).
    pub fn sync_context(
        &mut self,
        ctx: &RaviaContext,
        current_frame_id: u64,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        resources: &PrimaryBindGroupResources<'_>,
    ) {
        let atlas = ctx.atlas();
        let slot_idx = self.resolve_or_allocate_slot(
            ctx.id(),
            atlas.width(),
            atlas.height(),
            atlas.epoch(),
            current_frame_id,
            device,
            queue,
            resources,
        );
        self.active_slot = slot_idx;

        let uploads = atlas.uploads();
        let slot = &mut self.slots[slot_idx];
        if slot.synced_upload_count >= uploads.len() {
            return;
        }

        for upload in &uploads[slot.synced_upload_count..] {
            if upload.width == 0 || upload.height == 0 {
                continue;
            }
            queue.write_texture(
                wgpu::TexelCopyTextureInfo {
                    texture: &slot.texture,
                    mip_level: 0,
                    origin: wgpu::Origin3d {
                        x: upload.dst_x,
                        y: upload.dst_y,
                        z: 0,
                    },
                    aspect: wgpu::TextureAspect::All,
                },
                &upload.data,
                wgpu::TexelCopyBufferLayout {
                    offset: 0,
                    bytes_per_row: Some(upload.width),
                    rows_per_image: Some(upload.height),
                },
                wgpu::Extent3d {
                    width: upload.width,
                    height: upload.height,
                    depth_or_array_layers: 1,
                },
            );
            self.uploaded_glyph_count = self.uploaded_glyph_count.saturating_add(1);
        }
        slot.synced_upload_count = uploads.len();
    }

    #[allow(clippy::too_many_arguments)]
    fn resolve_or_allocate_slot(
        &mut self,
        target_context_id: u64,
        target_w: u32,
        target_h: u32,
        target_epoch: u64,
        current_frame_id: u64,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        resources: &PrimaryBindGroupResources<'_>,
    ) -> usize {
        if let Some(existing_idx) = self
            .slots
            .iter()
            .position(|slot| slot.context_id == target_context_id)
        {
            self.refresh_existing_slot(
                existing_idx,
                target_w,
                target_h,
                target_epoch,
                current_frame_id,
                device,
                queue,
                resources,
            );
            return self.enforce_byte_budget(existing_idx);
        }

        if let Some(unclaimed_idx) = self.slots.iter().position(|slot| slot.context_id == 0) {
            let slot = &mut self.slots[unclaimed_idx];
            if target_w != slot.width || target_h != slot.height {
                slot.width = target_w;
                slot.height = target_h;
                slot.texture = create_atlas_texture(device, target_w, target_h);
                slot.bind_group = build_bind_group(device, resources, &slot.texture);
                self.recreation_count = self.recreation_count.saturating_add(1);
            }
            slot.context_id = target_context_id;
            slot.synced_epoch = target_epoch;
            slot.synced_upload_count = 0;
            slot.last_used_frame = current_frame_id;
            return self.enforce_byte_budget(unclaimed_idx);
        }

        let incoming_bytes = u64::from(target_w) * u64::from(target_h);
        let resident_bytes = self.total_resident_bytes();
        if self.slots.len() < MAX_CACHED_CONTEXT_ATLASES
            && resident_bytes.saturating_add(incoming_bytes) <= MAX_CACHED_GLYPH_ATLAS_BYTES
        {
            let texture = create_atlas_texture(device, target_w, target_h);
            let bind_group = build_bind_group(device, resources, &texture);
            self.recreation_count = self.recreation_count.saturating_add(1);
            self.slots.push(ContextGlyphAtlasSlot {
                context_id: target_context_id,
                texture,
                bind_group,
                width: target_w,
                height: target_h,
                synced_epoch: target_epoch,
                synced_upload_count: 0,
                last_used_frame: current_frame_id,
            });
            return self.slots.len() - 1;
        }

        // Capacity policy reached: prefer reusing the oldest evicted slot with matching dimensions
        // in-place (0 GPU texture/bind-group allocations) before falling back to LRU replacement.
        let victim_idx = self
            .slots
            .iter()
            .enumerate()
            .filter(|(_, slot)| slot.width == target_w && slot.height == target_h)
            .min_by_key(|(_, slot)| slot.last_used_frame)
            .or_else(|| {
                self.slots
                    .iter()
                    .enumerate()
                    .min_by_key(|(_, slot)| slot.last_used_frame)
            })
            .map_or(0, |(idx, _)| idx);

        let same_size =
            self.slots[victim_idx].width == target_w && self.slots[victim_idx].height == target_h;
        if same_size {
            clear_atlas_texture_in_place(
                queue,
                &self.slots[victim_idx].texture,
                target_w,
                target_h,
                &mut self.zero_clear_scratch,
            );
            self.reused_slot_count = self.reused_slot_count.saturating_add(1);
        } else {
            let slot = &mut self.slots[victim_idx];
            slot.width = target_w;
            slot.height = target_h;
            slot.texture = create_atlas_texture(device, target_w, target_h);
            slot.bind_group = build_bind_group(device, resources, &slot.texture);
            self.recreation_count = self.recreation_count.saturating_add(1);
        }

        let slot = &mut self.slots[victim_idx];
        slot.context_id = target_context_id;
        slot.synced_epoch = target_epoch;
        slot.synced_upload_count = 0;
        slot.last_used_frame = current_frame_id;
        self.enforce_byte_budget(victim_idx)
    }

    #[allow(clippy::too_many_arguments)]
    fn refresh_existing_slot(
        &mut self,
        idx: usize,
        target_w: u32,
        target_h: u32,
        target_epoch: u64,
        current_frame_id: u64,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        resources: &PrimaryBindGroupResources<'_>,
    ) {
        let size_changed = self.slots[idx].width != target_w || self.slots[idx].height != target_h;
        let epoch_changed = self.slots[idx].synced_epoch != target_epoch;
        self.slots[idx].last_used_frame = current_frame_id;

        if size_changed {
            let slot = &mut self.slots[idx];
            slot.width = target_w;
            slot.height = target_h;
            slot.texture = create_atlas_texture(device, target_w, target_h);
            slot.bind_group = build_bind_group(device, resources, &slot.texture);
            slot.synced_epoch = target_epoch;
            slot.synced_upload_count = 0;
            self.recreation_count = self.recreation_count.saturating_add(1);
        } else if epoch_changed {
            clear_atlas_texture_in_place(
                queue,
                &self.slots[idx].texture,
                target_w,
                target_h,
                &mut self.zero_clear_scratch,
            );
            let slot = &mut self.slots[idx];
            slot.synced_epoch = target_epoch;
            slot.synced_upload_count = 0;
            self.reused_slot_count = self.reused_slot_count.saturating_add(1);
        }
    }

    fn total_resident_bytes(&self) -> u64 {
        self.slots
            .iter()
            .map(ContextGlyphAtlasSlot::byte_size)
            .sum()
    }

    fn enforce_byte_budget(&mut self, mut pinned_idx: usize) -> usize {
        while self.slots.len() > 1 && self.total_resident_bytes() > MAX_CACHED_GLYPH_ATLAS_BYTES {
            let Some(victim_idx) = self
                .slots
                .iter()
                .enumerate()
                .filter(|(idx, _)| *idx != pinned_idx)
                .min_by_key(|(_, slot)| slot.last_used_frame)
                .map(|(idx, _)| idx)
            else {
                break;
            };
            self.slots.remove(victim_idx);
            if victim_idx < pinned_idx {
                pinned_idx -= 1;
            }
        }
        pinned_idx
    }

    /// Releases the GPU glyph atlas texture owned by `context_id` immediately upon context detach.
    /// Returns `true` if a cached atlas slot for `context_id` was present and released.
    pub fn detach_context(
        &mut self,
        context_id: u64,
        device: &wgpu::Device,
        resources: &PrimaryBindGroupResources<'_>,
    ) -> bool {
        let Some(idx) = self
            .slots
            .iter()
            .position(|slot| slot.context_id == context_id)
        else {
            return false;
        };

        if self.slots.len() > 1 {
            self.slots.remove(idx);
            if self.active_slot == idx {
                self.active_slot = 0;
            } else if self.active_slot > idx {
                self.active_slot -= 1;
            }
        } else {
            // Release VRAM down to a 1×1 placeholder while preserving an always-valid slot 0.
            let slot = &mut self.slots[0];
            slot.context_id = 0;
            slot.width = 1;
            slot.height = 1;
            slot.texture = create_atlas_texture(device, 1, 1);
            slot.bind_group = build_bind_group(device, resources, &slot.texture);
            slot.synced_epoch = u64::MAX;
            slot.synced_upload_count = 0;
            slot.last_used_frame = 0;
            self.active_slot = 0;
        }
        true
    }

    /// Test telemetry: `(recreation_count, uploaded_glyph_count, live_context_slot_count, reused_slot_count)`.
    #[cfg(test)]
    #[must_use]
    pub fn telemetry(&self) -> (u64, u64, usize, u64) {
        let live_contexts = self
            .slots
            .iter()
            .filter(|slot| slot.context_id != 0)
            .count();
        (
            self.recreation_count,
            self.uploaded_glyph_count,
            live_contexts,
            self.reused_slot_count,
        )
    }
}

fn clear_atlas_texture_in_place(
    queue: &wgpu::Queue,
    texture: &wgpu::Texture,
    width: u32,
    height: u32,
    zero_scratch: &mut Vec<u8>,
) {
    if width == 0 || height == 0 {
        return;
    }
    let band_rows = height.min(CLEAR_BAND_ROWS);
    let needed = (width as usize) * (band_rows as usize);
    if zero_scratch.len() < needed {
        zero_scratch.resize(needed, 0);
    }
    let mut y = 0_u32;
    while y < height {
        let rows = (height - y).min(band_rows);
        let slice_len = (width as usize) * (rows as usize);
        queue.write_texture(
            wgpu::TexelCopyTextureInfo {
                texture,
                mip_level: 0,
                origin: wgpu::Origin3d { x: 0, y, z: 0 },
                aspect: wgpu::TextureAspect::All,
            },
            &zero_scratch[..slice_len],
            wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(width),
                rows_per_image: Some(rows),
            },
            wgpu::Extent3d {
                width,
                height: rows,
                depth_or_array_layers: 1,
            },
        );
        y += rows;
    }
}

fn build_bind_group(
    device: &wgpu::Device,
    resources: &PrimaryBindGroupResources<'_>,
    atlas_texture: &wgpu::Texture,
) -> wgpu::BindGroup {
    create_bind_group(
        device,
        resources.bind_group_layout,
        resources.viewport_buffer,
        resources.theme_buffer,
        atlas_texture,
        resources.atlas_sampler,
        resources.image_atlas_texture,
        resources.image_sampler,
    )
}
