//! Exact `#[repr(C)]` ABI types, constants, compile-time layout assertions, and `O(N)` validators
//! for `M5b.1` (`ELEMENT_KIND_CANVAS`, `CanvasCommand`, `CanvasPoint`, `CursorStyle` flags).

use std::mem::{align_of, offset_of, size_of};

use crate::abi::{ColorToken, ElementNode, FramePacket, RaviaStatus};
use crate::abi_m5a::NodeExt;
use crate::abi_validate::ranges_overlap_or_wrap;

/// Element kind: 2D vector `<Canvas>` container referencing a contiguous [`CanvasCommand`] slice
/// with optional `.ravia` overlay children composited on top.
pub const ELEMENT_KIND_CANVAS: u8 = 8;

/// Maximum [`CanvasCommand`] side-table entries per half-arena (`2048 × 64 B = 131,072 B`).
pub const MAX_CANVAS_COMMANDS: usize = 2048;

/// Maximum [`CanvasPoint`] side-table entries per half-arena (`8192 × 8 B = 65,536 B`).
pub const MAX_CANVAS_POINTS: usize = 8192;

/// Maximum nested clip depth allowed within a single `<Canvas>` command slice.
pub const MAX_CANVAS_CLIP_DEPTH: usize = 16;

/// Maximum nested affine transform depth allowed within a single `<Canvas>` command slice.
pub const MAX_CANVAS_TRANSFORM_DEPTH: usize = 16;

/// Maximum fill/stroke gradient index allowed in `CanvasCommand` (`1..=512`, matching `MAX_GRADIENTS`).
pub const MAX_CANVAS_GRADIENT_INDEX: usize = 512;

/// Canvas draw op: rounded/sharp rectangle (`params = [x, y, w, h, r_tl, r_tr, r_br, r_bl, stroke_w]`).
pub const CANVAS_OP_RECT: u8 = 1;
/// Canvas draw op: oval/ellipse/circle (`params = [x, y, w, h, stroke_w, 0, 0, 0, 0]`).
pub const CANVAS_OP_OVAL: u8 = 2;
/// Canvas draw op: solid line segment (`params = [x0, y0, x1, y1, stroke_w, 0, 0, 0, 0]`).
pub const CANVAS_OP_LINE: u8 = 3;
/// Canvas draw op: dashed line segment (`params = [x0, y0, x1, y1, stroke_w, dash, gap, phase, halo_w]`).
pub const CANVAS_OP_DASHED_LINE: u8 = 4;
/// Canvas draw op: dashed rounded-rect outline (`params = [x, y, w, h, radius, stroke_w, dash, gap, phase]`).
pub const CANVAS_OP_DASHED_RECT: u8 = 5;
/// Canvas draw op: stroked polyline referencing `canvas_points[u0 .. u0 + u1]` (`params = [stroke_w, dash, gap, phase, ...]`).
pub const CANVAS_OP_POLYLINE: u8 = 6;
/// Canvas draw op: sub-rect image blit (`u0 = image_id`, `u1 = image_gen`, `params = [dx, dy, dw, dh, sx, sy, sw, sh, radius]`).
pub const CANVAS_OP_IMAGE_RECT: u8 = 7;
/// Canvas clip op: push local clip rectangle (`params = [x, y, w, h, ...]`).
pub const CANVAS_OP_PUSH_CLIP_RECT: u8 = 8;
/// Canvas clip op: push local rounded clip rectangle (`params = [x, y, w, h, r_tl, r_tr, r_br, r_bl, 0]`).
pub const CANVAS_OP_PUSH_CLIP_ROUNDED_RECT: u8 = 9;
/// Canvas clip op: pop innermost clip rectangle or rounded clip.
pub const CANVAS_OP_POP_CLIP: u8 = 10;
/// Canvas draw op: filled and/or stroked Bezier vector path (`u0..u0+u1` verb packets in `canvas_points`).
pub const CANVAS_OP_PATH: u8 = 11;
/// Canvas draw op: direct UTF-8 text (`u0..u0+u1` in `utf8_bytes`, `BiDi` + OS font fallback).
pub const CANVAS_OP_TEXT: u8 = 12;
/// Canvas transform op: push logical 2D affine `[m00, m01, m10, m11, tx, ty]` (`params[0..6]`).
pub const CANVAS_OP_PUSH_TRANSFORM: u8 = 13;
/// Canvas transform op: pop innermost canvas-local 2D affine transform.
pub const CANVAS_OP_POP_TRANSFORM: u8 = 14;

