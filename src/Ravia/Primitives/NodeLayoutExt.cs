using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Reading, shaping, and Flexbox layout directionality for <see cref="NodeLayoutExt"/> and
/// <see cref="FrameBuilder.PushDirection(TextDirection)"/>.
/// </summary>
public enum TextDirection : byte
{
    /// <summary>Inherit parent container's effective direction (or root frame direction).</summary>
    Inherit = 0,

    /// <summary>Explicit Left-to-Right reading and layout direction.</summary>
    Ltr = 1,

    /// <summary>Explicit Right-to-Left reading and layout direction.</summary>
    Rtl = 2,

    /// <summary>
    /// UAX #9 first-strong paragraph direction heuristic on <c>&lt;Text&gt;</c> / <c>&lt;RichText&gt;</c>
    /// leaves (preserves parent container direction for layout).
    /// </summary>
    Auto = 3,
}

/// <summary>Bitflags packed into <see cref="NodeLayoutExt.Flags"/> matching Rust <c>abi_m7a::NODE_LAYOUT_FLAG_*</c>.</summary>
[Flags]
public enum NodeLayoutFlags : uint
{
    /// <summary>Default: inherit direction, logical text alignment, uniform <see cref="Style.BorderWidth"/>.</summary>
    None = 0u,

    /// <summary>2-bit mask storing <see cref="TextDirection"/> in bits <c>0..1</c>.</summary>
    DirectionMask = 0b11u,

    /// <summary>Explicit <see cref="TextDirection.Ltr"/> encoded in bits <c>0..1</c>.</summary>
    DirectionLtr = (uint)TextDirection.Ltr,

    /// <summary>Explicit <see cref="TextDirection.Rtl"/> encoded in bits <c>0..1</c>.</summary>
    DirectionRtl = (uint)TextDirection.Rtl,

    /// <summary>Explicit <see cref="TextDirection.Auto"/> encoded in bits <c>0..1</c>.</summary>
    DirectionAuto = (uint)TextDirection.Auto,

    /// <summary>
    /// Bit <c>2</c>: when set, <see cref="TextAlign.Start"/> and <see cref="TextAlign.End"/> remain
    /// physical Left and Right regardless of RTL (<c>text-left</c> / <c>text-right</c>); when clear,
    /// they are logical (<c>text-start</c> / <c>text-end</c>).
    /// </summary>
    TextAlignPhysical = 1u << 2,

    /// <summary>
    /// Bit <c>3</c>: when set, per-side Q12.4 <see cref="NodeLayoutExt.BorderTopPx16"/>..
    /// <see cref="NodeLayoutExt.BorderLeftPx16"/> override uniform <see cref="Style.BorderWidth"/>.
    /// </summary>
    HasPerSideBorders = 1u << 3,

    /// <summary>Bitmask of all defined bits (<c>0..3</c>); bits <c>4..31</c> are reserved zero.</summary>
    ValidMask = DirectionMask | TextAlignPhysical | HasPerSideBorders,
}

