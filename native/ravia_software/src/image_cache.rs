//! Frame-pinned bounded CPU image cache (`<= 48 MiB` default) and `<Image>` software blitter.
//!
//! Drains [`ImageStagingStore`] identically to `gpu/image_atlas.rs` without touching `wgpu`,
//! premultiplying straight `RGBA8` once on ingest, reusing `pending_rgba8` capacity for animated
//! standalone handles, and rendering a documented substitute card for GPU-compressed (`BC7`/`ASTC`)
//! handles without triggering `record_failed` re-decode loops.

use std::collections::BTreeMap;
use std::sync::atomic::{AtomicU64, Ordering};

use ravia_frame::abi::{
    ElementNode, RaviaImageCacheStats, RaviaImageHandle, ThemePalette, ValidatedFramePacket,
    ELEMENT_KIND_IMAGE, IMAGE_FIT_COVER, IMAGE_FIT_NONE,
};
use ravia_frame::abi_m14::CPU_DEFAULT_IMAGE_CACHE_BYTES;
use ravia_frame::abi_m5a::NodeExt;
use ravia_frame::abi_m5a2::ImageCrop;
use ravia_frame::abi_m5b1::CanvasCommand;
use ravia_geometry::snap::PhysicalRect;
use ravia_images::image_cache::{ImagePixelFormat, ImageStagingStore};
use ravia_paint::paint_common::{
    compute_fitted_image_rect_and_uv, compute_media_box, ContextImageKey,
};
use ravia_paint::transform::Transform2D;
use ravia_text::atlas_color::premultiply_rgba8_in_place;

use super::raster::{
    build_rounded_rect_path, clamp_clip_bounds, radii_are_zero, solid_paint_blended,
    to_skia_transform, transformed_rect_aabb, ClipMaskPool, MaskOutcome,
};

/// Minimum configurable CPU image cache byte budget (`1 MiB`), matching `ImageGpuCache`.
pub const MIN_CPU_IMAGE_CACHE_BYTES: u64 = 1024 * 1024;

static NEXT_SOFTWARE_RENDERER_ID: AtomicU64 = AtomicU64::new(1 << 62);

enum CpuImagePayload {
    Rgba8Premul {
        pixels: Vec<u8>,
        width: u32,
        height: u32,
    },
    CompressedSubstitute {
        format: ImagePixelFormat,
    },
}

struct CpuImageEntry {
    natural_width: u32,
    natural_height: u32,
    payload: CpuImagePayload,
    byte_size: u64,
    last_used_frame: u64,
}

/// Frame-pinned bounded LRU CPU image cache owned by [`super::RaviaSoftware`].
pub struct ImageCpuCache {
    renderer_id: u64,
    budget_bytes: u64,
    resident_bytes: u64,
    mutation_epoch: u64,
    entries: BTreeMap<ContextImageKey, CpuImageEntry>,
    pending_ids_scratch: Vec<u32>,
    released_scratch: Vec<RaviaImageHandle>,
    evict_keys_scratch: Vec<ContextImageKey>,
}

impl ImageCpuCache {
    /// Creates a bounded CPU image cache (`0` maps to [`CPU_DEFAULT_IMAGE_CACHE_BYTES`] = `48 MiB`,
    /// otherwise clamped to `>= 1 MiB`).
    #[must_use]
    pub fn new(max_image_cache_bytes: u64) -> Self {
        let budget_bytes = if max_image_cache_bytes == 0 {
            CPU_DEFAULT_IMAGE_CACHE_BYTES
        } else {
            max_image_cache_bytes.max(MIN_CPU_IMAGE_CACHE_BYTES)
        };
        Self {
            renderer_id: NEXT_SOFTWARE_RENDERER_ID.fetch_add(1, Ordering::Relaxed),
            budget_bytes,
            resident_bytes: 0,
            mutation_epoch: 0,
            entries: BTreeMap::new(),
            pending_ids_scratch: Vec::new(),
            released_scratch: Vec::new(),
            evict_keys_scratch: Vec::new(),
        }
    }

    /// Monotonic counter incremented on every upload, release, eviction, trim, or context detach.
    #[must_use]
    pub const fn mutation_epoch(&self) -> u64 {
        self.mutation_epoch
    }

