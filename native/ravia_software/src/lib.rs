//! Built-in `tiny-skia` CPU software renderer (`M14` `A7a` / `A7b`).
//!
//! Renders validated [`ValidatedFramePacket`] trees into reusable CPU pixel memory with zero
//! `wgpu` initialization, sharing glyph shaping/masks (`ravia_text::atlas::GlyphAtlas`),
//! staged image draining (`ravia_images::image_cache::ImageStagingStore`), and paint-preparation
//! math (`ravia_paint`) with the GPU backend.

#![forbid(unsafe_code)]

pub mod blit;
pub mod canvas;
mod canvas_path;
pub mod clip_mask;
pub mod damage;
mod damage_hash;
pub mod effects;
pub mod image_cache;
pub mod inputs;
pub mod raster;
pub mod text;

#[cfg(test)]
mod tests;

pub use inputs::PreparedRenderFrame;
use inputs::RenderServices;
use ravia_images::image_cache::ImageStagingStore;

use ravia_frame::abi::{
    RaviaImageCacheStats, RaviaRenderStats, RaviaStatus, ThemePalette, ValidatedFramePacket,
    ELEMENT_KIND_GPU_VIEWPORT, ELEMENT_KIND_IMAGE, ELEMENT_KIND_NATIVE_HOST, ELEMENT_KIND_TEXT,
    ELEMENT_KIND_VIDEO, NONE_INDEX, STYLE_FLAG_ACTIVE_MOTION_NO_SNAP, STYLE_FLAG_DISPLAY_NONE,
    STYLE_FLAG_OVERLAY_PORTAL,
};
use ravia_frame::abi_m14::{
    checked_cpu_buffer_bytes, validate_software_renderer_options, RaviaCpuPixelBufferView,
    RaviaSoftwareRendererOptions, CPU_COLOR_SPACE_SRGB, CPU_PIXEL_FORMAT_BGRA8_PREMUL,
    CPU_PIXEL_FORMAT_RGBA8_PREMUL,
};
use ravia_frame::abi_m4b::ELEMENT_KIND_ICON;
use ravia_frame::abi_m5a::ELEMENT_KIND_RICH_TEXT;
use ravia_frame::abi_m5b1::ELEMENT_KIND_CANVAS;
use ravia_frame::direction::resolve_node_rtl;
use ravia_geometry::snap::{snap_rect, PhysicalRect};
use ravia_paint::paint_common::{
    compute_content_clip, compute_inner_radii_per_side, finite_non_neg, has_any_border,
    is_node_hero_overlay, resolve_node_borders_px,
};
use ravia_paint::transform::{aabb_intersects_clip, node_visual_effect, Transform2D};
use ravia_text::atlas::PositionedGlyph;
use ravia_text::atlas_rich::{DecorationQuad, PositionedGlyphExt};

use self::blit::{
    clear_pixmap_rect, convert_premul_rgba_to_bgra, convert_premul_rgba_to_bgra_rect,
    unpremultiply_rgba8, unpremultiply_rgba8_rect,
};
use self::canvas::render_node_canvas;
use self::damage::{DamageOutcome, DamageTracker};
use self::effects::{
    paint_node_inner_shadows, paint_node_ripples, paint_node_shadows,
    resolve_unconditional_backdrop_fallback, resolve_unconditional_fx_fill_fallback,
};
use self::image_cache::{render_node_image, ImageCpuCache};
use self::raster::{
    clip_strictly_inside_rounded_rect, draw_box_fill, draw_node_borders, resolve_color_rgba8,
    ClipMaskPool,
};
use self::text::{render_node_icon, render_node_text, EpochBumped, GlyphAtlasCpuCache};

