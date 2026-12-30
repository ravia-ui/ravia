//! Shared single-pass `wgpu` renderer (`render_to_view`).
//!
//! Powers both live `CAMetalLayer` surfaces (`Bgra8Unorm`, `desired_maximum_frame_latency = 1`)
//! and deterministic headless offscreen rendering (`Rgba8Unorm`).

pub mod adapter_select;
mod batch_encode;
mod blur_pass;
mod blur_pool;
pub mod canvas_clips;
mod canvas_vector;
mod emit_borders;
mod emit_m13;
mod emit_m4b;
mod emit_m5a;
mod emit_m5a2;
mod emit_m5b1;
mod emit_m6c;
mod emit_m8b;
pub mod frame_extras;
mod fx_glass;
mod fx_pass;
mod glyph_atlas_gpu;
pub mod headless;
pub mod image_atlas;
mod image_atlas_compressed;
mod image_fit;
pub mod inputs;
mod light_pass;
pub mod native_heap;
pub mod pipeline;
pub mod platform;
pub mod surface;
pub use ravia_paint::transform;
#[cfg(any(test, feature = "test-support"))]
pub use ravia_paint::transform::pack_opacity_and_rotation;
#[cfg(feature = "three")]
pub mod three_producer;
pub mod video;
#[cfg(target_vendor = "apple")]
pub mod video_metal;
mod video_renderer;
pub mod viewport;
pub mod viewport_alloc;
mod viewport_compute;
pub mod viewport_external;
#[cfg(target_vendor = "apple")]
pub mod viewport_metal;
mod viewport_pass;
pub mod viewport_producers;
mod viewport_renderer;
#[cfg(target_os = "android")]
pub mod viewport_vulkan;
pub mod viewport_vulkan_rules;

#[cfg(test)]
mod tests;

pub use inputs::PreparedRenderFrame;
use inputs::RenderServices;
use ravia_images::image_cache::ImageStagingStore;
use ravia_text::atlas::GlyphAtlas;

use std::mem::{align_of, size_of};

use ravia_frame::abi::{
    RaviaImageCacheStats, RaviaRenderStats, ThemePalette, ValidatedFramePacket,
    ELEMENT_KIND_GPU_VIEWPORT, ELEMENT_KIND_IMAGE, ELEMENT_KIND_NATIVE_HOST, ELEMENT_KIND_TEXT,
    ELEMENT_KIND_VIDEO, NONE_INDEX, STYLE_FLAG_ACTIVE_MOTION_NO_SNAP, STYLE_FLAG_DISPLAY_NONE,
    STYLE_FLAG_OVERLAY_PORTAL,
};
use ravia_frame::abi_m13::{FX_LAYER_OVERLAY, RENDER_CAP_BACKDROP_BLUR};
use ravia_frame::abi_m5a::ELEMENT_KIND_RICH_TEXT;
use ravia_frame::abi_m5b1::ELEMENT_KIND_CANVAS;
use ravia_frame::abi_video::RaviaVideoHandle;
use ravia_frame::abi_viewport::RaviaViewportHandle;
use ravia_frame::direction::resolve_node_rtl;
use ravia_geometry::snap::PhysicalRect;
use ravia_text::atlas::PositionedGlyph;
use ravia_text::atlas_rich::{DecorationQuad, PositionedGlyphExt};

use self::blur_pass::{BlurPipelineSet, RenderSegment};
use self::blur_pool::{BlurScratchPool, MAX_BLUR_PASSES_PER_FRAME};
use self::canvas_clips::CanvasClipTable;
use self::canvas_vector::VectorCanvasCache;
use self::emit_borders::{has_asymmetric_borders, resolve_node_borders_px};
use self::emit_m13::M13RendererState;
use self::emit_m6c::is_node_hero_overlay;
use self::frame_extras::FrameExtrasTable;
use self::glyph_atlas_gpu::{GlyphAtlasGpuCache, PrimaryBindGroupResources};
use self::image_atlas::{ContextImageKey, ImageGpuCache};
use self::image_fit::compute_content_clip;
use self::pipeline::{
    create_bind_group_layout, create_hole_punch_render_pipeline, create_render_pipelines,
    create_standalone_image_bind_group_layout, create_video_bind_group_layout,
    create_video_render_pipeline, BlendPipelineKind, BlendPipelineSet,
};
use self::transform::{
    aabb_intersects_clip, map_layout_box_for_gpu, node_visual_effect, Transform2D,
};
use self::video::VideoRegistry;
use self::viewport::ViewportRegistry;

