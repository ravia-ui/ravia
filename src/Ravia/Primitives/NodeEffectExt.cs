using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>Per-frame accessibility and rendering bitflags written to <see cref="FramePacket.FrameFlags"/>.</summary>
[Flags]
public enum FramePacketFlags : uint
{
    /// <summary>No frame flags active.</summary>
    None = 0u,

    /// <summary>Skips GPU <c>BackdropFilter</c> passes and substitutes opaque/solid fallback fills.</summary>
    ReducedTransparency = 1u << 0,

    /// <summary>OS high-contrast or inverted-colors mode active.</summary>
    HighContrast = 1u << 1,

    /// <summary>OS reduced-motion mode active.</summary>
    ReducedMotion = 1u << 2,

    /// <summary>Root default reading and layout direction is Right-to-Left (RTL).</summary>
    DefaultRtl = 1u << 3,

    /// <summary>OS Low Power Mode / Battery Saver is active (freezes or throttles animated GPU FX).</summary>
    LowPowerMode = 1u << 4,

    /// <summary>Marks <see cref="FramePacket.CapabilityMask"/> as explicitly populated (<c>0</c> = legacy ALL_GPU default).</summary>
    CapabilityMaskValid = 1u << 5,
}

/// <summary>Bitflags packed into <see cref="NodeEffectExt.Flags"/>.</summary>
[Flags]
public enum NodeEffectFlags : ushort
{
    /// <summary>No effect flags active.</summary>
    None = 0,

    /// <summary>Enables the Dual-Kawase <c>BackdropFilter</c> pass behind this node.</summary>
    BackdropActive = 1 << 0,

    /// <summary>Uses transparent decal border fade for foreground <c>blur-*</c>.</summary>
    ForegroundBlurDecal = 1 << 1,

    /// <summary>Forces solid/fallback fill instead of a live <c>BackdropFilter</c> pass.</summary>
    BackdropFallbackSolid = 1 << 2,

    /// <summary>
    /// Marks <see cref="NodeEffectExt.BackdropSaturation"/> as explicitly specified
    /// (disambiguating <c>backdrop-saturate-0</c> grayscale from unset default <c>1.0</c>).
    /// </summary>
    HasBackdropSaturation = 1 << 3,

    /// <summary>
    /// GPU-only Pass-2 overlay hoist for cross-route <see cref="HeroKey"/> flights.
    /// Checked exclusively by the GPU renderer so <c>taffy</c> layout and sibling geometry remain untouched.
    /// </summary>
    HeroOverlay = 1 << 4,
}