/// <summary>
/// Blittable per-node directionality, physical/logical text alignment, and Q12.4 per-side border
/// metadata (<c>12</c> bytes, align <c>4</c>) matching Rust <c>abi_m7a::NodeLayoutExt</c> byte-for-byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct NodeLayoutExt : IEquatable<NodeLayoutExt>
{
    /// <summary>Maximum representable logical pixel width in unsigned Q12.4 (<c>1/16 px</c>) format (<c>4095.9375 px</c>).</summary>
    public const float MaxBorderPx16 = 4095.9375f;

    /// <summary>Default empty descriptor (inherit direction, logical alignment, uniform border width).</summary>
    public static readonly NodeLayoutExt Default;

    /// <summary>Directionality, physical text alignment, and per-side border flags (offset <c>0</c>).</summary>
    public NodeLayoutFlags Flags;

    /// <summary>Top border width in <c>1/16</c> logical pixels (<c>0..65535</c>, offset <c>4</c>).</summary>
    public ushort BorderTopPx16;

    /// <summary>Right border width in <c>1/16</c> logical pixels (<c>0..65535</c>, offset <c>6</c>).</summary>
    public ushort BorderRightPx16;

    /// <summary>Bottom border width in <c>1/16</c> logical pixels (<c>0..65535</c>, offset <c>8</c>).</summary>
    public ushort BorderBottomPx16;

    /// <summary>Left border width in <c>1/16</c> logical pixels (<c>0..65535</c>, offset <c>10</c>).</summary>
    public ushort BorderLeftPx16;

    /// <summary>True when all fields are zero.</summary>
    public readonly bool IsDefault =>
        Flags == NodeLayoutFlags.None &&
        BorderTopPx16 == 0 &&
        BorderRightPx16 == 0 &&
        BorderBottomPx16 == 0 &&
        BorderLeftPx16 == 0;

    /// <summary>Explicit <see cref="Ravia.TextDirection"/> encoded in bits <c>0..1</c> of <see cref="Flags"/>.</summary>
    public TextDirection TextDirection
    {
        readonly get => (TextDirection)((uint)Flags & (uint)NodeLayoutFlags.DirectionMask);
        set => Flags = (Flags & ~NodeLayoutFlags.DirectionMask) | EncodeDirectionFlags(value);
    }

    /// <summary>True when <see cref="TextAlign.Start"/> / <see cref="TextAlign.End"/> are physical Left / Right.</summary>
    public bool IsTextAlignPhysical
    {
        readonly get => (Flags & NodeLayoutFlags.TextAlignPhysical) != 0;
        set => Flags = value ? (Flags | NodeLayoutFlags.TextAlignPhysical) : (Flags & ~NodeLayoutFlags.TextAlignPhysical);
    }

    /// <summary>True when per-side Q12.4 border widths override uniform <see cref="Style.BorderWidth"/>.</summary>
    public bool HasPerSideBorders
    {
        readonly get => (Flags & NodeLayoutFlags.HasPerSideBorders) != 0;
        set => Flags = value ? (Flags | NodeLayoutFlags.HasPerSideBorders) : (Flags & ~NodeLayoutFlags.HasPerSideBorders);
    }

    /// <summary>Encodes <paramref name="direction"/> into bits <c>0..1</c> of <see cref="NodeLayoutFlags"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static NodeLayoutFlags EncodeDirectionFlags(TextDirection direction) =>
        (NodeLayoutFlags)((uint)direction & (uint)NodeLayoutFlags.DirectionMask);

    /// <summary>
    /// Encodes a logical pixel thickness into unsigned Q12.4 (<c>1/16 px</c>), clamping non-finite or
    /// non-positive values to <c>0</c> and values <c>&gt;= 4095.9375</c> to <see cref="ushort.MaxValue"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort EncodePx16(float px)
    {
        if (!float.IsFinite(px) || px <= 0f)
        {
            return 0;
        }

        if (px >= MaxBorderPx16)
        {
            return ushort.MaxValue;
        }

        float scaled = MathF.Round(px * 16f, MidpointRounding.AwayFromZero);
        if (scaled <= 0f)
        {
            return 0;
        }

        return scaled >= ushort.MaxValue ? ushort.MaxValue : (ushort)scaled;
    }

    /// <summary>Decodes an unsigned Q12.4 (<c>1/16 px</c>) thickness into logical points.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float DecodePx16(ushort px16) => px16 * (1f / 16f);

    /// <summary>Creates a <see cref="NodeLayoutExt"/> with explicit per-side logical pixel border widths.</summary>
    public static NodeLayoutExt FromBorderWidths(float top, float right, float bottom, float left) =>
        new()
        {
            Flags = NodeLayoutFlags.HasPerSideBorders,
            BorderTopPx16 = EncodePx16(top),
            BorderRightPx16 = EncodePx16(right),
            BorderBottomPx16 = EncodePx16(bottom),
            BorderLeftPx16 = EncodePx16(left),
        };

    /// <summary>Resolves effective per-side logical border widths, falling back to <paramref name="uniformBorderWidth"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void ResolveBorderWidths(
        float uniformBorderWidth,
        out float top,
        out float right,
        out float bottom,
        out float left)
    {
        if (HasPerSideBorders)
        {
            top = DecodePx16(BorderTopPx16);
            right = DecodePx16(BorderRightPx16);
            bottom = DecodePx16(BorderBottomPx16);
            left = DecodePx16(BorderLeftPx16);
        }
        else
        {
            float w = float.IsFinite(uniformBorderWidth) && uniformBorderWidth > 0f ? uniformBorderWidth : 0f;
            top = w;
            right = w;
            bottom = w;
            left = w;
        }
    }

    /// <inheritdoc />
    public readonly bool Equals(NodeLayoutExt other) =>
        Flags == other.Flags &&
        BorderTopPx16 == other.BorderTopPx16 &&
        BorderRightPx16 == other.BorderRightPx16 &&
        BorderBottomPx16 == other.BorderBottomPx16 &&
        BorderLeftPx16 == other.BorderLeftPx16;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is NodeLayoutExt other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() =>
        HashCode.Combine(Flags, BorderTopPx16, BorderRightPx16, BorderBottomPx16, BorderLeftPx16);

    /// <summary>Value equality.</summary>
    public static bool operator ==(in NodeLayoutExt left, in NodeLayoutExt right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(in NodeLayoutExt left, in NodeLayoutExt right) => !left.Equals(right);
}

