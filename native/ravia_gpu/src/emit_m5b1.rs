//! Native 2D `<Canvas>` command-list interpreter for `SharedRenderer` (`ELEMENT_KIND_CANVAS = 8`).
//!
//! Emits analytic single-pass SDF primitives (`KIND_QUAD`, `KIND_IMAGE`, `KIND_OVAL`,
//! `KIND_SEGMENT`, `KIND_DASHED_RRECT`) in `<Canvas>` local coordinates transformed by the
//! node's hierarchical [`Transform2D`], supporting nested rectangular and rotated rounded clips
//! with `0` extra offscreen render targets and identical output in `RaviaOffscreenRenderer`.

use ravia_frame::abi::{
    ColorToken, RaviaImageHandle, ValidatedFramePacket, GPU_LITERAL_PALETTE_TAG,
};
use ravia_frame::abi_m5b1::{
    CanvasCommand, CanvasPoint, CANVAS_FLAG_CLOSED_POLYLINE, CANVAS_FLAG_HAS_STROKE_HALO,
    CANVAS_FLAG_ROUND_CAPS_JOINS, CANVAS_OP_DASHED_LINE, CANVAS_OP_DASHED_RECT,
    CANVAS_OP_IMAGE_RECT, CANVAS_OP_LINE, CANVAS_OP_OVAL, CANVAS_OP_PATH, CANVAS_OP_POLYLINE,
    CANVAS_OP_POP_CLIP, CANVAS_OP_POP_TRANSFORM, CANVAS_OP_PUSH_CLIP_RECT,
    CANVAS_OP_PUSH_CLIP_ROUNDED_RECT, CANVAS_OP_PUSH_TRANSFORM, CANVAS_OP_RECT, CANVAS_OP_TEXT,
    MAX_CANVAS_CLIP_DEPTH, MAX_CANVAS_TRANSFORM_DEPTH,
};
use ravia_geometry::snap::PhysicalRect;
use ravia_images::image_cache::ImageStagingStore;

use super::inputs::RenderServices;

use super::canvas_clips::{pack_instance_tag, GpuRoundedClip};
use super::image_atlas::ContextImageKey;
use super::pipeline::BlendPipelineKind;
use super::transform::{
    aabb_intersects_clip, pack_opacity_and_affine_slot, pack_opacity_and_rotation, Transform2D,
};

#[inline]
const fn intersect_clip(a: [f32; 4], b: [f32; 4]) -> [f32; 4] {
    [
        a[0].max(b[0]),
        a[1].max(b[1]),
        a[2].min(b[2]),
        a[3].min(b[3]),
    ]
}
use super::{
    BatchKind, PrimitiveInstance, SharedRenderer, KIND_DASHED_RRECT, KIND_IMAGE, KIND_SEGMENT,
};

/// `KIND_SEGMENT` aux flag bit 0: round caps (default butt when 0).
const SEG_FLAG_ROUND_CAPS: u32 = 1 << 0;
/// `KIND_SEGMENT` aux flag bit 1: subtract start-vertex disk to prevent translucent polyline joint double-blend.
const SEG_FLAG_TRIM_START_JOIN: u32 = 1 << 1;

#[derive(Copy, Clone)]
pub struct ClipFrame {
    pub clip_rect_px: [f32; 4],
    pub rclip_slot: u32,
}

#[derive(Copy, Clone)]
struct TransformFrame {
    transform: Transform2D,
    packed_fx: u32,
    use_affine: bool,
    stroke_scale: f32,
}

