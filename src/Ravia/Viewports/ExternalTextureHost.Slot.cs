using System.Runtime.InteropServices;

namespace Ravia;

public sealed unsafe partial class ExternalTextureHost
{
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

        private nint _pendingAhb;
        private int _pendingAhbFenceFd = -1;
        private uint _pendingAhbWidth;
        private uint _pendingAhbHeight;
        private GpuViewportFlags _pendingAhbFlags;
        private nint _pendingAhbReleaseCallback;
        private nint _pendingAhbReleaseContext;
        private int _ahbFallbackLatched;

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

        public bool IsAndroidHardwareBufferFallbackActive => Volatile.Read(ref _ahbFallbackLatched) != 0;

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
            nint supersededIoCallback = 0;
            nint supersededIoContext = 0;
            int supersededAhbFd = -1;
            nint supersededAhbCallback = 0;
            nint supersededAhbContext = 0;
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
                    TakePendingNativeLocked(
                        out supersededIoCallback,
                        out supersededIoContext,
                        out supersededAhbFd,
                        out supersededAhbCallback,
                        out supersededAhbContext);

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

            RetireSuperseded(supersededIoCallback, supersededIoContext, supersededAhbFd, supersededAhbCallback, supersededAhbContext);
            host?.RequestRedraw(Viewport);
            return true;
        }

        public bool PublishAndroidHardwareBuffer(
            nint hardwareBufferPtr,
            int fenceFd,
            uint width,
            uint height,
            GpuViewportFlags flags,
            nint releaseCallback,
            nint releaseContext)
        {
            nint supersededIoCallback = 0;
            nint supersededIoContext = 0;
            int supersededAhbFd = -1;
            nint supersededAhbCallback = 0;
            nint supersededAhbContext = 0;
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
                    TakePendingNativeLocked(
                        out supersededIoCallback,
                        out supersededIoContext,
                        out supersededAhbFd,
                        out supersededAhbCallback,
                        out supersededAhbContext);

                    _pendingAhb = hardwareBufferPtr;
                    _pendingAhbFenceFd = fenceFd;
                    _pendingAhbWidth = width;
                    _pendingAhbHeight = height;
                    _pendingAhbFlags = flags;
                    _pendingAhbReleaseCallback = releaseCallback;
                    _pendingAhbReleaseContext = releaseContext;
                    _hasUnconsumedRgba = false;
                    _hasClearPending = false;
                    _contentGeneration++;
                    host = _invalidationHost;
                }
            }

            if (rejected)
            {
                _owner.CloseFenceFd(fenceFd);
                InvokeReleaseCallback(releaseCallback, releaseContext);
                return false;
            }

            RetireSuperseded(supersededIoCallback, supersededIoContext, supersededAhbFd, supersededAhbCallback, supersededAhbContext);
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

                nint supersededIoCallback = 0;
                nint supersededIoContext = 0;
                int supersededAhbFd = -1;
                nint supersededAhbCallback = 0;
                nint supersededAhbContext = 0;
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

                        TakePendingNativeLocked(
                            out supersededIoCallback,
                            out supersededIoContext,
                            out supersededAhbFd,
                            out supersededAhbCallback,
                            out supersededAhbContext);

                        host = _invalidationHost;
                        published = true;
                    }
                }

                RetireSuperseded(supersededIoCallback, supersededIoContext, supersededAhbFd, supersededAhbCallback, supersededAhbContext);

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
            nint pendingIoCallback;
            nint pendingIoContext;
            int pendingAhbFd;
            nint pendingAhbCallback;
            nint pendingAhbContext;
            IGpuViewportInvalidationHost? host;
            GpuViewportHandle liveHandle;
            ulong clearGen;

            lock (_slotLock)
            {
                TakePendingNativeLocked(
                    out pendingIoCallback,
                    out pendingIoContext,
                    out pendingAhbFd,
                    out pendingAhbCallback,
                    out pendingAhbContext);

                _publishedIndex = -1;
                _hasUnconsumedRgba = false;
                _hasClearPending = true;
                Volatile.Write(ref _ahbFallbackLatched, 0);
                clearGen = ++_contentGeneration;
                host = _invalidationHost;
                liveHandle = _lastHandle;
            }

            RetireSuperseded(pendingIoCallback, pendingIoContext, pendingAhbFd, pendingAhbCallback, pendingAhbContext);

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

            nint ahbPtr = 0;
            int ahbFenceFd = -1;
            uint ahbWidth = 0;
            uint ahbHeight = 0;
            GpuViewportFlags ahbFlags = GpuViewportFlags.None;
            nint ahbReleaseCallback = 0;
            nint ahbReleaseContext = 0;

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
                else if (_pendingAhb != 0)
                {
                    ahbPtr = _pendingAhb;
                    ahbFenceFd = _pendingAhbFenceFd;
                    ahbWidth = _pendingAhbWidth;
                    ahbHeight = _pendingAhbHeight;
                    ahbFlags = _pendingAhbFlags;
                    ahbReleaseCallback = _pendingAhbReleaseCallback;
                    ahbReleaseContext = _pendingAhbReleaseContext;
                    _pendingAhb = 0;
                    _pendingAhbFenceFd = -1;
                    _pendingAhbReleaseCallback = 0;
                    _pendingAhbReleaseContext = 0;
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
                bool imported = false;
                try
                {
                    imported = context.TryImportAppleIoSurface(
                        ioSurface,
                        ioWidth,
                        ioHeight,
                        ioFlags,
                        ioReleaseCallback,
                        ioReleaseContext);
                }
                finally
                {
                    if (!imported)
                    {
                        InvokeReleaseCallback(ioReleaseCallback, ioReleaseContext);
                    }
                }

                return;
            }

            if (ahbPtr != 0)
            {
                bool imported = false;
                bool budgetExceeded = false;
                try
                {
                    imported = context.TryImportAndroidHardwareBuffer(
                        ahbPtr,
                        ahbFenceFd,
                        ahbWidth,
                        ahbHeight,
                        ahbFlags,
                        ahbReleaseCallback,
                        ahbReleaseContext,
                        out budgetExceeded);
                }
                finally
                {
                    if (!imported)
                    {
                        if (!budgetExceeded)
                        {
                            Volatile.Write(ref _ahbFallbackLatched, 1);
                        }

                        _owner.CloseFenceFd(ahbFenceFd);
                        InvokeReleaseCallback(ahbReleaseCallback, ahbReleaseContext);
                    }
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
            nint pendingIoCallback;
            nint pendingIoContext;
            int pendingAhbFd;
            nint pendingAhbCallback;
            nint pendingAhbContext;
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
                TakePendingNativeLocked(
                    out pendingIoCallback,
                    out pendingIoContext,
                    out pendingAhbFd,
                    out pendingAhbCallback,
                    out pendingAhbContext);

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

            RetireSuperseded(pendingIoCallback, pendingIoContext, pendingAhbFd, pendingAhbCallback, pendingAhbContext);

            if (host is not null && liveHandle.IsValid)
            {
                _owner.PostClearExternalBacking(this, host, liveHandle, disposeGen);
                host.RequestRedraw(Viewport);
            }
        }

        private void TakePendingNativeLocked(
            out nint ioCallback,
            out nint ioContext,
            out int ahbFd,
            out nint ahbCallback,
            out nint ahbContext)
        {
            if (_pendingIoSurface != 0)
            {
                ioCallback = _pendingIoReleaseCallback;
                ioContext = _pendingIoReleaseContext;
                _pendingIoSurface = 0;
                _pendingIoReleaseCallback = 0;
                _pendingIoReleaseContext = 0;
            }
            else
            {
                ioCallback = 0;
                ioContext = 0;
            }

            if (_pendingAhb != 0)
            {
                ahbFd = _pendingAhbFenceFd;
                ahbCallback = _pendingAhbReleaseCallback;
                ahbContext = _pendingAhbReleaseContext;
                _pendingAhb = 0;
                _pendingAhbFenceFd = -1;
                _pendingAhbReleaseCallback = 0;
                _pendingAhbReleaseContext = 0;
            }
            else
            {
                ahbFd = -1;
                ahbCallback = 0;
                ahbContext = 0;
            }
        }

        private void RetireSuperseded(
            nint ioCallback,
            nint ioContext,
            int ahbFd,
            nint ahbCallback,
            nint ahbContext)
        {
            if (ioCallback != 0)
            {
                InvokeReleaseCallback(ioCallback, ioContext);
            }

            if (ahbFd >= 0)
            {
                _owner.CloseFenceFd(ahbFd);
            }

            if (ahbCallback != 0)
            {
                InvokeReleaseCallback(ahbCallback, ahbContext);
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