/// [`CanvasCommand::flags`] bit 0: use round caps (and round joins for polylines).
pub const CANVAS_FLAG_ROUND_CAPS_JOINS: u8 = 1 << 0;
/// [`CanvasCommand::flags`] bit 0 on [`CANVAS_OP_TEXT`]: ignore `packet.os_text_scale`.
pub const CANVAS_TEXT_FLAG_IGNORE_OS_SCALE: u8 = 1 << 0;
/// [`CanvasCommand::flags`] bit 1: close polyline loop from last point back to first point.
pub const CANVAS_FLAG_CLOSED_POLYLINE: u8 = 1 << 1;
/// [`CanvasCommand::flags`] bit 2: draw contrast halo behind dashed line/rect using `stroke_color`.
pub const CANVAS_FLAG_HAS_STROKE_HALO: u8 = 1 << 2;
/// [`CanvasCommand::flags`] bit 3: fill interior using `color` (`Rect`/`Oval`/`Path`).
pub const CANVAS_FLAG_FILL_ACTIVE: u8 = 1 << 3;
/// [`CanvasCommand::flags`] bit 4: stroke outline using `stroke_color` (`Rect`/`Oval`/`Path`).
pub const CANVAS_FLAG_STROKE_ACTIVE: u8 = 1 << 4;
/// [`CanvasCommand::flags`] bit 5: stroke path with dash pattern (`params[2..=4]`).
pub const CANVAS_FLAG_HAS_DASH: u8 = 1 << 5;

/// Wire path verb tag (`MoveTo`, 1 trailing point).
pub const CANVAS_PATH_VERB_MOVE_TO: u32 = 1;
/// Wire path verb tag (`LineTo`, 1 trailing point).
pub const CANVAS_PATH_VERB_LINE_TO: u32 = 2;
/// Wire path verb tag (`QuadTo`, 2 trailing points).
pub const CANVAS_PATH_VERB_QUAD_TO: u32 = 3;
/// Wire path verb tag (`CubicTo`, 3 trailing points).
pub const CANVAS_PATH_VERB_CUBIC_TO: u32 = 4;
/// Wire path verb tag (`Close`, 0 trailing points).
pub const CANVAS_PATH_VERB_CLOSE: u32 = 5;

/// Hardware blend mode `0`: Porter-Duff `SrcOver`.
pub const CANVAS_BLEND_SRC_OVER: u8 = 0;
/// Hardware blend mode `1`: premultiplied `Multiply`.
pub const CANVAS_BLEND_MULTIPLY: u8 = 1;
/// Hardware blend mode `2`: premultiplied `Screen`.
pub const CANVAS_BLEND_SCREEN: u8 = 2;
/// Hardware blend mode `3`: additive `Plus`.
pub const CANVAS_BLEND_PLUS: u8 = 3;

/// Blittable 2D logical point stored in `FrameArena`'s `CanvasPoints` slab (`8` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq)]
pub struct CanvasPoint {
    /// Logical X coordinate relative to the owning `<Canvas>` top-left (offset `0`).
    pub x: f32,
    /// Logical Y coordinate relative to the owning `<Canvas>` top-left (offset `4`).
    pub y: f32,
}

/// Blittable 2D `<Canvas>` draw/clip command stored in `FrameArena` (`64` bytes, align `4`,
/// exact 1 cache line).
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct CanvasCommand {
    /// Operation discriminant ([`CANVAS_OP_RECT`]..=[`CANVAS_OP_POP_CLIP`], offset `0`).
    pub op: u8,
    /// Feature bitflags ([`CANVAS_FLAG_ROUND_CAPS_JOINS`], etc., offset `1`).
    pub flags: u8,
    /// Auxiliary 16-bit field (`ImageRect`: inverted opacity `0 == 1.0`, `65535 == 0.0`, offset `2`).
    pub aux: u16,
    /// Primary fill, line, or polyline color token (offset `4`, `8` bytes).
    pub color: ColorToken,
    /// Secondary stroke or contrast-halo color token (offset `12`, `8` bytes).
    pub stroke_color: ColorToken,
    /// Auxiliary `u32` #0 (`Polyline`: `point_start`; `ImageRect`: `image_id`, offset `20`).
    pub u0: u32,
    /// Auxiliary `u32` #1 (`Polyline`: `point_count`; `ImageRect`: `image_generation`, offset `24`).
    pub u1: u32,
    /// Per-op logical geometry parameters (offset `28`, `36` bytes; total `64` bytes).
    pub params: [f32; 9],
}

