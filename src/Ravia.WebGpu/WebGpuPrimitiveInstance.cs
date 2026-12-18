using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.WebGpu;

/// <summary>
/// Exact 80-byte GPU primitive instance matching <c>InstanceInput</c> in
/// <c>native/ravia_native/src/shaders/primitives.wgsl</c> and <c>ravia-primitives.wgsl</c>
/// (<c>5 × vec4 = 80 bytes</c>, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WebGpuPrimitiveInstance
{
    /// <summary>Exact binary ABI size in bytes (<c>80</c>).</summary>
    public const int SizeBytes = 80;

    /// <summary>Primitive kind: analytic Gaussian drop shadow (<c>0</c>).</summary>
    public const uint KindShadow = 0u;

    /// <summary>Primitive kind: rounded SDF quad with optional uniform border and gradient (<c>1</c>).</summary>
    public const uint KindQuad = 1u;

    /// <summary>Primitive kind: glyph, color-emoji, or monochrome icon sprite (<c>2</c>).</summary>
    public const uint KindGlyph = 2u;

    /// <summary>Primitive kind: rounded image/video/viewport quad (<c>3</c>).</summary>
    public const uint KindImage = 3u;

    /// <summary>Primitive kind: rounded SDF quad with asymmetric CSS Level 3 per-side borders in <c>Param0..3</c> (<c>8</c>).</summary>
    public const uint KindQuadAsymmetric = 8u;

    /// <summary>Primitive kind: analytic Gaussian inner shadow clipped inside the border-inset rounded box (<c>9</c>).</summary>
    public const uint KindInnerShadow = 9u;

    /// <summary>7-bit literal/unused palette sentinel (<c>0x7F</c>) avoiding collision with <c>rclip_slot</c> bits 15 and 23.</summary>
    public const uint LiteralPaletteSentinel = 0x7Fu;

    // @location(0) rect_px: vec4<f32> (offset 0, 16 B)
    /// <summary>Physical pixel X coordinate.</summary>
    public float RectX;

    /// <summary>Physical pixel Y coordinate.</summary>
    public float RectY;

    /// <summary>Physical pixel width.</summary>
    public float RectWidth;

    /// <summary>Physical pixel height.</summary>
    public float RectHeight;

    // @location(1) radii_or_uv: vec4<f32> (offset 16, 16 B)
    /// <summary>Top-left corner radius in physical px (or UV min X).</summary>
    public float RadiiOrUv0;

    /// <summary>Top-right corner radius in physical px (or UV min Y).</summary>
    public float RadiiOrUv1;

    /// <summary>Bottom-right corner radius in physical px (or UV max X).</summary>
    public float RadiiOrUv2;

    /// <summary>Bottom-left corner radius in physical px (or UV max Y).</summary>
    public float RadiiOrUv3;

    // @location(2) clip_rect_px: vec4<f32> (offset 32, 16 B)
    /// <summary>Physical pixel clip rectangle X.</summary>
    public float ClipX;

    /// <summary>Physical pixel clip rectangle Y.</summary>
    public float ClipY;

    /// <summary>Physical pixel clip rectangle width.</summary>
    public float ClipWidth;

    /// <summary>Physical pixel clip rectangle height.</summary>
    public float ClipHeight;

    // @location(3) params: vec4<f32> (offset 48, 16 B)
    /// <summary>Per-kind parameter 0 (e.g., border width px / shadow offset X).</summary>
    public float Param0;

    /// <summary>Per-kind parameter 1 (e.g., shadow offset Y).</summary>
    public float Param1;

    /// <summary>Per-kind parameter 2 (e.g., shadow blur px).</summary>
    public float Param2;

    /// <summary>Per-kind parameter 3 (e.g., shadow spread px).</summary>
    public float Param3;

    // @location(4) packed_colors: vec4<u32> (offset 64, 16 B)
    /// <summary>Kind nibble [0..3], fill palette idx [8..15], border palette idx [16..23], gradient slot [24..31].</summary>
    public uint PackedMeta;

    /// <summary>Literal fill RGBA8 (or palette alpha override).</summary>
    public uint PackedFillColor;

    /// <summary>Literal border RGBA8 (or palette alpha override).</summary>
    public uint PackedBorderColor;

    /// <summary>Inverted 16-bit opacity [0..15] + 15-bit rigid rotation / affine slot [16..31].</summary>
    public uint PackedEffects;

    /// <summary>
    /// Packs <see cref="PackedMeta"/> from kind, 7-bit fill/border palette slots (<c>0..63</c> or
    /// <see cref="LiteralPaletteSentinel"/>), and optional 1-based gradient slot or texture tier.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint PackMeta(uint kind, uint fillPaletteIdx, uint borderPaletteIdx, uint gradientSlot = 0u) =>
        PackMetaWithClip(kind, fillPaletteIdx, borderPaletteIdx, gradientSlot, roundedClipSlot: 0u);

    /// <summary>
    /// Packs <see cref="PackedMeta"/> from kind, 7-bit fill/border palette slots, optional gradient
    /// slot / texture tier, and 6-bit rounded clip slot (<c>0..63</c>) spread across bits
    /// <c>[4..7]</c>, bit <c>15</c>, and bit <c>23</c> matching <c>native/ravia_native</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint PackMetaWithClip(
        uint kind,
        uint fillPaletteIdx,
        uint borderPaletteIdx,
        uint tierOrGradSlot = 0u,
        uint roundedClipSlot = 0u)
    {
        uint clip = roundedClipSlot & 0x3Fu;
        return (kind & 0x0Fu) |
               ((clip & 0x0Fu) << 4) |
               ((fillPaletteIdx & 0x7Fu) << 8) |
               (((clip >> 4) & 1u) << 15) |
               ((borderPaletteIdx & 0x7Fu) << 16) |
               (((clip >> 5) & 1u) << 23) |
               ((tierOrGradSlot & 0xFFu) << 24);
    }

    /// <summary>Packs <see cref="PackedEffects"/> from opacity in <c>[0, 1]</c> and optional rigid rotation radians.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint PackEffects(float opacity = 1f, float rotationRadians = 0f)
    {
        float clampedOpacity = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 1f;
        uint invOpacity = (uint)MathF.Round((1f - clampedOpacity) * 65535f);
        uint rotU15 = 0u;
        if (float.IsFinite(rotationRadians) && MathF.Abs(rotationRadians) > 1e-5f)
        {
            const float twoPi = MathF.PI * 2f;
            float norm = ((rotationRadians % twoPi) + twoPi) % twoPi;
            rotU15 = (uint)MathF.Round((norm / twoPi) * 32768f) & 0x7FFFu;
        }

        return (invOpacity & 0xFFFFu) | (rotU15 << 16);
    }

    /// <summary>
    /// Packs <see cref="PackedEffects"/> from opacity in <c>[0, 1]</c> and a 1-based 2×2 affine matrix
    /// slot (<c>1..255</c> into <see cref="FrameExtrasUniform.Affines"/>) with bit <c>31</c> set.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint PackAffineEffects(float opacity, uint oneBasedAffineSlot)
    {
        float clampedOpacity = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 1f;
        uint invOpacity = (uint)MathF.Round((1f - clampedOpacity) * 65535f);
        uint slot = Math.Clamp(oneBasedAffineSlot, 1u, (uint)FrameExtrasUniform.MaxAffines);
        return (invOpacity & 0xFFFFu) | ((slot & 0x7FFFu) << 16) | 0x8000_0000u;
    }
}