pub use self::headless::RaviaHeadless;
#[cfg(any(test, feature = "test-support"))]
pub use self::pipeline::select_present_mode;
pub use self::surface::RaviaSurface;
#[cfg(any(test, feature = "test-support"))]
pub use self::surface::{
    classify_capture_format, copy_capture_rows_to_rgba8, select_surface_format,
    select_surface_format_for_flags, select_swapchain_alpha_mode, CapturePixelFormat,
};

const INITIAL_INSTANCE_CAPACITY: usize = 512;
const KIND_SHADOW: u32 = 0;
const KIND_QUAD: u32 = 1;
const KIND_GLYPH: u32 = 2;
pub(crate) const KIND_IMAGE: u32 = 3;
pub(crate) const KIND_OVAL: u32 = 5;
pub(crate) const KIND_SEGMENT: u32 = 6;
pub(crate) const KIND_DASHED_RRECT: u32 = 7;
pub(crate) const KIND_INNER_SHADOW: u32 = 8;

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub(crate) enum BatchKind {
    Primary,
    PrimaryBlended(BlendPipelineKind),
    StandaloneImage(ContextImageKey),
    StandaloneImageBlended(ContextImageKey, BlendPipelineKind),
    VectorCanvas(u64, BlendPipelineKind),
    Viewport(RaviaViewportHandle),
    VideoYuv(RaviaVideoHandle),
    NativeHolePunch,
    FxCore,
    FxProcedural,
    LightSceneFloor(u16),
    LightSceneSpecular(u16),
}

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub(crate) struct DrawBatch {
    pub start: u32,
    pub count: u32,
    pub kind: BatchKind,
}

