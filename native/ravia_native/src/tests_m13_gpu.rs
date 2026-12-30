//! Headless Metal / WebGPU integration tests for Wave 6A (`M13a.1` / Slice `A6a`):
//! - `FX2`: Liquid Glass & Fluted Glass SDF refraction + 2×2 `BackdropBlur × LiquidGlass` matrix
//! - `FX3`: Analytic Gaussian `InnerShadow`, 5 Tier-1 Core FX, all 13 Tier-2 Procedural FX,
//!   `ReducedMotion` freeze, and lazy zero-cost pipeline instantiation
//! - `FX4`: Scoped 2.5D SDF `<LightScene>` floor shadows, specular rims, alpha preservation
//! - Pre-Wave-6 review #5: Translucent `ELEMENT_KIND_NATIVE_HOST` tint over punched hole
//! - `FX6`: `<GpuViewport>` WGSL Compute dispatch + validation + bind-group cache invalidation
//! - `FX6`: Opt-in Apple Metal EDR (`Rgba16Float`) format selection + unclamped HDR `> 1.0` readback

#![allow(clippy::too_many_lines)]

use std::ptr;

use crate::abi::{
    validate_frame_packet, ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode,
    FramePacket, LayoutBox, RaviaRenderStats, RaviaStatus, Style, ThemePalette,
    ELEMENT_KIND_CONTAINER, ELEMENT_KIND_GPU_VIEWPORT, ELEMENT_KIND_NATIVE_HOST,
    LITERAL_PALETTE_SENTINEL, NONE_INDEX, STYLE_FLAG_DISPLAY_NONE, STYLE_FLAG_OVERLAY_PORTAL,
    SURFACE_FLAG_ENABLE_EDR,
};
use crate::abi_m13::{
    GpuFxDescriptor, InnerShadow, LightOccluder, LightSceneDesc, LightSource,
    FRAME_FLAG_CAPABILITY_MASK_VALID, FRAME_FLAG_LOW_POWER_MODE, FX_FLAG_CHROMATIC_DISPERSION,
    FX_FLAG_DITHER, FX_FLAG_FRESNEL_RIM, FX_FLAG_THEME_AWARE_FALLBACK, FX_FLAG_TIME_ANIMATED,
    FX_KIND_AURORA, FX_KIND_BORDER_BEAM, FX_KIND_DITHER_GRAIN, FX_KIND_ELECTRIC, FX_KIND_FIRE,
    FX_KIND_FLUTED_GLASS, FX_KIND_HALFTONE, FX_KIND_LIQUID_GLASS, FX_KIND_LIQUID_METAL,
    FX_KIND_MESH_GRADIENT, FX_KIND_METABALLS, FX_KIND_NEON_HEAT_GLOW, FX_KIND_PLASTIC,
    FX_KIND_PULSES, FX_KIND_RING_GLOW, FX_KIND_SHIMMER, FX_KIND_SPARKLES, FX_KIND_SWIRL,
    FX_KIND_VORONOI, FX_KIND_WAVES, FX_LAYER_BACKDROP, FX_LAYER_FILL, FX_LAYER_OVERLAY,
    LIGHT_KIND_DIRECTIONAL, LIGHT_KIND_POINT, LIGHT_KIND_SPOT,
    LIGHT_SCENE_FLAG_AUTO_COLLECT_OCCLUDERS, LIGHT_SCENE_FLAG_CLIP_TO_SCENE_BOUNDS,
    LIGHT_SCENE_FLAG_ENABLE_SHADOWS, LIGHT_SCENE_FLAG_ENABLE_SPECULAR,
    LIGHT_SOURCE_FLAG_CASTS_SHADOWS, LIGHT_SOURCE_FLAG_SCENE_LOCAL_COORDS, RENDER_CAP_ALL_GPU,
    RENDER_CAP_BACKDROP_BLUR, RENDER_CAP_EXTENDED_DYNAMIC_RANGE, RENDER_CAP_LIQUID_GLASS,
    RENDER_CAP_PROCEDURAL_FX, RENDER_CAP_SDF_LIGHTING,
};
use crate::abi_m6c::{
    NodeEffectExt, FRAME_FLAG_REDUCED_MOTION, FRAME_FLAG_REDUCED_TRANSPARENCY,
    NODE_EFFECT_FLAG_BACKDROP_ACTIVE, NODE_EFFECT_FLAG_HERO_OVERLAY,
};
use crate::abi_viewport::{
    RaviaGpuBufferHandle, RaviaGpuComputeDispatchCmd, RaviaGpuComputePipelineDesc, RaviaGpuDrawCmd,
    RaviaGpuPipelineDesc, RaviaVertexAttrDesc, RaviaViewportOptions, RaviaViewportPassDesc,
    BLEND_MODE_PREMULTIPLIED_ALPHA, CULL_MODE_NONE, DEPTH_LOAD_OP_NONE, DEPTH_MODE_NONE,
    GPU_BUFFER_USAGE_STORAGE, GPU_BUFFER_USAGE_VERTEX, LOAD_OP_CLEAR, TOPOLOGY_TRIANGLE_LIST,
    VERTEX_FORMAT_FLOAT32X2, VERTEX_FORMAT_FLOAT32X4,
};
use crate::abi_visual::{VisualEffect, STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT};
use crate::ffi_viewport_compute::{
    ravia_headless_viewport_create_compute_pipeline,
    ravia_headless_viewport_destroy_compute_pipeline, ravia_headless_viewport_dispatch_compute,
    ravia_headless_viewport_supports_compute, ravia_surface_is_edr_active,
    ravia_surface_viewport_create_compute_pipeline,
    ravia_surface_viewport_destroy_compute_pipeline, ravia_surface_viewport_dispatch_compute,
    ravia_surface_viewport_supports_compute,
};
use crate::gpu::{select_surface_format_for_flags, RaviaHeadless};
use crate::layout::RaviaContext;

fn default_style() -> Style {
    Style {
        direction: 0,
        justify_content: 0,
        align_items: 0,
        flex_wrap: 0,
        position: 0,
        overflow: 0,
        font_weight: 400,
        width: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        height: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        min_width: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        min_height: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        max_width: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        max_height: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        padding: Edges {
            top: 0.0,
            right: 0.0,
            bottom: 0.0,
            left: 0.0,
        },
        margin: Edges {
            top: 0.0,
            right: 0.0,
            bottom: 0.0,
            left: 0.0,
        },
        inset: Edges {
            top: f32::NAN,
            right: f32::NAN,
            bottom: f32::NAN,
            left: f32::NAN,
        },
        flex_grow: 0.0,
        flex_shrink: 1.0,
        flex_basis: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        gap_row: 0.0,
        gap_column: 0.0,
        border_radius: Corners {
            top_left: 0.0,
            top_right: 0.0,
            bottom_right: 0.0,
            bottom_left: 0.0,
        },
        border_width: 0.0,
        font_size: 16.0,
        line_height: 0.0,
        flags: 0,
        background: literal_color(0),
        border_color: literal_color(0),
        text_color: literal_color(0),
        shadow_offset_x: 0.0,
        shadow_offset_y: 0.0,
        shadow_blur: 0.0,
        shadow_spread: 0.0,
        shadow_color: literal_color(0),
        overflow_y: 0,
        overlay_placement: 0,
        overlay_offset_px: 0,
    }
}

const fn px(v: f32) -> Dimension {
    Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: v,
    }
}

const fn literal_color(rgba: u32) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: rgba,
    }
}

fn make_node(kind: u8, style: Style) -> ElementNode {
    ElementNode {
        kind,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: NONE_INDEX,
        next_sibling_index: NONE_INDEX,
        child_count: 0,
        text_utf8_offset: 0,
        text_utf8_length: 0,
        component_id: 1,
        stable_key: 1,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        overlay_anchor_index: NONE_INDEX,
        style,
    }
}

#[derive(Default)]
struct M13PacketBuffers {
    nodes: Vec<ElementNode>,
    boxes: Vec<LayoutBox>,
    visual_effects: Vec<VisualEffect>,
    node_effect_indices: Vec<u16>,
    node_effects: Vec<NodeEffectExt>,
    fx_descriptors: Vec<GpuFxDescriptor>,
    inner_shadows: Vec<InnerShadow>,
    light_scenes: Vec<LightSceneDesc>,
    light_sources: Vec<LightSource>,
    light_occluders: Vec<LightOccluder>,
    frame_flags: u32,
    capability_mask: u32,
}

impl M13PacketBuffers {
    fn new(width: f32, height: f32, bg: ColorToken) -> Self {
        let mut root_style = default_style();
        root_style.width = px(width);
        root_style.height = px(height);
        root_style.background = bg;
        Self {
            nodes: vec![make_node(ELEMENT_KIND_CONTAINER, root_style)],
            boxes: vec![LayoutBox::default()],
            node_effect_indices: vec![0],
            capability_mask: RENDER_CAP_ALL_GPU,
            frame_flags: FRAME_FLAG_CAPABILITY_MASK_VALID,
            ..Self::default()
        }
    }

    fn add_child(&mut self, parent: usize, node: ElementNode) -> usize {
        let idx = self.nodes.len();
        self.nodes.push(node);
        self.boxes.push(LayoutBox::default());
        self.node_effect_indices.push(0);
        self.nodes[parent].child_count += 1;
        if self.nodes[parent].first_child_index == NONE_INDEX {
            self.nodes[parent].first_child_index = idx as u32;
        } else {
            let mut sib = self.nodes[parent].first_child_index as usize;
            while self.nodes[sib].next_sibling_index != NONE_INDEX {
                sib = self.nodes[sib].next_sibling_index as usize;
            }
            self.nodes[sib].next_sibling_index = idx as u32;
        }
        idx
    }

    fn attach_effect(&mut self, node_idx: usize, ext: NodeEffectExt) {
        self.node_effects.push(ext);
        self.node_effect_indices[node_idx] = self.node_effects.len() as u16;
    }

    fn attach_visual_effect(&mut self, node_idx: usize, ve: VisualEffect) {
        self.visual_effects.push(ve);
        let one_based = self.visual_effects.len() as u32;
        self.nodes[node_idx].style.flags |= one_based << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    }

    fn render_with_stats(
        &mut self,
        headless: &mut RaviaHeadless,
        ctx: &mut RaviaContext,
        width: u32,
        height: u32,
    ) -> (Vec<u8>, RaviaRenderStats) {
        let mut out = vec![0u8; (width as usize) * (height as usize) * 4];
        let packet = self.build_packet(width as f32, height as f32);
        // SAFETY: All pointers in `packet` borrow live Vec allocations in `self`.
        let mut validated =
            unsafe { validate_frame_packet(&raw const packet) }.expect("valid packet");
        let stats = headless
            .render_rgba8(ctx.prepare_render(&mut validated).expect("prepare_render").into_gpu(), Some(&mut out))
            .expect("headless render");
        (out, stats)
    }