/// <summary>Binding <c>@group(0) @binding(0)</c>: <c>ViewportUniform</c> (exact <c>16</c> bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct ViewportUniform
{
    /// <summary>Exact binary size in bytes (<c>16</c>).</summary>
    public const int SizeBytes = 16;

    /// <summary>Physical canvas width in pixels.</summary>
    public float ViewportWidthPx;

    /// <summary>Physical canvas height in pixels.</summary>
    public float ViewportHeightPx;

    /// <summary>Glyph atlas width in texels.</summary>
    public float AtlasWidthPx;

    /// <summary>Glyph atlas height in texels.</summary>
    public float AtlasHeightPx;
}

/// <summary>Binding <c>@group(0) @binding(1)</c>: <c>ThemePaletteUniform</c> (exact <c>1,024</c> bytes = <c>64 × vec4&lt;f32&gt;</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct ThemePaletteUniform
{
    /// <summary>Exact binary size in bytes (<c>1,024</c>).</summary>
    public const int SizeBytes = 1024;

    /// <summary>64 floating-point perceptual sRGB RGBA colors (<c>256</c> floats).</summary>
    public fixed float Colors[ThemePalette.SlotCount * 4];

    /// <summary>Copies all 64 slots from <paramref name="palette"/> with 0 B GC.</summary>
    public void CopyFrom(in ThemePalette palette)
    {
        for (int i = 0; i < ThemePalette.SlotCount; i++)
        {
            ThemeColorRgba c = palette.GetColor((ThemeColorId)i);
            int baseIdx = i * 4;
            Colors[baseIdx] = c.R;
            Colors[baseIdx + 1] = c.G;
            Colors[baseIdx + 2] = c.B;
            Colors[baseIdx + 3] = c.A;
        }
    }
}

/// <summary>Single analytical gradient entry in <see cref="FrameExtrasUniform"/> (exact <c>48</c> bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct GpuGradientEntry
{
    /// <summary>Exact binary size in bytes (<c>48</c>).</summary>
    public const int SizeBytes = 48;

    /// <summary><c>pal0 | (pal1 &lt;&lt; 8) | (pal2 &lt;&lt; 16) | (kind &lt;&lt; 24) | (stop_count &lt;&lt; 28)</c>.</summary>
    public uint PackedMeta;

    /// <summary>Literal RGBA8 for stop 0.</summary>
    public uint Literal0;

    /// <summary>Literal RGBA8 for stop 1.</summary>
    public uint Literal1;

    /// <summary>Literal RGBA8 for stop 2.</summary>
    public uint Literal2;

    /// <summary>Geometry parameter X.</summary>
    public float GeomX;

    /// <summary>Geometry parameter Y.</summary>
    public float GeomY;

    /// <summary>Geometry parameter Z.</summary>
    public float GeomZ;

    /// <summary>Geometry parameter W.</summary>
    public float GeomW;

    /// <summary>Stop 0 position in <c>[0, 1]</c>.</summary>
    public float Pos0;

    /// <summary>Stop 1 position in <c>[0, 1]</c>.</summary>
    public float Pos1;

    /// <summary>Stop 2 position in <c>[0, 1]</c>.</summary>
    public float Pos2;

    /// <summary>WGSL 16-byte alignment padding.</summary>
    public float Pad;
}