impl Default for CanvasCommand {
    fn default() -> Self {
        Self {
            op: 0,
            flags: 0,
            aux: 0,
            color: ColorToken {
                palette_index: 0,
                reserved: 0,
                literal_rgba8: 0,
            },
            stroke_color: ColorToken {
                palette_index: 0,
                reserved: 0,
                literal_rgba8: 0,
            },
            u0: 0,
            u1: 0,
            params: [0.0; 9],
        }
    }
}

impl CanvasCommand {
    /// Decodes inverted 16-bit opacity stored in [`Self::aux`] (`0 -> 1.0`, `65535 -> 0.0`).
    #[must_use]
    pub fn image_opacity(self) -> f32 {
        (1.0 - f32::from(self.aux) / 65535.0).clamp(0.0, 1.0)
    }

    /// Decodes the 1-based fill `GradientSpec` index (`0..=512`) from [`Self::aux`] bits `0..9`.
    #[must_use]
    pub const fn fill_gradient_index(self) -> usize {
        (self.aux & 0x03FF) as usize
    }

    /// Decodes the `CanvasBlendMode` (`0..=3`) stored in [`Self::aux`] bits `10..11` (`Rect`/`Oval`/`Path`).
    #[must_use]
    pub const fn shape_blend_mode(self) -> u8 {
        ((self.aux >> 10) & 0x03) as u8
    }

    /// Decodes `CanvasFillRule` (`0` = `NonZero`, `1` = `EvenOdd`) from [`Self::aux`] bit `12`.
    #[must_use]
    pub const fn path_fill_rule_even_odd(self) -> bool {
        (self.aux & (1 << 12)) != 0
    }

    /// Decodes the `CanvasBlendMode` (`0..=3`) stored in [`Self::flags`] bits `1..2` (`ImageRect`/`Text`).
    #[must_use]
    pub const fn flags_blend_mode(self) -> u8 {
        (self.flags >> 1) & 0x03
    }

    /// Decodes independent `(line_cap, line_join)` from `params[6]` (`cap | (join << 8)`).
    #[must_use]
    pub const fn path_cap_join(self) -> (u8, u8) {
        let bits = self.params[6].max(0.0) as u32;
        ((bits & 0xFF) as u8, ((bits >> 8) & 0xFF) as u8)
    }

    /// Decodes the 1-based stroke `GradientSpec` index from `params[7]`.
    #[must_use]
    pub fn path_stroke_gradient_index(self) -> usize {
        let v = self.params[7];
        if v.is_finite() && v >= 1.0 && v <= MAX_CANVAS_GRADIENT_INDEX as f32 {
            v as usize
        } else {
            0
        }
    }
}

const _: () = {
    assert!(size_of::<CanvasPoint>() == 8);
    assert!(align_of::<CanvasPoint>() == 4);
    assert!(offset_of!(CanvasPoint, x) == 0);
    assert!(offset_of!(CanvasPoint, y) == 4);

    assert!(size_of::<CanvasCommand>() == 64);
    assert!(align_of::<CanvasCommand>() == 4);
    assert!(offset_of!(CanvasCommand, op) == 0);
    assert!(offset_of!(CanvasCommand, flags) == 1);
    assert!(offset_of!(CanvasCommand, aux) == 2);
    assert!(offset_of!(CanvasCommand, color) == 4);
    assert!(offset_of!(CanvasCommand, stroke_color) == 12);
    assert!(offset_of!(CanvasCommand, u0) == 20);
    assert!(offset_of!(CanvasCommand, u1) == 24);
    assert!(offset_of!(CanvasCommand, params) == 28);
};

