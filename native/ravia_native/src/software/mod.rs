//! Built-in `tiny-skia` CPU software renderer (`M14` `A7a` / `M14a.1`).
//!
//! Renders validated [`ValidatedFramePacket`] trees into reusable CPU pixel memory with zero
//! `wgpu` initialization, sharing layout (`RaviaContext::compute_layout`), glyph shaping/masks
//! (`GlyphAtlas`), staged image draining (`ImageStagingStore`), and paint-preparation math
//! (`crate::paint_common`) with the GPU backend.

pub mod clip_mask;
pub mod image_cache;
pub mod raster;
pub mod text;

use crate::abi::{
    ColorToken, RaviaImageCacheStats, RaviaRenderStats, RaviaStatus, ThemePalette,
    ValidatedFramePacket, ELEMENT_KIND_GPU_VIEWPORT, ELEMENT_KIND_IMAGE, ELEMENT_KIND_NATIVE_HOST,
    ELEMENT_KIND_TEXT, ELEMENT_KIND_VIDEO, NONE_INDEX, STYLE_FLAG_ACTIVE_MOTION_NO_SNAP,
    STYLE_FLAG_DISPLAY_NONE, STYLE_FLAG_OVERLAY_PORTAL,
};
use crate::abi_m13::{
    FX_FLAG_THEME_AWARE_FALLBACK, FX_KIND_FLUTED_GLASS, FX_KIND_LIQUID_GLASS, FX_LAYER_BACKDROP,
    FX_LAYER_FILL,
};
use crate::abi_m14::{
    checked_cpu_buffer_bytes, validate_software_renderer_options, RaviaCpuPixelBufferView,
    RaviaSoftwareRendererOptions, CPU_COLOR_SPACE_SRGB, CPU_PIXEL_FORMAT_BGRA8_PREMUL,
    CPU_PIXEL_FORMAT_RGBA8_PREMUL,
};
use crate::abi_m4b::ELEMENT_KIND_ICON;
use crate::abi_m5a::ELEMENT_KIND_RICH_TEXT;
use crate::atlas::PositionedGlyph;
use crate::atlas_rich::{DecorationQuad, PositionedGlyphExt};
use crate::gpu::transform::{aabb_intersects_clip, node_visual_effect, Transform2D};
use crate::layout::{snap_rect, PhysicalRect, RaviaContext};
use crate::layout_direction::resolve_node_rtl;
use crate::paint_common::{
    compute_content_clip, compute_inner_radii_per_side, finite_non_neg, has_any_border,
    is_node_hero_overlay, resolve_degraded_backdrop_background, resolve_degraded_fx_fill,
    resolve_node_borders_px,
};