    #[inline]
    const fn bump_mutation_epoch(&mut self) {
        self.mutation_epoch = self.mutation_epoch.wrapping_add(1);
    }

    /// Updates the configured byte budget (clamped to `>= 1 MiB`).
    pub fn set_budget_bytes(&mut self, max_bytes: u64) {
        self.budget_bytes = max_bytes.max(MIN_CPU_IMAGE_CACHE_BYTES);
    }

    /// Returns current bounded CPU image cache telemetry.
    #[must_use]
    pub fn stats(&self) -> RaviaImageCacheStats {
        RaviaImageCacheStats {
            resident_bytes: self.resident_bytes,
            budget_bytes: self.budget_bytes,
            atlas_image_count: 0,
            standalone_image_count: self.entries.len() as u32,
            atlas_allocated: 0,
            reserved: 0,
        }
    }

    /// Pre-pins handles referenced by this frame so LRU eviction never drops an active image.
    pub fn pin_frame_handles(
        &mut self,
        context_id: u64,
        nodes: &[ElementNode],
        node_ext_indices: &[u16],
        node_exts: &[NodeExt],
        canvas_commands: &[CanvasCommand],
        current_frame: u64,
    ) {
        for (i, node) in nodes.iter().enumerate() {
            if node.kind == ELEMENT_KIND_IMAGE {
                let h = node.image_handle();
                if h.is_valid() {
                    self.touch_handle(context_id, h, current_frame);
                }
            }
            if let Some(&ext_idx) = node_ext_indices.get(i) {
                if ext_idx > 0 {
                    if let Some(ext) = node_exts.get(usize::from(ext_idx) - 1) {
                        let ph = ext.image_placeholder_handle();
                        if ph.is_valid() {
                            self.touch_handle(context_id, ph, current_frame);
                        }
                    }
                }
            }
        }
        for cmd in canvas_commands {
            if cmd.op == ravia_frame::abi_m5b1::CANVAS_OP_IMAGE_RECT {
                let h = RaviaImageHandle {
                    id: cmd.u0,
                    generation: cmd.u1,
                };
                if h.is_valid() {
                    self.touch_handle(context_id, h, current_frame);
                }
            }
        }
    }

    fn touch_handle(&mut self, context_id: u64, handle: RaviaImageHandle, current_frame: u64) {
        let key = ContextImageKey { context_id, handle };
        if let Some(entry) = self.entries.get_mut(&key) {
            entry.last_used_frame = current_frame;
        }
    }

