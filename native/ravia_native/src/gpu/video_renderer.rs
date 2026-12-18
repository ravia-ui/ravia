//! `SharedRenderer` media emission (`<Image>`, `<GpuViewport>`, `<Video>`, `<NativeHost>`)
//! and `<Video>` registry delegation methods.

use std::ffi::c_void;

use crate::abi::{
    RaviaImageHandle, RaviaStatus, ValidatedFramePacket, IMAGE_FIT_COVER, IMAGE_FIT_NONE,
    STYLE_FLAG_ACTIVE_MOTION_NO_SNAP,
};
use crate::abi_m5a2::ImageCrop;
use crate::abi_video::{RaviaVideoFrameMeta, RaviaVideoHandle, RaviaVideoStats};
use crate::layout::{snap_rect, PhysicalRect, RaviaContext};

use super::emit_borders::{compute_inner_radii_per_side, has_any_border, resolve_logical_borders};
use super::image_atlas::ContextImageKey;
use super::image_fit::compute_fitted_image_rect_and_uv;
use super::transform::{pack_opacity_with_transform_bits, Transform2D};
use super::{finite_non_neg, BatchKind, PrimitiveInstance, KIND_IMAGE, KIND_QUAD};

impl super::SharedRenderer {
    #[allow(clippy::too_many_arguments)]
    pub(super) fn emit_node_background_quad(
        &mut self,
        node: &crate::abi::ElementNode,
        phys: PhysicalRect,
        radii_px: [f32; 4],
        borders_px: [f32; 4],
        clip_rect_px: [f32; 4],
        intersects_clip: bool,
        packed_fx: u32,
        gradient_slot: u32,
        background_override: Option<crate::abi::ColorToken>,
    ) -> bool {
        let style = &node.style;
        let bg = background_override.unwrap_or(style.background);
        let has_bg = bg.is_visible() || gradient_slot != 0;
        let has_border = has_any_border(borders_px) && style.border_color.is_visible();
        let defer_textured_border = (node.kind == crate::abi::ELEMENT_KIND_IMAGE
            || node.kind == crate::abi::ELEMENT_KIND_GPU_VIEWPORT
            || node.kind == crate::abi::ELEMENT_KIND_VIDEO
            || node.kind == crate::abi::ELEMENT_KIND_NATIVE_HOST)
            && has_border;
        if (has_bg || (has_border && !defer_textured_border))
            && node.kind != crate::abi::ELEMENT_KIND_NATIVE_HOST
            && phys.width > 0.0
            && phys.height > 0.0
            && intersects_clip
        {
            let emit_borders_px = if defer_textured_border {
                [0.0; 4]
            } else {
                borders_px
            };
            let tag = KIND_QUAD
                | (bg.gpu_palette_tag() << 8)
                | (style.border_color.gpu_palette_tag() << 16)
                | ((gradient_slot & 0xFF) << 24);
            self.push_instance(
                PrimitiveInstance {
                    rect_px: [phys.x, phys.y, phys.width, phys.height],
                    radii_or_uv: radii_px,
                    clip_rect_px,
                    params: emit_borders_px,
                    packed_colors: [
                        tag,
                        bg.literal_rgba8,
                        style.border_color.literal_rgba8,
                        packed_fx,
                    ],
                },
                BatchKind::Primary,
            );
        }
        defer_textured_border
    }

    /// Updates the configured video VRAM byte budget (`MaxVideoBytes`).
    pub fn set_video_budget(&mut self, max_bytes: u64) {
        self.videos.set_budget_bytes(max_bytes);
    }

    /// Returns current video registry telemetry.
    #[must_use]
    pub const fn video_stats(&self) -> RaviaVideoStats {
        self.videos.stats()
    }

    /// Registers a new logical `<Video>` handle (`0` GPU bytes allocated until first frame).
    ///
    /// # Errors
    /// Propagates [`super::video::VideoRegistry::create_video`] errors.
    pub fn create_video(&mut self) -> Result<RaviaVideoHandle, RaviaStatus> {
        self.videos.create_video()
    }

