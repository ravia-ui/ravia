//! Exact `#[repr(C)]` ABI types, compile-time layout assertions, packet validation, and
//! unwind-safe FFI boundary helper shared between C# (`Ravia` / `Ravia.Gpu`) and `ravia_native`.

use std::ffi::c_void;
use std::mem::{align_of, offset_of, size_of};
use std::panic::UnwindSafe;

use crate::abi_m4b::{
    validate_icon_node, validate_ripples, validate_ripples_for_nodes, RippleEffect,
    ELEMENT_KIND_ICON,
};
use crate::abi_visual::{validate_visual_effects, VisualEffect};

/// Maximum nodes permitted in a single half of `FrameArena`.
pub const MAX_NODES: usize = 4096;

/// Maximum UTF-8 byte capacity in a single half of `FrameArena`
/// (`2,097,152 - 4096 * (256 + 24 + 32) - 64 * 32`).
pub const UTF8_CAPACITY_BYTES: usize = 817_152;

/// Sentinel index denoting no child, no sibling, or no root node.
pub const NONE_INDEX: u32 = u32::MAX;

/// Sentinel `ColorToken::palette_index` denoting an inline literal `0xRRGGBBAA` color.
pub const LITERAL_PALETTE_SENTINEL: u16 = 0xFFFF;

/// Flag bit inside `ColorToken::literal_rgba8` (when `palette_index < 64`) indicating that the low
/// byte (`0..=255`) scales the resolved theme palette color's alpha channel (`a * alpha / 255.0`).
pub const THEME_ALPHA_SCALE_FLAG: u32 = 0x0000_0100;

/// Number of perceptual sRGB `vec4<f32>` color slots in [`ThemePalette`].
pub const THEME_SLOT_COUNT: usize = 64;

/// Bitflag on [`Style::flags`] relaxing `HiDPI` edge snapping during active motion.
pub const STYLE_FLAG_ACTIVE_MOTION_NO_SNAP: u32 = 1 << 0;

/// Bitflag on [`Style::flags`] hoisting this subtree into the viewport overlay layer.
pub const STYLE_FLAG_OVERLAY_PORTAL: u32 = 1 << 1;

/// Bitflag on [`Style::flags`] trapping keyboard `Tab` traversal inside this overlay subtree.
pub const STYLE_FLAG_OVERLAY_FOCUS_TRAP: u32 = 1 << 2;

/// Bitflag on [`Style::flags`] enabling outside-click dismissal on this overlay subtree.
pub const STYLE_FLAG_OVERLAY_DISMISS_OUTSIDE: u32 = 1 << 3;

/// Bitflag on [`Style::flags`] occluding Pass-1 pointer hits underneath this overlay's bounds.
pub const STYLE_FLAG_OVERLAY_OCCLUDES_POINTER: u32 = 1 << 4;

/// Bitflag on [`Style::flags`] disabling text line wrapping (`Wrap::None`, single-line `<TextInput>`).
pub const STYLE_FLAG_TEXT_NO_WRAP: u32 = 1 << 5;

/// Bitflag on [`Style::flags`] truncating overflowing single-line text with an ellipsis (`…`).
pub const STYLE_FLAG_TEXT_ELLIPSIS: u32 = 1 << 12;

/// Bit shift of the 3-bit `ImageFit` discriminant packed inside [`Style::flags`].
pub const STYLE_FLAG_IMAGE_FIT_SHIFT: u32 = 6;

/// Bit mask of the 3-bit `ImageFit` discriminant packed inside [`Style::flags`].
pub const STYLE_FLAG_IMAGE_FIT_MASK: u32 = 0b111 << STYLE_FLAG_IMAGE_FIT_SHIFT;

/// Bit shift of the 3-bit `AspectRatioPreset` discriminant packed inside [`Style::flags`].
pub const STYLE_FLAG_ASPECT_RATIO_SHIFT: u32 = 13;

/// Bit mask of the 3-bit `AspectRatioPreset` discriminant packed inside [`Style::flags`].
pub const STYLE_FLAG_ASPECT_RATIO_MASK: u32 = 0b111 << STYLE_FLAG_ASPECT_RATIO_SHIFT;

/// Bitflag on [`Style::flags`] removing a node and its subtree from layout and rendering (`display: none`).
pub const STYLE_FLAG_DISPLAY_NONE: u32 = 1 << 16;

/// Aspect ratio preset: auto / unconstrained.
pub const ASPECT_RATIO_NONE: u8 = 0;

/// Aspect ratio preset: square (`1:1`, `aspect-square`).
pub const ASPECT_RATIO_SQUARE: u8 = 1;

/// Aspect ratio preset: widescreen video (`16:9`, `aspect-video`).
pub const ASPECT_RATIO_VIDEO: u8 = 2;

/// Aspect ratio preset: photo (`4:3`).
pub const ASPECT_RATIO_PHOTO: u8 = 3;

/// Aspect ratio preset: vertical portrait (`9:16`).
pub const ASPECT_RATIO_PORTRAIT: u8 = 4;

/// Image fit mode: stretch to fill the box (CSS `object-fit: fill` default).
pub const IMAGE_FIT_FILL: u8 = 0;