    /// Drains released and pending staged images from `store` into this CPU cache.
    #[allow(clippy::too_many_lines)]
    pub fn sync_from_store(
        &mut self,
        context_id: u64,
        store: &mut ImageStagingStore,
        current_frame: u64,
    ) {
        store.take_released_handles(&mut self.released_scratch);
        for &handle in &self.released_scratch {
            let key = ContextImageKey { context_id, handle };
            if let Some(removed) = self.entries.remove(&key) {
                self.resident_bytes = self.resident_bytes.saturating_sub(removed.byte_size);
                self.mutation_epoch = self.mutation_epoch.wrapping_add(1);
            }
        }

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
            let Some(mut rgba) = entry.pending_rgba8.take() else {
                continue;
            };
            let handle = entry.handle;
            let key = ContextImageKey { context_id, handle };
            let dec_w = entry.decoded_width;
            let dec_h = entry.decoded_height;
            let nat_w = entry.natural_width;
            let nat_h = entry.natural_height;
            let pixel_format = entry.pixel_format;
            let force_standalone = entry.force_standalone;

            if dec_w == 0 || dec_h == 0 {
                store.record_failed(handle);
                continue;
            }

            if pixel_format != ImagePixelFormat::Rgba8 {
                // GPU-compressed (`BC7`/`ASTC`) payload: drop raw blocks, store `0 B` substitute
                // metadata, and NEVER call `store.record_failed(handle)` so no re-decode loop occurs.
                if let Some(prev) = self.entries.remove(&key) {
                    self.resident_bytes = self.resident_bytes.saturating_sub(prev.byte_size);
                }
                self.entries.insert(
                    key,
                    CpuImageEntry {
                        natural_width: nat_w,
                        natural_height: nat_h,
                        payload: CpuImagePayload::CompressedSubstitute {
                            format: pixel_format,
                        },
                        byte_size: 0,
                        last_used_frame: current_frame,
                    },
                );
                if let Some(entry_mut) = store.get_mut(id) {
                    entry_mut.uploaded_renderer_id = self.renderer_id;
                }
                self.bump_mutation_epoch();
                continue;
            }

            let expected_bytes = (dec_w as usize)
                .checked_mul(dec_h as usize)
                .and_then(|px| px.checked_mul(4));
            if expected_bytes != Some(rgba.len()) {
                store.record_failed(handle);
                continue;
            }
            let new_byte_size = rgba.len() as u64;
            if new_byte_size > self.budget_bytes {
                store.record_failed(handle);
                continue;
            }

            let existing_bytes = self.entries.get(&key).map_or(0, |e| e.byte_size);
            let net_added = new_byte_size.saturating_sub(existing_bytes);
            let budget_ok = if net_added == 0 && existing_bytes > 0 {
                true
            } else {
                self.evict_for_budget(net_added, key, context_id, store, current_frame)
            };
            if !budget_ok {
                if let Some(prev) = self.entries.remove(&key) {
                    self.resident_bytes = self.resident_bytes.saturating_sub(prev.byte_size);
                    self.bump_mutation_epoch();
                }
                if force_standalone {
                    if let Some(entry_mut) = store.get_mut(id) {
                        entry_mut.pending_rgba8 = Some(rgba);
                    }
                }
                store.record_evicted(handle);
                continue;
            }

            if force_standalone {
                // Animated standalone handle: copy into reusable CPU entry Vec, premultiply there,
                // and restore `entry.pending_rgba8 = Some(rgba)` so future ticks allocate 0 bytes.
                let mut recycled = match self.entries.remove(&key) {
                    Some(prev) => {
                        self.resident_bytes = self.resident_bytes.saturating_sub(prev.byte_size);
                        match prev.payload {
                            CpuImagePayload::Rgba8Premul { pixels, .. } => pixels,
                            CpuImagePayload::CompressedSubstitute { .. } => Vec::new(),
                        }
                    }
                    None => Vec::new(),
                };
                recycled.clear();
                recycled.extend_from_slice(&rgba);
                premultiply_rgba8_in_place(&mut recycled);
                self.resident_bytes = self.resident_bytes.saturating_add(new_byte_size);
                self.entries.insert(
                    key,
                    CpuImageEntry {
                        natural_width: nat_w,
                        natural_height: nat_h,
                        payload: CpuImagePayload::Rgba8Premul {
                            pixels: recycled,
                            width: dec_w,
                            height: dec_h,
                        },
                        byte_size: new_byte_size,
                        last_used_frame: current_frame,
                    },
                );
                if let Some(entry_mut) = store.get_mut(id) {
                    entry_mut.uploaded_renderer_id = self.renderer_id;
                    entry_mut.pending_rgba8 = Some(rgba);
                }
            } else {
                // Static handle: zero-copy move `rgba` and premultiply in place.
                if let Some(prev) = self.entries.remove(&key) {
                    self.resident_bytes = self.resident_bytes.saturating_sub(prev.byte_size);
                }
                premultiply_rgba8_in_place(&mut rgba);
                self.resident_bytes = self.resident_bytes.saturating_add(new_byte_size);
                self.entries.insert(
                    key,
                    CpuImageEntry {
                        natural_width: nat_w,
                        natural_height: nat_h,
                        payload: CpuImagePayload::Rgba8Premul {
                            pixels: rgba,
                            width: dec_w,
                            height: dec_h,
                        },
                        byte_size: new_byte_size,
                        last_used_frame: current_frame,
                    },
                );
                if let Some(entry_mut) = store.get_mut(id) {
                    entry_mut.uploaded_renderer_id = self.renderer_id;
                }
            }
            self.bump_mutation_epoch();
        }

