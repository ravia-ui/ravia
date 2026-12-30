//! Full 14-op 2D `<Canvas>` CPU interpreter (`ELEMENT_KIND_CANVAS = 8`) for
//! [`super::RaviaSoftware`].
//!
//! Mirrors `gpu/emit_m5b1.rs`, `gpu/emit_m8b.rs`, and `gpu/canvas_vector.rs` directly onto the
//! software `Pixmap` with `0 B` vector texture cache, shared [`ravia_paint::paint_common::build_tiny_skia_path`],
//! inset `CANVAS_OP_OVAL` strokes, balanced `ClipMaskPool` unwinding across exit / `EpochBumped`,
//! and a single lazily allocated tight-bounds `path_layer_scratch` (`<= 2048×2048`, `0 B` when
//! unused) solely when `CANVAS_OP_PATH` draws both fill + stroke at `opacity < 1.0` or non-`SrcOver`.

use ravia_frame::abi::{RaviaImageHandle, ThemePalette, ValidatedFramePacket};
use ravia_frame::abi_m5a2::GradientSpec;
use ravia_frame::abi_m5b1::{
    CanvasCommand, CANVAS_FLAG_CLOSED_POLYLINE, CANVAS_FLAG_FILL_ACTIVE,
    CANVAS_FLAG_HAS_STROKE_HALO, CANVAS_FLAG_ROUND_CAPS_JOINS, CANVAS_FLAG_STROKE_ACTIVE,
    CANVAS_OP_DASHED_LINE, CANVAS_OP_DASHED_RECT, CANVAS_OP_IMAGE_RECT, CANVAS_OP_LINE,
    CANVAS_OP_OVAL, CANVAS_OP_PATH, CANVAS_OP_POLYLINE, CANVAS_OP_POP_CLIP,
    CANVAS_OP_POP_TRANSFORM, CANVAS_OP_PUSH_CLIP_RECT, CANVAS_OP_PUSH_CLIP_ROUNDED_RECT,
    CANVAS_OP_PUSH_TRANSFORM, CANVAS_OP_RECT, CANVAS_OP_TEXT, MAX_CANVAS_CLIP_DEPTH,
    MAX_CANVAS_TRANSFORM_DEPTH,
};
use ravia_paint::transform::{aabb_intersects_clip, Transform2D};
use ravia_text::atlas_rich::{DecorationQuad, PositionedGlyphExt};

use super::canvas_path::{paint_canvas_path, paint_canvas_text};
use super::clip_mask::{ClipMaskPool, MaskOutcome};
use super::image_cache::{draw_canvas_image_rect, ImageCpuCache};
use super::inputs::RenderServices;
use super::raster::{
    blend_mode_from_u8, build_gradient_shader, build_rounded_rect_path, draw_box_fill_blended,
    draw_node_borders_blended, push_elliptical_rounded_rect, radii_are_zero, resolve_color_rgba8,
    shader_paint_blended, solid_paint_blended, to_skia_transform, transformed_rect_aabb,
};
use super::text::{EpochBumped, GlyphAtlasCpuCache};

/// Primitive and glyph counts emitted by a `<Canvas>` node.
#[derive(Copy, Clone, Debug, Default)]
pub struct CanvasPaintCounts {
    /// Non-glyph draw primitives painted.
    pub primitives: u32,
    /// Glyphs painted by `CANVAS_OP_TEXT`.
    pub glyph_count: u32,
}

#[derive(Copy, Clone)]
struct ClipFrame {
    clip_rect_px: [f32; 4],
    mask_depth: usize,
    is_empty: bool,
}

#[inline]
const fn intersect_clip(a: [f32; 4], b: [f32; 4]) -> [f32; 4] {
    [
        a[0].max(b[0]),
        a[1].max(b[1]),
        a[2].min(b[2]),
        a[3].min(b[3]),
    ]
}

#[inline]
fn resolve_gradient(gradients: &[GradientSpec], one_based: usize) -> Option<&GradientSpec> {
    if one_based == 0 {
        None
    } else {
        gradients.get(one_based - 1)
    }
}

