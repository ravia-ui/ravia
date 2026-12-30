//! Deterministic FNV-1a fingerprinting helpers for [`super::damage::DamageTracker`].

use ravia_frame::abi::{
    ColorToken, ElementNode, LayoutBox, ThemePalette, ValidatedFramePacket,
    ELEMENT_KIND_GPU_VIEWPORT, ELEMENT_KIND_IMAGE, ELEMENT_KIND_NATIVE_HOST, ELEMENT_KIND_TEXT,
    ELEMENT_KIND_VIDEO,
};
use ravia_frame::abi_m4b::ELEMENT_KIND_ICON;
use ravia_frame::abi_m5a::ELEMENT_KIND_RICH_TEXT;
use ravia_frame::abi_m5a2::GradientSpec;
use ravia_frame::abi_m5b1::{
    CANVAS_OP_PATH, CANVAS_OP_POLYLINE, CANVAS_OP_TEXT, ELEMENT_KIND_CANVAS,
};
use ravia_geometry::snap::PhysicalRect;
use ravia_paint::transform::Transform2D;

const FNV_OFFSET: u64 = 0xcbf2_9ce4_8422_2325;
const FNV_PRIME: u64 = 0x0100_0000_01b3;

#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
pub fn hash_node_state(
    packet: &ValidatedFramePacket<'_>,
    idx: usize,
    node: &ElementNode,
    layout_box: &LayoutBox,
    local_phys: PhysicalRect,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    effective_opacity: f32,
    effective_rtl: bool,
    overlay_pass: bool,
) -> u64 {
    let mut h = FNV_OFFSET;
    h = fnv_u32(h, idx as u32);
    h = fnv_u8(h, node.kind);
    h = fnv_u8(h, u8::from(effective_rtl));
    h = fnv_u8(h, u8::from(overlay_pass));
    h = fnv_f32(h, effective_opacity);
    h = fnv_f32(h, transform.a);
    h = fnv_f32(h, transform.b);
    h = fnv_f32(h, transform.c);
    h = fnv_f32(h, transform.d);
    h = fnv_f32(h, transform.tx);
    h = fnv_f32(h, transform.ty);
    for v in clip_rect_px {
        h = fnv_f32(h, v);
    }
    h = fnv_f32(h, layout_box.x);
    h = fnv_f32(h, layout_box.y);
    h = fnv_f32(h, layout_box.width);
    h = fnv_f32(h, layout_box.height);
    h = fnv_f32(h, local_phys.x);
    h = fnv_f32(h, local_phys.y);
    h = fnv_f32(h, local_phys.width);
    h = fnv_f32(h, local_phys.height);

    // Paint-affecting Style fields.
    let s = &node.style;
    h = fnv_u32(h, s.flags);
    h = fnv_u8(h, s.overflow);
    h = fnv_u8(h, s.overflow_y);
    h = fnv_u8(h, s.image_fit());
    h = fnv_color(h, s.background);
    h = fnv_color(h, s.border_color);
    h = fnv_color(h, s.shadow_color);
    h = fnv_color(h, s.text_color);
    h = fnv_f32(h, s.border_width);
    h = fnv_f32(h, s.border_radius.top_left);
    h = fnv_f32(h, s.border_radius.top_right);
    h = fnv_f32(h, s.border_radius.bottom_right);
    h = fnv_f32(h, s.border_radius.bottom_left);
    h = fnv_f32(h, s.padding.top);
    h = fnv_f32(h, s.padding.right);
    h = fnv_f32(h, s.padding.bottom);
    h = fnv_f32(h, s.padding.left);
    h = fnv_f32(h, s.shadow_offset_x);
    h = fnv_f32(h, s.shadow_offset_y);
    h = fnv_f32(h, s.shadow_blur);
    h = fnv_f32(h, s.shadow_spread);
    h = fnv_f32(h, s.font_size);
    h = fnv_f32(h, s.line_height);
    h = fnv_u16(h, s.font_weight);

    // Kind-specific payload stored in `text_utf8_offset` / `text_utf8_length` (never hash
    // raw arena byte offsets for text/icon UTF-8 slices so typing in an earlier `<TextInput>`
    // does not spuriously dirty downstream `<Text>` nodes whose arena offset shifted).
    match node.kind {
        ELEMENT_KIND_TEXT | ELEMENT_KIND_RICH_TEXT => {
            h = fnv_u32(h, node.text_utf8_length);
            if node.text_utf8_length > 0 {
                h = fnv_bytes(h, packet.node_text(node).as_bytes());
            }
        }
        ELEMENT_KIND_ICON => {
            if node.text_utf8_length > 0 {
                h = fnv_u8(h, 1);
                h = fnv_u32(h, node.text_utf8_length);
                h = fnv_bytes(h, packet.node_text(node).as_bytes());
            } else {
                h = fnv_u8(h, 0);
                h = fnv_u32(h, node.text_utf8_offset);
            }
        }
        ELEMENT_KIND_IMAGE
        | ELEMENT_KIND_GPU_VIEWPORT
        | ELEMENT_KIND_VIDEO
        | ELEMENT_KIND_NATIVE_HOST => {
            h = fnv_u32(h, node.text_utf8_offset);
            h = fnv_u32(h, node.text_utf8_length);
        }
        _ => {}
    }

    // Side-table: `NodeLayoutExt`.
    if let Some(le) = packet.node_layout_ext(idx) {
        h = fnv_u8(h, 1);
        h = fnv_u32(h, le.flags);
        h = fnv_u16(h, le.border_top_px16);
        h = fnv_u16(h, le.border_right_px16);
        h = fnv_u16(h, le.border_bottom_px16);
        h = fnv_u16(h, le.border_left_px16);
    } else {
        h = fnv_u8(h, 0);
    }

    // Side-table: `NodeExt` + `RichTextSpan` slice.
    if let Some(ext) = packet.node_ext(idx) {
        h = fnv_u8(h, 1);
        h = fnv_u16(h, ext.font_family_id);
        h = fnv_u16(h, ext.flags);
        h = fnv_f32(h, ext.letter_spacing_px);
        h = fnv_f32(h, ext.custom_aspect_ratio);
        let spans = packet.rich_spans_for(ext);
        h = fnv_u32(h, spans.len() as u32);
        for sp in spans {
            h = fnv_u32(h, sp.byte_start);
            h = fnv_u32(h, sp.byte_length);
            h = fnv_color(h, sp.color);
            h = fnv_f32(h, sp.font_size);
            h = fnv_u16(h, sp.font_weight);
            h = fnv_u16(h, sp.font_family_id);
            h = fnv_u16(h, sp.flags);
            h = fnv_f32(h, sp.letter_spacing_px);
        }
    } else {
        h = fnv_u8(h, 0);
    }

    // Side-table: `ImageCrop` & placeholder crossfade.
    if let Some(crop) = packet.node_image_crop(idx) {
        h = fnv_u8(h, 1);
        h = fnv_u32(h, crop.flags);
        h = fnv_f32(h, crop.focal_x);
        h = fnv_f32(h, crop.focal_y);
        h = fnv_f32(h, crop.zoom);
        h = fnv_f32(h, crop.src_x);
        h = fnv_f32(h, crop.src_y);
        h = fnv_f32(h, crop.src_w);
        h = fnv_f32(h, crop.src_h);
    } else {
        h = fnv_u8(h, 0);
    }
    let (ph, cf_alpha, is_synth) = packet.node_image_crossfade(idx);
    h = fnv_u32(h, ph.id);
    h = fnv_u32(h, ph.generation);
    h = fnv_u8(h, u8::from(is_synth));
    if let Some(a) = cf_alpha {
        h = fnv_u8(h, 1);
        h = fnv_f32(h, a);
    } else {
        h = fnv_u8(h, 0);
    }

    // Side-table: `GradientSpec`.
    if let Some(grad) = packet.node_gradient(idx) {
        h = fnv_u8(h, 1);
        h = hash_gradient(h, grad);
    } else {
        h = fnv_u8(h, 0);
    }

    // Side-table: `NodeEffectExt` + `ExtraShadows` + `InnerShadows` + `GpuFxDescriptor`.
    if let Some(fx) = packet.node_effect(idx) {
        h = fnv_u8(h, 1);
        h = fnv_u16(h, fx.flags);
        h = fnv_f32(h, fx.backdrop_blur_px);
        h = fnv_f32(h, fx.backdrop_saturation);
        h = fnv_color(h, fx.backdrop_fallback_color);
        let extra_shadows = packet.extra_shadows_for(fx);
        h = fnv_u32(h, extra_shadows.len() as u32);
        for sh in extra_shadows {
            h = fnv_f32(h, sh.offset_x);
            h = fnv_f32(h, sh.offset_y);
            h = fnv_f32(h, sh.blur_px);
            h = fnv_f32(h, sh.spread_px);
            h = fnv_color(h, sh.color);
        }
        let inner_shadows = packet.inner_shadows_for(fx);
        h = fnv_u32(h, inner_shadows.len() as u32);
        for is in inner_shadows {
            h = fnv_f32(h, is.offset_x);
            h = fnv_f32(h, is.offset_y);
            h = fnv_f32(h, is.blur_px);
            h = fnv_f32(h, is.spread_px);
            h = fnv_color(h, is.color);
        }
        let fx_descs = packet.fx_descriptors_for(fx);
        h = fnv_u32(h, fx_descs.len() as u32);
        for d in fx_descs {
            h = fnv_u8(h, d.kind);
            h = fnv_u8(h, d.layer_mode);
            h = fnv_u16(h, d.flags);
            h = fnv_f32(h, d.intensity);
            h = fnv_color(h, d.color0);
            h = fnv_color(h, d.color1);
            h = fnv_color(h, d.color2);
            h = fnv_color(h, d.color3);
        }
    } else {
        h = fnv_u8(h, 0);
    }

    // Side-table: `<SelectionArea>` highlights targeting this node.
    let target_idx = idx as u32;
    let mut sel_count = 0_u32;
    for hl in packet.selection_highlights {
        if hl.target_node_index == target_idx {
            sel_count = sel_count.saturating_add(1);
            h = fnv_u32(h, hl.start_byte);
            h = fnv_u32(h, hl.end_byte);
            h = fnv_color(h, hl.color);
        }
    }
    h = fnv_u32(h, sel_count);

    // Side-table: Material tap-ripples targeting this node.
    let mut ripple_count = 0_u32;
    for r in packet.ripples {
        if r.target_node_index == target_idx {
            ripple_count = ripple_count.saturating_add(1);
            h = fnv_f32(h, r.origin_u);
            h = fnv_f32(h, r.origin_v);
            h = fnv_f32(h, r.radius_pt);
            h = fnv_f32(h, r.softness_pt);
            h = fnv_f32(h, r.alpha);
            h = fnv_color(h, r.color);
        }
    }
    h = fnv_u32(h, ripple_count);

    // Side-table: `<Canvas>` commands + referenced points + text bytes + gradients.
    if node.kind == ELEMENT_KIND_CANVAS {
        let cmds = packet.node_canvas_commands(idx);
        h = fnv_u32(h, cmds.len() as u32);
        for cmd in cmds {
            h = fnv_u8(h, cmd.op);
            h = fnv_u8(h, cmd.flags);
            h = fnv_u16(h, cmd.aux);
            h = fnv_color(h, cmd.color);
            h = fnv_color(h, cmd.stroke_color);
            for p in cmd.params {
                h = fnv_f32(h, p);
            }
            if cmd.op == CANVAS_OP_POLYLINE || cmd.op == CANVAS_OP_PATH {
                h = fnv_u32(h, cmd.u1);
                let start = cmd.u0 as usize;
                let end = start.saturating_add(cmd.u1 as usize);
                if let Some(pts) = packet.canvas_points.get(start..end) {
                    for pt in pts {
                        h = fnv_f32(h, pt.x);
                        h = fnv_f32(h, pt.y);
                    }
                }
            } else if cmd.op == CANVAS_OP_TEXT {
                h = fnv_u32(h, cmd.u1);
                let start = cmd.u0 as usize;
                let end = start.saturating_add(cmd.u1 as usize);
                if let Some(bytes) = packet.utf8_bytes.get(start..end) {
                    h = fnv_bytes(h, bytes);
                }
            } else {
                h = fnv_u32(h, cmd.u0);
                h = fnv_u32(h, cmd.u1);
            }
            let fg = cmd.fill_gradient_index();
            if fg > 0 {
                if let Some(g) = packet.gradients.get(fg - 1) {
                    h = hash_gradient(h, g);
                }
            }
            if cmd.op == CANVAS_OP_PATH {
                let sg = cmd.path_stroke_gradient_index();
                if sg > 0 {
                    if let Some(g) = packet.gradients.get(sg - 1) {
                        h = hash_gradient(h, g);
                    }
                }
            }
        }
    }

    h
}

