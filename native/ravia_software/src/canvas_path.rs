//! Vector path (`CANVAS_OP_PATH`) and direct glyph-atlas text (`CANVAS_OP_TEXT`) CPU rasterizers
//! for [`super::canvas`].

use ravia_frame::abi::{ColorToken, ThemePalette, ValidatedFramePacket};
use ravia_frame::abi_m5a::{
    NodeExt, NODE_EXT_FLAG_IGNORE_TEXT_SCALE, NODE_EXT_FLAG_ITALIC, NODE_EXT_FLAG_TEXT_ALIGN_MASK,
    NODE_EXT_FLAG_TEXT_ALIGN_SHIFT,
};
use ravia_frame::abi_m5a2::GradientSpec;
use ravia_frame::abi_m5b1::{
    CanvasCommand, CANVAS_BLEND_SRC_OVER, CANVAS_FLAG_FILL_ACTIVE, CANVAS_FLAG_HAS_DASH,
    CANVAS_FLAG_STROKE_ACTIVE, CANVAS_TEXT_FLAG_IGNORE_OS_SCALE,
};
use ravia_frame::abi_m7a::{TEXT_DIRECTION_LTR, TEXT_DIRECTION_RTL};
use ravia_paint::transform::{aabb_intersects_clip, Transform2D};
use ravia_text::atlas::GlyphAtlas;
use ravia_text::atlas_rich::{DecorationQuad, ExtTextRequest, PositionedGlyphExt};

use ravia_paint::paint_common::build_tiny_skia_path;

use super::blit::blit_glyph_quad;
use super::clip_mask::{ClipMaskPool, MaskOutcome};
use super::raster::{
    blend_mode_from_u8, build_gradient_shader, resolve_color_rgba8, shader_paint_blended,
    solid_paint_blended, to_skia_transform, transformed_rect_aabb,
};
use super::text::{EpochBumped, GlyphAtlasCpuCache};

/// Maximum single scratch dimension (`2048 × 2048`, matching `gpu/canvas_vector.rs`).
const MAX_PATH_LAYER_DIM: u32 = 2048;

#[inline]
fn resolve_gradient(gradients: &[GradientSpec], one_based: usize) -> Option<&GradientSpec> {
    if one_based == 0 {
        None
    } else {
        gradients.get(one_based - 1)
    }
}

