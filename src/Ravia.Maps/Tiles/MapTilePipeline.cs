using System.Diagnostics;

namespace Ravia.Maps;

/// <summary>
/// Zero-GC steady-state slippy tile pipeline bridging <see cref="IMapTileSource"/> to Ravia's
/// <see cref="ImageCacheManager"/> via a stateless <see cref="ICustomImageLoader"/>.
/// Maintains a bounded pre-interned <c>(MapTileKey -> string CacheKey)</c> table (never caching
/// <see cref="ImageHandle"/> so LRU evictions never produce stale handles), supports up to 4-level
/// scale-aware ancestor sub-rect fallback (<c>TileDraw</c>), caps per-frame tile enqueues, and
/// retries <see cref="ImageLoadStatus.Failed"/> tiles after a 5-second cooldown or explicit invalidation.
/// </summary>
internal sealed class MapTilePipeline : ICustomImageLoader
{
    internal const int MaxSlotEntries = 512;
    private const int SlotBucketCount = 1024;
    private const int SlotBucketMask = SlotBucketCount - 1;
    internal const int MaxAncestorFallbackLevels = 4;
    internal const int MaxEnqueuesPerFrame = 24;
    internal const int MaxCpuEnqueuesPerFrame = 8;
    internal static readonly double DefaultFailedRetryCooldownSeconds = 5.0;

    private sealed class TileSlot
    {
        public MapTileKey Key;
        public required string CacheKey;
        public uint LastSeenFrame;
        public long LastFailedTimestampTicks;
    }

    private readonly int[] _slotBuckets = CreateEmptyBuckets();
    private readonly int[] _slotNext = CreateEmptyNext();
    private readonly TileSlot?[] _slotEntries = new TileSlot?[MaxSlotEntries];
    private int _slotCount;
    private readonly CoveringTile[] _coveringScratch = new CoveringTile[256];
    private object _ownerToken = new();
    private IMapTileSource? _source;
    private ImageCacheManager? _lastImages;
    private uint _lastRetryEpoch;
    private double _failedRetryCooldownSeconds = DefaultFailedRetryCooldownSeconds;

    /// <summary>Optional cooldown override (seconds) for deterministic retry testing.</summary>
    internal double FailedRetryCooldownSeconds
    {
        get => _failedRetryCooldownSeconds;
        set => _failedRetryCooldownSeconds = double.IsFinite(value) && value >= 0.0 ? value : DefaultFailedRetryCooldownSeconds;
    }

    /// <summary>Owner token passed to <see cref="ImageCacheManager"/> custom methods.</summary>
    internal object OwnerToken => _ownerToken;

    /// <summary>Synchronizes the active tile source and retry epoch, invalidating stale custom entries when either changes.</summary>
    public void SyncSource(IMapTileSource? source, uint retryEpoch, ImageCacheManager? images)
    {
        IMapTileSource? current = Volatile.Read(ref _source);
        if (!ReferenceEquals(current, source))
        {
            Invalidate(images ?? _lastImages);
            Volatile.Write(ref _source, source);
            _lastRetryEpoch = retryEpoch;
        }
        else if (retryEpoch != _lastRetryEpoch)
        {
            Invalidate(images ?? _lastImages);
            _lastRetryEpoch = retryEpoch;
        }

        if (images is not null)
        {
            _lastImages = images;
        }
    }

    /// <summary>Clears cached slot keys, rotates the owner token to fence in-flight workers, and invalidates stale custom entries.</summary>
    public void Invalidate(ImageCacheManager? images)
    {
        object oldOwner = _ownerToken;
        _ownerToken = new object();
        ClearSlots();
        (images ?? _lastImages)?.InvalidateCustomOwner(oldOwner);
    }

    /// <summary>Releases all cached tiles and detaches references on component unmount.</summary>
    public void Unmount()
    {
        Invalidate(images: null);
        Volatile.Write(ref _source, null);
        _lastImages = null;
    }

