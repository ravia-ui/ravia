//! Shared single-pass `wgpu` renderer (`render_to_view`).
//!
//! Powers both live `CAMetalLayer` surfaces (`Bgra8Unorm`, `desired_maximum_frame_latency = 1`)
//! and deterministic headless offscreen rendering (`Rgba8Unorm`).

mod glyph_atlas_gpu;
mod headless;
mod image_atlas;
mod image_fit;
mod pipeline;
mod surface;
pub mod viewport;
mod viewport_pass;
mod viewport_renderer;

use std::mem::{align_of, size_of};

use crate::abi::{
    RaviaImageCacheStats, RaviaRenderStats, RaviaStatus, ThemePalette, ValidatedFramePacket,
    ELEMENT_KIND_GPU_VIEWPORT, ELEMENT_KIND_IMAGE, ELEMENT_KIND_TEXT, NONE_INDEX,
    STYLE_FLAG_ACTIVE_MOTION_NO_SNAP, STYLE_FLAG_OVERLAY_PORTAL, STYLE_FLAG_TEXT_ELLIPSIS,
    STYLE_FLAG_TEXT_NO_WRAP,
};
use crate::abi_viewport::RaviaViewportHandle;
use crate::atlas::{PositionedGlyph, TextShapeRequest};
use crate::layout::{snap_hairline, snap_rect, PhysicalRect, RaviaContext};

use self::glyph_atlas_gpu::{GlyphAtlasGpuCache, PrimaryBindGroupResources};
use self::image_atlas::{ContextImageKey, ImageGpuCache};
use self::image_fit::{compute_content_clip, compute_fitted_image_rect_and_uv};
use self::pipeline::{
    create_bind_group_layout, create_render_pipeline, create_standalone_image_bind_group_layout,
};
use self::viewport::ViewportRegistry;

pub use self::headless::RaviaHeadless;
#[cfg(test)]
pub(crate) use self::pipeline::select_present_mode;
#[cfg(test)]
pub(crate) use self::surface::select_surface_format;
pub use self::surface::RaviaSurface;

const INITIAL_INSTANCE_CAPACITY: usize = 512;
const KIND_SHADOW: u32 = 0;
const KIND_QUAD: u32 = 1;
const KIND_GLYPH: u32 = 2;
const KIND_IMAGE: u32 = 3;

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
enum StandaloneTextureKey {
    None,
    Image(ContextImageKey),
    Viewport(RaviaViewportHandle),
}

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
struct DrawBatch {
    start: u32,
    count: u32,
    standalone_key: StandaloneTextureKey,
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
    bind_group_layout: wgpu::BindGroupLayout,
    pub(super) standalone_image_layout: wgpu::BindGroupLayout,
    viewport_buffer: wgpu::Buffer,
    theme_buffer: wgpu::Buffer,
    atlas_sampler: wgpu::Sampler,
    image_sampler: wgpu::Sampler,
    image_cache: ImageGpuCache,
    glyph_atlases: GlyphAtlasGpuCache,
    pub(super) viewports: ViewportRegistry,
    current_frame_id: u64,
    last_prepared_context_id: u64,
    pub(super) cached_frame_invalidated: bool,
    instance_buffer: wgpu::Buffer,
    instance_capacity: usize,
    instances: Vec<PrimitiveInstance>,
    batches: Vec<DrawBatch>,
    glyph_scratch: Vec<PositionedGlyph>,
    overlay_scratch: Vec<u32>,
    current_theme: ThemePalette,
    last_stats: RaviaRenderStats,
}

