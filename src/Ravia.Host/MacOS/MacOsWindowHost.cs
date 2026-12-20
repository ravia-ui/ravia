using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host.MacOS;

/// <summary>
/// Per-window desktop host implementing <see cref="IRaviaWindow"/> with dedicated 1:1 GPU, image cache,
/// frame arena, swapchain, viewport, video, native-host, external-texture, and frame-loop ownership so
/// secondary windows never collide on <see cref="ImageCacheManager"/> or native <c>LayoutCache</c> state.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class MacOsWindowHost : IRaviaWindow, IDisposable
{
    private readonly MacOsWindowManager _manager;
    private readonly MacOsWindowBackend _backend;
    private readonly FrameArena _arena;
    private readonly RaviaGpuContext _gpuContext;
    private readonly MacOsWindowRendererSession _session;
    private readonly GpuViewportManager _viewportManager;
    private readonly VideoManager _videoManager;
    private readonly NativeHostManager _nativeHostManager;
    private readonly ImageCacheManager _imageManager;
    private readonly ExternalTextureHost _externalTextures;
    private readonly IRaviaScene _scene;
    private readonly FrameLoopController _controller;
    private readonly IWindowCloseGuard? _explicitCloseGuard;
    private readonly bool _closeOnUnhandledEscape;

    private string _title;
    private WindowConstraints _constraints;
    private bool _isClosed;
    private bool _forceTeardownChildren;
    private bool _closeGuardInFlight;
    private bool _wasAnimating;
    private long _lastAnimTicks;
    private long _lastResizeAnimTicks;
    private RenderCapabilities _requestedCapabilities = RenderCapabilities.AllGpu;
    private bool _updatingCapabilities;
    private int _disposedFlag;

    internal MacOsWindowHost(
        MacOsWindowManager manager,
        WindowId id,
        bool isMainWindow,
        WindowOptions options,
        IRaviaScene scene,
        IRaviaBridge sharedBridge,
        Func<IImageFetcher>? imageFetcherFactory,
        Func<IVideoPlayerFactory>? videoPlayerFactory,
        INativeHostBackend? customNativeHostBackend,
        ExternalTextureHost sharedExternalTextures,
        MacOsWindowBackend backend,
        RaviaGpuContext gpuContext,
        MacOsWindowRendererSession session)
    {
        _manager = manager;
        Id = id;
        IsMainWindow = isMainWindow;
        _title = options.Title;
        _constraints = options.Constraints;
        _explicitCloseGuard = options.CloseGuard;
        _closeOnUnhandledEscape = options.CloseOnUnhandledEscape;
        _scene = scene;

        _arena = new FrameArena();
        _gpuContext = gpuContext;
        _backend = backend;
        _session = session;
        _requestedCapabilities = _session.IsBuiltInCpu ? RenderCapabilities.None : RenderCapabilities.AllGpu;
        ViewportMetrics initialMetrics = _backend.CurrentMetrics;

        _viewportManager = _session.IsBuiltInCpu
            ? new GpuViewportManager(backend: null)
            : new GpuViewportManager(_session.GpuSurface);
        _externalTextures = sharedExternalTextures;
        _backend.AttachExternalTextureHost(_externalTextures);
        _videoManager = _session.IsBuiltInCpu
            ? new VideoManager(backend: null, playerFactory: null)
            : new VideoManager(_session.GpuSurface, videoPlayerFactory?.Invoke());
        _nativeHostManager = new NativeHostManager(customNativeHostBackend ?? _backend.NativeHostBackend);
        _imageManager = new ImageCacheManager(_gpuContext, remoteFetcherFactory: imageFetcherFactory);
        if (_session.IsBuiltInCpu)
        {
            _imageManager.SetTrimGpuCacheHandler(aggressive => _session.SoftwareRenderer?.TrimImageCache(_gpuContext, aggressive));
        }
        else
        {
            _imageManager.SetTrimGpuCacheHandler(aggressive => _session.GpuSurface?.TrimImageCache(_gpuContext, aggressive));
        }

        _scene.AttachBridge(sharedBridge);
        _scene.AttachPlatformServices(_gpuContext, clipboard: null, _imageManager);
        _scene.AttachViewportManager(_viewportManager);
        _scene.AttachVideoManager(_videoManager);
        _scene.AttachNativeHostManager(_nativeHostManager);
        _scene.AttachSystemMaterialProvider(_backend.SystemMaterialProvider);
        ComponentSceneFactory.MountDeferredRootIfPending(_scene);

        _controller = new FrameLoopController(_scene, _arena, _session.FrameRenderer, initialMetrics) { HostNativeHosts = _nativeHostManager };
        _controller.Recovery.Bind((_, _) => _backend.PostWakeup(), static () => { },
            () => !ShouldClose && _controller.SurfaceEligible);
        AccessibilityPreferences initialPrefs = _backend.CurrentAccessibilityPreferences;
        _ = _controller.UpdateAccessibilityPreferences(in initialPrefs, renderIfDirty: false);
        _controller.SetWindowMaterialTransparentBackdropRequested(!_session.IsBuiltInCpu && _backend.IsWindowMaterialActive);
        SyncEffectiveRenderCapabilities();
        _controller.SetRenderCapabilitiesChangedHandler(OnControllerRenderCapabilitiesChanged);

        _controller.IsolationChanged += _backend.ResetPointerButtons;
        _backend.SetImeTarget(_controller);
        _backend.SetAccessibilityTarget(_controller);
        _controller.SetDiscardImeHandler(_backend.DiscardImeMarkedText);
        _controller.SetCursorChangedHandler(_backend.SetCursor);
        if (customNativeHostBackend is null) { _backend.AttachNativeOverlayController(_controller); }
        _backend.SetAccessibilityPreferencesCallback(prefs => _ = _controller.UpdateAccessibilityPreferences(in prefs));
        _backend.SetSystemMaterialAvailabilityChangedCallback(OnBackendSystemMaterialAvailabilityChanged);
        _backend.SetEdrHeadroomChangedCallback(OnBackendEdrHeadroomChanged);
        _backend.SetFileDropCallback(evt => FileDropped?.Invoke(evt));
        _backend.SetWindowLifecycleCallbacks(
            onCloseRequested: RequestGuardedCloseFromUser,
            onStateChanged: next =>
            {
                _controller.SetSurfaceHidden(next == WindowState.Minimized);
                StateChanged?.Invoke(next);
            },
            onBecameKey: () => _manager.NotifyWindowBecameKey(this),
            onPointerCancel: () => _ = _controller.HandlePointerCancel(),
            onExpose: OnBackendExpose);
        _controller.SetSurfaceHidden(_backend.WindowState == WindowState.Minimized);
        _backend.SetQuitAndHitTestCallbacks(
            onQuitRequested: _manager.RequestGuardedQuitFromUser,
            isInteractiveHitTest: _controller.HasInteractiveHitAt);

        _lastResizeAnimTicks = Stopwatch.GetTimestamp();
        _lastAnimTicks = _lastResizeAnimTicks;
        WireInputCallbacks();
        _scene.AttachWakeup(_backend.PostWakeup);
    }

    internal MacOsWindowBackend Backend => _backend;
    internal FrameLoopController Controller => _controller;
    internal ExternalTextureHost ExternalTextures => _externalTextures;
    internal bool ShouldClose => _isClosed || _backend.ShouldClose;
    internal bool ForceTeardownChildren => _forceTeardownChildren;

    public WindowId Id { get; }
    public bool IsMainWindow { get; }
    public bool IsClosed => _isClosed;
    public string Title => _title;
    public WindowState State => _backend.WindowState;
    public WindowTitleBarStyle TitleBarStyle => _backend.TitleBarStyle;
    public float TitleBarInsetHeight => _backend.TitleBarInsetHeight;
    public WindowBounds LogicalBounds => _backend.LogicalBounds;
    public WindowConstraints Constraints => _constraints;
    public WindowMaterial Material => _backend.CurrentMaterial;
    public bool IsEdrEnabled => _backend.IsEdrEnabled;
    public float EdrHeadroom => _backend.CurrentEdrHeadroom;

    public event Action<FileDropEvent>? FileDropped;
    public event Action<WindowState>? StateChanged;
    public event Action? Closed;

    public void SetTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (_isClosed)
        {
            return;
        }

        _title = title;
        _backend.SetTitle(title);
    }

    public void SetPosition(float logicalX, float logicalY)
    {
        if (!_isClosed)
        {
            _backend.SetPosition(logicalX, logicalY);
        }
    }

    public void SetSize(float logicalWidth, float logicalHeight)
    {
        if (!_isClosed)
        {
            _backend.SetContentSize(logicalWidth, logicalHeight);
        }
    }

    public void SetConstraints(WindowConstraints constraints)
    {
        if (_isClosed)
        {
            return;
        }

        _constraints = constraints;
        _backend.SetConstraints(constraints);
    }

    public void Minimize()
    {
        if (!_isClosed)
        {
            _backend.Minimize();
        }
    }

    public void Maximize()
    {
        if (!_isClosed)
        {
            _backend.Maximize();
        }
    }

    public void Restore()
    {
        if (!_isClosed)
        {
            _backend.Restore();
        }
    }

    public void SetFullscreen(bool fullscreen)
    {
        if (!_isClosed)
        {
            _backend.SetFullscreen(fullscreen);
        }
    }

    public void Focus()
    {
        if (!_isClosed)
        {
            _backend.Focus();
        }
    }

    public void BeginDrag()
    {
        if (!_isClosed)
        {
            _backend.BeginDrag();
        }
    }

    public void SetMaterial(WindowMaterial material)
    {
        if (_isClosed || _session.IsBuiltInCpu)
        {
            return;
        }

        _backend.SetWindowMaterial(material);
        _controller.SetWindowMaterialTransparentBackdropRequested(_backend.IsWindowMaterialActive);
        _controller.MarkDirty();
        _manager.WakeEventLoop();
    }

    public ValueTask<bool> CloseAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        if (_isClosed)
        {
            return ValueTask.FromResult(true);
        }

        if (!force && IsMainWindow && _manager.ShutdownMode == WindowShutdownMode.OnMainWindowClose)
        {
            return _manager.CloseMainWindowGuardedAsync(this, cancellationToken);
        }

        if (force || CanCloseNowFastPath())
        {
            if (force && IsMainWindow && _manager.ShutdownMode == WindowShutdownMode.OnMainWindowClose)
            {
                _forceTeardownChildren = true;
            }

            MarkClosedForTeardown();
            return ValueTask.FromResult(true);
        }

        if (_closeGuardInFlight)
        {
            return ValueTask.FromResult(false);
        }

        IWindowCloseGuard? guard = ResolveCloseGuard();
        return guard is null ? ValueTask.FromResult(true) : EvaluateAsyncGuardAsync(guard, cancellationToken);
    }

    internal bool CanCloseNowFastPath()
    {
        if (_isClosed)
        {
            return true;
        }

        IWindowCloseGuard? guard = ResolveCloseGuard();
        return guard is null || guard.CanCloseNow();
    }

    internal ValueTask<bool> EvaluateCloseGuardOnlyAsync(CancellationToken cancellationToken)
    {
        if (_isClosed || CanCloseNowFastPath())
        {
            return ValueTask.FromResult(true);
        }

        if (_closeGuardInFlight)
        {
            return ValueTask.FromResult(false);
        }

        IWindowCloseGuard? guard = ResolveCloseGuard();
        return guard is null ? ValueTask.FromResult(true) : EvaluateGuardOnlyCoreAsync(guard, cancellationToken);
    }

    internal void RequestGuardedCloseFromUser()
    {
        if (_isClosed)
        {
            return;
        }

        ValueTask<bool> task = CloseAsync(force: false);
        if (!task.IsCompleted)
        {
            _ = AwaitCloseTaskAsync(task);
        }
    }

    internal bool TryRenderInitialFrame() => TryStepFrame(out _);

    internal long RecoverySnapshot { get; set; }

    internal bool PumpTick(long nowTicks, out bool renderSkipped, out double frameElapsedMs)
    {
        renderSkipped = false;
        frameElapsedMs = 0.0;
        _backend.DrainMainThreadActions();
        if (ShouldClose)
        {
            return false;
        }

        long ticket = RecoverySnapshot;
        RecoverySnapshot = 0;
        if (ticket != 0 && ticket == _controller.Recovery.Ticket && _controller.Recovery.DelayMilliseconds == 0)
        {
            renderSkipped = !TryStepFrame(out frameElapsedMs, ticket);
            return !renderSkipped;
        }

        if (_controller.HasActiveAnimations)
        {
            float dt = _wasAnimating
                ? (float)Stopwatch.GetElapsedTime(_lastAnimTicks, nowTicks).TotalSeconds
                : 1f / 120f;
            _lastAnimTicks = nowTicks;
            _wasAnimating = true;

            _ = _controller.TickAnimations(dt);
            _ = _controller.TickGestureTimers(dt);

            if (_controller.IsDirty)
            {
                renderSkipped = !TryStepFrame(out frameElapsedMs);
            }

            return true;
        }

        _wasAnimating = false;
        if (_controller.IsDirty)
        {
            renderSkipped = !TryStepFrame(out frameElapsedMs);
            return true;
        }

        return false;
    }

    internal void TickGestureTimersAfterWait(float waitedSeconds, long nowTicks)
    {
        if (ShouldClose)
        {
            return;
        }

        if (_controller.NextGestureTimerDelaySeconds >= 0f)
        {
            _ = _controller.TickGestureTimers(waitedSeconds);
        }

        if (_controller.HasActiveAnimations)
        {
            _lastAnimTicks = nowTicks;
            _wasAnimating = true;
        }

        if (_controller.IsDirty)
        {
            _ = TryStepFrame(out _);
        }
    }

    internal void MarkClosedForTeardown()
    {
        if (_isClosed)
        {
            return;
        }

        _isClosed = true;
        _backend.RequestClose();
        _manager.WakeEventLoop();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
        {
            return;
        }

        _isClosed = true;
        _controller.IsolationChanged -= _backend.ResetPointerButtons;
        _controller.SuspendRecovery();
        _controller.ReleaseDiagnosticsResources();
        _scene.UnmountScene();
        _scene.DetachWakeup();
        _backend.SetWindowLifecycleCallbacks(null, null, null, null, null);
        _backend.SetQuitAndHitTestCallbacks(null, null);
        _backend.SetFileDropCallback(null);
        _backend.SetAccessibilityPreferencesCallback(null);
        _backend.SetSystemMaterialAvailabilityChangedCallback(null);
        _backend.SetEdrHeadroomChangedCallback(null);
        _controller.SetRenderCapabilitiesChangedHandler(null);
        _backend.SetAccessibilityTarget(null);
        _backend.SetImeTarget(null);
        _scene.AttachSystemMaterialProvider(null);
        _scene.AttachNativeHostManager(null);
        _scene.AttachVideoManager(null);
        _scene.AttachViewportManager(null);
        _scene.AttachBridge(null);
        _backend.AttachExternalTextureHost(null);

        _imageManager.Dispose();
        _nativeHostManager.Dispose();
        _videoManager.Dispose();
        _viewportManager.Dispose();
        _session.Dispose();
        _backend.Dispose();
        _gpuContext.Dispose();
        _arena.Dispose();

        Closed?.Invoke();
    }

    private void SyncEffectiveRenderCapabilities()
    {
        if (_session.IsBuiltInCpu)
        {
            _requestedCapabilities = RenderCapabilities.None;
            _updatingCapabilities = true;
            try
            {
                _controller.SetWindowMaterialTransparentBackdropRequested(false);
                _ = _controller.SetRenderCapabilities(RenderCapabilities.None);
            }
            finally
            {
                _updatingCapabilities = false;
            }

            return;
        }

        RenderCapabilities effective = MacOsMaterialPolicy.ResolveEffectiveCapabilities(
            _requestedCapabilities,
            _backend.IsSystemMaterialSupported,
            _backend.IsEdrEnabled,
            _backend.CurrentEdrHeadroom);
        _updatingCapabilities = true;
        try
        {
            _ = _controller.SetRenderCapabilities(effective);
        }
        finally
        {
            _updatingCapabilities = false;
        }
    }

    private void OnControllerRenderCapabilitiesChanged(RenderCapabilities capabilities)
    {
        if (_updatingCapabilities || _isClosed)
        {
            return;
        }

        if (_session.IsBuiltInCpu)
        {
            _requestedCapabilities = RenderCapabilities.None;
            if (capabilities != RenderCapabilities.None)
            {
                _updatingCapabilities = true;
                try
                {
                    _controller.SetWindowMaterialTransparentBackdropRequested(false);
                    _ = _controller.SetRenderCapabilities(RenderCapabilities.None);
                }
                finally
                {
                    _updatingCapabilities = false;
                }
            }

            return;
        }

        _requestedCapabilities = capabilities;
        _updatingCapabilities = true;
        try
        {
            _backend.SetSystemMaterialCapabilityEnabled((capabilities & RenderCapabilities.SystemMaterial) != 0);
            _backend.SetEdrCapabilityEnabled((capabilities & RenderCapabilities.ExtendedDynamicRange) != 0);
            _controller.SetWindowMaterialTransparentBackdropRequested(_backend.IsWindowMaterialActive);
            RenderCapabilities effective = MacOsMaterialPolicy.ResolveEffectiveCapabilities(
                _requestedCapabilities,
                _backend.IsSystemMaterialSupported,
                _backend.IsEdrEnabled,
                _backend.CurrentEdrHeadroom);
            _ = _controller.SetRenderCapabilities(effective);
        }
        finally
        {
            _updatingCapabilities = false;
        }
    }

    private void OnBackendExpose()
    {
        if (_isClosed)
        {
            return;
        }

        if (_session.IsBuiltInCpu)
        {
            _session.CpuPresenter?.Invalidate();
            _controller.MarkDirty();
            _manager.WakeEventLoop();
        }
    }

    internal static ViewportMetrics ClampMetricsForCpuResize(ViewportMetrics metrics)
    {
        float dpi = float.IsFinite(metrics.DpiScale) && metrics.DpiScale > 0f ? metrics.DpiScale : 1f;
        uint w = Math.Clamp(metrics.PhysicalWidth, 1u, CpuPixelBufferBounds.MaxDimension);
        uint h = Math.Clamp(metrics.PhysicalHeight, 1u, CpuPixelBufferBounds.MaxDimension);
        if (CpuPixelBufferBounds.TryComputeBufferLength(w, h, out _, out _))
        {
            return w == metrics.PhysicalWidth && h == metrics.PhysicalHeight
                ? metrics
                : ViewportMetrics.FromLogical(w / dpi, h / dpi, dpi);
        }

        double maxPixels = CpuPixelBufferBounds.MaxBufferBytes / 4.0;
        double currentPixels = (double)w * h;
        double scale = Math.Sqrt(maxPixels / currentPixels);
        uint clampedW = Math.Clamp((uint)Math.Floor(w * scale), 1u, CpuPixelBufferBounds.MaxDimension);
        uint clampedH = Math.Clamp((uint)Math.Floor(h * scale), 1u, CpuPixelBufferBounds.MaxDimension);
        while (!CpuPixelBufferBounds.TryComputeBufferLength(clampedW, clampedH, out _, out _) &&
               (clampedW > 1u || clampedH > 1u))
        {
            if (clampedW >= clampedH && clampedW > 1u)
            {
                clampedW--;
            }
            else if (clampedH > 1u)
            {
                clampedH--;
            }
        }

        ViewportMetrics result = ViewportMetrics.FromLogical(clampedW / dpi, clampedH / dpi, dpi);
        while (!CpuPixelBufferBounds.TryComputeBufferLength(result.PhysicalWidth, result.PhysicalHeight, out _, out _) &&
               (clampedW > 1u || clampedH > 1u))
        {
            if (clampedW >= clampedH && clampedW > 1u)
            {
                clampedW--;
            }
            else if (clampedH > 1u)
            {
                clampedH--;
            }

            result = ViewportMetrics.FromLogical(clampedW / dpi, clampedH / dpi, dpi);
        }

        return result;
    }

    private void OnBackendSystemMaterialAvailabilityChanged()
    {
        if (_isClosed)
        {
            return;
        }

        _controller.SetWindowMaterialTransparentBackdropRequested(_backend.IsWindowMaterialActive);
        if (!_updatingCapabilities)
        {
            SyncEffectiveRenderCapabilities();
        }

        _controller.InvalidateSystemMaterialProvider();
        _manager.WakeEventLoop();
    }

    private void OnBackendEdrHeadroomChanged(float headroom)
    {
        _ = headroom;
        if (_isClosed || _updatingCapabilities)
        {
            return;
        }

        SyncEffectiveRenderCapabilities();
        _manager.WakeEventLoop();
    }

    private IWindowCloseGuard? ResolveCloseGuard() =>
        _explicitCloseGuard ?? _scene.TryGetRootCloseGuard();

    private async ValueTask<bool> EvaluateGuardOnlyCoreAsync(IWindowCloseGuard guard, CancellationToken cancellationToken)
    {
        _closeGuardInFlight = true;
        try
        {
            return await guard.CanCloseAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _closeGuardInFlight = false;
        }
    }

    private async ValueTask<bool> EvaluateAsyncGuardAsync(IWindowCloseGuard guard, CancellationToken cancellationToken)
    {
        _closeGuardInFlight = true;
        try
        {
            bool allow = await guard.CanCloseAsync(cancellationToken).ConfigureAwait(false);
            if (!allow || _isClosed)
            {
                return false;
            }

            MarkClosedForTeardown();
            return true;
        }
        finally
        {
            _closeGuardInFlight = false;
        }
    }

    private static async Task AwaitCloseTaskAsync(ValueTask<bool> task)
    {
        try
        {
            _ = await task.ConfigureAwait(false);
        }
        catch
        {
            // Keep window open if close guard throws.
        }
    }

    private bool TryStepFrame(out double elapsedMs, long ticket = 0)
    {
        long start = Stopwatch.GetTimestamp();
        try
        {
            using (_backend.EnterAutoreleasePool())
            {
                var step = ticket == 0 ? _controller.StepIfDirty() : _controller.StepScheduledFrame(ticket);
                if (step.Kind == FrameStepKind.SurfaceTimeout || (ticket != 0 && step.Kind == FrameStepKind.Idle))
                {
                    elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    return false;
                }
            }

            elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            return true;
        }
        catch (RaviaNativeException ex) when (ex.Status == RaviaStatus.RenderFailed)
        {
            elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            return false;
        }
    }

    private void WireInputCallbacks()
    {
        _backend.SetInteractiveCallbacks(
            onResize: metrics =>
            {
                long nowTicks = Stopwatch.GetTimestamp();
                if (_controller.HasActiveAnimations)
                {
                    float dt = Math.Clamp((float)Stopwatch.GetElapsedTime(_lastResizeAnimTicks, nowTicks).TotalSeconds, 0f, 0.05f);
                    _ = _controller.TickAnimations(dt);
                    if (dt > 0f)
                    {
                        _ = _controller.TickGestureTimers(dt);
                    }
                }

                _lastResizeAnimTicks = nowTicks;
                ViewportMetrics effectiveMetrics = _session.IsBuiltInCpu
                    ? ClampMetricsForCpuResize(metrics)
                    : metrics;
                try
                {
                    _ = _controller.HandleResize(effectiveMetrics);
                }
                catch (RaviaNativeException ex) when (_session.IsBuiltInCpu && ex.Status == RaviaStatus.BudgetExceeded)
                {
                    // Guard against producer/presenter desync on extreme CPU resize bursts.
                }
            },
            onKeyDown: (key, modifiers) =>
            {
                bool handled = _controller.HandleKeyDown(key, modifiers);
                if (!handled && _closeOnUnhandledEscape && key == KeyCode.Escape && modifiers == KeyModifiers.None)
                {
                    RequestGuardedCloseFromUser();
                    return true;
                }

                return handled;
            },
            onTextInput: utf8 => _ = _controller.HandleTextInput(utf8),
            onPointer: pointerEvent => _ = _controller.DispatchFilteredPointer(in pointerEvent),
            onWindowResignKey: () => _controller.HandleWindowResignKey());

        _backend.SetExtendedInputCallbacks(
            onPinch: pinchEvent => _ = _controller.HandlePinchEvent(in pinchEvent),
            onKeyUp: (key, modifiers) => _ = _controller.HandleKeyUp(key, modifiers),
            onModifiersChanged: modifiers => _ = _controller.HandleModifiersChanged(modifiers),
            onKeyDownWithRepeat: (key, modifiers, isRepeat) =>
            {
                bool handled = _controller.HandleKeyDown(key, modifiers, isRepeat);
                if (!handled && !isRepeat && _closeOnUnhandledEscape && key == KeyCode.Escape && modifiers == KeyModifiers.None)
                {
                    RequestGuardedCloseFromUser();
                    return true;
                }

                return handled;
            },
            hasMatchingShortcut: (key, modifiers, isRepeat) => _controller.HasMatchingShortcut(key, modifiers, isRepeat));
    }
}
