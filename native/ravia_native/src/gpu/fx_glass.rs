//! Extracted `M6c` / `M13` Dual-Kawase + Liquid/Fluted Glass uniform parameters,
//! `O(1)` CPU `ColorToken` resolution (honoring `THEME_ALPHA_SCALE_FLAG`), and Kawase octave math.

use std::mem::size_of;

use super::blur_pool::KAWASE_PYRAMID_LEVELS;
use crate::abi::{
    ColorToken, ThemePalette, LITERAL_PALETTE_SENTINEL, THEME_ALPHA_SCALE_FLAG, THEME_SLOT_COUNT,
};

/// Maximum dynamic uniform slots per frame (`16` blur passes × `~12` sub-passes + headroom).
pub(super) const MAX_BLUR_UNIFORM_SLOTS: usize = 256;

/// Uniform payload uploaded per blur/glass composite pass into the `256 B`-aligned dynamic uniform
/// slab (`176 B <= 256 B`, incurring `0 B` extra slab VRAM).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, bytemuck::Pod, bytemuck::Zeroable)]
pub(super) struct BlurPassParams {
    pub texel_and_offset: [f32; 4],
    pub rect_px: [f32; 4],
    pub radii_px: [f32; 4],
    pub clip_rect_px: [f32; 4],
    pub inv_affine: [f32; 4],
    pub fx_params: [f32; 4],
    pub vp_and_clip: [f32; 4],
    pub glass_meta: [f32; 4],
    pub glass_params: [f32; 4],
    pub glass_rim_color: [f32; 4],
    pub glass_extra: [f32; 4],
}

const _: () = {
    assert!(size_of::<BlurPassParams>() == 176);
    assert!(size_of::<BlurPassParams>() <= 256);
};

/// Optional Liquid or Fluted Glass metadata attached to a [`BackdropBlurDesc`].
#[derive(Copy, Clone, Debug)]
pub(super) struct BackdropGlassDesc {
    /// `0` = none, `1` = Liquid Glass, `2` = Fluted Glass.
    pub kind: u8,
    /// Feature bitflags (`FX_FLAG_*`).
    pub flags: u16,
    /// Master effect intensity (`[0.0, 4.0]`).
    pub intensity: f32,
    /// Kind-specific scalar parameters (bevel already scaled by `effect_scale` for Liquid Glass).
    pub params: [f32; 4],
    /// Film grain strength (`[0.0, 1.0]`, from `Seed` on Liquid Glass).
    pub grain_strength: f32,
    /// Deterministic noise seed.
    pub seed: f32,
    /// Effective DPI/effect scale for rim widths.
    pub dpi_scale: f32,
    /// Whether 8-bit anti-banding IGN dither is active.
    pub dither_enabled: bool,
    /// Theme-aware rim specular color token (resolved live against `current_theme` on redraw).
    pub rim_color: ColorToken,
}

impl Default for BackdropGlassDesc {
    fn default() -> Self {
        Self {
            kind: 0,
            flags: 0,
            intensity: 0.0,
            params: [0.0; 4],
            grain_strength: 0.0,
            seed: 0.0,
            dpi_scale: 1.0,
            dither_enabled: false,
            rim_color: ColorToken {
                palette_index: LITERAL_PALETTE_SENTINEL,
                reserved: 0,
                literal_rgba8: 0,
            },
        }
    }
}

/// Descriptor for a `BackdropFilter` blur + saturation + optional Liquid/Fluted Glass composite.
#[derive(Copy, Clone, Debug)]
pub(super) struct BackdropBlurDesc {
    pub rect_px: [f32; 4],
    pub radii_px: [f32; 4],
    pub clip_rect_px: [f32; 4],
    pub inv_affine: [f32; 4],
    pub blur_px: f32,
    pub saturation: f32,
    pub opacity: f32,
    pub aa_scale: f32,
    pub rclip_slot: u32,
    pub glass: BackdropGlassDesc,
}

/// Resolves a [`ColorToken`] to perceptual sRGB `[r, g, b, a]` on the CPU matching `primitives.wgsl`
/// (`resolve_color`), including [`THEME_ALPHA_SCALE_FLAG`] (`0x100`) modulation.
#[inline]
#[must_use]
pub(super) fn resolve_color_token_cpu(token: ColorToken, palette: &ThemePalette) -> [f32; 4] {
    let idx = usize::from(token.palette_index);
    if idx < THEME_SLOT_COUNT {
        let mut c = palette.colors[idx];
        if (token.literal_rgba8 & THEME_ALPHA_SCALE_FLAG) != 0 {
            let alpha_scale = ((token.literal_rgba8 & 0xFF) as f32) / 255.0;
            c[3] *= alpha_scale;
        }
        return c;
    }
    let packed = token.literal_rgba8;
    [
        (((packed >> 24) & 0xFF) as f32) / 255.0,
        (((packed >> 16) & 0xFF) as f32) / 255.0,
        (((packed >> 8) & 0xFF) as f32) / 255.0,
        ((packed & 0xFF) as f32) / 255.0,
    ]
}

/// Computes Dual-Kawase pyramid depth (`0..=4`) and tap radius offset for a physical blur sigma.
#[inline]
#[must_use]
pub(super) fn kawase_levels_and_offset(sigma_px: f32) -> (usize, f32) {
    let s = sigma_px.max(0.0);
    if s <= 0.01 {
        return (0, 0.0);
    }
    let levels = if s <= 4.0 {
        1
    } else if s <= 12.0 {
        2
    } else if s <= 32.0 {
        3
    } else {
        KAWASE_PYRAMID_LEVELS
    };
    let denom = f32::from(1u16 << levels);
    let offset = (s / denom).clamp(0.5, 4.0);
    (levels, offset)
}

/// Builds the dynamic [`BlurPassParams`] payload for `fs_backdrop_composite`, resolving the
/// optional glass rim [`ColorToken`] live against `current_theme` for `O(1)` theme switches.
#[must_use]
pub(super) fn build_backdrop_composite_params(
    desc: &BackdropBlurDesc,
    width_px: u32,
    height_px: u32,
    current_theme: &ThemePalette,
    edr_max_rgb: f32,
) -> BlurPassParams {
    let g = &desc.glass;
    let rim_rgba = if g.kind != 0 {
        resolve_color_token_cpu(g.rim_color, current_theme)
    } else {
        [0.0; 4]
    };
    BlurPassParams {
        texel_and_offset: [0.0; 4],
        rect_px: desc.rect_px,
        radii_px: desc.radii_px,
        clip_rect_px: desc.clip_rect_px,
        inv_affine: desc.inv_affine,
        fx_params: [
            desc.saturation,
            desc.opacity,
            desc.aa_scale,
            width_px as f32,
        ],
        vp_and_clip: [height_px as f32, desc.rclip_slot as f32, 0.0, 0.0],
        glass_meta: [
            f32::from(g.kind),
            f32::from(g.flags),
            g.intensity,
            g.grain_strength,
        ],
        glass_params: g.params,
        glass_rim_color: rim_rgba,
        glass_extra: [
            g.dpi_scale.max(0.5),
            if g.dither_enabled { 1.0 } else { 0.0 },
            g.seed,
            edr_max_rgb.max(1.0),
        ],
    }
}
