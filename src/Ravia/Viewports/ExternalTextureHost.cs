using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Generational, ABA-safe identifier for an external GPU texture slot registered with
/// <see cref="IExternalTextureHost"/>.
/// </summary>
/// <param name="SlotIndex">1-based slot index (0 is sentinel <see cref="None"/>).</param>
/// <param name="Generation">Non-zero monotonic generation counter rejecting stale handles.</param>
public readonly record struct ExternalTextureId(uint SlotIndex, uint Generation)
{
    /// <summary>Sentinel invalid texture identifier.</summary>
    public static readonly ExternalTextureId None = default;

    /// <summary>True when this handle refers to a syntactically valid slot and generation.</summary>
    public bool IsValid => SlotIndex != 0 && Generation != 0;
}

/// <summary>
/// Host-owned external GPU texture registry backed by <c>&lt;GpuViewport&gt;</c> enabling native plugins
/// (e.g., <c>pt/video_render</c> or <c>Ravia.Camera</c>) to publish zero-copy Apple <c>IOSurfaceRef</c>
/// frames or cross-platform <c>RGBA8</c> pixel frames from any thread with 0 B steady-state GC and
/// 0.0% idle CPU when inactive.
/// </summary>
public interface IExternalTextureHost
{
    /// <summary>Maximum allowed texture width or height in physical pixels.</summary>
    uint MaxTextureDimension { get; }

    /// <summary>Total configured unmanaged staging byte budget across all registered textures.</summary>
    ulong MaxStagingBytes { get; }

    /// <summary>Current unmanaged staging bytes allocated across active slots.</summary>
    ulong AllocatedStagingBytes { get; }

    /// <summary>Registers a new external texture slot and returns its generational handle.</summary>
    ExternalTextureId RegisterTexture(GpuViewportOptions? options = null);

    /// <summary>
    /// Attempts to retrieve the ready-to-bind <see cref="IGpuViewport"/> for <paramref name="id"/>
    /// suitable for passing directly to <c>&lt;GpuViewport Viewport="@_vp" /&gt;</c>.
    /// </summary>
    bool TryGetViewport(ExternalTextureId id, [MaybeNullWhen(false)] out IGpuViewport viewport);

    /// <summary>
    /// Publishes an Apple <c>IOSurfaceRef</c> frame from any thread for zero-copy compositing on the
    /// next demand-driven frame. If a previously published unconsumed <c>IOSurfaceRef</c> is overwritten
    /// or the handle is invalid/disposed, the superseded/rejected <paramref name="releaseCallback"/> is
    /// invoked deterministically with <paramref name="releaseContext"/>.
    /// </summary>
    bool PublishAppleIoSurface(
        ExternalTextureId id,
        nint ioSurfaceRef,
        uint width,
        uint height,
        GpuViewportFlags flags = GpuViewportFlags.None,
        nint releaseCallback = 0,
        nint releaseContext = 0);

    /// <summary>
    /// Publishes an <c>RGBA8</c> pixel frame from any thread into a triple-buffered unmanaged
    /// <c>NativeMemory</c> staging slab (0 B managed GC, zero LOH) and wakes only the target viewport.
    /// </summary>
    bool PublishRgba8(
        ExternalTextureId id,
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height,
        uint strideBytes,
        GpuViewportFlags flags = GpuViewportFlags.None);

    /// <summary>Clears any pending/retained frame on <paramref name="id"/> and schedules GPU backing cleanup on the UI thread.</summary>
    bool ClearFrame(ExternalTextureId id);

    /// <summary>
    /// Unregisters <paramref name="id"/>, deterministically retiring any unconsumed Apple <c>IOSurfaceRef</c>,
    /// marshaling live GPU backing cleanup onto the UI thread, and freeing unmanaged staging slabs safely.
    /// </summary>
    bool UnregisterTexture(ExternalTextureId id);
}

/// <summary>
/// Thread-safe, triple-buffered <see cref="IExternalTextureHost"/> implementation over <c>&lt;GpuViewport&gt;</c>
/// with zero Rust/C-ABI changes, strict dimension and staging memory caps, UI-thread-only
/// <see cref="IGpuViewportInvalidationHost.ClearExternalBacking"/> marshaling, and automatic
/// <c>OnGpuDeviceLost</c>/remount <c>RGBA8</c> replay.
/// </summary>
public sealed unsafe class ExternalTextureHost : IExternalTextureHost, IDisposable
{
    /// <summary>Default desktop unmanaged RGBA8 staging cap (<c>64 MiB</c>).</summary>
    public const ulong DefaultDesktopStagingBytes = 64UL * 1024 * 1024;

