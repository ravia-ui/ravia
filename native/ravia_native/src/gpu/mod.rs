//! Shared single-pass `wgpu` renderer (`render_to_view`).
//!
//! Powers both live `CAMetalLayer` surfaces (`Bgra8Unorm`, `desired_maximum_frame_latency = 1`)
//! and deterministic headless offscreen rendering (`Rgba8Unorm`).

pub(crate) mod canvas_clips;
mod emit_m4b;
mod emit_m5a;
mod emit_m5a2;
mod emit_m5b1;
pub(crate) mod frame_extras;
mod glyph_atlas_gpu;
mod headless;
mod image_atlas;
mod image_fit;
mod pipeline;
mod surface;
mod transform;
#[cfg(test)]
pub(crate) use self::transform::pack_opacity_and_rotation;
pub mod video;
#[cfg(target_vendor = "apple")]
pub mod video_metal;
mod video_renderer;
pub mod viewport;
mod viewport_external;
#[cfg(target_vendor = "apple")]
pub mod viewport_metal;
mod viewport_pass;
mod viewport_renderer;

use std::mem::{align_of, size_of};

use crate::abi::{
    RaviaImageCacheStats, RaviaRenderStats, RaviaStatus, ThemePalette, ValidatedFramePacket,
    ELEMENT_KIND_GPU_VIEWPORT, ELEMENT_KIND_IMAGE, ELEMENT_KIND_NATIVE_HOST, ELEMENT_KIND_TEXT,
    ELEMENT_KIND_VIDEO, NONE_INDEX, STYLE_FLAG_ACTIVE_MOTION_NO_SNAP, STYLE_FLAG_DISPLAY_NONE,
    STYLE_FLAG_OVERLAY_PORTAL,
};
use crate::abi_m4b::ELEMENT_KIND_ICON;
use crate::abi_m5a::ELEMENT_KIND_RICH_TEXT;
use crate::abi_m5b1::ELEMENT_KIND_CANVAS;
use crate::abi_video::RaviaVideoHandle;
use crate::abi_viewport::RaviaViewportHandle;
use crate::atlas::PositionedGlyph;
use crate::atlas_rich::{DecorationQuad, PositionedGlyphExt};
use crate::layout::{snap_hairline, PhysicalRect, RaviaContext};

use self::canvas_clips::CanvasClipTable;
use self::frame_extras::FrameExtrasTable;
use self::glyph_atlas_gpu::{GlyphAtlasGpuCache, PrimaryBindGroupResources};
use self::image_atlas::{ContextImageKey, ImageGpuCache};
use self::image_fit::compute_content_clip;
use self::pipeline::{
    create_bind_group_layout, create_hole_punch_render_pipeline, create_render_pipeline,
    create_standalone_image_bind_group_layout, create_video_bind_group_layout,
    create_video_render_pipeline,
};
use self::transform::{
    aabb_intersects_clip, map_layout_box_for_gpu, node_visual_effect, Transform2D,
};
use self::video::VideoRegistry;
use self::viewport::ViewportRegistry;

pub use self::headless::RaviaHeadless;
#[cfg(test)]
pub(crate) use self::pipeline::select_present_mode;
pub use self::surface::RaviaSurface;
#[cfg(test)]
pub(crate) use self::surface::{
    classify_capture_format, copy_capture_rows_to_rgba8, select_surface_format,
    select_swapchain_alpha_mode,
};

const INITIAL_INSTANCE_CAPACITY: usize = 512;
const KIND_SHADOW: u32 = 0;
const KIND_QUAD: u32 = 1;
const KIND_GLYPH: u32 = 2;
pub(super) const KIND_IMAGE: u32 = 3;
pub(super) const KIND_OVAL: u32 = 5;
pub(super) const KIND_SEGMENT: u32 = 6;
pub(super) const KIND_DASHED_RRECT: u32 = 7;

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub(super) enum BatchKind {
    Primary,
    StandaloneImage(ContextImageKey),
    Viewport(RaviaViewportHandle),
    VideoYuv(RaviaVideoHandle),
    NativeHolePunch,
}

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
struct DrawBatch {
    start: u32,
    count: u32,
    kind: BatchKind,
}