/// Validates and slices `canvas_points[..count]` checking alignment, bounds, and finite coordinates.
///
/// # Safety
/// When `count > 0`, `ptr` must point to `count` readable [`CanvasPoint`] entries for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] or [`RaviaStatus::NullPointer`].
pub unsafe fn validate_canvas_points<'a>(
    ptr: *const CanvasPoint,
    count: u32,
) -> Result<&'a [CanvasPoint], RaviaStatus> {
    let len = count as usize;
    if len > MAX_CANVAS_POINTS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<CanvasPoint>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned `ptr` with `len <= MAX_CANVAS_POINTS` verified above.
    let slice = unsafe { std::slice::from_raw_parts(ptr, len) };
    for pt in slice {
        if !pt.x.is_finite() || !pt.y.is_finite() {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(slice)
}

/// Validates a `CANVAS_OP_PATH` verb packet stream `[start..start+count]` for well-formed verbs and trailing points.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if any verb tag is unknown or truncated.
pub fn validate_path_verb_stream(points: &[CanvasPoint]) -> Result<(), RaviaStatus> {
    let mut i = 0_usize;
    while i < points.len() {
        let header = points[i];
        if header.y != 0.0 || !header.x.is_finite() || header.x.fract() != 0.0 || header.x < 1.0 {
            return Err(RaviaStatus::InvalidPacket);
        }
        let verb = header.x as u32;
        let trailing = match verb {
            CANVAS_PATH_VERB_MOVE_TO | CANVAS_PATH_VERB_LINE_TO => 1_usize,
            CANVAS_PATH_VERB_QUAD_TO => 2_usize,
            CANVAS_PATH_VERB_CUBIC_TO => 3_usize,
            CANVAS_PATH_VERB_CLOSE => 0_usize,
            _ => return Err(RaviaStatus::InvalidPacket),
        };
        let next = i
            .checked_add(1 + trailing)
            .ok_or(RaviaStatus::InvalidPacket)?;
        if next > points.len() {
            return Err(RaviaStatus::InvalidPacket);
        }
        i = next;
    }
    Ok(())
}

/// Validates and slices `canvas_commands[..count]` checking op range, finite parameters,
/// path verb integrity, UTF-8 text ranges, gradient indices, and point/image bounds.
///
/// # Safety
/// When `count > 0`, `ptr` must point to `count` readable [`CanvasCommand`] entries for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] or [`RaviaStatus::NullPointer`].
#[allow(clippy::too_many_lines)]
pub unsafe fn validate_canvas_commands<'a>(
    ptr: *const CanvasCommand,
    count: u32,
    canvas_points: &[CanvasPoint],
    utf8_bytes: &[u8],
    gradient_count: usize,
) -> Result<&'a [CanvasCommand], RaviaStatus> {
    let len = count as usize;
    if len > MAX_CANVAS_COMMANDS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<CanvasCommand>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned `ptr` with `len <= MAX_CANVAS_COMMANDS` verified above.
    let slice = unsafe { std::slice::from_raw_parts(ptr, len) };
    let point_count = canvas_points.len();
    for cmd in slice {
        if cmd.op < CANVAS_OP_RECT || cmd.op > CANVAS_OP_POP_TRANSFORM {
            return Err(RaviaStatus::InvalidPacket);
        }
        if !cmd.params.iter().all(|v| v.is_finite()) {
            return Err(RaviaStatus::InvalidPacket);
        }
        match cmd.op {
            CANVAS_OP_RECT | CANVAS_OP_OVAL => {
                let fill_grad = cmd.fill_gradient_index();
                if fill_grad > gradient_count {
                    return Err(RaviaStatus::InvalidPacket);
                }
            }
            CANVAS_OP_POLYLINE => {
                let start = cmd.u0 as usize;
                let count = cmd.u1 as usize;
                let end = start.checked_add(count).ok_or(RaviaStatus::InvalidPacket)?;
                if end > point_count {
                    return Err(RaviaStatus::InvalidPacket);
                }
            }
            CANVAS_OP_IMAGE_RECT => {
                let sx = cmd.params[4];
                let sy = cmd.params[5];
                let sw = cmd.params[6];
                let sh = cmd.params[7];
                if sx < 0.0
                    || sy < 0.0
                    || sw <= 0.0
                    || sh <= 0.0
                    || sx + sw > 1.0 + 1e-5
                    || sy + sh > 1.0 + 1e-5
                {
                    return Err(RaviaStatus::InvalidPacket);
                }
            }
            CANVAS_OP_PATH => {
                let start = cmd.u0 as usize;
                let count = cmd.u1 as usize;
                let end = start.checked_add(count).ok_or(RaviaStatus::InvalidPacket)?;
                if end > point_count {
                    return Err(RaviaStatus::InvalidPacket);
                }
                validate_path_verb_stream(&canvas_points[start..end])?;
                let fill_grad = cmd.fill_gradient_index();
                if fill_grad > gradient_count {
                    return Err(RaviaStatus::InvalidPacket);
                }
                let stroke_grad_f = cmd.params[7];
                if stroke_grad_f < 0.0
                    || stroke_grad_f.fract() != 0.0
                    || stroke_grad_f > gradient_count as f32
                {
                    return Err(RaviaStatus::InvalidPacket);
                }
                let cap_join_f = cmd.params[6];
                if cap_join_f < 0.0 || cap_join_f.fract() != 0.0 || cap_join_f > 65535.0 {
                    return Err(RaviaStatus::InvalidPacket);
                }
                let (cap, join) = cmd.path_cap_join();
                if cap > 2 || join > 2 {
                    return Err(RaviaStatus::InvalidPacket);
                }
                let opacity = cmd.params[5];
                if !(0.0..=1.0).contains(&opacity) {
                    return Err(RaviaStatus::InvalidPacket);
                }
            }
            CANVAS_OP_TEXT => {
                let start = cmd.u0 as usize;
                let count = cmd.u1 as usize;
                let end = start.checked_add(count).ok_or(RaviaStatus::InvalidPacket)?;
                if end > utf8_bytes.len() {
                    return Err(RaviaStatus::InvalidPacket);
                }
                if count > 0 && std::str::from_utf8(&utf8_bytes[start..end]).is_err() {
                    return Err(RaviaStatus::InvalidPacket);
                }
                let weight_bucket = (cmd.aux >> 8) & 0x0F;
                let align = (cmd.aux >> 13) & 0x03;
                if weight_bucket > 8
                    || align > 2
                    || cmd.params[3] <= 0.0
                    || !(0.0..=1.0).contains(&cmd.params[6])
                {
                    return Err(RaviaStatus::InvalidPacket);
                }
            }
            _ => {}
        }
    }
    Ok(slice)
}