/// <summary>
/// Blittable per-node filter, backdrop, multi-shadow range, and GPU-only Hero overlay metadata
/// (<c>32</c> bytes, align <c>4</c>) matching Rust <c>abi_m6c::NodeEffectExt</c> byte-for-byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct NodeEffectExt : IEquatable<NodeEffectExt>
{
    /// <summary>Maximum logical blur radius sigma clamped by the GPU blur pass (<c>128</c> pt).</summary>
    public const float MaxBlurRadiusPx = 128f;

    /// <summary>Maximum CSS Rec. 709 saturation multiplier (<c>4.0</c>).</summary>
    public const float MaxBackdropSaturation = 4f;

    /// <summary>Maximum extra outer shadows per node (<c>3</c> extra + <c>1</c> inline = <c>4</c> total).</summary>
    public const byte MaxExtraShadowsPerNode = 3;

    /// <summary>Maximum analytic Gaussian inner shadows per node (<c>3</c>).</summary>
    public const byte MaxInnerShadowsPerNode = 3;

    /// <summary>Maximum <see cref="GpuFxDescriptor"/> layers attached per node (<c>4</c>).</summary>
    public const byte MaxFxDescriptorsPerNode = 4;

    /// <summary>Default empty <see cref="NodeEffectExt"/> with transparent fallback color.</summary>
    public static readonly NodeEffectExt Default = new()
    {
        BackdropFallbackColor = ColorToken.Transparent,
    };

    /// <summary>Logical backdrop blur sigma in points (<c>0</c> = off, clamped <c>[0, 128]</c>, offset <c>0</c>).</summary>
    public float BackdropBlurPx;

    /// <summary>CSS Rec. 709 saturation factor (<c>[0, 4]</c>, active when <see cref="NodeEffectFlags.HasBackdropSaturation"/> is set, offset <c>4</c>).</summary>
    public float BackdropSaturation;

    /// <summary>Logical foreground subtree blur sigma in points (<c>0</c> = off, clamped <c>[0, 128]</c>, offset <c>8</c>).</summary>
    public float ForegroundBlurPx;

    /// <summary>Effect feature bitflags (offset <c>12</c>).</summary>
    public NodeEffectFlags Flags;

    /// <summary>Zero-based start index into <see cref="FramePacket.ExtraShadows"/> (offset <c>14</c>).</summary>
    public ushort ExtraShadowStart;

    /// <summary>Number of additional outer shadows (<c>0..=3</c>, painted in ascending order after inline <see cref="Style"/> shadow, offset <c>16</c>).</summary>
    public byte ExtraShadowCount;

    /// <summary>Number of analytic Gaussian inner shadows (<c>0..=3</c>, offset <c>17</c>).</summary>
    public byte InnerShadowCount;

    /// <summary>Zero-based start index into <see cref="FramePacket.InnerShadows"/> (offset <c>18</c>).</summary>
    public ushort InnerShadowStart;

    /// <summary>Optional fallback fill color when <c>BackdropFilter</c> degrades under reduced transparency (offset <c>20</c>).</summary>
    public ColorToken BackdropFallbackColor;

    /// <summary>Zero-based start index into <see cref="FramePacket.FxDescriptors"/> (offset <c>28</c>).</summary>
    public ushort FxDescriptorStart;

    /// <summary>Number of attached <see cref="GpuFxDescriptor"/> layers (<c>0..=4</c>, offset <c>30</c>).</summary>
    public byte FxDescriptorCount;

    /// <summary>Optional 1-based index into <see cref="FramePacket.LightScenes"/> (<c>0</c> = none, <c>1..=16</c>, offset <c>31</c>).</summary>
    public byte LightSceneIndex;

    /// <summary>True when no backdrop, foreground blur, extra/inner shadows, FX descriptors, light scene, or Hero hoist are active.</summary>
    public readonly bool IsEmpty =>
        Flags == NodeEffectFlags.None &&
        BackdropBlurPx <= 0f &&
        ForegroundBlurPx <= 0f &&
        ExtraShadowCount == 0 &&
        InnerShadowCount == 0 &&
        FxDescriptorCount == 0 &&
        LightSceneIndex == 0;

    /// <inheritdoc />
    public readonly bool Equals(NodeEffectExt other) =>
        BitConverter.SingleToInt32Bits(BackdropBlurPx) == BitConverter.SingleToInt32Bits(other.BackdropBlurPx) &&
        BitConverter.SingleToInt32Bits(BackdropSaturation) == BitConverter.SingleToInt32Bits(other.BackdropSaturation) &&
        BitConverter.SingleToInt32Bits(ForegroundBlurPx) == BitConverter.SingleToInt32Bits(other.ForegroundBlurPx) &&
        Flags == other.Flags &&
        ExtraShadowStart == other.ExtraShadowStart &&
        ExtraShadowCount == other.ExtraShadowCount &&
        InnerShadowCount == other.InnerShadowCount &&
        InnerShadowStart == other.InnerShadowStart &&
        BackdropFallbackColor.Equals(other.BackdropFallbackColor) &&
        FxDescriptorStart == other.FxDescriptorStart &&
        FxDescriptorCount == other.FxDescriptorCount &&
        LightSceneIndex == other.LightSceneIndex;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is NodeEffectExt other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(BitConverter.SingleToInt32Bits(BackdropBlurPx));
        hash.Add(BitConverter.SingleToInt32Bits(BackdropSaturation));
        hash.Add(BitConverter.SingleToInt32Bits(ForegroundBlurPx));
        hash.Add(Flags);
        hash.Add(ExtraShadowStart);
        hash.Add(ExtraShadowCount);
        hash.Add(InnerShadowCount);
        hash.Add(InnerShadowStart);
        hash.Add(BackdropFallbackColor);
        hash.Add(FxDescriptorStart);
        hash.Add(FxDescriptorCount);
        hash.Add(LightSceneIndex);
        return hash.ToHashCode();
    }
}