/// Viewport and atlas dimensions uniform (`16` bytes).
#[repr(C)]
#[derive(Copy, Clone, Debug, bytemuck::Pod, bytemuck::Zeroable)]
pub(super) struct ViewportUniform {
    viewport_px: [f32; 2],
    atlas_size_px: [f32; 2],
}

/// Eighty-byte GPU primitive instance (`5 × 16B`, 16-byte aligned for WGSL vertex step).
#[repr(C)]
#[derive(Copy, Clone, Debug, bytemuck::Pod, bytemuck::Zeroable)]
pub struct PrimitiveInstance {
    /// Physical snapped `[x, y, w, h]`.
    pub rect_px: [f32; 4],
    /// Physical per-corner radii `[tl, tr, br, bl]` or atlas `[u0, v0, u1, v1]`.
    pub radii_or_uv: [f32; 4],
    /// Hierarchical physical clip rect `[min_x, min_y, max_x, max_y]`.
    pub clip_rect_px: [f32; 4],
    /// Shadow `[offset_x, offset_y, blur_px, spread_px]` or quad `[border_width_px, 0, 0, 0]`.
    pub params: [f32; 4],
    /// `[kind | (primary_pal << 8) | (secondary_pal << 16), primary_rgba8, secondary_rgba8, 0]`.
    pub packed_colors: [u32; 4],
}

const _: () = {
    assert!(size_of::<PrimitiveInstance>() == 80);
    assert!(align_of::<PrimitiveInstance>() == 4);
};

/// Single-pass `wgpu` rendering core shared identically by live swapchains and headless readback.
pub struct SharedRenderer {
    pub(super) device: wgpu::Device,
    pub(super) queue: wgpu::Queue,
    pipeline: wgpu::RenderPipeline,
    video_pipeline: wgpu::RenderPipeline,
    hole_punch_pipeline: wgpu::RenderPipeline,
    bind_group_layout: wgpu::BindGroupLayout,
    pub(super) standalone_image_layout: wgpu::BindGroupLayout,
    pub(super) video_bind_group_layout: wgpu::BindGroupLayout,
    viewport_buffer: wgpu::Buffer,
    theme_buffer: wgpu::Buffer,
    frame_extras: FrameExtrasTable,
    canvas_clips: CanvasClipTable,
    atlas_sampler: wgpu::Sampler,
    image_sampler: wgpu::Sampler,
    pub(super) image_cache: ImageGpuCache,
    glyph_atlases: GlyphAtlasGpuCache,
    pub(super) viewports: ViewportRegistry,
    pub(super) videos: VideoRegistry,
    pub(super) current_frame_id: u64,
    last_prepared_context_id: u64,
    pub(super) cached_frame_invalidated: bool,
    instance_buffer: wgpu::Buffer,
    instance_capacity: usize,
    instances: Vec<PrimitiveInstance>,
    batches: Vec<DrawBatch>,
    glyph_scratch: Vec<PositionedGlyph>,
    pub(super) glyph_ext_scratch: Vec<PositionedGlyphExt>,
    pub(super) decoration_scratch: Vec<DecorationQuad>,
    overlay_scratch: Vec<u32>,
    current_theme: ThemePalette,
    last_stats: RaviaRenderStats,
}

impl Drop for SharedRenderer {
    fn drop(&mut self) {
        // Locked Decision #1 / M5c.2 D2: drain in-flight GPU work and flush external viewport &
        // CoreVideo backings before `ViewportRegistry`, `VideoRegistry`, and `device`/`queue` drop.
        self.viewports
            .purge_textures(&self.device, &self.queue, true);
        self.videos.purge_videos(&self.device, &self.queue, true);
    }
}