/// <summary>Binding <c>@group(0) @binding(7)</c>: <c>FrameExtrasUniform</c> (exact <c>16,320</c> bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct FrameExtrasUniform
{
    /// <summary>Maximum gradient slots (<c>255</c>).</summary>
    public const int MaxGradients = 255;

    /// <summary>Maximum affine 2×2 transform slots (<c>255</c>).</summary>
    public const int MaxAffines = 255;

    /// <summary>Exact binary size in bytes (<c>255 × 48 + 255 × 16 = 16,320</c>).</summary>
    public const int SizeBytes = (MaxGradients * GpuGradientEntry.SizeBytes) + (MaxAffines * 16);

    /// <summary>Raw storage backing 255 <see cref="GpuGradientEntry"/> records (<c>12,240</c> B).</summary>
    public fixed byte GradientsBytes[MaxGradients * GpuGradientEntry.SizeBytes];

    /// <summary>Raw storage backing 255 <c>vec4&lt;f32&gt;</c> 2×2 affine matrices (<c>4,080</c> B).</summary>
    public fixed float Affines[MaxAffines * 4];

    /// <summary>Writes <paramref name="entry"/> into 0-based <paramref name="slot"/> (<c>0..254</c>).</summary>
    public void SetGradient(int slot, in GpuGradientEntry entry)
    {
        if ((uint)slot >= MaxGradients) return;
        fixed (byte* p = GradientsBytes)
        {
            ((GpuGradientEntry*)p)[slot] = entry;
        }
    }

    /// <summary>Writes a 2×2 affine matrix into 0-based <paramref name="slot"/> (<c>0..254</c>).</summary>
    public void SetAffine(int slot, float a, float b, float c, float d)
    {
        if ((uint)slot >= MaxAffines) return;
        int idx = slot * 4;
        Affines[idx] = a;
        Affines[idx + 1] = b;
        Affines[idx + 2] = c;
        Affines[idx + 3] = d;
    }
}

/// <summary>Single rounded clip entry in <see cref="CanvasClipUniform"/> (exact <c>64</c> bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct GpuRoundedClip
{
    /// <summary>Exact binary size in bytes (<c>64</c>).</summary>
    public const int SizeBytes = 64;

    /// <summary>Center X in physical px.</summary>
    public float CenterX;

    /// <summary>Center Y in physical px.</summary>
    public float CenterY;

    /// <summary>Half width in physical px.</summary>
    public float HalfWidth;

    /// <summary>Half height in physical px.</summary>
    public float HalfHeight;

    /// <summary>Top-left radius in physical px.</summary>
    public float RadiusTL;

    /// <summary>Top-right radius in physical px.</summary>
    public float RadiusTR;

    /// <summary>Bottom-right radius in physical px.</summary>
    public float RadiusBR;

    /// <summary>Bottom-left radius in physical px.</summary>
    public float RadiusBL;

    /// <summary>Inverse affine [0,0].</summary>
    public float InvA;

    /// <summary>Inverse affine [0,1].</summary>
    public float InvB;

    /// <summary>Inverse affine [1,0].</summary>
    public float InvC;

    /// <summary>Inverse affine [1,1].</summary>
    public float InvD;

    /// <summary>Parent clip slot (0 = none, 1..63).</summary>
    public uint ParentSlot;

    /// <summary>Reserved metadata.</summary>
    public uint Reserved0;

    /// <summary>Reserved metadata.</summary>
    public uint Reserved1;

    /// <summary>Reserved metadata.</summary>
    public uint Reserved2;
}

/// <summary>Binding <c>@group(0) @binding(8)</c>: <c>CanvasClipUniform</c> (exact <c>4,032</c> bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct CanvasClipUniform
{
    /// <summary>Maximum rounded clip slots (<c>63</c>).</summary>
    public const int MaxClips = 63;

    /// <summary>Exact binary size in bytes (<c>63 × 64 = 4,032</c>).</summary>
    public const int SizeBytes = MaxClips * GpuRoundedClip.SizeBytes;

    /// <summary>Raw storage backing 63 <see cref="GpuRoundedClip"/> records.</summary>
    public fixed byte ClipsBytes[SizeBytes];

    /// <summary>Writes <paramref name="clip"/> into 0-based <paramref name="slot"/> (<c>0..62</c>).</summary>
    public void SetClip(int slot, in GpuRoundedClip clip)
    {
        if ((uint)slot >= MaxClips) return;
        fixed (byte* p = ClipsBytes)
        {
            ((GpuRoundedClip*)p)[slot] = clip;
        }
    }
}