/// Image fit mode: scale uniformly to cover the box, cropping overflow.
pub const IMAGE_FIT_COVER: u8 = 1;

/// Image fit mode: scale uniformly to fit inside the box without cropping.
pub const IMAGE_FIT_CONTAIN: u8 = 2;

/// Image fit mode: render at natural pixel size centered in the box.
pub const IMAGE_FIT_NONE: u8 = 3;

/// Element kind: container or visual box.
pub const ELEMENT_KIND_CONTAINER: u8 = 0;

/// Element kind: leaf UTF-8 text.
pub const ELEMENT_KIND_TEXT: u8 = 1;

/// Element kind: leaf raster image referencing a native [`RaviaImageHandle`].
pub const ELEMENT_KIND_IMAGE: u8 = 2;

/// Element kind: container hosting an offscreen `wgpu` viewport texture ([`crate::abi_viewport::RaviaViewportHandle`])
/// with optional `.ravia` overlay children composited on top.
pub const ELEMENT_KIND_GPU_VIEWPORT: u8 = 3;

/// Element kind: container hosting a single-pass YUV video surface ([`crate::abi_video::RaviaVideoHandle`])
/// with optional `.ravia` overlay children composited on top.
pub const ELEMENT_KIND_VIDEO: u8 = 4;

/// Element kind: container punching an anti-aliased transparent hole (`alpha = 0`) for an OS-managed
/// underlay surface (e.g., hardware DRM video) with optional `.ravia` overlay children composited on top.
pub const ELEMENT_KIND_NATIVE_HOST: u8 = 5;

/// Native surface kind: Apple macOS / iOS `CAMetalLayer*`.
pub const SURFACE_KIND_CORE_ANIMATION_LAYER: u32 = 1;

/// Native surface kind: Android `ANativeWindow*` acquired from `SurfaceView`.
pub const SURFACE_KIND_ANDROID_NATIVE_WINDOW: u32 = 2;

/// Structured status codes returned by every `extern "C"` entrypoint.
#[repr(u32)]
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub enum RaviaStatus {
    /// Operation completed successfully.
    Ok = 0,
    /// Invalid scalar argument (e.g., zero dimensions or unknown enum value).
    InvalidArgument = 1,
    /// Required pointer argument was null or misaligned.
    NullPointer = 2,
    /// `FramePacket` failed structural validation (bounds, cycle, or root index).
    InvalidPacket = 3,
    /// Allocation or output buffer capacity check failed.
    OutOfMemory = 4,
    /// GPU adapter/device/pipeline initialization failed.
    GpuInitFailed = 5,
    /// Swapchain surface was lost or outdated.
    SurfaceLost = 6,
    /// Frame encoding or submission failed.
    RenderFailed = 7,
    /// A text node referenced invalid UTF-8 bytes.
    InvalidUtf8 = 8,
    /// Compressed image bytes were malformed or used an unsupported codec/pixel layout.
    ImageDecodeFailed = 9,
    /// Image dimensions or decoded byte size exceeded safety limits.
    ImageTooLarge = 10,
    /// Cached GPU frame instances/batches were invalidated (e.g., aggressive image cache trim); caller must run a full render.
    CacheInvalidated = 11,
    /// Custom WGSL shader compilation or render-pipeline validation failed.
    ShaderCompileFailed = 12,
    /// A viewport, pipeline, or GPU buffer handle was unknown or stale.
    InvalidHandle = 13,
    /// An offscreen viewport or video texture allocation would exceed the configured VRAM byte budget.
    BudgetExceeded = 14,
    /// Requested pixel format, hardware buffer import, or swapchain alpha mode is unsupported on this device.
    UnsupportedFormat = 15,
    /// An unexpected Rust panic was caught at the FFI boundary.
    InternalPanic = 255,
}

/// Dimension unit discriminant matching C# `Ravia.DimensionUnit`.
#[repr(u32)]
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub enum DimensionUnit {
    /// Automatic Flexbox sizing.
    Auto = 0,
    /// Logical pixels.
    Pixels = 1,
    /// Percentage (`0..100`).
    Percent = 2,
}

/// Inline non-boxing tagged union for Flexbox dimensions (`8` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct Dimension {
    /// Discriminant (`0` = Auto, `1` = Pixels, `2` = Percent).
    pub unit: u32,
    /// Numeric magnitude.
    pub value: f32,
}

/// Four-sided logical-pixel spacing or inset rect (`16` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct Edges {
    /// Top side (or `NaN` for auto inset).
    pub top: f32,
    /// Right side (or `NaN` for auto inset).
    pub right: f32,
    /// Bottom side (or `NaN` for auto inset).
    pub bottom: f32,
    /// Left side (or `NaN` for auto inset).
    pub left: f32,
}

/// Four-corner logical border radii (`16` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct Corners {
    /// Top-left corner radius.
    pub top_left: f32,
    /// Top-right corner radius.
    pub top_right: f32,
    /// Bottom-right corner radius.
    pub bottom_right: f32,
    /// Bottom-left corner radius.
    pub bottom_left: f32,
}

