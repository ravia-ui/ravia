using System.Buffers;

namespace Ravia;

/// <summary>Metadata produced by stateless off-thread image decoding.</summary>
public readonly record struct DecodedImageMetadata(
    uint NaturalWidth,
    uint NaturalHeight,
    uint DecodedWidth,
    uint DecodedHeight);

/// <summary>
/// Platform-agnostic byte fetcher returning compressed image bytes in an unmanaged
/// <see cref="UnmanagedByteBuffer"/> (zero managed LOH <c>byte[]</c> allocations).
/// </summary>
public interface IImageFetcher
{
    /// <summary>
    /// Fetches compressed image bytes for <paramref name="source"/> capped at <paramref name="maxBytes"/>.
    /// Returns <c>null</c> on unsupported source, missing file, HTTP error, or size cap violation.
    /// </summary>
    ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct);
}

/// <summary>
/// Stateless zero-LOH image loader invoked by <see cref="ImageCacheManager"/> for
/// <see cref="ImageSourceKind.Custom"/> cache misses (e.g., <c>Ravia.Maps</c> slippy tiles).
/// Avoids per-miss closure and delegate allocations while reusing Ravia's bounded off-thread decode
/// pool, GPU eviction tracking, and <c>RaviaOffscreenRenderer</c> synchronous staging mode.
/// </summary>
public interface ICustomImageLoader
{
    /// <summary>
    /// Asynchronously fetches compressed image bytes (PNG/JPEG/WebP) for <paramref name="cacheKey"/>
    /// into an unmanaged <see cref="UnmanagedByteBuffer"/> (disposed by <see cref="ImageCacheManager"/>
    /// immediately after native off-thread decoding).
    /// </summary>
    ValueTask<UnmanagedByteBuffer?> FetchAsync(string cacheKey, CancellationToken ct);

    /// <summary>
    /// Synchronously fetches compressed image bytes for <paramref name="cacheKey"/> when
    /// <see cref="ImageCacheManager.SynchronousMode"/> is enabled (e.g., <c>RaviaOffscreenRenderer</c>
    /// static export). Returns <c>null</c> when synchronous loading is unavailable.
    /// </summary>
    UnmanagedByteBuffer? TryFetchSync(string cacheKey)
    {
        _ = cacheKey;
        return null;
    }
}

/// <summary>
/// Native decoder and UI-thread staging seam implemented by <c>Ravia.Gpu.RaviaGpuContext</c>
/// (and mockable in unit tests without GPU hardware).
/// </summary>
public interface IImageDecoderBackend
{
    /// <summary>
    /// Statelessly decodes compressed image bytes off-thread into an owned opaque native buffer
    /// (<paramref name="decodedPtr"/>). Touches zero UI-thread context state.
    /// </summary>
    bool TryDecodeOffThread(
        ReadOnlySpan<byte> encodedBytes,
        uint maxTargetPx,
        out nint decodedPtr,
        out DecodedImageMetadata metadata);

    /// <summary>
    /// Statelessly decodes compressed image bytes off-thread into an owned opaque native buffer
    /// (<paramref name="decodedPtr"/>), enforcing optional width, height, and longest-edge physical
    /// pixel ceilings (<c>0</c> = unconstrained on that axis). Touches zero UI-thread context state.
    /// </summary>
    bool TryDecodeOffThreadFit(
        ReadOnlySpan<byte> encodedBytes,
        uint maxWidthPx,
        uint maxHeightPx,
        uint maxEdgePx,
        out nint decodedPtr,
        out DecodedImageMetadata metadata)
    {
        uint fallback = ResolveSingleAxisFallback(maxWidthPx, maxHeightPx, maxEdgePx);
        return TryDecodeOffThread(encodedBytes, fallback, out decodedPtr, out metadata);
    }

    /// <summary>Frees an unstaged native buffer returned by <see cref="TryDecodeOffThread"/>.</summary>
    void FreeDecoded(nint decodedPtr);

    /// <summary>
    /// Statelessly rasterizes UTF-8 SVG markup off-thread into an owned opaque native buffer
    /// (<paramref name="decodedPtr"/>), upscaling cleanly to <paramref name="maxTargetPx"/> while
    /// preserving logical <c>viewBox</c> natural dimensions.
    /// </summary>
    bool TryRasterizeSvgOffThread(
        ReadOnlySpan<byte> svgUtf8Bytes,
        uint maxTargetPx,
        out nint decodedPtr,
        out DecodedImageMetadata metadata) =>
        TryDecodeOffThread(svgUtf8Bytes, maxTargetPx, out decodedPtr, out metadata);