/// Interprets all [`CanvasCommand`] entries attached to `ELEMENT_KIND_CANVAS` node `node_index`.
///
/// # Errors
/// Returns [`Err(EpochBumped)`] immediately if `CANVAS_OP_TEXT` triggered a [`ravia_text::atlas::GlyphAtlas`]
/// growth/reset mid-frame, always unwinding `clips` back to `base_mask_depth` first.
#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
pub(super) fn render_node_canvas(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    glyph_cache: &mut GlyphAtlasCpuCache,
    image_cache: &mut ImageCpuCache,
    glyph_ext_scratch: &mut Vec<PositionedGlyphExt>,
    decoration_scratch: &mut Vec<DecorationQuad>,
    path_layer_scratch: &mut Vec<u8>,
    services: &mut RenderServices<'_>,
    packet: &ValidatedFramePacket<'_>,
    node_index: usize,
    content_clip: [f32; 4],
    transform: Transform2D,
    effective_opacity: f32,
    palette: &ThemePalette,
    current_frame: u64,
    start_epoch: u64,
    start_color_epoch: u64,
) -> Result<CanvasPaintCounts, EpochBumped> {
    let commands = packet.node_canvas_commands(node_index);
    if commands.is_empty() {
        return Ok(CanvasPaintCounts::default());
    }

    let lb = packet.layout_boxes_out[node_index];
    let dpi = packet.dpi_scale;
    let origin_x = lb.x * dpi;
    let origin_y = lb.y * dpi;
    let pm_w = pixmap.width();
    let pm_h = pixmap.height();
    let base_mask_depth = clips.current_depth();

    let mut clip_stack = [ClipFrame {
        clip_rect_px: content_clip,
        mask_depth: base_mask_depth,
        is_empty: content_clip[2] <= content_clip[0]
            || content_clip[3] <= content_clip[1]
            || clips.is_empty(),
    }; MAX_CANVAS_CLIP_DEPTH + 1];
    let mut depth: usize = 0;

    let mut xform_stack = [transform; MAX_CANVAS_TRANSFORM_DEPTH + 1];
    let mut xform_depth: usize = 0;

    let mut counts = CanvasPaintCounts::default();

    for cmd in commands {
        let active_clip = clip_stack[depth];
        let xf = xform_stack[xform_depth];
        match cmd.op {
            CANVAS_OP_PUSH_CLIP_RECT if depth < MAX_CANVAS_CLIP_DEPTH => {
                depth += 1;
                clip_stack[depth] = push_canvas_clip(
                    clips,
                    cmd,
                    false,
                    origin_x,
                    origin_y,
                    dpi,
                    active_clip,
                    xf,
                    pm_w,
                    pm_h,
                );
            }
            CANVAS_OP_PUSH_CLIP_ROUNDED_RECT if depth < MAX_CANVAS_CLIP_DEPTH => {
                depth += 1;
                clip_stack[depth] = push_canvas_clip(
                    clips,
                    cmd,
                    true,
                    origin_x,
                    origin_y,
                    dpi,
                    active_clip,
                    xf,
                    pm_w,
                    pm_h,
                );
            }
            CANVAS_OP_POP_CLIP => {
                depth = depth.saturating_sub(1);
                clips.pop_to_depth(clip_stack[depth].mask_depth);
            }
            CANVAS_OP_PUSH_TRANSFORM if xform_depth < MAX_CANVAS_TRANSFORM_DEPTH => {
                xform_depth += 1;
                xform_stack[xform_depth] = push_canvas_transform(cmd, origin_x, origin_y, dpi, xf);
            }
            CANVAS_OP_POP_TRANSFORM => {
                xform_depth = xform_depth.saturating_sub(1);
            }
            _ if active_clip.is_empty || xf.is_collapsed() => {}
            CANVAS_OP_RECT => {
                counts.primitives += paint_canvas_rect(
                    pixmap,
                    clips,
                    packet,
                    cmd,
                    origin_x,
                    origin_y,
                    dpi,
                    active_clip.clip_rect_px,
                    xf,
                    effective_opacity,
                    palette,
                );
            }
            CANVAS_OP_OVAL => {
                counts.primitives += paint_canvas_oval(
                    pixmap,
                    clips,
                    packet,
                    cmd,
                    origin_x,
                    origin_y,
                    dpi,
                    active_clip.clip_rect_px,
                    xf,
                    effective_opacity,
                    palette,
                );
            }
            CANVAS_OP_LINE | CANVAS_OP_DASHED_LINE => {
                counts.primitives += paint_canvas_line(
                    pixmap,
                    clips,
                    cmd,
                    origin_x,
                    origin_y,
                    dpi,
                    active_clip.clip_rect_px,
                    xf,
                    effective_opacity,
                    palette,
                );
            }
            CANVAS_OP_DASHED_RECT => {
                counts.primitives += paint_canvas_dashed_rect(
                    pixmap,
                    clips,
                    cmd,
                    origin_x,
                    origin_y,
                    dpi,
                    active_clip.clip_rect_px,
                    xf,
                    effective_opacity,
                    palette,
                );
            }
            CANVAS_OP_POLYLINE => {
                counts.primitives += paint_canvas_polyline(
                    pixmap,
                    clips,
                    cmd,
                    packet.canvas_points,
                    origin_x,
                    origin_y,
                    dpi,
                    active_clip.clip_rect_px,
                    xf,
                    effective_opacity,
                    palette,
                );
            }
            CANVAS_OP_IMAGE_RECT => {
                let handle = RaviaImageHandle {
                    id: cmd.u0,
                    generation: cmd.u1,
                };
                if handle.is_valid() {
                    let local_rect = [
                        cmd.params[0].mul_add(dpi, origin_x),
                        cmd.params[1].mul_add(dpi, origin_y),
                        cmd.params[2].max(0.0) * dpi,
                        cmd.params[3].max(0.0) * dpi,
                    ];
                    let cmd_opacity = (effective_opacity * cmd.image_opacity()).clamp(0.0, 1.0);
                    let radius_px = cmd.params[8].max(0.0) * dpi;
                    let blend = blend_mode_from_u8(cmd.flags_blend_mode());
                    counts.primitives += draw_canvas_image_rect(
                        pixmap,
                        clips,
                        image_cache,
                        services.context_id,
                        services.images,
                        handle,
                        local_rect,
                        [cmd.params[4], cmd.params[5], cmd.params[6], cmd.params[7]],
                        radius_px,
                        active_clip.clip_rect_px,
                        dpi,
                        xf,
                        cmd_opacity,
                        blend,
                        current_frame,
                    );
                }
            }
            CANVAS_OP_PATH => {
                counts.primitives += paint_canvas_path(
                    pixmap,
                    clips,
                    path_layer_scratch,
                    packet,
                    cmd,
                    origin_x,
                    origin_y,
                    dpi,
                    active_clip.clip_rect_px,
                    xf,
                    effective_opacity,
                    palette,
                );
            }
            CANVAS_OP_TEXT => {
                let res = paint_canvas_text(
                    pixmap,
                    clips,
                    glyph_cache,
                    glyph_ext_scratch,
                    decoration_scratch,
                    services.context_id,
                    services.atlas,
                    packet,
                    cmd,
                    origin_x,
                    origin_y,
                    dpi,
                    active_clip.clip_rect_px,
                    xf,
                    effective_opacity,
                    palette,
                    current_frame,
                    start_epoch,
                    start_color_epoch,
                );
                if let Ok(g) = res {
                    counts.glyph_count = counts.glyph_count.saturating_add(g);
                } else {
                    clips.pop_to_depth(base_mask_depth);
                    return Err(EpochBumped);
                }
            }
            _ => {}
        }
    }

    clips.pop_to_depth(base_mask_depth);
    Ok(counts)
}