    /// <summary>
    /// Paints all covering tiles for <paramref name="viewport"/> into <paramref name="ctx"/> with
    /// 4-level scale-aware ancestor sub-rect fallback and 0 B steady-state GC.
    /// </summary>
    public int PaintTiles(
        ref CanvasDrawContext ctx,
        in MapViewportSnapshot viewport,
        ImageCacheManager? images,
        ComponentId ownerId,
        uint currentFrame,
        bool cpuMode = false)
    {
        IMapTileSource? source = _source;
        if (source is null || images is null || !viewport.HasSettledSize)
        {
            return 0;
        }

        _lastImages = images;
        int tileZoom = Math.Clamp((int)Math.Floor(viewport.Zoom), source.MinZoom, source.MaxZoom);
        byte primaryScale = !cpuMode && source.SupportsRetina && viewport.DpiScale >= 1.5f ? (byte)2 : (byte)1;
        int maxEnqueues = cpuMode ? MaxCpuEnqueuesPerFrame : MaxEnqueuesPerFrame;
        ushort targetPx = (ushort)Math.Clamp(source.TileSize * primaryScale, 64, 2048);

        int tileCount = WebMercatorProjection.TilesCovering(
            viewport.CenterLatitude,
            viewport.CenterLongitude,
            viewport.Zoom,
            tileZoom,
            viewport.Width,
            viewport.Height,
            _coveringScratch,
            viewport.TileSize);

        long nowTicks = Stopwatch.GetTimestamp();
        int enqueuedThisFrame = 0;
        int drawn = 0;

        for (int i = 0; i < tileCount; i++)
        {
            CoveringTile tile = _coveringScratch[i];
            TileDrawRect dst = WebMercatorProjection.TileRect(
                tile,
                viewport.CenterLatitude,
                viewport.CenterLongitude,
                viewport.Zoom,
                viewport.Width,
                viewport.Height,
                viewport.TileSize);

            MapTileKey key = tile.ToTileKey(primaryScale);
            TileSlot slot = GetOrCreateSlot(key, currentFrame);
            ImageLookupResult lookup = images.TryResolveCachedCustom(
                slot.CacheKey,
                _ownerToken,
                targetPx,
                ownerId,
                currentFrame);

            if (lookup.Status == ImageLoadStatus.Ready && lookup.Handle.IsValid)
            {
                slot.LastFailedTimestampTicks = 0;
                ctx.DrawImageRect(lookup.Handle, dst.DstX, dst.DstY, dst.DstWidth, dst.DstHeight);
                drawn++;
                continue;
            }

            if (lookup.Status == ImageLoadStatus.Failed)
            {
                if (slot.LastFailedTimestampTicks == 0)
                {
                    slot.LastFailedTimestampTicks = nowTicks;
                }
                else
                {
                    double elapsed = Stopwatch.GetElapsedTime(slot.LastFailedTimestampTicks, nowTicks).TotalSeconds;
                    if (elapsed >= _failedRetryCooldownSeconds && enqueuedThisFrame < maxEnqueues)
                    {
                        slot.LastFailedTimestampTicks = 0;
                        lookup = images.RequestCustom(
                            slot.CacheKey,
                            _ownerToken,
                            targetPx,
                            ownerId,
                            currentFrame,
                            this,
                            retryIfFailed: true);
                        enqueuedThisFrame++;
                        if (lookup.Status == ImageLoadStatus.Ready && lookup.Handle.IsValid)
                        {
                            ctx.DrawImageRect(lookup.Handle, dst.DstX, dst.DstY, dst.DstWidth, dst.DstHeight);
                            drawn++;
                            continue;
                        }
                    }
                }
            }
            else if (lookup.Status == ImageLoadStatus.Idle &&
                     (images.IsSynchronousMode || enqueuedThisFrame < maxEnqueues))
            {
                lookup = images.RequestCustom(
                    slot.CacheKey,
                    _ownerToken,
                    targetPx,
                    ownerId,
                    currentFrame,
                    this);
                enqueuedThisFrame++;
                if (lookup.Status == ImageLoadStatus.Ready && lookup.Handle.IsValid)
                {
                    ctx.DrawImageRect(lookup.Handle, dst.DstX, dst.DstY, dst.DstWidth, dst.DstHeight);
                    drawn++;
                    continue;
                }
            }

            // Target tile is Loading/Failed/deferred: draw nearest Ready ancestor sub-rectangle (up to 4 levels).
            if (TryDrawAncestorFallback(
                ref ctx,
                in dst,
                tile,
                primaryScale,
                supportsRetina: !cpuMode && source.SupportsRetina,
                allowAlternateScale: !cpuMode,
                source.MinZoom,
                source.TileSize,
                images,
                ownerId,
                currentFrame))
            {
                drawn++;
            }
        }

        return drawn;
    }

    /// <inheritdoc />
    public ValueTask<UnmanagedByteBuffer?> FetchAsync(string cacheKey, CancellationToken ct)
    {
        IMapTileSource? source = Volatile.Read(ref _source);
        if (source is null || !MapTileKey.TryParseCacheKey(cacheKey.AsSpan(), out MapTileKey key))
        {
            return new ValueTask<UnmanagedByteBuffer?>((UnmanagedByteBuffer?)null);
        }

        return source.FetchTileAsync(key, ct);
    }