impl SharedRenderer {
    pub(super) fn new(
        device: wgpu::Device,
        queue: wgpu::Queue,
        target_format: wgpu::TextureFormat,
    ) -> Self {
        let bind_group_layout = create_bind_group_layout(&device);
        let standalone_image_layout = create_standalone_image_bind_group_layout(&device);
        let pipeline = create_render_pipeline(
            &device,
            &bind_group_layout,
            &standalone_image_layout,
            target_format,
        );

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
        let glyph_atlases = GlyphAtlasGpuCache::new(
            &device,
            &PrimaryBindGroupResources {
                bind_group_layout: &bind_group_layout,
                viewport_buffer: &viewport_buffer,
                theme_buffer: &theme_buffer,
                atlas_sampler: &atlas_sampler,
                image_atlas_texture: image_cache.atlas_texture(),
                image_sampler: &image_sampler,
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
            bind_group_layout,
            standalone_image_layout,
            viewport_buffer,
            theme_buffer,
            atlas_sampler,
            image_sampler,
            image_cache,
            glyph_atlases,
            viewports,
            current_frame_id: 0,
            last_prepared_context_id: 0,
            cached_frame_invalidated: false,
            instance_buffer,
            instance_capacity: INITIAL_INSTANCE_CAPACITY,
            instances: Vec::with_capacity(INITIAL_INSTANCE_CAPACITY),
            batches: Vec::with_capacity(16),
            glyph_scratch: Vec::with_capacity(256),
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
        self.image_cache
            .pin_frame_handles(context_id, packet.nodes, self.current_frame_id);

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
        let mut glyph_count = 0_u32;

        if !packet.nodes.is_empty() && packet.root_node_index != NONE_INDEX {
            let root_clip = [
                0.0,
                0.0,
                viewport_width_px as f32,
                viewport_height_px as f32,
            ];
            let start_epoch = ctx.atlas().epoch();
            self.emit_frame_passes(ctx, packet, root_clip, &mut glyph_count);
            // If `grow_or_reset` fired mid-frame, earlier glyphs hold pre-grow UVs; re-emit once.
            if ctx.atlas().epoch() != start_epoch {
                self.instances.clear();
                self.batches.clear();
                glyph_count = 0;
                self.emit_frame_passes(ctx, packet, root_clip, &mut glyph_count);
            }
        }

        self.sync_atlas(ctx);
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
                pass.set_pipeline(&self.pipeline);
                pass.set_bind_group(0, self.glyph_atlases.active_bind_group(), &[]);
                pass.set_vertex_buffer(0, self.instance_buffer.slice(..));
                for batch in &self.batches {
                    let group1 = match batch.standalone_key {
                        StandaloneTextureKey::None => {
                            self.image_cache.dummy_standalone_bind_group()
                        }
                        StandaloneTextureKey::Image(handle) => {
                            self.image_cache.standalone_bind_group(handle)
                        }
                        StandaloneTextureKey::Viewport(handle) => self
                            .viewports
                            .bind_group(handle)
                            .unwrap_or_else(|| self.image_cache.dummy_standalone_bind_group()),
                    };
                    pass.set_bind_group(1, group1, &[]);
                    pass.draw(0..6, batch.start..batch.start + batch.count);
                }
            }
        }

        self.queue.submit(std::iter::once(encoder.finish()));
        self.device.poll(wgpu::Maintain::Poll);
        self.last_stats
    }