        // Enforce lowered `budget_bytes` (`set_budget_bytes`) even when 0 new images uploaded.
        if self.resident_bytes > self.budget_bytes {
            let _ = self.evict_for_budget(
                0,
                ContextImageKey {
                    context_id: u64::MAX,
                    handle: RaviaImageHandle {
                        id: 0,
                        generation: 0,
                    },
                },
                context_id,
                store,
                current_frame,
            );
        }
    }

    fn evict_for_budget(
        &mut self,
        additional_bytes: u64,
        exclude_key: ContextImageKey,
        context_id: u64,
        store: &mut ImageStagingStore,
        current_frame: u64,
    ) -> bool {
        while self.resident_bytes.saturating_add(additional_bytes) > self.budget_bytes {
            // Strictly filter `byte_size > 0 && last_used_frame < current_frame && *k != exclude_key`
            // so `0 B` compressed substitutes never loop and a growing entry never self-evicts.
            let victim = self
                .entries
                .iter()
                .filter(|(k, e)| {
                    **k != exclude_key && e.byte_size > 0 && e.last_used_frame < current_frame
                })
                .min_by_key(|(_, e)| e.last_used_frame)
                .map(|(k, _)| *k);
            let Some(key) = victim else {
                return false;
            };
            if let Some(removed) = self.entries.remove(&key) {
                self.resident_bytes = self.resident_bytes.saturating_sub(removed.byte_size);
                if key.context_id == context_id {
                    store.record_evicted(key.handle);
                }
                self.bump_mutation_epoch();
            }
        }
        true
    }

    /// Trims cached CPU images (`aggressive == true` drops all entries; `false` evicts entries
    /// older than `current_frame`).
    pub fn trim(
        &mut self,
        context_id: u64,
        store: &mut ImageStagingStore,
        current_frame: u64,
        aggressive: bool,
    ) {
        if aggressive {
            let had_entries = !self.entries.is_empty();
            for key in self.entries.keys().copied() {
                if key.context_id == context_id {
                    store.record_evicted(key.handle);
                }
            }
            self.entries.clear();
            self.resident_bytes = 0;
            if had_entries {
                self.bump_mutation_epoch();
            }
            return;
        }

        self.evict_keys_scratch.clear();
        for (key, entry) in &self.entries {
            if entry.last_used_frame < current_frame {
                self.evict_keys_scratch.push(*key);
            }
        }
        for i in 0..self.evict_keys_scratch.len() {
            let key = self.evict_keys_scratch[i];
            if let Some(removed) = self.entries.remove(&key) {
                self.resident_bytes = self.resident_bytes.saturating_sub(removed.byte_size);
                if key.context_id == context_id {
                    store.record_evicted(key.handle);
                }
                self.bump_mutation_epoch();
            }
        }
    }

    /// Detaches all entries owned by `context_id`, freeing memory and recording evictions.
    pub fn detach_context(&mut self, context_id: u64, store: &mut ImageStagingStore) {
        self.evict_keys_scratch.clear();
        for key in self.entries.keys().copied() {
            if key.context_id == context_id {
                self.evict_keys_scratch.push(key);
            }
        }
        for i in 0..self.evict_keys_scratch.len() {
            let key = self.evict_keys_scratch[i];
            if let Some(removed) = self.entries.remove(&key) {
                self.resident_bytes = self.resident_bytes.saturating_sub(removed.byte_size);
                store.record_evicted(key.handle);
                self.bump_mutation_epoch();
            }
        }
    }

    fn resolve_and_pin(
        &mut self,
        context_id: u64,
        handle: RaviaImageHandle,
        current_frame: u64,
        store: &mut ImageStagingStore,
    ) -> Option<&CpuImageEntry> {
        if !handle.is_valid() {
            return None;
        }
        let key = ContextImageKey { context_id, handle };
        if let Some(entry) = self.entries.get_mut(&key) {
            entry.last_used_frame = current_frame;
            return self.entries.get(&key);
        }
        if !store.is_failed(handle) {
            store.record_evicted(handle);
        }
        None
    }
}

