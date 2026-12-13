namespace Ravia;

public sealed partial class ImageCacheManager
{
    private readonly Lock _rawHandlesLock = new();
    private readonly HashSet<ImageHandle> _rawHandles = [];
    private int _rawHandleCount;

    /// <summary>Lock-free fast-path indicator for whether any raw RGBA8 handles are currently tracked (0 B GC).</summary>
    private bool HasRawImages => Volatile.Read(ref _rawHandleCount) > 0;

    /// <summary>Current number of live raw RGBA8 image handles staged through <see cref="TryStageRawRgba8"/>.</summary>
    public int RawImageCount => Volatile.Read(ref _rawHandleCount);

    /// <summary>
    /// UI-thread only: stages caller-supplied straight-alpha <c>RGBA8</c> pixels directly into the native image
    /// staging store and tracks the handle so <see cref="Dispose"/> releases any handle the caller did not explicitly
    /// free via <see cref="ReleaseRawImage"/>.
    /// </summary>
    /// <param name="rgba8">Straight-alpha RGBA8 pixel bytes (at least <c>width * height * 4</c> bytes).</param>
    /// <param name="width">Image width in pixels (must be &gt; 0).</param>
    /// <param name="height">Image height in pixels (must be &gt; 0).</param>
    /// <param name="handle">Staged generation-tagged handle on success; <see cref="ImageHandle.None"/> on failure.</param>
    /// <returns><c>true</c> when staged; otherwise <c>false</c>.</returns>
    public bool TryStageRawRgba8(ReadOnlySpan<byte> rgba8, uint width, uint height, out ImageHandle handle)
    {
        handle = ImageHandle.None;
        if (Volatile.Read(ref _disposed) || width == 0 || height == 0)
        {
            return false;
        }

        ulong expectedBytes = (ulong)width * height * 4UL;
        if (expectedBytes > (ulong)rgba8.Length)
        {
            return false;
        }

        if (!_decoder.TryStageRawRgba8OnUiThread(rgba8, width, height, out ImageHandle staged) || !staged.IsValid)
        {
            return false;
        }

        lock (_rawHandlesLock)
        {
            if (Volatile.Read(ref _disposed))
            {
                _decoder.ReleaseImage(staged);
                return false;
            }

            if (_rawHandles.Add(staged))
            {
                Volatile.Write(ref _rawHandleCount, _rawHandles.Count);
            }
        }

        handle = staged;
        return true;
    }

    /// <summary>
    /// UI-thread only: releases a handle previously staged through <see cref="TryStageRawRgba8"/>.
    /// Safe to call with <see cref="ImageHandle.None"/> or an already-released handle.
    /// </summary>
    /// <param name="handle">Handle to release.</param>
    public void ReleaseRawImage(ImageHandle handle)
    {
        if (!handle.IsValid)
        {
            return;
        }

        bool removed;
        lock (_rawHandlesLock)
        {
            removed = _rawHandles.Remove(handle);
            if (removed)
            {
                Volatile.Write(ref _rawHandleCount, _rawHandles.Count);
            }
        }

        if (removed)
        {
            _decoder.ReleaseImage(handle);
        }
    }

    private void OnRawImageHandleEvicted(ImageHandle handle)
    {
        if (!handle.IsValid)
        {
            return;
        }

        lock (_rawHandlesLock)
        {
            if (_rawHandles.Remove(handle))
            {
                Volatile.Write(ref _rawHandleCount, _rawHandles.Count);
            }
        }
    }

    private void DisposeRawImages()
    {
        ImageHandle[]? toRelease = null;
        lock (_rawHandlesLock)
        {
            if (_rawHandles.Count > 0)
            {
                toRelease = new ImageHandle[_rawHandles.Count];
                _rawHandles.CopyTo(toRelease);
                _rawHandles.Clear();
                Volatile.Write(ref _rawHandleCount, 0);
            }
        }

        if (toRelease is null)
        {
            return;
        }

        for (int i = 0; i < toRelease.Length; i++)
        {
            _decoder.ReleaseImage(toRelease[i]);
        }
    }
}
