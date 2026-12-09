namespace Ravia.Gpu;

public sealed unsafe partial class RaviaGpuContext
{
    /// <summary>
    /// Statelessly decodes compressed image bytes (<c>PNG</c>, <c>JPEG</c>, <c>WebP</c>, or <c>SVG</c>)
    /// off-thread while enforcing optional (<paramref name="maxWidthPx"/>, <paramref name="maxHeightPx"/>,
    /// <paramref name="maxEdgePx"/>) physical pixel ceilings (<c>0</c> = unconstrained on that axis).
    /// </summary>
    public static bool TryDecodeImageOffThreadFit(
        ReadOnlySpan<byte> encodedBytes,
        uint maxWidthPx,
        uint maxHeightPx,
        uint maxEdgePx,
        RaviaImageDecoderMode mode,
        out nint decodedPtr,
        out DecodedImageMetadata metadata)
    {
        decodedPtr = 0;
        metadata = default;
        if (encodedBytes.IsEmpty)
        {
            return false;
        }

        if (maxWidthPx == 0 && maxHeightPx == 0)
        {
            return TryDecodeImageOffThread(encodedBytes, maxEdgePx, mode, out decodedPtr, out metadata);
        }

        fixed (byte* bytesPtr = encodedBytes)
        {
            nint nativeDecoded = 0;
            RaviaDecodedImageInfo info = default;
            RaviaStatus status = NativeMethods.ImageDecodeFit(
                bytesPtr,
                (nuint)encodedBytes.Length,
                maxWidthPx,
                maxHeightPx,
                maxEdgePx,
                mode,
                &nativeDecoded,
                &info);
            if (status != RaviaStatus.Ok || nativeDecoded == 0)
            {
                return false;
            }

            decodedPtr = nativeDecoded;
            metadata = new DecodedImageMetadata(
                info.NaturalWidth,
                info.NaturalHeight,
                info.DecodedWidth,
                info.DecodedHeight);
            return true;
        }
    }

    /// <inheritdoc />
    public bool TryDecodeOffThreadFit(
        ReadOnlySpan<byte> encodedBytes,
        uint maxWidthPx,
        uint maxHeightPx,
        uint maxEdgePx,
        out nint decodedPtr,
        out DecodedImageMetadata metadata) =>
        TryDecodeImageOffThreadFit(
            encodedBytes,
            maxWidthPx,
            maxHeightPx,
            maxEdgePx,
            RaviaImageDecoderMode.Auto,
            out decodedPtr,
            out metadata);

    /// <inheritdoc />
    public bool TryRasterizeSvgOffThreadFit(
        ReadOnlySpan<byte> svgUtf8Bytes,
        uint maxWidthPx,
        uint maxHeightPx,
        uint maxEdgePx,
        out nint decodedPtr,
        out DecodedImageMetadata metadata)
    {
        decodedPtr = 0;
        metadata = default;
        if (svgUtf8Bytes.IsEmpty)
        {
            return false;
        }

        if (maxWidthPx == 0 && maxHeightPx == 0)
        {
            return TryRasterizeSvgOffThread(svgUtf8Bytes, maxEdgePx, out decodedPtr, out metadata);
        }

        uint clampedEdge = maxEdgePx == 0 ? 0u : Math.Min(maxEdgePx, ImageDecodeConstraint.MaxDimensionPx);
        uint clampedW = maxWidthPx == 0 ? 0u : Math.Min(maxWidthPx, ImageDecodeConstraint.MaxDimensionPx);
        uint clampedH = maxHeightPx == 0 ? 0u : Math.Min(maxHeightPx, ImageDecodeConstraint.MaxDimensionPx);
        uint capW = clampedW > 0
            ? (clampedEdge > 0 ? Math.Min(clampedW, clampedEdge) : clampedW)
            : (clampedEdge > 0 ? clampedEdge : 2048u);
        uint capH = clampedH > 0
            ? (clampedEdge > 0 ? Math.Min(clampedH, clampedEdge) : clampedH)
            : (clampedEdge > 0 ? clampedEdge : 2048u);

        fixed (byte* svgPtr = svgUtf8Bytes)
        {
            nint nativeDecoded = 0;
            RaviaDecodedImageInfo info = default;
            RaviaStatus status = NativeMethods.SvgRasterizeFit(
                svgPtr,
                (nuint)svgUtf8Bytes.Length,
                capW,
                capH,
                &nativeDecoded,
                &info);
            if (status != RaviaStatus.Ok || nativeDecoded == 0)
            {
                return false;
            }

            decodedPtr = nativeDecoded;
            metadata = new DecodedImageMetadata(
                info.NaturalWidth,
                info.NaturalHeight,
                info.DecodedWidth,
                info.DecodedHeight);
            return true;
        }
    }
}