#[allow(clippy::too_many_arguments)]
fn push_canvas_clip(
    clips: &mut ClipMaskPool,
    cmd: &CanvasCommand,
    is_rounded: bool,
    origin_x: f32,
    origin_y: f32,
    dpi: f32,
    active_clip: ClipFrame,
    transform: Transform2D,
    pm_w: u32,
    pm_h: u32,
) -> ClipFrame {
    if active_clip.is_empty || transform.is_collapsed() {
        return ClipFrame {
            clip_rect_px: [0.0; 4],
            mask_depth: active_clip.mask_depth,
            is_empty: true,
        };
    }
    let local_rect = [
        cmd.params[0].mul_add(dpi, origin_x),
        cmd.params[1].mul_add(dpi, origin_y),
        cmd.params[2].max(0.0) * dpi,
        cmd.params[3].max(0.0) * dpi,
    ];
    let aabb = transformed_rect_aabb(local_rect, transform);
    let next_rect = intersect_clip(active_clip.clip_rect_px, aabb);
    if local_rect[2] <= 0.0
        || local_rect[3] <= 0.0
        || next_rect[2] <= next_rect[0]
        || next_rect[3] <= next_rect[1]
    {
        return ClipFrame {
            clip_rect_px: [0.0; 4],
            mask_depth: active_clip.mask_depth,
            is_empty: true,
        };
    }
    let radii = if is_rounded {
        [
            cmd.params[4].max(0.0) * dpi,
            cmd.params[5].max(0.0) * dpi,
            cmd.params[6].max(0.0) * dpi,
            cmd.params[7].max(0.0) * dpi,
        ]
    } else {
        [0.0; 4]
    };
    if transform.is_axis_aligned() && radii_are_zero(radii) {
        return ClipFrame {
            clip_rect_px: next_rect,
            mask_depth: active_clip.mask_depth,
            is_empty: false,
        };
    }
    let non_empty = if is_rounded {
        clips.push_rounded_clip(local_rect, radii, transform, next_rect, pm_w, pm_h)
    } else {
        clips.push_rotated_rect_clip(local_rect, transform, next_rect, pm_w, pm_h)
    };
    ClipFrame {
        clip_rect_px: next_rect,
        mask_depth: clips.current_depth(),
        is_empty: !non_empty,
    }
}

