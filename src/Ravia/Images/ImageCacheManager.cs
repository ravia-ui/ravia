using System.Buffers;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>Lifecycle status of a cached <c>&lt;Image&gt;</c> entry.</summary>
public enum ImageLoadStatus : byte
{
    /// <summary>Not yet requested.</summary>
    Idle = 0,

    /// <summary>Fetch or off-thread decode is in flight.</summary>
    Loading = 1,

    /// <summary>Decoded and staged for GPU upload / resident on GPU.</summary>
    Ready = 2,

    /// <summary>Fetch or decode failed.</summary>
    Failed = 3,
}

/// <summary>Zero-allocation lookup result returned during <c>FrameBuilder.Image</c>.</summary>
public readonly struct ImageLookupResult
{
    /// <summary>Current load status.</summary>
    public readonly ImageLoadStatus Status;

    /// <summary>Valid native handle when <see cref="Status"/> is <see cref="ImageLoadStatus.Ready"/>.</summary>
    public readonly ImageHandle Handle;

    /// <summary>Creates an <see cref="ImageLookupResult"/>.</summary>
    public ImageLookupResult(ImageLoadStatus status, ImageHandle handle)
    {
        Status = status;
        Handle = handle;
    }
}

/// <summary>
/// Bounded (<c>1024</c> entries), zero-GC steady-state image cache coordinator managing deduplicated
/// LIFO visible-first background fetches/decodes, UI-thread native staging, GPU eviction recovery,
/// and UI-thread <see cref="UiEventKind.ImageLoad"/> / <see cref="UiEventKind.ImageError"/> dispatch.
/// </summary>
public sealed partial class ImageCacheManager : IDisposable
{
    /// <summary>Maximum number of managed cache entries retained before LRU pruning.</summary>
    public const int MaxCacheEntries = 1024;

    /// <summary>Default maximum compressed payload size per image fetch (<c>16 MiB</c>).</summary>
    public const int DefaultMaxDownloadBytes = 16 * 1024 * 1024;

    private const int MaxConcurrentDecodes = 4;