    /// <inheritdoc />
    public UnmanagedByteBuffer? TryFetchSync(string cacheKey)
    {
        IMapTileSource? source = Volatile.Read(ref _source);
        if (source is null || !MapTileKey.TryParseCacheKey(cacheKey.AsSpan(), out MapTileKey key))
        {
            return null;
        }

        return source.TryFetchTileSync(key);
    }

    private bool TryDrawAncestorFallback(
        ref CanvasDrawContext ctx,
        in TileDrawRect dst,
        CoveringTile tile,
        byte primaryScale,
        bool supportsRetina,
        bool allowAlternateScale,
        int minZoom,
        int tileSize,
        ImageCacheManager images,
        ComponentId ownerId,
        uint currentFrame)
    {
        byte alternateScale = primaryScale == 2 ? (byte)1 : (byte)2;
        int maxLevels = Math.Min(MaxAncestorFallbackLevels, tile.Z - minZoom);

        // First check alternate scale at same zoom level (smooth DPI monitor move without blur).
        // Disabled in CPU mode so 1x tiles never promote to @2x inside the bounded 48 MiB CPU cache.
        if (allowAlternateScale &&
            TryLookupAncestor(tile.ToTileKey(alternateScale), tileSize, allowSyncFetch: supportsRetina, images, ownerId, currentFrame, out ImageHandle sameZoomAlt))
        {
            ctx.DrawImageRect(sameZoomAlt, dst.DstX, dst.DstY, dst.DstWidth, dst.DstHeight);
            return true;
        }

        for (int levelsUp = 1; levelsUp <= maxLevels; levelsUp++)
        {
            MapTileKey primaryAncestor = new(tile.Z - levelsUp, tile.WrappedX >> levelsUp, tile.Y >> levelsUp, primaryScale);
            if (TryLookupAncestor(primaryAncestor, tileSize, allowSyncFetch: true, images, ownerId, currentFrame, out ImageHandle ancestorHandle))
            {
                TileDrawRect sub = WebMercatorProjection.WithAncestorSubRect(in dst, tile.WrappedX, tile.Y, levelsUp);
                ctx.DrawImageRect(
                    ancestorHandle,
                    sub.DstX,
                    sub.DstY,
                    sub.DstWidth,
                    sub.DstHeight,
                    sub.SrcX,
                    sub.SrcY,
                    sub.SrcWidth,
                    sub.SrcHeight);
                return true;
            }

            if (allowAlternateScale)
            {
                MapTileKey altAncestor = primaryAncestor with { ScaleFactor = alternateScale };
                if (TryLookupAncestor(altAncestor, tileSize, allowSyncFetch: supportsRetina, images, ownerId, currentFrame, out ImageHandle altHandle))
                {
                    TileDrawRect sub = WebMercatorProjection.WithAncestorSubRect(in dst, tile.WrappedX, tile.Y, levelsUp);
                    ctx.DrawImageRect(
                        altHandle,
                        sub.DstX,
                        sub.DstY,
                        sub.DstWidth,
                        sub.DstHeight,
                        sub.SrcX,
                        sub.SrcY,
                        sub.SrcWidth,
                        sub.SrcHeight);
                    return true;
                }
            }
        }

        return false;
    }

    private bool TryLookupAncestor(
        MapTileKey key,
        int tileSize,
        bool allowSyncFetch,
        ImageCacheManager images,
        ComponentId ownerId,
        uint currentFrame,
        out ImageHandle handle)
    {
        if (TryLookupReadyExistingSlot(key, tileSize, images, ownerId, currentFrame, out handle))
        {
            return true;
        }

        if (allowSyncFetch && images.IsSynchronousMode)
        {
            TileSlot slot = GetOrCreateSlot(key, currentFrame);
            ushort bucketPx = (ushort)Math.Clamp(tileSize * key.ScaleFactor, 64, 2048);
            ImageLookupResult res = images.RequestCustom(
                slot.CacheKey,
                _ownerToken,
                bucketPx,
                ownerId,
                currentFrame,
                this);
            if (res.Status == ImageLoadStatus.Ready && res.Handle.IsValid)
            {
                handle = res.Handle;
                return true;
            }
        }

        handle = ImageHandle.None;
        return false;
    }