fn push_canvas_transform(
    cmd: &CanvasCommand,
    origin_x: f32,
    origin_y: f32,
    dpi: f32,
    parent: Transform2D,
) -> Transform2D {
    let m_phys = Transform2D {
        a: cmd.params[0],
        b: cmd.params[1],
        c: cmd.params[2],
        d: cmd.params[3],
        tx: cmd.params[4] * dpi,
        ty: cmd.params[5] * dpi,
    };
    let to_origin = Transform2D {
        a: 1.0,
        b: 0.0,
        c: 0.0,
        d: 1.0,
        tx: origin_x,
        ty: origin_y,
    };
    let from_origin = Transform2D {
        a: 1.0,
        b: 0.0,
        c: 0.0,
        d: 1.0,
        tx: -origin_x,
        ty: -origin_y,
    };
    parent.concat(to_origin.concat(m_phys).concat(from_origin))
}

#[allow(clippy::too_many_arguments)]
fn paint_canvas_rect(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    packet: &ValidatedFramePacket<'_>,
    cmd: &CanvasCommand,
    origin_x: f32,
    origin_y: f32,
    dpi: f32,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    effective_opacity: f32,
    palette: &ThemePalette,
) -> u32 {
    let local_rect = [
        cmd.params[0].mul_add(dpi, origin_x),
        cmd.params[1].mul_add(dpi, origin_y),
        cmd.params[2].max(0.0) * dpi,
        cmd.params[3].max(0.0) * dpi,
    ];
    if local_rect[2] <= 0.0 || local_rect[3] <= 0.0 {
        return 0;
    }
    let aabb = transformed_rect_aabb(local_rect, transform);
    if !aabb_intersects_clip(aabb, clip_rect_px) {
        return 0;
    }

    let fill_grad = resolve_gradient(packet.gradients, cmd.fill_gradient_index());
    let fill_active = (cmd.flags & CANVAS_FLAG_FILL_ACTIVE) != 0
        && (fill_grad.is_some() || cmd.color.is_visible());
    let stroke_active = (cmd.flags & CANVAS_FLAG_STROKE_ACTIVE) != 0
        && cmd.stroke_color.is_visible()
        && cmd.params[8] > 0.0;
    if !fill_active && !stroke_active {
        return 0;
    }

    let radii = [
        cmd.params[4].max(0.0) * dpi,
        cmd.params[5].max(0.0) * dpi,
        cmd.params[6].max(0.0) * dpi,
        cmd.params[7].max(0.0) * dpi,
    ];
    let blend = blend_mode_from_u8(cmd.shape_blend_mode());
    let mut drawn = 0_u32;

    if fill_active {
        let bg_rgba = if cmd.color.is_visible() {
            resolve_color_rgba8(cmd.color, palette, effective_opacity)
        } else {
            [0; 4]
        };
        drawn += draw_box_fill_blended(
            pixmap,
            clips,
            local_rect,
            radii,
            bg_rgba,
            fill_grad,
            palette,
            effective_opacity,
            clip_rect_px,
            transform,
            blend,
        );
    }

    if stroke_active {
        let border_px = (cmd.params[8] * dpi).max(1.0 / transform.uniform_scale().max(1e-4));
        let stroke_rgba = resolve_color_rgba8(cmd.stroke_color, palette, effective_opacity);
        drawn += draw_node_borders_blended(
            pixmap,
            clips,
            local_rect,
            radii,
            [border_px; 4],
            stroke_rgba,
            clip_rect_px,
            transform,
            blend,
        );
    }
    drawn
}