    private readonly struct CacheKey : IEquatable<CacheKey>
    {
        public readonly ImageSourceKind Kind;
        public readonly object? ResourceOwner;
        public readonly string Location;
        public readonly ushort BucketPx;
        public readonly ushort TargetWidthPx;
        public readonly ushort TargetHeightPx;

        public bool HasFitBounds => TargetWidthPx > 0 || TargetHeightPx > 0;

        public CacheKey(
            ImageSourceKind kind,
            object? resourceOwner,
            string location,
            ushort bucketPx,
            ushort targetWidthPx = 0,
            ushort targetHeightPx = 0)
        {
            Kind = kind;
            ResourceOwner = resourceOwner;
            Location = location;
            BucketPx = bucketPx;
            TargetWidthPx = targetWidthPx;
            TargetHeightPx = targetHeightPx;
        }

        public bool Equals(CacheKey other) =>
            Kind == other.Kind &&
            BucketPx == other.BucketPx &&
            TargetWidthPx == other.TargetWidthPx &&
            TargetHeightPx == other.TargetHeightPx &&
            ReferenceEquals(ResourceOwner, other.ResourceOwner) &&
            string.Equals(Location, other.Location, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is CacheKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = (byte)Kind;
                h = (h * 397) ^ RuntimeHelpers.GetHashCode(ResourceOwner);
                h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(Location);
                h = (h * 397) ^ BucketPx;
                h = (h * 397) ^ TargetWidthPx;
                h = (h * 397) ^ TargetHeightPx;
                return h;
            }
        }
    }

    private sealed class CacheEntry
    {
        public CacheKey Key;
        public ImageSource Source;
        public ImageLoadStatus Status;
        public ImageHandle Handle;
        public DecodedImageMetadata Metadata;
        public uint LastAccessedFrame;
        public readonly List<ComponentId> SubscriberComponents = new(2);
    }

    private readonly struct WorkItem
    {
        public readonly CacheKey Key;
        public readonly ImageSource Source;
        public readonly uint EnqueuedFrame;
        public readonly ICustomImageLoader? CustomLoader;

        public WorkItem(CacheKey key, ImageSource source, uint enqueuedFrame, ICustomImageLoader? customLoader = null)
        {
            Key = key;
            Source = source;
            EnqueuedFrame = enqueuedFrame;
            CustomLoader = customLoader;
        }
    }

    private readonly struct DecodeCompletion
    {
        public readonly CacheKey Key;
        public readonly nint DecodedPtr;
        public readonly DecodedImageMetadata Metadata;
        public readonly AnimatedImageMetadata AnimatedMetadata;
        public readonly int PayloadByteLength;
        public readonly DecodePayloadKind PayloadKind;
        public readonly bool Success;

        public DecodeCompletion(
            CacheKey key,
            nint decodedPtr,
            DecodedImageMetadata metadata,
            bool success,
            DecodePayloadKind payloadKind = DecodePayloadKind.StaticRgba8,
            AnimatedImageMetadata animatedMetadata = default,
            int payloadByteLength = 0)
        {
            Key = key;
            DecodedPtr = decodedPtr;
            Metadata = metadata;
            AnimatedMetadata = animatedMetadata;
            PayloadByteLength = payloadByteLength;
            PayloadKind = payloadKind;
            Success = success;
        }
    }

    private readonly IImageDecoderBackend _decoder;
    private readonly IImageFetcher _localFetcher;
    private readonly Func<IImageFetcher>? _remoteFetcherFactory;
    private IImageFetcher? _remoteFetcher;
    private readonly int _maxDownloadBytes;
    private readonly Lock _workLock = new();
    private readonly Lock _completionLock = new();
    private readonly CacheEntryMap _entries = new(64);
    private readonly HandleKeyMap _handleToKey = new(64);
    private readonly NaturalSizeMap _naturalSizes = new(64);
    private readonly List<WorkItem> _lifoWorkStack = new(32);
    private readonly List<DecodeCompletion> _completions = new(16);
    private readonly List<DecodeCompletion> _drainScratch = new(16);
    private readonly List<ComponentId> _dirtyScratch = new(8);
    private readonly CancellationTokenSource _cts = new();

    private Action? _postWakeup;
    private Action<bool>? _trimGpuCache;
    private ComponentHost? _attachedHost;
    private int _activeWorkers;
    private int _pendingCount;
    private uint _latestFrame;
    private bool _hasCompletions;
    private bool _disposed;

    /// <summary>Creates an <see cref="ImageCacheManager"/> backed by <paramref name="decoder"/>.</summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when another active <see cref="ImageCacheManager"/> is already bound to <paramref name="decoder"/>.
    /// Each <see cref="IImageDecoderBackend"/> context and <see cref="ComponentHost"/> owns at most one active manager.
    /// </exception>
    public ImageCacheManager(
        IImageDecoderBackend decoder,
        IImageFetcher? localFetcher = null,
        Func<IImageFetcher>? remoteFetcherFactory = null,
        int maxDownloadBytes = DefaultMaxDownloadBytes)
    {
        ArgumentNullException.ThrowIfNull(decoder);
        if (!decoder.TryClaimImageManagerOwner(this))
        {
            throw new InvalidOperationException(
                "An active ImageCacheManager is already attached to this IImageDecoderBackend context. " +
                "Each RaviaGpuContext and ComponentHost owns at most one active ImageCacheManager; dispose the existing manager first.");
        }

        _decoder = decoder;
        _localFetcher = localFetcher ?? new LocalFileImageFetcher();
        _remoteFetcherFactory = remoteFetcherFactory;
        _maxDownloadBytes = Math.Max(64 * 1024, maxDownloadBytes);
    }

    /// <summary>Number of image fetches/decodes currently queued or executing off-thread.</summary>
    public int PendingDecodeCount => Volatile.Read(ref _pendingCount);

    /// <summary>True when decoded images are waiting to be staged on the UI thread.</summary>
    public bool HasPendingCompletions => Volatile.Read(ref _hasCompletions);

    /// <summary>Current number of entries tracked in the bounded managed table.</summary>
    public int EntryCount => _entries.Count;

    /// <summary>
    /// When <c>true</c> (used by <c>RaviaOffscreenRenderer</c>), cache misses decode and stage
    /// synchronously on the calling thread and preserve exact unquantized target sizes up to
    /// <c>16384</c> px so 300 DPI offscreen exports never render Frame-1 placeholders.
    /// </summary>
    public bool SynchronousMode { get; set; }

    /// <summary>Computes the target longest-edge pixel size for <paramref name="maxPhysicalPx"/>.</summary>
    internal ushort ComputeTargetPx(float maxPhysicalPx)
    {
        if (!SynchronousMode)
        {
            return ImageSlotTable.QuantizeBucket(maxPhysicalPx);
        }

        if (!float.IsFinite(maxPhysicalPx) || maxPhysicalPx <= 1f)
        {
            return 128;
        }

        return (ushort)Math.Clamp((int)MathF.Ceiling(maxPhysicalPx), 1, 16384);
    }

    /// <summary>Attaches the thread-safe host wakeup callback invoked when background decodes complete.</summary>
    public void SetWakeup(Action? postWakeup) => Volatile.Write(ref _postWakeup, postWakeup);

    internal bool TryAttachHost(ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        ComponentHost? previous = Interlocked.CompareExchange(ref _attachedHost, host, null);
        return previous is null || ReferenceEquals(previous, host);
    }

    internal void DetachHost(ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _ = Interlocked.CompareExchange(ref _attachedHost, null, host);
    }

    /// <summary>Attaches the GPU cache trim handler owned by the active surface or headless renderer.</summary>
    public void SetTrimGpuCacheHandler(Action<bool>? trimHandler) => _trimGpuCache = trimHandler;

    /// <summary>Invokes the attached GPU image cache trim handler (<paramref name="aggressive"/> drops all textures).</summary>
    public void TrimGpuCache(bool aggressive) => _trimGpuCache?.Invoke(aggressive);

    /// <summary>
    /// Resolves <paramref name="source"/> at quantized <paramref name="bucketPx"/> with 0 B GC on
    /// steady-state cache hits, or schedules an off-thread LIFO fetch+decode on cache miss.
    /// </summary>
    public ImageLookupResult ResolveOrRequest(
        in ImageSource source,
        ushort bucketPx,
        ComponentId ownerId,
        uint stableKey,
        ushort eventSlotId,
        uint currentFrame) =>
        ResolveOrRequestFit(in source, 0, 0, bucketPx, ownerId, stableKey, eventSlotId, currentFrame);

    /// <summary>
    /// Resolves <paramref name="source"/> with optional physical-pixel bounds
    /// (<paramref name="targetWidthPx"/>, <paramref name="targetHeightPx"/>, <paramref name="maxEdgePx"/>)
    /// with 0 B GC on steady-state cache hits, or schedules an off-thread LIFO fetch+decode on cache miss.
    /// </summary>
    public ImageLookupResult ResolveOrRequestFit(
        in ImageSource source,
        ushort targetWidthPx,
        ushort targetHeightPx,
        ushort maxEdgePx,
        ComponentId ownerId,
        uint stableKey,
        ushort eventSlotId,
        uint currentFrame)
    {
        if (_disposed || source.IsEmpty)
        {
            return new ImageLookupResult(ImageLoadStatus.Idle, ImageHandle.None);
        }

        if (source.Kind == ImageSourceKind.NativeHandle)
        {
            return new ImageLookupResult(ImageLoadStatus.Ready, source.Handle);
        }

        if (string.IsNullOrEmpty(source.Location))
        {
            return new ImageLookupResult(ImageLoadStatus.Idle, ImageHandle.None);
        }

        _latestFrame = Math.Max(_latestFrame, currentFrame);
        var key = new CacheKey(source.Kind, source.ResourceOwner, source.Location, maxEdgePx, targetWidthPx, targetHeightPx);

        if (_entries.TryGetValue(key, out CacheEntry? entry))
        {
            entry.LastAccessedFrame = currentFrame;
            AddSubscriberComponentIfMissing(entry, ownerId);
            return new ImageLookupResult(entry.Status, entry.Handle);
        }

        if (SynchronousMode)
        {
            return ResolveOrDecodeSynchronously(in source, key, ownerId, currentFrame, out _);
        }

        PruneIfAtCapacity(currentFrame);

        var created = new CacheEntry
        {
            Key = key,
            Source = source,
            Status = ImageLoadStatus.Loading,
            Handle = ImageHandle.None,
            LastAccessedFrame = currentFrame,
        };
        AddSubscriberComponentIfMissing(created, ownerId);
        _entries[key] = created;
        EnqueueWork(new WorkItem(key, source, currentFrame));
        return new ImageLookupResult(ImageLoadStatus.Loading, ImageHandle.None);
    }

    /// <summary>Zero-GC read-only status lookup without enqueuing new work.</summary>
    internal ImageLookupResult TryLookupCurrent(
        in ImageSource source,
        ushort bucketPx,
        ushort targetWidthPx = 0,
        ushort targetHeightPx = 0)
    {
        if (source.Kind == ImageSourceKind.NativeHandle)
        {
            return new ImageLookupResult(ImageLoadStatus.Ready, source.Handle);
        }

        if (string.IsNullOrEmpty(source.Location) || (bucketPx == 0 && targetWidthPx == 0 && targetHeightPx == 0))
        {
            return new ImageLookupResult(ImageLoadStatus.Idle, ImageHandle.None);
        }

        var key = new CacheKey(source.Kind, source.ResourceOwner, source.Location, bucketPx, targetWidthPx, targetHeightPx);
        if (_entries.TryGetValue(key, out CacheEntry? entry))
        {
            return new ImageLookupResult(entry.Status, entry.Handle);
        }

        if (SynchronousMode && TryFindBestFitReadyEntry(key, out CacheEntry? bestFit))
        {
            return new ImageLookupResult(bestFit.Status, bestFit.Handle);
        }

        return new ImageLookupResult(ImageLoadStatus.Idle, ImageHandle.None);
    }

    /// <summary>
    /// UI-thread only: drains completed off-thread decodes, stages them into the native context,
    /// marks subscribed components dirty, and optionally dispatches <see cref="UiEventKind.ImageLoad"/> /
    /// <see cref="UiEventKind.ImageError"/> synchronously on the UI thread (0 B steady-state GC).
    /// </summary>
    public bool DrainCompletionsOnUiThread(ComponentHost host, bool dispatchStatusEvents = true)
    {
        if (!Volatile.Read(ref _hasCompletions))
        {
            return false;
        }

        _drainScratch.Clear();
        lock (_completionLock)
        {
            if (_completions.Count > 0)
            {
                for (int i = 0; i < _completions.Count; i++)
                {
                    _drainScratch.Add(_completions[i]);
                }

                _completions.Clear();
            }

            Volatile.Write(ref _hasCompletions, false);
        }

        if (_drainScratch.Count == 0)
        {
            return false;
        }

        bool anyChanged = false;
        for (int i = 0; i < _drainScratch.Count; i++)
        {
            DecodeCompletion item = _drainScratch[i];
            if (_disposed || !_entries.TryGetValue(item.Key, out CacheEntry? entry))
            {
                FreeUnstagedPayload(in item);
                continue;
            }

            if (TryStageCompletionPayloadOnUiThread(in item, in entry.Source, out ImageHandle handle))
            {
                if (entry.Handle.IsValid && entry.Handle != handle)
                {
                    _handleToKey.Remove(entry.Handle);
                    _decoder.ReleaseImage(entry.Handle);
                }

                entry.Status = ImageLoadStatus.Ready;
                entry.Handle = handle;
                entry.Metadata = item.Metadata;
                _handleToKey[handle] = item.Key;
                RecordNaturalSize(in entry.Source, in item.Metadata);
                anyChanged = true;
                MarkSubscribersDirty(host, entry);
            }
            else
            {
                if (!item.Success)
                {
                    FreeUnstagedPayload(in item);
                }

                if (entry.Handle.IsValid)
                {
                    _handleToKey.Remove(entry.Handle);
                    _decoder.ReleaseImage(entry.Handle);
                }

                RemoveAnimatedStateForKey(item.Key);
                entry.Status = ImageLoadStatus.Failed;
                entry.Handle = ImageHandle.None;
                anyChanged = true;
                MarkSubscribersDirty(host, entry);
            }
        }

        _drainScratch.Clear();

        if (anyChanged && dispatchStatusEvents)
        {
            host.ImageSlots.DispatchPendingStatusEvents(host, this);
        }

        return anyChanged;
    }

    /// <summary>
    /// UI-thread only: drains GPU-evicted handles once per frame (0 B GC) and marks subscribed
    /// components dirty so memoized subtrees re-render and re-stage evicted images cleanly.
    /// </summary>
    public int DrainEvictionsOnUiThread(ComponentHost host)
    {
        if (_disposed || (_handleToKey.Count == 0 && _placeholderHandleToKey.Count == 0 && !HasRawImages && !host.ImageSlots.HasAnySlots))
        {
            return 0;
        }

        Span<ImageHandle> evicted = stackalloc ImageHandle[64];
        int totalEvicted = 0;
        while (true)
        {
            int count = _decoder.DrainEvictedImages(evicted);
            if (count <= 0)
            {
                break;
            }

            for (int i = 0; i < count; i++)
            {
                ImageHandle handle = evicted[i];
                if (_handleToKey.Remove(handle, out CacheKey key))
                {
                    if (_entries.TryGetValue(key, out CacheEntry? entry) &&
                        entry.Handle == handle)
                    {
                        _entries.Remove(key);
                        RemoveAnimatedStateForKey(key);
                        for (int s = 0; s < entry.SubscriberComponents.Count; s++)
                        {
                            host.MarkComponentDirty(entry.SubscriberComponents[s]);
                        }
                    }
                }
                else
                {
                    OnRawImageHandleEvicted(handle);
                    _ = OnPlaceholderHandleEvicted(handle);
                    host.ImageSlots.InvalidatePlaceholderHandle(handle, host);
                }

                totalEvicted++;
            }

            if (count < evicted.Length)
            {
                break;
            }
        }

        return totalEvicted + DrainFailedImagesOnUiThread(host);
    }

    private void MarkSubscribersDirty(ComponentHost host, CacheEntry entry)
    {
        _dirtyScratch.Clear();
        for (int i = 0; i < entry.SubscriberComponents.Count; i++)
        {
            _dirtyScratch.Add(entry.SubscriberComponents[i]);
        }

        for (int i = 0; i < _dirtyScratch.Count; i++)
        {
            host.MarkComponentDirty(_dirtyScratch[i]);
        }
    }

    private static void AddSubscriberComponentIfMissing(CacheEntry entry, ComponentId ownerId)
    {
        if (!ownerId.IsValid)
        {
            return;
        }

        for (int i = 0; i < entry.SubscriberComponents.Count; i++)
        {
            if (entry.SubscriberComponents[i].SlotIndex == ownerId.SlotIndex)
            {
                entry.SubscriberComponents[i] = ownerId;
                return;
            }
        }

        entry.SubscriberComponents.Add(ownerId);
    }

    private void PruneIfAtCapacity(uint currentFrame)
    {
        if (_entries.Count < MaxCacheEntries)
        {
            return;
        }

        CacheKey oldestKey = default;
        CacheEntry? oldest = null;
        foreach (KeyValuePair<CacheKey, CacheEntry> kv in _entries)
        {
            if (kv.Value.Status == ImageLoadStatus.Loading || kv.Value.LastAccessedFrame == currentFrame)
            {
                continue;
            }

            if (oldest is null || kv.Value.LastAccessedFrame < oldest.LastAccessedFrame)
            {
                oldest = kv.Value;
                oldestKey = kv.Key;
            }
        }

        if (oldest is not null)
        {
            _entries.Remove(oldestKey);
            RemoveAnimatedStateForKey(oldestKey);
            if (oldest.Handle.IsValid)
            {
                _handleToKey.Remove(oldest.Handle);
                _decoder.ReleaseImage(oldest.Handle);
            }
        }
    }

    private void EnqueueWork(WorkItem item)
    {
        bool spawnWorker = false;
        lock (_workLock)
        {
            if (_disposed)
            {
                return;
            }

            _lifoWorkStack.Add(item);
            Interlocked.Increment(ref _pendingCount);
            if (_activeWorkers < MaxConcurrentDecodes)
            {
                _activeWorkers++;
                spawnWorker = true;
            }
        }

        if (spawnWorker)
        {
            _ = Task.Run(WorkerLoopAsync);
        }
    }

    private async Task WorkerLoopAsync()
    {
        try
        {
            while (true)
            {
                WorkItem item;
                lock (_workLock)
                {
                    if (_disposed || _lifoWorkStack.Count == 0)
                    {
                        _activeWorkers--;
                        return;
                    }

                    // LIFO pop: prioritizes currently visible images on fast virtualized scrolls.
                    int last = _lifoWorkStack.Count - 1;
                    item = _lifoWorkStack[last];
                    _lifoWorkStack.RemoveAt(last);
                }

                await ProcessWorkItemAsync(item).ConfigureAwait(false);
            }
        }
        catch
        {
            lock (_workLock)
            {
                if (_activeWorkers > 0)
                {
                    _activeWorkers--;
                }
            }
        }
    }

    private async Task ProcessWorkItemAsync(WorkItem item)
    {
        nint decodedPtr = 0;
        DecodedImageMetadata metadata = default;
        AnimatedImageMetadata animMeta = default;
        DecodePayloadKind payloadKind = DecodePayloadKind.StaticRgba8;
        int payloadByteLength = 0;
        bool success = false;
        try
        {
            CancellationToken ct = _cts.Token;
            if (!ct.IsCancellationRequested)
            {
                if (item.Key.Kind == ImageSourceKind.Custom)
                {
                    if (item.CustomLoader is not null)
                    {
                        using UnmanagedByteBuffer? raw = await item.CustomLoader
                            .FetchAsync(item.Key.Location, ct)
                            .ConfigureAwait(false);
                        if (raw is not null && raw.Length > 0 && raw.Length <= _maxDownloadBytes && !ct.IsCancellationRequested)
                        {
                            success = TryDecodeEncodedExtended(
                                raw.WrittenSpan,
                                item.Key,
                                out payloadKind,
                                out decodedPtr,
                                out payloadByteLength,
                                out metadata,
                                out animMeta);
                        }
                    }
                }
                else if (item.Source.Kind == ImageSourceKind.Memory)
                {
                    success = TryDecodeEncodedExtended(
                        item.Source.Bytes.Span,
                        item.Key,
                        out payloadKind,
                        out decodedPtr,
                        out payloadByteLength,
                        out metadata,
                        out animMeta);
                }
                else if (item.Source.Kind == ImageSourceKind.SvgMarkup)
                {
                    success = TryRasterizeSvgMarkup(
                        item.Source.SvgMarkup,
                        item.Key,
                        out decodedPtr,
                        out metadata);
                }
                else if (item.Source.Kind == ImageSourceKind.Embedded)
                {
                    await using Stream? embeddedStream = item.Source.OpenEmbeddedStream();
                    if (embeddedStream is not null && !ct.IsCancellationRequested &&
                        await TryDecodeStreamAsync(embeddedStream, item.Key, ct)
                            .ConfigureAwait(false) is { Success: true } embeddedResult)
                    {
                        success = AssignDecoded(embeddedResult, out decodedPtr, out metadata);
                        payloadKind = embeddedResult.PayloadKind;
                        animMeta = embeddedResult.AnimatedMetadata;
                        payloadByteLength = embeddedResult.PayloadByteLength;
                    }
                }
                else
                {
                    IImageFetcher? fetcher = item.Source.Kind == ImageSourceKind.Uri
                        ? GetOrCreateRemoteFetcher()
                        : _localFetcher;
                    if (fetcher is not null)
                    {
                        using UnmanagedByteBuffer? raw = await fetcher
                            .FetchAsync(item.Source, _maxDownloadBytes, ct)
                            .ConfigureAwait(false);
                        if (raw is not null && raw.Length > 0 && !ct.IsCancellationRequested)
                        {
                            success = TryDecodeEncodedExtended(
                                raw.WrittenSpan,
                                item.Key,
                                out payloadKind,
                                out decodedPtr,
                                out payloadByteLength,
                                out metadata,
                                out animMeta);
                        }
                    }
                }
            }
        }
        catch
        {
            if (decodedPtr != 0)
            {
                FreeUnstagedPayload(new DecodeCompletion(item.Key, decodedPtr, metadata, false, payloadKind, animMeta, payloadByteLength));
                decodedPtr = 0;
            }

            success = false;
        }
        finally
        {
            var completion = new DecodeCompletion(item.Key, decodedPtr, metadata, success, payloadKind, animMeta, payloadByteLength);
            lock (_completionLock)
            {
                if (_disposed)
                {
                    FreeUnstagedPayload(in completion);
                }
                else
                {
                    _completions.Add(completion);
                    Volatile.Write(ref _hasCompletions, true);
                }
            }

            Interlocked.Decrement(ref _pendingCount);
            Volatile.Read(ref _postWakeup)?.Invoke();
        }
    }

    internal readonly record struct EmbeddedDecodeOutcome(
        bool Success,
        nint DecodedPtr,
        DecodedImageMetadata Metadata,
        byte PayloadKindRaw = 0,
        AnimatedImageMetadata AnimatedMetadata = default,
        int PayloadByteLength = 0)
    {
        internal DecodePayloadKind PayloadKind => (DecodePayloadKind)PayloadKindRaw;
    }

    private static bool AssignDecoded(
        EmbeddedDecodeOutcome outcome,
        out nint decodedPtr,
        out DecodedImageMetadata metadata)
    {
        decodedPtr = outcome.DecodedPtr;
        metadata = outcome.Metadata;
        return outcome.Success;
    }

    internal ValueTask<EmbeddedDecodeOutcome> TryDecodeStreamAsync(
        Stream stream,
        ushort bucketPx,
        CancellationToken ct) =>
        TryDecodeStreamAsync(stream, new CacheKey(ImageSourceKind.Embedded, null, string.Empty, bucketPx), ct);

    private async ValueTask<EmbeddedDecodeOutcome> TryDecodeStreamAsync(
        Stream stream,
        CacheKey key,
        CancellationToken ct)
    {
        // Fast zero-copy path: .NET & NativeAOT manifest resource streams are UnmanagedMemoryStreams
        // backed directly by the read-only resource section of the mapped binary.
        if (stream is UnmanagedMemoryStream ums)
        {
            return TryDecodeUnmanagedMemoryStreamExtended(ums, key);
        }

        // Fallback zero-LOH path for any non-UnmanagedMemoryStream implementation.
        int initialCap = stream.CanSeek && stream.Length > 0 && stream.Length <= _maxDownloadBytes
            ? (int)stream.Length
            : 16 * 1024;
        using var buffer = new UnmanagedByteBuffer(initialCap);
        byte[] chunk = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            while (true)
            {
                int read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                if (!buffer.TryAppend(chunk.AsSpan(0, read), _maxDownloadBytes))
                {
                    return default;
                }
            }

            if (buffer.Length == 0 || ct.IsCancellationRequested)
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

    private unsafe EmbeddedDecodeOutcome TryDecodeUnmanagedMemoryStreamExtended(
        UnmanagedMemoryStream stream,
        CacheKey key)
    {
        long position = stream.Position;
        long remaining = stream.Length - position;
        if (position < 0 || remaining <= 0 || remaining > _maxDownloadBytes)
        {
            return default;
        }

        var span = new ReadOnlySpan<byte>(stream.PositionPointer, (int)remaining);
        if (TryDecodeEncodedExtended(
                span,
                key,
                out DecodePayloadKind pKind,
                out nint ptr,
                out int byteLen,
                out DecodedImageMetadata meta,
                out AnimatedImageMetadata animMeta))
        {
            return new EmbeddedDecodeOutcome(true, ptr, meta, (byte)pKind, animMeta, byteLen);
        }

        return default;
    }

    private bool DecodeEncodedSpan(
        ReadOnlySpan<byte> encodedBytes,
        CacheKey key,
        out nint decodedPtr,
        out DecodedImageMetadata metadata) =>
        key.HasFitBounds
            ? _decoder.TryDecodeOffThreadFit(
                encodedBytes,
                key.TargetWidthPx,
                key.TargetHeightPx,
                key.BucketPx,
                out decodedPtr,
                out metadata)
            : _decoder.TryDecodeOffThread(encodedBytes, key.BucketPx, out decodedPtr, out metadata);

    private IImageFetcher? GetOrCreateRemoteFetcher()
    {
        IImageFetcher? existing = Volatile.Read(ref _remoteFetcher);
        if (existing is not null || _remoteFetcherFactory is null || Volatile.Read(ref _disposed))
        {
            return existing;
        }

        lock (_workLock)
        {
            if (_disposed)
            {
                return null;
            }

            _remoteFetcher ??= _remoteFetcherFactory();
            return _remoteFetcher;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        IImageFetcher? fetcherToDispose;
        lock (_workLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Volatile.Write(ref _postWakeup, null);
            int dropped = _lifoWorkStack.Count;
            _lifoWorkStack.Clear();
            if (dropped > 0)
            {
                Interlocked.Add(ref _pendingCount, -dropped);
            }

            fetcherToDispose = _remoteFetcher;
            _remoteFetcher = null;
        }

        Volatile.Write(ref _attachedHost, null);
        _decoder.ReleaseImageManagerOwner(this);
        _cts.Cancel();

        lock (_completionLock)
        {
            for (int i = 0; i < _completions.Count; i++)
            {
                FreeUnstagedPayload(_completions[i]);
            }

            _completions.Clear();
            Volatile.Write(ref _hasCompletions, false);
        }

        DisposeAnimatedStates();
        DisposePlaceholders();
        DisposeRawImages();

        if (fetcherToDispose is IDisposable disposableFetcher)
        {
            disposableFetcher.Dispose();
        }

        _cts.Dispose();
    }
}