    fn render(
        &mut self,
        headless: &mut RaviaHeadless,
        ctx: &mut RaviaContext,
        width: u32,
        height: u32,
    ) -> Vec<u8> {
        self.render_with_stats(headless, ctx, width, height).0
    }

    fn build_packet(&mut self, width: f32, height: f32) -> FramePacket {
        FramePacket {
            nodes: self.nodes.as_ptr(),
            layout_boxes_out: self.boxes.as_mut_ptr(),
            visual_effects: if self.visual_effects.is_empty() {
                ptr::null()
            } else {
                self.visual_effects.as_ptr()
            },
            visual_effect_count: self.visual_effects.len() as u32,
            node_count: self.nodes.len() as u32,
            root_node_index: 0,
            logical_width: width,
            logical_height: height,
            dpi_scale: 1.0,
            frame_flags: self.frame_flags,
            os_text_scale: 1.0,
            node_effect_indices: if self.node_effects.is_empty() {
                ptr::null()
            } else {
                self.node_effect_indices.as_ptr()
            },
            node_effects: if self.node_effects.is_empty() {
                ptr::null()
            } else {
                self.node_effects.as_ptr()
            },
            node_effect_count: self.node_effects.len() as u32,
            fx_descriptors: if self.fx_descriptors.is_empty() {
                ptr::null()
            } else {
                self.fx_descriptors.as_ptr()
            },
            fx_descriptor_count: self.fx_descriptors.len() as u32,
            inner_shadows: if self.inner_shadows.is_empty() {
                ptr::null()
            } else {
                self.inner_shadows.as_ptr()
            },
            inner_shadow_count: self.inner_shadows.len() as u32,
            light_scenes: if self.light_scenes.is_empty() {
                ptr::null()
            } else {
                self.light_scenes.as_ptr()
            },
            light_scene_count: self.light_scenes.len() as u32,
            light_sources: if self.light_sources.is_empty() {
                ptr::null()
            } else {
                self.light_sources.as_ptr()
            },
            light_source_count: self.light_sources.len() as u32,
            light_occluders: if self.light_occluders.is_empty() {
                ptr::null()
            } else {
                self.light_occluders.as_ptr()
            },
            light_occluder_count: self.light_occluders.len() as u32,
            capability_mask: self.capability_mask,
            ..FramePacket::empty()
        }
    }
}

fn px_at(rgba: &[u8], width: u32, x: u32, y: u32) -> [u8; 4] {
    let i = ((y as usize) * (width as usize) + (x as usize)) * 4;
    [rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]]
}

#[test]
fn m13_lazy_pipelines_stay_unallocated_on_plain_frames() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless");
    let mut ctx = RaviaContext::new();
    let mut buf = M13PacketBuffers::new(64.0, 64.0, literal_color(0x1122_33FF));
    let rgba = buf.render(&mut headless, &mut ctx, 64, 64);
    assert_eq!(px_at(&rgba, 64, 32, 32), [0x11, 0x22, 0x33, 0xFF]);
    assert!(!headless.renderer().has_m13_fx_pipelines());
    assert!(!headless.renderer().has_m13_light_pipelines());
}

#[test]
fn m13_liquid_and_fluted_glass_and_capability_matrix() {
    let mut headless = RaviaHeadless::create(128, 128).expect("headless");
    let mut ctx = RaviaContext::new();
    headless.set_theme(&ThemePalette::default());

    let render_glass_case =
        |headless: &mut RaviaHeadless, ctx: &mut RaviaContext, kind: u8, caps: u32| -> Vec<u8> {
            let mut buf = M13PacketBuffers::new(128.0, 128.0, literal_color(0x1010_10FF));
            buf.capability_mask = caps;

            // High-contrast vertical stripe backdrop (left red, right blue).
            let mut left_s = default_style();
            left_s.position = 1; // Absolute
            left_s.inset = Edges {
                top: 0.0,
                right: f32::NAN,
                bottom: f32::NAN,
                left: 0.0,
            };
            left_s.width = px(64.0);
            left_s.height = px(128.0);
            left_s.background = literal_color(0xFF20_20FF);
            buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, left_s));

            let mut right_s = default_style();
            right_s.position = 1;
            right_s.inset = Edges {
                top: 0.0,
                right: f32::NAN,
                bottom: f32::NAN,
                left: 64.0,
            };
            right_s.width = px(64.0);
            right_s.height = px(128.0);
            right_s.background = literal_color(0x2060_FFFF);
            buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, right_s));

            // Glass lens centered over the seam.
            let mut glass_s = default_style();
            glass_s.position = 1;
            glass_s.inset = Edges {
                top: 24.0,
                right: f32::NAN,
                bottom: f32::NAN,
                left: 24.0,
            };
            glass_s.width = px(80.0);
            glass_s.height = px(80.0);
            glass_s.border_radius = Corners {
                top_left: 20.0,
                top_right: 20.0,
                bottom_right: 20.0,
                bottom_left: 20.0,
            };
            glass_s.background = literal_color(0xFFFF_FF18);
            let glass_idx = buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, glass_s));

            let desc = GpuFxDescriptor {
                kind,
                layer_mode: FX_LAYER_BACKDROP,
                flags: FX_FLAG_CHROMATIC_DISPERSION
                    | FX_FLAG_FRESNEL_RIM
                    | FX_FLAG_THEME_AWARE_FALLBACK,
                time_seconds: 0.0,
                seed: 0.0,
                intensity: 1.0,
                param0: if kind == FX_KIND_LIQUID_GLASS {
                    16.0
                } else {
                    18.0
                },
                param1: 0.6,
                param2: if kind == FX_KIND_LIQUID_GLASS {
                    0.35
                } else {
                    0.2
                },
                param3: 0.65,
                color0: literal_color(0xFFFF_FFAA),
                color1: literal_color(0),
                color2: literal_color(0),
                color3: literal_color(0),
            };
            buf.fx_descriptors.push(desc);
            buf.attach_effect(
                glass_idx,
                NodeEffectExt {
                    flags: NODE_EFFECT_FLAG_BACKDROP_ACTIVE,
                    backdrop_blur_px: 10.0,
                    backdrop_saturation: 1.15,
                    fx_descriptor_start: 0,
                    fx_descriptor_count: 1,
                    light_scene_index: 0,
                    ..NodeEffectExt::default()
                },
            );
            buf.render(headless, ctx, 128, 128)
        };

    let full_liquid = render_glass_case(
        &mut headless,
        &mut ctx,
        FX_KIND_LIQUID_GLASS,
        RENDER_CAP_BACKDROP_BLUR | RENDER_CAP_LIQUID_GLASS,
    );
    let blur_only = render_glass_case(
        &mut headless,
        &mut ctx,
        FX_KIND_LIQUID_GLASS,
        RENDER_CAP_BACKDROP_BLUR,
    );
    let sharp_liquid = render_glass_case(
        &mut headless,
        &mut ctx,
        FX_KIND_LIQUID_GLASS,
        RENDER_CAP_LIQUID_GLASS,
    );
    let disabled_both = render_glass_case(&mut headless, &mut ctx, FX_KIND_LIQUID_GLASS, 0);
    let fluted = render_glass_case(
        &mut headless,
        &mut ctx,
        FX_KIND_FLUTED_GLASS,
        RENDER_CAP_BACKDROP_BLUR | RENDER_CAP_LIQUID_GLASS,
    );

    assert_ne!(
        full_liquid, blur_only,
        "LiquidGlass must differ from plain BackdropBlur"
    );
    assert_ne!(
        sharp_liquid, disabled_both,
        "Sharp LiquidGlass (blur=0) must differ from disabled fallback"
    );
    assert_ne!(
        blur_only, disabled_both,
        "Plain BackdropBlur must differ from disabled fallback"
    );
    assert_ne!(
        fluted, blur_only,
        "FlutedGlass ribs must differ from plain BackdropBlur"
    );
    // Outside the glass lens remains crisp backdrop red/blue.
    assert_eq!(px_at(&full_liquid, 128, 8, 8), [0xFF, 0x20, 0x20, 0xFF]);
    assert_eq!(px_at(&full_liquid, 128, 120, 8), [0x20, 0x60, 0xFF, 0xFF]);
}

#[test]
fn m13_inner_shadow_darkens_interior_without_bleeding_outside() {
    let mut headless = RaviaHeadless::create(96, 96).expect("headless");
    let mut ctx = RaviaContext::new();
    let mut buf = M13PacketBuffers::new(96.0, 96.0, literal_color(0xEEEE_EEFF));

    let mut card = default_style();
    card.position = 1;
    card.inset = Edges {
        top: 20.0,
        right: f32::NAN,
        bottom: f32::NAN,
        left: 20.0,
    };
    card.width = px(56.0);
    card.height = px(56.0);
    card.border_radius = Corners {
        top_left: 10.0,
        top_right: 10.0,
        bottom_right: 10.0,
        bottom_left: 10.0,
    };
    card.background = literal_color(0xFFFF_FFFF);
    let card_idx = buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, card));

    buf.inner_shadows.push(InnerShadow {
        offset_x: 0.0,
        offset_y: 8.0,
        blur_px: 10.0,
        spread_px: 0.0,
        color: literal_color(0x0000_00CC),
    });
    buf.attach_effect(
        card_idx,
        NodeEffectExt {
            inner_shadow_count: 1,
            inner_shadow_start: 0,
            light_scene_index: 0,
            ..NodeEffectExt::default()
        },
    );

    let rgba = buf.render(&mut headless, &mut ctx, 96, 96);
    // Pixels outside the card must remain untouched background.
    assert_eq!(px_at(&rgba, 96, 48, 10), [0xEE, 0xEE, 0xEE, 0xFF]);
    assert_eq!(px_at(&rgba, 96, 10, 48), [0xEE, 0xEE, 0xEE, 0xFF]);
    // Interior top edge (offset_y > 0) must be noticeably darker than interior center.
    let top_inner = px_at(&rgba, 96, 48, 22);
    let center_inner = px_at(&rgba, 96, 48, 52);
    assert!(
        top_inner[0] + 40 < center_inner[0],
        "expected darkened top inner edge ({top_inner:?}) vs center ({center_inner:?})"
    );
}