/// Blittable color token referencing a [`ThemePalette`] slot (`0..63`) or inline literal `0xRRGGBBAA` (`8` bytes).
#[repr(C)]
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub struct ColorToken {
    /// Palette index (`0..63`) or [`LITERAL_PALETTE_SENTINEL`] (`0xFFFF`).
    pub palette_index: u16,
    /// Reserved alignment padding.
    pub reserved: u16,
    /// Packed `0xRRGGBBAA` literal color.
    pub literal_rgba8: u32,
}

impl ColorToken {
    /// Returns `true` when this token definitely resolves to an opaque or translucent non-transparent color.
    #[must_use]
    pub const fn is_visible(self) -> bool {
        if self.palette_index == LITERAL_PALETTE_SENTINEL {
            (self.literal_rgba8 & 0xFF) != 0
        } else {
            self.palette_index != 0
                && (self.palette_index as usize) < THEME_SLOT_COUNT
                && ((self.literal_rgba8 & THEME_ALPHA_SCALE_FLAG) == 0
                    || (self.literal_rgba8 & 0xFF) != 0)
        }
    }

    /// Encodes the palette index into an 8-bit GPU uniform tag (`0..63` or `255` for literal).
    #[must_use]
    pub const fn gpu_palette_tag(self) -> u32 {
        if (self.palette_index as usize) < THEME_SLOT_COUNT {
            self.palette_index as u32
        } else {
            255
        }
    }
}

/// Perceptual sRGB GPU theme palette (`1,024` bytes, align `4`, `64 × vec4<f32>`).
#[repr(C)]
#[derive(Copy, Clone, Debug, bytemuck::Pod, bytemuck::Zeroable)]
pub struct ThemePalette {
    /// Sixty-four perceptual sRGB `[r, g, b, a]` slots (`Slot 0` = Transparent).
    pub colors: [[f32; 4]; THEME_SLOT_COUNT],
}

impl Default for ThemePalette {
    fn default() -> Self {
        let mut colors = [[0.0_f32; 4]; THEME_SLOT_COUNT];
        // Default readable white text in slot 6 if caller has not pushed a theme yet.
        colors[6] = [1.0, 1.0, 1.0, 1.0];
        Self { colors }
    }
}

/// Blittable Flexbox, typography, border, and shadow style descriptor (`212` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct Style {
    /// `FlexDirection` (`0` Row, `1` Column, `2` `RowReverse`, `3` `ColumnReverse`).
    pub direction: u8,
    /// `JustifyContent` (`0..=5`).
    pub justify_content: u8,
    /// `AlignItems` (`0..=3`).
    pub align_items: u8,
    /// `FlexWrap` (`0..=2`).
    pub flex_wrap: u8,
    /// `PositionMode` (`0` Relative, `1` Absolute).
    pub position: u8,
    /// `OverflowMode` (`0` Visible, `1` Clip, `2` Scroll).
    pub overflow: u8,
    /// CSS font weight (`400`, `600`, `700`, etc.).
    pub font_weight: u16,
    /// Preferred width.
    pub width: Dimension,
    /// Preferred height.
    pub height: Dimension,
    /// Minimum width.
    pub min_width: Dimension,
    /// Minimum height.
    pub min_height: Dimension,
    /// Maximum width.
    pub max_width: Dimension,
    /// Maximum height.
    pub max_height: Dimension,
    /// Inner padding.
    pub padding: Edges,
    /// Outer margin.
    pub margin: Edges,
    /// Inset (`NaN` = `Auto`).
    pub inset: Edges,
    /// Flex grow factor.
    pub flex_grow: f32,
    /// Flex shrink factor.
    pub flex_shrink: f32,
    /// Flex basis.
    pub flex_basis: Dimension,
    /// Vertical gap between rows.
    pub gap_row: f32,
    /// Horizontal gap between columns.
    pub gap_column: f32,
    /// Per-corner border radii.
    pub border_radius: Corners,
    /// Uniform border thickness in logical pixels.
    pub border_width: f32,
    /// Font size in logical pixels.
    pub font_size: f32,
    /// Line height in logical pixels (`<= 0` => auto `1.35 * font_size`).
    pub line_height: f32,
    /// Bitflags ([`STYLE_FLAG_ACTIVE_MOTION_NO_SNAP`]).
    pub flags: u32,
    /// Background fill token.
    pub background: ColorToken,
    /// Border stroke token.
    pub border_color: ColorToken,
    /// Text foreground token.
    pub text_color: ColorToken,
    /// Shadow horizontal offset.
    pub shadow_offset_x: f32,
    /// Shadow vertical offset.
    pub shadow_offset_y: f32,
    /// Shadow Gaussian blur radius.
    pub shadow_blur: f32,
    /// Shadow spread radius.
    pub shadow_spread: f32,
    /// Shadow color token.
    pub shadow_color: ColorToken,
    /// Per-axis Y overflow (`0` Inherit `overflow`, `1` Visible, `2` Clip, `3` Scroll).
    pub overflow_y: u8,
    /// `OverlayPlacement` (`0..=9`).
    pub overlay_placement: u8,
    /// Signed logical pixel offset between overlay and its anchor box.
    pub overlay_offset_px: i16,
}