    /// Submits CPU / direct-buffer semi-planar `NV12` or `P010` planes into `handle`.
    ///
    /// # Errors
    /// Propagates [`super::video::VideoRegistry::submit_yuv_planes`] errors.
    #[allow(clippy::too_many_arguments)]
    pub fn submit_video_yuv_planes(
        &mut self,
        handle: RaviaVideoHandle,
        meta: RaviaVideoFrameMeta,
        y_data: &[u8],
        uv_data: &[u8],
        y_stride_bytes: u32,
        uv_stride_bytes: u32,
    ) -> Result<(), RaviaStatus> {
        let mut invalidated = false;
        let res = self.videos.submit_yuv_planes(
            &self.device,
            &self.queue,
            &self.video_bind_group_layout,
            handle,
            meta,
            y_data,
            uv_data,
            y_stride_bytes,
            uv_stride_bytes,
            &mut invalidated,
        );
        if invalidated {
            self.cached_frame_invalidated = true;
        }
        res
    }

    /// Imports an Apple `CVPixelBufferRef` (`NV12`/`P010`) zero-copy via `CVMetalTextureCache`.
    ///
    /// # Safety
    /// On Apple targets, `pixel_buffer` must be a valid `CVPixelBufferRef` for the duration of this call.
    ///
    /// # Errors
    /// Propagates [`super::video::VideoRegistry::import_apple_pixel_buffer`] errors.
    pub unsafe fn import_apple_pixel_buffer(
        &mut self,
        handle: RaviaVideoHandle,
        pixel_buffer: *const c_void,
        override_meta: Option<RaviaVideoFrameMeta>,
    ) -> Result<(), RaviaStatus> {
        let mut invalidated = false;
        // SAFETY: Caller upholds `pixel_buffer` validity contract.
        let res = unsafe {
            self.videos.import_apple_pixel_buffer(
                &self.device,
                &self.queue,
                &self.video_bind_group_layout,
                handle,
                pixel_buffer,
                override_meta,
                &mut invalidated,
            )
        };
        if invalidated {
            self.cached_frame_invalidated = true;
        }
        res
    }

    /// Validated ABI stub for future Android Vulkan `AHardwareBuffer` import (returns `UnsupportedFormat`).
    ///
    /// # Errors
    /// Propagates [`super::video::VideoRegistry::import_android_hardware_buffer`] errors.
    pub fn import_android_hardware_buffer(
        &self,
        handle: RaviaVideoHandle,
        hardware_buffer: *const c_void,
    ) -> Result<(), RaviaStatus> {
        self.videos
            .import_android_hardware_buffer(handle, hardware_buffer)
    }

    /// Destroys a video handle and frees its GPU textures and retained `CoreVideo` buffers.
    ///
    /// # Errors
    /// Propagates [`super::video::VideoRegistry::destroy_video`] errors.
    pub fn destroy_video(&mut self, handle: RaviaVideoHandle) -> Result<(), RaviaStatus> {
        if self
            .videos
            .destroy_video(&self.device, &self.queue, handle)?
        {
            self.cached_frame_invalidated = true;
        }
        Ok(())
    }

    /// Purges all resident video textures and retained `CoreVideo` buffers (mobile background / critical hook).
    pub fn purge_videos(&mut self, aggressive: bool) {
        if self
            .videos
            .purge_videos(&self.device, &self.queue, aggressive)
        {
            self.cached_frame_invalidated = true;
        }
    }