#[test]
fn m13_all_core_and_procedural_fx_render_deterministically_and_freeze_on_reduced_motion() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless");
    let mut ctx = RaviaContext::new();

    let all_kinds: &[(u8, u8)] = &[
        (FX_KIND_MESH_GRADIENT, FX_LAYER_FILL),
        (FX_KIND_DITHER_GRAIN, FX_LAYER_OVERLAY),
        (FX_KIND_SHIMMER, FX_LAYER_OVERLAY),
        (FX_KIND_BORDER_BEAM, FX_LAYER_OVERLAY),
        (FX_KIND_RING_GLOW, FX_LAYER_OVERLAY),
        (FX_KIND_LIQUID_METAL, FX_LAYER_FILL),
        (FX_KIND_AURORA, FX_LAYER_FILL),
        (FX_KIND_METABALLS, FX_LAYER_FILL),
        (FX_KIND_VORONOI, FX_LAYER_FILL),
        (FX_KIND_SWIRL, FX_LAYER_FILL),
        (FX_KIND_WAVES, FX_LAYER_FILL),
        (FX_KIND_HALFTONE, FX_LAYER_FILL),
        (FX_KIND_PLASTIC, FX_LAYER_FILL),
        (FX_KIND_NEON_HEAT_GLOW, FX_LAYER_FILL),
        (FX_KIND_PULSES, FX_LAYER_FILL),
        (FX_KIND_ELECTRIC, FX_LAYER_FILL),
        (FX_KIND_FIRE, FX_LAYER_FILL),
        (FX_KIND_SPARKLES, FX_LAYER_FILL),
    ];

    let render_fx = |headless: &mut RaviaHeadless,
                     ctx: &mut RaviaContext,
                     kind: u8,
                     layer: u8,
                     time: f32,
                     flags: u32,
                     caps: u32|
     -> Vec<u8> {
        let mut buf = M13PacketBuffers::new(64.0, 64.0, literal_color(0x1014_1CFF));
        buf.frame_flags = flags | FRAME_FLAG_CAPABILITY_MASK_VALID;
        buf.capability_mask = caps;

        let mut card = default_style();
        card.position = 1;
        card.inset = Edges {
            top: 8.0,
            right: f32::NAN,
            bottom: f32::NAN,
            left: 8.0,
        };
        card.width = px(48.0);
        card.height = px(48.0);
        card.border_radius = Corners {
            top_left: 8.0,
            top_right: 8.0,
            bottom_right: 8.0,
            bottom_left: 8.0,
        };
        card.background = if layer == FX_LAYER_OVERLAY {
            literal_color(0x2028_38FF)
        } else {
            literal_color(0)
        };
        let card_idx = buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, card));

        buf.fx_descriptors.push(GpuFxDescriptor {
            kind,
            layer_mode: layer,
            flags: FX_FLAG_TIME_ANIMATED | FX_FLAG_DITHER | FX_FLAG_THEME_AWARE_FALLBACK,
            time_seconds: time,
            seed: 4.0,
            intensity: 1.0,
            param0: if kind == FX_KIND_RING_GLOW { 6.0 } else { 0.0 },
            param1: 0.0,
            param2: 0.0,
            param3: 0.0,
            color0: literal_color(0x38BD_F8FF),
            color1: literal_color(0xA855_F7FF),
            color2: literal_color(0xF43F_5EFF),
            color3: literal_color(0x22C5_5EFF),
        });
        buf.attach_effect(
            card_idx,
            NodeEffectExt {
                fx_descriptor_start: 0,
                fx_descriptor_count: 1,
                light_scene_index: 0,
                ..NodeEffectExt::default()
            },
        );
        buf.render(headless, ctx, 64, 64)
    };

    let baseline = {
        let mut buf = M13PacketBuffers::new(64.0, 64.0, literal_color(0x1014_1CFF));
        buf.render(&mut headless, &mut ctx, 64, 64)
    };

    for &(kind, layer) in all_kinds {
        let a = render_fx(
            &mut headless,
            &mut ctx,
            kind,
            layer,
            1.5,
            0,
            RENDER_CAP_ALL_GPU,
        );
        let b = render_fx(
            &mut headless,
            &mut ctx,
            kind,
            layer,
            1.5,
            0,
            RENDER_CAP_ALL_GPU,
        );
        assert_eq!(
            a, b,
            "FX kind {kind} must be bit-deterministic for identical (time, seed)"
        );
        assert_ne!(a, baseline, "FX kind {kind} must visibly render pixels");
    }

    // ReducedMotion freezes time-animated procedural FX.
    let frozen0 = render_fx(
        &mut headless,
        &mut ctx,
        FX_KIND_AURORA,
        FX_LAYER_FILL,
        0.0,
        FRAME_FLAG_REDUCED_MOTION,
        RENDER_CAP_ALL_GPU,
    );
    let frozen5 = render_fx(
        &mut headless,
        &mut ctx,
        FX_KIND_AURORA,
        FX_LAYER_FILL,
        5.0,
        FRAME_FLAG_REDUCED_MOTION,
        RENDER_CAP_ALL_GPU,
    );
    assert_eq!(
        frozen0, frozen5,
        "ReducedMotion must freeze time-varying FX at t=0"
    );

    // Capability-disabled skips procedural FX and renders legible Color0 fallback fill without allocating lazy pipelines.
    let mut fresh = RaviaHeadless::create(64, 64).expect("fresh headless");
    let disabled = render_fx(
        &mut fresh,
        &mut ctx,
        FX_KIND_AURORA,
        FX_LAYER_FILL,
        1.5,
        0,
        0,
    );
    assert_eq!(px_at(&disabled, 64, 32, 32), [0x38, 0xBD, 0xF8, 0xFF]);
    assert!(!fresh.renderer().has_m13_fx_pipelines());
    // Also verify RENDER_CAP_PROCEDURAL_FX specifically toggles procedural pass.
    let enabled = render_fx(
        &mut fresh,
        &mut ctx,
        FX_KIND_AURORA,
        FX_LAYER_FILL,
        1.5,
        0,
        RENDER_CAP_PROCEDURAL_FX,
    );
    assert_ne!(enabled, disabled);
    assert!(fresh.renderer().has_m13_fx_pipelines());
}

#[test]
fn m13_light_scene_casts_shadows_preserves_alpha_and_respects_capability() {
    let mut headless = RaviaHeadless::create(128, 128).expect("headless");
    let mut ctx = RaviaContext::new();

    let mut buf = M13PacketBuffers::new(128.0, 128.0, literal_color(0x0000_0000));
    let mut scene_s = default_style();
    scene_s.position = 1;
    scene_s.inset = Edges {
        top: 16.0,
        right: f32::NAN,
        bottom: f32::NAN,
        left: 16.0,
    };
    scene_s.width = px(96.0);
    scene_s.height = px(96.0);
    scene_s.background = literal_color(0x3030_38FF);
    let scene_idx = buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, scene_s));

    // Child occluder centered inside the LightScene (auto-collected).
    let mut occ_s = default_style();
    occ_s.position = 1;
    occ_s.inset = Edges {
        top: 36.0,
        right: f32::NAN,
        bottom: f32::NAN,
        left: 36.0,
    };
    occ_s.width = px(24.0);
    occ_s.height = px(24.0);
    occ_s.border_radius = Corners {
        top_left: 6.0,
        top_right: 6.0,
        bottom_right: 6.0,
        bottom_left: 6.0,
    };
    occ_s.background = literal_color(0x4040_48FF);
    buf.add_child(scene_idx, make_node(ELEMENT_KIND_CONTAINER, occ_s));

    buf.light_sources.push(LightSource {
        x: 16.0,
        y: 48.0,
        z: 28.0,
        radius: 120.0,
        intensity: 1.5,
        falloff: 1.5,
        dir_x: 0.0,
        dir_y: 0.0,
        cone_cos_outer: -1.0,
        kind: LIGHT_KIND_POINT,
        flags: LIGHT_SOURCE_FLAG_CASTS_SHADOWS | LIGHT_SOURCE_FLAG_SCENE_LOCAL_COORDS,
        reserved: 0,
        color: literal_color(0xFFFF_FFFF),
    });
    buf.light_scenes.push(LightSceneDesc {
        light_start: 0,
        light_count: 1,
        occluder_start: 0,
        occluder_count: 0,
        ambient_color: literal_color(0x4040_40FF),
        ambient_intensity: 0.1,
        shadow_softness: 10.0,
        max_steps: 24,
        flags: LIGHT_SCENE_FLAG_AUTO_COLLECT_OCCLUDERS
            | LIGHT_SCENE_FLAG_ENABLE_SHADOWS
            | LIGHT_SCENE_FLAG_ENABLE_SPECULAR
            | LIGHT_SCENE_FLAG_CLIP_TO_SCENE_BOUNDS,
        elevation_scale: 1.0,
    });
    buf.attach_effect(
        scene_idx,
        NodeEffectExt {
            light_scene_index: 1,
            ..NodeEffectExt::default()
        },
    );

    let rgba = buf.render(&mut headless, &mut ctx, 128, 128);
    // Transparent root margin outside the LightScene must preserve alpha == 0.
    assert_eq!(
        px_at(&rgba, 128, 4, 4)[3],
        0,
        "LightScene must preserve transparent dst alpha"
    );
    // Lit floor between light (x=32 global) and occluder (x=52..76) must be brighter than shadowed floor behind (x=88).
    let lit = px_at(&rgba, 128, 36, 64);
    let shadowed = px_at(&rgba, 128, 92, 64);
    assert!(
        lit[0] > shadowed[0] + 35,
        "expected lit floor ({lit:?}) brighter than SDF shadowed floor ({shadowed:?})"
    );
    // Regression: shadow opacity must fade smoothly to 0 at dist == light.radius (zero hard circular-arc cliff).
    buf.light_sources[0].radius = 68.0; // ends at x = 32 + 68 = 100 (inside shadowed region behind occluder x=52..76)
    let arc_rgba = buf.render(&mut headless, &mut ctx, 128, 128);
    let just_inside = px_at(&arc_rgba, 128, 98, 64);
    let just_outside = px_at(&arc_rgba, 128, 102, 64);
    assert!(
        just_inside[0].abs_diff(just_outside[0]) <= 8,
        "expected smooth shadow fade across light.radius boundary (inside={just_inside:?}, outside={just_outside:?})"
    );
    buf.light_sources[0].radius = 120.0;
    // Regression: placing a point light right on an occluder's corner must not produce discrete
    // sphere-tracing sawtooth stripes across the lit upper-left sky.
    let saved_x = buf.light_sources[0].x;
    let saved_y = buf.light_sources[0].y;
    buf.light_sources[0].x = 36.0;
    buf.light_sources[0].y = 36.0;
    let corner_rgba = buf.render(&mut headless, &mut ctx, 128, 128);
    let mut max_adj_jump = 0u8;
    for x in 20u32..52u32 {
        let a = px_at(&corner_rgba, 128, x, 24);
        let b = px_at(&corner_rgba, 128, x + 1, 24);
        max_adj_jump = max_adj_jump
            .max(a[0].abs_diff(b[0]))
            .max(a[1].abs_diff(b[1]))
            .max(a[2].abs_diff(b[2]));
    }
    assert!(
        max_adj_jump <= 10,
        "expected smooth lit sky with light on occluder corner, got sawtooth jump {max_adj_jump}"
    );
    buf.light_sources[0].x = saved_x;
    buf.light_sources[0].y = saved_y;
    assert!(headless.renderer().has_m13_light_pipelines());

    // Regression: an auto-collected translucent Liquid Glass card must transmit behind-the-glass
    // light rather than cutting the light orb off like a 100% opaque brick wall.
    let mut glass_buf = M13PacketBuffers::new(128.0, 128.0, literal_color(0x1018_24FF));
    let mut g_scene_s = default_style();
    g_scene_s.width = px(128.0);
    g_scene_s.height = px(128.0);
    g_scene_s.background = literal_color(0x1018_24FF);
    let g_scene = glass_buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, g_scene_s));
    let mut g_card_s = default_style();
    g_card_s.position = 1;
    g_card_s.inset = Edges {
        top: 32.0,
        right: f32::NAN,
        bottom: f32::NAN,
        left: 32.0,
    };
    g_card_s.width = px(64.0);
    g_card_s.height = px(64.0);
    g_card_s.background = literal_color(0xFFFF_FF14);
    g_card_s.border_radius = Corners {
        top_left: 12.0,
        top_right: 12.0,
        bottom_right: 12.0,
        bottom_left: 12.0,
    };
    let g_card = glass_buf.add_child(g_scene, make_node(ELEMENT_KIND_CONTAINER, g_card_s));
    glass_buf.light_sources.push(LightSource {
        x: 64.0,
        y: 64.0,
        z: 40.0,
        radius: 90.0,
        intensity: 1.0,
        color: literal_color(0x38BD_F8FF),
        flags: LIGHT_SOURCE_FLAG_CASTS_SHADOWS | LIGHT_SOURCE_FLAG_SCENE_LOCAL_COORDS,
        ..LightSource::default()
    });
    glass_buf.light_scenes.push(LightSceneDesc {
        ambient_color: literal_color(0x1018_24FF),
        ambient_intensity: 0.05,
        shadow_softness: 8.0,
        flags: LIGHT_SCENE_FLAG_ENABLE_SHADOWS | LIGHT_SCENE_FLAG_AUTO_COLLECT_OCCLUDERS,
        light_start: 0,
        light_count: 1,
        ..LightSceneDesc::default()
    });
    glass_buf.fx_descriptors.push(GpuFxDescriptor {
        kind: FX_KIND_LIQUID_GLASS,
        layer_mode: FX_LAYER_BACKDROP,
        flags: FX_FLAG_FRESNEL_RIM,
        intensity: 0.9,
        param0: 12.0,
        param1: 0.4,
        param3: 0.6,
        color0: literal_color(0xFFFF_FFCC),
        ..GpuFxDescriptor::default()
    });
    glass_buf.attach_effect(
        g_scene,
        NodeEffectExt {
            light_scene_index: 1,
            ..NodeEffectExt::default()
        },
    );
    glass_buf.attach_effect(
        g_card,
        NodeEffectExt {
            backdrop_blur_px: 4.0,
            fx_descriptor_count: 1,
            fx_descriptor_start: 0,
            ..NodeEffectExt::default()
        },
    );
    let glass_rgba = glass_buf.render(&mut headless, &mut ctx, 128, 128);
    let glass_center = px_at(&glass_rgba, 128, 64, 64);
    assert!(
        glass_center[2] > 140,
        "expected point light behind translucent Liquid Glass card to glow through (center={glass_center:?})"
    );

    // Capability-disabled skips LightScene and leaves lazy light pipelines unallocated.
    let mut fresh = RaviaHeadless::create(128, 128).expect("fresh");
    buf.capability_mask = RENDER_CAP_ALL_GPU & !RENDER_CAP_SDF_LIGHTING;
    let disabled = buf.render(&mut fresh, &mut ctx, 128, 128);
    assert_eq!(px_at(&disabled, 128, 36, 64), [0x30, 0x30, 0x38, 0xFF]);
    assert!(!fresh.renderer().has_m13_light_pipelines());
}

