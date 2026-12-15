using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Ravia.WebGpu;

/// <summary>Read-only render metadata resolved for a resident WebGPU image slot (0 B GC).</summary>
public readonly struct WebGpuImageRenderInfo
{
    /// <summary>Resolved image slot ID (<c>0</c> = none).</summary>
    public readonly uint ImageId;

    /// <summary>Assigned GPU texture tier.</summary>
    public readonly WebGpuImageTier Tier;

    /// <summary>Natural image width in pixels.</summary>
    public readonly uint NaturalWidth;

    /// <summary>Natural image height in pixels.</summary>
    public readonly uint NaturalHeight;

    /// <summary>Normalized UV min X.</summary>
    public readonly float U0;

    /// <summary>Normalized UV min Y.</summary>
    public readonly float V0;

    /// <summary>Normalized UV max X.</summary>
    public readonly float U1;

    /// <summary>Normalized UV max Y.</summary>
    public readonly float V1;

    /// <summary>True when this info resolves a fallback placeholder while the primary handle uploads asynchronously.</summary>
    public readonly bool IsFallbackPlaceholder;

    /// <summary>Creates a <see cref="WebGpuImageRenderInfo"/>.</summary>
    public WebGpuImageRenderInfo(
        uint imageId,
        WebGpuImageTier tier,
        uint naturalWidth,
        uint naturalHeight,
        float u0,
        float v0,
        float u1,
        float v1,
        bool isFallbackPlaceholder = false)
    {
        ImageId = imageId;
        Tier = tier;
        NaturalWidth = naturalWidth;
        NaturalHeight = naturalHeight;
        U0 = u0;
        V0 = v0;
        U1 = u1;
        V1 = v1;
        IsFallbackPlaceholder = isFallbackPlaceholder;
    }

    /// <summary>True when backed by a resident GPU texture slot.</summary>
    public bool IsValid => ImageId != 0 && Tier != WebGpuImageTier.None;
}

/// <summary>
/// Generational image slot table and <see cref="IImageDecoderBackend"/> bridging shipped
/// <see cref="ImageCacheManager"/>, <see cref="ImageSlotTable"/>, <see cref="ThumbHashDecoder"/>,
/// and <see cref="BlurHashDecoder"/> directly to <see cref="IWebGpuBackend"/> with 0 B steady-state GC.
/// </summary>
public sealed unsafe partial class WebGpuImageTable : IImageDecoderBackend, IAnimatedImageDecoderBackend
{
    /// <summary>4-byte little-endian magic header (<c>"RVBM"</c>) identifying a pre-decoded JS <c>ImageBitmap</c> descriptor.</summary>
    public const uint DecodedBitmapMagic = 0x4D425652u;

    /// <summary>Byte size of a <c>"RVBM"</c> pre-decoded bitmap descriptor (<c>24</c> bytes).</summary>
    public const int DecodedBitmapDescriptorBytes = 24;

    private const int InitialSlotCapacity = 128;

    private struct SlotRecord
    {
        public bool Active;
        public uint Generation;
        public uint NaturalWidth;
        public uint NaturalHeight;
        public uint DecodedWidth;
        public uint DecodedHeight;
        public WebGpuImageTier Tier;
        public float U0;
        public float V0;
        public float U1;
        public float V1;
        public bool IsResident;
        public bool HasPendingAsyncUpload;
        public ImageHandle FallbackPlaceholderHandle;
        public uint LastUsedFrame;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StagedPayloadHeader
    {
        public uint JsStagingBitmapId;
        public uint NaturalWidth;
        public uint NaturalHeight;
        public uint DecodedWidth;
        public uint DecodedHeight;
        public uint PayloadLength;
        public byte IsSvg;
        public byte Pad0;
        public ushort Pad1;
    }

    private readonly IWebGpuBackend _backend;
    private readonly Lock _slotLock = new();
    private SlotRecord[] _slots = new SlotRecord[InitialSlotCapacity];
    private int[] _freeSlots = new int[InitialSlotCapacity];
    private int _freeTop;
    private int _nextSlot = 1; // Slot 0 reserved sentinel.
    private uint _generationCounter = 1u;