/// Viewport, atlas dimensions, and per-frame EDR headroom uniform (`32` bytes).
#[repr(C)]
#[derive(Copy, Clone, Debug, bytemuck::Pod, bytemuck::Zeroable)]
pub(crate) struct ViewportUniform {
    viewport_px: [f32; 2],
    atlas_size_px: [f32; 2],
    edr_flags: [f32; 4],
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
    device: wgpu::Device,
    queue: wgpu::Queue,
    pipeline: wgpu::RenderPipeline,
    blend_pipelines: BlendPipelineSet,
    video_pipeline: wgpu::RenderPipeline,
    hole_punch_pipeline: wgpu::RenderPipeline,
    blur_pipelines: Option<BlurPipelineSet>,
    blur_pool: BlurScratchPool,
    m13: M13RendererState,
    bind_group_layout: wgpu::BindGroupLayout,
    standalone_image_layout: wgpu::BindGroupLayout,
    video_bind_group_layout: wgpu::BindGroupLayout,
    viewport_buffer: wgpu::Buffer,
    theme_buffer: wgpu::Buffer,
    frame_extras: FrameExtrasTable,
    canvas_clips: CanvasClipTable,
    active_rclip_slot: u32,
    atlas_sampler: wgpu::Sampler,
    image_sampler: wgpu::Sampler,
    image_cache: ImageGpuCache,
    vector_cache: VectorCanvasCache,
    glyph_atlases: GlyphAtlasGpuCache,
    viewports: ViewportRegistry,
    /// Process-unique identity of `device`, handed to native viewport producers.
    device_key: u64,
    videos: VideoRegistry,
    current_frame_id: u64,
    last_prepared_context_id: u64,
    cached_frame_invalidated: bool,
    instance_buffer: wgpu::Buffer,
    instance_capacity: usize,
    instances: Vec<PrimitiveInstance>,
    batches: Vec<DrawBatch>,
    render_segments: Vec<RenderSegment>,
    segment_batch_cursor: usize,
    blur_pass_count: usize,
    in_foreground_blur: bool,
    root_clip_px: [f32; 4],
    glyph_scratch: Vec<PositionedGlyph>,
    glyph_ext_scratch: Vec<PositionedGlyphExt>,
    pub(crate) decoration_scratch: Vec<DecorationQuad>,
    overlay_scratch: Vec<(u32, bool)>,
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

/// Source of process-unique [`SharedRenderer::device_key`] values (starts at `1`).
static NEXT_DEVICE_KEY: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(1);

impl SharedRenderer {
    #[allow(clippy::too_many_lines)]
    pub(crate) fn new(
        device: wgpu::Device,
        queue: wgpu::Queue,
        target_format: wgpu::TextureFormat,
        msaa4_supported: bool,
    ) -> Self {
        let bind_group_layout = create_bind_group_layout(&device);
        let standalone_image_layout = create_standalone_image_bind_group_layout(&device);
        let video_bind_group_layout = create_video_bind_group_layout(&device);
        let (pipeline, blend_pipelines) = create_render_pipelines(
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
        let viewports = ViewportRegistry::new(&device, msaa4_supported);
        let videos = VideoRegistry::new(&device);
        let frame_extras = FrameExtrasTable::new(&device);
        let canvas_clips = CanvasClipTable::new(&device);
        let blur_pool = BlurScratchPool::new(target_format);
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
            blend_pipelines,
            video_pipeline,
            hole_punch_pipeline,
            blur_pipelines: None,
            blur_pool,
            m13: M13RendererState::new(target_format),
            bind_group_layout,
            standalone_image_layout,
            video_bind_group_layout,
            viewport_buffer,
            theme_buffer,
            frame_extras,
            canvas_clips,
            active_rclip_slot: 0,
            root_clip_px: [0.0; 4],
            atlas_sampler,
            image_sampler,
            image_cache,
            vector_cache: VectorCanvasCache::new(),
            glyph_atlases,
            viewports,
            device_key: NEXT_DEVICE_KEY.fetch_add(1, std::sync::atomic::Ordering::Relaxed),
            videos,
            current_frame_id: 0,
            last_prepared_context_id: 0,
            cached_frame_invalidated: false,
            instance_buffer,
            instance_capacity: INITIAL_INSTANCE_CAPACITY,
            instances: Vec::with_capacity(INITIAL_INSTANCE_CAPACITY),
            batches: Vec::with_capacity(16),
            render_segments: Vec::with_capacity(16),
            segment_batch_cursor: 0,
            blur_pass_count: 0,
            in_foreground_blur: false,
            glyph_scratch: Vec::with_capacity(256),
            glyph_ext_scratch: Vec::with_capacity(256),
            decoration_scratch: Vec::with_capacity(32),
            overlay_scratch: Vec::with_capacity(16),
            current_theme: default_theme,
            last_stats: RaviaRenderStats::default(),
        }
    }

    /// Returns a bitmask of GPU-supported compressed texture families (`bit 0 = BC7`, `bit 1 = ASTC`).
    #[must_use]
    pub fn supported_compressed_format_mask(&self) -> u32 {
        image_atlas_compressed::compressed_format_mask_from_features(self.device.features())
    }

    /// Updates the GPU `ThemePalette` UBO in O(1) without touching layout or cached instances.
    /// Marks cached frames invalidated when rasterized `VectorCanvasCache` layers depend on theme slots.
    pub fn set_theme(&mut self, palette: &ThemePalette) {
        self.current_theme = *palette;
        self.queue
            .write_buffer(&self.theme_buffer, 0, bytemuck::bytes_of(palette));
        if self.vector_cache.has_theme_dependent_layer() {
            self.cached_frame_invalidated = true;
        }
    }

    /// Updates the configured GPU image cache byte budget (`MaxImageCacheBytes`).
    pub fn set_image_cache_budget(&mut self, max_bytes: u64) {
        self.image_cache.set_budget_bytes(max_bytes);
    }

