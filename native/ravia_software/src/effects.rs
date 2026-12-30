//! CPU outer shadows, simplified inset `InnerShadow` rims, Material tap-ripples, and
//! unconditional static M13 FX fallbacks (zero animation ticks, zero extra render targets).

use ravia_frame::abi::{
    ColorToken, ThemePalette, ValidatedFramePacket, LITERAL_PALETTE_SENTINEL,
    THEME_ALPHA_SCALE_FLAG,
};
use ravia_frame::abi_m13::{
    FX_FLAG_THEME_AWARE_FALLBACK, FX_KIND_FLUTED_GLASS, FX_KIND_LIQUID_GLASS, FX_LAYER_BACKDROP,
    FX_LAYER_FILL,
};
use ravia_frame::abi_m6c::FRAME_FLAG_HIGH_CONTRAST;
use ravia_paint::paint_common::{
    compute_inner_radii_per_side, finite_non_neg, resolve_degraded_backdrop_background,
    resolve_degraded_fx_fill,
};
use ravia_paint::transform::Transform2D;

use super::clip_mask::ClipMaskPool;
use super::raster::{
    build_rounded_rect_path, draw_simplified_shadow, push_elliptical_rounded_rect,
    resolve_color_rgba8, solid_paint, to_skia_transform, transformed_rect_aabb,
};

/// Paints inline and `ExtraShadows` outer shadows for `idx` using simplified zero-blur CPU rects.
#[allow(clippy::too_many_arguments)]
pub fn paint_node_shadows(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    packet: &ValidatedFramePacket<'_>,
    idx: usize,
    local_rect: [f32; 4],
    local_radii: [f32; 4],
    scale: f32,
    effective_opacity: f32,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    palette: &ThemePalette,
) -> u32 {
    let mut drawn = 0_u32;
    let style = &packet.nodes[idx].style;
    let ox = finite_or_zero(style.shadow_offset_x);
    let oy = finite_or_zero(style.shadow_offset_y);
    let blur = finite_non_neg(style.shadow_blur);
    let spread = finite_or_zero(style.shadow_spread);
    if (blur > 0.0 || spread.abs() > 0.0 || ox.abs() > 0.0 || oy.abs() > 0.0)
        && style.shadow_color.is_visible()
    {
        let rgba = resolve_color_rgba8(style.shadow_color, palette, effective_opacity);
        drawn += draw_simplified_shadow(
            pixmap,
            clips,
            local_rect,
            local_radii,
            [ox * scale, oy * scale],
            blur * scale,
            spread * scale,
            rgba,
            clip_rect_px,
            transform,
        );
    }

    if let Some(fx) = packet.node_effect(idx) {
        for sh in packet.extra_shadows_for(fx) {
            let horiz = finite_or_zero(sh.offset_x);
            let vert = finite_or_zero(sh.offset_y);
            let extra_blur = finite_non_neg(sh.blur_px);
            let extra_spread = finite_or_zero(sh.spread_px);
            if (extra_blur > 0.0
                || extra_spread.abs() > 0.0
                || horiz.abs() > 0.0
                || vert.abs() > 0.0)
                && sh.color.is_visible()
            {
                let rgba = resolve_color_rgba8(sh.color, palette, effective_opacity);
                drawn += draw_simplified_shadow(
                    pixmap,
                    clips,
                    local_rect,
                    local_radii,
                    [horiz * scale, vert * scale],
                    extra_blur * scale,
                    extra_spread * scale,
                    rgba,
                    clip_rect_px,
                    transform,
                );
            }
        }
    }
    drawn
}