/// Renders an `<Image>` node (including placeholder crossfade, `ImageFit`, `ImageCrop`, `inner_radii`
/// rounded clipping, and documented compressed substitute cards) into `pixmap`.
#[allow(clippy::too_many_arguments)]
pub fn render_node_image(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    image_cache: &mut ImageCpuCache,
    context_id: u64,
    images: &mut ImageStagingStore,
    packet: &ValidatedFramePacket<'_>,
    node_index: usize,
    borders_px: [f32; 4],
    outer_radii_px: [f32; 4],
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    effective_opacity: f32,
    current_frame: u64,
    palette: &ThemePalette,
) -> u32 {
    let _ = palette;
    let node = &packet.nodes[node_index];
    let final_handle = node.image_handle();
    let (placeholder_handle, crossfade_alpha, is_synthetic_placeholder) =
        packet.node_image_crossfade(node_index);
    if !final_handle.is_valid() && !placeholder_handle.is_valid() {
        return 0;
    }

    let Some((local_content_phys, _, inner_radii, img_clip)) = compute_media_box(
        packet,
        node_index,
        borders_px,
        outer_radii_px,
        clip_rect_px,
        transform,
        false,
        transform.is_sheared_or_flipped(),
    ) else {
        return 0;
    };

    let style = &node.style;
    let crop = packet.node_image_crop(node_index);
    let mut drawn = 0_u32;

    if placeholder_handle.is_valid()
        && (!final_handle.is_valid() || crossfade_alpha.is_some_and(|t| t < 0.999))
    {
        let placeholder_fit = if is_synthetic_placeholder && style.image_fit() == IMAGE_FIT_NONE {
            IMAGE_FIT_COVER
        } else {
            style.image_fit()
        };
        let placeholder_crop = if is_synthetic_placeholder { None } else { crop };
        let ph_opacity = if final_handle.is_valid() {
            let t = crossfade_alpha.unwrap_or(1.0).clamp(0.0, 1.0);
            effective_opacity * (t * t).mul_add(-t, 1.0).clamp(0.0, 1.0)
        } else {
            effective_opacity
        };
        if ph_opacity > 0.001 {
            drawn += render_single_image(
                pixmap,
                clips,
                image_cache,
                context_id,
                images,
                placeholder_handle,
                local_content_phys,
                inner_radii,
                img_clip,
                packet.dpi_scale,
                placeholder_fit,
                placeholder_crop,
                transform,
                ph_opacity,
                current_frame,
            );
        }
    }

    if final_handle.is_valid() {
        let final_opacity =
            crossfade_alpha.map_or(effective_opacity, |t| effective_opacity * t.clamp(0.0, 1.0));
        if final_opacity > 0.001 {
            drawn += render_single_image(
                pixmap,
                clips,
                image_cache,
                context_id,
                images,
                final_handle,
                local_content_phys,
                inner_radii,
                img_clip,
                packet.dpi_scale,
                style.image_fit(),
                crop,
                transform,
                final_opacity,
                current_frame,
            );
        }
    }

    drawn
}