    fn push_instance(&mut self, inst: PrimitiveInstance, standalone_key: StandaloneTextureKey) {
        let idx = self.instances.len() as u32;
        self.instances.push(inst);
        if let Some(last) = self.batches.last_mut() {
            if last.standalone_key == standalone_key {
                last.count += 1;
                return;
            }
        }
        self.batches.push(DrawBatch {
            start: idx,
            count: 1,
            standalone_key,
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
            false,
            glyph_count,
        );
        // Pass 2: Drain collected `OverlayPortal` roots (including nested overlays) with full viewport clip
        // into the same instance buffer -> 1 single-pass GPU draw call.
        let mut q = 0_usize;
        while q < self.overlay_scratch.len() {
            let overlay_idx = self.overlay_scratch[q];
            q += 1;
            self.emit_subtree(ctx, packet, overlay_idx, root_clip, true, glyph_count);
        }
    }

    fn emit_subtree(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &ValidatedFramePacket<'_>,
        node_index: u32,
        clip_rect_px: [f32; 4],
        allow_self_overlay: bool,
        glyph_count: &mut u32,
    ) {
        let idx = node_index as usize;
        let node = &packet.nodes[idx];
        let style = &node.style;
        if !allow_self_overlay && (style.flags & STYLE_FLAG_OVERLAY_PORTAL) != 0 {
            self.overlay_scratch.push(node_index);
            return;
        }
        let layout_box = &packet.layout_boxes_out[idx];
        let no_snap = (style.flags & STYLE_FLAG_ACTIVE_MOTION_NO_SNAP) != 0;
        let phys = snap_rect(layout_box, packet.dpi_scale, no_snap);
        let scale = packet.dpi_scale;

        let radii_px = [
            finite_non_neg(style.border_radius.top_left) * scale,
            finite_non_neg(style.border_radius.top_right) * scale,
            finite_non_neg(style.border_radius.bottom_right) * scale,
            finite_non_neg(style.border_radius.bottom_left) * scale,
        ];

        // 1. Optional analytic SDF drop shadow.
        self.emit_node_shadow(style, phys, radii_px, scale, clip_rect_px);

        // 2. Rounded SDF quad with optional hairline border (clip-culled when completely off-screen).
        // For `ELEMENT_KIND_IMAGE` and `ELEMENT_KIND_GPU_VIEWPORT` with a visible border, defer the
        // border stroke to Step 4b so anti-aliased borders paint cleanly ON TOP of clipped texture edges.
        let border_px = snap_hairline(style.border_width, scale, no_snap);
        let has_bg = style.background.is_visible();
        let has_border = border_px > 0.0 && style.border_color.is_visible();
        let defer_textured_border = (node.kind == ELEMENT_KIND_IMAGE
            || node.kind == ELEMENT_KIND_GPU_VIEWPORT)
            && has_border;
        let intersects_clip = phys.x < clip_rect_px[2]
            && phys.x + phys.width > clip_rect_px[0]
            && phys.y < clip_rect_px[3]
            && phys.y + phys.height > clip_rect_px[1];
        if (has_bg || (has_border && !defer_textured_border))
            && phys.width > 0.0
            && phys.height > 0.0
            && intersects_clip
        {
            let emit_border_px = if defer_textured_border {
                0.0
            } else {
                border_px
            };
            let tag = KIND_QUAD
                | (style.background.gpu_palette_tag() << 8)
                | (style.border_color.gpu_palette_tag() << 16);
            self.push_instance(
                PrimitiveInstance {
                    rect_px: [phys.x, phys.y, phys.width, phys.height],
                    radii_or_uv: radii_px,
                    clip_rect_px,
                    params: [emit_border_px, 0.0, 0.0, 0.0],
                    packed_colors: [
                        tag,
                        style.background.literal_rgba8,
                        style.border_color.literal_rgba8,
                        0,
                    ],
                },
                StandaloneTextureKey::None,
            );
        }

        // 3. Intersect clip rect independently per axis with the inner padding-box (`phys` inset
        // by `border_px`) whenever `effective_overflow_x` or `effective_overflow_y` is non-visible.
        let content_clip = compute_content_clip(style, phys, border_px, clip_rect_px);

        // 4. Node content: text glyphs, 2-tier raster image, or offscreen `<GpuViewport>` texture.
        if node.kind == ELEMENT_KIND_TEXT
            && node.text_utf8_length > 0
            && style.text_color.is_visible()
        {
            self.emit_node_text(ctx, packet, idx, content_clip, glyph_count);
        } else if node.kind == ELEMENT_KIND_IMAGE && intersects_clip {
            self.emit_node_image(ctx, packet, idx, border_px, radii_px, content_clip);
        } else if node.kind == ELEMENT_KIND_GPU_VIEWPORT && intersects_clip {
            self.emit_node_viewport(packet, idx, border_px, radii_px, content_clip);
        }

        // 4b. Border-over-texture stroke so hairline borders sit cleanly above image/viewport pixels
        // while `.ravia` overlay children paint on top in Step 5.
        if defer_textured_border && phys.width > 0.0 && phys.height > 0.0 && intersects_clip {
            let tag = KIND_QUAD | (style.border_color.gpu_palette_tag() << 16);
            self.push_instance(
                PrimitiveInstance {
                    rect_px: [phys.x, phys.y, phys.width, phys.height],
                    radii_or_uv: radii_px,
                    clip_rect_px,
                    params: [border_px, 0.0, 0.0, 0.0],
                    packed_colors: [tag, 0, style.border_color.literal_rgba8, 0],
                },
                StandaloneTextureKey::None,
            );
        }

        // 5. Descend into children using `content_clip` (nested overlays defer to `overlay_scratch`).
        let mut child = node.first_child_index;
        while child != NONE_INDEX {
            self.emit_subtree(ctx, packet, child, content_clip, false, glyph_count);
            child = packet.nodes[child as usize].next_sibling_index;
        }
    }

    fn emit_node_shadow(
        &mut self,
        style: &crate::abi::Style,
        phys: PhysicalRect,
        radii_px: [f32; 4],
        scale: f32,
        clip_rect_px: [f32; 4],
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
            let tag = KIND_SHADOW | (style.shadow_color.gpu_palette_tag() << 8) | (255 << 16);
            self.push_instance(
                PrimitiveInstance {
                    rect_px: [phys.x, phys.y, phys.width, phys.height],
                    radii_or_uv: radii_px,
                    clip_rect_px,
                    params: [
                        shadow_horiz * scale,
                        shadow_vert * scale,
                        sh_blur * scale,
                        sh_spread * scale,
                    ],
                    packed_colors: [tag, style.shadow_color.literal_rgba8, 0, 0],
                },
                StandaloneTextureKey::None,
            );
        }
    }

