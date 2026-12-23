using Ravia.Gpu;

namespace Ravia.Host.MacOS;

/// <summary>
/// Pure cross-platform CoreGraphics bitmap format mapping and exact-precedence input validation
/// for <see cref="MacOsCpuBitmapPresenter"/> (<c>M14</c> <c>D7a</c>).
/// </summary>
internal static class MacOsBitmapFormatPolicy
{
    /// <summary>
    /// <c>kCGBitmapByteOrder32Little (0x2000) | kCGImageAlphaPremultipliedFirst (2)</c> — zero-swizzle
    /// Quartz fast path for little-endian <see cref="RaviaCpuPixelFormat.Bgra8Premul"/>.
    /// </summary>
    internal const uint CGBitmapInfoBgra8Premul = 0x2000u | 2u;

    /// <summary>
    /// <c>kCGBitmapByteOrder32Big (0x4000) | kCGImageAlphaPremultipliedLast (1)</c> for
    /// <see cref="RaviaCpuPixelFormat.Rgba8Premul"/>.
    /// </summary>
    internal const uint CGBitmapInfoRgba8Premul = 0x4000u | 1u;

    /// <summary>
    /// <c>kCGBitmapByteOrder32Big (0x4000) | kCGImageAlphaLast (3)</c> for
    /// <see cref="RaviaCpuPixelFormat.Rgba8Straight"/>.
    /// </summary>
    internal const uint CGBitmapInfoRgba8Straight = 0x4000u | 3u;

    /// <summary><c>kCGRenderingIntentDefault</c> (<c>0</c>).</summary>
    internal const int CGRenderingIntentDefault = 0;

    /// <summary><c>kCGBlendModeCopy</c> (<c>17</c>) from <c>&lt;CoreGraphics/CGContext.h&gt;</c>.</summary>
    internal const int CGBlendModeCopy = 17;

    /// <summary>Maps a <see cref="RaviaCpuPixelFormat"/> to its exact macOS <c>CGBitmapInfo</c> bitmask (0 B GC).</summary>
    internal static bool TryResolveBitmapInfo(RaviaCpuPixelFormat format, out uint bitmapInfo)
    {
        switch (format)
        {
            case RaviaCpuPixelFormat.Bgra8Premul:
                bitmapInfo = CGBitmapInfoBgra8Premul;
                return true;
            case RaviaCpuPixelFormat.Rgba8Premul:
                bitmapInfo = CGBitmapInfoRgba8Premul;
                return true;
            case RaviaCpuPixelFormat.Rgba8Straight:
                bitmapInfo = CGBitmapInfoRgba8Straight;
                return true;
            default:
                bitmapInfo = 0u;
                return false;
        }
    }

    /// <summary>
    /// Validates <paramref name="pixels"/> and <paramref name="dpiScale"/> in exact <c>D7a-4</c> precedence order (0 B GC):
    /// <list type="number">
    /// <item>Scalar DPI/color-space/format/dimensions (<c>1..=16384</c>)/stride alignment &amp; lower bound → <see cref="RaviaStatus.InvalidArgument"/>.</item>
    /// <item><c>DataPtr == 0</c> → <see cref="RaviaStatus.NullPointer"/>.</item>
    /// <item><c>Height * StrideBytes &gt; 128 MiB</c> or tight buffer exceeds budget → <see cref="RaviaStatus.BudgetExceeded"/>.</item>
    /// <item><c>ByteLength &lt; Height * StrideBytes</c> → <see cref="RaviaStatus.InvalidArgument"/>.</item>
    /// </list>
    /// </summary>
    internal static RaviaStatus ValidatePresentInputs(
        in RaviaCpuPixelBufferView pixels,
        float dpiScale,
        out uint bitmapInfo,
        out uint tightRowBytes,
        out ulong tightTotalBytes)
    {
        bitmapInfo = 0u;
        tightRowBytes = 0u;
        tightTotalBytes = 0UL;

        if (!float.IsFinite(dpiScale) ||
            dpiScale <= 0f ||
            pixels.ColorSpace != RaviaCpuColorSpace.Srgb ||
            !TryResolveBitmapInfo(pixels.PixelFormat, out bitmapInfo) ||
            pixels.Width == 0u ||
            pixels.Height == 0u ||
            pixels.Width > CpuPixelBufferBounds.MaxDimension ||
            pixels.Height > CpuPixelBufferBounds.MaxDimension ||
            (pixels.StrideBytes & 3u) != 0u ||
            pixels.StrideBytes < (ulong)pixels.Width * 4UL)
        {
            bitmapInfo = 0u;
            return RaviaStatus.InvalidArgument;
        }

        if (pixels.DataPtr == 0)
        {
            bitmapInfo = 0u;
            return RaviaStatus.NullPointer;
        }

        ulong stridedBytes = (ulong)pixels.Height * pixels.StrideBytes;
        bool ok = CpuPixelBufferBounds.TryComputeBufferLength(
            pixels.Width,
            pixels.Height,
            out tightRowBytes,
            out tightTotalBytes,
            out bool exceedsBudget);
        if (stridedBytes > CpuPixelBufferBounds.MaxBufferBytes || exceedsBudget)
        {
            bitmapInfo = 0u;
            tightRowBytes = 0u;
            tightTotalBytes = 0UL;
            return RaviaStatus.BudgetExceeded;
        }

        if (!ok || (ulong)pixels.ByteLength < stridedBytes)
        {
            bitmapInfo = 0u;
            tightRowBytes = 0u;
            tightTotalBytes = 0UL;
            return RaviaStatus.InvalidArgument;
        }

        return RaviaStatus.Ok;
    }
}
