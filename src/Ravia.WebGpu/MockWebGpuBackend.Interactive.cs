namespace Ravia.WebGpu;

public sealed partial class MockWebGpuBackend
{
    private struct MockCanvasSurfaceRecord
    {
        public bool Active;
        public uint SurfaceTextureId;
        public uint Width;
        public uint Height;
        public long VramBytes;
        public uint LastFrame;
        public byte[]? EncodedBytes;
        public int EncodedLength;
    }

    private MockCanvasSurfaceRecord[] _canvasSurfaces = new MockCanvasSurfaceRecord[32];
    private int _activeCanvasSurfaceCount;
    private long _canvasSurfaceVramBytes;
    private int _canvasRasterizationCount;
    private int _canvasSurfacePurgeCount;
    private byte[] _lastCanvasEncodedBytes = new byte[4096];
    private int _lastCanvasEncodedLength;
    private uint _lastCanvasSurfaceId;

    private CursorStyle _currentCursor = CursorStyle.Default;
    private int _setCursorCallCount;

    private WebGpuImeOverlayState _lastImeOverlay;
    private int _syncImeOverlayCallCount;
    private int _discardImeCallCount;

    private float _lastScheduledGestureTimerDelay = -1f;
    private int _scheduleGestureTimerCallCount;

    private int _purgeEvictableImagesCallCount;

    private Action<string>? _onDeviceLost;
    private Action? _onDeviceRestored;
    private Action<bool>? _onVisibilityChanged;

    /// <summary>Current number of resident mock 2D <c>&lt;Canvas&gt;</c> standalone surfaces.</summary>
    public int ActiveCanvasSurfaceCount => _activeCanvasSurfaceCount;

    /// <summary>Current mock 2D <c>&lt;Canvas&gt;</c> VRAM bytes resident.</summary>
    public long CanvasSurfaceVramBytes => _canvasSurfaceVramBytes;

    /// <summary>Total number of <see cref="TryRasterizeCanvas2D"/> calls executed.</summary>
    public int CanvasSurfaceRasterizationCount => _canvasRasterizationCount;

    /// <summary>Total number of <see cref="PurgeCanvasSurfaces"/> calls executed.</summary>
    public int CanvasSurfacePurgeCount => _canvasSurfacePurgeCount;

    /// <summary>Most recently rasterized 2D <c>&lt;Canvas&gt;</c> surface texture ID.</summary>
    public uint LastCanvasSurfaceTextureId => _lastCanvasSurfaceId;

    /// <summary>Read-only span over the most recently received binary 2D <c>&lt;Canvas&gt;</c> command stream.</summary>
    public ReadOnlySpan<byte> LastCanvasEncodedCommandBytes => _lastCanvasEncodedBytes.AsSpan(0, _lastCanvasEncodedLength);

    /// <summary>Most recently set CSS cursor style.</summary>
    public CursorStyle CurrentCursor => _currentCursor;

    /// <summary>Total number of <see cref="SetCursor"/> calls received (verifies transition-only sync).</summary>
    public int SetCursorCallCount => _setCursorCallCount;

    /// <summary>Most recently synchronized hidden browser IME overlay snapshot.</summary>
    public WebGpuImeOverlayState LastImeOverlay => _lastImeOverlay;

    /// <summary>Total number of <see cref="SyncImeOverlay"/> calls received.</summary>
    public int SyncImeOverlayCallCount => _syncImeOverlayCallCount;

    /// <summary>Total number of <see cref="DiscardImeComposition"/> calls received.</summary>
    public int DiscardImeCallCount => _discardImeCallCount;

    /// <summary>Most recently scheduled demand gesture timer delay in seconds (<c>&lt; 0</c> = cancelled / idle).</summary>
    public float LastScheduledGestureTimerDelay => _lastScheduledGestureTimerDelay;

    /// <summary>Total number of <see cref="ScheduleGestureTimer"/> calls received.</summary>
    public int ScheduleGestureTimerCallCount => _scheduleGestureTimerCallCount;

    /// <summary>Total number of <see cref="PurgeEvictableImages"/> calls received.</summary>
    public int PurgeEvictableImagesCallCount => _purgeEvictableImagesCallCount;

