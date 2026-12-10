namespace Ravia;

public sealed partial class ImageCacheManager
{
    private readonly List<CacheKey> _invalidateKeysScratch = new(32);

    /// <summary>True when synchronous decode/staging mode is active (e.g., inside <c>RaviaOffscreenRenderer</c>).</summary>
    public bool IsSynchronousMode => SynchronousMode;

    /// <summary>
    /// Zero-GC steady-state lookup for an <see cref="ImageSourceKind.Custom"/> cache entry keyed by
    /// (<paramref name="ownerTag"/>, <paramref name="cacheKey"/>, <paramref name="bucketPx"/>).
    /// Updates LRU access timestamp and component subscription on hit; never enqueues new work.
    /// </summary>
    public ImageLookupResult TryResolveCachedCustom(
        string cacheKey,
        object ownerTag,
        ushort bucketPx,
        ComponentId ownerId,
        uint currentFrame)
    {
        if (_disposed || string.IsNullOrEmpty(cacheKey) || ownerTag is null || bucketPx == 0)
        {
            return new ImageLookupResult(ImageLoadStatus.Idle, ImageHandle.None);
        }

        _latestFrame = Math.Max(_latestFrame, currentFrame);
        var key = new CacheKey(ImageSourceKind.Custom, ownerTag, cacheKey, bucketPx);
        if (_entries.TryGetValue(key, out CacheEntry? entry))
        {
            entry.LastAccessedFrame = currentFrame;
            AddSubscriberComponentIfMissing(entry, ownerId);
            return new ImageLookupResult(entry.Status, entry.Handle);
        }

        return new ImageLookupResult(ImageLoadStatus.Idle, ImageHandle.None);
    }

    /// <summary>
    /// Resolves or enqueues an <see cref="ImageSourceKind.Custom"/> entry using the stateless
    /// zero-LOH <paramref name="loader"/>. When <see cref="SynchronousMode"/> is enabled, executes
    /// <see cref="ICustomImageLoader.TryFetchSync"/> inline so Frame-1 offscreen exports render
    /// with zero placeholder frames. Pass <paramref name="retryIfFailed"/> = <c>true</c> to
    /// re-enqueue an existing <see cref="ImageLoadStatus.Failed"/> entry (e.g., after cooldown).
    /// </summary>
    public ImageLookupResult RequestCustom(
        string cacheKey,
        object ownerTag,
        ushort bucketPx,
        ComponentId ownerId,
        uint currentFrame,
        ICustomImageLoader loader,
        bool retryIfFailed = false)
    {
        ArgumentNullException.ThrowIfNull(loader);
        if (_disposed || string.IsNullOrEmpty(cacheKey) || ownerTag is null || bucketPx == 0)
        {
            return new ImageLookupResult(ImageLoadStatus.Idle, ImageHandle.None);
        }

        _latestFrame = Math.Max(_latestFrame, currentFrame);
        var key = new CacheKey(ImageSourceKind.Custom, ownerTag, cacheKey, bucketPx);

        if (_entries.TryGetValue(key, out CacheEntry? existing))
        {
            existing.LastAccessedFrame = currentFrame;
            AddSubscriberComponentIfMissing(existing, ownerId);
            if (!retryIfFailed || existing.Status != ImageLoadStatus.Failed)
            {
                return new ImageLookupResult(existing.Status, existing.Handle);
            }

            if (SynchronousMode)
            {
                return DecodeCustomSynchronously(existing, key, loader);
            }

            existing.Status = ImageLoadStatus.Loading;
            existing.Handle = ImageHandle.None;
            EnqueueWork(new WorkItem(key, ImageSource.None, currentFrame, loader));
            return new ImageLookupResult(ImageLoadStatus.Loading, ImageHandle.None);
        }

        PruneIfAtCapacity(currentFrame);

        var created = new CacheEntry
        {
            Key = key,
            Source = ImageSource.None,
            Status = ImageLoadStatus.Loading,
            Handle = ImageHandle.None,
            LastAccessedFrame = currentFrame,
        };
        AddSubscriberComponentIfMissing(created, ownerId);
        _entries[key] = created;

        if (SynchronousMode)
        {
            return DecodeCustomSynchronously(created, key, loader);
        }

        EnqueueWork(new WorkItem(key, ImageSource.None, currentFrame, loader));
        return new ImageLookupResult(ImageLoadStatus.Loading, ImageHandle.None);
    }