    private bool TryLookupReadyExistingSlot(
        MapTileKey key,
        int tileSize,
        ImageCacheManager images,
        ComponentId ownerId,
        uint currentFrame,
        out ImageHandle handle)
    {
        if (TryFindSlot(in key, out TileSlot? slot) && slot is not null)
        {
            slot.LastSeenFrame = currentFrame;
            ushort bucketPx = (ushort)Math.Clamp(tileSize * key.ScaleFactor, 64, 2048);
            ImageLookupResult res = images.TryResolveCachedCustom(
                slot.CacheKey,
                _ownerToken,
                bucketPx,
                ownerId,
                currentFrame);
            if (res.Status == ImageLoadStatus.Ready && res.Handle.IsValid)
            {
                handle = res.Handle;
                return true;
            }
        }

        handle = ImageHandle.None;
        return false;
    }

    private TileSlot GetOrCreateSlot(MapTileKey key, uint currentFrame)
    {
        if (TryFindSlot(in key, out TileSlot? existing) && existing is not null)
        {
            existing.LastSeenFrame = currentFrame;
            return existing;
        }

        int targetIndex;
        if (_slotCount < MaxSlotEntries)
        {
            targetIndex = _slotCount++;
        }
        else
        {
            targetIndex = EvictOldestSlotIndex(currentFrame);
            if (targetIndex < 0)
            {
                // All MaxSlotEntries slots were visited on currentFrame; fall back to slot 0 to preserve capacity bound.
                targetIndex = 0;
                UnlinkSlotIndex(0);
            }
        }

        var created = new TileSlot
        {
            Key = key,
            CacheKey = key.ToCacheKey(),
            LastSeenFrame = currentFrame,
        };
        _slotEntries[targetIndex] = created;
        int bucket = ComputeBucket(in key);
        _slotNext[targetIndex] = _slotBuckets[bucket];
        _slotBuckets[bucket] = targetIndex;
        return created;
    }

    private static int[] CreateEmptyBuckets()
    {
        var arr = new int[SlotBucketCount];
        Array.Fill(arr, -1);
        return arr;
    }

    private static int[] CreateEmptyNext()
    {
        var arr = new int[MaxSlotEntries];
        Array.Fill(arr, -1);
        return arr;
    }

    private void ClearSlots()
    {
        if (_slotCount == 0)
        {
            return;
        }

        Array.Fill(_slotBuckets, -1);
        Array.Fill(_slotNext, -1, 0, _slotCount);
        Array.Clear(_slotEntries, 0, _slotCount);
        _slotCount = 0;
    }

    private static int ComputeBucket(in MapTileKey key)
    {
        uint h = (uint)key.Z * 2654435761u;
        h = (h ^ (uint)key.X) * 2246822519u;
        h = (h ^ (uint)key.Y) * 3266489917u;
        h ^= key.ScaleFactor;
        h ^= h >> 16;
        return (int)(h & SlotBucketMask);
    }

    private static bool KeysEqual(in MapTileKey a, in MapTileKey b) =>
        a.Z == b.Z && a.X == b.X && a.Y == b.Y && a.ScaleFactor == b.ScaleFactor;

    private bool TryFindSlot(in MapTileKey key, out TileSlot? slot)
    {
        int idx = _slotBuckets[ComputeBucket(in key)];
        while (idx >= 0)
        {
            TileSlot? candidate = _slotEntries[idx];
            if (candidate is not null && KeysEqual(in candidate.Key, in key))
            {
                slot = candidate;
                return true;
            }

            idx = _slotNext[idx];
        }

        slot = null;
        return false;
    }

    private int EvictOldestSlotIndex(uint currentFrame)
    {
        int oldestIdx = -1;
        uint oldestFrame = uint.MaxValue;
        for (int i = 0; i < _slotCount; i++)
        {
            TileSlot? s = _slotEntries[i];
            if (s is null || s.LastSeenFrame == currentFrame)
            {
                continue;
            }

            if (oldestIdx < 0 || s.LastSeenFrame < oldestFrame)
            {
                oldestIdx = i;
                oldestFrame = s.LastSeenFrame;
            }
        }

        if (oldestIdx >= 0)
        {
            UnlinkSlotIndex(oldestIdx);
        }

        return oldestIdx;
    }

    private void UnlinkSlotIndex(int slotIndex)
    {
        TileSlot? existing = _slotEntries[slotIndex];
        if (existing is null)
        {
            return;
        }

        int bucket = ComputeBucket(in existing.Key);
        int prev = -1;
        int cur = _slotBuckets[bucket];
        while (cur >= 0)
        {
            if (cur == slotIndex)
            {
                if (prev < 0)
                {
                    _slotBuckets[bucket] = _slotNext[cur];
                }
                else
                {
                    _slotNext[prev] = _slotNext[cur];
                }

                _slotNext[cur] = -1;
                _slotEntries[cur] = null;
                return;
            }

            prev = cur;
            cur = _slotNext[cur];
        }
    }
}