    /// Trims GPU image cache memory; `aggressive == true` drops all textures and invalidates cached batches.
    pub fn trim_image_cache(
        &mut self,
        context_id: u64,
        images: &mut ImageStagingStore,
        aggressive: bool,
    ) {
        let (atlas_recreated, evicted_any) = self.image_cache.trim(
            &self.device,
            &self.queue,
            context_id,
            images,
            self.current_frame_id,
            aggressive,
        );
        let vector_evicted = self.vector_cache.trim(aggressive);
        if atlas_recreated {
            self.rebuild_primary_bind_group();
        }
        let m13_evicted = if aggressive {
            self.blur_pool.release();
            self.m13.release_gpu_resources()
        } else {
            false
        };
        if aggressive && (evicted_any || atlas_recreated || vector_evicted || m13_evicted) {
            self.cached_frame_invalidated = true;
        }
    }

    /// Immediately drops lazily allocated Dual-Kawase blur scratch textures (called on resize / trim).
    pub fn release_blur_pool(&mut self) {
        self.blur_pool.release();
    }

    /// Test telemetry: resident byte count of the Dual-Kawase blur scratch pool.
    #[cfg(any(test, feature = "test-support"))]
    #[must_use]
    pub fn blur_pool_resident_bytes(&self) -> u64 {
        self.blur_pool.resident_bytes()
    }

    /// Test telemetry: number of GPU blur passes recorded during the most recent `prepare_frame`.
    #[cfg(any(test, feature = "test-support"))]
    #[must_use]
    pub const fn blur_pass_count(&self) -> usize {
        self.blur_pass_count
    }

    /// Returns current GPU image cache telemetry (including resident `VectorCanvasCache` bytes).
    #[must_use]
    pub fn image_cache_stats(&self) -> RaviaImageCacheStats {
        let mut stats = self.image_cache.stats();
        stats.resident_bytes = stats
            .resident_bytes
            .saturating_add(self.vector_cache.resident_bytes());
        stats
    }

    /// True after an aggressive image trim or viewport state transition invalidated cached GPU batches.
    #[must_use]
    pub const fn is_cached_frame_invalidated(&self) -> bool {
        self.cached_frame_invalidated
    }

