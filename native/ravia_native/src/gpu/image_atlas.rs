//! Two-tier bounded GPU image texture cache (adaptive `1024×1024` → `2048×2048` lazy shelf atlas
//! for `<= 256 px` tiles + standalone `wgpu::Texture` pool for `> 256 px` hero images) with
//! frame-pinned LRU eviction.

use std::collections::BTreeMap;
use std::sync::atomic::{AtomicU64, Ordering};

use etagere::{size2, AllocId, BucketedAtlasAllocator};

use crate::abi::{ElementNode, RaviaImageCacheStats, RaviaImageHandle, ELEMENT_KIND_IMAGE};
use crate::image_cache::ImageStagingStore;

use super::image_atlas_compressed::{create_rgba8_texture, write_rgba8_full};

/// Initial dimension of the lazy small-image shelf atlas (`1024 × 1024 × 4 = 4 MiB`).
pub const IMAGE_ATLAS_INITIAL_DIM: u32 = 1024;

/// Initial byte footprint of the lazy shelf atlas (`4 MiB`).
pub const IMAGE_ATLAS_INITIAL_BYTES: u64 =
    (IMAGE_ATLAS_INITIAL_DIM as u64) * (IMAGE_ATLAS_INITIAL_DIM as u64) * 4;

/// Maximum dimension of the small-image shelf atlas after on-demand growth (`2048 × 2048 × 4 = 16 MiB`).
pub const IMAGE_ATLAS_DIM: u32 = 2048;

/// Maximum width/height eligible for the shared shelf atlas (`<= 256 × 256` px).
pub const IMAGE_ATLAS_TILE_MAX_DIM: u32 = 256;

/// Default desktop GPU image cache budget (`48 MiB`).
pub const DEFAULT_IMAGE_CACHE_BUDGET_BYTES: u64 = 48 * 1024 * 1024;

static NEXT_RENDERER_ID: AtomicU64 = AtomicU64::new(1);

/// Context-namespaced GPU image cache key so handles from distinct [`crate::layout::RaviaContext`]
/// instances (which each allocate local handles starting at `(1, 1)`) never collide in a shared renderer.
#[derive(Copy, Clone, Debug, Eq, PartialEq, Ord, PartialOrd)]
pub struct ContextImageKey {
    /// Monotonic identifier of the owning `RaviaContext`.
    pub context_id: u64,
    /// Context-local generation-tagged image handle.
    pub handle: RaviaImageHandle,
}

/// Resolved resident image reference ready for GPU primitive emission.
#[derive(Copy, Clone, Debug)]
pub struct ResolvedImage {
    /// Natural logical width in CSS pixels.
    pub natural_width: u32,
    /// Natural logical height in CSS pixels.
    pub natural_height: u32,
    /// Half-texel-inset normalized UV rectangle `[u0, v0, u1, v1]`.
    pub uv_rect: [f32; 4],
    /// `true` when backed by a standalone `@group(1)` texture; `false` when in the shared shelf atlas.
    pub is_standalone: bool,
}

struct AtlasTileEntry {
    alloc_id: AllocId,
    natural_width: u32,
    natural_height: u32,
    uv_rect: [f32; 4],
    last_used_frame: u64,
}

pub(super) struct StandaloneEntry {
    pub(super) texture: wgpu::Texture,
    pub(super) bind_group: wgpu::BindGroup,
    pub(super) natural_width: u32,
    pub(super) natural_height: u32,
    pub(super) phys_width: u32,
    pub(super) phys_height: u32,
    pub(super) pixel_format: crate::image_cache::ImagePixelFormat,
    pub(super) uv_rect: [f32; 4],
    pub(super) byte_size: u64,
    pub(super) last_used_frame: u64,
}

/// Bounded, frame-pinned 2-tier GPU image texture cache owned by `SharedRenderer`.
pub struct ImageGpuCache {
    renderer_id: u64,
    pub(super) budget_bytes: u64,
    pub(super) max_texture_dim: u32,
    atlas_texture: wgpu::Texture,
    atlas_allocated: bool,
    atlas_dim: u32,
    atlas_allocator: Option<BucketedAtlasAllocator>,
    atlas_tiles: BTreeMap<ContextImageKey, AtlasTileEntry>,
    pub(super) standalone_textures: BTreeMap<ContextImageKey, StandaloneEntry>,
    pub(super) standalone_bytes: u64,
    dummy_standalone_bind_group: wgpu::BindGroup,
    gutter_scratch: Vec<u8>,
    pending_ids_scratch: Vec<u32>,
    released_scratch: Vec<RaviaImageHandle>,
}