/// Paints rounded-box-clipped circular Material tap-ripples (`packet.ripples`) targeting `idx`,
/// matching `gpu/emit_m4b.rs:17-86`.
#[allow(clippy::too_many_arguments)]
pub fn paint_node_ripples(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    packet: &ValidatedFramePacket<'_>,
    idx: usize,
    local_rect: [f32; 4],
    local_radii: [f32; 4],
    scale: f32,
    effective_opacity: f32,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    palette: &ThemePalette,
) -> u32 {
    if packet.ripples.is_empty() || local_rect[2] <= 0.0 || local_rect[3] <= 0.0 {
        return 0;
    }
    let target_idx = idx as u32;
    let has_any = packet
        .ripples
        .iter()
        .any(|r| r.target_node_index == target_idx && r.color.is_visible());
    if !has_any {
        return 0;
    }
    let Some(box_path) = build_rounded_rect_path(local_rect, local_radii) else {
        return 0;
    };
    let box_aabb = transformed_rect_aabb(local_rect, transform);
    let pm_w = pixmap.width();
    let pm_h = pixmap.height();
    let Some(box_mask) =
        clips.build_shape_clip_mask(&box_path, transform, box_aabb, clip_rect_px, pm_w, pm_h)
    else {
        return 0;
    };
    let skia_xform = to_skia_transform(transform);
    let mut drawn = 0_u32;

    for ripple in packet.ripples {
        if ripple.target_node_index != target_idx || !ripple.color.is_visible() {
            continue;
        }
        let alpha = if ripple.alpha.is_finite() {
            ripple.alpha.clamp(0.0, 1.0)
        } else {
            0.0
        };
        let combined_opacity = alpha * effective_opacity;
        if combined_opacity <= 0.001 {
            continue;
        }
        let radius_px = finite_non_neg(ripple.radius_pt) * scale;
        if radius_px <= 0.0 {
            continue;
        }
        let u = if ripple.origin_u.is_finite() {
            ripple.origin_u.clamp(0.0, 1.0)
        } else {
            0.5
        };
        let v = if ripple.origin_v.is_finite() {
            ripple.origin_v.clamp(0.0, 1.0)
        } else {
            0.5
        };
        let cx = u.mul_add(local_rect[2], local_rect[0]);
        let cy = v.mul_add(local_rect[3], local_rect[1]);
        let Some(circle) = tiny_skia::PathBuilder::from_circle(cx, cy, radius_px) else {
            continue;
        };
        let rgba = resolve_color_rgba8(ripple.color, palette, combined_opacity);
        if rgba[3] == 0 {
            continue;
        }
        pixmap.fill_path(
            &circle,
            &solid_paint(rgba),
            tiny_skia::FillRule::Winding,
            skia_xform,
            Some(box_mask),
        );
        drawn += 1;
    }
    drawn
}