impl Style {
    /// Effective horizontal overflow mode (`0` Visible, `1` Clip, `2` Scroll).
    #[must_use]
    pub const fn effective_overflow_x(&self) -> u8 {
        match self.overflow {
            1 => 1,
            2 => 2,
            _ => 0,
        }
    }

    /// Effective vertical overflow mode (`0` Visible, `1` Clip, `2` Scroll).
    #[must_use]
    pub const fn effective_overflow_y(&self) -> u8 {
        match self.overflow_y {
            1 => 0,
            2 => 1,
            3 => 2,
            _ => self.effective_overflow_x(),
        }
    }

    /// Extracts the `ImageFit` discriminant from [`Style::flags`] bits `6..=8`
    /// (`0` = Fill, `1` = Cover, `2` = Contain, `3` = None).
    #[must_use]
    pub const fn image_fit(&self) -> u8 {
        let raw = ((self.flags & STYLE_FLAG_IMAGE_FIT_MASK) >> STYLE_FLAG_IMAGE_FIT_SHIFT) as u8;
        if raw <= IMAGE_FIT_NONE {
            raw
        } else {
            IMAGE_FIT_FILL
        }
    }

    /// Extracts the optional aspect ratio (`width / height`) from [`Style::flags`] bits `13..=15`.
    #[must_use]
    pub const fn aspect_ratio(&self) -> Option<f32> {
        let raw =
            ((self.flags & STYLE_FLAG_ASPECT_RATIO_MASK) >> STYLE_FLAG_ASPECT_RATIO_SHIFT) as u8;
        match raw {
            ASPECT_RATIO_SQUARE => Some(1.0),
            ASPECT_RATIO_VIDEO => Some(16.0 / 9.0),
            ASPECT_RATIO_PHOTO => Some(4.0 / 3.0),
            ASPECT_RATIO_PORTRAIT => Some(9.0 / 16.0),
            _ => None,
        }
    }
}

/// Generation-tagged native image handle (`8` bytes, align `4`) packed into
/// [`ElementNode::text_utf8_offset`] (`id`) and [`ElementNode::text_utf8_length`] (`generation`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq, Hash, Ord, PartialOrd)]
pub struct RaviaImageHandle {
    /// Non-zero slot identifier (`0` = none / placeholder).
    pub id: u32,
    /// Monotonic generation tag preventing stale-handle aliasing across evictions.
    pub generation: u32,
}

impl RaviaImageHandle {
    /// Sentinel empty handle denoting no uploaded image (render placeholder only).
    pub const NONE: Self = Self {
        id: 0,
        generation: 0,
    };

    /// Returns `true` when this handle refers to a non-zero slot and generation.
    #[must_use]
    pub const fn is_valid(self) -> bool {
        self.id != 0 && self.generation != 0
    }
}

/// Metadata returned by stateless [`crate::ravia_image_decode`] (`16` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaDecodedImageInfo {
    /// Original EXIF-oriented natural width in pixels.
    pub natural_width: u32,
    /// Original EXIF-oriented natural height in pixels.
    pub natural_height: u32,
    /// Decoded (possibly subsampled) width in pixels ready for GPU upload.
    pub decoded_width: u32,
    /// Decoded (possibly subsampled) height in pixels ready for GPU upload.
    pub decoded_height: u32,
}

/// Telemetry returned by GPU image cache queries (`32` bytes, align `8`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaImageCacheStats {
    /// Total resident GPU bytes (lazy shelf atlas when allocated + standalone textures).
    pub resident_bytes: u64,
    /// Configured byte budget (`MaxImageCacheBytes`).
    pub budget_bytes: u64,
    /// Number of tiles currently resident in the `2048×2048` shelf atlas.
    pub atlas_image_count: u32,
    /// Number of standalone `> 256px` textures currently resident.
    pub standalone_image_count: u32,
    /// `1` if the lazy `2048×2048` shelf atlas is currently allocated on the GPU, `0` if `1×1` placeholder.
    pub atlas_allocated: u32,
    /// Reserved alignment padding.
    pub reserved: u32,
}

/// Flat-array scene graph node (`256` bytes, align `4` — exact `4 × 64B` cache-line multiple).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct ElementNode {
    /// Element kind (`0` = Container, `1` = Text).
    pub kind: u8,
    /// Hit-testing and focus interaction bitflags (`InteractionFlags`).
    pub interaction_flags: u8,
    /// Component-local 1-based event handler slot (`0` = none).
    pub event_slot_id: u16,
    /// First child index or [`NONE_INDEX`].
    pub first_child_index: u32,
    /// Next sibling index or [`NONE_INDEX`].
    pub next_sibling_index: u32,
    /// Direct child count.
    pub child_count: u32,
    /// Byte offset into UTF-8 slab.
    pub text_utf8_offset: u32,
    /// Byte length into UTF-8 slab.
    pub text_utf8_length: u32,
    /// Owning component identifier.
    pub component_id: u32,
    /// Stable reconciliation key.
    pub stable_key: u32,
    /// Horizontal scroll translation subtracted from descendant coordinates (logical points).
    pub scroll_offset_x: f32,
    /// Vertical scroll translation subtracted from descendant coordinates (logical points).
    pub scroll_offset_y: f32,
    /// Anchor node index for [`STYLE_FLAG_OVERLAY_PORTAL`] nodes, or [`NONE_INDEX`].
    pub overlay_anchor_index: u32,
    /// Inline visual and Flexbox style (`212` bytes).
    pub style: Style,
}

