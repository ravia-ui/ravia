using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>Feature bitflags packed into <see cref="ImageCrop.Flags"/>.</summary>
[Flags]
public enum ImageCropFlags : uint
{
    /// <summary>No optional flags set (full source image).</summary>
    None = 0,

    /// <summary>Normalized <see cref="ImageCrop.SrcX"/>/<see cref="ImageCrop.SrcY"/>/<see cref="ImageCrop.SrcW"/>/<see cref="ImageCrop.SrcH"/> pre-crop is active.</summary>
    HasSourceRect = 1u << 0,
}

/// <summary>
/// Blittable per-node <c>&lt;Image&gt;</c> / <c>&lt;SvgImage&gt;</c> focal-point, zoom, and optional
/// normalized <c>SourceRect</c> crop descriptor (<c>32</c> bytes, align <c>4</c>) matching
/// <c>ravia_native::abi_m5a2::ImageCrop</c>.
/// </summary>
/// <remarks>
/// Stored in <see cref="FrameArena"/>'s post-layout visual side-table so animating focal point or
/// zoom at 120 Hz triggers 0 <c>taffy</c> relayouts and 0 B GC.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public struct ImageCrop : IEquatable<ImageCrop>
{
    /// <summary>Normalized horizontal focal point in <c>[0, 1]</c> (<c>0.5</c> = center, offset <c>0</c>).</summary>
    public float FocalX;

    /// <summary>Normalized vertical focal point in <c>[0, 1]</c> (<c>0.5</c> = center, offset <c>4</c>).</summary>
    public float FocalY;

    /// <summary>Zoom multiplier (<c>&gt;= 1.0</c>, clamped to <c>[1, 16]</c> in renderer, offset <c>8</c>).</summary>
    public float Zoom;

    /// <summary>Feature bitflags (<see cref="ImageCropFlags"/>, offset <c>12</c>).</summary>
    public ImageCropFlags Flags;

    /// <summary>Normalized source sub-rect left coordinate in <c>[0, 1]</c> (offset <c>16</c>).</summary>
    public float SrcX;

    /// <summary>Normalized source sub-rect top coordinate in <c>[0, 1]</c> (offset <c>20</c>).</summary>
    public float SrcY;

    /// <summary>Normalized source sub-rect width in <c>(0, 1]</c> (offset <c>24</c>).</summary>
    public float SrcW;

    /// <summary>Normalized source sub-rect height in <c>(0, 1]</c> (offset <c>28</c>).</summary>
    public float SrcH;

    /// <summary>Default centered, unzoomed full-image crop (<c>FocalX = 0.5, FocalY = 0.5, Zoom = 1.0</c>).</summary>
    public static readonly ImageCrop Default = new(0.5f, 0.5f, 1f, ImageCropFlags.None, 0f, 0f, 1f, 1f);

    /// <summary>Creates an <see cref="ImageCrop"/> with explicit fields.</summary>
    public ImageCrop(
        float focalX,
        float focalY,
        float zoom,
        ImageCropFlags flags = ImageCropFlags.None,
        float srcX = 0f,
        float srcY = 0f,
        float srcW = 1f,
        float srcH = 1f)
    {
        FocalX = focalX;
        FocalY = focalY;
        Zoom = zoom;
        Flags = flags;
        SrcX = srcX;
        SrcY = srcY;
        SrcW = srcW;
        SrcH = srcH;
    }

    /// <summary>True when an explicit normalized <c>SourceRect</c> pre-crop is active.</summary>
    public readonly bool HasSourceRect => (Flags & ImageCropFlags.HasSourceRect) != 0;

    /// <summary>True when focal point is centered (<c>0.5, 0.5</c>), zoom is <c>1.0</c>, and no <c>SourceRect</c> is set.</summary>
    public readonly bool IsDefault =>
        !HasSourceRect &&
        MathF.Abs(FocalX - 0.5f) <= 1e-6f &&
        MathF.Abs(FocalY - 0.5f) <= 1e-6f &&
        MathF.Abs(Zoom - 1f) <= 1e-6f;

    /// <summary>
    /// Creates an <see cref="ImageCrop"/> from normalized <c>[0, 1]</c> focal coordinates
    /// (<c>0.5, 0.5</c> = center) and zoom factor (<c>&gt;= 1.0</c>, clamped to <c>[1, 16]</c>).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ImageCrop FromFocal(float focalX, float focalY, float zoom = 1f)
    {
        float fx = float.IsFinite(focalX) ? Math.Clamp(focalX, 0f, 1f) : 0.5f;
        float fy = float.IsFinite(focalY) ? Math.Clamp(focalY, 0f, 1f) : 0.5f;
        float z = float.IsFinite(zoom) ? Math.Clamp(zoom, 1f, 16f) : 1f;
        return new ImageCrop(fx, fy, z);
    }

    /// <summary>
    /// Creates an <see cref="ImageCrop"/> from Flutter / <c>pt_app</c> <c>[-1, 1]</c> alignment
    /// coordinates (<c>(0, 0)</c> = center, <c>(-1, -1)</c> = top-left, <c>(1, 1)</c> = bottom-right)
    /// and zoom factor (<c>&gt;= 1.0</c>).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ImageCrop FromAlignment(float alignX, float alignY, float zoom = 1f)
    {
        float fx = float.IsFinite(alignX) ? Math.Clamp((alignX + 1f) * 0.5f, 0f, 1f) : 0.5f;
        float fy = float.IsFinite(alignY) ? Math.Clamp((alignY + 1f) * 0.5f, 0f, 1f) : 0.5f;
        float z = float.IsFinite(zoom) ? Math.Clamp(zoom, 1f, 16f) : 1f;
        return new ImageCrop(fx, fy, z);
    }

    /// <summary>
    /// Creates an <see cref="ImageCrop"/> with a normalized <c>[0, 1]</c> source sub-rectangle applied
    /// prior to <see cref="ImageFit"/> and focal/zoom evaluation.
    /// </summary>
    public static ImageCrop FromSourceRect(float x, float y, float width, float height) =>
        Default.WithSourceRect(x, y, width, height);

    /// <summary>
    /// Returns a copy with a sanitized normalized <c>[0, 1]</c> source sub-rectangle attached.
    /// </summary>
    public readonly ImageCrop WithSourceRect(float x, float y, float width, float height)
    {
        float sx = float.IsFinite(x) ? Math.Clamp(x, 0f, 1f - 1e-4f) : 0f;
        float sy = float.IsFinite(y) ? Math.Clamp(y, 0f, 1f - 1e-4f) : 0f;
        float maxW = MathF.Max(1e-4f, 1f - sx);
        float maxH = MathF.Max(1e-4f, 1f - sy);
        float sw = float.IsFinite(width) && width > 0f ? Math.Clamp(width, 1e-4f, maxW) : maxW;
        float sh = float.IsFinite(height) && height > 0f ? Math.Clamp(height, 1e-4f, maxH) : maxH;
        return new ImageCrop(
            float.IsFinite(FocalX) ? Math.Clamp(FocalX, 0f, 1f) : 0.5f,
            float.IsFinite(FocalY) ? Math.Clamp(FocalY, 0f, 1f) : 0.5f,
            float.IsFinite(Zoom) ? Math.Clamp(Zoom, 1f, 16f) : 1f,
            Flags | ImageCropFlags.HasSourceRect,
            sx,
            sy,
            sw,
            sh);
    }

    /// <summary>Returns a sanitized copy guaranteed to satisfy native <c>abi_validate</c> bounds.</summary>
    public readonly ImageCrop Sanitize()
    {
        float fx = float.IsFinite(FocalX) ? Math.Clamp(FocalX, 0f, 1f) : 0.5f;
        float fy = float.IsFinite(FocalY) ? Math.Clamp(FocalY, 0f, 1f) : 0.5f;
        float z = float.IsFinite(Zoom) ? Math.Clamp(Zoom, 1f, 16f) : 1f;
        if (HasSourceRect)
        {
            return new ImageCrop(fx, fy, z, ImageCropFlags.None, 0f, 0f, 1f, 1f)
                .WithSourceRect(SrcX, SrcY, SrcW, SrcH);
        }

        return new ImageCrop(fx, fy, z);
    }

    /// <inheritdoc />
    public readonly bool Equals(ImageCrop other) =>
        BitConverter.SingleToInt32Bits(FocalX) == BitConverter.SingleToInt32Bits(other.FocalX) &&
        BitConverter.SingleToInt32Bits(FocalY) == BitConverter.SingleToInt32Bits(other.FocalY) &&
        BitConverter.SingleToInt32Bits(Zoom) == BitConverter.SingleToInt32Bits(other.Zoom) &&
        Flags == other.Flags &&
        BitConverter.SingleToInt32Bits(SrcX) == BitConverter.SingleToInt32Bits(other.SrcX) &&
        BitConverter.SingleToInt32Bits(SrcY) == BitConverter.SingleToInt32Bits(other.SrcY) &&
        BitConverter.SingleToInt32Bits(SrcW) == BitConverter.SingleToInt32Bits(other.SrcW) &&
        BitConverter.SingleToInt32Bits(SrcH) == BitConverter.SingleToInt32Bits(other.SrcH);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is ImageCrop other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(
        BitConverter.SingleToInt32Bits(FocalX),
        BitConverter.SingleToInt32Bits(FocalY),
        BitConverter.SingleToInt32Bits(Zoom),
        Flags,
        BitConverter.SingleToInt32Bits(SrcX),
        BitConverter.SingleToInt32Bits(SrcY),
        BitConverter.SingleToInt32Bits(SrcW),
        BitConverter.SingleToInt32Bits(SrcH));

    /// <summary>Value equality.</summary>
    public static bool operator ==(in ImageCrop left, in ImageCrop right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(in ImageCrop left, in ImageCrop right) => !left.Equals(right);
}