#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
fn render_single_image(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    image_cache: &mut ImageCpuCache,
    context_id: u64,
    images: &mut ImageStagingStore,
    handle: RaviaImageHandle,
    local_content_phys: PhysicalRect,
    inner_radii: [f32; 4],
    img_clip: [f32; 4],
    dpi_scale: f32,
    image_fit: u8,
    crop: Option<&ImageCrop>,
    transform: Transform2D,
    opacity: f32,
    current_frame: u64,
) -> u32 {
    let Some(entry) = image_cache.resolve_and_pin(context_id, handle, current_frame, images) else {
        return 0;
    };

    let pm_w = pixmap.width();
    let pm_h = pixmap.height();
    let content_rect = [
        local_content_phys.x,
        local_content_phys.y,
        local_content_phys.width,
        local_content_phys.height,
    ];
    let content_aabb = transformed_rect_aabb(content_rect, transform);

    match &entry.payload {
        CpuImagePayload::Rgba8Premul {
            pixels,
            width,
            height,
        } => {
            let (local_dst, uv_rect) = compute_fitted_image_rect_and_uv(
                local_content_phys,
                entry.natural_width as f32,
                entry.natural_height as f32,
                dpi_scale,
                [0.0, 0.0, 1.0, 1.0],
                image_fit,
                crop,
            );
            if local_dst[2] <= 0.0 || local_dst[3] <= 0.0 {
                return 0;
            }
            let Some(src_pixmap) = tiny_skia::PixmapRef::from_bytes(pixels, *width, *height) else {
                return 0;
            };
            let u_span = (uv_rect[2] - uv_rect[0]).max(1e-5);
            let v_span = (uv_rect[3] - uv_rect[1]).max(1e-5);
            let img_width_f = *width as f32;
            let img_height_f = *height as f32;
            let sx = local_dst[2] / (u_span * img_width_f);
            let sy = local_dst[3] / (v_span * img_height_f);
            let tx = (uv_rect[0] * img_width_f).mul_add(-sx, local_dst[0]);
            let ty = (uv_rect[1] * img_height_f).mul_add(-sy, local_dst[1]);
            let img_xform = tiny_skia::Transform::from_row(sx, 0.0, 0.0, sy, tx, ty);
            let combined_xform = to_skia_transform(transform).pre_concat(img_xform);

            let is_cropped = uv_rect[0] > 1e-4
                || uv_rect[1] > 1e-4
                || uv_rect[2] < 1.0 - 1e-4
                || uv_rect[3] < 1.0 - 1e-4;
            let needs_rounded_mask = !radii_are_zero(inner_radii);
            let dst_aabb = transformed_rect_aabb(local_dst, transform);
            let eff_clip = if is_cropped {
                [
                    img_clip[0].max(dst_aabb[0]),
                    img_clip[1].max(dst_aabb[1]),
                    img_clip[2].min(dst_aabb[2]),
                    img_clip[3].min(dst_aabb[3]),
                ]
            } else {
                img_clip
            };
            if clamp_clip_bounds(eff_clip, pm_w, pm_h).is_none() {
                return 0;
            }

            let use_shape_clip = needs_rounded_mask || (is_cropped && !transform.is_axis_aligned());
            let mask = if use_shape_clip {
                let (clip_rect, clip_radii, clip_aabb) = if needs_rounded_mask {
                    (content_rect, inner_radii, content_aabb)
                } else {
                    (local_dst, [0.0; 4], dst_aabb)
                };
                let Some(clip_path) = build_rounded_rect_path(clip_rect, clip_radii) else {
                    return 0;
                };
                let Some(shape_mask) = clips
                    .build_shape_clip_mask(&clip_path, transform, clip_aabb, eff_clip, pm_w, pm_h)
                else {
                    return 0;
                };
                Some(shape_mask)
            } else {
                let draw_aabb =
                    transformed_rect_aabb([tx, ty, img_width_f * sx, img_height_f * sy], transform);
                match clips.effective_mask_for(eff_clip, draw_aabb, pm_w, pm_h) {
                    MaskOutcome::None => None,
                    MaskOutcome::Mask(m) => Some(m),
                    MaskOutcome::Empty => return 0,
                }
            };

            let paint = tiny_skia::PixmapPaint {
                opacity: opacity.clamp(0.0, 1.0),
                blend_mode: tiny_skia::BlendMode::SourceOver,
                quality: tiny_skia::FilterQuality::Bilinear,
            };
            pixmap.draw_pixmap(0, 0, src_pixmap, &paint, combined_xform, mask);
            1
        }
        CpuImagePayload::CompressedSubstitute { format } => {
            // Documented visible substitute card for GPU-compressed (`BC7`/`ASTC`) handles in CPU
            // mode (`0` crashes, `0` extra frames, `0` re-decode loop).
            let Some(card_path) = build_rounded_rect_path(content_rect, inner_radii) else {
                return 0;
            };
            let mask = if radii_are_zero(inner_radii) {
                match clips.effective_mask_for(img_clip, content_aabb, pm_w, pm_h) {
                    MaskOutcome::None => None,
                    MaskOutcome::Mask(m) => Some(m),
                    MaskOutcome::Empty => return 0,
                }
            } else {
                let Some(card_mask) = clips.build_shape_clip_mask(
                    &card_path,
                    transform,
                    content_aabb,
                    img_clip,
                    pm_w,
                    pm_h,
                ) else {
                    return 0;
                };
                Some(card_mask)
            };
            let alpha = (opacity.clamp(0.0, 1.0) * 235.0).round() as u8;
            let tint = match format {
                ImagePixelFormat::Bc7 => [72, 86, 110, alpha],
                _ => [82, 78, 108, alpha],
            };
            let skia_xform = to_skia_transform(transform);
            pixmap.fill_path(
                &card_path,
                &solid_paint_blended(tint, tiny_skia::BlendMode::SourceOver),
                tiny_skia::FillRule::Winding,
                skia_xform,
                mask,
            );
            // Subtle diagonal cue distinguishing compressed substitute from a flat background,
            // clipped to `card_path` and inset slightly so stroke caps stay cleanly inside bounds.
            let stroke_w = (1.5 * dpi_scale).max(1.0);
            let inset_x = stroke_w.min(content_rect[2] * 0.25);
            let inset_y = stroke_w.min(content_rect[3] * 0.25);
            let mut pb = tiny_skia::PathBuilder::new();
            pb.move_to(content_rect[0] + inset_x, content_rect[1] + inset_y);
            pb.line_to(
                content_rect[0] + content_rect[2] - inset_x,
                content_rect[1] + content_rect[3] - inset_y,
            );
            if let Some(diag) = pb.finish() {
                let stroke = tiny_skia::Stroke {
                    width: stroke_w,
                    ..tiny_skia::Stroke::default()
                };
                let cue_alpha = (opacity.clamp(0.0, 1.0) * 160.0).round() as u8;
                pixmap.stroke_path(
                    &diag,
                    &solid_paint_blended(
                        [180, 196, 220, cue_alpha],
                        tiny_skia::BlendMode::SourceOver,
                    ),
                    &stroke,
                    skia_xform,
                    mask,
                );
            }
            1
        }
    }
}