pub fn hash_theme(palette: &ThemePalette) -> u64 {
    let mut h = FNV_OFFSET;
    for color in &palette.colors {
        for ch in color {
            h = fnv_f32(h, *ch);
        }
    }
    h
}

fn hash_gradient(mut h: u64, g: &GradientSpec) -> u64 {
    h = fnv_u8(h, g.kind);
    h = fnv_u8(h, g.stop_count);
    h = fnv_f32(h, g.param0);
    h = fnv_f32(h, g.param1);
    h = fnv_f32(h, g.param2);
    h = fnv_f32(h, g.param3);
    h = fnv_color(h, g.stop0);
    h = fnv_color(h, g.stop1);
    h = fnv_color(h, g.stop2);
    for p in g.stop_positions() {
        h = fnv_f32(h, p);
    }
    h
}

#[inline]
const fn fnv_u8(h: u64, b: u8) -> u64 {
    (h ^ (b as u64)).wrapping_mul(FNV_PRIME)
}

#[inline]
const fn fnv_u16(h: u64, v: u16) -> u64 {
    let b = v.to_le_bytes();
    fnv_u8(fnv_u8(h, b[0]), b[1])
}

#[inline]
const fn fnv_u32(h: u64, v: u32) -> u64 {
    let b = v.to_le_bytes();
    fnv_u8(fnv_u8(fnv_u8(fnv_u8(h, b[0]), b[1]), b[2]), b[3])
}

#[inline]
const fn fnv_f32(h: u64, v: f32) -> u64 {
    fnv_u32(h, v.to_bits())
}

#[inline]
const fn fnv_color(h: u64, c: ColorToken) -> u64 {
    fnv_u32(fnv_u16(h, c.palette_index), c.literal_rgba8)
}

#[inline]
fn fnv_bytes(mut h: u64, bytes: &[u8]) -> u64 {
    for &b in bytes {
        h = fnv_u8(h, b);
    }
    h
}