/// <summary>Field bitmask identifying which channels are explicitly specified on a <see cref="NodeLayoutPatch"/>.</summary>
[Flags]
public enum NodeLayoutPatchMask : uint
{
    /// <summary>No layout-ext fields overridden.</summary>
    None = 0u,

    /// <summary>Overrides <see cref="NodeLayoutExt.TextDirection"/>.</summary>
    TextDirection = 1u << 0,

    /// <summary>Overrides <see cref="NodeLayoutExt.IsTextAlignPhysical"/>.</summary>
    TextAlignPhysical = 1u << 1,

    /// <summary>Overrides <see cref="NodeLayoutExt.BorderTopPx16"/> (enabling per-side borders).</summary>
    BorderTop = 1u << 2,

    /// <summary>Overrides <see cref="NodeLayoutExt.BorderRightPx16"/> (enabling per-side borders).</summary>
    BorderRight = 1u << 3,

    /// <summary>Overrides <see cref="NodeLayoutExt.BorderBottomPx16"/> (enabling per-side borders).</summary>
    BorderBottom = 1u << 4,

    /// <summary>Overrides <see cref="NodeLayoutExt.BorderLeftPx16"/> (enabling per-side borders).</summary>
    BorderLeft = 1u << 5,

    /// <summary>Explicitly clears <see cref="NodeLayoutFlags.HasPerSideBorders"/> back to uniform <see cref="Style.BorderWidth"/>.</summary>
    ClearPerSideBorders = 1u << 6,

    /// <summary>All four per-side border bits.</summary>
    BorderSidesAll = BorderTop | BorderRight | BorderBottom | BorderLeft,
}