    fn emit_node_text(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        clip_rect_px: [f32; 4],
        glyph_count: &mut u32,
    ) {
        let node = &packet.nodes[node_index];
        let layout_box = &packet.layout_boxes_out[node_index];
        let style = &node.style;
        let scale = packet.dpi_scale;
        let no_snap = (style.flags & STYLE_FLAG_ACTIVE_MOTION_NO_SNAP) != 0;
        let border_logical = finite_non_neg(style.border_width);
        let pad_left = finite_non_neg(style.padding.left) + border_logical;
        let pad_right = finite_non_neg(style.padding.right) + border_logical;
        let pad_top = finite_non_neg(style.padding.top) + border_logical;
        let pad_bottom = finite_non_neg(style.padding.bottom) + border_logical;
        let content_box = crate::abi::LayoutBox {
            x: layout_box.x + pad_left,
            y: layout_box.y + pad_top,
            width: layout_box.width - (pad_left + pad_right),
            height: layout_box.height - (pad_top + pad_bottom),
            content_width: layout_box.content_width,
            content_height: layout_box.content_height,
        };
        let content_phys = snap_rect(&content_box, scale, no_snap);
        let text_visible = content_phys.x < clip_rect_px[2]
            && content_phys.x + content_phys.width > clip_rect_px[0]
            && content_phys.y < clip_rect_px[3]
            && content_phys.y + content_phys.height > clip_rect_px[1];
        if content_box.width > 0.0
            && content_box.height > 0.0
            && content_phys.width > 0.0
            && content_phys.height > 0.0
            && text_visible
        {
            self.emit_text_glyphs(
                ctx,
                packet.node_text(node),
                TextShapeRequest {
                    font_size: style.font_size,
                    line_height: style.line_height,
                    font_weight: style.font_weight,
                    max_width_logical: content_box.width,
                    dpi_scale: scale,
                    origin_px: [content_phys.x, content_phys.y],
                    no_wrap: (style.flags & STYLE_FLAG_TEXT_NO_WRAP) != 0,
                    ellipsis: (style.flags & STYLE_FLAG_TEXT_ELLIPSIS) != 0,
                },
                style.text_color,
                clip_rect_px,
                glyph_count,
            );
        }
    }

