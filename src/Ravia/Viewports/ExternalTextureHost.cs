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
/// frames, Android <c>AHardwareBuffer*</c> frames, or cross-platform <c>RGBA8</c> pixel frames from any
/// thread with 0 B steady-state GC and 0.0% idle CPU when inactive.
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
    /// Publishes an Android <c>AHardwareBuffer*</c> frame (plus optional POSIX <c>SYNC_FD</c>
    /// <paramref name="fenceFd"/>, <c>-1</c> if none) from any thread for GPU-only Vulkan import on the
    /// next demand-driven frame. Overwritten, rejected, or failed imports deterministically close
    /// <paramref name="fenceFd"/> (on Android) and invoke <paramref name="releaseCallback"/> once.
    /// </summary>
    unsafe bool PublishAndroidHardwareBuffer(
        ExternalTextureId id,
        nint hardwareBufferPtr,
        uint width,
        uint height,
        int fenceFd = -1,
        GpuViewportFlags flags = GpuViewportFlags.None,
        nint releaseCallback = 0,
        nint releaseContext = 0)
    {
        _ = id;
        _ = hardwareBufferPtr;
        _ = width;
        _ = height;
        _ = fenceFd;
        _ = flags;
        if (releaseCallback != 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, void>)releaseCallback)(releaseContext);
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> once a non-budget Android <c>AHardwareBuffer</c> import failure has latched
    /// on <paramref name="id"/>, signaling producers such as <c>AndroidExternalTextureSurface</c> to
    /// switch cleanly to <see cref="PublishRgba8"/>.
    /// </summary>
    bool IsAndroidHardwareBufferFallbackActive(ExternalTextureId id)
    {
        _ = id;
        return false;
    }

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
    /// Unregisters <paramref name="id"/>, deterministically retiring any unconsumed external frames,
    /// marshaling live GPU backing cleanup onto the UI thread, and freeing unmanaged staging slabs safely.
    /// </summary>
    bool UnregisterTexture(ExternalTextureId id);
}

/// <summary>
/// Thread-safe, triple-buffered <see cref="IExternalTextureHost"/> implementation over <c>&lt;GpuViewport&gt;</c>
/// with strict dimension and staging memory caps, UI-thread-only
/// <see cref="IGpuViewportInvalidationHost.ClearExternalBacking"/> marshaling, exception-safe
/// Apple <c>IOSurfaceRef</c> &amp; Android <c>AHardwareBuffer</c> retirement, and automatic
/// <c>OnGpuDeviceLost</c>/remount <c>RGBA8</c> replay.
/// </summary>
public sealed unsafe partial class ExternalTextureHost : IExternalTextureHost, IDisposable
{
    /// <summary>Default desktop unmanaged RGBA8 staging cap (<c>64 MiB</c>).</summary>
    public const ulong DefaultDesktopStagingBytes = 64UL * 1024 * 1024;

    /// <summary>Default mobile unmanaged RGBA8 staging cap (<c>32 MiB</c>).</summary>
    public const ulong DefaultMobileStagingBytes = 32UL * 1024 * 1024;

    /// <summary>Hard maximum physical width/height accepted by external texture publishes.</summary>
    public const uint MaxAllowedTextureDimension = 8192u;

    private readonly Lock _tableLock = new();
    private readonly Func<Action, bool>? _tryPostToUiThread;
    private readonly Action<int>? _closeFenceFd;
    private readonly ulong _maxStagingBytes;
    private SlotRecord[] _slots = new SlotRecord[8];
    private long _allocatedStagingBytes;
    private bool _disposed;

    private struct SlotRecord
    {
        public uint Generation;
        public TextureSlot? Slot;
    }

    /// <summary>
    /// Creates an <see cref="ExternalTextureHost"/> with an optional UI-thread poster, staging cap,
    /// and optional testable POSIX <c>fenceFd</c> closer seam.
    /// </summary>
    public ExternalTextureHost(
        Func<Action, bool>? tryPostToUiThread = null,
        ulong maxStagingBytes = DefaultDesktopStagingBytes,
        Action<int>? closeFenceFd = null)
    {
        _tryPostToUiThread = tryPostToUiThread;
        _maxStagingBytes = maxStagingBytes > 0 ? maxStagingBytes : DefaultDesktopStagingBytes;
        _closeFenceFd = closeFenceFd;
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
    public bool PublishAndroidHardwareBuffer(
        ExternalTextureId id,
        nint hardwareBufferPtr,
        uint width,
        uint height,
        int fenceFd = -1,
        GpuViewportFlags flags = GpuViewportFlags.None,
        nint releaseCallback = 0,
        nint releaseContext = 0)
    {
        if (hardwareBufferPtr == 0 ||
            width == 0 || height == 0 ||
            width > MaxAllowedTextureDimension || height > MaxAllowedTextureDimension)
        {
            CloseFenceFd(fenceFd);
            InvokeReleaseCallback(releaseCallback, releaseContext);
            return false;
        }

        TextureSlot? slot = ResolveSlot(id);
        if (slot is null)
        {
            CloseFenceFd(fenceFd);
            InvokeReleaseCallback(releaseCallback, releaseContext);
            return false;
        }

        return slot.PublishAndroidHardwareBuffer(
            hardwareBufferPtr,
            fenceFd,
            width,
            height,
            flags,
            releaseCallback,
            releaseContext);
    }

    /// <inheritdoc />
    public bool IsAndroidHardwareBufferFallbackActive(ExternalTextureId id)
    {
        TextureSlot? slot = ResolveSlot(id);
        return slot?.IsAndroidHardwareBufferFallbackActive ?? false;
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

    private void CloseFenceFd(int fd)
    {
        if (fd < 0)
        {
            return;
        }

        if (_closeFenceFd is not null)
        {
            _closeFenceFd(fd);
            return;
        }

        if (OperatingSystem.IsAndroid())
        {
            _ = PosixClose(fd);
        }
    }

    [LibraryImport("libc", EntryPoint = "close")]
    private static partial int PosixClose(int fd);

    private static void InvokeReleaseCallback(nint releaseCallback, nint releaseContext)
    {
        if (releaseCallback != 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, void>)releaseCallback)(releaseContext);
        }
    }
}