#[test]
fn m13_translucent_native_host_tint_composites_over_punched_hole() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless");
    let mut ctx = RaviaContext::new();

    let mut buf = M13PacketBuffers::new(64.0, 64.0, literal_color(0x2040_80FF));
    let mut host_s = default_style();
    host_s.position = 1;
    host_s.inset = Edges {
        top: 8.0,
        right: f32::NAN,
        bottom: f32::NAN,
        left: 8.0,
    };
    host_s.width = px(48.0);
    host_s.height = px(48.0);
    host_s.background = literal_color(0xFF00_0080); // 50% red tint
    buf.add_child(0, make_node(ELEMENT_KIND_NATIVE_HOST, host_s));

    let rgba = buf.render(&mut headless, &mut ctx, 64, 64);
    // Outside host remains opaque blue background.
    assert_eq!(px_at(&rgba, 64, 2, 2), [0x20, 0x40, 0x80, 0xFF]);
    // Inside punched host: hole replaced dst with (0,0,0,0), then premultiplied red 50% tint composites on top!
    let center = px_at(&rgba, 64, 32, 32);
    assert!(
        center[0] >= 120 && center[0] <= 136,
        "expected ~128 premultiplied red, got {center:?}"
    );
    assert_eq!(center[1], 0);
    assert_eq!(center[2], 0);
    assert!(
        center[3] >= 120 && center[3] <= 136,
        "expected ~128 alpha, got {center:?}"
    );
}

#[test]
fn m13_gpu_viewport_wgsl_compute_end_to_end_and_validation() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless");
    let mut ctx = RaviaContext::new();

    assert!(headless.renderer().viewport_supports_compute());

    let vp = headless
        .renderer_mut()
        .create_viewport(RaviaViewportOptions::default())
        .expect("viewport");
    headless
        .renderer_mut()
        .resize_viewport(vp, 64, 64)
        .expect("resize");

    // Storage | Vertex buffer holding 3 fullscreen triangle vertices (pos: vec2, color: vec4 = 24 B/vertex).
    let vbuf = headless
        .renderer_mut()
        .create_viewport_buffer(
            GPU_BUFFER_USAGE_STORAGE | GPU_BUFFER_USAGE_VERTEX,
            3 * 24,
            None,
        )
        .expect("storage+vertex buffer");
    // Non-storage vertex buffer for negative validation check.
    let non_storage_buf = headless
        .renderer_mut()
        .create_viewport_buffer(GPU_BUFFER_USAGE_VERTEX, 64, None)
        .expect("vertex-only buffer");

    let compute_wgsl = r"
        struct Params { color: vec4<f32> };
        struct Vert { px: f32, py: f32, r: f32, g: f32, b: f32, a: f32 };
        @group(0) @binding(0) var<uniform> u: Params;
        @group(0) @binding(1) var<storage, read_write> verts: array<Vert>;

        @compute @workgroup_size(1)
        fn cs_main(@builtin(global_invocation_id) gid: vec3<u32>) {
            let positions = array<vec2<f32>, 3>(
                vec2<f32>(-1.0, -1.0),
                vec2<f32>(3.0, -1.0),
                vec2<f32>(-1.0, 3.0)
            );
            let i = gid.x;
            if (i < 3u) {
                verts[i] = Vert(positions[i].x, positions[i].y, u.color.r, u.color.g, u.color.b, u.color.a);
            }
        }
    ";
    let entry = "cs_main";
    let cdesc = RaviaGpuComputePipelineDesc {
        wgsl_utf8: compute_wgsl.as_ptr(),
        entry_utf8: entry.as_ptr(),
        wgsl_len: compute_wgsl.len() as u32,
        entry_len: entry.len() as u32,
        storage_buffer_count: 1,
        storage_buffer_read_only_mask: 0,
        uniform_binding_size: 16,
        reserved: 0,
    };
    let cpipe = headless
        .renderer_mut()
        .create_viewport_compute_pipeline(&cdesc)
        .expect("compute pipeline");

    // Validation: stray read-only mask bit rejected.
    let bad_mask = RaviaGpuComputePipelineDesc {
        storage_buffer_read_only_mask: 0b10,
        ..cdesc
    };
    assert_eq!(
        headless
            .renderer_mut()
            .create_viewport_compute_pipeline(&bad_mask),
        Err(RaviaStatus::InvalidArgument)
    );

    // Validation: invalid WGSL returns ShaderCompileFailed.
    let bad_wgsl = "this is not valid wgsl";
    let bad_shader_desc = RaviaGpuComputePipelineDesc {
        wgsl_utf8: bad_wgsl.as_ptr(),
        wgsl_len: bad_wgsl.len() as u32,
        ..cdesc
    };
    assert_eq!(
        headless
            .renderer_mut()
            .create_viewport_compute_pipeline(&bad_shader_desc),
        Err(RaviaStatus::ShaderCompileFailed)
    );

    let uniform_color: [f32; 4] = [0.2, 0.8, 0.4, 1.0];
    let uniform_bytes = bytemuck::bytes_of(&uniform_color);

    // Validation: non-STORAGE buffer rejected.
    let bad_buf_cmd = RaviaGpuComputeDispatchCmd {
        pipeline: cpipe,
        storage_buffer0: non_storage_buf,
        storage_buffer_count: 1,
        uniform_offset: 0,
        uniform_len: 16,
        workgroups_x: 3,
        workgroups_y: 1,
        workgroups_z: 1,
        ..RaviaGpuComputeDispatchCmd::default()
    };
    assert_eq!(
        headless
            .renderer_mut()
            .dispatch_viewport_compute(&bad_buf_cmd, uniform_bytes),
        Err(RaviaStatus::InvalidArgument)
    );

    // Validation: 0 workgroups is a valid no-op.
    let noop_cmd = RaviaGpuComputeDispatchCmd {
        pipeline: cpipe,
        storage_buffer0: vbuf,
        storage_buffer_count: 1,
        uniform_offset: 0,
        uniform_len: 16,
        workgroups_x: 0,
        workgroups_y: 1,
        workgroups_z: 1,
        ..RaviaGpuComputeDispatchCmd::default()
    };
    headless
        .renderer_mut()
        .dispatch_viewport_compute(&noop_cmd, uniform_bytes)
        .expect("0-workgroup no-op");

    // Dispatch compute to populate `vbuf`.
    let dispatch_cmd = RaviaGpuComputeDispatchCmd {
        workgroups_x: 3,
        ..noop_cmd
    };
    headless
        .renderer_mut()
        .dispatch_viewport_compute(&dispatch_cmd, uniform_bytes)
        .expect("dispatch compute");

    // Render `vbuf` into the offscreen viewport and composite onto headless target.
    let render_wgsl = r"
        struct VIn { @location(0) pos: vec2<f32>, @location(1) col: vec4<f32> };
        struct VOut { @builtin(position) pos: vec4<f32>, @location(0) col: vec4<f32> };
        @vertex fn vs_main(v: VIn) -> VOut { return VOut(vec4<f32>(v.pos, 0.0, 1.0), v.col); }
        @fragment fn fs_main(i: VOut) -> @location(0) vec4<f32> { return i.col; }
    ";
    let attrs = [
        RaviaVertexAttrDesc {
            format: VERTEX_FORMAT_FLOAT32X2,
            offset: 0,
            shader_location: 0,
            reserved: 0,
        },
        RaviaVertexAttrDesc {
            format: VERTEX_FORMAT_FLOAT32X4,
            offset: 8,
            shader_location: 1,
            reserved: 0,
        },
    ];
    let rdesc = RaviaGpuPipelineDesc {
        wgsl_utf8: render_wgsl.as_ptr(),
        vertex_entry_utf8: "vs_main".as_ptr(),
        fragment_entry_utf8: "fs_main".as_ptr(),
        vertex_attrs: attrs.as_ptr(),
        wgsl_len: render_wgsl.len() as u32,
        vertex_entry_len: 7,
        fragment_entry_len: 7,
        vertex_attr_count: 2,
        vertex_stride: 24,
        topology: TOPOLOGY_TRIANGLE_LIST,
        cull_mode: CULL_MODE_NONE,
        blend_mode: BLEND_MODE_PREMULTIPLIED_ALPHA,
        depth_mode: DEPTH_MODE_NONE,
        uniform_binding_size: 0,
        sample_count: 1,
        reserved: 0,
    };
    let rpipe = headless
        .renderer_mut()
        .create_viewport_pipeline(&rdesc)
        .expect("render pipe");
    let draw = RaviaGpuDrawCmd {
        pipeline: rpipe,
        vertex_buffer: vbuf,
        index_buffer: RaviaGpuBufferHandle::NONE,
        vertex_or_index_count: 3,
        instance_count: 1,
        ..RaviaGpuDrawCmd::default()
    };
    let pass_desc = RaviaViewportPassDesc {
        commands: &raw const draw,
        inline_uniform_bytes: ptr::null(),
        command_count: 1,
        inline_uniform_len: 0,
        clear_r: 0.0,
        clear_g: 0.0,
        clear_b: 0.0,
        clear_a: 1.0,
        clear_depth: 1.0,
        load_op: LOAD_OP_CLEAR,
        depth_load_op: DEPTH_LOAD_OP_NONE,
        reserved: 0,
    };
    headless
        .renderer_mut()
        .execute_viewport_pass(vp, &pass_desc, &[draw], &[])
        .expect("execute viewport pass");

    let mut buf = M13PacketBuffers::new(64.0, 64.0, literal_color(0x0000_00FF));
    let mut vp_node = make_node(ELEMENT_KIND_GPU_VIEWPORT, {
        let mut s = default_style();
        s.width = px(64.0);
        s.height = px(64.0);
        s
    });
    vp_node.text_utf8_offset = vp.id;
    vp_node.text_utf8_length = vp.generation;
    buf.add_child(0, vp_node);

    let rgba = buf.render(&mut headless, &mut ctx, 64, 64);
    let px_mid = px_at(&rgba, 64, 32, 32);
    assert!(
        (i32::from(px_mid[0]) - 51).abs() <= 3,
        "expected R~51, got {px_mid:?}"
    );
    assert!(
        (i32::from(px_mid[1]) - 204).abs() <= 3,
        "expected G~204, got {px_mid:?}"
    );
    assert!(
        (i32::from(px_mid[2]) - 102).abs() <= 3,
        "expected B~102, got {px_mid:?}"
    );

    // Destroying `vbuf` must evict cached bind group so subsequent dispatch fails cleanly with InvalidHandle.
    headless
        .renderer_mut()
        .destroy_viewport_buffer(vbuf)
        .expect("destroy vbuf");
    assert_eq!(
        headless
            .renderer_mut()
            .dispatch_viewport_compute(&dispatch_cmd, uniform_bytes),
        Err(RaviaStatus::InvalidHandle)
    );

    // Unsupported compute device guard.
    headless
        .renderer_mut()
        .override_viewport_compute_support(false);
    assert!(!headless.renderer().viewport_supports_compute());
    assert_eq!(
        headless
            .renderer_mut()
            .create_viewport_compute_pipeline(&cdesc),
        Err(RaviaStatus::Unsupported)
    );
    headless
        .renderer_mut()
        .destroy_viewport_compute_pipeline(cpipe)
        .expect("destroy cpipe");
    headless
        .renderer_mut()
        .destroy_viewport_buffer(non_storage_buf)
        .expect("destroy non-storage");
}