/// <summary>
/// Blittable additional outer drop shadow layer (<c>24</c> bytes, align <c>4</c>) matching Rust
/// <c>abi_m6c::ExtraShadow</c> byte-for-byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct ExtraShadow : IEquatable<ExtraShadow>
{
    /// <summary>Horizontal shadow offset in logical points (offset <c>0</c>).</summary>
    public float OffsetX;

    /// <summary>Vertical shadow offset in logical points (offset <c>4</c>).</summary>
    public float OffsetY;

    /// <summary>Gaussian blur radius in logical points (offset <c>8</c>).</summary>
    public float BlurPx;

    /// <summary>Spread expansion in logical points (offset <c>12</c>).</summary>
    public float SpreadPx;

    /// <summary>Shadow color token (palette index or literal <c>0xRRGGBBAA</c>, offset <c>16</c>).</summary>
    public ColorToken Color;

    /// <summary>Creates an <see cref="ExtraShadow"/> from offset, blur, spread, and color.</summary>
    public ExtraShadow(float offsetX, float offsetY, float blurPx, float spreadPx, ColorToken color)
    {
        OffsetX = float.IsFinite(offsetX) ? offsetX : 0f;
        OffsetY = float.IsFinite(offsetY) ? offsetY : 0f;
        BlurPx = float.IsFinite(blurPx) && blurPx > 0f ? blurPx : 0f;
        SpreadPx = float.IsFinite(spreadPx) ? spreadPx : 0f;
        Color = color;
    }

    /// <inheritdoc />
    public readonly bool Equals(ExtraShadow other) =>
        BitConverter.SingleToInt32Bits(OffsetX) == BitConverter.SingleToInt32Bits(other.OffsetX) &&
        BitConverter.SingleToInt32Bits(OffsetY) == BitConverter.SingleToInt32Bits(other.OffsetY) &&
        BitConverter.SingleToInt32Bits(BlurPx) == BitConverter.SingleToInt32Bits(other.BlurPx) &&
        BitConverter.SingleToInt32Bits(SpreadPx) == BitConverter.SingleToInt32Bits(other.SpreadPx) &&
        Color.Equals(other.Color);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is ExtraShadow other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() =>
        HashCode.Combine(
            BitConverter.SingleToInt32Bits(OffsetX),
            BitConverter.SingleToInt32Bits(OffsetY),
            BitConverter.SingleToInt32Bits(BlurPx),
            BitConverter.SingleToInt32Bits(SpreadPx),
            Color);
}