    #[allow(clippy::too_many_arguments)]
    pub(super) fn emit_node_image(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        borders_px: [f32; 4],
        outer_radii_px: [f32; 4],
        clip_rect_px: [f32; 4],
        transform: Transform2D,
        effective_opacity: f32,
        packed_fx: u32,
        use_affine: bool,
    ) {
        let node = &packet.nodes[node_index];
        let final_handle = node.image_handle();
        let (placeholder_handle, crossfade_alpha, is_synthetic_placeholder) =
            packet.node_image_crossfade(node_index);
        if !final_handle.is_valid() && !placeholder_handle.is_valid() {
            return;
        }

        let Some((local_content_phys, _, inner_radii, img_clip)) = compute_media_box(
            packet,
            node_index,
            borders_px,
            outer_radii_px,
            clip_rect_px,
            transform,
            false,
            use_affine,
        ) else {
            return;
        };

        let style = &node.style;
        let crop = packet.node_image_crop(node_index);

        if placeholder_handle.is_valid()
            && (!final_handle.is_valid() || crossfade_alpha.is_some_and(|t| t < 0.999))
        {
            let placeholder_fit = if is_synthetic_placeholder && style.image_fit() == IMAGE_FIT_NONE
            {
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
                self.emit_single_image_quad(
                    ctx,
                    placeholder_handle,
                    local_content_phys,
                    inner_radii,
                    img_clip,
                    packet.dpi_scale,
                    placeholder_fit,
                    placeholder_crop,
                    transform,
                    pack_opacity_with_transform_bits(ph_opacity, packed_fx),
                    use_affine,
                );
            }
        }

        if final_handle.is_valid() {
            let final_opacity = crossfade_alpha
                .map_or(effective_opacity, |t| effective_opacity * t.clamp(0.0, 1.0));
            if final_opacity > 0.001 {
                let final_fx = if crossfade_alpha.is_some() {
                    pack_opacity_with_transform_bits(final_opacity, packed_fx)
                } else {
                    packed_fx
                };
                self.emit_single_image_quad(
                    ctx,
                    final_handle,
                    local_content_phys,
                    inner_radii,
                    img_clip,
                    packet.dpi_scale,
                    style.image_fit(),
                    crop,
                    transform,
                    final_fx,
                    use_affine,
                );
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn emit_single_image_quad(
        &mut self,
        ctx: &mut RaviaContext,
        handle: RaviaImageHandle,
        local_content_phys: PhysicalRect,
        inner_radii: [f32; 4],
        img_clip: [f32; 4],
        dpi_scale: f32,
        image_fit: u8,
        crop: Option<&ImageCrop>,
        transform: Transform2D,
        packed_fx: u32,
        use_affine: bool,
    ) {
        let context_id = ctx.id();
        let Some(resolved) = self.image_cache.resolve_and_pin(
            context_id,
            handle,
            self.current_frame_id,
            ctx.image_store_mut(),
        ) else {
            return;
        };

        // Compute fit/crop in untransformed local space before applying `transform` so `IMAGE_FIT_NONE`
        // and aspect-ratio/focal crops stay invariant under scale/translate/rotation animations.
        let (local_dst_rect, uv_rect) = compute_fitted_image_rect_and_uv(
            local_content_phys,
            resolved.natural_width as f32,
            resolved.natural_height as f32,
            dpi_scale,
            resolved.uv_rect,
            image_fit,
            crop,
        );
        if local_dst_rect[2] <= 0.0 || local_dst_rect[3] <= 0.0 {
            return;
        }
        let dst_rect = transform.map_rect_array_for_gpu(local_dst_rect, use_affine);
        if dst_rect[2] <= 0.0 || dst_rect[3] <= 0.0 {
            return;
        }

        let tier_flag = u32::from(resolved.is_standalone);
        let tag = KIND_IMAGE
            | (crate::abi::GPU_LITERAL_PALETTE_TAG << 8)
            | (crate::abi::GPU_LITERAL_PALETTE_TAG << 16)
            | (tier_flag << 24);
        let batch_kind = if resolved.is_standalone {
            BatchKind::StandaloneImage(ContextImageKey { context_id, handle })
        } else {
            BatchKind::Primary
        };
        self.push_instance(
            PrimitiveInstance {
                rect_px: dst_rect,
                radii_or_uv: uv_rect,
                clip_rect_px: img_clip,
                params: inner_radii,
                packed_colors: [tag, 0xFFFF_FFFF, 0, packed_fx],
            },
            batch_kind,
        );
    }

    #[allow(clippy::too_many_arguments)]
    pub(super) fn emit_node_viewport(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        borders_px: [f32; 4],
        outer_radii_px: [f32; 4],
        clip_rect_px: [f32; 4],
        transform: Transform2D,
        packed_fx: u32,
        use_affine: bool,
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
        let pixel_centered = resolved.pixel_centered;
        let tex_w = resolved.texture_width as f32;
        let tex_h = resolved.texture_height as f32;

        let Some((_, content_phys, inner_radii, vp_clip)) = compute_media_box(
            packet,
            node_index,
            borders_px,
            outer_radii_px,
            clip_rect_px,
            transform,
            false,
            use_affine,
        ) else {
            return;
        };

        let (draw_rect, uv_rect) = if pixel_centered && !use_affine && tex_w > 0.0 && tex_h > 0.0 {
            let (draw_x, draw_w, u0, u1) = if content_phys.width <= tex_w {
                let half_u = 0.5 * (content_phys.width / tex_w);
                (
                    content_phys.x,
                    content_phys.width,
                    (0.5 - half_u).clamp(0.0, 1.0),
                    (0.5 + half_u).clamp(0.0, 1.0),
                )
            } else {
                (
                    0.5f32.mul_add(content_phys.width - tex_w, content_phys.x),
                    tex_w,
                    0.0,
                    1.0,
                )
            };
            let (draw_y, draw_h, v_top, v_bot) = if content_phys.height <= tex_h {
                let half_v = 0.5 * (content_phys.height / tex_h);
                (
                    content_phys.y,
                    content_phys.height,
                    (0.5 - half_v).clamp(0.0, 1.0),
                    (0.5 + half_v).clamp(0.0, 1.0),
                )
            } else {
                (
                    0.5f32.mul_add(content_phys.height - tex_h, content_phys.y),
                    tex_h,
                    0.0,
                    1.0,
                )
            };
            let uv = if flip_y {
                [u0, 1.0 - v_top, u1, 1.0 - v_bot]
            } else {
                [u0, v_top, u1, v_bot]
            };
            ([draw_x, draw_y, draw_w, draw_h], uv)
        } else {
            let uv = if flip_y {
                [0.0, 1.0, 1.0, 0.0]
            } else {
                [0.0, 0.0, 1.0, 1.0]
            };
            (
                [
                    content_phys.x,
                    content_phys.y,
                    content_phys.width,
                    content_phys.height,
                ],
                uv,
            )
        };
        let tier_flag: u32 = if premul { 2 } else { 1 };
        let tag = KIND_IMAGE
            | (crate::abi::GPU_LITERAL_PALETTE_TAG << 8)
            | (crate::abi::GPU_LITERAL_PALETTE_TAG << 16)
            | (tier_flag << 24);
        self.push_instance(
            PrimitiveInstance {
                rect_px: draw_rect,
                radii_or_uv: uv_rect,
                clip_rect_px: vp_clip,
                params: inner_radii,
                packed_colors: [tag, 0xFFFF_FFFF, 0, packed_fx],
            },
            BatchKind::Viewport(handle),
        );
    }

    #[allow(clippy::too_many_arguments)]
    pub(super) fn emit_node_video(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        borders_px: [f32; 4],
        outer_radii_px: [f32; 4],
        clip_rect_px: [f32; 4],
        transform: Transform2D,
        packed_fx: u32,
        use_affine: bool,
    ) {
        let node = &packet.nodes[node_index];
        let handle = node.video_handle();
        if !handle.is_valid() {
            return;
        }
        let Some(resolved) = self.videos.resolve_for_composite(handle) else {
            return;
        };
        let coded_w = resolved.coded_width;
        let coded_h = resolved.coded_height;
        let flip_y = resolved.flip_y;

        let Some((local_content_phys, _, inner_radii, vid_clip)) = compute_media_box(
            packet,
            node_index,
            borders_px,
            outer_radii_px,
            clip_rect_px,
            transform,
            false,
            use_affine,
        ) else {
            return;
        };

        let base_uv = if flip_y {
            [0.0, 1.0, 1.0, 0.0]
        } else {
            [0.0, 0.0, 1.0, 1.0]
        };
        let (local_dst_rect, uv_rect) = compute_fitted_image_rect_and_uv(
            local_content_phys,
            coded_w as f32,
            coded_h as f32,
            packet.dpi_scale,
            base_uv,
            node.style.image_fit(),
            None,
        );
        if local_dst_rect[2] <= 0.0 || local_dst_rect[3] <= 0.0 {
            return;
        }
        let dst_rect = transform.map_rect_array_for_gpu(local_dst_rect, use_affine);
        if dst_rect[2] <= 0.0 || dst_rect[3] <= 0.0 {
            return;
        }

        self.push_instance(
            PrimitiveInstance {
                rect_px: dst_rect,
                radii_or_uv: uv_rect,
                clip_rect_px: vid_clip,
                params: inner_radii,
                packed_colors: [0, 0, 0, packed_fx],
            },
            BatchKind::VideoYuv(handle),
        );
    }

    #[allow(clippy::too_many_arguments)]
    pub(super) fn emit_node_native_host(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        borders_px: [f32; 4],
        outer_radii_px: [f32; 4],
        clip_rect_px: [f32; 4],
        transform: Transform2D,
        packed_fx: u32,
    ) {
        // OS underlay surfaces are axis-aligned; hole-punch matches the unrotated scaled box
        // centered at the transformed origin (clipped against the same unrotated box), and
        // propagates hierarchical opacity (`bits 0..=15`) so partial opacity blends the underlay
        // against the painted Ravia background.
        let Some((_, content_phys, inner_radii, host_clip)) = compute_media_box(
            packet,
            node_index,
            borders_px,
            outer_radii_px,
            clip_rect_px,
            transform,
            true,
            false,
        ) else {
            return;
        };

        let unrotated_fx = packed_fx & 0xFFFF;
        self.push_instance(
            PrimitiveInstance {
                rect_px: [
                    content_phys.x,
                    content_phys.y,
                    content_phys.width,
                    content_phys.height,
                ],
                radii_or_uv: [0.0, 0.0, 1.0, 1.0],
                clip_rect_px: host_clip,
                params: inner_radii,
                packed_colors: [0, 0, 0, unrotated_fx],
            },
            BatchKind::NativeHolePunch,
        );
        self.emit_native_host_tint(
            packet,
            node_index,
            content_phys,
            inner_radii,
            host_clip,
            unrotated_fx,
        );
    }
}

#[allow(clippy::too_many_arguments)]
fn compute_media_box(
    packet: &ValidatedFramePacket<'_>,
    node_index: usize,
    borders_px: [f32; 4],
    outer_radii_px: [f32; 4],
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    clip_to_unrotated: bool,
    use_affine: bool,
) -> Option<(
    crate::layout::PhysicalRect,
    crate::layout::PhysicalRect,
    [f32; 4],
    [f32; 4],
)> {
    let node = &packet.nodes[node_index];
    let layout_box = &packet.layout_boxes_out[node_index];
    let style = &node.style;
    let scale = packet.dpi_scale;
    let no_snap = (style.flags & STYLE_FLAG_ACTIVE_MOTION_NO_SNAP) != 0 || !transform.is_identity();
    let borders_logical = resolve_logical_borders(style, packet.node_layout_ext(node_index));
    let pad_left = finite_non_neg(style.padding.left) + borders_logical[3];
    let pad_right = finite_non_neg(style.padding.right) + borders_logical[1];
    let pad_top = finite_non_neg(style.padding.top) + borders_logical[0];
    let pad_bottom = finite_non_neg(style.padding.bottom) + borders_logical[2];
    let content_box = crate::abi::LayoutBox {
        x: layout_box.x + pad_left,
        y: layout_box.y + pad_top,
        width: layout_box.width - (pad_left + pad_right),
        height: layout_box.height - (pad_top + pad_bottom),
        content_width: layout_box.content_width,
        content_height: layout_box.content_height,
    };
    if content_box.width <= 0.0 || content_box.height <= 0.0 {
        return None;
    }
    let local_content_phys = snap_rect(&content_box, scale, no_snap);
    if local_content_phys.width <= 0.0 || local_content_phys.height <= 0.0 {
        return None;
    }
    let (content_phys, aabb) = transform.map_physical_rect_for_gpu(local_content_phys, use_affine);
    if content_phys.width <= 0.0 || content_phys.height <= 0.0 {
        return None;
    }
    let bounds = if clip_to_unrotated {
        [
            content_phys.x,
            content_phys.y,
            content_phys.x + content_phys.width,
            content_phys.y + content_phys.height,
        ]
    } else {
        aabb
    };
    let media_clip = [
        clip_rect_px[0].max(bounds[0]),
        clip_rect_px[1].max(bounds[1]),
        clip_rect_px[2].min(bounds[2]),
        clip_rect_px[3].min(bounds[3]),
    ];
    if media_clip[2] <= media_clip[0] || media_clip[3] <= media_clip[1] {
        return None;
    }
    let inner_radii = compute_inner_radii_per_side(outer_radii_px, borders_px);
    Some((local_content_phys, content_phys, inner_radii, media_clip))
}