    private uint[] _backendEvictScratch = new uint[64];
    private ImageHandle[] _asyncFailureQueue = new ImageHandle[32];
    private int _asyncFailureCount;
    private uint[] _pendingStagedBitmapReleases = new uint[16];
    private int _pendingStagedBitmapReleaseCount;
    private int _pendingAsyncUploadCount;
    private int _totalEvictions;
    private uint _currentFrame = 1u;
    private object? _owner;
    private Action? _onAsyncStateChanged;
    private bool _inBeginAsyncDecode;

    /// <summary>Creates a <see cref="WebGpuImageTable"/> backed by <paramref name="backend"/>.</summary>
    public WebGpuImageTable(IWebGpuBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _backend.SetImageAsyncCallback(OnAsyncUploadCompleted);
    }

    /// <summary>Snapshots active shelf/standalone image residency and eviction counts (0 B GC).</summary>
    public void GetResidencyStats(
        out int shelfCount,
        out int standaloneCount,
        out long standaloneVramBytes,
        out int totalEvictions)
    {
        shelfCount = 0;
        standaloneCount = 0;
        standaloneVramBytes = 0;
        lock (_slotLock)
        {
            totalEvictions = _totalEvictions;
            for (int i = 1; i < _nextSlot; i++)
            {
                ref readonly SlotRecord s = ref _slots[i];
                if (!s.Active || !s.IsResident)
                {
                    continue;
                }

                if (s.Tier == WebGpuImageTier.Shelf)
                {
                    shelfCount++;
                }
                else if (s.Tier is WebGpuImageTier.Standalone or WebGpuImageTier.PremultipliedStandalone)
                {
                    standaloneCount++;
                    standaloneVramBytes += (long)s.DecodedWidth * s.DecodedHeight * 4L;
                }
            }
        }
    }

    /// <summary>True while at least one <c>Memory</c>/<c>Embedded</c>/complex-SVG async GPU upload is in flight.</summary>
    public bool HasPendingAsyncUploads => Volatile.Read(ref _pendingAsyncUploadCount) > 0;

    /// <summary>Attaches a host wakeup callback invoked whenever an async GPU upload completes or fails.</summary>
    internal void SetAsyncStateChangedCallback(Action? callback) => Volatile.Write(ref _onAsyncStateChanged, callback);

    /// <summary>Updates the active UI frame number used for LRU pinning during synchronous uploads.</summary>
    internal void SetCurrentFrame(uint frame) => _currentFrame = frame > 0u ? frame : 1u;

    /// <summary>
    /// Associates a live placeholder/underlay handle with a pending async <paramref name="target"/>
    /// handle so <see cref="TryResolveForRender"/> renders the placeholder cleanly while
    /// <c>!IsResident</c> (even when <c>TransitionMs == 0</c>).
    /// </summary>
    public void RecordFallbackPlaceholder(ImageHandle target, ImageHandle placeholder)
    {
        if (!target.IsValid || !placeholder.IsValid || target == placeholder)
        {
            return;
        }

        lock (_slotLock)
        {
            if (target.Id < (uint)_slots.Length)
            {
                ref SlotRecord slot = ref _slots[target.Id];
                if (slot.Active && slot.Generation == target.Generation && !slot.IsResident)
                {
                    slot.FallbackPlaceholderHandle = placeholder;
                }
            }
        }
    }