/// <summary>
/// Public ergonomic outer drop-shadow specification used with <see cref="StyleOverride"/> multi-shadow builders.
/// </summary>
public readonly struct ShadowLayer : IEquatable<ShadowLayer>
{
    /// <summary>Horizontal offset in logical points.</summary>
    public readonly float OffsetX;

    /// <summary>Vertical offset in logical points.</summary>
    public readonly float OffsetY;

    /// <summary>Gaussian blur radius in logical points.</summary>
    public readonly float BlurPx;

    /// <summary>Spread expansion in logical points.</summary>
    public readonly float SpreadPx;

    /// <summary>Shadow color token.</summary>
    public readonly ColorToken Color;

    /// <summary>Creates a <see cref="ShadowLayer"/>.</summary>
    public ShadowLayer(float offsetX, float offsetY, float blurPx, float spreadPx, ColorToken color)
    {
        OffsetX = float.IsFinite(offsetX) ? offsetX : 0f;
        OffsetY = float.IsFinite(offsetY) ? offsetY : 0f;
        BlurPx = float.IsFinite(blurPx) && blurPx > 0f ? blurPx : 0f;
        SpreadPx = float.IsFinite(spreadPx) ? spreadPx : 0f;
        Color = color;
    }

    /// <summary>Converts this layer to an ABI <see cref="ExtraShadow"/>.</summary>
    public ExtraShadow ToExtraShadow() => new(OffsetX, OffsetY, BlurPx, SpreadPx, Color);

    /// <inheritdoc />
    public bool Equals(ShadowLayer other) =>
        BitConverter.SingleToInt32Bits(OffsetX) == BitConverter.SingleToInt32Bits(other.OffsetX) &&
        BitConverter.SingleToInt32Bits(OffsetY) == BitConverter.SingleToInt32Bits(other.OffsetY) &&
        BitConverter.SingleToInt32Bits(BlurPx) == BitConverter.SingleToInt32Bits(other.BlurPx) &&
        BitConverter.SingleToInt32Bits(SpreadPx) == BitConverter.SingleToInt32Bits(other.SpreadPx) &&
        Color.Equals(other.Color);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ShadowLayer other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(
            BitConverter.SingleToInt32Bits(OffsetX),
            BitConverter.SingleToInt32Bits(OffsetY),
            BitConverter.SingleToInt32Bits(BlurPx),
            BitConverter.SingleToInt32Bits(SpreadPx),
            Color);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(ShadowLayer left, ShadowLayer right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(ShadowLayer left, ShadowLayer right) => !left.Equals(right);
}

/// <summary>Field mask identifying which <see cref="NodeEffectPatch"/> channels are explicitly specified.</summary>
[Flags]
public enum NodeEffectPatchMask : ushort
{
    /// <summary>No effect fields patched.</summary>
    None = 0,

    /// <summary>Sets backdrop blur sigma.</summary>
    BackdropBlur = 1 << 0,

    /// <summary>Sets backdrop Rec. 709 saturation multiplier.</summary>
    BackdropSaturation = 1 << 1,

    /// <summary>Sets reduced-transparency fallback fill color.</summary>
    BackdropFallbackColor = 1 << 2,

    /// <summary>Sets foreground subtree blur sigma.</summary>
    ForegroundBlur = 1 << 3,

    /// <summary>Replaces extra outer shadows (slots 1..3).</summary>
    ExtraShadows = 1 << 4,

    /// <summary>Clears backdrop filter (<c>backdrop-blur-none</c>).</summary>
    ClearBackdrop = 1 << 5,

    /// <summary>Clears foreground blur (<c>blur-none</c>).</summary>
    ClearForegroundBlur = 1 << 6,

    /// <summary>Clears extra outer shadows (<c>shadow-none</c>).</summary>
    ClearExtraShadows = 1 << 7,

    /// <summary>Sets explicit solid-fallback override flag.</summary>
    BackdropFallbackSolid = 1 << 8,

    /// <summary>Sets or clears a dedicated Tailwind <c>ring-*</c> outer spread width without clobbering <c>shadow-*</c>.</summary>
    RingShadow = 1 << 9,

    /// <summary>Sets or clears the color of a dedicated Tailwind <c>ring-*</c> outer spread without altering its spread width.</summary>
    RingColor = 1 << 10,

    /// <summary>
    /// Marks <see cref="NodeEffectPatch.RingShadow"/>'s color as an implicit preset fallback (e.g. default
    /// <see cref="ThemeColorId.FocusRing"/>): preserved only when the base patch has no visible ring color.
    /// </summary>
    RingColorFallback = 1 << 11,
}

/// <summary>
/// Zero-GC blittable effect patch carried inside <see cref="StyleOverride"/> when
/// <see cref="StyleOverrideMask.Effects"/> (bit 63) is set.
/// </summary>
public readonly struct NodeEffectPatch : IEquatable<NodeEffectPatch>
{
    /// <summary>Empty effect patch.</summary>
    public static readonly NodeEffectPatch Empty;

    /// <summary>Bitmask of explicitly patched channels.</summary>
    public readonly NodeEffectPatchMask Mask;

    /// <summary>Logical backdrop blur sigma in points.</summary>
    public readonly float BackdropBlurPx;

    /// <summary>CSS Rec. 709 saturation multiplier.</summary>
    public readonly float BackdropSaturation;

    /// <summary>Reduced-transparency fallback fill color.</summary>
    public readonly ColorToken BackdropFallbackColor;

    /// <summary>True when solid fallback is explicitly forced on this node.</summary>
    public readonly bool BackdropFallbackSolid;

    /// <summary>Logical foreground subtree blur sigma in points.</summary>
    public readonly float ForegroundBlurPx;

    /// <summary>Number of inline extra shadows populated (<c>0..=3</c>).</summary>
    public readonly byte ExtraShadowCount;

    /// <summary>Extra outer shadow slot 0 (second total shadow).</summary>
    public readonly ExtraShadow ExtraShadow0;

    /// <summary>Extra outer shadow slot 1 (third total shadow).</summary>
    public readonly ExtraShadow ExtraShadow1;

    /// <summary>Extra outer shadow slot 2 (fourth total shadow).</summary>
    public readonly ExtraShadow ExtraShadow2;

    /// <summary>Optional dedicated Tailwind <c>ring-*</c> outer spread shadow (zero spread = cleared).</summary>
    public readonly ExtraShadow RingShadow;

    /// <summary>True when any channel is specified.</summary>
    public bool HasAny => Mask != NodeEffectPatchMask.None;

    /// <summary>Creates a <see cref="NodeEffectPatch"/>.</summary>
    public NodeEffectPatch(
        NodeEffectPatchMask mask,
        float backdropBlurPx = 0f,
        float backdropSaturation = 1f,
        ColorToken backdropFallbackColor = default,
        bool backdropFallbackSolid = false,
        float foregroundBlurPx = 0f,
        byte extraShadowCount = 0,
        ExtraShadow extraShadow0 = default,
        ExtraShadow extraShadow1 = default,
        ExtraShadow extraShadow2 = default,
        ExtraShadow ringShadow = default)
    {
        Mask = mask;
        BackdropBlurPx = float.IsFinite(backdropBlurPx) && backdropBlurPx > 0f
            ? MathF.Min(backdropBlurPx, NodeEffectExt.MaxBlurRadiusPx)
            : 0f;
        BackdropSaturation = float.IsFinite(backdropSaturation)
            ? Math.Clamp(backdropSaturation, 0f, NodeEffectExt.MaxBackdropSaturation)
            : 1f;
        BackdropFallbackColor = (mask & NodeEffectPatchMask.BackdropFallbackColor) != 0
            ? backdropFallbackColor
            : ColorToken.Transparent;
        BackdropFallbackSolid = backdropFallbackSolid;
        ForegroundBlurPx = float.IsFinite(foregroundBlurPx) && foregroundBlurPx > 0f
            ? MathF.Min(foregroundBlurPx, NodeEffectExt.MaxBlurRadiusPx)
            : 0f;
        ExtraShadowCount = Math.Min(extraShadowCount, NodeEffectExt.MaxExtraShadowsPerNode);
        ExtraShadow0 = extraShadow0;
        ExtraShadow1 = extraShadow1;
        ExtraShadow2 = extraShadow2;
        RingShadow = ringShadow;
    }

    /// <summary>Merges <paramref name="top"/> onto <paramref name="basePatch"/> with lossless clears (0 B GC).</summary>
    public static NodeEffectPatch Merge(in NodeEffectPatch basePatch, in NodeEffectPatch top)
    {
        if (!basePatch.HasAny)
        {
            return top;
        }

        if (!top.HasAny)
        {
            return basePatch;
        }

        NodeEffectPatchMask mask = basePatch.Mask | top.Mask;
        float backdropBlur;
        float backdropSat;
        bool fallbackSolid;
        if ((top.Mask & NodeEffectPatchMask.ClearBackdrop) != 0)
        {
            // Clear inherited backdrop channels first, then apply any explicit post-clear channels carried on top.
            mask &= ~(NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropSaturation | NodeEffectPatchMask.BackdropFallbackSolid);
            backdropBlur = (top.Mask & NodeEffectPatchMask.BackdropBlur) != 0 ? top.BackdropBlurPx : 0f;
            backdropSat = (top.Mask & NodeEffectPatchMask.BackdropSaturation) != 0 ? top.BackdropSaturation : 1f;
            fallbackSolid = (top.Mask & NodeEffectPatchMask.BackdropFallbackSolid) != 0 && top.BackdropFallbackSolid;
            mask |= top.Mask & (NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropSaturation | NodeEffectPatchMask.BackdropFallbackSolid);
        }
        else
        {
            backdropBlur = (top.Mask & NodeEffectPatchMask.BackdropBlur) != 0 ? top.BackdropBlurPx : basePatch.BackdropBlurPx;
            if ((top.Mask & NodeEffectPatchMask.BackdropBlur) != 0)
            {
                mask &= ~NodeEffectPatchMask.ClearBackdrop;
            }

            backdropSat = (top.Mask & NodeEffectPatchMask.BackdropSaturation) != 0
                ? top.BackdropSaturation
                : basePatch.BackdropSaturation;
            fallbackSolid = (top.Mask & NodeEffectPatchMask.BackdropFallbackSolid) != 0
                ? top.BackdropFallbackSolid
                : basePatch.BackdropFallbackSolid;
        }

        ColorToken fallbackColor = (top.Mask & NodeEffectPatchMask.BackdropFallbackColor) != 0
            ? top.BackdropFallbackColor
            : basePatch.BackdropFallbackColor;

        float fgBlur = (top.Mask & NodeEffectPatchMask.ClearForegroundBlur) != 0
            ? 0f
            : (top.Mask & NodeEffectPatchMask.ForegroundBlur) != 0 ? top.ForegroundBlurPx : basePatch.ForegroundBlurPx;
        if ((top.Mask & NodeEffectPatchMask.ClearForegroundBlur) != 0)
        {
            mask &= ~NodeEffectPatchMask.ForegroundBlur;
        }
        else if ((top.Mask & NodeEffectPatchMask.ForegroundBlur) != 0)
        {
            mask &= ~NodeEffectPatchMask.ClearForegroundBlur;
        }

        byte shadowCount = basePatch.ExtraShadowCount;
        ExtraShadow s0 = basePatch.ExtraShadow0;
        ExtraShadow s1 = basePatch.ExtraShadow1;
        ExtraShadow s2 = basePatch.ExtraShadow2;
        if ((top.Mask & NodeEffectPatchMask.ClearExtraShadows) != 0)
        {
            shadowCount = 0;
            s0 = default;
            s1 = default;
            s2 = default;
            mask &= ~NodeEffectPatchMask.ExtraShadows;
        }
        else if ((top.Mask & NodeEffectPatchMask.ExtraShadows) != 0)
        {
            shadowCount = top.ExtraShadowCount;
            s0 = top.ExtraShadow0;
            s1 = top.ExtraShadow1;
            s2 = top.ExtraShadow2;
            mask &= ~NodeEffectPatchMask.ClearExtraShadows;
        }

        bool topHasSpread = (top.Mask & NodeEffectPatchMask.RingShadow) != 0;
        bool topHasExplicitColor = (top.Mask & NodeEffectPatchMask.RingColor) != 0;
        bool topHasFallbackColor = (top.Mask & NodeEffectPatchMask.RingColorFallback) != 0;
        ExtraShadow ring;
        if (!topHasSpread && !topHasExplicitColor && !topHasFallbackColor)
        {
            ring = basePatch.RingShadow;
        }
        else
        {
            bool topCleared = topHasSpread && top.RingShadow.SpreadPx <= 0f;
            float spread = topHasSpread ? top.RingShadow.SpreadPx : basePatch.RingShadow.SpreadPx;
            ColorToken color;
            if (topHasExplicitColor)
            {
                // Explicit color (including post-reset ring-0; ring-brand) always wins over cleared or fallback colors.
                color = top.RingShadow.Color;
                mask &= ~NodeEffectPatchMask.RingColorFallback;
            }
            else if (topCleared)
            {
                color = default;
                mask &= ~(NodeEffectPatchMask.RingColor | NodeEffectPatchMask.RingColorFallback);
            }
            else if (topHasFallbackColor)
            {
                if (basePatch.RingShadow.Color.IsVisible)
                {
                    color = basePatch.RingShadow.Color;
                    if ((basePatch.Mask & NodeEffectPatchMask.RingColorFallback) == 0)
                    {
                        mask = (mask | NodeEffectPatchMask.RingColor) & ~NodeEffectPatchMask.RingColorFallback;
                    }
                }
                else
                {
                    color = top.RingShadow.Color;
                    bool baseExplicitlyClearedColor =
                        (basePatch.Mask & NodeEffectPatchMask.RingColor) != 0 ||
                        ((basePatch.Mask & NodeEffectPatchMask.RingShadow) != 0 && basePatch.RingShadow.SpreadPx <= 0f);
                    if (baseExplicitlyClearedColor)
                    {
                        mask = (mask | NodeEffectPatchMask.RingColor) & ~NodeEffectPatchMask.RingColorFallback;
                    }
                }
            }
            else if (topHasSpread && top.RingShadow.Color.IsVisible)
            {
                color = top.RingShadow.Color;
                mask = (mask | NodeEffectPatchMask.RingColor) & ~NodeEffectPatchMask.RingColorFallback;
            }
            else
            {
                color = basePatch.RingShadow.Color;
                if (spread > 0f &&
                    !color.IsVisible &&
                    (basePatch.Mask & NodeEffectPatchMask.RingColor) == 0 &&
                    (basePatch.Mask & NodeEffectPatchMask.RingShadow) != 0 &&
                    basePatch.RingShadow.SpreadPx <= 0f)
                {
                    color = ColorToken.FromTheme(ThemeColorId.FocusRing);
                    mask = (mask | NodeEffectPatchMask.RingColor) & ~NodeEffectPatchMask.RingColorFallback;
                }
            }

            ring = spread > 0f || color.IsVisible
                ? new ExtraShadow(0f, 0f, 0f, spread, color)
                : default;
        }

        return new NodeEffectPatch(
            mask,
            backdropBlur,
            backdropSat,
            fallbackColor,
            fallbackSolid,
            fgBlur,
            shadowCount,
            s0,
            s1,
            s2,
            ring);
    }

    /// <inheritdoc />
    public bool Equals(NodeEffectPatch other) =>
        Mask == other.Mask &&
        BitConverter.SingleToInt32Bits(BackdropBlurPx) == BitConverter.SingleToInt32Bits(other.BackdropBlurPx) &&
        BitConverter.SingleToInt32Bits(BackdropSaturation) == BitConverter.SingleToInt32Bits(other.BackdropSaturation) &&
        BackdropFallbackColor.Equals(other.BackdropFallbackColor) &&
        BackdropFallbackSolid == other.BackdropFallbackSolid &&
        BitConverter.SingleToInt32Bits(ForegroundBlurPx) == BitConverter.SingleToInt32Bits(other.ForegroundBlurPx) &&
        ExtraShadowCount == other.ExtraShadowCount &&
        ExtraShadow0.Equals(other.ExtraShadow0) &&
        ExtraShadow1.Equals(other.ExtraShadow1) &&
        ExtraShadow2.Equals(other.ExtraShadow2) &&
        RingShadow.Equals(other.RingShadow);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NodeEffectPatch other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(Mask);
        hash.Add(BitConverter.SingleToInt32Bits(BackdropBlurPx));
        hash.Add(BitConverter.SingleToInt32Bits(BackdropSaturation));
        hash.Add(BackdropFallbackColor);
        hash.Add(BackdropFallbackSolid);
        hash.Add(BitConverter.SingleToInt32Bits(ForegroundBlurPx));
        hash.Add(ExtraShadowCount);
        hash.Add(ExtraShadow0);
        hash.Add(ExtraShadow1);
        hash.Add(ExtraShadow2);
        hash.Add(RingShadow);
        return hash.ToHashCode();
    }

    /// <summary>Equality operator.</summary>
    public static bool operator ==(NodeEffectPatch left, NodeEffectPatch right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(NodeEffectPatch left, NodeEffectPatch right) => !left.Equals(right);
}
