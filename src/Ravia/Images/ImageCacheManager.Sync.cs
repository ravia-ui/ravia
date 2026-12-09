using System.Buffers;
using System.Text;

namespace Ravia;

public sealed partial class ImageCacheManager
{
    /// <summary>
    /// Synchronously decodes/rasterizes <paramref name="source"/> at <paramref name="maxTargetPx"/>,
    /// stages it into the native context, and stores it in this cache so subsequent frames resolve
    /// immediately on Frame 1 (used by <c>RaviaOffscreenRenderer.PreloadImageSync</c>).
    /// </summary>
    public bool TryPreloadSync(
        in ImageSource source,
        ushort maxTargetPx,
        out ImageHandle handle,
        out DecodedImageMetadata metadata)
    {
        handle = ImageHandle.None;
        metadata = default;
        if (_disposed || source.IsEmpty)
        {
            return false;
        }

        if (source.Kind == ImageSourceKind.NativeHandle)
        {
            handle = source.Handle;
            return handle.IsValid;
        }

        if (string.IsNullOrEmpty(source.Location))
        {
            return false;
        }

        ushort targetPx = maxTargetPx == 0 ? (ushort)2048 : Math.Min(maxTargetPx, (ushort)16384);
        var key = new CacheKey(source.Kind, source.ResourceOwner, source.Location, targetPx);
        if (_entries.TryGetValue(key, out CacheEntry? existing) &&
            existing.Status == ImageLoadStatus.Ready &&
            existing.Handle.IsValid)
        {
            handle = existing.Handle;
            metadata = existing.Metadata;
            return true;
        }

        ImageLookupResult resolved = ResolveOrDecodeSynchronously(in source, key, ComponentId.None, _latestFrame, out DecodedImageMetadata resolvedMeta);
        if (resolved.Status == ImageLoadStatus.Ready && resolved.Handle.IsValid)
        {
            handle = resolved.Handle;
            metadata = resolvedMeta;
            return true;
        }

        return false;
    }

    private bool TryFindBestFitReadyEntry(CacheKey key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out CacheEntry? bestFit)
    {
        bestFit = null;
        foreach (KeyValuePair<CacheKey, CacheEntry> kv in _entries)
        {
            CacheKey candidateKey = kv.Key;
            CacheEntry candidate = kv.Value;
            if (candidate.Status != ImageLoadStatus.Ready ||
                !candidate.Handle.IsValid ||
                candidateKey.Kind != key.Kind ||
                !ReferenceEquals(candidateKey.ResourceOwner, key.ResourceOwner) ||
                !string.Equals(candidateKey.Location, key.Location, StringComparison.Ordinal))
            {
                continue;
            }

            if (key.HasFitBounds)
            {
                if (candidateKey.TargetWidthPx == key.TargetWidthPx &&
                    candidateKey.TargetHeightPx == key.TargetHeightPx &&
                    candidateKey.BucketPx >= key.BucketPx &&
                    (bestFit is null || candidateKey.BucketPx < bestFit.Key.BucketPx))
                {
                    bestFit = candidate;
                }
            }
            else if (!candidateKey.HasFitBounds &&
                     candidateKey.BucketPx >= key.BucketPx &&
                     (bestFit is null || candidateKey.BucketPx < bestFit.Key.BucketPx))
            {
                bestFit = candidate;
            }
        }

        return bestFit is not null;
    }

    private ImageLookupResult ResolveOrDecodeSynchronously(
        in ImageSource source,
        CacheKey key,
        ComponentId ownerId,
        uint currentFrame,
        out DecodedImageMetadata resolvedMetadata)
    {
        resolvedMetadata = default;
        if (TryFindBestFitReadyEntry(key, out CacheEntry? bestFit))
        {
            bestFit.LastAccessedFrame = currentFrame;
            AddSubscriberComponentIfMissing(bestFit, ownerId);
            resolvedMetadata = bestFit.Metadata;
            return new ImageLookupResult(ImageLoadStatus.Ready, bestFit.Handle);
        }

        PruneIfAtCapacity(currentFrame);

        bool decoded = TryDecodeSourceSync(in source, key, out nint decodedPtr, out DecodedImageMetadata metadata);
        var created = new CacheEntry
        {
            Key = key,
            Source = source,
            LastAccessedFrame = currentFrame,
        };
        AddSubscriberComponentIfMissing(created, ownerId);

        if (decoded && decodedPtr != 0 &&
            _decoder.TryStageOnUiThread(decodedPtr, out ImageHandle handle) &&
            handle.IsValid)
        {
            created.Status = ImageLoadStatus.Ready;
            created.Handle = handle;
            created.Metadata = metadata;
            _entries[key] = created;
            _handleToKey[handle] = key;
            resolvedMetadata = metadata;
            return new ImageLookupResult(ImageLoadStatus.Ready, handle);
        }

        if (decodedPtr != 0 && !decoded)
        {
            _decoder.FreeDecoded(decodedPtr);
        }

        created.Status = ImageLoadStatus.Failed;
        created.Handle = ImageHandle.None;
        _entries[key] = created;
        return new ImageLookupResult(ImageLoadStatus.Failed, ImageHandle.None);
    }