    fn emit_text_glyphs(
        &mut self,
        ctx: &mut RaviaContext,
        text: &str,
        req: TextShapeRequest,
        text_color: crate::abi::ColorToken,
        clip_rect_px: [f32; 4],
        glyph_count: &mut u32,
    ) {
        self.glyph_scratch.clear();
        ctx.atlas_mut()
            .shape_and_rasterize(text, req, &mut self.glyph_scratch);
        let tag = KIND_GLYPH | (text_color.gpu_palette_tag() << 8) | (255 << 16);
        let count = self.glyph_scratch.len();
        for i in 0..count {
            let g = self.glyph_scratch[i];
            self.push_instance(
                PrimitiveInstance {
                    rect_px: g.rect_px,
                    radii_or_uv: g.uv,
                    clip_rect_px,
                    params: [0.0; 4],
                    packed_colors: [tag, text_color.literal_rgba8, 0, 0],
                },
                StandaloneTextureKey::None,
            );
            *glyph_count += 1;
        }
    }

    fn emit_node_image(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        border_px: f32,
        outer_radii_px: [f32; 4],
        clip_rect_px: [f32; 4],
    ) {
        let node = &packet.nodes[node_index];
        let handle = node.image_handle();
        if !handle.is_valid() {
            return;
        }
        let context_id = ctx.id();
        let Some(resolved) = self.image_cache.resolve_and_pin(
            context_id,
            handle,
            self.current_frame_id,
            ctx.image_store_mut(),
        ) else {
            return;
        };

        let layout_box = &packet.layout_boxes_out[node_index];
        let style = &node.style;
        let scale = packet.dpi_scale;
        let no_snap = (style.flags & STYLE_FLAG_ACTIVE_MOTION_NO_SNAP) != 0;
        let border_logical = finite_non_neg(style.border_width);
        let pad_left = finite_non_neg(style.padding.left) + border_logical;
        let pad_right = finite_non_neg(style.padding.right) + border_logical;
        let pad_top = finite_non_neg(style.padding.top) + border_logical;
        let pad_bottom = finite_non_neg(style.padding.bottom) + border_logical;
        let content_box = crate::abi::LayoutBox {
            x: layout_box.x + pad_left,
            y: layout_box.y + pad_top,
            width: layout_box.width - (pad_left + pad_right),
            height: layout_box.height - (pad_top + pad_bottom),
            content_width: layout_box.content_width,
            content_height: layout_box.content_height,
        };
        if content_box.width <= 0.0 || content_box.height <= 0.0 {
            return;
        }
        let content_phys = snap_rect(&content_box, scale, no_snap);
        if content_phys.width <= 0.0 || content_phys.height <= 0.0 {
            return;
        }

        let inner_radii = [
            (outer_radii_px[0] - border_px).max(0.0),
            (outer_radii_px[1] - border_px).max(0.0),
            (outer_radii_px[2] - border_px).max(0.0),
            (outer_radii_px[3] - border_px).max(0.0),
        ];

        let (dst_rect, uv_rect) = compute_fitted_image_rect_and_uv(
            content_phys,
            resolved.natural_width as f32,
            resolved.natural_height as f32,
            scale,
            resolved.uv_rect,
            style.image_fit(),
        );
        if dst_rect[2] <= 0.0 || dst_rect[3] <= 0.0 {
            return;
        }

        // Intersect hierarchical clip with the image's own content box (critical for `ImageFit::None`).
        let img_clip = [
            clip_rect_px[0].max(content_phys.x),
            clip_rect_px[1].max(content_phys.y),
            clip_rect_px[2].min(content_phys.x + content_phys.width),
            clip_rect_px[3].min(content_phys.y + content_phys.height),
        ];
        if img_clip[2] <= img_clip[0] || img_clip[3] <= img_clip[1] {
            return;
        }

        let tier_flag = u32::from(resolved.is_standalone);
        let tag = KIND_IMAGE | (255 << 8) | (255 << 16) | (tier_flag << 24);
        let standalone_key = if resolved.is_standalone {
            StandaloneTextureKey::Image(ContextImageKey { context_id, handle })
        } else {
            StandaloneTextureKey::None
        };
        self.push_instance(
            PrimitiveInstance {
                rect_px: dst_rect,
                radii_or_uv: uv_rect,
                clip_rect_px: img_clip,
                params: inner_radii,
                packed_colors: [tag, 0xFFFF_FFFF, 0, 0],
            },
            standalone_key,
        );
    }