#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
fn paint_canvas_oval(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    packet: &ValidatedFramePacket<'_>,
    cmd: &CanvasCommand,
    origin_x: f32,
    origin_y: f32,
    dpi: f32,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    effective_opacity: f32,
    palette: &ThemePalette,
) -> u32 {
    let local_rect = [
        cmd.params[0].mul_add(dpi, origin_x),
        cmd.params[1].mul_add(dpi, origin_y),
        cmd.params[2].max(0.0) * dpi,
        cmd.params[3].max(0.0) * dpi,
    ];
    if local_rect[2] <= 0.0 || local_rect[3] <= 0.0 {
        return 0;
    }
    let aabb = transformed_rect_aabb(local_rect, transform);
    if !aabb_intersects_clip(aabb, clip_rect_px) {
        return 0;
    }

    let fill_grad = resolve_gradient(packet.gradients, cmd.fill_gradient_index());
    let fill_active = (cmd.flags & CANVAS_FLAG_FILL_ACTIVE) != 0
        && (fill_grad.is_some() || cmd.color.is_visible());
    let stroke_active = (cmd.flags & CANVAS_FLAG_STROKE_ACTIVE) != 0
        && cmd.stroke_color.is_visible()
        && cmd.params[4] > 0.0;
    if !fill_active && !stroke_active {
        return 0;
    }

    let pm_w = pixmap.width();
    let pm_h = pixmap.height();
    let mask = match clips.effective_mask_for(clip_rect_px, aabb, pm_w, pm_h) {
        MaskOutcome::None => None,
        MaskOutcome::Mask(m) => Some(m),
        MaskOutcome::Empty => return 0,
    };
    let blend = blend_mode_from_u8(cmd.shape_blend_mode());
    let skia_xform = to_skia_transform(transform);
    let outer_ell = [[local_rect[2] * 0.5, local_rect[3] * 0.5]; 4];
    let mut outer_pb = tiny_skia::PathBuilder::new();
    push_elliptical_rounded_rect(&mut outer_pb, local_rect, outer_ell);
    let Some(outer_path) = outer_pb.finish() else {
        return 0;
    };

    let mut drawn = 0_u32;
    if fill_active {
        let grad_shader = fill_grad
            .and_then(|spec| build_gradient_shader(spec, local_rect, palette, effective_opacity));
        let skip_bg = grad_shader.is_some()
            && fill_grad.is_some_and(|spec| {
                resolve_color_rgba8(spec.stop0, palette, 1.0)[3] == 255
                    && resolve_color_rgba8(spec.stop1, palette, 1.0)[3] == 255
                    && (spec.stop_count < 3
                        || resolve_color_rgba8(spec.stop2, palette, 1.0)[3] == 255)
            });
        if cmd.color.is_visible() && !skip_bg {
            let bg_rgba = resolve_color_rgba8(cmd.color, palette, effective_opacity);
            if bg_rgba[3] > 0 {
                let paint = solid_paint_blended(bg_rgba, blend);
                pixmap.fill_path(
                    &outer_path,
                    &paint,
                    tiny_skia::FillRule::Winding,
                    skia_xform,
                    mask,
                );
                drawn += 1;
            }
        }
        if let Some(shader) = grad_shader {
            let paint = shader_paint_blended(shader, blend);
            pixmap.fill_path(
                &outer_path,
                &paint,
                tiny_skia::FillRule::Winding,
                skia_xform,
                mask,
            );
            drawn += 1;
        }
    }

    // Inset oval stroke via EvenOdd outer/inner ellipse ring (matching `primitives.wgsl:657-660`).
    if stroke_active {
        let stroke_rgba = resolve_color_rgba8(cmd.stroke_color, palette, effective_opacity);
        if stroke_rgba[3] > 0 {
            let stroke_px = (cmd.params[4] * dpi).max(1.0 / transform.uniform_scale().max(1e-4));
            let inner_w = local_rect[2] - stroke_px * 2.0;
            let inner_h = local_rect[3] - stroke_px * 2.0;
            let paint = solid_paint_blended(stroke_rgba, blend);
            if inner_w <= 0.0 || inner_h <= 0.0 {
                pixmap.fill_path(
                    &outer_path,
                    &paint,
                    tiny_skia::FillRule::Winding,
                    skia_xform,
                    mask,
                );
                drawn += 1;
            } else {
                let mut ring_pb = tiny_skia::PathBuilder::new();
                push_elliptical_rounded_rect(&mut ring_pb, local_rect, outer_ell);
                let inner_rect = [
                    local_rect[0] + stroke_px,
                    local_rect[1] + stroke_px,
                    inner_w,
                    inner_h,
                ];
                push_elliptical_rounded_rect(
                    &mut ring_pb,
                    inner_rect,
                    [[inner_w * 0.5, inner_h * 0.5]; 4],
                );
                if let Some(ring_path) = ring_pb.finish() {
                    pixmap.fill_path(
                        &ring_path,
                        &paint,
                        tiny_skia::FillRule::EvenOdd,
                        skia_xform,
                        mask,
                    );
                    drawn += 1;
                }
            }
        }
    }
    drawn
}