/// Paints simplified zero-blur inset rounded-rect shadow rims clipped to the border-inset inner
/// box for `packet.inner_shadows_for(fx)` (`0` extra buffers, `0` animation ticks).
#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
pub fn paint_node_inner_shadows(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    packet: &ValidatedFramePacket<'_>,
    idx: usize,
    local_rect: [f32; 4],
    local_radii: [f32; 4],
    local_borders_px: [f32; 4],
    scale: f32,
    effective_opacity: f32,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    palette: &ThemePalette,
) -> u32 {
    let Some(fx) = packet.node_effect(idx) else {
        return 0;
    };
    let inners = packet.inner_shadows_for(fx);
    if inners.is_empty() {
        return 0;
    }

    let bt = local_borders_px[0].max(0.0);
    let br = local_borders_px[1].max(0.0);
    let bb = local_borders_px[2].max(0.0);
    let bl = local_borders_px[3].max(0.0);
    let inset_w = local_rect[2] - bl - br;
    let inset_h = local_rect[3] - bt - bb;
    if inset_w <= 0.5 || inset_h <= 0.5 {
        return 0;
    }
    let inset_rect = [local_rect[0] + bl, local_rect[1] + bt, inset_w, inset_h];
    let inset_radii = compute_inner_radii_per_side(local_radii, local_borders_px);
    let Some(inset_path) = build_rounded_rect_path(inset_rect, inset_radii) else {
        return 0;
    };
    let inset_aabb = transformed_rect_aabb(inset_rect, transform);
    let pm_w = pixmap.width();
    let pm_h = pixmap.height();
    let Some(inset_mask) =
        clips.build_shape_clip_mask(&inset_path, transform, inset_aabb, clip_rect_px, pm_w, pm_h)
    else {
        return 0;
    };
    let skia_xform = to_skia_transform(transform);
    let mut drawn = 0_u32;

    for sh in inners {
        let ox = finite_or_zero(sh.offset_x) * scale;
        let oy = finite_or_zero(sh.offset_y) * scale;
        let blur = finite_non_neg(sh.blur_px) * scale;
        let spread = finite_or_zero(sh.spread_px) * scale;
        let has_geom = blur > 0.0 || spread.abs() > 0.0 || ox.abs() > 0.0 || oy.abs() > 0.0;
        if !has_geom || !sh.color.is_visible() {
            continue;
        }
        let base_rgba = resolve_color_rgba8(sh.color, palette, effective_opacity);
        let blur_atten = 1.0 / blur.mul_add(0.04, 1.0);
        let alpha = (f32::from(base_rgba[3]) * blur_atten)
            .round()
            .clamp(0.0, 255.0) as u8;
        if alpha == 0 {
            continue;
        }
        let paint = solid_paint([base_rgba[0], base_rgba[1], base_rgba[2], alpha]);

        let contract = blur.mul_add(0.35, spread);
        let hole_w = inset_w - contract * 2.0;
        let hole_h = inset_h - contract * 2.0;
        if hole_w <= 0.5 || hole_h <= 0.5 {
            pixmap.fill_path(
                &inset_path,
                &paint,
                tiny_skia::FillRule::Winding,
                skia_xform,
                Some(inset_mask),
            );
            drawn += 1;
            continue;
        }

        let pad = ox.abs().max(oy.abs()) + contract.abs() + 4.0;
        let mut pb = tiny_skia::PathBuilder::new();
        if let Some(outer) = tiny_skia::Rect::from_xywh(
            inset_rect[0] - pad,
            inset_rect[1] - pad,
            inset_w + pad * 2.0,
            inset_h + pad * 2.0,
        ) {
            pb.push_rect(outer);
        }
        let hole_rect = [
            inset_rect[0] + ox + contract,
            inset_rect[1] + oy + contract,
            hole_w,
            hole_h,
        ];
        let hole_radii = [
            [(inset_radii[0] - contract).max(0.0); 2],
            [(inset_radii[1] - contract).max(0.0); 2],
            [(inset_radii[2] - contract).max(0.0); 2],
            [(inset_radii[3] - contract).max(0.0); 2],
        ];
        push_elliptical_rounded_rect(&mut pb, hole_rect, hole_radii);
        if let Some(rim) = pb.finish() {
            pixmap.fill_path(
                &rim,
                &paint,
                tiny_skia::FillRule::EvenOdd,
                skia_xform,
                Some(inset_mask),
            );
            drawn += 1;
        }
    }
    drawn
}

/// Unconditionally resolves M13 `BackdropBlur` / `LiquidGlass` / `FlutedGlass` fallback fill.
///
/// Runs regardless of `packet.effective_capabilities()`. Under [`FRAME_FLAG_HIGH_CONTRAST`],
/// boosts degraded translucent backdrop fallback alpha to `255` opaque for legibility.
#[must_use]
pub fn resolve_unconditional_backdrop_fallback(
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
    let mut resolved = resolve_degraded_backdrop_background(
        fx,
        packet.nodes[node_index].style.background,
        use_surface_fallback,
    );
    if !resolved.is_visible() {
        return None;
    }
    if (packet.frame_flags & FRAME_FLAG_HIGH_CONTRAST) != 0 {
        resolved = force_token_opaque(resolved);
    }
    Some(resolved)
}

/// Unconditionally resolves M13 `FX_LAYER_FILL` (`MeshGradient`, procedural FX) fallback fill
/// (`color0` / `ThemeColorId::Surface`) matching `gpu/emit_m13.rs:372-391`.
#[must_use]
pub fn resolve_unconditional_fx_fill_fallback(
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

#[inline]
const fn force_token_opaque(token: ColorToken) -> ColorToken {
    if token.palette_index == LITERAL_PALETTE_SENTINEL {
        ColorToken {
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: (token.literal_rgba8 & 0xFFFF_FF00) | 0xFF,
        }
    } else if (token.literal_rgba8 & THEME_ALPHA_SCALE_FLAG) != 0 {
        ColorToken {
            palette_index: token.palette_index,
            reserved: 0,
            literal_rgba8: THEME_ALPHA_SCALE_FLAG | 0xFF,
        }
    } else {
        token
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