/// Validates a single [`ELEMENT_KIND_CANVAS`] node's command slice bounds, clip-stack balance,
/// and transform-stack balance (`<= MAX_CANVAS_TRANSFORM_DEPTH`).
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if the command range overflows or stacks are unbalanced.
pub fn validate_canvas_node(
    _node: &ElementNode,
    ext: Option<&NodeExt>,
    canvas_commands: &[CanvasCommand],
) -> Result<(), RaviaStatus> {
    let Some(ext_ref) = ext else {
        return Ok(());
    };
    let count = ext_ref.canvas_cmd_count as usize;
    if count == 0 {
        return Ok(());
    }
    let start = ext_ref.canvas_cmd_start as usize;
    let end = start.checked_add(count).ok_or(RaviaStatus::InvalidPacket)?;
    if end > canvas_commands.len() {
        return Err(RaviaStatus::InvalidPacket);
    }

    let mut clip_depth: usize = 0;
    let mut transform_depth: usize = 0;
    for cmd in &canvas_commands[start..end] {
        match cmd.op {
            CANVAS_OP_PUSH_CLIP_RECT | CANVAS_OP_PUSH_CLIP_ROUNDED_RECT => {
                if clip_depth >= MAX_CANVAS_CLIP_DEPTH {
                    return Err(RaviaStatus::InvalidPacket);
                }
                clip_depth += 1;
            }
            CANVAS_OP_POP_CLIP => {
                if clip_depth == 0 {
                    return Err(RaviaStatus::InvalidPacket);
                }
                clip_depth -= 1;
            }
            CANVAS_OP_PUSH_TRANSFORM => {
                if transform_depth >= MAX_CANVAS_TRANSFORM_DEPTH {
                    return Err(RaviaStatus::InvalidPacket);
                }
                transform_depth += 1;
            }
            CANVAS_OP_POP_TRANSFORM => {
                if transform_depth == 0 {
                    return Err(RaviaStatus::InvalidPacket);
                }
                transform_depth -= 1;
            }
            _ => {}
        }
    }
    if clip_depth != 0 || transform_depth != 0 {
        return Err(RaviaStatus::InvalidPacket);
    }
    Ok(())
}