/// Built-in CPU software renderer backed by a reusable [`tiny_skia::Pixmap`].
pub struct RaviaSoftware {
    pixmap: tiny_skia::Pixmap,
    present_buf: Vec<u8>,
    width: u32,
    height: u32,
    stride_bytes: u32,
    preferred_format: u32,
    generation: u32,
    has_rendered: bool,
    is_leased: bool,
    current_frame_id: u64,
    current_theme: ThemePalette,
    last_render_stats: RaviaRenderStats,
    clips: ClipMaskPool,
    glyph_cache: GlyphAtlasCpuCache,
    image_cache: ImageCpuCache,
    damage: DamageTracker,
    last_damage_outcome: DamageOutcome,
    glyph_scratch: Vec<PositionedGlyph>,
    glyph_ext_scratch: Vec<PositionedGlyphExt>,
    decoration_scratch: Vec<DecorationQuad>,
    overlay_scratch: Vec<(u32, bool)>,
    path_layer_scratch: Vec<u8>,
}

impl RaviaSoftware {
    /// Creates a new built-in CPU software renderer honoring `SW2`/`SW3` bounds.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidArgument`], [`RaviaStatus::BudgetExceeded`], or
    /// [`RaviaStatus::OutOfMemory`].
    pub fn create(options: &RaviaSoftwareRendererOptions) -> Result<Self, RaviaStatus> {
        let (stride_bytes, _) = validate_software_renderer_options(options)?;
        let pixmap = tiny_skia::Pixmap::new(options.width, options.height)
            .ok_or(RaviaStatus::OutOfMemory)?;
        Ok(Self {
            pixmap,
            present_buf: Vec::new(),
            width: options.width,
            height: options.height,
            stride_bytes,
            preferred_format: options.preferred_format,
            generation: 0,
            has_rendered: false,
            is_leased: false,
            current_frame_id: 0,
            current_theme: ThemePalette::default(),
            last_render_stats: RaviaRenderStats::default(),
            clips: ClipMaskPool::new(),
            glyph_cache: GlyphAtlasCpuCache::new(),
            image_cache: ImageCpuCache::new(options.max_image_cache_bytes),
            damage: DamageTracker::new(),
            last_damage_outcome: DamageOutcome::Full,
            glyph_scratch: Vec::with_capacity(256),
            glyph_ext_scratch: Vec::with_capacity(256),
            decoration_scratch: Vec::with_capacity(32),
            overlay_scratch: Vec::with_capacity(16),
            path_layer_scratch: Vec::new(),
        })
    }

    /// Current framebuffer physical width in pixels.
    #[must_use]
    pub const fn width(&self) -> u32 {
        self.width
    }

    /// Current framebuffer physical height in pixels.
    #[must_use]
    pub const fn height(&self) -> u32 {
        self.height
    }

    /// Resizes the backing CPU framebuffer in-place (preserving old buffer on validation errors).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::RenderFailed`] if leased, [`RaviaStatus::InvalidArgument`] /
    /// [`RaviaStatus::BudgetExceeded`] on invalid dimensions, or [`RaviaStatus::OutOfMemory`].
    pub fn resize(&mut self, width: u32, height: u32) -> Result<(), RaviaStatus> {
        if self.is_leased {
            return Err(RaviaStatus::RenderFailed);
        }
        let (stride_bytes, _) = checked_cpu_buffer_bytes(width, height)?;
        if width == self.width && height == self.height {
            return Ok(());
        }
        let next_pixmap = tiny_skia::Pixmap::new(width, height).ok_or(RaviaStatus::OutOfMemory)?;
        self.pixmap = next_pixmap;
        self.present_buf.clear();
        self.present_buf.shrink_to_fit();
        self.path_layer_scratch.clear();
        self.path_layer_scratch.shrink_to_fit();
        self.width = width;
        self.height = height;
        self.stride_bytes = stride_bytes;
        self.clips.release();
        self.damage.invalidate();
        self.has_rendered = false;
        Ok(())
    }

    /// Updates the stored [`ThemePalette`] used for subsequent renders.
    pub const fn set_theme(&mut self, palette: &ThemePalette) {
        self.current_theme = *palette;
    }

    /// Checks whether this renderer can be destroyed (fails with [`RaviaStatus::RenderFailed`]
    /// while a pixel lease is active).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::RenderFailed`] when `is_leased` is `true`.
    pub const fn can_destroy(&self) -> Result<(), RaviaStatus> {
        if self.is_leased {
            Err(RaviaStatus::RenderFailed)
        } else {
            Ok(())
        }
    }