#[allow(clippy::too_many_arguments)]
fn paint_canvas_line(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    cmd: &CanvasCommand,
    origin_x: f32,
    origin_y: f32,
    dpi: f32,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    effective_opacity: f32,
    palette: &ThemePalette,
) -> u32 {
    let p0 = [
        cmd.params[0].mul_add(dpi, origin_x),
        cmd.params[1].mul_add(dpi, origin_y),
    ];
    let p1 = [
        cmd.params[2].mul_add(dpi, origin_x),
        cmd.params[3].mul_add(dpi, origin_y),
    ];
    let stroke_w = cmd.params[4].max(0.0) * dpi;
    let is_dashed = cmd.op == CANVAS_OP_DASHED_LINE;
    let has_halo = is_dashed
        && (cmd.flags & CANVAS_FLAG_HAS_STROKE_HALO) != 0
        && cmd.stroke_color.is_visible()
        && cmd.params[8] > 0.0;
    let halo_w = if has_halo { cmd.params[8] * dpi } else { 0.0 };
    let max_w = stroke_w.max(halo_w);
    if max_w <= 0.0 {
        return 0;
    }

    let pad = max_w * 0.5 + 2.0;
    let local_bounds = [
        p0[0].min(p1[0]) - pad,
        p0[1].min(p1[1]) - pad,
        (p0[0] - p1[0]).abs() + pad * 2.0,
        (p0[1] - p1[1]).abs() + pad * 2.0,
    ];
    let aabb = transformed_rect_aabb(local_bounds, transform);
    if !aabb_intersects_clip(aabb, clip_rect_px) {
        return 0;
    }

    let mut pb = tiny_skia::PathBuilder::new();
    pb.move_to(p0[0], p0[1]);
    pb.line_to(p1[0], p1[1]);
    let Some(path) = pb.finish() else {
        return 0;
    };

    let mask = match clips.effective_mask_for(clip_rect_px, aabb, pixmap.width(), pixmap.height()) {
        MaskOutcome::None => None,
        MaskOutcome::Mask(m) => Some(m),
        MaskOutcome::Empty => return 0,
    };
    let dash_opt = if is_dashed && cmd.params[5] > 0.0 && cmd.params[6] > 0.0 {
        tiny_skia::StrokeDash::new(
            vec![cmd.params[5] * dpi, cmd.params[6] * dpi],
            cmd.params[7] * dpi,
        )
    } else {
        None
    };
    // GPU `KIND_SEGMENT` clips dashes cleanly at `cycle <= dash_len` (flat dash cuts rather than
    // adding round caps to every dash).
    let line_cap = if dash_opt.is_none() && (cmd.flags & CANVAS_FLAG_ROUND_CAPS_JOINS) != 0 {
        tiny_skia::LineCap::Round
    } else {
        tiny_skia::LineCap::Butt
    };
    let skia_xform = to_skia_transform(transform);
    let mut drawn = 0_u32;

    if has_halo {
        let halo_rgba = resolve_color_rgba8(cmd.stroke_color, palette, effective_opacity);
        if halo_rgba[3] > 0 {
            let stroke = tiny_skia::Stroke {
                width: halo_w,
                line_cap,
                dash: dash_opt.clone(),
                ..tiny_skia::Stroke::default()
            };
            pixmap.stroke_path(
                &path,
                &solid_paint_blended(halo_rgba, tiny_skia::BlendMode::SourceOver),
                &stroke,
                skia_xform,
                mask,
            );
            drawn += 1;
        }
    }

    if stroke_w > 0.0 && cmd.color.is_visible() {
        let rgba = resolve_color_rgba8(cmd.color, palette, effective_opacity);
        if rgba[3] > 0 {
            let stroke = tiny_skia::Stroke {
                width: stroke_w,
                line_cap,
                dash: dash_opt,
                ..tiny_skia::Stroke::default()
            };
            pixmap.stroke_path(
                &path,
                &solid_paint_blended(rgba, tiny_skia::BlendMode::SourceOver),
                &stroke,
                skia_xform,
                mask,
            );
            drawn += 1;
        }
    }
    drawn
}