impl ElementNode {
    /// Returns the packed [`RaviaImageHandle`] for [`ELEMENT_KIND_IMAGE`] nodes.
    #[must_use]
    pub const fn image_handle(&self) -> RaviaImageHandle {
        RaviaImageHandle {
            id: self.text_utf8_offset,
            generation: self.text_utf8_length,
        }
    }

    /// Returns the packed [`crate::abi_viewport::RaviaViewportHandle`] for [`ELEMENT_KIND_GPU_VIEWPORT`] nodes.
    #[must_use]
    pub const fn viewport_handle(&self) -> crate::abi_viewport::RaviaViewportHandle {
        crate::abi_viewport::RaviaViewportHandle {
            id: self.text_utf8_offset,
            generation: self.text_utf8_length,
        }
    }

    /// Returns the packed [`crate::abi_video::RaviaVideoHandle`] for [`ELEMENT_KIND_VIDEO`] nodes.
    #[must_use]
    pub const fn video_handle(&self) -> crate::abi_video::RaviaVideoHandle {
        crate::abi_video::RaviaVideoHandle {
            id: self.text_utf8_offset,
            generation: self.text_utf8_length,
        }
    }

    /// Returns the packed native underlay host slot ID for [`ELEMENT_KIND_NATIVE_HOST`] nodes.
    #[must_use]
    pub const fn native_host_id(&self) -> u32 {
        self.text_utf8_offset
    }
}

/// Computed global logical bounding box written back into `FrameArena` (`24` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq)]
pub struct LayoutBox {
    /// Global logical X coordinate.
    pub x: f32,
    /// Global logical Y coordinate.
    pub y: f32,
    /// Computed logical width.
    pub width: f32,
    /// Computed logical height.
    pub height: f32,
    /// Measured content width.
    pub content_width: f32,
    /// Measured content height.
    pub content_height: f32,
}

/// Zero-copy FFI descriptor pointing into the active half of `FrameArena` (`80` bytes, align `8`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct FramePacket {
    /// Pointer to `ElementNode[node_count]`.
    pub nodes: *const ElementNode,
    /// Pointer to `LayoutBox[node_count]` writeback buffer.
    pub layout_boxes_out: *mut LayoutBox,
    /// Pointer to contiguous UTF-8 text slab.
    pub utf8_bytes: *const u8,
    /// Pointer to `VisualEffect[visual_effect_count]` side-table.
    pub visual_effects: *const VisualEffect,
    /// Active node count (`<= 4096`).
    pub node_count: u32,
    /// Active UTF-8 byte count (`<= 817,152`).
    pub utf8_byte_count: u32,
    /// Active [`VisualEffect`] side-table entry count (`<= 4095`).
    pub visual_effect_count: u32,
    /// Root node index (or [`NONE_INDEX`] when empty).
    pub root_node_index: u32,
    /// Logical viewport width.
    pub logical_width: f32,
    /// Logical viewport height.
    pub logical_height: f32,
    /// Per-window DPI scale factor.
    pub dpi_scale: f32,
    /// Reserved alignment padding.
    pub reserved: u32,
    /// Pointer to `RippleEffect[ripple_count]` side-table (offset `64`).
    pub ripples: *const RippleEffect,
    /// Active [`RippleEffect`] side-table entry count (`<= 64`, offset `72`).
    pub ripple_count: u32,
    /// Reserved alignment padding (offset `76`).
    pub reserved2: u32,
}

/// Native window surface descriptor (`40` bytes, align `8`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct RaviaSurfaceDesc {
    /// Primary OS surface handle (e.g., `CAMetalLayer*` on macOS).
    pub native_handle_primary: *mut c_void,
    /// Secondary OS handle (unused on macOS, reserved for Wayland/X11/Win32).
    pub native_handle_secondary: *mut c_void,
    /// Surface kind (`1` = `CoreAnimationLayer`).
    pub kind: u32,
    /// Present mode (`0` = `FifoVsync`, `1` = `Immediate`).
    pub present_mode: u32,
    /// Initial physical surface width in pixels.
    pub physical_width: u32,
    /// Initial physical surface height in pixels.
    pub physical_height: u32,
    /// Initial DPI scale factor.
    pub dpi_scale: f32,
    /// Reserved alignment padding.
    pub reserved: u32,
}

/// Telemetry returned by GPU render calls (`16` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaRenderStats {
    /// Number of instanced GPU draw calls executed in the frame.
    pub draw_calls: u32,
    /// Total primitive instances submitted (shadows + quads + glyphs).
    pub instance_count: u32,
    /// Number of glyph sprite instances submitted.
    pub glyph_count: u32,
    /// Approximate occupied bytes in the glyph atlas.
    pub atlas_used_bytes: u32,
}