    /// Acquires a read-only leased view over the latest rendered pixel buffer.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::RenderFailed`] if already leased, or
    /// [`RaviaStatus::CacheInvalidated`] before Frame 1 or after a dimension-changing resize.
    pub fn acquire_pixels(&mut self) -> Result<RaviaCpuPixelBufferView, RaviaStatus> {
        if self.is_leased {
            return Err(RaviaStatus::RenderFailed);
        }
        if !self.has_rendered {
            return Err(RaviaStatus::CacheInvalidated);
        }
        let (data_ptr, byte_length) = if self.preferred_format == CPU_PIXEL_FORMAT_RGBA8_PREMUL {
            (self.pixmap.data().as_ptr(), self.pixmap.data().len())
        } else {
            (self.present_buf.as_ptr(), self.present_buf.len())
        };
        self.is_leased = true;
        Ok(RaviaCpuPixelBufferView {
            data_ptr,
            byte_length,
            width: self.width,
            height: self.height,
            stride_bytes: self.stride_bytes,
            pixel_format: self.preferred_format,
            color_space: CPU_COLOR_SPACE_SRGB,
            generation: self.generation,
        })
    }

    /// Releases an active pixel lease (idempotent).
    pub const fn release_pixels(&mut self) {
        self.is_leased = false;
    }

    /// Copies the latest rendered frame as tightly packed straight sRGB `RGBA8` bytes directly
    /// into `out_rgba`, or performs a dimension query when `out_rgba` is `None`.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::CacheInvalidated`] when no valid frame is available, or
    /// [`RaviaStatus::OutOfMemory`] when `out_rgba` is smaller than `width * height * 4`.
    pub fn copy_rgba8(&self, out_rgba: Option<&mut [u8]>) -> Result<(), RaviaStatus> {
        if !self.has_rendered {
            return Err(RaviaStatus::CacheInvalidated);
        }
        let Some(dst) = out_rgba else {
            return Ok(());
        };
        let needed = self.pixmap.data().len();
        if dst.len() < needed {
            return Err(RaviaStatus::OutOfMemory);
        }
        unpremultiply_rgba8(self.pixmap.data(), &mut dst[..needed]);
        Ok(())
    }

    /// Updates the bounded CPU image cache byte budget (`>= 1 MiB`).
    pub fn set_image_cache_budget(&mut self, max_bytes: u64) {
        self.image_cache.set_budget_bytes(max_bytes);
    }

    /// Trims the bounded CPU image cache (and releases clip masks, path scratch & glyph mirrors
    /// when `aggressive`).
    pub fn trim_image_cache(
        &mut self,
        context_id: u64,
        images: &mut ImageStagingStore,
        aggressive: bool,
    ) {
        self.image_cache
            .trim(context_id, images, self.current_frame_id, aggressive);
        if aggressive {
            self.clips.release();
            self.glyph_cache.clear();
            self.path_layer_scratch.clear();
            self.path_layer_scratch.shrink_to_fit();
            self.damage.invalidate();
        }
    }

    /// Returns current bounded CPU image cache telemetry.
    #[must_use]
    pub fn image_cache_stats(&self) -> RaviaImageCacheStats {
        self.image_cache.stats()
    }

    /// Forces the next rendered frame to perform a full redraw (used by bit-exact damage tests).
    pub const fn invalidate_damage(&mut self) {
        self.damage.invalidate();
    }

    /// Returns `true` while a pixel view is currently leased by the host.
    #[must_use]
    pub const fn is_leased(&self) -> bool {
        self.is_leased
    }

    /// Returns the most recent [`DamageOutcome`] computed by [`Self::render_frame`].
    #[must_use]
    pub const fn last_damage_outcome(&self) -> DamageOutcome {
        self.last_damage_outcome
    }

    /// Detaches a disposing context, freeing its cached CPU images and glyph mirrors.
    pub fn detach_context(&mut self, context_id: u64, images: &mut ImageStagingStore) {
        self.image_cache.detach_context(context_id, images);
        self.glyph_cache.detach_context(context_id);
        self.damage.invalidate();
    }