#[allow(clippy::too_many_arguments)]
fn paint_canvas_dashed_rect(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    cmd: &CanvasCommand,
    origin_x: f32,
    origin_y: f32,
    dpi: f32,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    effective_opacity: f32,
    palette: &ThemePalette,
) -> u32 {
    let local_rect = [
        cmd.params[0].mul_add(dpi, origin_x),
        cmd.params[1].mul_add(dpi, origin_y),
        cmd.params[2].max(0.0) * dpi,
        cmd.params[3].max(0.0) * dpi,
    ];
    if local_rect[2] <= 0.0 || local_rect[3] <= 0.0 {
        return 0;
    }
    let aabb = transformed_rect_aabb(local_rect, transform);
    if !aabb_intersects_clip(aabb, clip_rect_px) {
        return 0;
    }

    let stroke_w = (cmd.params[5].max(0.0) * dpi).max(1.0 / transform.uniform_scale().max(1e-4));
    let half = stroke_w * 0.5;
    let inset_rect = [
        local_rect[0] + half,
        local_rect[1] + half,
        (local_rect[2] - stroke_w).max(0.5),
        (local_rect[3] - stroke_w).max(0.5),
    ];
    let radius = cmd.params[4].max(0.0).mul_add(dpi, -half).max(0.0);
    let Some(path) = build_rounded_rect_path(inset_rect, [radius; 4]) else {
        return 0;
    };

    let mask = match clips.effective_mask_for(clip_rect_px, aabb, pixmap.width(), pixmap.height()) {
        MaskOutcome::None => None,
        MaskOutcome::Mask(m) => Some(m),
        MaskOutcome::Empty => return 0,
    };
    let dash_px = (cmd.params[6].max(0.0) * dpi).max(1.0);
    let gap_px = cmd.params[7].max(0.0) * dpi;
    let phase_px = cmd.params[8] * dpi;
    let dash_opt = if gap_px > 0.0 {
        tiny_skia::StrokeDash::new(vec![dash_px, gap_px], phase_px)
    } else {
        None
    };
    let skia_xform = to_skia_transform(transform);
    let mut drawn = 0_u32;

    if (cmd.flags & CANVAS_FLAG_HAS_STROKE_HALO) != 0 && cmd.stroke_color.is_visible() {
        let halo_rgba = resolve_color_rgba8(cmd.stroke_color, palette, effective_opacity);
        if halo_rgba[3] > 0 {
            let halo_w = stroke_w + (2.0 * dpi).max(1.0);
            let halo_half = halo_w * 0.5;
            let halo_inset = [
                local_rect[0] + halo_half,
                local_rect[1] + halo_half,
                (local_rect[2] - halo_w).max(0.5),
                (local_rect[3] - halo_w).max(0.5),
            ];
            let halo_r = cmd.params[4].max(0.0).mul_add(dpi, -halo_half).max(0.0);
            if let Some(halo_path) = build_rounded_rect_path(halo_inset, [halo_r; 4]) {
                let stroke = tiny_skia::Stroke {
                    width: halo_w,
                    dash: dash_opt.clone(),
                    ..tiny_skia::Stroke::default()
                };
                pixmap.stroke_path(
                    &halo_path,
                    &solid_paint_blended(halo_rgba, tiny_skia::BlendMode::SourceOver),
                    &stroke,
                    skia_xform,
                    mask,
                );
                drawn += 1;
            }
        }
    }

    if cmd.color.is_visible() {
        let rgba = resolve_color_rgba8(cmd.color, palette, effective_opacity);
        if rgba[3] > 0 {
            let stroke = tiny_skia::Stroke {
                width: stroke_w,
                dash: dash_opt,
                ..tiny_skia::Stroke::default()
            };
            pixmap.stroke_path(
                &path,
                &solid_paint_blended(rgba, tiny_skia::BlendMode::SourceOver),
                &stroke,
                skia_xform,
                mask,
            );
            drawn += 1;
        }
    }
    drawn
}