#[test]
fn m13_edr_format_selection_and_unclamped_rgba16f_hdr_headroom() {
    let formats = [
        wgpu::TextureFormat::Bgra8Unorm,
        wgpu::TextureFormat::Rgba16Float,
    ];
    assert_eq!(
        select_surface_format_for_flags(&formats, 0),
        Some(wgpu::TextureFormat::Bgra8Unorm)
    );
    if cfg!(target_vendor = "apple") {
        assert_eq!(
            select_surface_format_for_flags(&formats, SURFACE_FLAG_ENABLE_EDR),
            Some(wgpu::TextureFormat::Rgba16Float)
        );
    }

    let mut edr = RaviaHeadless::create_rgba16f(64, 64).expect("edr headless");
    let mut ctx = RaviaContext::new();

    let mut buf = M13PacketBuffers::new(64.0, 64.0, literal_color(0x0000_00FF));
    buf.light_sources.push(LightSource {
        x: 32.0,
        y: 32.0,
        z: 16.0,
        radius: 128.0,
        intensity: 4.0,
        falloff: 1.0,
        dir_x: 0.0,
        dir_y: 0.0,
        cone_cos_outer: -1.0,
        kind: LIGHT_KIND_POINT,
        flags: LIGHT_SOURCE_FLAG_SCENE_LOCAL_COORDS,
        reserved: 0,
        color: literal_color(0xFFFF_FFFF),
    });
    buf.light_scenes.push(LightSceneDesc {
        light_start: 0,
        light_count: 1,
        occluder_start: 0,
        occluder_count: 0,
        ambient_color: literal_color(0xFFFF_FFFF),
        ambient_intensity: 0.5,
        shadow_softness: 8.0,
        max_steps: 8,
        flags: LIGHT_SCENE_FLAG_CLIP_TO_SCENE_BOUNDS,
        elevation_scale: 1.0,
    });
    buf.attach_effect(
        0,
        NodeEffectExt {
            light_scene_index: 1,
            ..NodeEffectExt::default()
        },
    );
    buf.light_occluders.push(LightOccluder::default());

    // EDR enabled -> unclamped float readback exceeds 1.0!
    buf.capability_mask = RENDER_CAP_ALL_GPU;
    let packet_edr = buf.build_packet(64.0, 64.0);
    // SAFETY: Buffers remain live for the duration of `render_rgba16f`.
    let mut validated_edr =
        unsafe { validate_frame_packet(&raw const packet_edr) }.expect("valid hdr");
    let (hdr_pixels, _) = edr
        .render_rgba16f(ctx.prepare_render(&mut validated_edr).expect("prepare_render").into_gpu())
        .expect("hdr render");
    let edr_red = hdr_pixels[(32 * 64 + 32) * 4];
    assert!(
        edr_red > 1.25,
        "expected unclamped EDR pixel luminance > 1.25, got {edr_red}"
    );
    for px in hdr_pixels.chunks_exact(4) {
        for &c in px {
            assert!(
                c.is_finite() && c >= 0.0,
                "EDR pixel must be finite and >= 0"
            );
        }
        assert!(px[0] <= 16.01 && px[1] <= 16.01 && px[2] <= 16.01);
        assert!(px[3] <= 1.01, "EDR alpha must remain <= 1.0, got {}", px[3]);
    }

    // EDR capability bit cleared -> shader strictly clamps RGB <= 1.0 even on Rgba16Float target!
    buf.capability_mask = RENDER_CAP_ALL_GPU & !RENDER_CAP_EXTENDED_DYNAMIC_RANGE;
    let packet_clamped = buf.build_packet(64.0, 64.0);
    // SAFETY: Buffers remain live for the duration of `render_rgba16f`.
    let mut validated_clamped =
        unsafe { validate_frame_packet(&raw const packet_clamped) }.expect("valid sdr");
    let (sdr_pixels, _) = edr
        .render_rgba16f(ctx.prepare_render(&mut validated_clamped).expect("prepare_render").into_gpu())
        .expect("sdr render");
    let clamped_red = sdr_pixels[(32 * 64 + 32) * 4];
    assert!(
        clamped_red <= 1.01,
        "expected SDR-clamped luminance <= 1.01 when EDR capability is off, got {clamped_red}"
    );
}