    /// <summary>Default mobile unmanaged RGBA8 staging cap (<c>32 MiB</c>).</summary>
    public const ulong DefaultMobileStagingBytes = 32UL * 1024 * 1024;

    /// <summary>Hard maximum physical width/height accepted by external texture publishes.</summary>
    public const uint MaxAllowedTextureDimension = 8192u;

    private readonly Lock _tableLock = new();
    private readonly Func<Action, bool>? _tryPostToUiThread;
    private readonly ulong _maxStagingBytes;
    private SlotRecord[] _slots = new SlotRecord[8];
    private long _allocatedStagingBytes;
    private bool _disposed;

    private struct SlotRecord
    {
        public uint Generation;
        public TextureSlot? Slot;
    }

    /// <summary>Creates an <see cref="ExternalTextureHost"/> with an optional UI-thread poster and staging cap.</summary>
    public ExternalTextureHost(
        Func<Action, bool>? tryPostToUiThread = null,
        ulong maxStagingBytes = DefaultDesktopStagingBytes)
    {
        _tryPostToUiThread = tryPostToUiThread;
        _maxStagingBytes = maxStagingBytes > 0 ? maxStagingBytes : DefaultDesktopStagingBytes;
    }

    /// <inheritdoc />
    public uint MaxTextureDimension => MaxAllowedTextureDimension;

    /// <inheritdoc />
    public ulong MaxStagingBytes => _maxStagingBytes;

    /// <inheritdoc />
    public ulong AllocatedStagingBytes => (ulong)Math.Max(0L, Volatile.Read(ref _allocatedStagingBytes));

    /// <inheritdoc />
    public ExternalTextureId RegisterTexture(GpuViewportOptions? options = null)
    {
        GpuViewportOptions baseOptions = options ?? GpuViewportOptions.Default;
        var resolvedOptions = new GpuViewportOptions(
            baseOptions.DepthFormat,
            baseOptions.SampleCount,
            baseOptions.Flags | GpuViewportFlags.ExternalBacking);
        lock (_tableLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            int slotIndex = 0;
            for (int i = 1; i < _slots.Length; i++)
            {
                if (_slots[i].Slot is null)
                {
                    slotIndex = i;
                    break;
                }
            }

            if (slotIndex == 0)
            {
                slotIndex = _slots.Length;
                Array.Resize(ref _slots, _slots.Length * 2);
            }

            uint gen = unchecked(_slots[slotIndex].Generation + 1u);
            if (gen == 0u)
            {
                gen = 1u;
            }

            var id = new ExternalTextureId((uint)slotIndex, gen);
            _slots[slotIndex].Generation = gen;
            _slots[slotIndex].Slot = new TextureSlot(this, resolvedOptions);
            return id;
        }
    }

    /// <inheritdoc />
    public bool TryGetViewport(ExternalTextureId id, [MaybeNullWhen(false)] out IGpuViewport viewport)
    {
        TextureSlot? slot = ResolveSlot(id);
        if (slot is not null)
        {
            viewport = slot.Viewport;
            return true;
        }

        viewport = null;
        return false;
    }

    /// <inheritdoc />
    public bool PublishAppleIoSurface(
        ExternalTextureId id,
        nint ioSurfaceRef,
        uint width,
        uint height,
        GpuViewportFlags flags = GpuViewportFlags.None,
        nint releaseCallback = 0,
        nint releaseContext = 0)
    {
        if (ioSurfaceRef == 0 ||
            width == 0 || height == 0 ||
            width > MaxAllowedTextureDimension || height > MaxAllowedTextureDimension)
        {
            InvokeReleaseCallback(releaseCallback, releaseContext);
            return false;
        }

        TextureSlot? slot = ResolveSlot(id);
        if (slot is null)
        {
            InvokeReleaseCallback(releaseCallback, releaseContext);
            return false;
        }

        return slot.PublishAppleIoSurface(ioSurfaceRef, width, height, flags, releaseCallback, releaseContext);
    }