#[allow(clippy::too_many_arguments)]
fn paint_canvas_polyline(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    cmd: &CanvasCommand,
    points: &[ravia_frame::abi_m5b1::CanvasPoint],
    origin_x: f32,
    origin_y: f32,
    dpi: f32,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    effective_opacity: f32,
    palette: &ThemePalette,
) -> u32 {
    let start = cmd.u0 as usize;
    let count = cmd.u1 as usize;
    if count < 2 || !cmd.color.is_visible() {
        return 0;
    }
    let Some(slice) = points.get(start..start.saturating_add(count)) else {
        return 0;
    };
    let rgba = resolve_color_rgba8(cmd.color, palette, effective_opacity);
    if rgba[3] == 0 {
        return 0;
    }

    let stroke_w = (cmd.params[0].max(0.0) * dpi).max(1.0 / transform.uniform_scale().max(1e-4));
    let mut pb = tiny_skia::PathBuilder::new();
    let mut min_x = f32::MAX;
    let mut min_y = f32::MAX;
    let mut max_x = f32::MIN;
    let mut max_y = f32::MIN;
    for (i, pt) in slice.iter().enumerate() {
        let x = pt.x.mul_add(dpi, origin_x);
        let y = pt.y.mul_add(dpi, origin_y);
        min_x = min_x.min(x);
        min_y = min_y.min(y);
        max_x = max_x.max(x);
        max_y = max_y.max(y);
        if i == 0 {
            pb.move_to(x, y);
        } else {
            pb.line_to(x, y);
        }
    }
    if (cmd.flags & CANVAS_FLAG_CLOSED_POLYLINE) != 0 && count > 2 {
        pb.close();
    }
    let Some(path) = pb.finish() else {
        return 0;
    };

    let pad = stroke_w * 2.0 + 2.0;
    let local_bounds = [
        min_x - pad,
        min_y - pad,
        (max_x - min_x) + pad * 2.0,
        (max_y - min_y) + pad * 2.0,
    ];
    let aabb = transformed_rect_aabb(local_bounds, transform);
    if !aabb_intersects_clip(aabb, clip_rect_px) {
        return 0;
    }
    let mask = match clips.effective_mask_for(clip_rect_px, aabb, pixmap.width(), pixmap.height()) {
        MaskOutcome::None => None,
        MaskOutcome::Mask(m) => Some(m),
        MaskOutcome::Empty => return 0,
    };

    let round = (cmd.flags & CANVAS_FLAG_ROUND_CAPS_JOINS) != 0;
    let dash = if cmd.params[1] > 0.0 && cmd.params[2] > 0.0 {
        tiny_skia::StrokeDash::new(
            vec![cmd.params[1] * dpi, cmd.params[2] * dpi],
            cmd.params[3] * dpi,
        )
    } else {
        None
    };
    let stroke = tiny_skia::Stroke {
        width: stroke_w,
        line_cap: if round {
            tiny_skia::LineCap::Round
        } else {
            tiny_skia::LineCap::Butt
        },
        line_join: if round {
            tiny_skia::LineJoin::Round
        } else {
            tiny_skia::LineJoin::Miter
        },
        dash,
        ..tiny_skia::Stroke::default()
    };
    pixmap.stroke_path(
        &path,
        &solid_paint_blended(rgba, tiny_skia::BlendMode::SourceOver),
        &stroke,
        to_skia_transform(transform),
        mask,
    );
    1
}