// Compile-time ABI layout parity assertions against C# `[StructLayout(LayoutKind.Sequential)]`.
const _: () = {
    assert!(size_of::<Dimension>() == 8);
    assert!(align_of::<Dimension>() == 4);
    assert!(size_of::<Edges>() == 16);
    assert!(align_of::<Edges>() == 4);
    assert!(size_of::<Corners>() == 16);
    assert!(align_of::<Corners>() == 4);
    assert!(size_of::<ColorToken>() == 8);
    assert!(align_of::<ColorToken>() == 4);
    assert!(size_of::<ThemePalette>() == 1024);
    assert!(align_of::<ThemePalette>() == 4);
    assert!(size_of::<Style>() == 212);
    assert!(align_of::<Style>() == 4);
    assert!(offset_of!(Style, width) == 8);
    assert!(offset_of!(Style, padding) == 56);
    assert!(offset_of!(Style, inset) == 88);
    assert!(offset_of!(Style, flex_grow) == 104);
    assert!(offset_of!(Style, border_radius) == 128);
    assert!(offset_of!(Style, background) == 160);
    assert!(offset_of!(Style, shadow_offset_x) == 184);
    assert!(offset_of!(Style, shadow_color) == 200);
    assert!(offset_of!(Style, overflow_y) == 208);
    assert!(offset_of!(Style, overlay_placement) == 209);
    assert!(offset_of!(Style, overlay_offset_px) == 210);
    assert!(size_of::<ElementNode>() == 256);
    assert!(align_of::<ElementNode>() == 4);
    assert!(offset_of!(ElementNode, interaction_flags) == 1);
    assert!(offset_of!(ElementNode, event_slot_id) == 2);
    assert!(offset_of!(ElementNode, first_child_index) == 4);
    assert!(offset_of!(ElementNode, scroll_offset_x) == 32);
    assert!(offset_of!(ElementNode, scroll_offset_y) == 36);
    assert!(offset_of!(ElementNode, overlay_anchor_index) == 40);
    assert!(offset_of!(ElementNode, style) == 44);
    assert!(size_of::<LayoutBox>() == 24);
    assert!(align_of::<LayoutBox>() == 4);
    assert!(size_of::<FramePacket>() == 80);
    assert!(align_of::<FramePacket>() == 8);
    assert!(offset_of!(FramePacket, visual_effects) == 24);
    assert!(offset_of!(FramePacket, node_count) == 32);
    assert!(offset_of!(FramePacket, visual_effect_count) == 40);
    assert!(offset_of!(FramePacket, dpi_scale) == 56);
    assert!(offset_of!(FramePacket, ripples) == 64);
    assert!(offset_of!(FramePacket, ripple_count) == 72);
    assert!(size_of::<RaviaSurfaceDesc>() == 40);
    assert!(align_of::<RaviaSurfaceDesc>() == 8);
    assert!(offset_of!(RaviaSurfaceDesc, kind) == 16);
    assert!(offset_of!(RaviaSurfaceDesc, dpi_scale) == 32);
    assert!(size_of::<RaviaRenderStats>() == 16);
    assert!(align_of::<RaviaRenderStats>() == 4);
    assert!(size_of::<RaviaImageHandle>() == 8);
    assert!(align_of::<RaviaImageHandle>() == 4);
    assert!(size_of::<RaviaDecodedImageInfo>() == 16);
    assert!(align_of::<RaviaDecodedImageInfo>() == 4);
    assert!(size_of::<RaviaImageCacheStats>() == 32);
    assert!(align_of::<RaviaImageCacheStats>() == 8);
};

/// Validated, safe Rust view over a caller-provided [`FramePacket`].
pub struct ValidatedFramePacket<'a> {
    /// Validated flat slice of scene nodes.
    pub nodes: &'a [ElementNode],
    /// Mutable slice where global logical [`LayoutBox`] bounds are written back.
    pub layout_boxes_out: &'a mut [LayoutBox],
    /// Validated UTF-8 slab bytes.
    pub utf8_bytes: &'a [u8],
    /// Validated [`VisualEffect`] side-table entries.
    pub visual_effects: &'a [VisualEffect],
    /// Validated [`RippleEffect`] side-table entries.
    pub ripples: &'a [RippleEffect],
    /// Validated root node index (or [`NONE_INDEX`] when `nodes` is empty).
    pub root_node_index: u32,
    /// Viewport logical width.
    pub logical_width: f32,
    /// Viewport logical height.
    pub logical_height: f32,
    /// Per-window DPI scale factor.
    pub dpi_scale: f32,
}

impl ValidatedFramePacket<'_> {
    /// Returns the validated UTF-8 text slice for `node`.
    #[must_use]
    pub fn node_text(&self, node: &ElementNode) -> &str {
        if node.text_utf8_length == 0 {
            return "";
        }
        let start = node.text_utf8_offset as usize;
        let end = start + node.text_utf8_length as usize;
        self.utf8_bytes
            .get(start..end)
            .and_then(|bytes| std::str::from_utf8(bytes).ok())
            .unwrap_or("")
    }
}

