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

        EmbeddedDecodeOutcome decodedOutcome = TryDecodeSourceSync(in source, key);
        var created = new CacheEntry
        {
            Key = key,
            Source = source,
            LastAccessedFrame = currentFrame,
        };
        AddSubscriberComponentIfMissing(created, ownerId);

        var syncCompletion = new DecodeCompletion(
            key,
            decodedOutcome.DecodedPtr,
            decodedOutcome.Metadata,
            decodedOutcome.Success,
            decodedOutcome.PayloadKind,
            decodedOutcome.AnimatedMetadata,
            decodedOutcome.PayloadByteLength);

        if (TryStageCompletionPayloadOnUiThread(in syncCompletion, in source, out ImageHandle handle))
        {
            DecodedImageMetadata resolvedMetaLocal = decodedOutcome.Metadata;
            created.Status = ImageLoadStatus.Ready;
            created.Handle = handle;
            created.Metadata = resolvedMetaLocal;
            _entries[key] = created;
            _handleToKey[handle] = key;
            RecordNaturalSize(in source, in resolvedMetaLocal);
            resolvedMetadata = resolvedMetaLocal;
            return new ImageLookupResult(ImageLoadStatus.Ready, handle);
        }

        if (!decodedOutcome.Success)
        {
            FreeUnstagedPayload(in syncCompletion);
        }

        created.Status = ImageLoadStatus.Failed;
        created.Handle = ImageHandle.None;
        _entries[key] = created;
        return new ImageLookupResult(ImageLoadStatus.Failed, ImageHandle.None);
    }

    private EmbeddedDecodeOutcome TryDecodeSourceSync(in ImageSource source, CacheKey key)
    {
        switch (source.Kind)
        {
            case ImageSourceKind.Memory:
                return TryDecodeEncodedExtended(
                    source.Bytes.Span,
                    key,
                    out DecodePayloadKind memKind,
                    out nint memPtr,
                    out int memLen,
                    out DecodedImageMetadata memMeta,
                    out AnimatedImageMetadata memAnim)
                    ? new EmbeddedDecodeOutcome(true, memPtr, memMeta, (byte)memKind, memAnim, memLen)
                    : default;

            case ImageSourceKind.SvgMarkup:
                return TryRasterizeSvgMarkup(source.SvgMarkup, key, out nint svgPtr, out DecodedImageMetadata svgMeta)
                    ? new EmbeddedDecodeOutcome(true, svgPtr, svgMeta)
                    : default;

            case ImageSourceKind.Embedded:
                {
                    using Stream? stream = source.OpenEmbeddedStream();
                    return stream is not null ? TryDecodeStreamSync(stream, key) : default;
                }

            case ImageSourceKind.File:
                {
                    if (string.IsNullOrWhiteSpace(source.Location))
                    {
                        return default;
                    }

                    string? path = LocalFileImageFetcher.ResolveLocalPath(source.Location);
                    if (path is null)
                    {
                        return default;
                    }

                    var info = new FileInfo(path);
                    if (info.Length <= 0 || info.Length > _maxDownloadBytes)
                    {
                        return default;
                    }

                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    return TryDecodeStreamSync(stream, key);
                }

            default:
                return default;
        }
    }

    private EmbeddedDecodeOutcome TryDecodeStreamSync(Stream stream, CacheKey key)
    {
        if (stream is UnmanagedMemoryStream ums)
        {
            return TryDecodeUnmanagedMemoryStreamExtended(ums, key);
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

            if (TryDecodeEncodedExtended(
                    buffer.WrittenSpan,
                    key,
                    out DecodePayloadKind pKind,
                    out nint decodedPtr,
                    out int byteLen,
                    out DecodedImageMetadata metadata,
                    out AnimatedImageMetadata animMeta))
            {
                return new EmbeddedDecodeOutcome(true, decodedPtr, metadata, (byte)pKind, animMeta, byteLen);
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

    internal readonly struct NaturalSizeKey : IEquatable<NaturalSizeKey>
    {
        public readonly ImageSourceKind Kind;
        public readonly object? ResourceOwner;
        public readonly string Location;

        public NaturalSizeKey(ImageSourceKind kind, object? resourceOwner, string location)
        {
            Kind = kind;
            ResourceOwner = resourceOwner;
            Location = location;
        }

        public bool Equals(NaturalSizeKey other) =>
            Kind == other.Kind &&
            ReferenceEquals(ResourceOwner, other.ResourceOwner) &&
            string.Equals(Location, other.Location, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is NaturalSizeKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = (byte)Kind;
                h = (h * 397) ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(ResourceOwner);
                h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(Location);
                return h;
            }
        }
    }

    internal bool IsHandleLive(ImageHandle handle) =>
        !_disposed && handle.IsValid && _handleToKey.ContainsKey(handle);

    /// <summary>
    /// Returns the unscaled natural pixel dimensions of <paramref name="source"/> when it has been
    /// decoded at any resolution bucket in this cache (O(1), 0 B GC).
    /// </summary>
    public bool TryGetNaturalSize(in ImageSource source, out uint naturalWidth, out uint naturalHeight)
    {
        if (!_disposed &&
            !source.IsEmpty &&
            source.Kind != ImageSourceKind.NativeHandle &&
            !string.IsNullOrEmpty(source.Location))
        {
            var key = new NaturalSizeKey(source.Kind, source.ResourceOwner, source.Location);
            if (_naturalSizes.TryGetValue(key, out DecodedImageMetadata meta) &&
                meta.NaturalWidth > 0 &&
                meta.NaturalHeight > 0)
            {
                naturalWidth = meta.NaturalWidth;
                naturalHeight = meta.NaturalHeight;
                return true;
            }
        }

        naturalWidth = 0;
        naturalHeight = 0;
        return false;
    }

    private void RecordNaturalSize(in ImageSource source, in DecodedImageMetadata metadata)
    {
        if (source.IsEmpty ||
            source.Kind == ImageSourceKind.NativeHandle ||
            string.IsNullOrEmpty(source.Location) ||
            metadata.NaturalWidth == 0 ||
            metadata.NaturalHeight == 0)
        {
            return;
        }

        if (_naturalSizes.Count >= MaxCacheEntries)
        {
            _naturalSizes.Clear();
        }

        _naturalSizes[new NaturalSizeKey(source.Kind, source.ResourceOwner, source.Location)] = metadata;
    }
}