    /// <summary>Looks up natural image dimensions for <paramref name="handle"/> (used by <see cref="WebGpuFlexLayout"/>; 0 B GC).</summary>
    public bool TryGetNaturalSize(ImageHandle handle, out uint naturalWidth, out uint naturalHeight)
    {
        naturalWidth = 0u;
        naturalHeight = 0u;
        if (!handle.IsValid)
        {
            return false;
        }

        lock (_slotLock)
        {
            if (handle.Id < (uint)_slots.Length)
            {
                ref readonly SlotRecord slot = ref _slots[handle.Id];
                if (slot.Active && slot.Generation == handle.Generation && slot.NaturalWidth > 0 && slot.NaturalHeight > 0)
                {
                    naturalWidth = slot.NaturalWidth;
                    naturalHeight = slot.NaturalHeight;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Resolves GPU texture metadata for <paramref name="handle"/> at <paramref name="currentFrame"/> (0 B GC).
    /// Falls back transparently to <c>FallbackPlaceholderHandle</c> while an async upload is in flight.
    /// </summary>
    public bool TryResolveForRender(ImageHandle handle, uint currentFrame, out WebGpuImageRenderInfo info)
    {
        info = default;
        if (!handle.IsValid)
        {
            return false;
        }

        ImageHandle fallbackHandle;
        lock (_slotLock)
        {
            if (handle.Id >= (uint)_slots.Length)
            {
                return false;
            }

            ref SlotRecord slot = ref _slots[handle.Id];
            if (!slot.Active || slot.Generation != handle.Generation)
            {
                return false;
            }

            slot.LastUsedFrame = currentFrame;
            if (slot.IsResident && slot.Tier != WebGpuImageTier.None)
            {
                info = new WebGpuImageRenderInfo(
                    handle.Id,
                    slot.Tier,
                    slot.NaturalWidth,
                    slot.NaturalHeight,
                    slot.U0,
                    slot.V0,
                    slot.U1,
                    slot.V1,
                    isFallbackPlaceholder: false);
                if (_backend is MockWebGpuBackend mock)
                {
                    mock.TouchImage(handle.Id, currentFrame);
                }

                return true;
            }

            fallbackHandle = slot.FallbackPlaceholderHandle;
        }

        if (fallbackHandle.IsValid && TryResolveForRender(fallbackHandle, currentFrame, out WebGpuImageRenderInfo fb))
        {
            info = new WebGpuImageRenderInfo(
                fb.ImageId,
                fb.Tier,
                fb.NaturalWidth,
                fb.NaturalHeight,
                fb.U0,
                fb.V0,
                fb.U1,
                fb.V1,
                isFallbackPlaceholder: true);
            return true;
        }

        return false;
    }

    /// <summary>Writes a 24-byte <c>"RVBM"</c> pre-decoded JS <c>ImageBitmap</c> descriptor into <paramref name="destination"/>.</summary>
    public static void WriteDecodedBitmapDescriptor(
        Span<byte> destination,
        uint jsStagingBitmapId,
        uint naturalWidth,
        uint naturalHeight,
        uint decodedWidth,
        uint decodedHeight)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(destination[0..4], DecodedBitmapMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[4..8], jsStagingBitmapId);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[8..12], naturalWidth);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[12..16], naturalHeight);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[16..20], decodedWidth);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[20..24], decodedHeight);
    }

    /// <inheritdoc />
    public bool TryClaimImageManagerOwner(object owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        object? prev = Interlocked.CompareExchange(ref _owner, owner, null);
        return prev is null || ReferenceEquals(prev, owner);
    }

    /// <inheritdoc />
    public void ReleaseImageManagerOwner(object owner)
    {
        _ = Interlocked.CompareExchange(ref _owner, null, owner);
    }

    /// <inheritdoc />
    public bool TryDecodeOffThread(
        ReadOnlySpan<byte> encodedBytes,
        uint maxTargetPx,
        out nint decodedPtr,
        out DecodedImageMetadata metadata) =>
        TryDecodeOffThreadFit(encodedBytes, 0u, 0u, maxTargetPx, out decodedPtr, out metadata);