    /// Detaches a context from this shared renderer before disposal (or on explicit detach),
    /// releasing all GPU image cache entries and cached glyph atlas textures owned by `context_id`,
    /// enqueuing removed image handles into `images`'s eviction queue, and invalidating cached
    /// batches when affected.
    pub fn detach_context(&mut self, context_id: u64, images: &mut ImageStagingStore) {
        let (atlas_recreated, removed_images) =
            self.image_cache
                .detach_context(&self.device, &self.queue, context_id, images);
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
                self.blur_pool.release();
                self.m13.release_gpu_resources();
                self.vector_cache.clear();
            }
        }
        let _ = (removed_images, removed_glyph_atlas);
    }

    /// Test telemetry for the bounded per-context GPU glyph atlas cache:
    /// `(recreation_count, uploaded_glyph_count, live_context_slot_count, reused_slot_count)`.
    #[cfg(any(test, feature = "test-support"))]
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

    /// Syncs staged images, builds the flat `80B` instance list with painter's-order batches
    /// from a solved [`PreparedRenderFrame`], and uploads dirty glyph atlas + instance buffer bytes.
    pub fn prepare_frame(
        &mut self,
        inputs: PreparedRenderFrame<'_, '_, '_>,
        viewport_width_px: u32,
        viewport_height_px: u32,
    ) {
        self.current_frame_id = self.current_frame_id.wrapping_add(1).max(1);
        self.cached_frame_invalidated = false;
        self.vector_cache.begin_frame(self.current_frame_id);

        let PreparedRenderFrame {
            packet,
            context_id,
            atlas,
            images,
        } = inputs;
        let mut services = RenderServices {
            context_id,
            atlas,
            images,
        };
        // Pre-pin handles referenced by this frame before uploading newly staged images so
        // frame-pinned LRU never evicts a texture actively rendered in the same frame.
        self.image_cache.pin_frame_handles(
            services.context_id,
            packet.nodes,
            packet.node_ext_indices,
            packet.node_exts,
            packet.canvas_commands,
            self.current_frame_id,
        );

        // Drain newly staged images into the 2-tier GPU cache once before instance emission.
        if self.image_cache.sync_from_store(
            &self.device,
            &self.queue,
            &self.standalone_image_layout,
            services.context_id,
            services.images,
            self.current_frame_id,
        ) {
            self.rebuild_primary_bind_group();
        }

        self.sync_m13_frame_flags(packet);
        self.reset_emit_buffers();
        let mut glyph_count = 0_u32;

        if !packet.nodes.is_empty() && packet.root_node_index != NONE_INDEX {
            let root_clip = [
                0.0,
                0.0,
                viewport_width_px as f32,
                viewport_height_px as f32,
            ];
            self.root_clip_px = root_clip;
            let start_epoch = services.atlas.epoch();
            let start_color_epoch = services.atlas.color_epoch();
            self.emit_frame_passes(&mut services, packet, root_clip, &mut glyph_count);
            // If `grow_or_reset` fired mid-frame on either monochrome or color atlas, re-emit once.
            if services.atlas.epoch() != start_epoch
                || services.atlas.color_epoch() != start_color_epoch
            {
                self.reset_emit_buffers();
                glyph_count = 0;
                self.emit_frame_passes(&mut services, packet, root_clip, &mut glyph_count);
            }
        }

        self.sync_atlas(services.context_id, services.atlas);
        self.frame_extras.upload(&self.queue);
        self.canvas_clips.upload(&self.queue);
        self.upload_instances();
        self.upload_m13_resources();
        self.last_prepared_context_id = services.context_id;

        self.last_stats = RaviaRenderStats {
            draw_calls: self.batches.len() as u32,
            instance_count: (self.instances.len() + self.m13.fx_instances.len()) as u32
                + self.m13.light_draw_count,
            glyph_count,
            atlas_used_bytes: services.atlas.used_bytes(),
        };
    }

    fn reset_emit_buffers(&mut self) {
        self.instances.clear();
        self.batches.clear();
        self.render_segments.clear();
        self.segment_batch_cursor = 0;
        self.blur_pass_count = 0;
        self.in_foreground_blur = false;
        self.frame_extras.clear();
        self.canvas_clips.clear();
        self.m13.clear_frame();
    }

    pub(crate) fn push_instance(&mut self, mut inst: PrimitiveInstance, kind: BatchKind) {
        if self.active_rclip_slot != 0
            && matches!(
                kind,
                BatchKind::Primary
                    | BatchKind::PrimaryBlended(_)
                    | BatchKind::StandaloneImage(_)
                    | BatchKind::StandaloneImageBlended(_, _)
                    | BatchKind::VectorCanvas(_, _)
                    | BatchKind::Viewport(_)
            )
        {
            inst.packed_colors[0] = canvas_clips::stamp_rclip_slot_if_empty(
                inst.packed_colors[0],
                self.active_rclip_slot,
            );
        }
        let idx = self.instances.len() as u32;
        self.instances.push(inst);
        if self.batches.len() > self.segment_batch_cursor {
            if let Some(last) = self.batches.last_mut() {
                if last.kind == kind {
                    last.count += 1;
                    return;
                }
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
        services: &mut RenderServices<'_>,
        packet: &ValidatedFramePacket<'_>,
        root_clip: [f32; 4],
        glyph_count: &mut u32,
    ) {
        self.overlay_scratch.clear();
        self.active_rclip_slot = 0;
        let root_rtl = packet.is_default_rtl();
        self.emit_subtree(
            services,
            packet,
            packet.root_node_index,
            root_clip,
            Transform2D::IDENTITY,
            1.0,
            false,
            root_rtl,
            glyph_count,
        );
        // Pass 2: Drain collected `OverlayPortal` roots (including nested overlays) with full viewport clip
        // into the same instance buffer -> 1 single-pass GPU draw call.
        let mut q = 0_usize;
        while q < self.overlay_scratch.len() {
            let (overlay_idx, overlay_parent_rtl) = self.overlay_scratch[q];
            q += 1;
            self.active_rclip_slot = 0;
            self.emit_subtree(
                services,
                packet,
                overlay_idx,
                root_clip,
                Transform2D::IDENTITY,
                1.0,
                true,
                overlay_parent_rtl,
                glyph_count,
            );
        }
        self.active_rclip_slot = 0;
        self.flush_pending_draw_segment();
    }

    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    fn emit_subtree(
        &mut self,
        services: &mut RenderServices<'_>,
        packet: &ValidatedFramePacket<'_>,
        node_index: u32,
        clip_rect_px: [f32; 4],
        parent_transform: Transform2D,
        parent_opacity: f32,
        allow_self_overlay: bool,
        parent_rtl: bool,
        glyph_count: &mut u32,
    ) {
        let idx = node_index as usize;
        let node = &packet.nodes[idx];
        let style = &node.style;
        if (style.flags & STYLE_FLAG_DISPLAY_NONE) != 0 {
            return;
        }
        if !allow_self_overlay
            && ((style.flags & STYLE_FLAG_OVERLAY_PORTAL) != 0 || is_node_hero_overlay(packet, idx))
        {
            // Push incoming `parent_rtl` before resolving the overlay root's own `TextDirection`
            // in Pass 2 so `LayoutCache` hits never read stale RTL state.
            self.overlay_scratch.push((node_index, parent_rtl));
            return;
        }
        let layout_ext = packet.node_layout_ext(idx);
        let effective_rtl = resolve_node_rtl(layout_ext, parent_rtl);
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

        let (borders_px, screen_borders_px) =
            resolve_node_borders_px(style, layout_ext, scale, uniform_scale, no_snap, use_affine);
        let intersects_clip = aabb_intersects_clip(aabb, clip_rect_px);
        let parent_rclip = self.active_rclip_slot;
        let fg_blur_px = packet
            .node_effect(idx)
            .map_or(0.0, |fx| fx.safe_foreground_blur_px() * effect_scale);
        let fg_blur_decal = packet
            .node_effect(idx)
            .is_some_and(|fx| fx.is_foreground_blur_decal());
        let fg_aabb = if fg_blur_px > 0.0 {
            let pad = fg_blur_px * 3.0;
            [aabb[0] - pad, aabb[1] - pad, aabb[2] + pad, aabb[3] + pad]
        } else {
            aabb
        };
        let capture_fg_blur = fg_blur_px > 0.0
            && (packet.effective_capabilities() & RENDER_CAP_BACKDROP_BLUR) != 0
            && !self.in_foreground_blur
            && self.blur_pass_count < MAX_BLUR_PASSES_PER_FRAME
            && aabb_intersects_clip(fg_aabb, clip_rect_px);
        let fg_batch_start = if capture_fg_blur {
            self.flush_pending_draw_segment();
            self.in_foreground_blur = true;
            self.blur_pass_count += 1;
            self.batches.len()
        } else {
            0
        };

        // Defer ancestor clip_rect_px & parent_rclip to fs_fg_composite so glow orbs positioned
        // partially/just outside an overflow-hidden parent blur cleanly before clipping.
        let subtree_rclip = if capture_fg_blur { 0 } else { parent_rclip };
        let emit_clip = if capture_fg_blur {
            self.root_clip_px
        } else {
            clip_rect_px
        };
        let emit_intersects = if capture_fg_blur {
            true
        } else {
            intersects_clip
        };
        self.active_rclip_slot = subtree_rclip;

        let defer_textured_border = self.emit_node_chrome(
            packet,
            node_index,
            phys,
            radii_px,
            borders_px,
            effect_scale,
            effective_opacity,
            emit_clip,
            emit_intersects,
            packed_fx,
            transform,
            use_affine,
        );

        let clip_box = PhysicalRect {
            x: aabb[0],
            y: aabb[1],
            width: (aabb[2] - aabb[0]).max(0.0),
            height: (aabb[3] - aabb[1]).max(0.0),
        };
        let content_clip = compute_content_clip(style, clip_box, screen_borders_px, emit_clip);
        let asymmetric_rounded = has_asymmetric_borders(borders_px)
            && (radii_px[0] > 0.25
                || radii_px[1] > 0.25
                || radii_px[2] > 0.25
                || radii_px[3] > 0.25);
        let is_media_kind = matches!(
            node.kind,
            ELEMENT_KIND_IMAGE | ELEMENT_KIND_VIDEO | ELEMENT_KIND_GPU_VIEWPORT
        );
        let force_media_rclip = is_media_kind && asymmetric_rounded;
        let child_rclip = if node.first_child_index != NONE_INDEX
            || force_media_rclip
            || matches!(
                node.kind,
                ELEMENT_KIND_CANVAS | ELEMENT_KIND_TEXT | ELEMENT_KIND_RICH_TEXT
            ) {
            self.canvas_clips.push_node_content_clip(
                style,
                phys,
                radii_px,
                borders_px,
                transform,
                use_affine,
                force_media_rclip,
                subtree_rclip,
            )
        } else {
            subtree_rclip
        };

        self.active_rclip_slot =
            if node.kind == ELEMENT_KIND_NATIVE_HOST || (is_media_kind && !asymmetric_rounded) {
                subtree_rclip
            } else {
                child_rclip
            };
        self.emit_node_content(
            services,
            packet,
            idx,
            borders_px,
            radii_px,
            content_clip,
            emit_intersects,
            transform,
            effective_opacity,
            packed_fx,
            use_affine,
            effective_rtl,
            glyph_count,
        );
        self.active_rclip_slot = subtree_rclip;

        if defer_textured_border && emit_intersects {
            self.emit_deferred_textured_border(
                style, phys, radii_px, borders_px, emit_clip, packed_fx,
            );
        }

        let light_specular_slot = self.maybe_emit_light_scene_floor(
            packet,
            idx,
            phys,
            aabb,
            radii_px,
            emit_clip,
            transform,
            use_affine,
            effective_opacity,
        );

        self.active_rclip_slot = child_rclip;
        let mut child = node.first_child_index;
        while child != NONE_INDEX {
            self.emit_subtree(
                services,
                packet,
                child,
                content_clip,
                transform,
                effective_opacity,
                false,
                effective_rtl,
                glyph_count,
            );
            child = packet.nodes[child as usize].next_sibling_index;
        }
        self.active_rclip_slot = subtree_rclip;
        if let Some(scene_slot) = light_specular_slot {
            self.emit_light_scene_specular(scene_slot);
        }
        self.emit_node_fx_layer(
            packet,
            idx,
            FX_LAYER_OVERLAY,
            phys,
            radii_px,
            effect_scale,
            emit_clip,
            emit_intersects,
            packed_fx,
        );
        self.active_rclip_slot = parent_rclip;

        if capture_fg_blur {
            self.in_foreground_blur = false;
            let fg_batch_end = self.batches.len();
            if fg_batch_end > fg_batch_start {
                self.render_segments.push(RenderSegment::ForegroundBlur {
                    batch_start: fg_batch_start,
                    batch_end: fg_batch_end,
                    blur_px: fg_blur_px,
                    decal: fg_blur_decal,
                    clip_rect_px,
                    rclip_slot: parent_rclip,
                });
                self.segment_batch_cursor = fg_batch_end;
            } else {
                self.blur_pass_count = self.blur_pass_count.saturating_sub(1);
            }
        }
    }

    fn sync_atlas(&mut self, context_id: u64, atlas: &GlyphAtlas) {
        self.glyph_atlases.sync_context(
            context_id,
            atlas,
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

pub(crate) use ravia_paint::paint_common::finite_non_neg;