#[test]
fn m13_glass_reduced_transparency_zero_blur_pool_shear_and_foreground_cap() {
    let mut ctx = RaviaContext::new();
    let mut dark = ThemePalette::default();
    dark.colors[2] = [0.10, 0.14, 0.22, 1.0]; // ThemeColorId::Surface (slot 2)
    let mut light = ThemePalette::default();
    light.colors[2] = [0.90, 0.92, 0.96, 1.0]; // ThemeColorId::Surface (slot 2)

    // (0,0) disabled caps & ReducedTransparency must hold 0 B blur pool and update live on O(1) theme swap.
    for &(caps, extra_flags) in &[
        (0u32, 0u32),
        (
            RENDER_CAP_BACKDROP_BLUR | RENDER_CAP_LIQUID_GLASS,
            FRAME_FLAG_REDUCED_TRANSPARENCY,
        ),
    ] {
        let mut fresh = RaviaHeadless::create(64, 64).expect("fresh");
        fresh.set_theme(&dark);
        let mut buf = M13PacketBuffers::new(64.0, 64.0, literal_color(0xFF00_00FF));
        buf.capability_mask = caps;
        buf.frame_flags = extra_flags | FRAME_FLAG_CAPABILITY_MASK_VALID;

        let mut card = default_style();
        card.position = 1;
        card.inset = Edges {
            top: 8.0,
            right: f32::NAN,
            bottom: f32::NAN,
            left: 8.0,
        };
        card.width = px(48.0);
        card.height = px(48.0);
        // Transparent background so `FX_FLAG_THEME_AWARE_FALLBACK` resolves `ThemeColorId::Surface` (slot 2).
        card.background = literal_color(0);
        let idx = buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, card));
        buf.fx_descriptors.push(GpuFxDescriptor {
            kind: FX_KIND_LIQUID_GLASS,
            layer_mode: FX_LAYER_BACKDROP,
            flags: FX_FLAG_THEME_AWARE_FALLBACK,
            intensity: 1.0,
            param0: 12.0,
            param1: 0.4,
            ..GpuFxDescriptor::default()
        });
        buf.attach_effect(
            idx,
            NodeEffectExt {
                flags: NODE_EFFECT_FLAG_BACKDROP_ACTIVE,
                backdrop_blur_px: 10.0,
                fx_descriptor_start: 0,
                fx_descriptor_count: 1,
                ..NodeEffectExt::default()
            },
        );
        let dark_px = buf.render(&mut fresh, &mut ctx, 64, 64);
        assert_eq!(fresh.renderer().blur_pool_resident_bytes(), 0);
        let mut light_px = vec![0u8; 64 * 64 * 4];
        fresh
            .set_theme_and_redraw_rgba8(&light, Some(&mut light_px))
            .expect("theme swap");
        assert_ne!(
            px_at(&dark_px, 64, 32, 32),
            px_at(&light_px, 64, 32, 32),
            "ThemeColorId::Surface degraded fallback must update live on O(1) theme swap"
        );
        assert_eq!(fresh.renderer().blur_pool_resident_bytes(), 0);
    }

    // Sheared Fluted Glass (non-uniform parent scale + rotated child => true 2D shear).
    let mut headless = RaviaHeadless::create(96, 96).expect("headless");
    let build_sheared_fluted = |apply_shear: bool| -> M13PacketBuffers {
        let mut buf = M13PacketBuffers::new(96.0, 96.0, literal_color(0xFF20_20FF));
        let mut right = default_style();
        right.position = 1;
        right.inset = Edges {
            top: 0.0,
            right: f32::NAN,
            bottom: f32::NAN,
            left: 48.0,
        };
        right.width = px(48.0);
        right.height = px(96.0);
        right.background = literal_color(0x2060_FFFF);
        buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, right));

        let mut parent_s = default_style();
        parent_s.position = 1;
        parent_s.inset = Edges {
            top: 16.0,
            right: f32::NAN,
            bottom: f32::NAN,
            left: 16.0,
        };
        parent_s.width = px(64.0);
        parent_s.height = px(64.0);
        let p_idx = buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, parent_s));
        if apply_shear {
            buf.attach_visual_effect(
                p_idx,
                VisualEffect {
                    scale_x: 1.25,
                    scale_y: 0.8,
                    ..VisualEffect::IDENTITY
                },
            );
        }

        let mut glass_s = default_style();
        glass_s.width = px(64.0);
        glass_s.height = px(64.0);
        glass_s.background = literal_color(0xFFFF_FF18);
        let g_idx = buf.add_child(p_idx, make_node(ELEMENT_KIND_CONTAINER, glass_s));
        if apply_shear {
            buf.attach_visual_effect(
                g_idx,
                VisualEffect {
                    rotation_radians: 0.35,
                    ..VisualEffect::IDENTITY
                },
            );
        }
        buf.fx_descriptors.push(GpuFxDescriptor {
            kind: FX_KIND_FLUTED_GLASS,
            layer_mode: FX_LAYER_BACKDROP,
            flags: FX_FLAG_FRESNEL_RIM | FX_FLAG_THEME_AWARE_FALLBACK,
            intensity: 1.0,
            param0: 14.0,
            param1: 0.65,
            param2: 0.1,
            param3: 0.4,
            color0: literal_color(0xFFFF_FF88),
            ..GpuFxDescriptor::default()
        });
        buf.attach_effect(
            g_idx,
            NodeEffectExt {
                flags: NODE_EFFECT_FLAG_BACKDROP_ACTIVE,
                backdrop_blur_px: 6.0,
                fx_descriptor_start: 0,
                fx_descriptor_count: 1,
                ..NodeEffectExt::default()
            },
        );
        buf
    };
    let unsheared = build_sheared_fluted(false).render(&mut headless, &mut ctx, 96, 96);
    let sheared = build_sheared_fluted(true).render(&mut headless, &mut ctx, 96, 96);
    assert_ne!(
        sheared, unsheared,
        "sheared Fluted Glass must transform ribs cleanly"
    );

    // Foreground blur capability gate (`RENDER_CAP_BACKDROP_BLUR` off => 0 B blur pool + crisp render).
    let mut fresh_fg = RaviaHeadless::create(64, 64).expect("fresh fg");
    let mut fg_buf = M13PacketBuffers::new(64.0, 64.0, literal_color(0x1010_10FF));
    fg_buf.capability_mask = RENDER_CAP_ALL_GPU & !RENDER_CAP_BACKDROP_BLUR;
    let mut fg_box = default_style();
    fg_box.position = 1;
    fg_box.inset = Edges {
        top: 16.0,
        right: f32::NAN,
        bottom: f32::NAN,
        left: 16.0,
    };
    fg_box.width = px(32.0);
    fg_box.height = px(32.0);
    fg_box.background = literal_color(0x00FF_00FF);
    let fg_idx = fg_buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, fg_box));
    fg_buf.attach_effect(
        fg_idx,
        NodeEffectExt {
            foreground_blur_px: 12.0,
            ..NodeEffectExt::default()
        },
    );
    let fg_disabled = fg_buf.render(&mut fresh_fg, &mut ctx, 64, 64);
    assert_eq!(fresh_fg.renderer().blur_pool_resident_bytes(), 0);
    assert_eq!(px_at(&fg_disabled, 64, 32, 32), [0x00, 0xFF, 0x00, 0xFF]);
}

#[test]
fn m13_tier1_fx_only_frame_border_inset_freeze_ring_glow_and_fg_blur() {
    let mut headless = RaviaHeadless::create(80, 80).expect("headless");
    let mut ctx = RaviaContext::new();

    // 1. FX-only frame (`instances.is_empty()`, `batches` non-empty) + O(1) theme swap.
    let mut pal_a = ThemePalette::default();
    pal_a.colors[3] = [1.0, 0.1, 0.1, 1.0];
    let mut pal_b = ThemePalette::default();
    pal_b.colors[3] = [0.1, 0.9, 0.2, 1.0];
    headless.set_theme(&pal_a);

    let mut fx_only = M13PacketBuffers::new(80.0, 80.0, literal_color(0));
    let mut card = default_style();
    card.width = px(80.0);
    card.height = px(80.0);
    let c_idx = fx_only.add_child(0, make_node(ELEMENT_KIND_CONTAINER, card));
    fx_only.fx_descriptors.push(GpuFxDescriptor {
        kind: FX_KIND_MESH_GRADIENT,
        layer_mode: FX_LAYER_FILL,
        flags: FX_FLAG_DITHER,
        intensity: 1.0,
        color0: ColorToken {
            palette_index: 3,
            reserved: 0,
            literal_rgba8: 0,
        },
        color1: literal_color(0x2040_FFFF),
        color2: literal_color(0x1020_40FF),
        color3: literal_color(0x4010_80FF),
        ..GpuFxDescriptor::default()
    });
    fx_only.attach_effect(
        c_idx,
        NodeEffectExt {
            fx_descriptor_start: 0,
            fx_descriptor_count: 1,
            ..NodeEffectExt::default()
        },
    );
    let (mesh_a, mesh_stats) = fx_only.render_with_stats(&mut headless, &mut ctx, 80, 80);
    assert!(mesh_stats.draw_calls >= 1);
    let tl_a = px_at(&mesh_a, 80, 4, 4);
    assert!(
        tl_a[0] > 180,
        "expected theme-slot red corner in FX-only frame, got {tl_a:?}"
    );
    let mut mesh_b = vec![0u8; 80 * 80 * 4];
    headless
        .set_theme_and_redraw_rgba8(&pal_b, Some(&mut mesh_b))
        .expect("O(1) theme swap on FX-only frame");
    let tl_b = px_at(&mesh_b, 80, 4, 4);
    assert!(
        tl_b[1] > 180,
        "expected theme-slot green corner after O(1) swap, got {tl_b:?}"
    );

    // 2. InnerShadow with crisp visible border: border stays unobstructed red while interior darkens.
    let mut is_buf = M13PacketBuffers::new(80.0, 80.0, literal_color(0xEEEE_EEFF));
    let mut b_card = default_style();
    b_card.position = 1;
    b_card.inset = Edges {
        top: 16.0,
        right: f32::NAN,
        bottom: f32::NAN,
        left: 16.0,
    };
    b_card.width = px(48.0);
    b_card.height = px(48.0);
    b_card.border_width = 4.0;
    b_card.border_color = literal_color(0xFF00_00FF);
    b_card.background = literal_color(0xFFFF_FFFF);
    let bi_idx = is_buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, b_card));
    is_buf.inner_shadows.push(InnerShadow {
        offset_x: 0.0,
        offset_y: 6.0,
        blur_px: 8.0,
        spread_px: 0.0,
        color: literal_color(0x0000_00DD),
    });
    is_buf.attach_effect(
        bi_idx,
        NodeEffectExt {
            inner_shadow_count: 1,
            inner_shadow_start: 0,
            ..NodeEffectExt::default()
        },
    );
    let is_rgba = is_buf.render(&mut headless, &mut ctx, 80, 80);
    assert_eq!(
        px_at(&is_rgba, 80, 40, 17),
        [0xFF, 0x00, 0x00, 0xFF],
        "crisp border must stay unobstructed"
    );
    assert!(px_at(&is_rgba, 80, 40, 22)[0] + 30 < px_at(&is_rgba, 80, 40, 48)[0]);

    // 3. Shimmer & BorderBeam freeze under ReducedMotion AND LowPowerMode.
    for &kind in &[FX_KIND_SHIMMER, FX_KIND_BORDER_BEAM] {
        for &freeze_flag in &[FRAME_FLAG_REDUCED_MOTION, FRAME_FLAG_LOW_POWER_MODE] {
            let mut run = |t: f32| -> Vec<u8> {
                let mut b = M13PacketBuffers::new(80.0, 80.0, literal_color(0x181C_24FF));
                b.frame_flags = freeze_flag | FRAME_FLAG_CAPABILITY_MASK_VALID;
                let mut s = default_style();
                s.position = 1;
                s.inset = Edges {
                    top: 16.0,
                    right: f32::NAN,
                    bottom: f32::NAN,
                    left: 16.0,
                };
                s.width = px(48.0);
                s.height = px(48.0);
                s.background = literal_color(0x2830_40FF);
                let i = b.add_child(0, make_node(ELEMENT_KIND_CONTAINER, s));
                b.fx_descriptors.push(GpuFxDescriptor {
                    kind,
                    layer_mode: FX_LAYER_OVERLAY,
                    flags: FX_FLAG_TIME_ANIMATED,
                    time_seconds: t,
                    intensity: 1.0,
                    color0: literal_color(0xFFFF_FFFF),
                    ..GpuFxDescriptor::default()
                });
                b.attach_effect(
                    i,
                    NodeEffectExt {
                        fx_descriptor_start: 0,
                        fx_descriptor_count: 1,
                        ..NodeEffectExt::default()
                    },
                );
                b.render(&mut headless, &mut ctx, 80, 80)
            };
            assert_eq!(
                run(0.0),
                run(3.5),
                "kind {kind} must freeze under flag {freeze_flag}"
            );
        }
    }

    // 4. RingGlow illuminates exterior only (zero interior wash).
    let mut rg = M13PacketBuffers::new(80.0, 80.0, literal_color(0x1010_10FF));
    let mut rc = default_style();
    rc.position = 1;
    rc.inset = Edges {
        top: 24.0,
        right: f32::NAN,
        bottom: f32::NAN,
        left: 24.0,
    };
    rc.width = px(32.0);
    rc.height = px(32.0);
    rc.background = literal_color(0x2020_20FF);
    let r_idx = rg.add_child(0, make_node(ELEMENT_KIND_CONTAINER, rc));
    rg.fx_descriptors.push(GpuFxDescriptor {
        kind: FX_KIND_RING_GLOW,
        layer_mode: FX_LAYER_OVERLAY,
        intensity: 1.0,
        param0: 10.0,
        color0: literal_color(0x00FF_FFFF),
        ..GpuFxDescriptor::default()
    });
    rg.attach_effect(
        r_idx,
        NodeEffectExt {
            fx_descriptor_start: 0,
            fx_descriptor_count: 1,
            ..NodeEffectExt::default()
        },
    );
    let rg_rgba = rg.render(&mut headless, &mut ctx, 80, 80);
    assert_eq!(
        px_at(&rg_rgba, 80, 40, 40),
        [0x20, 0x20, 0x20, 0xFF],
        "RingGlow must not wash interior"
    );
    let outer_glow = px_at(&rg_rgba, 80, 21, 40);
    assert!(
        outer_glow[1] > 80 && outer_glow[2] > 80,
        "RingGlow must illuminate exterior, got {outer_glow:?}"
    );

    // 5. ForegroundBlur + FX renders cleanly with 1:1 alignment.
    let mut fg_fx = M13PacketBuffers::new(80.0, 80.0, literal_color(0x1010_18FF));
    let mut fg_card = default_style();
    fg_card.position = 1;
    fg_card.inset = Edges {
        top: 16.0,
        right: f32::NAN,
        bottom: f32::NAN,
        left: 16.0,
    };
    fg_card.width = px(48.0);
    fg_card.height = px(48.0);
    let f_idx = fg_fx.add_child(0, make_node(ELEMENT_KIND_CONTAINER, fg_card));
    fg_fx.fx_descriptors.push(GpuFxDescriptor {
        kind: FX_KIND_MESH_GRADIENT,
        layer_mode: FX_LAYER_FILL,
        intensity: 1.0,
        color0: literal_color(0xFF40_40FF),
        color1: literal_color(0x40FF_40FF),
        color2: literal_color(0x4040_FFFF),
        color3: literal_color(0xFFFF_40FF),
        ..GpuFxDescriptor::default()
    });
    fg_fx.attach_effect(
        f_idx,
        NodeEffectExt {
            foreground_blur_px: 6.0,
            fx_descriptor_start: 0,
            fx_descriptor_count: 1,
            ..NodeEffectExt::default()
        },
    );
    let fg_rgba = fg_fx.render(&mut headless, &mut ctx, 80, 80);
    assert_ne!(px_at(&fg_rgba, 80, 40, 40), [0x10, 0x10, 0x18, 0xFF]);
}

