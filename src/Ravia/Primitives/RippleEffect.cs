using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Semantic color source for a single-pass SDF Material tap-ripple (<c>ripple</c>, <c>ripple-accent</c>, <c>ripple-none</c>).
/// </summary>
public enum RippleColorMode : byte
{
    /// <summary>No ripple effect (<c>ripple-none</c>).</summary>
    None = 0,

    /// <summary>Default adaptive ripple tinted from <see cref="ThemeColorId.TextPrimary"/> (<c>ripple</c>).</summary>
    Auto = 1,

    /// <summary>Brand accent ripple tinted from <see cref="ThemeColorId.Accent"/> (<c>ripple-accent</c>).</summary>
    Accent = 2,
}

/// <summary>
/// Blittable single-pass SDF tap-ripple entry stored in <see cref="FrameArena"/>'s side-table
/// (<c>32</c> bytes, align <c>4</c>) and rendered inside <c>primitives.wgsl</c> (<c>KIND_RIPPLE = 4</c>)
/// with zero <c>taffy</c> relayouts.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct RippleEffect : IEquatable<RippleEffect>
{
    /// <summary>Target <see cref="ElementNode"/> index in the active half-arena (offset <c>0</c>).</summary>
    public uint TargetNodeIndex;

    /// <summary>Normalized horizontal ripple origin within the target box in <c>[0, 1]</c> (offset <c>4</c>).</summary>
    public float OriginU;

    /// <summary>Normalized vertical ripple origin within the target box in <c>[0, 1]</c> (offset <c>8</c>).</summary>
    public float OriginV;

    /// <summary>Current expanding ripple radius in logical points (offset <c>12</c>).</summary>
    public float RadiusPt;

    /// <summary>Anti-aliased circular edge feather in logical points (offset <c>16</c>).</summary>
    public float SoftnessPt;

    /// <summary>Current ripple opacity multiplier in <c>[0, 1]</c> (offset <c>20</c>).</summary>
    public float Alpha;

    /// <summary>Semantic or literal ripple color token (offset <c>24</c>).</summary>
    public ColorToken Color;

    /// <summary>Creates a <see cref="RippleEffect"/>.</summary>
    public RippleEffect(
        uint targetNodeIndex,
        float originU,
        float originV,
        float radiusPt,
        float softnessPt,
        float alpha,
        ColorToken color)
    {
        TargetNodeIndex = targetNodeIndex;
        OriginU = originU;
        OriginV = originV;
        RadiusPt = radiusPt;
        SoftnessPt = softnessPt;
        Alpha = alpha;
        Color = color;
    }

    /// <inheritdoc />
    public readonly bool Equals(RippleEffect other) =>
        TargetNodeIndex == other.TargetNodeIndex &&
        BitConverter.SingleToInt32Bits(OriginU) == BitConverter.SingleToInt32Bits(other.OriginU) &&
        BitConverter.SingleToInt32Bits(OriginV) == BitConverter.SingleToInt32Bits(other.OriginV) &&
        BitConverter.SingleToInt32Bits(RadiusPt) == BitConverter.SingleToInt32Bits(other.RadiusPt) &&
        BitConverter.SingleToInt32Bits(SoftnessPt) == BitConverter.SingleToInt32Bits(other.SoftnessPt) &&
        BitConverter.SingleToInt32Bits(Alpha) == BitConverter.SingleToInt32Bits(other.Alpha) &&
        Color.Equals(other.Color);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is RippleEffect other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(
        TargetNodeIndex,
        BitConverter.SingleToInt32Bits(OriginU),
        BitConverter.SingleToInt32Bits(OriginV),
        BitConverter.SingleToInt32Bits(RadiusPt),
        BitConverter.SingleToInt32Bits(SoftnessPt),
        BitConverter.SingleToInt32Bits(Alpha),
        Color);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RippleEffect left, RippleEffect right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RippleEffect left, RippleEffect right) => !left.Equals(right);
}
