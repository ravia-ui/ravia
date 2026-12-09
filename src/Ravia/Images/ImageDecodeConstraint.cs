namespace Ravia;

/// <summary>
/// Zero-GC physical-pixel decode size ceiling for <c>&lt;Image&gt;</c> and <c>&lt;SvgImage&gt;</c>.
/// A value of <c>0</c> leaves that axis unconstrained. Effective decode bounds are always clamped to
/// the minimum of the laid-out physical pixel size and the specified ceiling (never upscaling raster images).
/// </summary>
public readonly struct ImageDecodeConstraint : IEquatable<ImageDecodeConstraint>
{
    /// <summary>Maximum allowed decode dimension matching <c>ravia_native</c>'s decompression-bomb limit.</summary>
    public const ushort MaxDimensionPx = 16384;

    /// <summary>No explicit decode ceiling (uses automatic layout-bucket sizing).</summary>
    public static ImageDecodeConstraint None => default;

    /// <summary>Optional maximum decoded width in physical pixels (<c>0</c> = unconstrained).</summary>
    public readonly ushort DecodeWidth;

    /// <summary>Optional maximum decoded height in physical pixels (<c>0</c> = unconstrained).</summary>
    public readonly ushort DecodeHeight;

    /// <summary>Optional maximum decoded longest edge in physical pixels (<c>0</c> = unconstrained).</summary>
    public readonly ushort MaxDecodeEdge;

    /// <summary>True when no explicit decode ceiling is specified.</summary>
    public bool IsUnconstrained => DecodeWidth == 0 && DecodeHeight == 0 && MaxDecodeEdge == 0;

    /// <summary>Creates an <see cref="ImageDecodeConstraint"/>, clamping values into <c>0..16384</c>.</summary>
    public ImageDecodeConstraint(int decodeWidth = 0, int decodeHeight = 0, int maxDecodeEdge = 0)
    {
        DecodeWidth = ClampDim(decodeWidth);
        DecodeHeight = ClampDim(decodeHeight);
        MaxDecodeEdge = ClampDim(maxDecodeEdge);
    }

    /// <summary>
    /// Resolves canonical effective decode bounds (<paramref name="targetWidthPx"/>,
    /// <paramref name="targetHeightPx"/>, <paramref name="maxEdgePx"/>) against a laid-out physical
    /// target <paramref name="layoutCapPx"/> with 0 B GC allocation.
    /// </summary>
    internal void ResolveEffectiveBounds(
        ushort layoutCapPx,
        out ushort targetWidthPx,
        out ushort targetHeightPx,
        out ushort maxEdgePx)
    {
        ushort cap = layoutCapPx == 0 ? (ushort)2048 : Math.Min(layoutCapPx, MaxDimensionPx);
        targetWidthPx = DecodeWidth > 0 ? Math.Min(cap, DecodeWidth) : (ushort)0;
        targetHeightPx = DecodeHeight > 0 ? Math.Min(cap, DecodeHeight) : (ushort)0;

        ushort edge = MaxDecodeEdge > 0 ? Math.Min(cap, MaxDecodeEdge) : cap;
        // Canonicalize maxEdgePx when both width and height are explicitly bounded so container
        // resizes past (DecodeWidth, DecodeHeight) map to one stable CacheKey without thrashing.
        if (targetWidthPx > 0 && targetHeightPx > 0)
        {
            edge = Math.Min(edge, Math.Max(targetWidthPx, targetHeightPx));
        }

        maxEdgePx = edge;
    }

    private static ushort ClampDim(int value)
    {
        if (value <= 0)
        {
            return 0;
        }

        return value >= MaxDimensionPx ? MaxDimensionPx : (ushort)value;
    }

    /// <inheritdoc />
    public bool Equals(ImageDecodeConstraint other) =>
        DecodeWidth == other.DecodeWidth &&
        DecodeHeight == other.DecodeHeight &&
        MaxDecodeEdge == other.MaxDecodeEdge;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ImageDecodeConstraint other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(DecodeWidth, DecodeHeight, MaxDecodeEdge);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(ImageDecodeConstraint left, ImageDecodeConstraint right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(ImageDecodeConstraint left, ImageDecodeConstraint right) => !left.Equals(right);
}