    /// <summary>Returns <c>true</c> if <paramref name="surfaceTextureId"/> is currently resident in the mock canvas cache.</summary>
    public bool HasResidentCanvasSurface(uint surfaceTextureId)
    {
        for (int i = 0; i < _canvasSurfaces.Length; i++)
        {
            if (_canvasSurfaces[i].Active && _canvasSurfaces[i].SurfaceTextureId == surfaceTextureId)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns the most recently rasterized binary command stream for <paramref name="surfaceTextureId"/>.</summary>
    public bool TryGetCanvasSurfaceEncodedBytes(uint surfaceTextureId, out ReadOnlySpan<byte> bytes)
    {
        for (int i = 0; i < _canvasSurfaces.Length; i++)
        {
            if (_canvasSurfaces[i].Active &&
                _canvasSurfaces[i].SurfaceTextureId == surfaceTextureId &&
                _canvasSurfaces[i].EncodedBytes is { } buf)
            {
                bytes = buf.AsSpan(0, _canvasSurfaces[i].EncodedLength);
                return true;
            }
        }

        bytes = default;
        return false;
    }

    /// <inheritdoc />
    public bool TryRasterizeCanvas2D(
        uint surfaceTextureId,
        uint physWidth,
        uint physHeight,
        float dpiScale,
        ReadOnlySpan<byte> encodedCommands,
        uint currentFrame,
        out WebGpuImageUploadResult result)
    {
        _ = dpiScale;
        result = default;
        if (_disposed || surfaceTextureId == 0 || physWidth == 0 || physHeight == 0 || encodedCommands.IsEmpty)
        {
            return false;
        }

        if (_lastCanvasEncodedBytes.Length < encodedCommands.Length)
        {
            int next = _lastCanvasEncodedBytes.Length * 2;
            while (next < encodedCommands.Length)
            {
                next *= 2;
            }

            Array.Resize(ref _lastCanvasEncodedBytes, next);
        }

        encodedCommands.CopyTo(_lastCanvasEncodedBytes);
        _lastCanvasEncodedLength = encodedCommands.Length;
        _lastCanvasSurfaceId = surfaceTextureId;

        uint w = Math.Clamp(physWidth, 1u, 4096u);
        uint h = Math.Clamp(physHeight, 1u, 4096u);
        long bytes = (long)w * h * 4L;

        int existingIdx = -1;
        int freeIdx = -1;
        for (int i = 0; i < _canvasSurfaces.Length; i++)
        {
            if (_canvasSurfaces[i].Active && _canvasSurfaces[i].SurfaceTextureId == surfaceTextureId)
            {
                existingIdx = i;
                break;
            }

            if (freeIdx < 0 && !_canvasSurfaces[i].Active)
            {
                freeIdx = i;
            }
        }

        int slotIdx;
        if (existingIdx >= 0)
        {
            slotIdx = existingIdx;
            _canvasSurfaceVramBytes = Math.Max(0L, _canvasSurfaceVramBytes - _canvasSurfaces[existingIdx].VramBytes) + bytes;
            _canvasSurfaces[existingIdx].Width = w;
            _canvasSurfaces[existingIdx].Height = h;
            _canvasSurfaces[existingIdx].VramBytes = bytes;
            _canvasSurfaces[existingIdx].LastFrame = currentFrame;
        }
        else
        {
            if (freeIdx < 0)
            {
                freeIdx = _canvasSurfaces.Length;
                Array.Resize(ref _canvasSurfaces, _canvasSurfaces.Length * 2);
            }

            slotIdx = freeIdx;
            _canvasSurfaces[freeIdx] = new MockCanvasSurfaceRecord
            {
                Active = true,
                SurfaceTextureId = surfaceTextureId,
                Width = w,
                Height = h,
                VramBytes = bytes,
                LastFrame = currentFrame,
            };
            _activeCanvasSurfaceCount++;
            _canvasSurfaceVramBytes += bytes;
        }

        if (_canvasSurfaces[slotIdx].EncodedBytes is null || _canvasSurfaces[slotIdx].EncodedBytes!.Length < encodedCommands.Length)
        {
            _canvasSurfaces[slotIdx].EncodedBytes = new byte[Math.Max(encodedCommands.Length, 256)];
        }

        encodedCommands.CopyTo(_canvasSurfaces[slotIdx].EncodedBytes);
        _canvasSurfaces[slotIdx].EncodedLength = encodedCommands.Length;

        _canvasRasterizationCount++;
        result = new WebGpuImageUploadResult
        {
            Tier = (uint)WebGpuImageTier.Standalone,
            TexX = 0,
            TexY = 0,
            TexW = (ushort)w,
            TexH = (ushort)h,
            U0 = 0f,
            V0 = 0f,
            U1 = 1f,
            V1 = 1f,
            AtlasDimPx = (w & 0xFFFFu) | ((h & 0xFFFFu) << 16),
        };
        return true;
    }

    /// <inheritdoc />
    public void ReleaseCanvasSurface(uint surfaceTextureId)
    {
        for (int i = 0; i < _canvasSurfaces.Length; i++)
        {
            if (_canvasSurfaces[i].Active && _canvasSurfaces[i].SurfaceTextureId == surfaceTextureId)
            {
                _activeCanvasSurfaceCount = Math.Max(0, _activeCanvasSurfaceCount - 1);
                _canvasSurfaceVramBytes = Math.Max(0L, _canvasSurfaceVramBytes - _canvasSurfaces[i].VramBytes);
                _canvasSurfaces[i] = default;
                return;
            }
        }
    }

    /// <inheritdoc />
    public void PurgeCanvasSurfaces()
    {
        Array.Clear(_canvasSurfaces);
        _activeCanvasSurfaceCount = 0;
        _canvasSurfaceVramBytes = 0L;
        _canvasSurfacePurgeCount++;
    }

    /// <inheritdoc />
    public void SetCursor(CursorStyle cursor)
    {
        _currentCursor = cursor;
        _setCursorCallCount++;
    }

    /// <inheritdoc />
    public void SyncImeOverlay(in WebGpuImeOverlayState state)
    {
        _lastImeOverlay = state;
        _syncImeOverlayCallCount++;
    }

    /// <inheritdoc />
    public void DiscardImeComposition() => _discardImeCallCount++;

    /// <inheritdoc />
    public void ScheduleGestureTimer(float delaySeconds)
    {
        _lastScheduledGestureTimerDelay = delaySeconds;
        _scheduleGestureTimerCallCount++;
    }

    /// <inheritdoc />
    public void PurgeEvictableImages(bool aggressive)
    {
        _purgeEvictableImagesCallCount++;
        if (aggressive)
        {
            Array.Clear(_images);
            _shelfImageCount = 0;
            _standaloneImageCount = 0;
            _standaloneVramBytes = 0L;
            _imageShelf = new ShelfPacker(_atlasOptions.ImageShelfDimension, _atlasOptions.ImageShelfDimension);
            _evictedCount = 0;
            _pendingAsyncDecodes.Clear();
            _asyncImageGenerations.Clear();
            return;
        }

        for (int i = 0; i < _images.Length; i++)
        {
            if (_images[i].Active &&
                _images[i].Tier is WebGpuImageTier.Standalone or WebGpuImageTier.PremultipliedStandalone &&
                _images[i].LastFrame != _activeFrame)
            {
                uint evictedId = _images[i].ImageId;
                _standaloneImageCount = Math.Max(0, _standaloneImageCount - 1);
                _standaloneVramBytes = Math.Max(0L, _standaloneVramBytes - _images[i].VramBytes);
                _images[i] = default;
                PushEvictedId(evictedId);
            }
        }
    }

    /// <inheritdoc />
    public void SetLifecycleCallbacks(
        Action<string>? onDeviceLost,
        Action? onDeviceRestored,
        Action<bool>? onVisibilityChanged)
    {
        _onDeviceLost = onDeviceLost;
        _onDeviceRestored = onDeviceRestored;
        _onVisibilityChanged = onVisibilityChanged;
    }

    /// <summary>Simulates a browser <c>GPUDevice.lost</c> event for deterministic recovery testing.</summary>
    public void SimulateDeviceLost(string reason = "unknown")
    {
        _glyphShelf = new ShelfPacker(_atlasOptions.EffectiveInitialGlyphDim, _atlasOptions.MaxGlyphAtlasDimension);
        _emojiShelf = new ShelfPacker(_atlasOptions.EffectiveInitialEmojiDim, _atlasOptions.MaxColorEmojiAtlasDimension);
        PurgeEvictableImages(aggressive: true);
        PurgeCanvasSurfaces();
        _onDeviceLost?.Invoke(reason);
    }

    /// <summary>Simulates successful <c>GPUDevice</c> recreation after a <see cref="SimulateDeviceLost"/> event.</summary>
    public void SimulateDeviceRestored() => _onDeviceRestored?.Invoke();

    /// <summary>Simulates a browser <c>document.visibilitychange</c> event (<c>false</c> = hidden, <c>true</c> = visible).</summary>
    public void SimulateVisibilityChanged(bool isVisible) => _onVisibilityChanged?.Invoke(isVisible);

    private void DisposeInteractiveState()
    {
        Array.Clear(_canvasSurfaces);
        _activeCanvasSurfaceCount = 0;
        _canvasSurfaceVramBytes = 0L;
        _lastCanvasEncodedLength = 0;
        _onDeviceLost = null;
        _onDeviceRestored = null;
        _onVisibilityChanged = null;
    }
}