#[test]
fn m13_light_scene_spot_directional_from_node_transform_skip_and_low_power() {
    let mut headless = RaviaHeadless::create(128, 128).expect("headless");
    let mut ctx = RaviaContext::new();

    // Spot + Directional + explicit FromNode occluder + transformed auto-collected child + skipped nodes + LowPowerMode.
    let mut buf = M13PacketBuffers::new(128.0, 128.0, literal_color(0x0000_0000));
    buf.frame_flags = FRAME_FLAG_LOW_POWER_MODE | FRAME_FLAG_CAPABILITY_MASK_VALID;

    let mut scene_s = default_style();
    scene_s.position = 1;
    scene_s.inset = Edges {
        top: 12.0,
        right: f32::NAN,
        bottom: f32::NAN,
        left: 12.0,
    };
    scene_s.width = px(104.0);
    scene_s.height = px(104.0);
    scene_s.background = literal_color(0x2828_30FF);
    let scene_idx = buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, scene_s));
    buf.attach_visual_effect(
        scene_idx,
        VisualEffect {
            rotation_radians: 0.12,
            ..VisualEffect::IDENTITY
        },
    );

    // Explicit `FromNode` occluder (transformed child).
    let mut explicit_s = default_style();
    explicit_s.position = 1;
    explicit_s.inset = Edges {
        top: 40.0,
        right: f32::NAN,
        bottom: f32::NAN,
        left: 40.0,
    };
    explicit_s.width = px(20.0);
    explicit_s.height = px(20.0);
    explicit_s.background = literal_color(0x4040_50FF);
    let explicit_idx = buf.add_child(scene_idx, make_node(ELEMENT_KIND_CONTAINER, explicit_s));
    buf.attach_visual_effect(
        explicit_idx,
        VisualEffect {
            translate_x: 4.0,
            translate_y: 0.0,
            ..VisualEffect::IDENTITY
        },
    );

    // Skipped children: DISPLAY_NONE, OVERLAY_PORTAL, HERO_OVERLAY (must not block light).
    for &skip_flag in &[STYLE_FLAG_DISPLAY_NONE, STYLE_FLAG_OVERLAY_PORTAL] {
        let mut sk = default_style();
        sk.position = 1;
        sk.flags = skip_flag;
        sk.inset = Edges {
            top: 46.0,
            right: f32::NAN,
            bottom: f32::NAN,
            left: 24.0,
        };
        sk.width = px(12.0);
        sk.height = px(12.0);
        sk.background = literal_color(0x0000_0008);
        buf.add_child(scene_idx, make_node(ELEMENT_KIND_CONTAINER, sk));
    }
    let mut hero = default_style();
    hero.position = 1;
    hero.inset = Edges {
        top: 46.0,
        right: f32::NAN,
        bottom: f32::NAN,
        left: 24.0,
    };
    hero.width = px(12.0);
    hero.height = px(12.0);
    hero.background = literal_color(0x0000_0008);
    let hero_idx = buf.add_child(scene_idx, make_node(ELEMENT_KIND_CONTAINER, hero));
    buf.attach_effect(
        hero_idx,
        NodeEffectExt {
            flags: NODE_EFFECT_FLAG_HERO_OVERLAY,
            ..NodeEffectExt::default()
        },
    );

    buf.light_sources.push(LightSource {
        x: 16.0,
        y: 52.0,
        z: 32.0,
        radius: 120.0,
        intensity: 1.4,
        falloff: 1.5,
        dir_x: 1.0,
        dir_y: 0.0,
        cone_cos_outer: 0.7,
        kind: LIGHT_KIND_SPOT,
        flags: LIGHT_SOURCE_FLAG_CASTS_SHADOWS | LIGHT_SOURCE_FLAG_SCENE_LOCAL_COORDS,
        reserved: 0,
        color: literal_color(0xFFFF_FFFF),
    });
    buf.light_sources.push(LightSource {
        x: 0.0,
        y: 0.0,
        z: 40.0,
        radius: 120.0,
        intensity: 0.6,
        falloff: 1.0,
        dir_x: 1.0,
        dir_y: 0.2,
        cone_cos_outer: -1.0,
        kind: LIGHT_KIND_DIRECTIONAL,
        flags: LIGHT_SOURCE_FLAG_CASTS_SHADOWS,
        reserved: 0,
        color: literal_color(0x80C0_FFFF),
    });
    buf.light_occluders.push(LightOccluder {
        target_node_index: explicit_idx as u32,
        x: 0.0,
        y: 0.0,
        width: 0.0,
        height: 0.0,
        corner_radius: 0.0,
        elevation: 10.0,
        opacity: 1.0,
    });
    buf.light_scenes.push(LightSceneDesc {
        light_start: 0,
        light_count: 2,
        occluder_start: 0,
        occluder_count: 1,
        ambient_color: literal_color(0x2020_20FF),
        ambient_intensity: 0.1,
        shadow_softness: 8.0,
        max_steps: 32,
        flags: LIGHT_SCENE_FLAG_AUTO_COLLECT_OCCLUDERS
            | LIGHT_SCENE_FLAG_ENABLE_SHADOWS
            | LIGHT_SCENE_FLAG_ENABLE_SPECULAR
            | LIGHT_SCENE_FLAG_CLIP_TO_SCENE_BOUNDS,
        elevation_scale: 1.0,
    });
    buf.attach_effect(
        scene_idx,
        NodeEffectExt {
            light_scene_index: 1,
            ..NodeEffectExt::default()
        },
    );

    let rgba = buf.render(&mut headless, &mut ctx, 128, 128);
    assert_eq!(
        px_at(&rgba, 128, 2, 2)[3],
        0,
        "transparent margin keeps alpha 0"
    );
    assert!(
        headless
            .renderer()
            .first_light_scene_max_steps()
            .is_some_and(|s| s <= 8),
        "LowPowerMode must clamp max_steps <= 8"
    );
    // Spot cone center (in front of occluder) must be brighter than shadowed region behind occluder.
    let lit_spot = i32::from(px_at(&rgba, 128, 34, 64)[0]);
    let shad_spot = i32::from(px_at(&rgba, 128, 92, 64)[0]);
    assert!(
        lit_spot > shad_spot + 20,
        "expected spot lit ({lit_spot}) > shadowed ({shad_spot})"
    );
    // Pixel outside the spotlight cone (near top of scene) must be dimmer than inside cone center.
    let outside_cone = i32::from(px_at(&rgba, 128, 34, 20)[0]);
    assert!(
        lit_spot > outside_cone + 20,
        "expected spot center ({lit_spot}) > outside cone ({outside_cone})"
    );
}