use self::image_cache::{render_node_image, ImageCpuCache};
use self::raster::{
    convert_premul_rgba_to_bgra, draw_box_fill, draw_node_borders, draw_simplified_shadow,
    resolve_color_rgba8, unpremultiply_rgba8, ClipMaskPool,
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
    clips: ClipMaskPool,
    glyph_cache: GlyphAtlasCpuCache,
    image_cache: ImageCpuCache,
    glyph_scratch: Vec<PositionedGlyph>,
    glyph_ext_scratch: Vec<PositionedGlyphExt>,
    decoration_scratch: Vec<DecorationQuad>,
    overlay_scratch: Vec<(u32, bool)>,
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
            clips: ClipMaskPool::new(),
            glyph_cache: GlyphAtlasCpuCache::new(),
            image_cache: ImageCpuCache::new(options.max_image_cache_bytes),
            glyph_scratch: Vec::with_capacity(256),
            glyph_ext_scratch: Vec::with_capacity(256),
            decoration_scratch: Vec::with_capacity(32),
            overlay_scratch: Vec::with_capacity(16),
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
        self.width = width;
        self.height = height;
        self.stride_bytes = stride_bytes;
        self.clips.release();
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

    /// Trims the bounded CPU image cache (and releases clip masks & glyph mirrors when `aggressive`).
    pub fn trim_image_cache(&mut self, ctx: &mut RaviaContext, aggressive: bool) {
        self.image_cache.trim(
            ctx.id(),
            ctx.image_store_mut(),
            self.current_frame_id,
            aggressive,
        );
        if aggressive {
            self.clips.release();
            self.glyph_cache.clear();
        }
    }

    /// Returns current bounded CPU image cache telemetry.
    #[must_use]
    pub fn image_cache_stats(&self) -> RaviaImageCacheStats {
        self.image_cache.stats()
    }

    /// Detaches a disposing [`RaviaContext`], freeing its cached CPU images and glyph mirrors.
    pub fn detach_context(&mut self, ctx: &mut RaviaContext) {
        let context_id = ctx.id();
        self.image_cache
            .detach_context(context_id, ctx.image_store_mut());
        self.glyph_cache.detach_context(context_id);
    }

    /// Runs Flexbox layout, syncs staged images, paints the frame into reusable CPU pixel memory,
    /// updates `present_buf` when non-`Rgba8Premul`, and returns deterministic [`RaviaRenderStats`].
    ///
    /// # Errors
    /// Returns [`RaviaStatus::RenderFailed`] if leased, or propagates layout errors from
    /// [`RaviaContext::compute_layout`].
    pub fn render_frame(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &mut ValidatedFramePacket<'_>,
        palette: Option<&ThemePalette>,
    ) -> Result<RaviaRenderStats, RaviaStatus> {
        if self.is_leased {
            return Err(RaviaStatus::RenderFailed);
        }
        if let Some(p) = palette {
            self.current_theme = *p;
        }
        self.current_frame_id = self.current_frame_id.wrapping_add(1).max(1);

        ctx.compute_layout(packet)?;

        let context_id = ctx.id();
        self.image_cache.pin_frame_handles(
            context_id,
            packet.nodes,
            packet.node_ext_indices,
            packet.node_exts,
            packet.canvas_commands,
            self.current_frame_id,
        );
        self.image_cache
            .sync_from_store(context_id, ctx.image_store_mut(), self.current_frame_id);

        let mut stats = RaviaRenderStats::default();
        self.pixmap.data_mut().fill(0);

        if !packet.nodes.is_empty() && packet.root_node_index != NONE_INDEX {
            let root_clip = [0.0, 0.0, self.width as f32, self.height as f32];
            for attempt in 0..2 {
                if attempt == 1 {
                    self.pixmap.data_mut().fill(0);
                    stats = RaviaRenderStats::default();
                }
                self.clips.begin_frame();
                let start_epoch = ctx.atlas().epoch();
                let start_color_epoch = ctx.atlas().color_epoch();
                match self.paint_frame_passes(
                    ctx,
                    packet,
                    root_clip,
                    start_epoch,
                    start_color_epoch,
                    &mut stats,
                ) {
                    Ok(()) => break,
                    Err(EpochBumped) => {
                        if attempt == 1 {
                            break;
                        }
                    }
                }
            }
        }

        self.sync_present_buffer();
        self.has_rendered = true;
        self.generation = self.generation.wrapping_add(1).max(1);
        stats.atlas_used_bytes = ctx.atlas().used_bytes();
        Ok(stats)
    }

    fn sync_present_buffer(&mut self) {
        if self.preferred_format == CPU_PIXEL_FORMAT_RGBA8_PREMUL {
            return;
        }
        let needed = self.pixmap.data().len();
        if self.present_buf.len() != needed {
            self.present_buf.resize(needed, 0);
        }
        if self.preferred_format == CPU_PIXEL_FORMAT_BGRA8_PREMUL {
            convert_premul_rgba_to_bgra(self.pixmap.data(), &mut self.present_buf);
        } else {
            unpremultiply_rgba8(self.pixmap.data(), &mut self.present_buf);
        }
    }

    fn paint_frame_passes(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &ValidatedFramePacket<'_>,
        root_clip: [f32; 4],
        start_epoch: u64,
        start_color_epoch: u64,
        stats: &mut RaviaRenderStats,
    ) -> Result<(), EpochBumped> {
        self.overlay_scratch.clear();
        let root_rtl = packet.is_default_rtl();
        self.paint_subtree(
            ctx,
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
                ctx,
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
        ctx: &mut RaviaContext,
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

        // When the incoming clip rect is empty, skip all self-painting work but still traverse
        // descendants so nested `OverlayPortal` / hero overlays are collected for Pass 2
        // (matching `gpu/mod.rs:691-704` & `:877-891`).
        if clip_rect_px[2] <= clip_rect_px[0] || clip_rect_px[3] <= clip_rect_px[1] {
            let mut child = node.first_child_index;
            while child != NONE_INDEX {
                self.paint_subtree(
                    ctx,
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
            self.paint_node_shadows(
                packet,
                idx,
                local_rect,
                local_radii,
                scale,
                effective_opacity,
                clip_rect_px,
                transform,
                &palette,
                stats,
            );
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

        // 3. Node background fill + optional CSS gradient + unconditional FX_LAYER_FILL fallback.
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

            // Unconditional M13 FX_LAYER_FILL capability degradation (0 extra frames).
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
                || matches!(node.kind, ELEMENT_KIND_TEXT | ELEMENT_KIND_RICH_TEXT));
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
                if inner_w > 0.0 && inner_h > 0.0 {
                    pushed_rclip = true;
                    rclip_non_empty = self.clips.push_rounded_clip(
                        [local_phys.x + bl, local_phys.y + bt, inner_w, inner_h],
                        inner_radii,
                        transform,
                        content_clip,
                        self.width,
                        self.height,
                    );
                }
            }
        }

        // 5. Node leaf content (Text / RichText / Icon / Image).
        let content_result = if rclip_non_empty {
            self.paint_node_content(
                ctx,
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

        // 6. Recurse into children under `content_clip` and active rounded clip mask. When the
        //    effective clip is empty, pass `[0.0; 4]` so children skip painting while still
        //    collecting nested `OverlayPortal` / hero overlays for Pass 2.
        let child_clip = if rclip_non_empty {
            content_clip
        } else {
            [0.0; 4]
        };
        let mut child = node.first_child_index;
        while child != NONE_INDEX {
            let res = self.paint_subtree(
                ctx,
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
    fn paint_node_shadows(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        idx: usize,
        local_rect: [f32; 4],
        local_radii: [f32; 4],
        scale: f32,
        effective_opacity: f32,
        clip_rect_px: [f32; 4],
        transform: Transform2D,
        palette: &ThemePalette,
        stats: &mut RaviaRenderStats,
    ) {
        let style = &packet.nodes[idx].style;
        let ox = if style.shadow_offset_x.is_finite() {
            style.shadow_offset_x
        } else {
            0.0
        };
        let oy = if style.shadow_offset_y.is_finite() {
            style.shadow_offset_y
        } else {
            0.0
        };
        let blur = finite_non_neg(style.shadow_blur);
        let spread = if style.shadow_spread.is_finite() {
            style.shadow_spread
        } else {
            0.0
        };
        if (blur > 0.0 || spread.abs() > 0.0 || ox.abs() > 0.0 || oy.abs() > 0.0)
            && style.shadow_color.is_visible()
        {
            let rgba = resolve_color_rgba8(style.shadow_color, palette, effective_opacity);
            let drawn = draw_simplified_shadow(
                &mut self.pixmap,
                &mut self.clips,
                local_rect,
                local_radii,
                [ox * scale, oy * scale],
                blur * scale,
                spread * scale,
                rgba,
                clip_rect_px,
                transform,
            );
            record_primitives(stats, drawn);
        }

        if let Some(fx) = packet.node_effect(idx) {
            for sh in packet.extra_shadows_for(fx) {
                let horiz = if sh.offset_x.is_finite() {
                    sh.offset_x
                } else {
                    0.0
                };
                let vert = if sh.offset_y.is_finite() {
                    sh.offset_y
                } else {
                    0.0
                };
                let extra_blur = finite_non_neg(sh.blur_px);
                let extra_spread = if sh.spread_px.is_finite() {
                    sh.spread_px
                } else {
                    0.0
                };
                if (extra_blur > 0.0
                    || extra_spread.abs() > 0.0
                    || horiz.abs() > 0.0
                    || vert.abs() > 0.0)
                    && sh.color.is_visible()
                {
                    let rgba = resolve_color_rgba8(sh.color, palette, effective_opacity);
                    let drawn = draw_simplified_shadow(
                        &mut self.pixmap,
                        &mut self.clips,
                        local_rect,
                        local_radii,
                        [horiz * scale, vert * scale],
                        extra_blur * scale,
                        extra_spread * scale,
                        rgba,
                        clip_rect_px,
                        transform,
                    );
                    record_primitives(stats, drawn);
                }
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn paint_node_content(
        &mut self,
        ctx: &mut RaviaContext,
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
                ctx,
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
                ctx,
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
                ctx,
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

/// Unconditionally resolves M13 `BackdropBlur` / `LiquidGlass` / `FlutedGlass` fallback fill
/// regardless of `packet.effective_capabilities()` (so direct `FrameArena` callers with
/// `ActiveCapabilities == AllGpu` still render legible fallback cards in CPU mode).
fn resolve_unconditional_backdrop_fallback(
    packet: &ValidatedFramePacket<'_>,
    node_index: usize,
) -> Option<ColorToken> {
    let fx = packet.node_effect(node_index)?;
    let requested_glass = packet.fx_descriptors_for(fx).iter().find(|d| {
        d.layer_mode == FX_LAYER_BACKDROP
            && (d.kind == FX_KIND_LIQUID_GLASS || d.kind == FX_KIND_FLUTED_GLASS)
            && d.intensity.is_finite()
            && d.intensity > 1e-4
    });
    let requested_blur = fx.is_backdrop_active()
        && (fx.safe_backdrop_blur_px() > 0.0
            || (fx.safe_backdrop_saturation() - 1.0).abs() > 1e-4
            || fx.is_backdrop_fallback_solid());
    if !requested_blur && requested_glass.is_none() {
        return None;
    }
    let use_surface_fallback = requested_glass
        .is_some_and(|d| (d.flags & FX_FLAG_THEME_AWARE_FALLBACK) != 0)
        || requested_blur;
    let resolved = resolve_degraded_backdrop_background(
        fx,
        packet.nodes[node_index].style.background,
        use_surface_fallback,
    );
    resolved.is_visible().then_some(resolved)
}

/// Unconditionally resolves M13 `FX_LAYER_FILL` (`MeshGradient`, procedural FX) fallback fill
/// regardless of `packet.effective_capabilities()`.
fn resolve_unconditional_fx_fill_fallback(
    packet: &ValidatedFramePacket<'_>,
    node_index: usize,
) -> Option<ColorToken> {
    let fx = packet.node_effect(node_index)?;
    for desc in packet.fx_descriptors_for(fx) {
        if desc.layer_mode != FX_LAYER_FILL
            || desc.kind == FX_KIND_LIQUID_GLASS
            || desc.kind == FX_KIND_FLUTED_GLASS
        {
            continue;
        }
        if (desc.flags & FX_FLAG_THEME_AWARE_FALLBACK) != 0 || desc.color0.is_visible() {
            return Some(resolve_degraded_fx_fill(desc));
        }
    }
    None
}