impl SharedRenderer {
    #[allow(clippy::too_many_lines)]
    pub(super) fn new(
        device: wgpu::Device,
        queue: wgpu::Queue,
        target_format: wgpu::TextureFormat,
    ) -> Self {
        let bind_group_layout = create_bind_group_layout(&device);
        let standalone_image_layout = create_standalone_image_bind_group_layout(&device);
        let video_bind_group_layout = create_video_bind_group_layout(&device);
        let pipeline = create_render_pipeline(
            &device,
            &bind_group_layout,
            &standalone_image_layout,
            target_format,
        );
        let video_pipeline = create_video_render_pipeline(
            &device,
            &bind_group_layout,
            &video_bind_group_layout,
            target_format,
        );
        let hole_punch_pipeline =
            create_hole_punch_render_pipeline(&device, &bind_group_layout, target_format);

        let viewport_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia_viewport_ubo"),
            size: size_of::<ViewportUniform>() as wgpu::BufferAddress,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });

        let default_theme = ThemePalette::default();
        let theme_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia_theme_ubo"),
            size: size_of::<ThemePalette>() as wgpu::BufferAddress,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        queue.write_buffer(&theme_buffer, 0, bytemuck::bytes_of(&default_theme));

        let atlas_sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("ravia_glyph_sampler"),
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            ..wgpu::SamplerDescriptor::default()
        });
        let image_sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("ravia_image_sampler"),
            address_mode_u: wgpu::AddressMode::ClampToEdge,
            address_mode_v: wgpu::AddressMode::ClampToEdge,
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            ..wgpu::SamplerDescriptor::default()
        });
        let image_cache = ImageGpuCache::new(&device, &queue, &standalone_image_layout);
        let viewports = ViewportRegistry::new(&device);
        let videos = VideoRegistry::new(&device);
        let frame_extras = FrameExtrasTable::new(&device);
        let canvas_clips = CanvasClipTable::new(&device);
        let glyph_atlases = GlyphAtlasGpuCache::new(
            &device,
            &PrimaryBindGroupResources {
                bind_group_layout: &bind_group_layout,
                viewport_buffer: &viewport_buffer,
                theme_buffer: &theme_buffer,
                atlas_sampler: &atlas_sampler,
                image_atlas_texture: image_cache.atlas_texture(),
                image_sampler: &image_sampler,
                frame_extras_buffer: frame_extras.buffer(),
                canvas_clips_buffer: canvas_clips.buffer(),
            },
        );

        let instance_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia_instance_buffer"),
            size: (INITIAL_INSTANCE_CAPACITY * size_of::<PrimitiveInstance>())
                as wgpu::BufferAddress,
            usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });

        Self {
            device,
            queue,
            pipeline,
            video_pipeline,
            hole_punch_pipeline,
            bind_group_layout,
            standalone_image_layout,
            video_bind_group_layout,
            viewport_buffer,
            theme_buffer,
            frame_extras,
            canvas_clips,
            atlas_sampler,
            image_sampler,
            image_cache,
            glyph_atlases,
            viewports,
            videos,
            current_frame_id: 0,
            last_prepared_context_id: 0,
            cached_frame_invalidated: false,
            instance_buffer,
            instance_capacity: INITIAL_INSTANCE_CAPACITY,
            instances: Vec::with_capacity(INITIAL_INSTANCE_CAPACITY),
            batches: Vec::with_capacity(16),
            glyph_scratch: Vec::with_capacity(256),
            glyph_ext_scratch: Vec::with_capacity(256),
            decoration_scratch: Vec::with_capacity(32),
            overlay_scratch: Vec::with_capacity(16),
            current_theme: default_theme,
            last_stats: RaviaRenderStats::default(),
        }
    }

    /// Updates the GPU `ThemePalette` UBO in O(1) without touching layout or cached instances.
    pub fn set_theme(&mut self, palette: &ThemePalette) {
        self.current_theme = *palette;
        self.queue
            .write_buffer(&self.theme_buffer, 0, bytemuck::bytes_of(palette));
    }

    /// Updates the configured GPU image cache byte budget (`MaxImageCacheBytes`).
    pub fn set_image_cache_budget(&mut self, max_bytes: u64) {
        self.image_cache.set_budget_bytes(max_bytes);
    }

    /// Trims GPU image cache memory; `aggressive == true` drops all textures and invalidates cached batches.
    pub fn trim_image_cache(&mut self, ctx: &mut RaviaContext, aggressive: bool) {
        let context_id = ctx.id();
        let (atlas_recreated, evicted_any) = self.image_cache.trim(
            &self.device,
            &self.queue,
            context_id,
            ctx.image_store_mut(),
            self.current_frame_id,
            aggressive,
        );
        if atlas_recreated {
            self.rebuild_primary_bind_group();
        }
        if aggressive && (evicted_any || atlas_recreated) {
            self.cached_frame_invalidated = true;
        }
    }

    /// Returns current GPU image cache telemetry.
    #[must_use]
    pub fn image_cache_stats(&self) -> RaviaImageCacheStats {
        self.image_cache.stats()
    }

    /// True after an aggressive image trim or viewport state transition invalidated cached GPU batches.
    #[must_use]
    pub const fn is_cached_frame_invalidated(&self) -> bool {
        self.cached_frame_invalidated
    }

    /// Detaches a context from this shared renderer before disposal (or on explicit detach),
    /// releasing all GPU image cache entries and cached glyph atlas textures owned by `ctx`,
    /// enqueuing removed image handles into `ctx`'s eviction queue, and invalidating cached
    /// batches when affected.
    pub fn detach_context(&mut self, ctx: &mut RaviaContext) {
        let context_id = ctx.id();
        let (atlas_recreated, removed_images) = self.image_cache.detach_context(
            &self.device,
            &self.queue,
            context_id,
            ctx.image_store_mut(),
        );
        let removed_glyph_atlas = self.glyph_atlases.detach_context(
            context_id,
            &self.device,
            &PrimaryBindGroupResources {
                bind_group_layout: &self.bind_group_layout,
                viewport_buffer: &self.viewport_buffer,
                theme_buffer: &self.theme_buffer,
                atlas_sampler: &self.atlas_sampler,
                image_atlas_texture: self.image_cache.atlas_texture(),
                image_sampler: &self.image_sampler,
                frame_extras_buffer: self.frame_extras.buffer(),
                canvas_clips_buffer: self.canvas_clips.buffer(),
            },
        );
        if atlas_recreated {
            self.rebuild_primary_bind_group();
        }
        if self.last_prepared_context_id == context_id || atlas_recreated {
            self.cached_frame_invalidated = true;
            if self.last_prepared_context_id == context_id {
                self.last_prepared_context_id = 0;
            }
        }
        let _ = (removed_images, removed_glyph_atlas);
    }

    /// Test telemetry for the bounded per-context GPU glyph atlas cache:
    /// `(recreation_count, uploaded_glyph_count, live_context_slot_count, reused_slot_count)`.
    #[cfg(test)]
    #[must_use]
    pub fn glyph_atlas_telemetry(&self) -> (u64, u64, usize, u64) {
        self.glyph_atlases.telemetry()
    }

    fn rebuild_primary_bind_group(&mut self) {
        self.glyph_atlases.rebuild_all_bind_groups(
            &self.device,
            &PrimaryBindGroupResources {
                bind_group_layout: &self.bind_group_layout,
                viewport_buffer: &self.viewport_buffer,
                theme_buffer: &self.theme_buffer,
                atlas_sampler: &self.atlas_sampler,
                image_atlas_texture: self.image_cache.atlas_texture(),
                image_sampler: &self.image_sampler,
                frame_extras_buffer: self.frame_extras.buffer(),
                canvas_clips_buffer: self.canvas_clips.buffer(),
            },
        );
    }

    /// Runs layout, syncs staged images, builds the flat `80B` instance list with painter's-order
    /// batches, and uploads dirty glyph atlas + instance buffer bytes to the GPU.
    ///
    /// # Errors
    /// Propagates layout failure from [`RaviaContext::compute_layout`].
    pub fn prepare_frame(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &mut ValidatedFramePacket<'_>,
        viewport_width_px: u32,
        viewport_height_px: u32,
    ) -> Result<(), RaviaStatus> {
        self.current_frame_id = self.current_frame_id.wrapping_add(1).max(1);
        self.cached_frame_invalidated = false;

        ctx.compute_layout(packet)?;

        let context_id = ctx.id();
        // Pre-pin handles referenced by this frame before uploading newly staged images so
        // frame-pinned LRU never evicts a texture actively rendered in the same frame.
        self.image_cache.pin_frame_handles(
            context_id,
            packet.nodes,
            packet.canvas_commands,
            self.current_frame_id,
        );

        // Drain newly staged images into the 2-tier GPU cache once before instance emission.
        if self.image_cache.sync_from_store(
            &self.device,
            &self.queue,
            &self.standalone_image_layout,
            context_id,
            ctx.image_store_mut(),
            self.current_frame_id,
        ) {
            self.rebuild_primary_bind_group();
        }

        self.instances.clear();
        self.batches.clear();
        self.frame_extras.clear();
        self.canvas_clips.clear();
        let mut glyph_count = 0_u32;

        if !packet.nodes.is_empty() && packet.root_node_index != NONE_INDEX {
            let root_clip = [
                0.0,
                0.0,
                viewport_width_px as f32,
                viewport_height_px as f32,
            ];
            let start_epoch = ctx.atlas().epoch();
            let start_color_epoch = ctx.atlas().color_epoch();
            self.emit_frame_passes(ctx, packet, root_clip, &mut glyph_count);
            // If `grow_or_reset` fired mid-frame on either monochrome or color atlas, re-emit once.
            if ctx.atlas().epoch() != start_epoch || ctx.atlas().color_epoch() != start_color_epoch
            {
                self.instances.clear();
                self.batches.clear();
                self.frame_extras.clear();
                self.canvas_clips.clear();
                glyph_count = 0;
                self.emit_frame_passes(ctx, packet, root_clip, &mut glyph_count);
            }
        }

        self.sync_atlas(ctx);
        self.frame_extras.upload(&self.queue);
        self.canvas_clips.upload(&self.queue);
        self.upload_instances();
        self.last_prepared_context_id = context_id;

        self.last_stats = RaviaRenderStats {
            draw_calls: self.batches.len() as u32,
            instance_count: self.instances.len() as u32,
            glyph_count,
            atlas_used_bytes: ctx.atlas().used_bytes(),
        };
        Ok(())
    }

    /// Encodes and submits the single-pass instanced render pass into `target_view`.
    #[must_use]
    pub fn render_to_view(
        &self,
        target_view: &wgpu::TextureView,
        width_px: u32,
        height_px: u32,
    ) -> RaviaRenderStats {
        let (atlas_width, atlas_height) = self.glyph_atlases.active_dimensions();
        let uniform = ViewportUniform {
            viewport_px: [width_px.max(1) as f32, height_px.max(1) as f32],
            atlas_size_px: [atlas_width as f32, atlas_height as f32],
        };
        self.queue
            .write_buffer(&self.viewport_buffer, 0, bytemuck::bytes_of(&uniform));

        let mut encoder = self
            .device
            .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                label: Some("ravia_frame_encoder"),
            });

        {
            let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
                label: Some("ravia_single_pass"),
                color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                    view: target_view,
                    resolve_target: None,
                    ops: wgpu::Operations {
                        load: wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT),
                        store: wgpu::StoreOp::Store,
                    },
                })],
                depth_stencil_attachment: None,
                timestamp_writes: None,
                occlusion_query_set: None,
            });

            if !self.instances.is_empty() && !self.batches.is_empty() {
                let mut active_pipeline: u8 = u8::MAX;
                pass.set_bind_group(0, self.glyph_atlases.active_bind_group(), &[]);
                pass.set_vertex_buffer(0, self.instance_buffer.slice(..));
                for batch in &self.batches {
                    match batch.kind {
                        BatchKind::Primary => {
                            if active_pipeline != 0 {
                                pass.set_pipeline(&self.pipeline);
                                active_pipeline = 0;
                            }
                            pass.set_bind_group(
                                1,
                                self.image_cache.dummy_standalone_bind_group(),
                                &[],
                            );
                            pass.draw(0..6, batch.start..batch.start + batch.count);
                        }
                        BatchKind::StandaloneImage(handle) => {
                            if active_pipeline != 0 {
                                pass.set_pipeline(&self.pipeline);
                                active_pipeline = 0;
                            }
                            pass.set_bind_group(
                                1,
                                self.image_cache.standalone_bind_group(handle),
                                &[],
                            );
                            pass.draw(0..6, batch.start..batch.start + batch.count);
                        }
                        BatchKind::Viewport(handle) => {
                            if active_pipeline != 0 {
                                pass.set_pipeline(&self.pipeline);
                                active_pipeline = 0;
                            }
                            let group1 = self
                                .viewports
                                .bind_group(handle)
                                .unwrap_or_else(|| self.image_cache.dummy_standalone_bind_group());
                            pass.set_bind_group(1, group1, &[]);
                            pass.draw(0..6, batch.start..batch.start + batch.count);
                        }
                        BatchKind::VideoYuv(handle) => {
                            if let Some(group1) = self.videos.bind_group(handle) {
                                if active_pipeline != 1 {
                                    pass.set_pipeline(&self.video_pipeline);
                                    active_pipeline = 1;
                                }
                                pass.set_bind_group(1, group1, &[]);
                                pass.draw(0..6, batch.start..batch.start + batch.count);
                            }
                        }
                        BatchKind::NativeHolePunch => {
                            if active_pipeline != 2 {
                                pass.set_pipeline(&self.hole_punch_pipeline);
                                active_pipeline = 2;
                            }
                            pass.draw(0..6, batch.start..batch.start + batch.count);
                        }
                    }
                }
            }
        }

        self.queue.submit(std::iter::once(encoder.finish()));
        self.device.poll(wgpu::Maintain::Poll);
        self.last_stats
    }

    pub(super) fn push_instance(&mut self, inst: PrimitiveInstance, kind: BatchKind) {
        let idx = self.instances.len() as u32;
        self.instances.push(inst);
        if let Some(last) = self.batches.last_mut() {
            if last.kind == kind {
                last.count += 1;
                return;
            }
        }
        self.batches.push(DrawBatch {
            start: idx,
            count: 1,
            kind,
        });
    }

    fn emit_frame_passes(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &ValidatedFramePacket<'_>,
        root_clip: [f32; 4],
        glyph_count: &mut u32,
    ) {
        self.overlay_scratch.clear();
        self.emit_subtree(
            ctx,
            packet,
            packet.root_node_index,
            root_clip,
            Transform2D::IDENTITY,
            1.0,
            false,
            glyph_count,
        );
        // Pass 2: Drain collected `OverlayPortal` roots (including nested overlays) with full viewport clip
        // into the same instance buffer -> 1 single-pass GPU draw call.
        let mut q = 0_usize;
        while q < self.overlay_scratch.len() {
            let overlay_idx = self.overlay_scratch[q];
            q += 1;
            self.emit_subtree(
                ctx,
                packet,
                overlay_idx,
                root_clip,
                Transform2D::IDENTITY,
                1.0,
                true,
                glyph_count,
            );
        }
    }

    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    fn emit_subtree(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &ValidatedFramePacket<'_>,
        node_index: u32,
        clip_rect_px: [f32; 4],
        parent_transform: Transform2D,
        parent_opacity: f32,
        allow_self_overlay: bool,
        glyph_count: &mut u32,
    ) {
        let idx = node_index as usize;
        let node = &packet.nodes[idx];
        let style = &node.style;
        if (style.flags & STYLE_FLAG_DISPLAY_NONE) != 0 {
            return;
        }
        if !allow_self_overlay && (style.flags & STYLE_FLAG_OVERLAY_PORTAL) != 0 {
            self.overlay_scratch.push(node_index);
            return;
        }
        let layout_box = &packet.layout_boxes_out[idx];
        let scale = packet.dpi_scale;
        let (transform, effective_opacity) =
            node_visual_effect(packet, idx).map_or((parent_transform, parent_opacity), |effect| {
                parent_transform.compose_visual_effect(parent_opacity, effect, layout_box, scale)
            });
        if effective_opacity <= 0.001 || transform.is_collapsed() {
            return;
        }

        let no_snap =
            (style.flags & STYLE_FLAG_ACTIVE_MOTION_NO_SNAP) != 0 || !transform.is_identity();
        let (packed_fx, use_affine) = self.resolve_node_transform_fx(transform, effective_opacity);
        let (phys, aabb) =
            map_layout_box_for_gpu(layout_box, scale, no_snap, transform, use_affine);
        let uniform_scale = transform.uniform_scale();
        // Sheared/flipped (`use_affine`) instances evaluate SDF radii, borders, shadows, and ripples
        // in unscaled local physical space so WGSL applies the 2×2 affine matrix `[a, b; c, d]` once.
        let effect_scale = if use_affine {
            scale
        } else {
            scale * uniform_scale
        };

        let radii_px = [
            finite_non_neg(style.border_radius.top_left) * effect_scale,
            finite_non_neg(style.border_radius.top_right) * effect_scale,
            finite_non_neg(style.border_radius.bottom_right) * effect_scale,
            finite_non_neg(style.border_radius.bottom_left) * effect_scale,
        ];

        let local_border_px = snap_hairline(style.border_width, scale, no_snap);
        let border_px = if use_affine {
            local_border_px
        } else {
            local_border_px * uniform_scale
        };
        let screen_border_px = local_border_px * uniform_scale;
        let intersects_clip = aabb_intersects_clip(aabb, clip_rect_px);
        let defer_textured_border = self.emit_node_chrome(
            packet,
            node_index,
            phys,
            radii_px,
            border_px,
            effect_scale,
            effective_opacity,
            clip_rect_px,
            intersects_clip,
            packed_fx,
        );

        let clip_box = PhysicalRect {
            x: aabb[0],
            y: aabb[1],
            width: (aabb[2] - aabb[0]).max(0.0),
            height: (aabb[3] - aabb[1]).max(0.0),
        };
        let content_clip = compute_content_clip(style, clip_box, screen_border_px, clip_rect_px);

        self.emit_node_content(
            ctx,
            packet,
            idx,
            border_px,
            radii_px,
            content_clip,
            intersects_clip,
            transform,
            effective_opacity,
            packed_fx,
            use_affine,
            glyph_count,
        );

        if defer_textured_border && intersects_clip {
            self.emit_deferred_textured_border(
                style,
                phys,
                radii_px,
                border_px,
                clip_rect_px,
                packed_fx,
            );
        }

        let mut child = node.first_child_index;
        while child != NONE_INDEX {
            self.emit_subtree(
                ctx,
                packet,
                child,
                content_clip,
                transform,
                effective_opacity,
                false,
                glyph_count,
            );
            child = packet.nodes[child as usize].next_sibling_index;
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn emit_node_content(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &ValidatedFramePacket<'_>,
        idx: usize,
        border_px: f32,
        radii_px: [f32; 4],
        content_clip: [f32; 4],
        intersects_clip: bool,
        transform: Transform2D,
        effective_opacity: f32,
        packed_fx: u32,
        use_affine: bool,
        glyph_count: &mut u32,
    ) {
        let node = &packet.nodes[idx];
        if (node.kind == ELEMENT_KIND_TEXT || node.kind == ELEMENT_KIND_RICH_TEXT)
            && node.text_utf8_length > 0
        {
            self.emit_node_text(
                ctx,
                packet,
                idx,
                content_clip,
                transform,
                packed_fx,
                use_affine,
                glyph_count,
            );
        } else if node.kind == ELEMENT_KIND_ICON && intersects_clip {
            self.emit_node_icon(
                ctx,
                packet,
                idx,
                content_clip,
                transform,
                packed_fx,
                use_affine,
                glyph_count,
            );
        } else if node.kind == ELEMENT_KIND_IMAGE && intersects_clip {
            self.emit_node_image(
                ctx,
                packet,
                idx,
                border_px,
                radii_px,
                content_clip,
                transform,
                packed_fx,
                use_affine,
            );
        } else if node.kind == ELEMENT_KIND_GPU_VIEWPORT && intersects_clip {
            self.emit_node_viewport(
                packet,
                idx,
                border_px,
                radii_px,
                content_clip,
                transform,
                packed_fx,
                use_affine,
            );
        } else if node.kind == ELEMENT_KIND_VIDEO && intersects_clip {
            self.emit_node_video(
                packet,
                idx,
                border_px,
                radii_px,
                content_clip,
                transform,
                packed_fx,
                use_affine,
            );
        } else if node.kind == ELEMENT_KIND_NATIVE_HOST {
            self.emit_node_native_host(
                packet,
                idx,
                border_px,
                radii_px,
                content_clip,
                transform,
                packed_fx,
            );
        } else if node.kind == ELEMENT_KIND_CANVAS && intersects_clip {
            self.emit_node_canvas(
                ctx,
                packet,
                idx,
                content_clip,
                transform,
                effective_opacity,
                packed_fx,
                use_affine,
            );
        }
    }

    fn emit_node_shadow(
        &mut self,
        style: &crate::abi::Style,
        phys: PhysicalRect,
        radii_px: [f32; 4],
        effect_scale: f32,
        clip_rect_px: [f32; 4],
        packed_fx: u32,
    ) {
        let shadow_horiz = finite_or_zero(style.shadow_offset_x);
        let shadow_vert = finite_or_zero(style.shadow_offset_y);
        let sh_blur = finite_non_neg(style.shadow_blur);
        let sh_spread = finite_or_zero(style.shadow_spread);
        let has_shadow_geom = sh_blur > 0.0
            || sh_spread.abs() > 0.0
            || shadow_horiz.abs() > 0.0
            || shadow_vert.abs() > 0.0;
        if has_shadow_geom
            && style.shadow_color.is_visible()
            && phys.width > 0.0
            && phys.height > 0.0
        {
            let tag = KIND_SHADOW
                | (style.shadow_color.gpu_palette_tag() << 8)
                | (crate::abi::GPU_LITERAL_PALETTE_TAG << 16);
            self.push_instance(
                PrimitiveInstance {
                    rect_px: [phys.x, phys.y, phys.width, phys.height],
                    radii_or_uv: radii_px,
                    clip_rect_px,
                    params: [
                        shadow_horiz * effect_scale,
                        shadow_vert * effect_scale,
                        sh_blur * effect_scale,
                        sh_spread * effect_scale,
                    ],
                    packed_colors: [tag, style.shadow_color.literal_rgba8, 0, packed_fx],
                },
                BatchKind::Primary,
            );
        }
    }

    fn sync_atlas(&mut self, ctx: &RaviaContext) {
        self.glyph_atlases.sync_context(
            ctx,
            self.current_frame_id,
            &self.device,
            &self.queue,
            &PrimaryBindGroupResources {
                bind_group_layout: &self.bind_group_layout,
                viewport_buffer: &self.viewport_buffer,
                theme_buffer: &self.theme_buffer,
                atlas_sampler: &self.atlas_sampler,
                image_atlas_texture: self.image_cache.atlas_texture(),
                image_sampler: &self.image_sampler,
                frame_extras_buffer: self.frame_extras.buffer(),
                canvas_clips_buffer: self.canvas_clips.buffer(),
            },
        );
    }

    fn upload_instances(&mut self) {
        if self.instances.is_empty() {
            return;
        }
        if self.instances.len() > self.instance_capacity {
            self.instance_capacity = self.instances.len().next_power_of_two();
            self.instance_buffer = self.device.create_buffer(&wgpu::BufferDescriptor {
                label: Some("ravia_instance_buffer"),
                size: (self.instance_capacity * size_of::<PrimitiveInstance>())
                    as wgpu::BufferAddress,
                usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
                mapped_at_creation: false,
            });
        }
        self.queue.write_buffer(
            &self.instance_buffer,
            0,
            bytemuck::cast_slice(&self.instances),
        );
    }
}

#[inline]
const fn finite_or_zero(v: f32) -> f32 {
    if v.is_finite() {
        v
    } else {
        0.0
    }
}

#[inline]
pub(super) const fn finite_non_neg(v: f32) -> f32 {
    if v.is_finite() && v > 0.0 {
        v
    } else {
        0.0
    }
}