    /// <inheritdoc />
    public bool PublishRgba8(
        ExternalTextureId id,
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height,
        uint strideBytes,
        GpuViewportFlags flags = GpuViewportFlags.None)
    {
        if (rgba8.IsEmpty ||
            width == 0 || height == 0 ||
            width > MaxAllowedTextureDimension || height > MaxAllowedTextureDimension)
        {
            return false;
        }

        ulong minRowBytes = (ulong)width * 4UL;
        if (strideBytes < minRowBytes)
        {
            return false;
        }

        ulong requiredBytes = checked(((ulong)(height - 1u) * strideBytes) + minRowBytes);
        ulong totalBytes = checked((ulong)height * strideBytes);
        if ((ulong)rgba8.Length < requiredBytes || totalBytes > int.MaxValue || totalBytes > _maxStagingBytes)
        {
            return false;
        }

        TextureSlot? slot = ResolveSlot(id);
        if (slot is null)
        {
            return false;
        }

        return slot.PublishRgba8(rgba8, width, height, strideBytes, (nuint)totalBytes, flags);
    }

    /// <inheritdoc />
    public bool ClearFrame(ExternalTextureId id)
    {
        TextureSlot? slot = ResolveSlot(id);
        if (slot is null)
        {
            return false;
        }

        slot.ClearFrame();
        return true;
    }

    /// <inheritdoc />
    public bool UnregisterTexture(ExternalTextureId id)
    {
        TextureSlot? removed = null;
        lock (_tableLock)
        {
            if (id.IsValid && (int)id.SlotIndex < _slots.Length)
            {
                ref SlotRecord record = ref _slots[id.SlotIndex];
                if (record.Slot is not null && record.Generation == id.Generation)
                {
                    removed = record.Slot;
                    record.Slot = null;
                }
            }
        }

        if (removed is null)
        {
            return false;
        }

        removed.DisposeSlot();
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        List<TextureSlot>? toDispose = null;
        lock (_tableLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            for (int i = 1; i < _slots.Length; i++)
            {
                TextureSlot? slot = _slots[i].Slot;
                if (slot is not null)
                {
                    toDispose ??= new List<TextureSlot>();
                    toDispose.Add(slot);
                    _slots[i].Slot = null;
                }
            }
        }

        if (toDispose is null)
        {
            return;
        }

        for (int i = 0; i < toDispose.Count; i++)
        {
            toDispose[i].DisposeSlot();
        }
    }

    private TextureSlot? ResolveSlot(ExternalTextureId id)
    {
        if (!id.IsValid)
        {
            return null;
        }

        lock (_tableLock)
        {
            if (_disposed || (int)id.SlotIndex >= _slots.Length)
            {
                return null;
            }

            ref SlotRecord record = ref _slots[id.SlotIndex];
            return record.Generation == id.Generation ? record.Slot : null;
        }
    }

