//! Shared single-pass `wgpu` renderer (`render_to_view`).
//!
//! Powers both live `CAMetalLayer` surfaces (`Bgra8Unorm`, `desired_maximum_frame_latency = 1`)
//! and deterministic headless offscreen rendering (`Rgba8Unorm`).

mod headless;
mod pipeline;
mod surface;

use std::mem::{align_of, size_of};

use crate::abi::{
    RaviaRenderStats, RaviaStatus, ThemePalette, ValidatedFramePacket, NONE_INDEX,
    STYLE_FLAG_ACTIVE_MOTION_NO_SNAP, STYLE_FLAG_OVERLAY_PORTAL, STYLE_FLAG_TEXT_NO_WRAP,
};
use crate::atlas::{PositionedGlyph, TextShapeRequest};
use crate::layout::{snap_hairline, snap_rect, RaviaContext};

use self::pipeline::{
    create_atlas_texture, create_bind_group, create_bind_group_layout, create_render_pipeline,
};

pub use self::headless::RaviaHeadless;
#[cfg(test)]
pub(crate) use self::pipeline::select_present_mode;
pub use self::surface::RaviaSurface;

const INITIAL_INSTANCE_CAPACITY: usize = 512;
const KIND_SHADOW: u32 = 0;
const KIND_QUAD: u32 = 1;
const KIND_GLYPH: u32 = 2;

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
    viewport_buffer: wgpu::Buffer,
    theme_buffer: wgpu::Buffer,
    atlas_texture: wgpu::Texture,
    atlas_sampler: wgpu::Sampler,
    bind_group: wgpu::BindGroup,
    atlas_width: u32,
    atlas_height: u32,
    synced_atlas_epoch: u64,
    synced_upload_count: usize,
    instance_buffer: wgpu::Buffer,
    instance_capacity: usize,
    instances: Vec<PrimitiveInstance>,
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
        let pipeline = create_render_pipeline(&device, &bind_group_layout, target_format);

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

        let atlas_width = 1024_u32;
        let atlas_height = 1024_u32;
        let atlas_texture = create_atlas_texture(&device, atlas_width, atlas_height);
        let atlas_sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("ravia_glyph_sampler"),
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            ..wgpu::SamplerDescriptor::default()
        });

        let bind_group = create_bind_group(
            &device,
            &bind_group_layout,
            &viewport_buffer,
            &theme_buffer,
            &atlas_texture,
            &atlas_sampler,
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
            viewport_buffer,
            theme_buffer,
            atlas_texture,
            atlas_sampler,
            bind_group,
            atlas_width,
            atlas_height,
            synced_atlas_epoch: u64::MAX,
            synced_upload_count: 0,
            instance_buffer,
            instance_capacity: INITIAL_INSTANCE_CAPACITY,
            instances: Vec::with_capacity(INITIAL_INSTANCE_CAPACITY),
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

    /// Runs layout, builds the flat `80B` instance list with hierarchical clipping, and syncs
    /// dirty glyph atlas bytes + instance buffer to the GPU.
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
        ctx.compute_layout(packet)?;

        self.instances.clear();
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
                glyph_count = 0;
                self.emit_frame_passes(ctx, packet, root_clip, &mut glyph_count);
            }
        }

        self.sync_atlas(ctx);
        self.upload_instances();

        self.last_stats = RaviaRenderStats {
            draw_calls: u32::from(!self.instances.is_empty()),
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
        let uniform = ViewportUniform {
            viewport_px: [width_px.max(1) as f32, height_px.max(1) as f32],
            atlas_size_px: [self.atlas_width as f32, self.atlas_height as f32],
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

            if !self.instances.is_empty() {
                pass.set_pipeline(&self.pipeline);
                pass.set_bind_group(0, &self.bind_group, &[]);
                pass.set_vertex_buffer(0, self.instance_buffer.slice(..));
                pass.draw(0..6, 0..self.instances.len() as u32);
            }
        }

        self.queue.submit(std::iter::once(encoder.finish()));
        self.device.poll(wgpu::Maintain::Poll);
        self.last_stats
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
            self.instances.push(PrimitiveInstance {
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
            });
        }

        // 2. Rounded SDF quad with optional hairline border (clip-culled when completely off-screen).
        let border_px = snap_hairline(style.border_width, scale, no_snap);
        let has_bg = style.background.is_visible();
        let has_border = border_px > 0.0 && style.border_color.is_visible();
        let intersects_clip = phys.x < clip_rect_px[2]
            && phys.x + phys.width > clip_rect_px[0]
            && phys.y < clip_rect_px[3]
            && phys.y + phys.height > clip_rect_px[1];
        if (has_bg || has_border) && phys.width > 0.0 && phys.height > 0.0 && intersects_clip {
            let tag = KIND_QUAD
                | (style.background.gpu_palette_tag() << 8)
                | (style.border_color.gpu_palette_tag() << 16);
            self.instances.push(PrimitiveInstance {
                rect_px: [phys.x, phys.y, phys.width, phys.height],
                radii_or_uv: radii_px,
                clip_rect_px,
                params: [border_px, 0.0, 0.0, 0.0],
                packed_colors: [
                    tag,
                    style.background.literal_rgba8,
                    style.border_color.literal_rgba8,
                    0,
                ],
            });
        }

        // 3. Intersect clip rect independently per axis with the inner padding-box (`phys` inset
        // by `border_px`) whenever `effective_overflow_x` or `effective_overflow_y` is non-visible.
        let clip_x = style.effective_overflow_x() != 0;
        let clip_y = style.effective_overflow_y() != 0;
        let content_clip = if clip_x || clip_y {
            let mut next = clip_rect_px;
            if clip_x {
                let clip_left = phys.x + border_px;
                let clip_right = (phys.x + phys.width - border_px).max(clip_left);
                next[0] = next[0].max(clip_left);
                next[2] = next[2].min(clip_right).max(next[0]);
            }
            if clip_y {
                let clip_top = phys.y + border_px;
                let clip_bottom = (phys.y + phys.height - border_px).max(clip_top);
                next[1] = next[1].max(clip_top);
                next[3] = next[3].min(clip_bottom).max(next[1]);
            }
            next
        } else {
            clip_rect_px
        };

        // 4. Text glyphs (inset into inner content box past padding + border; skip collapsed boxes).
        if node.kind == 1 && node.text_utf8_length > 0 && style.text_color.is_visible() {
            self.emit_node_text(ctx, packet, idx, content_clip, glyph_count);
        }

        // 5. Descend into children using `content_clip` (nested overlays defer to `overlay_scratch`).
        let mut child = node.first_child_index;
        while child != NONE_INDEX {
            self.emit_subtree(ctx, packet, child, content_clip, false, glyph_count);
            child = packet.nodes[child as usize].next_sibling_index;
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
        for g in &self.glyph_scratch {
            self.instances.push(PrimitiveInstance {
                rect_px: g.rect_px,
                radii_or_uv: g.uv,
                clip_rect_px,
                params: [0.0; 4],
                packed_colors: [tag, text_color.literal_rgba8, 0, 0],
            });
            *glyph_count += 1;
        }
    }

    fn sync_atlas(&mut self, ctx: &RaviaContext) {
        let atlas = ctx.atlas();
        let target_w = atlas.width();
        let target_h = atlas.height();
        let target_epoch = atlas.epoch();

        let size_changed = target_w != self.atlas_width || target_h != self.atlas_height;
        let epoch_changed = self.synced_atlas_epoch != target_epoch;
        if epoch_changed || size_changed {
            // Recreate texture when dimensions changed or after a post-init epoch reset;
            // initial sync at matching dimensions reuses the pre-created texture.
            if size_changed || self.synced_atlas_epoch != u64::MAX {
                self.atlas_width = target_w;
                self.atlas_height = target_h;
                self.atlas_texture =
                    create_atlas_texture(&self.device, self.atlas_width, self.atlas_height);
                self.bind_group = create_bind_group(
                    &self.device,
                    &self.bind_group_layout,
                    &self.viewport_buffer,
                    &self.theme_buffer,
                    &self.atlas_texture,
                    &self.atlas_sampler,
                );
            }
            self.synced_atlas_epoch = target_epoch;
            self.synced_upload_count = 0;
        }

        let uploads = atlas.uploads();
        if self.synced_upload_count >= uploads.len() {
            return;
        }

        for upload in &uploads[self.synced_upload_count..] {
            if upload.width == 0 || upload.height == 0 {
                continue;
            }
            self.queue.write_texture(
                wgpu::TexelCopyTextureInfo {
                    texture: &self.atlas_texture,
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
        }
        self.synced_upload_count = uploads.len();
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