    /// Syncs staged images, evaluates conservative dirty-rect damage, paints a solved
    /// [`PreparedRenderFrame`] into reusable CPU pixel memory, updates `present_buf` when
    /// non-`Rgba8Premul`, and returns deterministic [`RaviaRenderStats`].
    ///
    /// # Errors
    /// Returns [`RaviaStatus::RenderFailed`] if leased.
    #[allow(clippy::too_many_lines)]
    pub fn render_frame(
        &mut self,
        inputs: PreparedRenderFrame<'_, '_, '_>,
        palette: Option<&ThemePalette>,
    ) -> Result<RaviaRenderStats, RaviaStatus> {
        if self.is_leased {
            return Err(RaviaStatus::RenderFailed);
        }
        if let Some(p) = palette {
            self.current_theme = *p;
        }
        self.current_frame_id = self.current_frame_id.wrapping_add(1).max(1);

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
        self.image_cache.pin_frame_handles(
            services.context_id,
            packet.nodes,
            packet.node_ext_indices,
            packet.node_exts,
            packet.canvas_commands,
            self.current_frame_id,
        );
        self.image_cache.sync_from_store(
            services.context_id,
            services.images,
            self.current_frame_id,
        );

        let damage_outcome = self.damage.compute_damage(
            services.context_id,
            self.width,
            self.height,
            &self.current_theme,
            services.atlas.epoch(),
            services.atlas.color_epoch(),
            self.image_cache.mutation_epoch(),
            packet,
        );
        self.last_damage_outcome = damage_outcome;

        if damage_outcome == DamageOutcome::Unchanged && self.has_rendered {
            self.generation = self.generation.wrapping_add(1).max(1);
            let mut stats = self.last_render_stats;
            stats.atlas_used_bytes = services.atlas.used_bytes();
            return Ok(stats);
        }

        let mut partial_rect = match damage_outcome {
            DamageOutcome::Partial(r) => Some(r),
            DamageOutcome::Full | DamageOutcome::Unchanged => None,
        };

        let mut stats = RaviaRenderStats::default();
        if let Some(r) = partial_rect {
            clear_pixmap_rect(&mut self.pixmap, r);
        } else {
            self.pixmap.data_mut().fill(0);
        }

        if !packet.nodes.is_empty() && packet.root_node_index != NONE_INDEX {
            for attempt in 0..2 {
                if attempt == 1 {
                    partial_rect = None;
                    self.pixmap.data_mut().fill(0);
                    stats = RaviaRenderStats::default();
                }
                let root_clip = match partial_rect {
                    Some([x0, y0, x1, y1]) => [x0 as f32, y0 as f32, x1 as f32, y1 as f32],
                    None => [0.0, 0.0, self.width as f32, self.height as f32],
                };
                self.clips.begin_frame();
                let start_epoch = services.atlas.epoch();
                let start_color_epoch = services.atlas.color_epoch();
                match self.paint_frame_passes(
                    &mut services,
                    packet,
                    root_clip,
                    start_epoch,
                    start_color_epoch,
                    &mut stats,
                ) {
                    Ok(()) => break,
                    Err(EpochBumped) => {
                        if attempt == 1 {
                            self.damage.invalidate();
                            break;
                        }
                    }
                }
            }
        }

        self.damage.update_post_render_epochs(
            services.atlas.epoch(),
            services.atlas.color_epoch(),
            self.image_cache.mutation_epoch(),
        );
        self.sync_present_buffer(partial_rect);
        self.has_rendered = true;
        self.generation = self.generation.wrapping_add(1).max(1);
        stats.atlas_used_bytes = services.atlas.used_bytes();
        self.last_render_stats = stats;
        Ok(stats)
    }