    fn emit_node_viewport(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        border_px: f32,
        outer_radii_px: [f32; 4],
        clip_rect_px: [f32; 4],
    ) {
        let node = &packet.nodes[node_index];
        let handle = node.viewport_handle();
        if !handle.is_valid() {
            return;
        }
        let Some(resolved) = self.viewports.resolve_for_composite(handle) else {
            return;
        };
        let premul = resolved.premultiplied_alpha;
        let flip_y = resolved.flip_y;

        let layout_box = &packet.layout_boxes_out[node_index];
        let style = &node.style;
        let scale = packet.dpi_scale;
        let no_snap = (style.flags & STYLE_FLAG_ACTIVE_MOTION_NO_SNAP) != 0;
        let border_logical = finite_non_neg(style.border_width);
        let pad_left = finite_non_neg(style.padding.left) + border_logical;
        let pad_right = finite_non_neg(style.padding.right) + border_logical;
        let pad_top = finite_non_neg(style.padding.top) + border_logical;
        let pad_bottom = finite_non_neg(style.padding.bottom) + border_logical;
        let content_box = crate::abi::LayoutBox {
            x: layout_box.x + pad_left,
            y: layout_box.y + pad_top,
            width: layout_box.width - (pad_left + pad_right),
            height: layout_box.height - (pad_top + pad_bottom),
            content_width: layout_box.content_width,
            content_height: layout_box.content_height,
        };
        if content_box.width <= 0.0 || content_box.height <= 0.0 {
            return;
        }
        let content_phys = snap_rect(&content_box, scale, no_snap);
        if content_phys.width <= 0.0 || content_phys.height <= 0.0 {
            return;
        }

        let vp_clip = [
            clip_rect_px[0].max(content_phys.x),
            clip_rect_px[1].max(content_phys.y),
            clip_rect_px[2].min(content_phys.x + content_phys.width),
            clip_rect_px[3].min(content_phys.y + content_phys.height),
        ];
        if vp_clip[2] <= vp_clip[0] || vp_clip[3] <= vp_clip[1] {
            return;
        }

        let inner_radii = [
            (outer_radii_px[0] - border_px).max(0.0),
            (outer_radii_px[1] - border_px).max(0.0),
            (outer_radii_px[2] - border_px).max(0.0),
            (outer_radii_px[3] - border_px).max(0.0),
        ];
        let uv_rect = if flip_y {
            [0.0, 1.0, 1.0, 0.0]
        } else {
            [0.0, 0.0, 1.0, 1.0]
        };
        let tier_flag: u32 = if premul { 2 } else { 1 };
        let tag = KIND_IMAGE | (255 << 8) | (255 << 16) | (tier_flag << 24);
        self.push_instance(
            PrimitiveInstance {
                rect_px: [
                    content_phys.x,
                    content_phys.y,
                    content_phys.width,
                    content_phys.height,
                ],
                radii_or_uv: uv_rect,
                clip_rect_px: vp_clip,
                params: inner_radii,
                packed_colors: [tag, 0xFFFF_FFFF, 0, 0],
            },
            StandaloneTextureKey::Viewport(handle),
        );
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
const fn finite_non_neg(v: f32) -> f32 {
    if v.is_finite() && v > 0.0 {
        v
    } else {
        0.0
    }
}