/// Blits a `<Canvas>` `CANVAS_OP_IMAGE_RECT` sub-rectangle (`src_uv_xywh = [sx, sy, sw, sh]`) with
/// optional uniform corner radius, opacity, [`tiny_skia::BlendMode`], and compressed-substitute
/// card support.
#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
pub(super) fn draw_canvas_image_rect(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    image_cache: &mut ImageCpuCache,
    context_id: u64,
    images: &mut ImageStagingStore,
    handle: RaviaImageHandle,
    local_rect: [f32; 4],
    src_uv_xywh: [f32; 4],
    radius_px: f32,
    clip_rect_px: [f32; 4],
    dpi_scale: f32,
    transform: Transform2D,
    opacity: f32,
    blend_mode: tiny_skia::BlendMode,
    current_frame: u64,
) -> u32 {
    if local_rect[2] <= 0.0 || local_rect[3] <= 0.0 || opacity <= 0.001 {
        return 0;
    }
    let Some(entry) = image_cache.resolve_and_pin(context_id, handle, current_frame, images) else {
        return 0;
    };

    let pm_w = pixmap.width();
    let pm_h = pixmap.height();
    let dst_aabb = transformed_rect_aabb(local_rect, transform);
    let eff_clip = [
        clip_rect_px[0].max(dst_aabb[0]),
        clip_rect_px[1].max(dst_aabb[1]),
        clip_rect_px[2].min(dst_aabb[2]),
        clip_rect_px[3].min(dst_aabb[3]),
    ];
    if clamp_clip_bounds(eff_clip, pm_w, pm_h).is_none() {
        return 0;
    }

    let radii = [radius_px.max(0.0); 4];
    let needs_rounded_mask = !radii_are_zero(radii);

    match &entry.payload {
        CpuImagePayload::Rgba8Premul {
            pixels,
            width,
            height,
        } => {
            let Some(src_pixmap) = tiny_skia::PixmapRef::from_bytes(pixels, *width, *height) else {
                return 0;
            };
            let u0 = src_uv_xywh[0].clamp(0.0, 1.0);
            let v0 = src_uv_xywh[1].clamp(0.0, 1.0);
            let u_span = src_uv_xywh[2].clamp(1e-5, 1.0 - u0 + 1e-5);
            let v_span = src_uv_xywh[3].clamp(1e-5, 1.0 - v0 + 1e-5);
            let img_width_f = *width as f32;
            let img_height_f = *height as f32;
            let sx = local_rect[2] / (u_span * img_width_f);
            let sy = local_rect[3] / (v_span * img_height_f);
            let tx = (u0 * img_width_f).mul_add(-sx, local_rect[0]);
            let ty = (v0 * img_height_f).mul_add(-sy, local_rect[1]);
            let img_xform = tiny_skia::Transform::from_row(sx, 0.0, 0.0, sy, tx, ty);
            let combined_xform = to_skia_transform(transform).pre_concat(img_xform);

            let is_cropped =
                u0 > 1e-4 || v0 > 1e-4 || (u0 + u_span) < 1.0 - 1e-4 || (v0 + v_span) < 1.0 - 1e-4;
            let use_shape_clip = needs_rounded_mask || (is_cropped && !transform.is_axis_aligned());
            let mask = if use_shape_clip {
                let Some(clip_path) = build_rounded_rect_path(local_rect, radii) else {
                    return 0;
                };
                let Some(shape_mask) = clips
                    .build_shape_clip_mask(&clip_path, transform, dst_aabb, eff_clip, pm_w, pm_h)
                else {
                    return 0;
                };
                Some(shape_mask)
            } else {
                let draw_aabb =
                    transformed_rect_aabb([tx, ty, img_width_f * sx, img_height_f * sy], transform);
                match clips.effective_mask_for(eff_clip, draw_aabb, pm_w, pm_h) {
                    MaskOutcome::None => None,
                    MaskOutcome::Mask(m) => Some(m),
                    MaskOutcome::Empty => return 0,
                }
            };

            let paint = tiny_skia::PixmapPaint {
                opacity: opacity.clamp(0.0, 1.0),
                blend_mode,
                quality: tiny_skia::FilterQuality::Bilinear,
            };
            pixmap.draw_pixmap(0, 0, src_pixmap, &paint, combined_xform, mask);
            1
        }
        CpuImagePayload::CompressedSubstitute { format } => {
            let Some(card_path) = build_rounded_rect_path(local_rect, radii) else {
                return 0;
            };
            let mask = if !needs_rounded_mask && transform.is_axis_aligned() {
                match clips.effective_mask_for(eff_clip, dst_aabb, pm_w, pm_h) {
                    MaskOutcome::None => None,
                    MaskOutcome::Mask(m) => Some(m),
                    MaskOutcome::Empty => return 0,
                }
            } else {
                let Some(card_mask) = clips
                    .build_shape_clip_mask(&card_path, transform, dst_aabb, eff_clip, pm_w, pm_h)
                else {
                    return 0;
                };
                Some(card_mask)
            };
            let alpha = (opacity.clamp(0.0, 1.0) * 235.0).round() as u8;
            let tint = match format {
                ImagePixelFormat::Bc7 => [72, 86, 110, alpha],
                _ => [82, 78, 108, alpha],
            };
            let skia_xform = to_skia_transform(transform);
            pixmap.fill_path(
                &card_path,
                &solid_paint_blended(tint, blend_mode),
                tiny_skia::FillRule::Winding,
                skia_xform,
                mask,
            );
            let stroke_w = (1.5 * dpi_scale).max(1.0);
            let inset_x = stroke_w.min(local_rect[2] * 0.25);
            let inset_y = stroke_w.min(local_rect[3] * 0.25);
            let mut pb = tiny_skia::PathBuilder::new();
            pb.move_to(local_rect[0] + inset_x, local_rect[1] + inset_y);
            pb.line_to(
                local_rect[0] + local_rect[2] - inset_x,
                local_rect[1] + local_rect[3] - inset_y,
            );
            if let Some(diag) = pb.finish() {
                let stroke = tiny_skia::Stroke {
                    width: stroke_w,
                    ..tiny_skia::Stroke::default()
                };
                let cue_alpha = (opacity.clamp(0.0, 1.0) * 160.0).round() as u8;
                pixmap.stroke_path(
                    &diag,
                    &solid_paint_blended([180, 196, 220, cue_alpha], blend_mode),
                    &stroke,
                    skia_xform,
                    mask,
                );
            }
            1
        }
    }
}