    fn sync_present_buffer(&mut self, partial_rect: Option<[u32; 4]>) {
        if self.preferred_format == CPU_PIXEL_FORMAT_RGBA8_PREMUL {
            return;
        }
        let needed = self.pixmap.data().len();
        let resized = self.present_buf.len() != needed;
        if resized {
            self.present_buf.resize(needed, 0);
        }
        let sub_rect = if resized { None } else { partial_rect };
        if self.preferred_format == CPU_PIXEL_FORMAT_BGRA8_PREMUL {
            if let Some(rect) = sub_rect {
                convert_premul_rgba_to_bgra_rect(
                    self.pixmap.data(),
                    &mut self.present_buf,
                    self.width,
                    rect,
                );
            } else {
                convert_premul_rgba_to_bgra(self.pixmap.data(), &mut self.present_buf);
            }
        } else if let Some(rect) = sub_rect {
            unpremultiply_rgba8_rect(self.pixmap.data(), &mut self.present_buf, self.width, rect);
        } else {
            unpremultiply_rgba8(self.pixmap.data(), &mut self.present_buf);
        }
    }

    fn paint_frame_passes(
        &mut self,
        services: &mut RenderServices<'_>,
        packet: &ValidatedFramePacket<'_>,
        root_clip: [f32; 4],
        start_epoch: u64,
        start_color_epoch: u64,
        stats: &mut RaviaRenderStats,
    ) -> Result<(), EpochBumped> {
        self.overlay_scratch.clear();
        let root_rtl = packet.is_default_rtl();
        self.paint_subtree(
            services,
            packet,
            packet.root_node_index,
            root_clip,
            Transform2D::IDENTITY,
            1.0,
            false,
            root_rtl,
            start_epoch,
            start_color_epoch,
            stats,
        )?;

        let mut q = 0_usize;
        while q < self.overlay_scratch.len() {
            let (overlay_idx, overlay_parent_rtl) = self.overlay_scratch[q];
            q += 1;
            self.clips.begin_frame();
            self.paint_subtree(
                services,
                packet,
                overlay_idx,
                root_clip,
                Transform2D::IDENTITY,
                1.0,
                true,
                overlay_parent_rtl,
                start_epoch,
                start_color_epoch,
                stats,
            )?;
        }
        Ok(())
    }

    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    fn paint_subtree(
        &mut self,
        services: &mut RenderServices<'_>,
        packet: &ValidatedFramePacket<'_>,
        node_index: u32,
        clip_rect_px: [f32; 4],
        parent_transform: Transform2D,
        parent_opacity: f32,
        allow_self_overlay: bool,
        parent_rtl: bool,
        start_epoch: u64,
        start_color_epoch: u64,
        stats: &mut RaviaRenderStats,
    ) -> Result<(), EpochBumped> {
        let idx = node_index as usize;
        let node = &packet.nodes[idx];
        let style = &node.style;
        if (style.flags & STYLE_FLAG_DISPLAY_NONE) != 0 {
            return Ok(());
        }
        if !allow_self_overlay
            && ((style.flags & STYLE_FLAG_OVERLAY_PORTAL) != 0 || is_node_hero_overlay(packet, idx))
        {
            self.overlay_scratch.push((node_index, parent_rtl));
            return Ok(());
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
            return Ok(());
        }

        if clip_rect_px[2] <= clip_rect_px[0] || clip_rect_px[3] <= clip_rect_px[1] {
            let mut child = node.first_child_index;
            while child != NONE_INDEX {
                self.paint_subtree(
                    services,
                    packet,
                    child,
                    [0.0; 4],
                    transform,
                    effective_opacity,
                    false,
                    effective_rtl,
                    start_epoch,
                    start_color_epoch,
                    stats,
                )?;
                child = packet.nodes[child as usize].next_sibling_index;
            }
            return Ok(());
        }

        let no_snap =
            (style.flags & STYLE_FLAG_ACTIVE_MOTION_NO_SNAP) != 0 || !transform.is_identity();
        let local_phys = snap_rect(layout_box, scale, no_snap);
        let (_, aabb) = transform.map_physical_rect(local_phys);
        let local_rect = [
            local_phys.x,
            local_phys.y,
            local_phys.width,
            local_phys.height,
        ];
        let local_radii = [
            finite_non_neg(style.border_radius.top_left) * scale,
            finite_non_neg(style.border_radius.top_right) * scale,
            finite_non_neg(style.border_radius.bottom_right) * scale,
            finite_non_neg(style.border_radius.bottom_left) * scale,
        ];
        let (local_borders_px, screen_borders_px) = resolve_node_borders_px(
            style,
            layout_ext,
            scale,
            transform.uniform_scale(),
            no_snap,
            true,
        );
        let intersects_clip = aabb_intersects_clip(aabb, clip_rect_px);

        let palette = self.current_theme;

        // 1. Simplified outer shadows (inline + ExtraShadows).
        if local_phys.width > 0.0 && local_phys.height > 0.0 {
            let shadow_drawn = paint_node_shadows(
                &mut self.pixmap,
                &mut self.clips,
                packet,
                idx,
                local_rect,
                local_radii,
                scale,
                effective_opacity,
                clip_rect_px,
                transform,
                &palette,
            );
            record_primitives(stats, shadow_drawn);
        }

        // 2. Unconditional M13 GPU-FX backdrop degradation (BackdropBlur / LiquidGlass / FlutedGlass).
        let backdrop_fallback = resolve_unconditional_backdrop_fallback(packet, idx);
        let effective_bg = backdrop_fallback.unwrap_or(style.background);
        let gradient = if intersects_clip && backdrop_fallback.is_none() {
            packet.node_gradient(idx)
        } else {
            None
        };

        let has_border = has_any_border(local_borders_px) && style.border_color.is_visible();
        let defer_textured_border = matches!(
            node.kind,
            ELEMENT_KIND_IMAGE
                | ELEMENT_KIND_GPU_VIEWPORT
                | ELEMENT_KIND_VIDEO
                | ELEMENT_KIND_NATIVE_HOST
        ) && has_border;

        // 3. Node background fill + gradient + FX_LAYER_FILL fallback + ripples + inner shadows + borders.
        if intersects_clip
            && local_phys.width > 0.0
            && local_phys.height > 0.0
            && node.kind != ELEMENT_KIND_NATIVE_HOST
        {
            let bg_rgba = if effective_bg.is_visible() {
                resolve_color_rgba8(effective_bg, &palette, effective_opacity)
            } else {
                [0; 4]
            };
            let fill_count = draw_box_fill(
                &mut self.pixmap,
                &mut self.clips,
                local_rect,
                local_radii,
                bg_rgba,
                gradient,
                &palette,
                effective_opacity,
                clip_rect_px,
                transform,
            );
            record_primitives(stats, fill_count);

            if !effective_bg.is_visible() && gradient.is_none() {
                if let Some(fx_fallback) = resolve_unconditional_fx_fill_fallback(packet, idx) {
                    let fx_rgba = resolve_color_rgba8(fx_fallback, &palette, effective_opacity);
                    let fx_count = draw_box_fill(
                        &mut self.pixmap,
                        &mut self.clips,
                        local_rect,
                        local_radii,
                        fx_rgba,
                        None,
                        &palette,
                        effective_opacity,
                        clip_rect_px,
                        transform,
                    );
                    record_primitives(stats, fx_count);
                }
            }

            let ripple_count = paint_node_ripples(
                &mut self.pixmap,
                &mut self.clips,
                packet,
                idx,
                local_rect,
                local_radii,
                scale,
                effective_opacity,
                clip_rect_px,
                transform,
                &palette,
            );
            record_primitives(stats, ripple_count);

            let inner_shadow_count = paint_node_inner_shadows(
                &mut self.pixmap,
                &mut self.clips,
                packet,
                idx,
                local_rect,
                local_radii,
                local_borders_px,
                scale,
                effective_opacity,
                clip_rect_px,
                transform,
                &palette,
            );
            record_primitives(stats, inner_shadow_count);

            if has_border && !defer_textured_border {
                let border_rgba =
                    resolve_color_rgba8(style.border_color, &palette, effective_opacity);
                let border_count = draw_node_borders(
                    &mut self.pixmap,
                    &mut self.clips,
                    local_rect,
                    local_radii,
                    local_borders_px,
                    border_rgba,
                    clip_rect_px,
                    transform,
                );
                record_primitives(stats, border_count);
            }
        }

        // 4. Compute hierarchical content clip & optional nested rounded clip mask.
        let clip_box = PhysicalRect {
            x: aabb[0],
            y: aabb[1],
            width: (aabb[2] - aabb[0]).max(0.0),
            height: (aabb[3] - aabb[1]).max(0.0),
        };
        let content_clip = compute_content_clip(style, clip_box, screen_borders_px, clip_rect_px);
        let content_clip_non_empty =
            content_clip[2] > content_clip[0] && content_clip[3] > content_clip[1];

        let mut pushed_rclip = false;
        let mut rclip_non_empty = content_clip_non_empty;
        let needs_child_rclip = content_clip_non_empty
            && style.effective_overflow_x() != 0
            && style.effective_overflow_y() != 0
            && (node.first_child_index != NONE_INDEX
                || matches!(
                    node.kind,
                    ELEMENT_KIND_TEXT | ELEMENT_KIND_RICH_TEXT | ELEMENT_KIND_CANVAS
                ));
        if needs_child_rclip {
            let inner_radii = compute_inner_radii_per_side(local_radii, local_borders_px);
            if inner_radii[0] > 0.25
                || inner_radii[1] > 0.25
                || inner_radii[2] > 0.25
                || inner_radii[3] > 0.25
            {
                let bt = local_borders_px[0].max(0.0);
                let br = local_borders_px[1].max(0.0);
                let bb = local_borders_px[2].max(0.0);
                let bl = local_borders_px[3].max(0.0);
                let inner_w = (local_phys.width - bl - br).max(0.0);
                let inner_h = (local_phys.height - bt - bb).max(0.0);
                let inner_rect = [local_phys.x + bl, local_phys.y + bt, inner_w, inner_h];
                let clip_covered_by_flat_interior =
                    transform.is_axis_aligned() && transform.a >= 0.0 && transform.d >= 0.0 && {
                        let mapped_inner = if transform.is_identity() {
                            inner_rect
                        } else {
                            [
                                transform.a.mul_add(inner_rect[0], transform.tx),
                                transform.d.mul_add(inner_rect[1], transform.ty),
                                (inner_rect[2] * transform.a).abs(),
                                (inner_rect[3] * transform.d).abs(),
                            ]
                        };
                        let s = if transform.is_identity() {
                            1.0
                        } else {
                            transform.a.max(transform.d)
                        };
                        let mapped_r = [
                            inner_radii[0] * s,
                            inner_radii[1] * s,
                            inner_radii[2] * s,
                            inner_radii[3] * s,
                        ];
                        clip_strictly_inside_rounded_rect(mapped_inner, mapped_r, content_clip)
                    };
                if inner_w > 0.0 && inner_h > 0.0 && !clip_covered_by_flat_interior {
                    pushed_rclip = true;
                    rclip_non_empty = self.clips.push_rounded_clip(
                        inner_rect,
                        inner_radii,
                        transform,
                        content_clip,
                        self.width,
                        self.height,
                    );
                }
            }
        }

        // 5. Node leaf content (Text / RichText / Icon / Image / Canvas).
        let content_result = if rclip_non_empty {
            self.paint_node_content(
                services,
                packet,
                idx,
                local_borders_px,
                local_radii,
                content_clip,
                intersects_clip,
                transform,
                effective_opacity,
                effective_rtl,
                &palette,
                start_epoch,
                start_color_epoch,
                stats,
            )
        } else {
            Ok(())
        };
        if let Err(err) = content_result {
            if pushed_rclip {
                self.clips.pop_rounded_clip();
            }
            return Err(err);
        }

        // 6. Recurse into children under `content_clip` and active rounded clip mask.
        let child_clip = if rclip_non_empty {
            content_clip
        } else {
            [0.0; 4]
        };
        let mut child = node.first_child_index;
        while child != NONE_INDEX {
            let res = self.paint_subtree(
                services,
                packet,
                child,
                child_clip,
                transform,
                effective_opacity,
                false,
                effective_rtl,
                start_epoch,
                start_color_epoch,
                stats,
            );
            if let Err(err) = res {
                if pushed_rclip {
                    self.clips.pop_rounded_clip();
                }
                return Err(err);
            }
            child = packet.nodes[child as usize].next_sibling_index;
        }

        if pushed_rclip {
            self.clips.pop_rounded_clip();
        }

        // 7. Deferred textured border painted cleanly on top of rounded media content.
        if defer_textured_border
            && intersects_clip
            && local_phys.width > 0.0
            && local_phys.height > 0.0
        {
            let border_rgba = resolve_color_rgba8(style.border_color, &palette, effective_opacity);
            let border_count = draw_node_borders(
                &mut self.pixmap,
                &mut self.clips,
                local_rect,
                local_radii,
                local_borders_px,
                border_rgba,
                clip_rect_px,
                transform,
            );
            record_primitives(stats, border_count);
        }

        Ok(())
    }