/// Validates a raw FFI [`FramePacket`] pointer in linear `O(N)` time with zero heap allocations.
///
/// # Safety
/// If `packet` is non-null and its sub-pointers are non-null, the caller must guarantee that the
/// memory spans `[nodes .. nodes + node_count]`, `[layout_boxes_out .. + node_count]`, and
/// `[utf8_bytes .. + utf8_byte_count]` remain valid and exclusively writable (`layout_boxes_out`)
/// for the lifetime `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::NullPointer`], [`RaviaStatus::InvalidArgument`],
/// [`RaviaStatus::InvalidPacket`], or [`RaviaStatus::InvalidUtf8`] if validation fails.
pub unsafe fn validate_frame_packet<'a>(
    packet: *const FramePacket,
) -> Result<ValidatedFramePacket<'a>, RaviaStatus> {
    if packet.is_null() || !(packet as usize).is_multiple_of(align_of::<FramePacket>()) {
        return Err(RaviaStatus::NullPointer);
    }

    // SAFETY: Non-null and aligned pointer checked immediately above; caller guarantees lifetime `'a`.
    let raw = unsafe { &*packet };

    if !raw.logical_width.is_finite()
        || raw.logical_width < 0.0
        || !raw.logical_height.is_finite()
        || raw.logical_height < 0.0
        || !raw.dpi_scale.is_finite()
        || raw.dpi_scale <= 0.0
    {
        return Err(RaviaStatus::InvalidArgument);
    }

    let node_count = raw.node_count as usize;
    let utf8_count = raw.utf8_byte_count as usize;
    if node_count > MAX_NODES || utf8_count > UTF8_CAPACITY_BYTES {
        return Err(RaviaStatus::InvalidPacket);
    }

    let utf8_bytes = if utf8_count == 0 {
        &[]
    } else {
        if raw.utf8_bytes.is_null() {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null pointer and caller guarantees `utf8_count` readable bytes for `'a`.
        unsafe { std::slice::from_raw_parts(raw.utf8_bytes, utf8_count) }
    };

    // Validate `visual_effects` and `ripples` before the `node_count == 0` early return.
    // SAFETY: Caller upholds lifetime `'a` for `visual_effects[..visual_effect_count]` and `ripples[..ripple_count]`.
    let visual_effects =
        unsafe { validate_visual_effects(raw.visual_effects, raw.visual_effect_count)? };
    let ripples = unsafe { validate_ripples(raw.ripples, raw.ripple_count)? };

    if node_count == 0 {
        if !ripples.is_empty() {
            return Err(RaviaStatus::InvalidPacket);
        }
        return Ok(ValidatedFramePacket {
            nodes: &[],
            layout_boxes_out: &mut [],
            utf8_bytes,
            visual_effects,
            ripples,
            root_node_index: NONE_INDEX,
            logical_width: raw.logical_width,
            logical_height: raw.logical_height,
            dpi_scale: raw.dpi_scale,
        });
    }

    if raw.nodes.is_null()
        || !(raw.nodes as usize).is_multiple_of(align_of::<ElementNode>())
        || raw.layout_boxes_out.is_null()
        || !(raw.layout_boxes_out as usize).is_multiple_of(align_of::<LayoutBox>())
    {
        return Err(RaviaStatus::NullPointer);
    }

    if (raw.root_node_index as usize) >= node_count {
        return Err(RaviaStatus::InvalidPacket);
    }

    // Verify byte-range disjointness before creating `&mut [LayoutBox]` to prevent aliasing UB.
    validate_packet_buffers_disjoint(raw, node_count, utf8_count, visual_effects.len(), ripples)?;

    // SAFETY: Non-null, aligned, disjoint pointers checked above; caller grants exclusive writeback.
    let nodes = unsafe { std::slice::from_raw_parts(raw.nodes, node_count) };
    // SAFETY: Non-null, aligned, disjoint writeback pointer checked above; caller grants exclusive access.
    let layout_boxes_out =
        unsafe { std::slice::from_raw_parts_mut(raw.layout_boxes_out, node_count) };

    validate_scene_tree(nodes, utf8_bytes, visual_effects.len(), raw.root_node_index)?;

    Ok(ValidatedFramePacket {
        nodes,
        layout_boxes_out,
        utf8_bytes,
        visual_effects,
        ripples,
        root_node_index: raw.root_node_index,
        logical_width: raw.logical_width,
        logical_height: raw.logical_height,
        dpi_scale: raw.dpi_scale,
    })
}