/// Verifies `M5b.1` side-table buffers (`canvas_commands`, `canvas_points`) do not overlap `layout_boxes_out`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if any byte range overlaps or wraps.
pub fn validate_m5b1_buffers_disjoint(
    raw: &FramePacket,
    layout_addr: usize,
    layout_bytes: usize,
    canvas_command_count: usize,
    canvas_point_count: usize,
) -> Result<(), RaviaStatus> {
    if canvas_command_count > 0 {
        let cmd_bytes = canvas_command_count
            .checked_mul(size_of::<CanvasCommand>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(
            layout_addr,
            layout_bytes,
            raw.canvas_commands as usize,
            cmd_bytes,
        ) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    if canvas_point_count > 0 {
        let pt_bytes = canvas_point_count
            .checked_mul(size_of::<CanvasPoint>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(
            layout_addr,
            layout_bytes,
            raw.canvas_points as usize,
            pt_bytes,
        ) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(())
}

/// Compressed GPU texture pixel format discriminant (`M8b`).
#[repr(u32)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub enum RaviaCompressedTextureFormat {
    /// Uncompressed straight-alpha `RGBA8`.
    #[default]
    Rgba8 = 0,
    /// `BC7` 4×4 block-compressed RGBA (`16 B / block`).
    Bc7 = 1,
    /// `ASTC 4×4` block-compressed RGBA (`16 B / block`).
    Astc4x4 = 2,
    /// `ASTC 6×6` block-compressed RGBA (`16 B / block`).
    Astc6x6 = 3,
    /// `ASTC 8×8` block-compressed RGBA (`16 B / block`).
    Astc8x8 = 4,
}

/// Blittable animated image metadata returned by `ravia_animated_image_decode` (`24` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaAnimatedImageInfo {
    /// Natural canvas width in pixels.
    pub natural_width: u32,
    /// Natural canvas height in pixels.
    pub natural_height: u32,
    /// Decoded (possibly downsampled) frame width in pixels.
    pub decoded_width: u32,
    /// Decoded (possibly downsampled) frame height in pixels.
    pub decoded_height: u32,
    /// Total number of decoded frames (`>= 1`, capped at `256`).
    pub frame_count: u32,
    /// Loop count (`0` = infinite loop, `> 0` = finite iteration count).
    pub loop_count: u32,
}

/// Blittable per-frame timing and dimensions returned by `ravia_animated_image_frame_info` (`12` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaAnimatedFrameInfo {
    /// Normalized display duration in milliseconds (`>= 16`).
    pub delay_ms: u32,
    /// Frame width in pixels.
    pub width: u32,
    /// Frame height in pixels.
    pub height: u32,
}

/// Blittable compressed texture metadata returned by `ravia_image_decode_compressed` (`20` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaCompressedImageInfo {
    /// Logical unpadded image width in pixels.
    pub natural_width: u32,
    /// Logical unpadded image height in pixels.
    pub natural_height: u32,
    /// Block-aligned physical texture width in pixels (`ceil(natural_width / bw) * bw`).
    pub physical_width: u32,
    /// Block-aligned physical texture height in pixels (`ceil(natural_height / bh) * bh`).
    pub physical_height: u32,
    /// Format discriminant matching [`RaviaCompressedTextureFormat`].
    pub format: u32,
}

const _: () = {
    assert!(size_of::<RaviaAnimatedImageInfo>() == 24);
    assert!(align_of::<RaviaAnimatedImageInfo>() == 4);
    assert!(offset_of!(RaviaAnimatedImageInfo, natural_width) == 0);
    assert!(offset_of!(RaviaAnimatedImageInfo, natural_height) == 4);
    assert!(offset_of!(RaviaAnimatedImageInfo, decoded_width) == 8);
    assert!(offset_of!(RaviaAnimatedImageInfo, decoded_height) == 12);
    assert!(offset_of!(RaviaAnimatedImageInfo, frame_count) == 16);
    assert!(offset_of!(RaviaAnimatedImageInfo, loop_count) == 20);
    assert!(size_of::<RaviaAnimatedFrameInfo>() == 12);
    assert!(align_of::<RaviaAnimatedFrameInfo>() == 4);
    assert!(offset_of!(RaviaAnimatedFrameInfo, delay_ms) == 0);
    assert!(offset_of!(RaviaAnimatedFrameInfo, width) == 4);
    assert!(offset_of!(RaviaAnimatedFrameInfo, height) == 8);
    assert!(size_of::<RaviaCompressedImageInfo>() == 20);
    assert!(align_of::<RaviaCompressedImageInfo>() == 4);
    assert!(offset_of!(RaviaCompressedImageInfo, natural_width) == 0);
    assert!(offset_of!(RaviaCompressedImageInfo, natural_height) == 4);
    assert!(offset_of!(RaviaCompressedImageInfo, physical_width) == 8);
    assert!(offset_of!(RaviaCompressedImageInfo, physical_height) == 12);
    assert!(offset_of!(RaviaCompressedImageInfo, format) == 16);
};