    /// <summary>
    /// Statelessly rasterizes UTF-8 SVG markup off-thread fitted inside optional
    /// (<paramref name="maxWidthPx"/>, <paramref name="maxHeightPx"/>, <paramref name="maxEdgePx"/>)
    /// physical pixel bounds while preserving <c>viewBox</c> aspect ratio.
    /// </summary>
    bool TryRasterizeSvgOffThreadFit(
        ReadOnlySpan<byte> svgUtf8Bytes,
        uint maxWidthPx,
        uint maxHeightPx,
        uint maxEdgePx,
        out nint decodedPtr,
        out DecodedImageMetadata metadata)
    {
        uint fallback = ResolveSingleAxisFallback(maxWidthPx, maxHeightPx, maxEdgePx);
        return TryRasterizeSvgOffThread(svgUtf8Bytes, fallback, out decodedPtr, out metadata);
    }

    private static uint ResolveSingleAxisFallback(uint maxWidthPx, uint maxHeightPx, uint maxEdgePx)
    {
        uint cap = maxEdgePx;
        if (maxWidthPx > 0 && (cap == 0 || maxWidthPx < cap))
        {
            cap = maxWidthPx;
        }

        if (maxHeightPx > 0 && (cap == 0 || maxHeightPx < cap))
        {
            cap = maxHeightPx;
        }

        return cap > 0 ? cap : 2048u;
    }

    /// <summary>
    /// UI-thread only: stages caller-supplied straight-alpha <c>RGBA8</c> pixels directly into the
    /// native staging store and returns its generation-tagged <see cref="ImageHandle"/>.
    /// </summary>
    bool TryStageRawRgba8OnUiThread(
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height,
        out ImageHandle handle)
    {
        _ = rgba8;
        _ = width;
        _ = height;
        handle = ImageHandle.None;
        return false;
    }

    /// <summary>
    /// UI-thread only: transfers ownership of <paramref name="decodedPtr"/> into the native staging
    /// store and returns its unique generation-tagged <see cref="ImageHandle"/>.
    /// </summary>
    bool TryStageOnUiThread(nint decodedPtr, out ImageHandle handle);

    /// <summary>UI-thread only: explicitly releases a staged/cached image handle.</summary>
    void ReleaseImage(ImageHandle handle);

    /// <summary>
    /// UI-thread only: drains GPU-evicted image handles into <paramref name="destination"/> with 0 B GC.
    /// </summary>
    int DrainEvictedImages(Span<ImageHandle> destination);

    /// <summary>
    /// Claims exclusive <see cref="ImageCacheManager"/> ownership of this backend's eviction queue.
    /// Returns <c>false</c> when another active manager already owns it.
    /// </summary>
    bool TryClaimImageManagerOwner(object owner)
    {
        _ = owner;
        return true;
    }

    /// <summary>Releases exclusive <see cref="ImageCacheManager"/> ownership claimed by <paramref name="owner"/>.</summary>
    void ReleaseImageManagerOwner(object owner)
    {
        _ = owner;
    }
}

/// <summary>
/// Zero-LOH local filesystem image fetcher streaming bytes directly into <see cref="UnmanagedByteBuffer"/>.
/// </summary>
public sealed class LocalFileImageFetcher : IImageFetcher
{
    private const int ChunkSize = 16 * 1024;

    /// <inheritdoc />
    public async ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct)
    {
        if (source.Kind != ImageSourceKind.File || string.IsNullOrWhiteSpace(source.Location))
        {
            return null;
        }

        string? path = ResolveLocalPath(source.Location);
        if (path is null)
        {
            return null;
        }

        FileInfo info = new(path);
        if (info.Length <= 0 || info.Length > maxBytes)
        {
            return null;
        }

        var buffer = new UnmanagedByteBuffer((int)info.Length);
        byte[] chunk = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                ChunkSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            while (true)
            {
                int read = await stream.ReadAsync(chunk.AsMemory(0, ChunkSize), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                if (!buffer.TryAppend(chunk.AsSpan(0, read), maxBytes))
                {
                    buffer.Dispose();
                    return null;
                }
            }

            if (buffer.Length == 0)
            {
                buffer.Dispose();
                return null;
            }

            return buffer;
        }
        catch
        {
            buffer.Dispose();
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    internal static string? ResolveLocalPath(string location)
    {
        if (File.Exists(location))
        {
            return location;
        }

        if (!Path.IsPathRooted(location))
        {
            string baseDir = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(baseDir))
            {
                string candidate = Path.Combine(baseDir, location);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
