namespace Ravia.WebGpu;

public sealed partial class RaviaWebGpuHost
{
    /// <summary>True while the browser document is hidden (<c>document.visibilityState === 'hidden'</c>).</summary>
    public bool IsPageHidden => _isHidden;

    /// <summary>True while the WebGPU <c>GPUDevice</c> is lost and awaiting recovery.</summary>
    public bool IsDeviceLost => _isDeviceLost;

    /// <summary>Cumulative number of <c>GPUDevice.lost</c> events observed by this host.</summary>
    public int DeviceLostCount => _deviceLostCount;

    /// <summary>Cumulative number of successful <c>GPUDevice</c> restorations observed by this host.</summary>
    public int DeviceRestoredCount => _deviceRestoredCount;

    /// <summary>Returns a zero-allocation snapshot of 2D <c>&lt;Canvas&gt;</c> surface cache residency, hits, and evictions.</summary>
    public WebGpuCanvasSurfaceMetrics GetCanvasSurfaceMetrics() => _canvasSurfaceCache.GetMetrics();

    /// <summary>
    /// Handles a WebGPU <c>GPUDevice.lost</c> notification: halts demand rendering, clears all glyph,
    /// 2D canvas, and resident image caches cleanly (preventing stale texture or raw-ID eviction races),
    /// notifies mounted viewports, and cancels pending gesture timers.
    /// </summary>
    public void NotifyDeviceLost(string? reason = null)
    {
        _ = reason;
        if (_disposed)
        {
            return;
        }

        _isDeviceLost = true;
        _deviceLostCount++;

        _glyphCache.Clear();
        _canvasSurfaceCache.Clear();
        _backend.PurgeFxResources(aggressive: true);
        _viewportBackend.NotifyDeviceLost();
        _ = _imageTable.InvalidateAllResidentTextures();
        _ = _images.DrainEvictionsOnUiThread(_componentHost);
        _componentHost.NotifyGpuDeviceLost();

        SyncImeOverlay();
        SyncGestureTimerSchedule();
    }

    /// <summary>
    /// Handles successful WebGPU <c>GPUDevice</c> recreation after loss: clears lost state, marks root
    /// dirty for clean on-demand glyph/image/canvas rehydration, and wakes the render loop if visible.
    /// </summary>
    public void NotifyDeviceRestored()
    {
        if (_disposed)
        {
            return;
        }

        _isDeviceLost = false;
        _deviceRestoredCount++;
        _ = SyncEffectiveCapabilities();
        _forceRelayout = true;
        if (_componentHost.RootId.IsValid)
        {
            _componentHost.MarkComponentDirty(_componentHost.RootId);
        }

        SyncImeOverlay();
        SyncGestureTimerSchedule();
        if (!_isHidden)
        {
            NotifyWakeup();
        }
    }

    /// <summary>
    /// Handles browser <c>document.visibilitychange</c> transitions:
    /// hiding pauses rAF (<c>NeedsFrame == false</c>), resigns key focus, hides the IME proxy,
    /// delivers <see cref="AppLifecycleState.Background"/>, purges 2D canvas + evictable image VRAM,
    /// and cancels gesture timers; becoming visible delivers <see cref="AppLifecycleState.Active"/>
    /// and schedules clean demand-driven rehydration.
    /// </summary>
    public void NotifyVisibilityChanged(bool isVisible)
    {
        if (_disposed || _isHidden == !isVisible)
        {
            return;
        }

        if (!isVisible)
        {
            _isHidden = true;
            _ = _interaction.HandleWindowResignKey(_componentHost);
            SetCursorIfChanged(CursorStyle.Default);
            SyncImeOverlay();
            _componentHost.NotifyLifecycleChanged(AppLifecycleState.Background);
            _backend.PurgeFxResources(aggressive: true);
            _componentHost.PurgeGpuViewports(aggressive: true);
            _canvasSurfaceCache.PurgeAll();
            _images.TrimGpuCache(aggressive: true);
            _ = _images.DrainEvictionsOnUiThread(_componentHost);
            SyncGestureTimerSchedule();
        }
        else
        {
            _isHidden = false;
            _componentHost.NotifyLifecycleChanged(AppLifecycleState.Active);
            _forceRelayout = true;
            if (_componentHost.RootId.IsValid)
            {
                _componentHost.MarkComponentDirty(_componentHost.RootId);
            }

            SyncImeOverlay();
            SyncGestureTimerSchedule();
            if (!_isDeviceLost)
            {
                NotifyWakeup();
            }
        }
    }

    private void OnTrimImageGpuCache(bool aggressive)
    {
        if (_disposed)
        {
            return;
        }

        if (aggressive)
        {
            _ = _imageTable.InvalidateAllResidentTextures();
        }
        else
        {
            _backend.PurgeEvictableImages(aggressive: false);
        }
    }
}