impl ImageGpuCache {
    /// Creates a zero-overhead cache starting with a `1×1` (4-byte) placeholder atlas texture.
    #[must_use]
    pub fn new(
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        standalone_layout: &wgpu::BindGroupLayout,
    ) -> Self {
        let atlas_texture =
            create_rgba8_texture(device, 1, 1, "ravia_image_atlas_placeholder", false);
        let zero_px = [0_u8; 4];
        write_rgba8_full(queue, &atlas_texture, 1, 1, &zero_px);

        let dummy_tex = create_rgba8_texture(device, 1, 1, "ravia_image_standalone_dummy", false);
        write_rgba8_full(queue, &dummy_tex, 1, 1, &zero_px);
        let dummy_view = dummy_tex.create_view(&wgpu::TextureViewDescriptor::default());
        let dummy_standalone_bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("ravia_image_standalone_dummy_bg"),
            layout: standalone_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: wgpu::BindingResource::TextureView(&dummy_view),
            }],
        });

        Self {
            renderer_id: NEXT_RENDERER_ID.fetch_add(1, Ordering::Relaxed),
            budget_bytes: DEFAULT_IMAGE_CACHE_BUDGET_BYTES,
            max_texture_dim: device.limits().max_texture_dimension_2d,
            atlas_texture,
            atlas_allocated: false,
            atlas_dim: 0,
            atlas_allocator: None,
            atlas_tiles: BTreeMap::new(),
            standalone_textures: BTreeMap::new(),
            standalone_bytes: 0,
            dummy_standalone_bind_group,
            gutter_scratch: Vec::new(),
            pending_ids_scratch: Vec::new(),
            released_scratch: Vec::new(),
        }
    }

    /// Reference to the active shelf atlas texture (`1×1` placeholder until first small-image upload).
    #[must_use]
    pub const fn atlas_texture(&self) -> &wgpu::Texture {
        &self.atlas_texture
    }

    /// Reference to the shared `1×1` fallback standalone bind group for `@group(1)`.
    #[must_use]
    pub const fn dummy_standalone_bind_group(&self) -> &wgpu::BindGroup {
        &self.dummy_standalone_bind_group
    }

    /// Looks up the `@group(1)` bind group for a context-namespaced standalone handle, falling back to the `1×1` dummy.
    #[must_use]
    pub fn standalone_bind_group(&self, key: ContextImageKey) -> &wgpu::BindGroup {
        self.standalone_textures
            .get(&key)
            .map_or(&self.dummy_standalone_bind_group, |entry| &entry.bind_group)
    }

    /// Total resident GPU image bytes (`4 MiB` / `16 MiB` if shelf atlas is allocated + standalone textures).
    #[must_use]
    pub const fn resident_bytes(&self) -> u64 {
        let atlas_bytes = if self.atlas_allocated {
            (self.atlas_dim as u64) * (self.atlas_dim as u64) * 4
        } else {
            0
        };
        atlas_bytes + self.standalone_bytes
    }

    /// Returns current GPU image cache telemetry.
    #[must_use]
    pub fn stats(&self) -> RaviaImageCacheStats {
        RaviaImageCacheStats {
            resident_bytes: self.resident_bytes(),
            budget_bytes: self.budget_bytes,
            atlas_image_count: self.atlas_tiles.len() as u32,
            standalone_image_count: self.standalone_textures.len() as u32,
            atlas_allocated: u32::from(self.atlas_allocated),
            reserved: 0,
        }
    }

    /// Updates the configured byte budget (`0` clamps to `1 MiB` minimum).
    pub fn set_budget_bytes(&mut self, max_bytes: u64) {
        self.budget_bytes = max_bytes.max(1024 * 1024);
    }

    /// Pre-pins all resident GPU handles referenced by `nodes` (including aliased [`crate::abi_m5a::NodeExt`]
    /// placeholder handles on [`ELEMENT_KIND_IMAGE`] nodes) and `canvas_commands` (`ImageRect`)
    /// for `current_frame` before `sync_from_store` uploads newly staged textures, preventing
    /// same-frame LRU eviction.
    pub fn pin_frame_handles(
        &mut self,
        context_id: u64,
        nodes: &[ElementNode],
        node_ext_indices: &[u16],
        node_exts: &[crate::abi_m5a::NodeExt],
        canvas_commands: &[crate::abi_m5b1::CanvasCommand],
        current_frame: u64,
    ) {
        if self.atlas_tiles.is_empty() && self.standalone_textures.is_empty() {
            return;
        }
        for (idx, node) in nodes.iter().enumerate() {
            if node.kind != ELEMENT_KIND_IMAGE {
                continue;
            }
            let handle = RaviaImageHandle {
                id: node.text_utf8_offset,
                generation: node.text_utf8_length,
            };
            self.pin_single_handle(context_id, handle, current_frame);
            if let Some(&one_based) = node_ext_indices.get(idx) {
                if one_based > 0 {
                    if let Some(ext) = node_exts.get(usize::from(one_based) - 1) {
                        self.pin_single_handle(
                            context_id,
                            ext.image_placeholder_handle(),
                            current_frame,
                        );
                    }
                }
            }
        }
        for cmd in canvas_commands {
            if cmd.op != crate::abi_m5b1::CANVAS_OP_IMAGE_RECT {
                continue;
            }
            let handle = RaviaImageHandle {
                id: cmd.u0,
                generation: cmd.u1,
            };
            self.pin_single_handle(context_id, handle, current_frame);
        }
    }

    #[inline]
    fn pin_single_handle(&mut self, context_id: u64, handle: RaviaImageHandle, current_frame: u64) {
        if !handle.is_valid() {
            return;
        }
        let key = ContextImageKey { context_id, handle };
        if let Some(tile) = self.atlas_tiles.get_mut(&key) {
            tile.last_used_frame = current_frame;
        } else if let Some(standalone) = self.standalone_textures.get_mut(&key) {
            standalone.last_used_frame = current_frame;
        }
    }

    /// Drains explicitly released handles and pending staged uploads from `store` onto the GPU.
    /// Returns `true` if `atlas_texture` was newly allocated or reset (requiring `@group(0)` rebuild).
    #[allow(clippy::too_many_lines)]
    pub fn sync_from_store(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        standalone_layout: &wgpu::BindGroupLayout,
        context_id: u64,
        store: &mut ImageStagingStore,
        current_frame: u64,
    ) -> bool {
        let mut atlas_recreated = false;

        // 1. Destroy explicitly released handles belonging to this context immediately.
        store.take_released_handles(&mut self.released_scratch);
        for i in 0..self.released_scratch.len() {
            let key = ContextImageKey {
                context_id,
                handle: self.released_scratch[i],
            };
            self.remove_entry_without_eviction_record(key);
        }

        // 2. Upload newly staged images and drop CPU staging bytes immediately upon GPU transfer
        //    (recycling the Vec capacity for animated standalone handles to keep ticks allocation-free).
        store.take_pending_uploads(&mut self.pending_ids_scratch);
        for i in 0..self.pending_ids_scratch.len() {
            let id = self.pending_ids_scratch[i];
            let Some(entry) = store.get_mut(id) else {
                continue;
            };
            if !entry.has_pending_upload {
                continue;
            }
            entry.has_pending_upload = false;
            let Some(rgba) = entry.pending_rgba8.take() else {
                continue;
            };
            let handle = entry.handle;
            let key = ContextImageKey { context_id, handle };
            let dec_w = entry.decoded_width;
            let dec_h = entry.decoded_height;
            let nat_w = entry.natural_width;
            let nat_h = entry.natural_height;
            let phys_w = entry.physical_width;
            let phys_h = entry.physical_height;
            let pixel_format = entry.pixel_format;
            let force_standalone = entry.force_standalone;

            if dec_w == 0
                || dec_h == 0
                || phys_w > self.max_texture_dim
                || phys_h > self.max_texture_dim
            {
                store.record_failed(handle);
                continue;
            }

            let outcome = if !force_standalone
                && pixel_format == crate::image_cache::ImagePixelFormat::Rgba8
                && dec_w <= IMAGE_ATLAS_TILE_MAX_DIM
                && dec_h <= IMAGE_ATLAS_TILE_MAX_DIM
            {
                let (ok, recreated) = self.upload_atlas_tile(
                    device,
                    queue,
                    store,
                    key,
                    nat_w,
                    nat_h,
                    dec_w,
                    dec_h,
                    &rgba,
                    current_frame,
                );
                atlas_recreated |= recreated;
                if ok {
                    super::image_atlas_compressed::UploadOutcome::Uploaded
                } else {
                    let (fallback_ok, fallback_recreated) = self.upload_standalone(
                        device,
                        queue,
                        standalone_layout,
                        store,
                        key,
                        nat_w,
                        nat_h,
                        dec_w,
                        dec_h,
                        &rgba,
                        current_frame,
                    );
                    atlas_recreated |= fallback_recreated;
                    if fallback_ok {
                        super::image_atlas_compressed::UploadOutcome::Uploaded
                    } else {
                        super::image_atlas_compressed::UploadOutcome::TransientEvicted
                    }
                }
            } else {
                let (res, recreated) = self.upload_or_update_standalone_entry(
                    device,
                    queue,
                    standalone_layout,
                    store,
                    key,
                    nat_w,
                    nat_h,
                    dec_w,
                    dec_h,
                    phys_w,
                    phys_h,
                    pixel_format,
                    &rgba,
                    current_frame,
                );
                atlas_recreated |= recreated;
                res
            };

            match outcome {
                super::image_atlas_compressed::UploadOutcome::Uploaded => {
                    if let Some(entry_mut) = store.get_mut(id) {
                        entry_mut.uploaded_renderer_id = self.renderer_id;
                        if force_standalone
                            && pixel_format == crate::image_cache::ImagePixelFormat::Rgba8
                        {
                            // Keep capacity warm so animated `update_rgba8` ticks allocate 0 bytes.
                            entry_mut.pending_rgba8 = Some(rgba);
                        }
                    }
                }
                super::image_atlas_compressed::UploadOutcome::TransientEvicted => {
                    store.record_evicted(handle);
                }
                super::image_atlas_compressed::UploadOutcome::PermanentFailed => {
                    store.record_failed(handle);
                }
            }
        }

        atlas_recreated
    }

    /// Resolves a handle for the current frame, pinning it (`last_used_frame = current_frame`).
    /// Returns `None` if evicted or unknown to this renderer (recording eviction for C# recovery).
    pub fn resolve_and_pin(
        &mut self,
        context_id: u64,
        handle: RaviaImageHandle,
        current_frame: u64,
        store: &mut ImageStagingStore,
    ) -> Option<ResolvedImage> {
        if !handle.is_valid() {
            return None;
        }
        let key = ContextImageKey { context_id, handle };
        if let Some(tile) = self.atlas_tiles.get_mut(&key) {
            tile.last_used_frame = current_frame;
            return Some(ResolvedImage {
                natural_width: tile.natural_width,
                natural_height: tile.natural_height,
                uv_rect: tile.uv_rect,
                is_standalone: false,
            });
        }
        if let Some(standalone) = self.standalone_textures.get_mut(&key) {
            standalone.last_used_frame = current_frame;
            return Some(ResolvedImage {
                natural_width: standalone.natural_width,
                natural_height: standalone.natural_height,
                uv_rect: standalone.uv_rect,
                is_standalone: true,
            });
        }

        // Handle is either evicted or belonged to a different renderer; notify C# to re-stage
        // unless it was already recorded as a permanent GPU upload failure in this frame.
        if !store.is_failed(handle) {
            store.record_evicted(handle);
        }
        None
    }

    /// Trims GPU image memory.
    ///
    /// - `aggressive == false`: evicts strictly entries with `last_used_frame < current_frame`,
    ///   and resets the shelf atlas to `1×1` if zero atlas tiles remain.
    /// - `aggressive == true`: unconditionally drops ALL standalone textures AND resets the shelf
    ///   atlas to `1×1` (`resident_bytes == 0`), recording evicted handles belonging to `context_id`
    ///   into `store` (other contexts detect eviction on their next `resolve_and_pin`).
    ///
    /// Returns `(atlas_recreated, evicted_any)`.
    pub fn trim(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        context_id: u64,
        store: &mut ImageStagingStore,
        current_frame: u64,
        aggressive: bool,
    ) -> (bool, bool) {
        if aggressive {
            let had_any = self.atlas_allocated
                || !self.atlas_tiles.is_empty()
                || !self.standalone_textures.is_empty();
            for key in self.atlas_tiles.keys().copied() {
                if key.context_id == context_id {
                    store.record_evicted(key.handle);
                }
            }
            for key in self.standalone_textures.keys().copied() {
                if key.context_id == context_id {
                    store.record_evicted(key.handle);
                }
            }
            self.atlas_tiles.clear();
            self.standalone_textures.clear();
            self.standalone_bytes = 0;
            self.atlas_allocator = None;

            let atlas_recreated = if self.atlas_allocated {
                self.reset_atlas_to_placeholder(device, queue);
                true
            } else {
                false
            };
            return (atlas_recreated, had_any);
        }

        let mut evicted_any = false;

        let stale_standalone: Vec<ContextImageKey> = self
            .standalone_textures
            .iter()
            .filter(|(_, e)| e.last_used_frame < current_frame)
            .map(|(k, _)| *k)
            .collect();
        for key in stale_standalone {
            if let Some(entry) = self.standalone_textures.remove(&key) {
                self.standalone_bytes = self.standalone_bytes.saturating_sub(entry.byte_size);
                if key.context_id == context_id {
                    store.record_evicted(key.handle);
                }
                evicted_any = true;
            }
        }

        let stale_tiles: Vec<ContextImageKey> = self
            .atlas_tiles
            .iter()
            .filter(|(_, e)| e.last_used_frame < current_frame)
            .map(|(k, _)| *k)
            .collect();
        for key in stale_tiles {
            if let Some(tile) = self.atlas_tiles.remove(&key) {
                if let Some(alloc) = self.atlas_allocator.as_mut() {
                    alloc.deallocate(tile.alloc_id);
                }
                if key.context_id == context_id {
                    store.record_evicted(key.handle);
                }
                evicted_any = true;
            }
        }

        let atlas_recreated = if self.atlas_allocated && self.atlas_tiles.is_empty() {
            self.atlas_allocator = None;
            self.reset_atlas_to_placeholder(device, queue);
            true
        } else {
            false
        };

        (atlas_recreated, evicted_any)
    }

    /// Releases all GPU image cache entries (shelf atlas tiles and standalone textures) owned by
    /// `context_id` when that context is detached/disposed from a shared renderer, and records
    /// every removed handle into `store` so a still-live context re-stages images immediately on
    /// reattach without rendering missing frames.
    ///
    /// Returns `(atlas_recreated, removed_any)`.
    pub fn detach_context(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        context_id: u64,
        store: &mut ImageStagingStore,
    ) -> (bool, bool) {
        let mut removed_any = false;

        let owned_standalone: Vec<ContextImageKey> = self
            .standalone_textures
            .keys()
            .copied()
            .filter(|key| key.context_id == context_id)
            .collect();
        for key in owned_standalone {
            if let Some(entry) = self.standalone_textures.remove(&key) {
                self.standalone_bytes = self.standalone_bytes.saturating_sub(entry.byte_size);
                store.record_evicted(key.handle);
                removed_any = true;
            }
        }

        let owned_tiles: Vec<ContextImageKey> = self
            .atlas_tiles
            .keys()
            .copied()
            .filter(|key| key.context_id == context_id)
            .collect();
        for key in owned_tiles {
            if let Some(tile) = self.atlas_tiles.remove(&key) {
                if let Some(alloc) = self.atlas_allocator.as_mut() {
                    alloc.deallocate(tile.alloc_id);
                }
                store.record_evicted(key.handle);
                removed_any = true;
            }
        }

        let atlas_recreated = if self.atlas_allocated && self.atlas_tiles.is_empty() {
            self.atlas_allocator = None;
            self.reset_atlas_to_placeholder(device, queue);
            true
        } else {
            false
        };

        (atlas_recreated, removed_any)
    }

    #[allow(clippy::too_many_arguments)]
    fn upload_atlas_tile(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        store: &mut ImageStagingStore,
        key: ContextImageKey,
        nat_w: u32,
        nat_h: u32,
        dec_w: u32,
        dec_h: u32,
        rgba: &[u8],
        current_frame: u64,
    ) -> (bool, bool) {
        let mut atlas_recreated = if self.atlas_allocated {
            false
        } else {
            let _ = self.evict_for_budget(
                device,
                queue,
                IMAGE_ATLAS_INITIAL_BYTES,
                current_frame,
                key.context_id,
                store,
            );
            let init_dim = IMAGE_ATLAS_INITIAL_DIM.min(self.max_texture_dim);
            self.atlas_texture =
                create_rgba8_texture(device, init_dim, init_dim, "ravia_image_shelf_atlas", true);
            self.atlas_allocator = Some(BucketedAtlasAllocator::new(size2(
                init_dim.cast_signed(),
                init_dim.cast_signed(),
            )));
            self.atlas_dim = init_dim;
            self.atlas_allocated = true;
            true
        };

        let alloc_w = (dec_w + 2).cast_signed();
        let alloc_h = (dec_h + 2).cast_signed();
        let mut tried_grow = false;
        let allocation = loop {
            if let Some(alloc) = self
                .atlas_allocator
                .as_mut()
                .and_then(|a| a.allocate(size2(alloc_w, alloc_h)))
            {
                break Some(alloc);
            }
            if !tried_grow
                && self.atlas_dim < IMAGE_ATLAS_DIM.min(self.max_texture_dim)
                && self.try_grow_atlas_to_max(device, queue, current_frame, key.context_id, store)
            {
                tried_grow = true;
                atlas_recreated = true;
                continue;
            }
            tried_grow = true;
            if !self.evict_one_oldest_atlas_tile(current_frame, key.context_id, store) {
                break None;
            }
        };

        let Some(alloc) = allocation else {
            return (false, atlas_recreated);
        };

        let padded_w = dec_w + 2;
        let padded_h = dec_h + 2;
        build_edge_replicated_tile(rgba, dec_w, dec_h, &mut self.gutter_scratch);

        queue.write_texture(
            wgpu::TexelCopyTextureInfo {
                texture: &self.atlas_texture,
                mip_level: 0,
                origin: wgpu::Origin3d {
                    x: alloc.rectangle.min.x as u32,
                    y: alloc.rectangle.min.y as u32,
                    z: 0,
                },
                aspect: wgpu::TextureAspect::All,
            },
            &self.gutter_scratch,
            wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(padded_w * 4),
                rows_per_image: Some(padded_h),
            },
            wgpu::Extent3d {
                width: padded_w,
                height: padded_h,
                depth_or_array_layers: 1,
            },
        );

        let inv = 1.0 / (self.atlas_dim as f32);
        let ax = alloc.rectangle.min.x as f32;
        let ay = alloc.rectangle.min.y as f32;
        // Half-texel-inset UVs inside the 1 px edge-replicated tile (zero dark or neighbor fringes).
        let u0 = (ax + 1.5) * inv;
        let v0 = (ay + 1.5) * inv;
        let u1 = (ax + 1.0 + (dec_w as f32) - 0.5).max(ax + 1.5) * inv;
        let v1 = (ay + 1.0 + (dec_h as f32) - 0.5).max(ay + 1.5) * inv;

        self.atlas_tiles.insert(
            key,
            AtlasTileEntry {
                alloc_id: alloc.id,
                natural_width: nat_w,
                natural_height: nat_h,
                uv_rect: [u0, v0, u1, v1],
                last_used_frame: current_frame,
            },
        );
        (true, atlas_recreated)
    }

    #[allow(clippy::too_many_arguments)]
    pub(super) fn upload_standalone(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        standalone_layout: &wgpu::BindGroupLayout,
        store: &mut ImageStagingStore,
        key: ContextImageKey,
        nat_w: u32,
        nat_h: u32,
        dec_w: u32,
        dec_h: u32,
        rgba: &[u8],
        current_frame: u64,
    ) -> (bool, bool) {
        let byte_size = u64::from(dec_w) * u64::from(dec_h) * 4;
        let atlas_recreated = self.evict_for_budget(
            device,
            queue,
            byte_size,
            current_frame,
            key.context_id,
            store,
        );

        let texture = create_rgba8_texture(device, dec_w, dec_h, "ravia_image_standalone", false);
        write_rgba8_full(queue, &texture, dec_w, dec_h, rgba);
        let view = texture.create_view(&wgpu::TextureViewDescriptor::default());
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("ravia_image_standalone_bg"),
            layout: standalone_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: wgpu::BindingResource::TextureView(&view),
            }],
        });

        self.standalone_bytes = self.standalone_bytes.saturating_add(byte_size);
        self.standalone_textures.insert(
            key,
            StandaloneEntry {
                texture,
                bind_group,
                natural_width: nat_w,
                natural_height: nat_h,
                phys_width: dec_w,
                phys_height: dec_h,
                pixel_format: crate::image_cache::ImagePixelFormat::Rgba8,
                uv_rect: [0.0, 0.0, 1.0, 1.0],
                byte_size,
                last_used_frame: current_frame,
            },
        );
        (true, atlas_recreated)
    }

    fn try_grow_atlas_to_max(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        current_frame: u64,
        active_context_id: u64,
        store: &mut ImageStagingStore,
    ) -> bool {
        let old_dim = self.atlas_dim;
        let new_dim = IMAGE_ATLAS_DIM.min(self.max_texture_dim);
        if !self.atlas_allocated || old_dim == 0 || new_dim <= old_dim {
            return false;
        }

        let old_bytes = u64::from(old_dim) * u64::from(old_dim) * 4;
        let new_bytes = u64::from(new_dim) * u64::from(new_dim) * 4;
        let delta_bytes = new_bytes.saturating_sub(old_bytes);

        // Verify the grown atlas plus currently pinned standalone textures can actually fit before
        // evicting any unpinned standalone textures from prior frames.
        let pinned_standalone_bytes: u64 = self
            .standalone_textures
            .values()
            .filter(|e| e.last_used_frame >= current_frame)
            .map(|e| e.byte_size)
            .sum();
        if new_bytes.saturating_add(pinned_standalone_bytes) > self.budget_bytes {
            return false;
        }

        self.evict_standalone_for_budget(delta_bytes, current_frame, active_context_id, store);
        if self.resident_bytes().saturating_add(delta_bytes) > self.budget_bytes {
            return false;
        }

        let Some(allocator) = self.atlas_allocator.as_mut() else {
            return false;
        };

        let new_texture =
            create_rgba8_texture(device, new_dim, new_dim, "ravia_image_shelf_atlas", true);
        let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
            label: Some("ravia_image_atlas_grow_copy"),
        });
        encoder.copy_texture_to_texture(
            wgpu::TexelCopyTextureInfo {
                texture: &self.atlas_texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            wgpu::TexelCopyTextureInfo {
                texture: &new_texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            wgpu::Extent3d {
                width: old_dim,
                height: old_dim,
                depth_or_array_layers: 1,
            },
        );
        queue.submit(std::iter::once(encoder.finish()));

        allocator.grow(size2(new_dim.cast_signed(), new_dim.cast_signed()));
        let uv_scale = (old_dim as f32) / (new_dim as f32);
        for tile in self.atlas_tiles.values_mut() {
            tile.uv_rect[0] *= uv_scale;
            tile.uv_rect[1] *= uv_scale;
            tile.uv_rect[2] *= uv_scale;
            tile.uv_rect[3] *= uv_scale;
        }
        self.atlas_texture = new_texture;
        self.atlas_dim = new_dim;
        true
    }

    fn evict_standalone_for_budget(
        &mut self,
        incoming_bytes: u64,
        current_frame: u64,
        active_context_id: u64,
        store: &mut ImageStagingStore,
    ) {
        while self.resident_bytes().saturating_add(incoming_bytes) > self.budget_bytes {
            let oldest = self
                .standalone_textures
                .iter()
                .filter(|(_, e)| e.last_used_frame < current_frame)
                .min_by_key(|(k, e)| (e.last_used_frame, *k))
                .map(|(k, _)| *k);
            let Some(victim) = oldest else {
                break;
            };
            if let Some(entry) = self.standalone_textures.remove(&victim) {
                self.standalone_bytes = self.standalone_bytes.saturating_sub(entry.byte_size);
                if victim.context_id == active_context_id {
                    store.record_evicted(victim.handle);
                }
            }
        }
    }

    pub(super) fn evict_for_budget(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        incoming_bytes: u64,
        current_frame: u64,
        active_context_id: u64,
        store: &mut ImageStagingStore,
    ) -> bool {
        self.evict_standalone_for_budget(incoming_bytes, current_frame, active_context_id, store);

        // If standalone eviction alone did not satisfy `budget_bytes`, reclaim an idle
        // shelf atlas when zero atlas tiles are pinned by `current_frame`.
        if self.resident_bytes().saturating_add(incoming_bytes) > self.budget_bytes
            && self.atlas_allocated
            && self
                .atlas_tiles
                .values()
                .all(|t| t.last_used_frame < current_frame)
        {
            for key in self.atlas_tiles.keys().copied() {
                if key.context_id == active_context_id {
                    store.record_evicted(key.handle);
                }
            }
            self.atlas_tiles.clear();
            self.atlas_allocator = None;
            self.reset_atlas_to_placeholder(device, queue);
            return true;
        }

        false
    }

    fn evict_one_oldest_atlas_tile(
        &mut self,
        current_frame: u64,
        active_context_id: u64,
        store: &mut ImageStagingStore,
    ) -> bool {
        let oldest = self
            .atlas_tiles
            .iter()
            .filter(|(_, e)| e.last_used_frame < current_frame)
            .min_by_key(|(k, e)| (e.last_used_frame, *k))
            .map(|(k, _)| *k);
        let Some(victim) = oldest else {
            return false;
        };
        if let Some(tile) = self.atlas_tiles.remove(&victim) {
            if let Some(alloc) = self.atlas_allocator.as_mut() {
                alloc.deallocate(tile.alloc_id);
            }
            if victim.context_id == active_context_id {
                store.record_evicted(victim.handle);
            }
            return true;
        }
        false
    }

    pub(super) fn remove_entry_without_eviction_record(&mut self, key: ContextImageKey) {
        if let Some(tile) = self.atlas_tiles.remove(&key) {
            if let Some(alloc) = self.atlas_allocator.as_mut() {
                alloc.deallocate(tile.alloc_id);
            }
        }
        if let Some(standalone) = self.standalone_textures.remove(&key) {
            self.standalone_bytes = self.standalone_bytes.saturating_sub(standalone.byte_size);
        }
    }

    fn reset_atlas_to_placeholder(&mut self, device: &wgpu::Device, queue: &wgpu::Queue) {
        self.atlas_texture =
            create_rgba8_texture(device, 1, 1, "ravia_image_atlas_placeholder", false);
        let zero_px = [0_u8; 4];
        write_rgba8_full(queue, &self.atlas_texture, 1, 1, &zero_px);
        self.atlas_allocated = false;
        self.atlas_dim = 0;
    }
}

/// Copies `w × h` `RGBA8` pixels into a `(w + 2) × (h + 2)` buffer replicating edge texels into
/// the 1 px gutter rim so bilinear filtering never samples transparent zeros or neighboring tiles.
fn build_edge_replicated_tile(src: &[u8], w: u32, h: u32, out: &mut Vec<u8>) {
    let sw = w as usize;
    let sh = h as usize;
    let pw = sw + 2;
    let ph = sh + 2;
    let total = pw * ph * 4;
    out.resize(total, 0);

    for py in 0..ph {
        let sy = py.saturating_sub(1).min(sh - 1);
        let src_row = &src[sy * sw * 4..(sy + 1) * sw * 4];
        let dst_row = &mut out[py * pw * 4..(py + 1) * pw * 4];
        // Left gutter = first pixel of row.
        dst_row[0..4].copy_from_slice(&src_row[0..4]);
        // Center span = exact row pixels.
        dst_row[4..(sw + 1) * 4].copy_from_slice(src_row);
        // Right gutter = last pixel of row.
        dst_row[(sw + 1) * 4..(sw + 2) * 4].copy_from_slice(&src_row[(sw - 1) * 4..sw * 4]);
    }
}