fn validate_packet_buffers_disjoint(
    raw: &FramePacket,
    node_count: usize,
    utf8_count: usize,
    visual_effect_count: usize,
    ripples: &[RippleEffect],
) -> Result<(), RaviaStatus> {
    let nodes_bytes = node_count
        .checked_mul(size_of::<ElementNode>())
        .ok_or(RaviaStatus::InvalidPacket)?;
    let layout_bytes = node_count
        .checked_mul(size_of::<LayoutBox>())
        .ok_or(RaviaStatus::InvalidPacket)?;
    let layout_addr = raw.layout_boxes_out as usize;
    if ranges_overlap_or_wrap(layout_addr, layout_bytes, raw.nodes as usize, nodes_bytes) {
        return Err(RaviaStatus::InvalidPacket);
    }
    if utf8_count > 0
        && ranges_overlap_or_wrap(
            layout_addr,
            layout_bytes,
            raw.utf8_bytes as usize,
            utf8_count,
        )
    {
        return Err(RaviaStatus::InvalidPacket);
    }
    if visual_effect_count > 0 {
        let fx_bytes = visual_effect_count
            .checked_mul(size_of::<VisualEffect>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(
            layout_addr,
            layout_bytes,
            raw.visual_effects as usize,
            fx_bytes,
        ) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    validate_ripples_for_nodes(ripples, raw.ripples, layout_addr, layout_bytes, node_count)
}

const fn ranges_overlap_or_wrap(
    a_start: usize,
    a_len: usize,
    b_start: usize,
    b_len: usize,
) -> bool {
    let (Some(a_end), Some(b_end)) = (a_start.checked_add(a_len), b_start.checked_add(b_len))
    else {
        return true;
    };
    a_start < b_end && b_start < a_end
}

fn validate_scene_tree(
    nodes: &[ElementNode],
    utf8_bytes: &[u8],
    visual_effect_count: usize,
    root_node_index: u32,
) -> Result<(), RaviaStatus> {
    const MAX_TREE_DEPTH: u16 = 128;

    let node_count = nodes.len();
    let utf8_count = utf8_bytes.len();
    let mut visited = [0_u64; MAX_NODES / 64];
    let mut visited_count: usize = 0;
    // Pack `(depth << 16) | node_index` into `u32` (`MAX_NODES == 4096`, `MAX_TREE_DEPTH == 128`)
    // so the iterative validation stack stays <= 16 KiB with zero heap allocation.
    let mut stack = [0_u32; MAX_NODES];
    let mut sp: usize = 0;

    if (nodes[root_node_index as usize].style.flags & STYLE_FLAG_OVERLAY_PORTAL) != 0 {
        return Err(RaviaStatus::InvalidPacket);
    }

    stack[sp] = root_node_index & 0xFFFF;
    sp += 1;

    while sp > 0 {
        sp -= 1;
        let packed = stack[sp];
        let idx = (packed & 0xFFFF) as usize;
        let depth = (packed >> 16) as u16;
        if idx >= node_count || depth > MAX_TREE_DEPTH {
            return Err(RaviaStatus::InvalidPacket);
        }
        let word = idx / 64;
        let bit = 1_u64 << (idx % 64);
        if (visited[word] & bit) != 0 {
            return Err(RaviaStatus::InvalidPacket);
        }
        visited[word] |= bit;
        visited_count += 1;

        let node = &nodes[idx];
        if node.kind > ELEMENT_KIND_ICON
            || node.style.overflow > 2
            || node.style.overflow_y > 3
            || node.style.overlay_placement > 11
            || (node.style.visual_effect_index() as usize) > visual_effect_count
        {
            return Err(RaviaStatus::InvalidPacket);
        }
        if node.overlay_anchor_index != NONE_INDEX
            && ((node.overlay_anchor_index as usize) >= node_count
                || node.overlay_anchor_index as usize == idx)
        {
            return Err(RaviaStatus::InvalidPacket);
        }
        if node.kind == ELEMENT_KIND_TEXT {
            if node.first_child_index != NONE_INDEX {
                return Err(RaviaStatus::InvalidPacket);
            }
            if node.text_utf8_length > 0 {
                let start = node.text_utf8_offset as usize;
                let len = node.text_utf8_length as usize;
                let end = start.checked_add(len).ok_or(RaviaStatus::InvalidPacket)?;
                if end > utf8_count {
                    return Err(RaviaStatus::InvalidPacket);
                }
                if std::str::from_utf8(&utf8_bytes[start..end]).is_err() {
                    return Err(RaviaStatus::InvalidUtf8);
                }
            }
        } else if node.kind == ELEMENT_KIND_ICON {
            validate_icon_node(node, utf8_bytes)?;
        } else if node.kind == ELEMENT_KIND_IMAGE && node.first_child_index != NONE_INDEX {
            return Err(RaviaStatus::InvalidPacket);
        }

        let mut child = node.first_child_index;
        let mut seen_children = 0_usize;
        let next_depth = depth.saturating_add(1);
        while child != NONE_INDEX {
            if (child as usize) >= node_count
                || seen_children >= node_count
                || sp >= MAX_NODES
                || next_depth > MAX_TREE_DEPTH
            {
                return Err(RaviaStatus::InvalidPacket);
            }
            stack[sp] = (u32::from(next_depth) << 16) | (child & 0xFFFF);
            sp += 1;
            seen_children += 1;
            child = nodes[child as usize].next_sibling_index;
        }
        if seen_children != node.child_count as usize {
            return Err(RaviaStatus::InvalidPacket);
        }
    }

    // Reject disconnected/orphan subgraphs so `layout.rs` never sees unvalidated sibling cycles.
    if visited_count != node_count {
        return Err(RaviaStatus::InvalidPacket);
    }

    Ok(())
}

/// Shared unwind-safe FFI barrier trapping panics and converting them to [`RaviaStatus::InternalPanic`].
pub fn ffi_catch<F>(f: F) -> RaviaStatus
where
    F: FnOnce() -> Result<(), RaviaStatus> + UnwindSafe,
{
    match std::panic::catch_unwind(f) {
        Ok(Ok(())) => RaviaStatus::Ok,
        Ok(Err(status)) => status,
        Err(_) => RaviaStatus::InternalPanic,
    }
}