    /// <inheritdoc />
    public bool TryDecodeOffThreadFit(
        ReadOnlySpan<byte> encodedBytes,
        uint maxWidthPx,
        uint maxHeightPx,
        uint maxEdgePx,
        out nint decodedPtr,
        out DecodedImageMetadata metadata)
    {
        decodedPtr = 0;
        metadata = default;
        if (encodedBytes.IsEmpty)
        {
            return false;
        }

        // Fast path: 24-byte "RVBM" descriptor from BrowserWebGpuImageFetcher (0 raw pixel copy!).
        if (encodedBytes.Length == DecodedBitmapDescriptorBytes &&
            BinaryPrimitives.ReadUInt32LittleEndian(encodedBytes[0..4]) == DecodedBitmapMagic)
        {
            uint stagingId = BinaryPrimitives.ReadUInt32LittleEndian(encodedBytes[4..8]);
            uint natW = BinaryPrimitives.ReadUInt32LittleEndian(encodedBytes[8..12]);
            uint natH = BinaryPrimitives.ReadUInt32LittleEndian(encodedBytes[12..16]);
            uint decW = BinaryPrimitives.ReadUInt32LittleEndian(encodedBytes[16..20]);
            uint decH = BinaryPrimitives.ReadUInt32LittleEndian(encodedBytes[20..24]);
            if (stagingId == 0 || natW == 0 || natH == 0)
            {
                return false;
            }

            StagedPayloadHeader* hdr = (StagedPayloadHeader*)NativeMemory.Alloc((nuint)sizeof(StagedPayloadHeader));
            *hdr = new StagedPayloadHeader
            {
                JsStagingBitmapId = stagingId,
                NaturalWidth = natW,
                NaturalHeight = natH,
                DecodedWidth = decW > 0 ? decW : natW,
                DecodedHeight = decH > 0 ? decH : natH,
                PayloadLength = 0u,
                IsSvg = 0,
            };
            decodedPtr = (nint)hdr;
            metadata = new DecodedImageMetadata(natW, natH, hdr->DecodedWidth, hdr->DecodedHeight);
            return true;
        }

        // Check if payload is SVG XML text passed via Memory/File/Embedded.
        if (LooksLikeSvg(encodedBytes))
        {
            return TryRasterizeSvgOffThreadFit(encodedBytes, maxWidthPx, maxHeightPx, maxEdgePx, out decodedPtr, out metadata);
        }

        if (!TryProbeImageDimensions(encodedBytes, out uint probedW, out uint probedH))
        {
            return false;
        }

        ComputeFittedTarget(probedW, probedH, maxWidthPx, maxHeightPx, maxEdgePx, out uint targetW, out uint targetH);
        return AllocatePayloadBuffer(encodedBytes, isSvg: false, probedW, probedH, targetW, targetH, out decodedPtr, out metadata);
    }

    /// <inheritdoc />
    public bool TryRasterizeSvgOffThread(
        ReadOnlySpan<byte> svgUtf8Bytes,
        uint maxTargetPx,
        out nint decodedPtr,
        out DecodedImageMetadata metadata) =>
        TryRasterizeSvgOffThreadFit(svgUtf8Bytes, 0u, 0u, maxTargetPx, out decodedPtr, out metadata);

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

        if (!TryProbeSvgDimensions(svgUtf8Bytes, out uint natW, out uint natH))
        {
            natW = 64u;
            natH = 64u;
        }