    private bool TryReserveStagingDelta(long deltaBytes)
    {
        if (deltaBytes <= 0)
        {
            if (deltaBytes < 0)
            {
                _ = Interlocked.Add(ref _allocatedStagingBytes, deltaBytes);
            }

            return true;
        }

        while (true)
        {
            long current = Volatile.Read(ref _allocatedStagingBytes);
            long next = current + deltaBytes;
            if (next < 0 || (ulong)next > _maxStagingBytes)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _allocatedStagingBytes, next, current) == current)
            {
                return true;
            }
        }
    }

    private void ReleaseStagingBytes(long bytes)
    {
        if (bytes > 0)
        {
            _ = Interlocked.Add(ref _allocatedStagingBytes, -bytes);
        }
    }

    private void PostClearExternalBacking(
        TextureSlot slot,
        IGpuViewportInvalidationHost host,
        GpuViewportHandle handle,
        ulong expectedGeneration)
    {
        if (!handle.IsValid)
        {
            return;
        }

        Func<Action, bool>? poster = _tryPostToUiThread;
        if (poster is not null)
        {
            _ = poster(() =>
            {
                if (!slot.ShouldExecuteClearBacking(handle, expectedGeneration))
                {
                    return;
                }

                host.ClearExternalBacking(handle);
                host.PollExternalRetirements();
            });
            return;
        }

        // Single-threaded headless fallback when no UI dispatcher is attached.
        if (slot.ShouldExecuteClearBacking(handle, expectedGeneration))
        {
            host.ClearExternalBacking(handle);
            host.PollExternalRetirements();
        }
    }

    private static void InvokeReleaseCallback(nint releaseCallback, nint releaseContext)
    {
        if (releaseCallback != 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, void>)releaseCallback)(releaseContext);
        }
    }

    private struct StagingSlab
    {
        public byte* Pointer;
        public nuint CapacityBytes;
        public uint Width;
        public uint Height;
        public uint StrideBytes;
        public nuint UsedBytes;
        public GpuViewportFlags Flags;
    }

    private sealed class TextureSlot
    {
        private readonly ExternalTextureHost _owner;
        private readonly Lock _slotLock = new();
        private readonly Lock _writeLock = new();
        private readonly StagingSlab[] _slabs = new StagingSlab[3];

        private IGpuViewportInvalidationHost? _invalidationHost;
        private GpuViewportHandle _lastHandle;
        private uint _lastEpoch;

        private nint _pendingIoSurface;
        private uint _pendingIoWidth;
        private uint _pendingIoHeight;
        private GpuViewportFlags _pendingIoFlags;
        private nint _pendingIoReleaseCallback;
        private nint _pendingIoReleaseContext;

        private int _publishedIndex = -1;
        private int _writingIndex = -1;
        private int _readingIndex = -1;
        private bool _hasUnconsumedRgba;
        private bool _hasClearPending;
        private bool _freePending;
        private bool _disposed;
        private ulong _contentGeneration;

        public TextureSlot(ExternalTextureHost owner, GpuViewportOptions options)
        {
            _owner = owner;
            Viewport = new ExternalTextureViewport(this, options);
        }

        public ExternalTextureViewport Viewport { get; }

        public void AttachInvalidationHost(IGpuViewportInvalidationHost? host)
        {
            lock (_slotLock)
            {
                _invalidationHost = host;
                if (host is null)
                {
                    // Unmounted: force replay of retained RGBA8 slab if remounted later.
                    _lastHandle = GpuViewportHandle.None;
                    _lastEpoch = 0;
                }
            }
        }

        public void OnGpuDeviceLost()
        {
            lock (_slotLock)
            {
                _lastHandle = GpuViewportHandle.None;
                _lastEpoch = 0;
            }
        }

        public bool PublishAppleIoSurface(
            nint ioSurfaceRef,
            uint width,
            uint height,
            GpuViewportFlags flags,
            nint releaseCallback,
            nint releaseContext)
        {
            nint supersededCallback = 0;
            nint supersededContext = 0;
            IGpuViewportInvalidationHost? host;
            bool rejected = false;

            lock (_slotLock)
            {
                if (_disposed)
                {
                    rejected = true;
                    host = null;
                }
                else
                {
                    if (_pendingIoSurface != 0)
                    {
                        supersededCallback = _pendingIoReleaseCallback;
                        supersededContext = _pendingIoReleaseContext;
                    }

                    _pendingIoSurface = ioSurfaceRef;
                    _pendingIoWidth = width;
                    _pendingIoHeight = height;
                    _pendingIoFlags = flags;
                    _pendingIoReleaseCallback = releaseCallback;
                    _pendingIoReleaseContext = releaseContext;
                    _hasUnconsumedRgba = false;
                    _hasClearPending = false;
                    _contentGeneration++;
                    host = _invalidationHost;
                }
            }

            if (rejected)
            {
                InvokeReleaseCallback(releaseCallback, releaseContext);
                return false;
            }

            if (supersededCallback != 0)
            {
                InvokeReleaseCallback(supersededCallback, supersededContext);
            }

            host?.RequestRedraw(Viewport);
            return true;
        }

        public bool PublishRgba8(
            ReadOnlySpan<byte> rgba8,
            uint width,
            uint height,
            uint strideBytes,
            nuint totalBytes,
            GpuViewportFlags flags)
        {
            lock (_writeLock)
            {
                int writeIndex;
                byte* destPtr;
                nuint existingCap;

                lock (_slotLock)
                {
                    if (_disposed)
                    {
                        return false;
                    }

                    writeIndex = PickFreeWriteSlabLocked();
                    existingCap = _slabs[writeIndex].CapacityBytes;
                    destPtr = _slabs[writeIndex].Pointer;

                    if (existingCap < totalBytes)
                    {
                        long delta = (long)(totalBytes - existingCap);
                        if (!_owner.TryReserveStagingDelta(delta))
                        {
                            return false;
                        }

                        byte* resized;
                        try
                        {
                            resized = destPtr == null
                                ? (byte*)NativeMemory.Alloc(totalBytes)
                                : (byte*)NativeMemory.Realloc(destPtr, totalBytes);
                        }
                        catch
                        {
                            _owner.ReleaseStagingBytes(delta);
                            throw;
                        }

                        destPtr = resized;
                        _slabs[writeIndex].Pointer = resized;
                        _slabs[writeIndex].CapacityBytes = totalBytes;
                    }

                    _writingIndex = writeIndex;
                }

                // Lock-free unmanaged memcpy into dedicated writer slab (0 B managed GC).
                int copyLen = (int)Math.Min((ulong)rgba8.Length, (ulong)totalBytes);
                fixed (byte* srcPtr = rgba8)
                {
                    Buffer.MemoryCopy(srcPtr, destPtr, (long)totalBytes, copyLen);
                }

                if ((nuint)copyLen < totalBytes)
                {
                    NativeMemory.Clear(destPtr + copyLen, totalBytes - (nuint)copyLen);
                }

                nint supersededCallback = 0;
                nint supersededContext = 0;
                IGpuViewportInvalidationHost? host = null;
                bool published = false;

                lock (_slotLock)
                {
                    _writingIndex = -1;
                    if (_disposed)
                    {
                        if (_freePending && _readingIndex == -1)
                        {
                            FreeAllSlabsLocked();
                        }
                    }
                    else
                    {
                        ref StagingSlab slab = ref _slabs[writeIndex];
                        slab.Width = width;
                        slab.Height = height;
                        slab.StrideBytes = strideBytes;
                        slab.UsedBytes = totalBytes;
                        slab.Flags = flags;
                        _publishedIndex = writeIndex;
                        _hasUnconsumedRgba = true;
                        _hasClearPending = false;
                        _contentGeneration++;

                        if (_pendingIoSurface != 0)
                        {
                            supersededCallback = _pendingIoReleaseCallback;
                            supersededContext = _pendingIoReleaseContext;
                            _pendingIoSurface = 0;
                            _pendingIoReleaseCallback = 0;
                            _pendingIoReleaseContext = 0;
                        }

                        host = _invalidationHost;
                        published = true;
                    }
                }

                if (supersededCallback != 0)
                {
                    InvokeReleaseCallback(supersededCallback, supersededContext);
                }

                if (published)
                {
                    host?.RequestRedraw(Viewport);
                }

                return published;
            }
        }

        public bool ShouldExecuteClearBacking(GpuViewportHandle handle, ulong expectedGeneration)
        {
            lock (_slotLock)
            {
                return _contentGeneration == expectedGeneration &&
                    (_disposed || (_hasClearPending && _lastHandle == handle));
            }
        }

        public void ClearFrame()
        {
            nint pendingCallback = 0;
            nint pendingContext = 0;
            IGpuViewportInvalidationHost? host;
            GpuViewportHandle liveHandle;
            ulong clearGen;

            lock (_slotLock)
            {
                if (_pendingIoSurface != 0)
                {
                    pendingCallback = _pendingIoReleaseCallback;
                    pendingContext = _pendingIoReleaseContext;
                    _pendingIoSurface = 0;
                    _pendingIoReleaseCallback = 0;
                    _pendingIoReleaseContext = 0;
                }

                _publishedIndex = -1;
                _hasUnconsumedRgba = false;
                _hasClearPending = true;
                clearGen = ++_contentGeneration;
                host = _invalidationHost;
                liveHandle = _lastHandle;
            }

            if (pendingCallback != 0)
            {
                InvokeReleaseCallback(pendingCallback, pendingContext);
            }

            if (host is not null && liveHandle.IsValid)
            {
                _owner.PostClearExternalBacking(this, host, liveHandle, clearGen);
                host.RequestRedraw(Viewport);
            }
        }

        public void Render(ref GpuViewportRenderContext context)
        {
            nint ioSurface = 0;
            uint ioWidth = 0;
            uint ioHeight = 0;
            GpuViewportFlags ioFlags = GpuViewportFlags.None;
            nint ioReleaseCallback = 0;
            nint ioReleaseContext = 0;

            int readIndex = -1;
            byte* readPtr = null;
            uint readWidth = 0;
            uint readHeight = 0;
            uint readStride = 0;
            int readBytes = 0;
            GpuViewportFlags readFlags = GpuViewportFlags.None;
            bool clearPending;
            IGpuViewportInvalidationHost? clearHost = null;

            lock (_slotLock)
            {
                if (_disposed)
                {
                    return;
                }

                bool targetChanged = context.ViewportHandle != _lastHandle || context.DeviceEpoch != _lastEpoch;
                _lastHandle = context.ViewportHandle;
                _lastEpoch = context.DeviceEpoch;
                clearPending = _hasClearPending;
                _hasClearPending = false;
                if (clearPending)
                {
                    clearHost = _invalidationHost;
                }

                if (_pendingIoSurface != 0)
                {
                    ioSurface = _pendingIoSurface;
                    ioWidth = _pendingIoWidth;
                    ioHeight = _pendingIoHeight;
                    ioFlags = _pendingIoFlags;
                    ioReleaseCallback = _pendingIoReleaseCallback;
                    ioReleaseContext = _pendingIoReleaseContext;
                    _pendingIoSurface = 0;
                    _pendingIoReleaseCallback = 0;
                    _pendingIoReleaseContext = 0;
                }
                else if (_publishedIndex >= 0 && (_hasUnconsumedRgba || targetChanged))
                {
                    readIndex = _publishedIndex;
                    _readingIndex = readIndex;
                    _hasUnconsumedRgba = false;
                    ref StagingSlab slab = ref _slabs[readIndex];
                    readPtr = slab.Pointer;
                    readWidth = slab.Width;
                    readHeight = slab.Height;
                    readStride = slab.StrideBytes;
                    readBytes = (int)slab.UsedBytes;
                    readFlags = slab.Flags;
                }
            }

            if (clearPending)
            {
                if (clearHost is not null && context.ViewportHandle.IsValid)
                {
                    clearHost.ClearExternalBacking(context.ViewportHandle);
                    clearHost.PollExternalRetirements();
                }

                return;
            }

            if (ioSurface != 0)
            {
                bool imported = context.TryImportAppleIoSurface(
                    ioSurface,
                    ioWidth,
                    ioHeight,
                    ioFlags,
                    ioReleaseCallback,
                    ioReleaseContext);
                if (!imported)
                {
                    InvokeReleaseCallback(ioReleaseCallback, ioReleaseContext);
                }

                return;
            }

            if (readIndex >= 0)
            {
                try
                {
                    if (readPtr != null && readBytes > 0)
                    {
                        var span = new ReadOnlySpan<byte>(readPtr, readBytes);
                        _ = context.TryUploadRgba8(span, readWidth, readHeight, readStride, readFlags);
                    }
                }
                finally
                {
                    lock (_slotLock)
                    {
                        _readingIndex = -1;
                        if (_freePending && _writingIndex == -1)
                        {
                            FreeAllSlabsLocked();
                        }
                    }
                }
            }
        }

        public void DisposeSlot()
        {
            nint pendingCallback = 0;
            nint pendingContext = 0;
            IGpuViewportInvalidationHost? host;
            GpuViewportHandle liveHandle;
            ulong disposeGen;

            lock (_slotLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                disposeGen = ++_contentGeneration;
                if (_pendingIoSurface != 0)
                {
                    pendingCallback = _pendingIoReleaseCallback;
                    pendingContext = _pendingIoReleaseContext;
                    _pendingIoSurface = 0;
                    _pendingIoReleaseCallback = 0;
                    _pendingIoReleaseContext = 0;
                }

                _publishedIndex = -1;
                _hasUnconsumedRgba = false;
                host = _invalidationHost;
                liveHandle = _lastHandle;
                _lastHandle = GpuViewportHandle.None;
                _invalidationHost = null;

                if (_writingIndex == -1 && _readingIndex == -1)
                {
                    FreeAllSlabsLocked();
                }
                else
                {
                    _freePending = true;
                }
            }

            if (pendingCallback != 0)
            {
                InvokeReleaseCallback(pendingCallback, pendingContext);
            }

            if (host is not null && liveHandle.IsValid)
            {
                _owner.PostClearExternalBacking(this, host, liveHandle, disposeGen);
                host.RequestRedraw(Viewport);
            }
        }

        private int PickFreeWriteSlabLocked()
        {
            for (int i = 0; i < 3; i++)
            {
                if (i != _publishedIndex && i != _readingIndex)
                {
                    return i;
                }
            }

            return 0;
        }

        private void FreeAllSlabsLocked()
        {
            _freePending = false;
            long freedTotal = 0;
            for (int i = 0; i < 3; i++)
            {
                if (_slabs[i].Pointer != null)
                {
                    NativeMemory.Free(_slabs[i].Pointer);
                    freedTotal += (long)_slabs[i].CapacityBytes;
                    _slabs[i] = default;
                }
            }

            if (freedTotal > 0)
            {
                _owner.ReleaseStagingBytes(freedTotal);
            }
        }
    }

    private sealed class ExternalTextureViewport(TextureSlot slot, GpuViewportOptions options) : IGpuViewport
    {
        public GpuViewportOptions Options => options;

        public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) =>
            slot.AttachInvalidationHost(host);

        public void OnGpuDeviceLost() => slot.OnGpuDeviceLost();

        public void Render(ref GpuViewportRenderContext context) => slot.Render(ref context);
    }
}