#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
pub fn paint_canvas_path(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    path_layer_scratch: &mut Vec<u8>,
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
    let combined_opacity = (effective_opacity * cmd.params[5]).clamp(0.0, 1.0);
    if combined_opacity <= 0.001 {
        return 0;
    }
    let start = cmd.u0 as usize;
    let count = cmd.u1 as usize;
    let Some(verb_slice) = packet.canvas_points.get(start..start.saturating_add(count)) else {
        return 0;
    };
    let fill_active = (cmd.flags & CANVAS_FLAG_FILL_ACTIVE) != 0;
    let stroke_active = (cmd.flags & CANVAS_FLAG_STROKE_ACTIVE) != 0 && cmd.params[0] > 0.0;
    if !fill_active && !stroke_active {
        return 0;
    }
    let Some(path) = build_tiny_skia_path(verb_slice) else {
        return 0;
    };
    let bounds = path.bounds();
    let logical_to_screen = transform.concat(Transform2D {
        a: dpi,
        b: 0.0,
        c: 0.0,
        d: dpi,
        tx: origin_x,
        ty: origin_y,
    });
    if logical_to_screen.is_collapsed() {
        return 0;
    }

    let stroke_w = cmd.params[0].max(0.0);
    let miter = if cmd.params[1] > 0.0 {
        cmd.params[1]
    } else {
        4.0
    };
    let pad_logical = if stroke_active {
        (stroke_w * miter.clamp(1.0, 16.0)).mul_add(0.5, 2.0 / dpi.max(0.25))
    } else {
        2.0 / dpi.max(0.25)
    };
    let local_padded = [
        bounds.left() - pad_logical,
        bounds.top() - pad_logical,
        bounds.width() + pad_logical * 2.0,
        bounds.height() + pad_logical * 2.0,
    ];
    let aabb = transformed_rect_aabb(local_padded, logical_to_screen);
    if !aabb_intersects_clip(aabb, clip_rect_px) {
        return 0;
    }

    let fill_grad = resolve_gradient(packet.gradients, cmd.fill_gradient_index());
    let stroke_grad = resolve_gradient(packet.gradients, cmd.path_stroke_gradient_index());
    let bounds_arr = [bounds.left(), bounds.top(), bounds.width(), bounds.height()];
    let blend_u8 = cmd.shape_blend_mode();
    let blend_mode = blend_mode_from_u8(blend_u8);
    let fill_rule = if cmd.path_fill_rule_even_odd() {
        tiny_skia::FillRule::EvenOdd
    } else {
        tiny_skia::FillRule::Winding
    };
    let stroke_cfg = if stroke_active {
        let (cap_raw, join_raw) = cmd.path_cap_join();
        let line_cap = match cap_raw {
            1 => tiny_skia::LineCap::Round,
            2 => tiny_skia::LineCap::Square,
            _ => tiny_skia::LineCap::Butt,
        };
        let line_join = match join_raw {
            1 => tiny_skia::LineJoin::Round,
            2 => tiny_skia::LineJoin::Bevel,
            _ => tiny_skia::LineJoin::Miter,
        };
        let dash = if (cmd.flags & CANVAS_FLAG_HAS_DASH) != 0
            && cmd.params[2] > 0.0
            && cmd.params[3] > 0.0
        {
            tiny_skia::StrokeDash::new(vec![cmd.params[2], cmd.params[3]], cmd.params[4])
        } else {
            None
        };
        Some(tiny_skia::Stroke {
            width: stroke_w,
            miter_limit: miter,
            line_cap,
            line_join,
            dash,
        })
    } else {
        None
    };

    // Closed Decision `A7b-1`: isolate dual fill+stroke with `opacity < 1` or non-`SrcOver` into a
    // single reusable tight-bounds scratch buffer (`<= 2048×2048`, `0 B` when unused) to avoid
    // fill/stroke overlap double-blending.
    let needs_layer = fill_active
        && stroke_active
        && (combined_opacity < 0.999 || blend_u8 != CANVAS_BLEND_SRC_OVER);

    if needs_layer {
        let vis_min_x = aabb[0].max(clip_rect_px[0] - 1.0);
        let vis_min_y = aabb[1].max(clip_rect_px[1] - 1.0);
        let vis_max_x = aabb[2].min(clip_rect_px[2] + 1.0);
        let vis_max_y = aabb[3].min(clip_rect_px[3] + 1.0);
        if vis_max_x <= vis_min_x || vis_max_y <= vis_min_y {
            return 0;
        }
        let dst_x = vis_min_x.floor();
        let dst_y = vis_min_y.floor();
        let w_px = ((vis_max_x.ceil() - dst_x).max(1.0) as u32).clamp(1, MAX_PATH_LAYER_DIM);
        let h_px = ((vis_max_y.ceil() - dst_y).max(1.0) as u32).clamp(1, MAX_PATH_LAYER_DIM);
        let Some(byte_len) = (w_px as usize)
            .checked_mul(h_px as usize)
            .and_then(|px| px.checked_mul(4))
        else {
            return 0;
        };
        path_layer_scratch.clear();
        path_layer_scratch.resize(byte_len, 0);
        let Some(mut layer_pm) = tiny_skia::PixmapMut::from_bytes(path_layer_scratch, w_px, h_px)
        else {
            return 0;
        };
        let logical_to_layer = Transform2D {
            a: 1.0,
            b: 0.0,
            c: 0.0,
            d: 1.0,
            tx: -dst_x,
            ty: -dst_y,
        }
        .concat(logical_to_screen);
        let layer_xform = to_skia_transform(logical_to_layer);

        if let Some(paint) = build_path_paint(
            cmd.color,
            fill_grad,
            bounds_arr,
            palette,
            1.0,
            tiny_skia::BlendMode::SourceOver,
        ) {
            layer_pm.fill_path(&path, &paint, fill_rule, layer_xform, None);
        }
        if let Some(stroke) = &stroke_cfg {
            if let Some(paint) = build_path_paint(
                cmd.stroke_color,
                stroke_grad,
                bounds_arr,
                palette,
                1.0,
                tiny_skia::BlendMode::SourceOver,
            ) {
                layer_pm.stroke_path(&path, &paint, stroke, layer_xform, None);
            }
        }

        let layer_aabb = [dst_x, dst_y, dst_x + w_px as f32, dst_y + h_px as f32];
        let mask = match clips.effective_mask_for(
            clip_rect_px,
            layer_aabb,
            pixmap.width(),
            pixmap.height(),
        ) {
            MaskOutcome::None => None,
            MaskOutcome::Mask(m) => Some(m),
            MaskOutcome::Empty => return 0,
        };
        let Some(src_ref) = tiny_skia::PixmapRef::from_bytes(path_layer_scratch, w_px, h_px) else {
            return 0;
        };
        let blit_paint = tiny_skia::PixmapPaint {
            opacity: combined_opacity,
            blend_mode,
            quality: tiny_skia::FilterQuality::Nearest,
        };
        pixmap.draw_pixmap(
            dst_x as i32,
            dst_y as i32,
            src_ref,
            &blit_paint,
            tiny_skia::Transform::identity(),
            mask,
        );
        return 1;
    }

    let mask = match clips.effective_mask_for(clip_rect_px, aabb, pixmap.width(), pixmap.height()) {
        MaskOutcome::None => None,
        MaskOutcome::Mask(m) => Some(m),
        MaskOutcome::Empty => return 0,
    };
    let screen_xform = to_skia_transform(logical_to_screen);
    let mut drawn = 0_u32;

    if fill_active {
        if let Some(paint) = build_path_paint(
            cmd.color,
            fill_grad,
            bounds_arr,
            palette,
            combined_opacity,
            blend_mode,
        ) {
            pixmap.fill_path(&path, &paint, fill_rule, screen_xform, mask);
            drawn += 1;
        }
    }
    if let Some(stroke) = &stroke_cfg {
        if let Some(paint) = build_path_paint(
            cmd.stroke_color,
            stroke_grad,
            bounds_arr,
            palette,
            combined_opacity,
            blend_mode,
        ) {
            pixmap.stroke_path(&path, &paint, stroke, screen_xform, mask);
            drawn += 1;
        }
    }
    drawn
}