        ComputeFittedTarget(natW, natH, maxWidthPx, maxHeightPx, maxEdgePx, out uint targetW, out uint targetH);
        return AllocatePayloadBuffer(svgUtf8Bytes, isSvg: true, natW, natH, targetW, targetH, out decodedPtr, out metadata);
    }

    /// <inheritdoc />
    public void FreeDecoded(nint decodedPtr)
    {
        if (decodedPtr == 0)
        {
            return;
        }

        StagedPayloadHeader* hdr = (StagedPayloadHeader*)decodedPtr;
        uint stagedId = hdr->JsStagingBitmapId;
        NativeMemory.Free((void*)decodedPtr);

        if (stagedId != 0)
        {
            lock (_slotLock)
            {
                if (_pendingStagedBitmapReleaseCount == _pendingStagedBitmapReleases.Length)
                {
                    Array.Resize(ref _pendingStagedBitmapReleases, _pendingStagedBitmapReleases.Length * 2);
                }

                _pendingStagedBitmapReleases[_pendingStagedBitmapReleaseCount++] = stagedId;
            }
        }
    }

    /// <summary>UI-thread only: releases any unconsumed JS <c>ImageBitmap</c> staging IDs queued from <see cref="FreeDecoded"/>.</summary>
    internal void DrainStagedBitmapReleasesOnUiThread()
    {
        Span<uint> local = stackalloc uint[32];
        while (true)
        {
            int count = 0;
            lock (_slotLock)
            {
                while (count < local.Length && _pendingStagedBitmapReleaseCount > 0)
                {
                    local[count++] = _pendingStagedBitmapReleases[--_pendingStagedBitmapReleaseCount];
                }
            }

            if (count == 0)
            {
                break;
            }

            for (int i = 0; i < count; i++)
            {
                _backend.ReleaseStagedBitmap(local[i]);
            }
        }
    }

    /// <inheritdoc />
    public bool TryStageRawRgba8OnUiThread(
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height,
        out ImageHandle handle)
    {
        handle = ImageHandle.None;
        if (rgba8.IsEmpty || width == 0 || height == 0 || (ulong)width * height * 4UL > (ulong)rgba8.Length)
        {
            return false;
        }

        ImageHandle allocated = AllocateSlot(width, height, width, height);
        if (!_backend.TryUploadImageRgba8(allocated.Id, rgba8, width, height, _currentFrame, out WebGpuImageUploadResult result) ||
            result.ImageTier == WebGpuImageTier.None)
        {
            ReleaseSlotOnly(allocated);
            return false;
        }

        MarkSlotResident(allocated, in result);
        handle = allocated;
        return true;
    }

    /// <inheritdoc />
    public bool TryStageOnUiThread(nint decodedPtr, out ImageHandle handle)
    {
        handle = ImageHandle.None;
        if (decodedPtr == 0)
        {
            return false;
        }

        try
        {
            StagedPayloadHeader* hdr = (StagedPayloadHeader*)decodedPtr;
            ImageHandle allocated = AllocateSlot(hdr->NaturalWidth, hdr->NaturalHeight, hdr->DecodedWidth, hdr->DecodedHeight);

            // Lane 2: Pre-decoded JS ImageBitmap ("RVBM") -> synchronous copyExternalImageToTexture!
            if (hdr->JsStagingBitmapId != 0)
            {
                if (_backend.TryStageDecodedBitmap(allocated.Id, hdr->JsStagingBitmapId, hdr->DecodedWidth, hdr->DecodedHeight, _currentFrame, out WebGpuImageUploadResult res) &&
                    res.ImageTier != WebGpuImageTier.None)
                {
                    MarkSlotResident(allocated, in res);
                    handle = allocated;
                    return true;
                }

                ReleaseSlotOnly(allocated);
                return false;
            }

            ReadOnlySpan<byte> payload = new((byte*)(hdr + 1), (int)hdr->PayloadLength);

            // Lane 3a: Synchronous inline <SvgImage> rasterization on UI thread (resident on Frame 1!).
            if (hdr->IsSvg != 0 &&
                _backend.TryRasterizeSvgSync(allocated.Id, payload, hdr->DecodedWidth, hdr->DecodedHeight, _currentFrame, out WebGpuImageUploadResult svgRes) &&
                svgRes.ImageTier != WebGpuImageTier.None)
            {
                MarkSlotResident(allocated, in svgRes);
                handle = allocated;
                return true;
            }

            // Lane 3b: Async byte decode (Memory / Embedded / complex SVG fallback).
            MarkSlotPendingAsync(allocated);
            bool started;
            _inBeginAsyncDecode = true;
            try
            {
                started = _backend.TryBeginAsyncDecodeImageBytes(
                    allocated.Id,
                    allocated.Generation,
                    payload,
                    hdr->IsSvg != 0,
                    hdr->DecodedWidth,
                    hdr->DecodedHeight);
            }
            finally
            {
                _inBeginAsyncDecode = false;
            }

            if (!started)
            {
                ClearPendingAsyncAndRelease(allocated);
                return false;
            }

            handle = allocated;
            return true;
        }
        finally
        {
            NativeMemory.Free((void*)decodedPtr);
        }
    }

    /// <inheritdoc />
    public void ReleaseImage(ImageHandle handle)
    {
        if (!handle.IsValid)
        {
            return;
        }

        bool wasActive = false;
        bool wasPending = false;
        lock (_slotLock)
        {
            if (handle.Id < (uint)_slots.Length)
            {
                ref SlotRecord slot = ref _slots[handle.Id];
                if (slot.Active && slot.Generation == handle.Generation)
                {
                    wasActive = true;
                    wasPending = slot.HasPendingAsyncUpload;
                    slot = default;
                    PushFreeSlot((int)handle.Id);
                }
            }
        }

        if (wasPending)
        {
            _ = Interlocked.Decrement(ref _pendingAsyncUploadCount);
        }

        if (wasActive)
        {
            _backend.ReleaseImageTexture(handle.Id);
        }
    }

    /// <inheritdoc />
    public int DrainEvictedImages(Span<ImageHandle> destination)
    {
        DrainStagedBitmapReleasesOnUiThread();
        if (destination.IsEmpty)
        {
            return 0;
        }

        // Drain generational forced evictions (device.lost / visibility purge) before backend incremental evictions.
        int written = DrainForcedEvictions(destination);
        if (written >= destination.Length)
        {
            return written;
        }

        // Drain backend VRAM LRU evictions only (async decode failures drain strictly via DrainFailedImages).
        int remaining = Math.Min(destination.Length - written, _backendEvictScratch.Length);
        int evictedCount = _backend.DrainEvictedImageIds(_backendEvictScratch.AsSpan(0, remaining));
        if (evictedCount <= 0)
        {
            return written;
        }

        lock (_slotLock)
        {
            for (int i = 0; i < evictedCount && written < destination.Length; i++)
            {
                uint id = _backendEvictScratch[i];
                if (id < (uint)_slots.Length)
                {
                    ref SlotRecord slot = ref _slots[id];
                    if (slot.Active)
                    {
                        var handle = new ImageHandle(id, slot.Generation);
                        if (slot.HasPendingAsyncUpload)
                        {
                            _ = Interlocked.Decrement(ref _pendingAsyncUploadCount);
                        }

                        slot = default;
                        PushFreeSlot((int)id);
                        _totalEvictions++;
                        destination[written++] = handle;
                    }
                }
            }
        }

        return written;
    }

    /// <inheritdoc />
    public int DrainFailedImages(Span<ImageHandle> destination)
    {
        if (destination.IsEmpty)
        {
            return 0;
        }

        int written = 0;
        lock (_slotLock)
        {
            while (written < destination.Length && _asyncFailureCount > 0)
            {
                destination[written++] = _asyncFailureQueue[--_asyncFailureCount];
            }
        }

        return written;
    }

    private void OnAsyncUploadCompleted(uint imageId, uint generation, bool success, WebGpuImageUploadResult result)
    {
        bool matched = false;
        bool releaseStale = false;
        lock (_slotLock)
        {
            if (imageId < (uint)_slots.Length)
            {
                ref SlotRecord slot = ref _slots[imageId];
                if (slot.Active && slot.Generation == generation)
                {
                    matched = true;
                    if (slot.HasPendingAsyncUpload)
                    {
                        slot.HasPendingAsyncUpload = false;
                        _ = Interlocked.Decrement(ref _pendingAsyncUploadCount);
                    }

                    if (success && result.ImageTier != WebGpuImageTier.None)
                    {
                        slot.Tier = result.ImageTier;
                        slot.U0 = result.U0;
                        slot.V0 = result.V0;
                        slot.U1 = result.U1;
                        slot.V1 = result.V1;
                        slot.IsResident = true;
                        slot.FallbackPlaceholderHandle = ImageHandle.None;
                    }
                    else
                    {
                        slot = default;
                        PushFreeSlot((int)imageId);
                        if (_asyncFailureCount == _asyncFailureQueue.Length)
                        {
                            Array.Resize(ref _asyncFailureQueue, _asyncFailureQueue.Length * 2);
                        }

                        _asyncFailureQueue[_asyncFailureCount++] = new ImageHandle(imageId, generation);
                    }
                }
                else if (success && !slot.Active)
                {
                    releaseStale = true;
                }
            }
            else if (success)
            {
                releaseStale = true;
            }
        }

        if (releaseStale)
        {
            _backend.ReleaseImageTexture(imageId);
        }

        if (matched && !(_inBeginAsyncDecode && success))
        {
            Volatile.Read(ref _onAsyncStateChanged)?.Invoke();
        }
    }

    private ImageHandle AllocateSlot(uint natW, uint natH, uint decW, uint decH)
    {
        lock (_slotLock)
        {
            int id;
            if (_freeTop > 0)
            {
                id = _freeSlots[--_freeTop];
            }
            else
            {
                id = _nextSlot++;
                if (id >= _slots.Length)
                {
                    Array.Resize(ref _slots, _slots.Length * 2);
                }
            }

            uint gen = _generationCounter++;
            if (_generationCounter == 0u) _generationCounter = 1u;

            _slots[id] = new SlotRecord
            {
                Active = true,
                Generation = gen,
                NaturalWidth = Math.Max(1u, natW),
                NaturalHeight = Math.Max(1u, natH),
                DecodedWidth = Math.Max(1u, decW),
                DecodedHeight = Math.Max(1u, decH),
                Tier = WebGpuImageTier.None,
                IsResident = false,
                HasPendingAsyncUpload = false,
                LastUsedFrame = _currentFrame,
            };
            return new ImageHandle((uint)id, gen);
        }
    }

    private void MarkSlotResident(ImageHandle handle, in WebGpuImageUploadResult result)
    {
        lock (_slotLock)
        {
            if (handle.Id < (uint)_slots.Length)
            {
                ref SlotRecord slot = ref _slots[handle.Id];
                if (slot.Active && slot.Generation == handle.Generation)
                {
                    slot.Tier = result.ImageTier;
                    slot.U0 = result.U0;
                    slot.V0 = result.V0;
                    slot.U1 = result.U1;
                    slot.V1 = result.V1;
                    slot.IsResident = true;
                    slot.HasPendingAsyncUpload = false;
                }
            }
        }
    }

    private void MarkSlotPendingAsync(ImageHandle handle)
    {
        lock (_slotLock)
        {
            if (handle.Id < (uint)_slots.Length)
            {
                ref SlotRecord slot = ref _slots[handle.Id];
                if (slot.Active && slot.Generation == handle.Generation)
                {
                    slot.HasPendingAsyncUpload = true;
                    _ = Interlocked.Increment(ref _pendingAsyncUploadCount);
                }
            }
        }
    }

    private void ClearPendingAsyncAndRelease(ImageHandle handle)
    {
        lock (_slotLock)
        {
            if (handle.Id < (uint)_slots.Length)
            {
                ref SlotRecord slot = ref _slots[handle.Id];
                if (slot.Active && slot.Generation == handle.Generation)
                {
                    if (slot.HasPendingAsyncUpload)
                    {
                        _ = Interlocked.Decrement(ref _pendingAsyncUploadCount);
                    }

                    slot = default;
                    PushFreeSlot((int)handle.Id);
                }
            }
        }
    }

    private void ReleaseSlotOnly(ImageHandle handle)
    {
        lock (_slotLock)
        {
            if (handle.Id < (uint)_slots.Length)
            {
                ref SlotRecord slot = ref _slots[handle.Id];
                if (slot.Active && slot.Generation == handle.Generation)
                {
                    slot = default;
                    PushFreeSlot((int)handle.Id);
                }
            }
        }
    }

    private void PushFreeSlot(int id)
    {
        if (_freeTop == _freeSlots.Length)
        {
            Array.Resize(ref _freeSlots, _freeSlots.Length * 2);
        }

        _freeSlots[_freeTop++] = id;
    }
}