/// <summary>
/// Compact (<c>16</c>-byte) zero-GC patch carried on <see cref="StyleOverride"/> for directionality,
/// physical vs. logical text alignment, and Q12.4 per-side border widths.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct NodeLayoutPatch : IEquatable<NodeLayoutPatch>
{
    private const byte FlagTextAlignPhysical = 1 << 0;

    /// <summary>Explicitly specified field mask (offset <c>0</c>).</summary>
    public NodeLayoutPatchMask Mask;

    /// <summary>Patched <see cref="TextDirection"/> when <see cref="NodeLayoutPatchMask.TextDirection"/> is set (offset <c>4</c>).</summary>
    public TextDirection Direction;

    /// <summary>Boolean flag bits (bit <c>0</c> = <see cref="IsTextAlignPhysical"/>, offset <c>5</c>).</summary>
    public byte Flags;

    /// <summary>Reserved alignment padding (offset <c>6</c>).</summary>
    public ushort Reserved;

    /// <summary>Pre-quantized Q12.4 top border width (offset <c>8</c>).</summary>
    public ushort BorderTopPx16;

    /// <summary>Pre-quantized Q12.4 right border width (offset <c>10</c>).</summary>
    public ushort BorderRightPx16;

    /// <summary>Pre-quantized Q12.4 bottom border width (offset <c>12</c>).</summary>
    public ushort BorderBottomPx16;

    /// <summary>Pre-quantized Q12.4 left border width (offset <c>14</c>).</summary>
    public ushort BorderLeftPx16;

    /// <summary>True when at least one field is masked.</summary>
    public readonly bool HasAny => Mask != NodeLayoutPatchMask.None;

    /// <summary>True when at least one per-side border channel is masked.</summary>
    public readonly bool HasBorderSides => (Mask & NodeLayoutPatchMask.BorderSidesAll) != 0;

    /// <summary>True when <see cref="NodeLayoutPatchMask.TextAlignPhysical"/> specifies physical Left/Right alignment.</summary>
    public bool IsTextAlignPhysical
    {
        readonly get => (Flags & FlagTextAlignPhysical) != 0;
        set => Flags = value ? (byte)(Flags | FlagTextAlignPhysical) : (byte)(Flags & ~FlagTextAlignPhysical);
    }

    /// <summary>Creates a patch setting <see cref="Direction"/>.</summary>
    public static NodeLayoutPatch ForDirection(TextDirection direction) =>
        new()
        {
            Mask = NodeLayoutPatchMask.TextDirection,
            Direction = (TextDirection)((byte)direction & 0b11),
        };

    /// <summary>Creates a patch setting <see cref="IsTextAlignPhysical"/>.</summary>
    public static NodeLayoutPatch ForTextAlignPhysical(bool physical) =>
        new()
        {
            Mask = NodeLayoutPatchMask.TextAlignPhysical,
            Flags = physical ? FlagTextAlignPhysical : (byte)0,
        };

    /// <summary>Creates a patch clearing per-side borders back to uniform <see cref="Style.BorderWidth"/>.</summary>
    public static NodeLayoutPatch ForClearPerSideBorders() =>
        new() { Mask = NodeLayoutPatchMask.ClearPerSideBorders };

    /// <summary>Creates a patch setting all four per-side border widths in logical pixels.</summary>
    public static NodeLayoutPatch ForBorderSides(float top, float right, float bottom, float left) =>
        new()
        {
            Mask = NodeLayoutPatchMask.BorderSidesAll,
            BorderTopPx16 = NodeLayoutExt.EncodePx16(top),
            BorderRightPx16 = NodeLayoutExt.EncodePx16(right),
            BorderBottomPx16 = NodeLayoutExt.EncodePx16(bottom),
            BorderLeftPx16 = NodeLayoutExt.EncodePx16(left),
        };

    /// <summary>Creates a patch seeding all four sides from a uniform Q12.4 thickness.</summary>
    internal static NodeLayoutPatch ForUniformSeededSides(ushort uniformPx16) =>
        new()
        {
            Mask = NodeLayoutPatchMask.BorderSidesAll,
            BorderTopPx16 = uniformPx16,
            BorderRightPx16 = uniformPx16,
            BorderBottomPx16 = uniformPx16,
            BorderLeftPx16 = uniformPx16,
        };

    /// <summary>
    /// Applies masked fields onto <paramref name="target"/> in place (0 B GC), seeding unpatched
    /// sides from <paramref name="baseUniformBorderWidth"/> when transitioning from uniform to per-side borders.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void ApplyTo(ref NodeLayoutExt target, float baseUniformBorderWidth = 0f)
    {
        NodeLayoutPatchMask m = Mask;
        if (m == NodeLayoutPatchMask.None)
        {
            return;
        }

        if ((m & NodeLayoutPatchMask.TextDirection) != 0)
        {
            target.TextDirection = Direction;
        }

        if ((m & NodeLayoutPatchMask.TextAlignPhysical) != 0)
        {
            target.IsTextAlignPhysical = IsTextAlignPhysical;
        }

        if ((m & NodeLayoutPatchMask.ClearPerSideBorders) != 0)
        {
            target.HasPerSideBorders = false;
            target.BorderTopPx16 = 0;
            target.BorderRightPx16 = 0;
            target.BorderBottomPx16 = 0;
            target.BorderLeftPx16 = 0;
        }

        if ((m & NodeLayoutPatchMask.BorderSidesAll) != 0)
        {
            if (!target.HasPerSideBorders)
            {
                ushort seed = NodeLayoutExt.EncodePx16(baseUniformBorderWidth);
                target.BorderTopPx16 = seed;
                target.BorderRightPx16 = seed;
                target.BorderBottomPx16 = seed;
                target.BorderLeftPx16 = seed;
                target.HasPerSideBorders = true;
            }

            if ((m & NodeLayoutPatchMask.BorderTop) != 0)
            {
                target.BorderTopPx16 = BorderTopPx16;
            }

            if ((m & NodeLayoutPatchMask.BorderRight) != 0)
            {
                target.BorderRightPx16 = BorderRightPx16;
            }

            if ((m & NodeLayoutPatchMask.BorderBottom) != 0)
            {
                target.BorderBottomPx16 = BorderBottomPx16;
            }

            if ((m & NodeLayoutPatchMask.BorderLeft) != 0)
            {
                target.BorderLeftPx16 = BorderLeftPx16;
            }
        }
    }

    /// <summary>Losslessly merges <paramref name="overlay"/> on top of <paramref name="basePatch"/> (0 B GC).</summary>
    public static NodeLayoutPatch Merge(in NodeLayoutPatch basePatch, in NodeLayoutPatch overlay)
    {
        if (!overlay.HasAny)
        {
            return basePatch;
        }

        if (!basePatch.HasAny)
        {
            return overlay;
        }

        NodeLayoutPatch merged = basePatch;
        NodeLayoutPatchMask om = overlay.Mask;
        if ((om & NodeLayoutPatchMask.TextDirection) != 0)
        {
            merged.Mask |= NodeLayoutPatchMask.TextDirection;
            merged.Direction = overlay.Direction;
        }

        if ((om & NodeLayoutPatchMask.TextAlignPhysical) != 0)
        {
            merged.Mask |= NodeLayoutPatchMask.TextAlignPhysical;
            merged.IsTextAlignPhysical = overlay.IsTextAlignPhysical;
        }

        if ((om & NodeLayoutPatchMask.ClearPerSideBorders) != 0)
        {
            merged.Mask = (merged.Mask & ~NodeLayoutPatchMask.BorderSidesAll) | NodeLayoutPatchMask.ClearPerSideBorders;
            merged.BorderTopPx16 = 0;
            merged.BorderRightPx16 = 0;
            merged.BorderBottomPx16 = 0;
            merged.BorderLeftPx16 = 0;
        }

        if ((om & NodeLayoutPatchMask.BorderSidesAll) != 0)
        {
            merged.Mask |= om & NodeLayoutPatchMask.BorderSidesAll;
            if ((om & NodeLayoutPatchMask.BorderTop) != 0)
            {
                merged.BorderTopPx16 = overlay.BorderTopPx16;
            }

            if ((om & NodeLayoutPatchMask.BorderRight) != 0)
            {
                merged.BorderRightPx16 = overlay.BorderRightPx16;
            }

            if ((om & NodeLayoutPatchMask.BorderBottom) != 0)
            {
                merged.BorderBottomPx16 = overlay.BorderBottomPx16;
            }

            if ((om & NodeLayoutPatchMask.BorderLeft) != 0)
            {
                merged.BorderLeftPx16 = overlay.BorderLeftPx16;
            }
        }

        return merged;
    }

    /// <inheritdoc />
    public readonly bool Equals(NodeLayoutPatch other)
    {
        if (Mask != other.Mask)
        {
            return false;
        }

        if (Mask == NodeLayoutPatchMask.None)
        {
            return true;
        }

        if ((Mask & NodeLayoutPatchMask.TextDirection) != 0 && Direction != other.Direction)
        {
            return false;
        }

        if ((Mask & NodeLayoutPatchMask.TextAlignPhysical) != 0 && IsTextAlignPhysical != other.IsTextAlignPhysical)
        {
            return false;
        }

        if ((Mask & NodeLayoutPatchMask.BorderTop) != 0 && BorderTopPx16 != other.BorderTopPx16)
        {
            return false;
        }

        if ((Mask & NodeLayoutPatchMask.BorderRight) != 0 && BorderRightPx16 != other.BorderRightPx16)
        {
            return false;
        }

        if ((Mask & NodeLayoutPatchMask.BorderBottom) != 0 && BorderBottomPx16 != other.BorderBottomPx16)
        {
            return false;
        }

        if ((Mask & NodeLayoutPatchMask.BorderLeft) != 0 && BorderLeftPx16 != other.BorderLeftPx16)
        {
            return false;
        }

        return true;
    }

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is NodeLayoutPatch other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
    {
        if (Mask == NodeLayoutPatchMask.None)
        {
            return 0;
        }

        HashCode hc = default;
        hc.Add(Mask);
        if ((Mask & NodeLayoutPatchMask.TextDirection) != 0)
        {
            hc.Add(Direction);
        }

        if ((Mask & NodeLayoutPatchMask.TextAlignPhysical) != 0)
        {
            hc.Add(IsTextAlignPhysical);
        }

        if ((Mask & NodeLayoutPatchMask.BorderTop) != 0)
        {
            hc.Add(BorderTopPx16);
        }

        if ((Mask & NodeLayoutPatchMask.BorderRight) != 0)
        {
            hc.Add(BorderRightPx16);
        }

        if ((Mask & NodeLayoutPatchMask.BorderBottom) != 0)
        {
            hc.Add(BorderBottomPx16);
        }

        if ((Mask & NodeLayoutPatchMask.BorderLeft) != 0)
        {
            hc.Add(BorderLeftPx16);
        }

        return hc.ToHashCode();
    }

    /// <summary>Value equality.</summary>
    public static bool operator ==(in NodeLayoutPatch left, in NodeLayoutPatch right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(in NodeLayoutPatch left, in NodeLayoutPatch right) => !left.Equals(right);
}