fn build_path_paint(
    token: ColorToken,
    grad: Option<&GradientSpec>,
    bounds: [f32; 4],
    palette: &ThemePalette,
    opacity: f32,
    blend_mode: tiny_skia::BlendMode,
) -> Option<tiny_skia::Paint<'static>> {
    if let Some(spec) = grad {
        let shader = build_gradient_shader(spec, bounds, palette, opacity)?;
        return Some(shader_paint_blended(shader, blend_mode));
    }
    if !token.is_visible() {
        return None;
    }
    let rgba = resolve_color_rgba8(token, palette, opacity);
    if rgba[3] == 0 {
        return None;
    }
    Some(solid_paint_blended(rgba, blend_mode))
}

#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
pub fn paint_canvas_text(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &ClipMaskPool,
    glyph_cache: &mut GlyphAtlasCpuCache,
    glyph_ext_scratch: &mut Vec<PositionedGlyphExt>,
    decoration_scratch: &mut Vec<DecorationQuad>,
    context_id: u64,
    atlas: &mut GlyphAtlas,
    packet: &ValidatedFramePacket<'_>,
    cmd: &CanvasCommand,
    origin_x: f32,
    origin_y: f32,
    dpi: f32,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    effective_opacity: f32,
    palette: &ThemePalette,
    current_frame: u64,
    start_epoch: u64,
    start_color_epoch: u64,
) -> Result<u32, EpochBumped> {
    let start = cmd.u0 as usize;
    let len = cmd.u1 as usize;
    if len == 0 || !cmd.color.is_visible() {
        return Ok(0);
    }
    let Some(bytes) = packet.utf8_bytes.get(start..start.saturating_add(len)) else {
        return Ok(0);
    };
    let Ok(text) = std::str::from_utf8(bytes) else {
        return Ok(0);
    };
    let combined_opacity = (effective_opacity * cmd.params[6]).clamp(0.0, 1.0);
    if combined_opacity <= 0.001 {
        return Ok(0);
    }

    let font_family_id = cmd.aux & 0x00FF;
    let weight_bucket = (cmd.aux >> 8) & 0x0F;
    let font_weight = (weight_bucket + 1).clamp(1, 9) * 100;
    let italic = (cmd.aux & (1 << 12)) != 0;
    let align = (cmd.aux >> 13) & 0x03;
    let rtl = (cmd.aux & (1 << 15)) != 0;
    let ignore_os_scale = (cmd.flags & CANVAS_TEXT_FLAG_IGNORE_OS_SCALE) != 0;
    let blend_u8 = cmd.flags_blend_mode();

    let mut ext_flags = (align << NODE_EXT_FLAG_TEXT_ALIGN_SHIFT) & NODE_EXT_FLAG_TEXT_ALIGN_MASK;
    if italic {
        ext_flags |= NODE_EXT_FLAG_ITALIC;
    }
    if ignore_os_scale {
        ext_flags |= NODE_EXT_FLAG_IGNORE_TEXT_SCALE;
    }
    let node_ext = NodeExt {
        font_family_id,
        flags: ext_flags,
        letter_spacing_px: cmd.params[5],
        ..NodeExt::default()
    };
    let max_width_logical = if cmd.params[2] > 0.0 {
        Some(cmd.params[2])
    } else {
        None
    };
    let line_height = if cmd.params[4] > 0.0 {
        cmd.params[4]
    } else {
        1.25
    };
    let ext_req = ExtTextRequest {
        font_size: cmd.params[3],
        line_height,
        font_weight,
        text_color: cmd.color,
        no_wrap: max_width_logical.is_none(),
        ellipsis: false,
        ext: Some(&node_ext),
        spans: &[],
        max_width_logical,
        dpi_scale: dpi,
        os_text_scale: if ignore_os_scale {
            1.0
        } else {
            packet.os_text_scale
        },
        text_direction: if rtl {
            TEXT_DIRECTION_RTL
        } else {
            TEXT_DIRECTION_LTR
        },
        ambient_rtl: rtl,
        is_text_align_physical: false,
    };
    let text_origin_px = [
        cmd.params[0].mul_add(dpi, origin_x),
        cmd.params[1].mul_add(dpi, origin_y),
    ];

    glyph_ext_scratch.clear();
    decoration_scratch.clear();
    let _ = atlas.shape_and_rasterize_ext(
        text,
        ext_req,
        text_origin_px,
        f32::MAX,
        glyph_ext_scratch,
        decoration_scratch,
    );
    if atlas.epoch() != start_epoch || atlas.color_epoch() != start_color_epoch {
        return Err(EpochBumped);
    }

    if clips.is_empty() {
        return Ok(0);
    }
    let slot = glyph_cache.sync_and_slot(context_id, atlas, current_frame);
    let mask_data = clips.active_mask().map(tiny_skia::Mask::data);
    let mut painted = 0_u32;
    for g in glyph_ext_scratch.iter() {
        let color_rgba = resolve_color_rgba8(g.color, palette, combined_opacity);
        if blit_glyph_quad(
            pixmap,
            slot,
            g.rect_px,
            g.uv,
            g.is_color,
            color_rgba,
            clip_rect_px,
            mask_data,
            transform,
            [0.0; 4],
            blend_u8,
        ) {
            painted = painted.saturating_add(1);
        }
    }
    Ok(painted)
}