#[test]
fn m13_compute_zero_binding_rw_aliasing_and_ffi_entry_guards() {
    let mut headless = RaviaHeadless::create(32, 32).expect("headless");

    // 1. Zero-binding compute pipeline (`storage_buffer_count == 0 && uniform_binding_size == 0`).
    let noop_wgsl = "@compute @workgroup_size(1) fn cs_noop() {}";
    let zero_desc = RaviaGpuComputePipelineDesc {
        wgsl_utf8: noop_wgsl.as_ptr(),
        entry_utf8: "cs_noop".as_ptr(),
        wgsl_len: noop_wgsl.len() as u32,
        entry_len: 7,
        storage_buffer_count: 0,
        storage_buffer_read_only_mask: 0,
        uniform_binding_size: 0,
        reserved: 0,
    };
    let zero_pipe = headless
        .renderer_mut()
        .create_viewport_compute_pipeline(&zero_desc)
        .expect("zero-binding compute pipeline");
    let zero_cmd = RaviaGpuComputeDispatchCmd {
        pipeline: zero_pipe,
        storage_buffer_count: 0,
        workgroups_x: 1,
        workgroups_y: 1,
        workgroups_z: 1,
        ..RaviaGpuComputeDispatchCmd::default()
    };
    headless
        .renderer_mut()
        .dispatch_viewport_compute(&zero_cmd, &[])
        .expect("zero-binding compute dispatch");
    headless
        .renderer_mut()
        .destroy_viewport_compute_pipeline(zero_pipe)
        .expect("destroy zero pipe");

    // 2. Duplicate read-write storage buffer aliasing rejected with InvalidArgument.
    let two_buf_wgsl = r"
        @group(0) @binding(1) var<storage, read_write> a: array<u32>;
        @group(0) @binding(2) var<storage, read_write> b: array<u32>;
        @compute @workgroup_size(1) fn cs_rw() { a[0] = b[0] + 1u; }
    ";
    let two_desc = RaviaGpuComputePipelineDesc {
        wgsl_utf8: two_buf_wgsl.as_ptr(),
        entry_utf8: "cs_rw".as_ptr(),
        wgsl_len: two_buf_wgsl.len() as u32,
        entry_len: 5,
        storage_buffer_count: 2,
        storage_buffer_read_only_mask: 0,
        uniform_binding_size: 0,
        reserved: 0,
    };
    let two_pipe = headless
        .renderer_mut()
        .create_viewport_compute_pipeline(&two_desc)
        .expect("2-buffer pipe");
    let sbuf = headless
        .renderer_mut()
        .create_viewport_buffer(GPU_BUFFER_USAGE_STORAGE, 16, None)
        .expect("sbuf");
    let alias_cmd = RaviaGpuComputeDispatchCmd {
        pipeline: two_pipe,
        storage_buffer0: sbuf,
        storage_buffer1: sbuf,
        storage_buffer_count: 2,
        workgroups_x: 1,
        workgroups_y: 1,
        workgroups_z: 1,
        ..RaviaGpuComputeDispatchCmd::default()
    };
    assert_eq!(
        headless
            .renderer_mut()
            .dispatch_viewport_compute(&alias_cmd, &[]),
        Err(RaviaStatus::InvalidArgument)
    );
    headless
        .renderer_mut()
        .destroy_viewport_buffer(sbuf)
        .expect("destroy sbuf");
    headless
        .renderer_mut()
        .destroy_viewport_compute_pipeline(two_pipe)
        .expect("destroy two pipe");

    // 3. C ABI null-pointer guards on all 9 entrypoints in `ffi_viewport_compute.rs` + headless round-trip.
    let mut supported = 0u8;
    let mut handle = crate::abi_viewport::RaviaGpuComputePipelineHandle::NONE;
    // SAFETY: Intentionally passing null pointers to verify panic-safe C ABI validation.
    unsafe {
        assert_eq!(
            ravia_surface_viewport_supports_compute(ptr::null(), &raw mut supported),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_create_compute_pipeline(
                ptr::null_mut(),
                &raw const zero_desc,
                &raw mut handle,
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_destroy_compute_pipeline(ptr::null_mut(), handle),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_dispatch_compute(
                ptr::null_mut(),
                &raw const zero_cmd,
                ptr::null(),
                0
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_is_edr_active(ptr::null(), &raw mut supported),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_viewport_supports_compute(ptr::null(), &raw mut supported),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_viewport_create_compute_pipeline(
                ptr::null_mut(),
                &raw const zero_desc,
                &raw mut handle,
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_viewport_destroy_compute_pipeline(ptr::null_mut(), handle),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_viewport_dispatch_compute(
                ptr::null_mut(),
                &raw const zero_cmd,
                ptr::null(),
                0
            ),
            RaviaStatus::NullPointer
        );

        // Live C ABI headless compute round-trip.
        let hptr = &raw mut headless;
        assert_eq!(
            ravia_headless_viewport_supports_compute(hptr.cast_const(), &raw mut supported),
            RaviaStatus::Ok
        );
        assert_eq!(supported, 1);
        assert_eq!(
            ravia_headless_viewport_create_compute_pipeline(
                hptr,
                &raw const zero_desc,
                &raw mut handle
            ),
            RaviaStatus::Ok
        );
        assert!(handle.is_valid());
        let live_cmd = RaviaGpuComputeDispatchCmd {
            pipeline: handle,
            ..zero_cmd
        };
        assert_eq!(
            ravia_headless_viewport_dispatch_compute(hptr, &raw const live_cmd, ptr::null(), 0),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_viewport_destroy_compute_pipeline(hptr, handle),
            RaviaStatus::Ok
        );
    }
}

#[test]
fn m13_native_host_transparent_zero_extra_instances_and_aggressive_trim_invalidates() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless");
    let mut ctx = RaviaContext::new();

    // Transparent NativeHost emits 1 fewer instance than translucent NativeHost tint.
    let run_host = |headless: &mut RaviaHeadless, ctx: &mut RaviaContext, bg: u32| -> u32 {
        let mut buf = M13PacketBuffers::new(64.0, 64.0, literal_color(0x2040_80FF));
        let mut s = default_style();
        s.position = 1;
        s.inset = Edges {
            top: 8.0,
            right: f32::NAN,
            bottom: f32::NAN,
            left: 8.0,
        };
        s.width = px(48.0);
        s.height = px(48.0);
        s.background = literal_color(bg);
        buf.add_child(0, make_node(ELEMENT_KIND_NATIVE_HOST, s));
        buf.render_with_stats(headless, ctx, 64, 64)
            .1
            .instance_count
    };
    let transparent_instances = run_host(&mut headless, &mut ctx, 0);
    let tinted_instances = run_host(&mut headless, &mut ctx, 0xFF00_0080);
    assert_eq!(
        transparent_instances + 1,
        tinted_instances,
        "transparent NativeHost must emit 0 extra tint instances"
    );

    // Aggressive trim on an FX + LightScene frame with no images must invalidate cached frame.
    let mut fx_buf = M13PacketBuffers::new(64.0, 64.0, literal_color(0x2020_28FF));
    fx_buf.fx_descriptors.push(GpuFxDescriptor {
        kind: FX_KIND_AURORA,
        layer_mode: FX_LAYER_FILL,
        intensity: 1.0,
        ..GpuFxDescriptor::default()
    });
    fx_buf.light_sources.push(LightSource {
        x: 32.0,
        y: 32.0,
        z: 32.0,
        radius: 64.0,
        intensity: 1.0,
        falloff: 1.5,
        dir_x: 0.0,
        dir_y: 0.0,
        cone_cos_outer: -1.0,
        kind: LIGHT_KIND_POINT,
        flags: LIGHT_SOURCE_FLAG_SCENE_LOCAL_COORDS,
        reserved: 0,
        color: literal_color(0xFFFF_FFFF),
    });
    fx_buf.light_scenes.push(LightSceneDesc {
        light_start: 0,
        light_count: 1,
        occluder_start: 0,
        occluder_count: 0,
        ambient_color: literal_color(0x2020_20FF),
        ambient_intensity: 0.2,
        shadow_softness: 8.0,
        max_steps: 12,
        flags: LIGHT_SCENE_FLAG_CLIP_TO_SCENE_BOUNDS,
        elevation_scale: 1.0,
    });
    fx_buf.attach_effect(
        0,
        NodeEffectExt {
            fx_descriptor_start: 0,
            fx_descriptor_count: 1,
            light_scene_index: 1,
            ..NodeEffectExt::default()
        },
    );
    let _ = fx_buf.render(&mut headless, &mut ctx, 64, 64);
    assert!(headless.renderer().has_m13_fx_pipelines());
    assert!(headless.renderer().has_m13_light_pipelines());
    assert!(!headless.renderer().is_cached_frame_invalidated());

    headless.trim_image_cache(ctx.id(), ctx.image_store_mut(), true);
    assert!(!headless.renderer().has_m13_fx_pipelines());
    assert!(!headless.renderer().has_m13_light_pipelines());
    assert!(
        headless.renderer().is_cached_frame_invalidated(),
        "aggressive trim dropping M13 GPU buffers must mark cached frame invalidated"
    );

    // Zero-intensity backdrop LiquidGlass with `NODE_EFFECT_FLAG_BACKDROP_ACTIVE` and no blur
    // must NOT snap a translucent base background to an opaque fallback when `BackdropBlur` is
    // disabled or `ReducedTransparency` is active.
    for (caps, flags, label) in [
        (RENDER_CAP_LIQUID_GLASS, 0u32, "BackdropBlur off"),
        (
            RENDER_CAP_BACKDROP_BLUR | RENDER_CAP_LIQUID_GLASS,
            FRAME_FLAG_REDUCED_TRANSPARENCY,
            "ReducedTransparency",
        ),
    ] {
        let mut z_buf = M13PacketBuffers::new(64.0, 64.0, literal_color(0x2030_40FF));
        z_buf.capability_mask = caps;
        z_buf.frame_flags = flags;
        let mut card = default_style();
        card.position = 1;
        card.inset = Edges {
            top: 8.0,
            right: f32::NAN,
            bottom: f32::NAN,
            left: 8.0,
        };
        card.width = px(48.0);
        card.height = px(48.0);
        // Translucent red (alpha = 0x40 ~ 25%) over dark blue-slate background.
        card.background = literal_color(0xE020_2040);
        let idx = z_buf.add_child(0, make_node(ELEMENT_KIND_CONTAINER, card));
        z_buf.fx_descriptors.push(GpuFxDescriptor {
            kind: FX_KIND_LIQUID_GLASS,
            layer_mode: FX_LAYER_BACKDROP,
            intensity: 0.0,
            param0: 12.0,
            param1: 0.4,
            ..GpuFxDescriptor::default()
        });
        z_buf.attach_effect(
            idx,
            NodeEffectExt {
                flags: NODE_EFFECT_FLAG_BACKDROP_ACTIVE,
                backdrop_blur_px: 0.0,
                backdrop_saturation: 1.0,
                fx_descriptor_start: 0,
                fx_descriptor_count: 1,
                ..NodeEffectExt::default()
            },
        );
        let (px_out, stats) = z_buf.render_with_stats(&mut headless, &mut ctx, 64, 64);
        assert_eq!(
            stats.draw_calls, 1,
            "zero-intensity glass ({label}) must stay in the single base pass (0 blur passes)"
        );
        let center = px_at(&px_out, 64, 32, 32);
        // Translucent 25% red over 0x203040 produces R ~ 80; an opaque 240/255 snap would produce R > 200.
        assert!(
            center[0] < 130,
            "zero-intensity glass ({label}) must keep translucent base fill instead of snapping opaque: got {center:?}"
        );
    }
}