impl SharedRenderer {
    /// Interprets all [`CanvasCommand`] entries attached to `ELEMENT_KIND_CANVAS` node `node_index`.
    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    pub(crate) fn emit_node_canvas(
        &mut self,
        services: &mut RenderServices<'_>,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        content_clip: [f32; 4],
        transform: Transform2D,
        effective_opacity: f32,
        packed_fx: u32,
        use_affine: bool,
        glyph_count: &mut u32,
    ) {
        let commands = packet.node_canvas_commands(node_index);
        if commands.is_empty() {
            return;
        }
        let lb = packet.layout_boxes_out[node_index];
        let dpi = packet.dpi_scale;
        let origin_x = lb.x * dpi;
        let origin_y = lb.y * dpi;
        let base_stroke_scale = if use_affine {
            dpi
        } else {
            dpi * transform.uniform_scale()
        };

        let mut clip_stack = [ClipFrame {
            clip_rect_px: content_clip,
            rclip_slot: self.active_rclip_slot,
        }; MAX_CANVAS_CLIP_DEPTH + 1];
        let mut depth: usize = 0;

        let mut xform_stack = [TransformFrame {
            transform,
            packed_fx,
            use_affine,
            stroke_scale: base_stroke_scale,
        }; MAX_CANVAS_TRANSFORM_DEPTH + 1];
        let mut xform_depth: usize = 0;

        for cmd in commands {
            let active_clip = clip_stack[depth];
            let xf = xform_stack[xform_depth];
            match cmd.op {
                CANVAS_OP_PUSH_CLIP_RECT if depth < MAX_CANVAS_CLIP_DEPTH => {
                    depth += 1;
                    clip_stack[depth] = self.push_canvas_clip_rect(
                        cmd,
                        origin_x,
                        origin_y,
                        dpi,
                        active_clip,
                        xf.transform,
                        xf.use_affine,
                    );
                }
                CANVAS_OP_PUSH_CLIP_ROUNDED_RECT if depth < MAX_CANVAS_CLIP_DEPTH => {
                    depth += 1;
                    clip_stack[depth] = self.push_canvas_clip_rounded_rect(
                        cmd,
                        origin_x,
                        origin_y,
                        dpi,
                        active_clip,
                        xf.transform,
                        xf.use_affine,
                    );
                }
                CANVAS_OP_POP_CLIP => {
                    depth = depth.saturating_sub(1);
                }
                CANVAS_OP_PUSH_TRANSFORM if xform_depth < MAX_CANVAS_TRANSFORM_DEPTH => {
                    let (next_t, next_fx, next_affine) = self.push_canvas_transform(
                        cmd,
                        origin_x,
                        origin_y,
                        dpi,
                        xf.transform,
                        effective_opacity,
                    );
                    let next_stroke = if next_affine {
                        dpi
                    } else {
                        dpi * next_t.uniform_scale()
                    };
                    xform_depth += 1;
                    xform_stack[xform_depth] = TransformFrame {
                        transform: next_t,
                        packed_fx: next_fx,
                        use_affine: next_affine,
                        stroke_scale: next_stroke,
                    };
                }
                CANVAS_OP_POP_TRANSFORM => {
                    xform_depth = xform_depth.saturating_sub(1);
                }
                CANVAS_OP_RECT => {
                    self.emit_canvas_rect_m8b(
                        packet,
                        cmd,
                        origin_x,
                        origin_y,
                        dpi,
                        xf.stroke_scale,
                        active_clip,
                        xf.transform,
                        xf.packed_fx,
                        xf.use_affine,
                    );
                }
                CANVAS_OP_OVAL => {
                    self.emit_canvas_oval_m8b(
                        packet,
                        cmd,
                        origin_x,
                        origin_y,
                        dpi,
                        xf.stroke_scale,
                        active_clip,
                        xf.transform,
                        xf.packed_fx,
                        xf.use_affine,
                    );
                }
                CANVAS_OP_LINE | CANVAS_OP_DASHED_LINE => {
                    self.emit_canvas_line_cmd(
                        cmd,
                        origin_x,
                        origin_y,
                        dpi,
                        xf.stroke_scale,
                        active_clip,
                        xf.transform,
                        xf.packed_fx,
                        xf.use_affine,
                    );
                }
                CANVAS_OP_DASHED_RECT => {
                    self.emit_canvas_dashed_rect(
                        cmd,
                        origin_x,
                        origin_y,
                        dpi,
                        xf.stroke_scale,
                        active_clip,
                        xf.transform,
                        xf.packed_fx,
                        xf.use_affine,
                    );
                }
                CANVAS_OP_POLYLINE => {
                    self.emit_canvas_polyline(
                        cmd,
                        packet.canvas_points,
                        origin_x,
                        origin_y,
                        dpi,
                        xf.stroke_scale,
                        active_clip,
                        xf.transform,
                        effective_opacity,
                        xf.packed_fx,
                        xf.use_affine,
                    );
                }
                CANVAS_OP_IMAGE_RECT => {
                    self.emit_canvas_image_rect(
                        services.context_id,
                        services.images,
                        cmd,
                        origin_x,
                        origin_y,
                        dpi,
                        xf.stroke_scale,
                        active_clip,
                        xf.transform,
                        effective_opacity,
                        xf.packed_fx,
                        xf.use_affine,
                    );
                }
                CANVAS_OP_PATH => {
                    self.emit_canvas_path(
                        packet,
                        cmd,
                        origin_x,
                        origin_y,
                        dpi,
                        active_clip,
                        xf.transform,
                        effective_opacity,
                    );
                }
                CANVAS_OP_TEXT => {
                    self.emit_canvas_text(
                        services.atlas,
                        packet,
                        cmd,
                        origin_x,
                        origin_y,
                        dpi,
                        active_clip,
                        xf.transform,
                        effective_opacity,
                        xf.packed_fx,
                        xf.use_affine,
                        glyph_count,
                    );
                }
                _ => {}
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn push_canvas_clip_rect(
        &mut self,
        cmd: &CanvasCommand,
        origin_x: f32,
        origin_y: f32,
        dpi: f32,
        active_clip: ClipFrame,
        transform: Transform2D,
        use_affine: bool,
    ) -> ClipFrame {
        let local_rect = [
            cmd.params[0].mul_add(dpi, origin_x),
            cmd.params[1].mul_add(dpi, origin_y),
            cmd.params[2].max(0.0) * dpi,
            cmd.params[3].max(0.0) * dpi,
        ];
        let (_, aabb) = transform.map_physical_rect_for_gpu(
            PhysicalRect {
                x: local_rect[0],
                y: local_rect[1],
                width: local_rect[2],
                height: local_rect[3],
            },
            use_affine,
        );
        let next_rect = intersect_clip(active_clip.clip_rect_px, aabb);
        let next_rclip = if transform.is_axis_aligned() {
            active_clip.rclip_slot
        } else if let Some(rc) =
            GpuRoundedClip::from_local_rect(local_rect, [0.0; 4], transform, active_clip.rclip_slot)
        {
            let slot = self.canvas_clips.push_clip(rc);
            if slot != 0 {
                slot
            } else {
                active_clip.rclip_slot
            }
        } else {
            active_clip.rclip_slot
        };
        ClipFrame {
            clip_rect_px: next_rect,
            rclip_slot: next_rclip,
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn push_canvas_clip_rounded_rect(
        &mut self,
        cmd: &CanvasCommand,
        origin_x: f32,
        origin_y: f32,
        dpi: f32,
        active_clip: ClipFrame,
        transform: Transform2D,
        use_affine: bool,
    ) -> ClipFrame {
        let local_rect = [
            cmd.params[0].mul_add(dpi, origin_x),
            cmd.params[1].mul_add(dpi, origin_y),
            cmd.params[2].max(0.0) * dpi,
            cmd.params[3].max(0.0) * dpi,
        ];
        let radii = [
            cmd.params[4].max(0.0) * dpi,
            cmd.params[5].max(0.0) * dpi,
            cmd.params[6].max(0.0) * dpi,
            cmd.params[7].max(0.0) * dpi,
        ];
        let (_, aabb) = transform.map_physical_rect_for_gpu(
            PhysicalRect {
                x: local_rect[0],
                y: local_rect[1],
                width: local_rect[2],
                height: local_rect[3],
            },
            use_affine,
        );
        let next_rect = intersect_clip(active_clip.clip_rect_px, aabb);
        let next_rclip =
            GpuRoundedClip::from_local_rect(local_rect, radii, transform, active_clip.rclip_slot)
                .map_or(active_clip.rclip_slot, |rc| {
                    let slot = self.canvas_clips.push_clip(rc);
                    if slot != 0 {
                        slot
                    } else {
                        active_clip.rclip_slot
                    }
                });
        ClipFrame {
            clip_rect_px: next_rect,
            rclip_slot: next_rclip,
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn emit_canvas_line_cmd(
        &mut self,
        cmd: &CanvasCommand,
        origin_x: f32,
        origin_y: f32,
        dpi: f32,
        stroke_scale: f32,
        active_clip: ClipFrame,
        transform: Transform2D,
        packed_fx: u32,
        use_affine: bool,
    ) {
        let p0 = [
            cmd.params[0].mul_add(dpi, origin_x),
            cmd.params[1].mul_add(dpi, origin_y),
        ];
        let p1 = [
            cmd.params[2].mul_add(dpi, origin_x),
            cmd.params[3].mul_add(dpi, origin_y),
        ];
        let round_caps = (cmd.flags & CANVAS_FLAG_ROUND_CAPS_JOINS) != 0;
        let seg_flags = if round_caps { SEG_FLAG_ROUND_CAPS } else { 0 };
        if cmd.op == CANVAS_OP_LINE {
            self.emit_canvas_segment(
                p0,
                p1,
                cmd.params[4].max(0.0) * stroke_scale,
                [0.0, 0.0, 0.0],
                cmd.color,
                seg_flags,
                active_clip,
                transform,
                packed_fx,
                use_affine,
            );
            return;
        }
        let dash_params = [
            cmd.params[5].max(0.0) * stroke_scale,
            cmd.params[6].max(0.0) * stroke_scale,
            cmd.params[7] * stroke_scale,
        ];
        if (cmd.flags & CANVAS_FLAG_HAS_STROKE_HALO) != 0
            && cmd.stroke_color.is_visible()
            && cmd.params[8] > 0.0
        {
            self.emit_canvas_segment(
                p0,
                p1,
                cmd.params[8] * stroke_scale,
                dash_params,
                cmd.stroke_color,
                seg_flags,
                active_clip,
                transform,
                packed_fx,
                use_affine,
            );
        }
        self.emit_canvas_segment(
            p0,
            p1,
            cmd.params[4].max(0.0) * stroke_scale,
            dash_params,
            cmd.color,
            seg_flags,
            active_clip,
            transform,
            packed_fx,
            use_affine,
        );
    }

    #[allow(clippy::too_many_arguments)]
    fn emit_canvas_dashed_rect(
        &mut self,
        cmd: &CanvasCommand,
        origin_x: f32,
        origin_y: f32,
        dpi: f32,
        stroke_scale: f32,
        clip: ClipFrame,
        transform: Transform2D,
        packed_fx: u32,
        use_affine: bool,
    ) {
        let local = PhysicalRect {
            x: cmd.params[0].mul_add(dpi, origin_x),
            y: cmd.params[1].mul_add(dpi, origin_y),
            width: cmd.params[2].max(0.0) * dpi,
            height: cmd.params[3].max(0.0) * dpi,
        };
        if local.width <= 0.0 || local.height <= 0.0 {
            return;
        }
        let (mapped, aabb) = transform.map_physical_rect_for_gpu(local, use_affine);
        if !aabb_intersects_clip(aabb, clip.clip_rect_px) {
            return;
        }
        let radius_px = cmd.params[4].max(0.0) * stroke_scale;
        let stroke_px = (cmd.params[5].max(0.0) * stroke_scale).max(1.0);
        let dash_px = (cmd.params[6].max(0.0) * stroke_scale).max(1.0);
        let gap_px = cmd.params[7].max(0.0) * stroke_scale;
        let phase_px = cmd.params[8] * stroke_scale;

        if (cmd.flags & CANVAS_FLAG_HAS_STROKE_HALO) != 0 && cmd.stroke_color.is_visible() {
            let halo_px = stroke_px + (2.0 * stroke_scale).max(1.0);
            let halo_tag = pack_instance_tag(
                KIND_DASHED_RRECT,
                cmd.stroke_color.gpu_palette_tag(),
                GPU_LITERAL_PALETTE_TAG,
                0,
                clip.rclip_slot,
            );
            self.push_instance(
                PrimitiveInstance {
                    rect_px: [mapped.x, mapped.y, mapped.width, mapped.height],
                    radii_or_uv: [radius_px; 4],
                    clip_rect_px: clip.clip_rect_px,
                    params: [halo_px, dash_px, gap_px, phase_px],
                    packed_colors: [halo_tag, cmd.stroke_color.literal_rgba8, 0, packed_fx],
                },
                BatchKind::Primary,
            );
        }

        if cmd.color.is_visible() {
            let tag = pack_instance_tag(
                KIND_DASHED_RRECT,
                cmd.color.gpu_palette_tag(),
                GPU_LITERAL_PALETTE_TAG,
                0,
                clip.rclip_slot,
            );
            self.push_instance(
                PrimitiveInstance {
                    rect_px: [mapped.x, mapped.y, mapped.width, mapped.height],
                    radii_or_uv: [radius_px; 4],
                    clip_rect_px: clip.clip_rect_px,
                    params: [stroke_px, dash_px, gap_px, phase_px],
                    packed_colors: [tag, cmd.color.literal_rgba8, 0, packed_fx],
                },
                BatchKind::Primary,
            );
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn emit_canvas_polyline(
        &mut self,
        cmd: &CanvasCommand,
        points: &[CanvasPoint],
        origin_x: f32,
        origin_y: f32,
        dpi: f32,
        stroke_scale: f32,
        clip: ClipFrame,
        transform: Transform2D,
        effective_opacity: f32,
        packed_fx: u32,
        use_affine: bool,
    ) {
        let start = cmd.u0 as usize;
        let count = cmd.u1 as usize;
        if count < 2 || !cmd.color.is_visible() {
            return;
        }
        let Some(slice) = points.get(start..start + count) else {
            return;
        };

        let stroke_px = (cmd.params[0].max(0.0) * stroke_scale).max(1.0);
        let dash_px = cmd.params[1].max(0.0) * stroke_scale;
        let gap_px = cmd.params[2].max(0.0) * stroke_scale;
        let base_phase_px = cmd.params[3] * stroke_scale;
        let round_caps = (cmd.flags & CANVAS_FLAG_ROUND_CAPS_JOINS) != 0;
        let closed = (cmd.flags & CANVAS_FLAG_CLOSED_POLYLINE) != 0;
        let translucent = (self.resolve_token_alpha(cmd.color) * effective_opacity) < 0.996;
        let seg_count = if closed && count > 2 {
            count
        } else {
            count - 1
        };

        let mut cumulative_len = 0.0_f32;
        let mut emitted_any = false;
        for i in 0..seg_count {
            let a = slice[i];
            let b = slice[(i + 1) % count];
            let p0 = [a.x.mul_add(dpi, origin_x), a.y.mul_add(dpi, origin_y)];
            let p1 = [b.x.mul_add(dpi, origin_x), b.y.mul_add(dpi, origin_y)];
            let seg_len = (p1[0] - p0[0]).hypot(p1[1] - p0[1]);
            if seg_len <= 1e-4 {
                continue;
            }
            let mut flags = if round_caps { SEG_FLAG_ROUND_CAPS } else { 0 };
            if round_caps && translucent && emitted_any {
                flags |= SEG_FLAG_TRIM_START_JOIN;
            }
            let local_phase = cumulative_len.mul_add(stroke_scale / dpi.max(1e-4), base_phase_px);
            self.emit_canvas_segment(
                p0,
                p1,
                stroke_px,
                [dash_px, gap_px, local_phase],
                cmd.color,
                flags,
                clip,
                transform,
                packed_fx,
                use_affine,
            );
            emitted_any = true;
            cumulative_len += seg_len;
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn emit_canvas_segment(
        &mut self,
        p0_local_px: [f32; 2],
        p1_local_px: [f32; 2],
        stroke_w_px: f32,
        dash_gap_phase: [f32; 3],
        color: ColorToken,
        seg_flags: u32,
        clip: ClipFrame,
        transform: Transform2D,
        packed_fx: u32,
        use_affine: bool,
    ) {
        if stroke_w_px <= 0.0 || !color.is_visible() {
            return;
        }
        let half_w = (stroke_w_px * 0.5).max(0.5);
        // When `use_affine == false`, `map_physical_rect_for_gpu` scales rect dimensions by
        // `(scale_x, scale_y)`, so local endpoints relative to pivot must be expressed in the
        // same scaled local frame as `in.local_px`.
        let sx = if use_affine { 1.0 } else { transform.scale_x() };
        let sy = if use_affine { 1.0 } else { transform.scale_y() };
        let pad_x = half_w / sx.max(1e-4) + 1.0;
        let pad_y = half_w / sy.max(1e-4) + 1.0;
        let min_x = p0_local_px[0].min(p1_local_px[0]) - pad_x;
        let min_y = p0_local_px[1].min(p1_local_px[1]) - pad_y;
        let max_x = p0_local_px[0].max(p1_local_px[0]) + pad_x;
        let max_y = p0_local_px[1].max(p1_local_px[1]) + pad_y;
        let local_rect = PhysicalRect {
            x: min_x,
            y: min_y,
            width: (max_x - min_x).max(1.0),
            height: (max_y - min_y).max(1.0),
        };
        let (mapped, aabb) = transform.map_physical_rect_for_gpu(local_rect, use_affine);
        if !aabb_intersects_clip(aabb, clip.clip_rect_px) {
            return;
        }

        let center_x = local_rect.width.mul_add(0.5, min_x);
        let center_y = local_rect.height.mul_add(0.5, min_y);
        let a_rel = [
            (p0_local_px[0] - center_x) * sx,
            (p0_local_px[1] - center_y) * sy,
        ];
        let b_rel = [
            (p1_local_px[0] - center_x) * sx,
            (p1_local_px[1] - center_y) * sy,
        ];

        let tag = pack_instance_tag(
            KIND_SEGMENT,
            color.gpu_palette_tag(),
            GPU_LITERAL_PALETTE_TAG,
            seg_flags,
            clip.rclip_slot,
        );
        self.push_instance(
            PrimitiveInstance {
                rect_px: [mapped.x, mapped.y, mapped.width, mapped.height],
                radii_or_uv: [a_rel[0], a_rel[1], b_rel[0], b_rel[1]],
                clip_rect_px: clip.clip_rect_px,
                params: [
                    half_w,
                    dash_gap_phase[0],
                    dash_gap_phase[1],
                    dash_gap_phase[2],
                ],
                packed_colors: [tag, color.literal_rgba8, 0, packed_fx],
            },
            BatchKind::Primary,
        );
    }

    #[allow(clippy::too_many_arguments)]
    fn emit_canvas_image_rect(
        &mut self,
        context_id: u64,
        images: &mut ImageStagingStore,
        cmd: &CanvasCommand,
        origin_x: f32,
        origin_y: f32,
        dpi: f32,
        stroke_scale: f32,
        clip: ClipFrame,
        transform: Transform2D,
        effective_opacity: f32,
        packed_fx: u32,
        use_affine: bool,
    ) {
        let handle = RaviaImageHandle {
            id: cmd.u0,
            generation: cmd.u1,
        };
        if !handle.is_valid() {
            return;
        }
        let Some(resolved) =
            self.image_cache
                .resolve_and_pin(context_id, handle, self.current_frame_id, images)
        else {
            return;
        };

        let local = PhysicalRect {
            x: cmd.params[0].mul_add(dpi, origin_x),
            y: cmd.params[1].mul_add(dpi, origin_y),
            width: cmd.params[2].max(0.0) * dpi,
            height: cmd.params[3].max(0.0) * dpi,
        };
        if local.width <= 0.0 || local.height <= 0.0 {
            return;
        }
        let (mapped, aabb) = transform.map_physical_rect_for_gpu(local, use_affine);
        if !aabb_intersects_clip(aabb, clip.clip_rect_px) {
            return;
        }

        // Map normalized sub-rect `[sx, sy, sw, sh]` into the atlas/standalone UV rectangle.
        let base = resolved.uv_rect;
        let du = base[2] - base[0];
        let dv = base[3] - base[1];
        let u0 = cmd.params[4].mul_add(du, base[0]);
        let v0 = cmd.params[5].mul_add(dv, base[1]);
        let u1 = (cmd.params[4] + cmd.params[6]).mul_add(du, base[0]);
        let v1 = (cmd.params[5] + cmd.params[7]).mul_add(dv, base[1]);

        let cmd_opacity = (effective_opacity * cmd.image_opacity()).clamp(0.0, 1.0);
        if cmd_opacity <= 0.001 {
            return;
        }
        let img_packed_fx = if (cmd.image_opacity() - 1.0).abs() <= 1e-4 {
            packed_fx
        } else if use_affine {
            let affine_slot = (packed_fx >> 16) & 0x7FFF;
            pack_opacity_and_affine_slot(cmd_opacity, affine_slot)
        } else {
            pack_opacity_and_rotation(cmd_opacity, transform.rotation_radians())
        };

        let radius_px = cmd.params[8].max(0.0) * stroke_scale;
        let tier_flag = u32::from(resolved.is_standalone);
        let tag = pack_instance_tag(
            KIND_IMAGE,
            GPU_LITERAL_PALETTE_TAG,
            GPU_LITERAL_PALETTE_TAG,
            tier_flag,
            clip.rclip_slot,
        );
        let blend = BlendPipelineKind::from_u8(cmd.flags_blend_mode());
        let batch_kind = if resolved.is_standalone {
            let key = ContextImageKey { context_id, handle };
            if blend == BlendPipelineKind::SrcOver {
                BatchKind::StandaloneImage(key)
            } else {
                BatchKind::StandaloneImageBlended(key, blend)
            }
        } else if blend == BlendPipelineKind::SrcOver {
            BatchKind::Primary
        } else {
            BatchKind::PrimaryBlended(blend)
        };
        self.push_instance(
            PrimitiveInstance {
                rect_px: [mapped.x, mapped.y, mapped.width, mapped.height],
                radii_or_uv: [u0, v0, u1, v1],
                clip_rect_px: clip.clip_rect_px,
                params: [radius_px; 4],
                packed_colors: [tag, 0xFFFF_FFFF, 0, img_packed_fx],
            },
            batch_kind,
        );
    }

    fn resolve_token_alpha(&self, token: ColorToken) -> f32 {
        let pal = token.palette_index as usize;
        if pal < ravia_frame::abi::THEME_SLOT_COUNT {
            let mut a = self.current_theme.colors[pal][3];
            if (token.literal_rgba8 & ravia_frame::abi::THEME_ALPHA_SCALE_FLAG) != 0 {
                a *= f32::from((token.literal_rgba8 & 0xFF) as u8) / 255.0;
            }
            a
        } else {
            f32::from((token.literal_rgba8 & 0xFF) as u8) / 255.0
        }
    }
}