    private bool TryDecodeSourceSync(
        in ImageSource source,
        CacheKey key,
        out nint decodedPtr,
        out DecodedImageMetadata metadata)
    {
        decodedPtr = 0;
        metadata = default;

        switch (source.Kind)
        {
            case ImageSourceKind.Memory:
                return DecodeEncodedSpan(source.Bytes.Span, key, out decodedPtr, out metadata);

            case ImageSourceKind.SvgMarkup:
                return TryRasterizeSvgMarkup(source.SvgMarkup, key, out decodedPtr, out metadata);

            case ImageSourceKind.Embedded:
                {
                    using Stream? stream = source.OpenEmbeddedStream();
                    if (stream is null)
                    {
                        return false;
                    }

                    EmbeddedDecodeOutcome outcome = TryDecodeStreamSync(stream, key);
                    decodedPtr = outcome.DecodedPtr;
                    metadata = outcome.Metadata;
                    return outcome.Success;
                }

            case ImageSourceKind.File:
                {
                    if (string.IsNullOrWhiteSpace(source.Location))
                    {
                        return false;
                    }

                    string? path = LocalFileImageFetcher.ResolveLocalPath(source.Location);
                    if (path is null)
                    {
                        return false;
                    }

                    var info = new FileInfo(path);
                    if (info.Length <= 0 || info.Length > _maxDownloadBytes)
                    {
                        return false;
                    }

                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    EmbeddedDecodeOutcome outcome = TryDecodeStreamSync(stream, key);
                    decodedPtr = outcome.DecodedPtr;
                    metadata = outcome.Metadata;
                    return outcome.Success;
                }

            default:
                return false;
        }
    }

    private EmbeddedDecodeOutcome TryDecodeStreamSync(Stream stream, CacheKey key)
    {
        if (stream is UnmanagedMemoryStream ums)
        {
            if (TryDecodeUnmanagedMemoryStream(ums, key, out nint ptr, out DecodedImageMetadata meta))
            {
                return new EmbeddedDecodeOutcome(true, ptr, meta);
            }

            return default;
        }

        int initialCap = stream.CanSeek && stream.Length > 0 && stream.Length <= _maxDownloadBytes
            ? (int)stream.Length
            : 16 * 1024;
        using var buffer = new UnmanagedByteBuffer(initialCap);
        byte[] chunk = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            while (true)
            {
                int read = stream.Read(chunk, 0, chunk.Length);
                if (read <= 0)
                {
                    break;
                }

                if (!buffer.TryAppend(chunk.AsSpan(0, read), _maxDownloadBytes))
                {
                    return default;
                }
            }

            if (buffer.Length == 0)
            {
                return default;
            }

            if (DecodeEncodedSpan(buffer.WrittenSpan, key, out nint decodedPtr, out DecodedImageMetadata metadata))
            {
                return new EmbeddedDecodeOutcome(true, decodedPtr, metadata);
            }

            return default;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    private bool TryRasterizeSvgMarkup(
        string? svgMarkup,
        CacheKey key,
        out nint decodedPtr,
        out DecodedImageMetadata metadata)
    {
        decodedPtr = 0;
        metadata = default;
        if (string.IsNullOrWhiteSpace(svgMarkup))
        {
            return false;
        }

        int exactBytes = Encoding.UTF8.GetByteCount(svgMarkup);
        if (exactBytes <= 0 || exactBytes > _maxDownloadBytes)
        {
            return false;
        }

        byte[] rented = ArrayPool<byte>.Shared.Rent(exactBytes);
        try
        {
            int written = Encoding.UTF8.GetBytes(svgMarkup, rented);
            return key.HasFitBounds
                ? _decoder.TryRasterizeSvgOffThreadFit(
                    rented.AsSpan(0, written),
                    key.TargetWidthPx,
                    key.TargetHeightPx,
                    key.BucketPx,
                    out decodedPtr,
                    out metadata)
                : _decoder.TryRasterizeSvgOffThread(
                    rented.AsSpan(0, written),
                    key.BucketPx,
                    out decodedPtr,
                    out metadata);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }
}