    #[allow(clippy::too_many_arguments)]
    fn paint_node_content(
        &mut self,
        services: &mut RenderServices<'_>,
        packet: &ValidatedFramePacket<'_>,
        idx: usize,
        local_borders_px: [f32; 4],
        local_radii: [f32; 4],
        content_clip: [f32; 4],
        intersects_clip: bool,
        transform: Transform2D,
        effective_opacity: f32,
        effective_rtl: bool,
        palette: &ThemePalette,
        start_epoch: u64,
        start_color_epoch: u64,
        stats: &mut RaviaRenderStats,
    ) -> Result<(), EpochBumped> {
        let node = &packet.nodes[idx];
        if (node.kind == ELEMENT_KIND_TEXT || node.kind == ELEMENT_KIND_RICH_TEXT)
            && node.text_utf8_length > 0
        {
            let counts = render_node_text(
                &mut self.pixmap,
                &mut self.clips,
                &mut self.glyph_cache,
                &mut self.glyph_scratch,
                &mut self.glyph_ext_scratch,
                &mut self.decoration_scratch,
                services.context_id,
                services.atlas,
                packet,
                idx,
                palette,
                content_clip,
                transform,
                effective_opacity,
                effective_rtl,
                self.current_frame_id,
                start_epoch,
                start_color_epoch,
            )?;
            stats.glyph_count = stats.glyph_count.saturating_add(counts.glyph_count);
            record_primitives(stats, counts.glyph_count + counts.extra_primitives);
        } else if node.kind == ELEMENT_KIND_ICON && intersects_clip {
            let icon_glyphs = render_node_icon(
                &mut self.pixmap,
                &self.clips,
                &mut self.glyph_cache,
                services.context_id,
                services.atlas,
                packet,
                idx,
                palette,
                content_clip,
                transform,
                effective_opacity,
                self.current_frame_id,
                start_epoch,
                start_color_epoch,
            )?;
            stats.glyph_count = stats.glyph_count.saturating_add(icon_glyphs);
            record_primitives(stats, icon_glyphs);
        } else if node.kind == ELEMENT_KIND_IMAGE && intersects_clip {
            let img_drawn = render_node_image(
                &mut self.pixmap,
                &mut self.clips,
                &mut self.image_cache,
                services.context_id,
                services.images,
                packet,
                idx,
                local_borders_px,
                local_radii,
                content_clip,
                transform,
                effective_opacity,
                self.current_frame_id,
                palette,
            );
            record_primitives(stats, img_drawn);
        } else if node.kind == ELEMENT_KIND_CANVAS {
            let canvas_counts = render_node_canvas(
                &mut self.pixmap,
                &mut self.clips,
                &mut self.glyph_cache,
                &mut self.image_cache,
                &mut self.glyph_ext_scratch,
                &mut self.decoration_scratch,
                &mut self.path_layer_scratch,
                services,
                packet,
                idx,
                content_clip,
                transform,
                effective_opacity,
                palette,
                self.current_frame_id,
                start_epoch,
                start_color_epoch,
            )?;
            stats.glyph_count = stats.glyph_count.saturating_add(canvas_counts.glyph_count);
            record_primitives(stats, canvas_counts.primitives + canvas_counts.glyph_count);
        }
        Ok(())
    }
}

#[inline]
const fn record_primitives(stats: &mut RaviaRenderStats, count: u32) {
    if count > 0 {
        stats.draw_calls = stats.draw_calls.saturating_add(1);
        stats.instance_count = stats.instance_count.saturating_add(count);
    }
}