    /// <summary>
    /// Invalidates all <see cref="ImageSourceKind.Custom"/> cache entries belonging to
    /// <paramref name="ownerTag"/>, releases their GPU handles, drops queued pending work items,
    /// and returns the number of entries removed. Call on tile-source swap or explicit retry.
    /// </summary>
    public int InvalidateCustomOwner(object ownerTag)
    {
        if (_disposed || ownerTag is null)
        {
            return 0;
        }

        lock (_workLock)
        {
            int removedPending = 0;
            for (int i = _lifoWorkStack.Count - 1; i >= 0; i--)
            {
                CacheKey queuedKey = _lifoWorkStack[i].Key;
                if (queuedKey.Kind == ImageSourceKind.Custom && ReferenceEquals(queuedKey.ResourceOwner, ownerTag))
                {
                    _lifoWorkStack.RemoveAt(i);
                    removedPending++;
                }
            }

            if (removedPending > 0)
            {
                Interlocked.Add(ref _pendingCount, -removedPending);
            }
        }

        lock (_completionLock)
        {
            for (int i = _completions.Count - 1; i >= 0; i--)
            {
                DecodeCompletion completion = _completions[i];
                if (completion.Key.Kind == ImageSourceKind.Custom &&
                    ReferenceEquals(completion.Key.ResourceOwner, ownerTag))
                {
                    if (completion.DecodedPtr != 0)
                    {
                        _decoder.FreeDecoded(completion.DecodedPtr);
                    }

                    _completions.RemoveAt(i);
                }
            }

            _hasCompletions = _completions.Count > 0;
        }

        _invalidateKeysScratch.Clear();
        foreach (KeyValuePair<CacheKey, CacheEntry> kv in _entries)
        {
            if (kv.Key.Kind == ImageSourceKind.Custom && ReferenceEquals(kv.Key.ResourceOwner, ownerTag))
            {
                _invalidateKeysScratch.Add(kv.Key);
            }
        }

        int removed = _invalidateKeysScratch.Count;
        for (int i = 0; i < removed; i++)
        {
            CacheKey key = _invalidateKeysScratch[i];
            if (_entries.Remove(key, out CacheEntry? entry) && entry.Handle.IsValid)
            {
                _handleToKey.Remove(entry.Handle);
                _decoder.ReleaseImage(entry.Handle);
            }
        }

        _invalidateKeysScratch.Clear();
        return removed;
    }

    private ImageLookupResult DecodeCustomSynchronously(CacheEntry entry, CacheKey key, ICustomImageLoader loader)
    {
        nint decodedPtr = 0;
        DecodedImageMetadata metadata = default;
        bool decoded = false;
        try
        {
            using UnmanagedByteBuffer? raw = loader.TryFetchSync(key.Location);
            if (raw is not null && raw.Length > 0 && raw.Length <= _maxDownloadBytes)
            {
                decoded = DecodeEncodedSpan(raw.WrittenSpan, key, out decodedPtr, out metadata);
            }
        }
        catch
        {
            if (decodedPtr != 0)
            {
                _decoder.FreeDecoded(decodedPtr);
                decodedPtr = 0;
            }

            decoded = false;
        }

        if (decoded && decodedPtr != 0 &&
            _decoder.TryStageOnUiThread(decodedPtr, out ImageHandle handle) &&
            handle.IsValid)
        {
            entry.Status = ImageLoadStatus.Ready;
            entry.Handle = handle;
            entry.Metadata = metadata;
            _handleToKey[handle] = key;
            RecordNaturalSize(in entry.Source, in metadata);
            return new ImageLookupResult(ImageLoadStatus.Ready, handle);
        }

        if (decodedPtr != 0 && !decoded)
        {
            _decoder.FreeDecoded(decodedPtr);
        }

        entry.Status = ImageLoadStatus.Failed;
        entry.Handle = ImageHandle.None;
        return new ImageLookupResult(ImageLoadStatus.Failed, ImageHandle.None);
    }
}
