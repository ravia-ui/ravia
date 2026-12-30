//! Renderer-neutral 2D affine transforms, paint-preparation math, and `tiny-skia` vector path
//! decoding shared identically by `ravia_gpu` and `ravia_software`.
//!
//! Depends strictly on `ravia_frame`, `ravia_geometry`, and `tiny-skia` — zero typography,
//! image codec, GPU (`wgpu`), software renderer, or façade dependencies.

#![forbid(unsafe_code)]

pub mod paint_common;
pub mod transform;

#[cfg(test)]
mod tests;

pub use paint_common::{
    build_tiny_skia_path, compute_content_clip, compute_fitted_image_rect_and_uv,
    compute_inner_radii_per_side, compute_media_box, compute_visible_text_content_box,
    finite_non_neg, has_any_border, has_asymmetric_borders, is_node_hero_overlay,
    resolve_color_token, resolve_degraded_backdrop_background, resolve_degraded_fx_fill,
    resolve_logical_borders, resolve_node_borders_px, ContextImageKey, SURFACE_FALLBACK_TOKEN,
    THEME_COLOR_ID_SURFACE,
};
pub use transform::{
    aabb_intersects_clip, map_layout_box_for_gpu, node_visual_effect, pack_opacity_and_affine_slot,
    pack_opacity_and_rotation, pack_opacity_with_transform_bits, Transform2D,
    PACKED_FX_AFFINE_FLAG,
};
