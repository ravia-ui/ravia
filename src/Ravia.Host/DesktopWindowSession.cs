using System.Diagnostics;
using System.Runtime.CompilerServices;
using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>
/// Shared per-window desktop session implementing <see cref="IRaviaWindow"/> with 1:1 GPU/CPU renderer,
/// <see cref="FrameArena"/>, <see cref="ImageCacheManager"/>, <see cref="NativeHostManager"/>,
/// <see cref="FrameLoopController"/>, per-window <see cref="HostContext"/>, and deterministic 5-step
/// reverse teardown (<c>M9.1D</c>).
/// </summary>
internal sealed partial class DesktopWindowSession : IRaviaWindow, IDisposable
{
    private readonly DesktopWindowCoordinator _coordinator;
    private readonly INativeWindowBackend _backend;
    private readonly FrameArena _arena;
    private readonly RaviaGpuContext? _gpuContext;
    private readonly IDesktopWindowRendererSession _session;
    private readonly GpuViewportManager? _viewportManager;
    private readonly VideoManager? _videoManager;
    private readonly NativeHostManager _nativeHostManager;
    private readonly ImageCacheManager? _imageManager;
    private readonly ExternalTextureHost _externalTextures;
    private readonly IRaviaScene _scene;
    private readonly FrameLoopController _controller;
    private readonly IWindowCloseGuard? _explicitCloseGuard;
    private readonly bool _closeOnUnhandledEscape;

    private string _title;
    private WindowConstraints _constraints;
    private volatile bool _isClosed;
    private bool _forceTeardownChildren;
    private volatile bool _closeGuardInFlight;
    private bool _wasAnimating;
    private long _lastAnimTicks;
    private long _lastResizeAnimTicks;
    private RenderCapabilities _requestedCapabilities = RenderCapabilities.AllGpu;
    private bool _updatingCapabilities;
    private readonly CancellationTokenSource _closedCts = new();
    private readonly CancellationToken _closedToken;
    private int _disposedFlag;

    internal DesktopWindowSession(
        DesktopWindowCoordinator coordinator,
        WindowId id,
        bool isMainWindow,
        WindowOptions options,
        IRaviaScene scene,
        IRaviaBridge sharedBridge,
        Func<IImageFetcher>? imageFetcherFactory,
        Func<IVideoPlayerFactory>? videoPlayerFactory,
        INativeHostBackend? customNativeHostBackend,
        ExternalTextureHost sharedExternalTextures,
        INativeWindowBackend backend,
        RaviaGpuContext? gpuContext,
        IDesktopWindowRendererSession session,
        bool preserveSceneInitialPalette = false)
    {
        _coordinator = coordinator;
        _preserveSceneInitialPalette = preserveSceneInitialPalette;
        _closedToken = _closedCts.Token;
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

        _externalTextures = sharedExternalTextures;
        _backend.AttachExternalTextureHost(_externalTextures);

        if (_session.IsBuiltInCpu)
        {
            _viewportManager = new GpuViewportManager(backend: null);
            _videoManager = new VideoManager(backend: null, playerFactory: null);
        }
        else if (_session.GpuSurface is not null)
        {
            _viewportManager = new GpuViewportManager(_session.GpuSurface);
            _videoManager = new VideoManager(_session.GpuSurface, videoPlayerFactory?.Invoke());
        }

        _nativeHostManager = new NativeHostManager(customNativeHostBackend ?? _backend.NativeHostBackend);

        try
        {
            _scene.AttachBridge(InitSessionAppearance(sharedBridge));
            if (_gpuContext is not null)
            {
                _imageManager = new ImageCacheManager(_gpuContext, remoteFetcherFactory: imageFetcherFactory);
                if (_session.IsBuiltInCpu)
                {
                    _imageManager.SetTrimGpuCacheHandler(aggressive => _session.CpuRenderer?.TrimImageCache(aggressive));
                }
                else if (_session.GpuSurface is not null)
                {
                    RaviaGpuSurface surface = _session.GpuSurface;
                    RaviaGpuContext capturedCtx = _gpuContext;
                    _imageManager.SetTrimGpuCacheHandler(aggressive => surface.TrimImageCache(capturedCtx, aggressive));
                }

                _scene.AttachPlatformServices(_gpuContext, clipboard: null, _imageManager);
            }

            if (_viewportManager is not null)
            {
                _scene.AttachViewportManager(_viewportManager);
            }

            if (_videoManager is not null)
            {
                _scene.AttachVideoManager(_videoManager);
            }

            _scene.AttachNativeHostManager(_nativeHostManager);
            _scene.AttachSystemMaterialProvider(_backend.SystemMaterialProvider);
            (_scene as IRelativePointerScene)?.AttachRelativePointer(_backend as IRelativePointer);
            ComponentSceneFactory.MountDeferredRootIfPending(_scene);

            _controller = new FrameLoopController(_scene, _arena, _session.FrameRenderer, initialMetrics)
            {
                HostNativeHosts = _nativeHostManager,
            };
            BindSessionAppearanceController();
            _controller.Recovery.Bind(
                (_, _) => _backend.PostWakeup(),
                static () => { },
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
            if (customNativeHostBackend is null)
            {
                _backend.AttachNativeOverlayController(_controller);
            }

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
                onBecameKey: () => _coordinator.NotifyWindowBecameKey(this),
                onPointerCancel: () => _ = _controller.HandlePointerCancel(),
                onExpose: OnBackendExpose);
            _controller.SetSurfaceHidden(_backend.WindowState == WindowState.Minimized);
            _backend.SetQuitAndHitTestCallbacks(
                onQuitRequested: _coordinator.RequestGuardedQuitFromUser,
                isInteractiveHitTest: _controller.HasInteractiveHitAt);

            _lastResizeAnimTicks = Stopwatch.GetTimestamp();
            _lastAnimTicks = _lastResizeAnimTicks;
            WireInputCallbacks();
            _scene.AttachWakeup(_backend.PostWakeup);
        }
        catch
        {
            DisposeSessionAppearance();
            throw;
        }
    }

    internal INativeWindowBackend Backend => _backend;
    internal FrameLoopController Controller => _controller;
    internal ExternalTextureHost ExternalTextures => _externalTextures;
    internal bool ShouldClose => _isClosed || _backend.ShouldClose;
    internal bool ForceTeardownChildren => _forceTeardownChildren;
    internal long RecoverySnapshot { get; set; }
    internal bool LastRenderSkipped { get; private set; }
    internal CancellationToken ClosedToken => _closedToken;

    public WindowId Id { get; }
    public bool IsMainWindow { get; }
    public bool IsClosed => _isClosed;
    public IBridgeHostContext? HostContext => _backend.BridgeHostContext;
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
        _coordinator.WakeEventLoop();
    }

    public ValueTask<bool> CloseAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        if (!_coordinator.IsMainThread)
        {
            if (_isClosed)
            {
                return ValueTask.FromResult(true);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromCanceled<bool>(cancellationToken);
            }

            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var activeFlag = new StrongBox<int>();
            CancellationTokenRegistration shutdownReg;
            CancellationTokenRegistration windowReg = default;
            try
            {
                shutdownReg = _coordinator.ShutdownToken.Register(
                    static state =>
                    {
                        var (target, session, flag) = ((TaskCompletionSource<bool>, DesktopWindowSession, StrongBox<int>))state!;
                        if (Volatile.Read(ref flag.Value) == 0)
                        {
                            _ = target.TrySetResult(session._isClosed);
                        }
                    },
                    (tcs, this, activeFlag));
                windowReg = _closedToken.Register(
                    static state =>
                    {
                        var (target, flag) = ((TaskCompletionSource<bool>, StrongBox<int>))state!;
                        if (Volatile.Read(ref flag.Value) == 0)
                        {
                            _ = target.TrySetResult(true);
                        }
                    },
                    (tcs, activeFlag));
            }
            catch (ObjectDisposedException)
            {
                return ValueTask.FromResult(_isClosed);
            }

            if (!_coordinator.TryPostManagerAction(() =>
            {
                // Mark this caller's own close operation active BEFORE invoking CloseOnMainThreadAsync so
                // _closedToken cancellation inside MarkClosedForTeardown's finally block does not swallow
                // a throwing Closing subscriber exception. Any subsequent async guard wait registers its own
                // shutdown/window-close completion tokens via UiOrClosedAwaiter.
                Volatile.Write(ref activeFlag.Value, 1);
                _ = windowReg.Unregister();
                _ = shutdownReg.Unregister();

                if (_isClosed)
                {
                    _ = tcs.TrySetResult(true);
                    return;
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    _ = tcs.TrySetCanceled(cancellationToken);
                    return;
                }

                try
                {
                    ValueTask<bool> vt = CloseOnMainThreadAsync(force, cancellationToken);
                    if (vt.IsCompletedSuccessfully)
                    {
                        _ = tcs.TrySetResult(vt.Result);
                        return;
                    }

                    _ = ForwardCloseTaskAsync(vt, tcs);
                }
                catch (OperationCanceledException ex)
                {
                    _ = tcs.TrySetCanceled(ex.CancellationToken);
                }
                catch (Exception ex)
                {
                    _ = tcs.TrySetException(ex);
                }
            }))
            {
                _ = shutdownReg.Unregister();
                _ = windowReg.Unregister();
                return ValueTask.FromResult(_isClosed);
            }

            return CompleteWithRegistrationDisposeAsync(tcs.Task, shutdownReg, windowReg);
        }

        return CloseOnMainThreadAsync(force, cancellationToken);
    }

    private ValueTask<bool> CloseOnMainThreadAsync(bool force, CancellationToken cancellationToken)
    {
        if (_isClosed)
        {
            return ValueTask.FromResult(true);
        }

        if (!force && IsMainWindow && _coordinator.ShutdownMode == WindowShutdownMode.OnMainWindowClose)
        {
            return _coordinator.CloseMainWindowGuardedAsync(this, cancellationToken);
        }

        if (force || CanCloseNowFastPath())
        {
            if (force && IsMainWindow && _coordinator.ShutdownMode == WindowShutdownMode.OnMainWindowClose)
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

    private static async Task ForwardCloseTaskAsync(ValueTask<bool> source, TaskCompletionSource<bool> target)
    {
        try
        {
            bool closed = await source.ConfigureAwait(false);
            _ = target.TrySetResult(closed);
        }
        catch (OperationCanceledException ex)
        {
            _ = target.TrySetCanceled(ex.CancellationToken);
        }
        catch (Exception ex)
        {
            _ = target.TrySetException(ex);
        }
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

        try
        {
            ValueTask<bool> task = CloseAsync(force: false);
            if (!task.IsCompleted)
            {
                _ = AwaitCloseTaskAsync(task, _coordinator);
            }
            else if (task.IsFaulted)
            {
                _ = task.GetAwaiter().GetResult();
            }
        }
        catch (OperationCanceledException)
        {
            // Close guard canceled; keep window open.
        }
        catch (Exception ex)
        {
            _coordinator.ReportTeardownError(ex, "RequestGuardedCloseFromUser");
        }
    }

    internal bool TryRenderInitialFrame() => TryStepFrame(out _);

    internal bool PumpTick(long nowTicks, out bool renderSkipped, out double frameElapsedMs)
    {
        renderSkipped = false;
        LastRenderSkipped = false;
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
            LastRenderSkipped = renderSkipped;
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
                LastRenderSkipped = renderSkipped;
            }

            return true;
        }

        _wasAnimating = false;
        if (_controller.IsDirty)
        {
            renderSkipped = !TryStepFrame(out frameElapsedMs);
            LastRenderSkipped = renderSkipped;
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
        try
        {
            DisposeSessionAppearance();
            _backend.BeginClosing();
        }
        finally
        {
            TryCancelClosedToken();
            _coordinator.WakeEventLoop();
        }
    }

    private void TryCancelClosedToken()
    {
        try
        {
            if (!_closedCts.IsCancellationRequested)
            {
                _closedCts.Cancel();
            }
        }
        catch (ObjectDisposedException)
        {
            // Already disposed during teardown.
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
        {
            return;
        }

        Exception? firstError = null;

        // Step 1: Reject new posts, cancel per-window ShutdownToken, and fire Closing while handles remain live.
        _isClosed = true;
        try { DisposeSessionAppearance(); }
        catch (Exception ex) { firstError ??= ex; }
        try { _backend.BeginClosing(); }
        catch (Exception ex) { firstError ??= ex; }
        TryCancelClosedToken();

        // Step 2: Detach input, IME, accessibility, overlays, and unmount the scene.
        try
        {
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
            _backend.AttachNativeOverlayController(null);
            _scene.AttachSystemMaterialProvider(null);
            (_scene as IRelativePointerScene)?.AttachRelativePointer(null);
            _scene.AttachNativeHostManager(null);
            _scene.AttachVideoManager(null);
            _scene.AttachViewportManager(null);
            _scene.AttachBridge(null);
            _backend.AttachExternalTextureHost(null);
        }
        catch (Exception ex) { firstError ??= ex; }

        // Step 3: Release presentation resources while native OS handles are still valid.
        try { _imageManager?.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }
        try { _nativeHostManager.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }
        try { _videoManager?.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }
        try { _viewportManager?.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }
        try { _session.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }

        // Step 4: Dispose OS backend (fires terminal Closed before releasing native window) and arena/GPU context.
        try { _backend.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }
        try { _gpuContext?.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }
        try { _arena.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }
        try { _closedCts.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }

        // Step 5: Notify window closed listeners.
        try { Closed?.Invoke(); }
        catch (Exception ex) { firstError ??= ex; }

        if (firstError is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstError).Throw();
        }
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

        RenderCapabilities effective = AppleMaterialPolicy.ResolveEffectiveCapabilities(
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
            RenderCapabilities effective = AppleMaterialPolicy.ResolveEffectiveCapabilities(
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
            _session.CpuRenderer?.InvalidatePresenter();
            _controller.MarkDirty();
            _coordinator.WakeEventLoop();
        }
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
        _coordinator.WakeEventLoop();
    }

    private void OnBackendEdrHeadroomChanged(float headroom)
    {
        _ = headroom;
        if (_isClosed || _updatingCapabilities)
        {
            return;
        }

        SyncEffectiveRenderCapabilities();
        _coordinator.WakeEventLoop();
    }

    private IWindowCloseGuard? ResolveCloseGuard() =>
        _explicitCloseGuard ?? _scene.TryGetRootCloseGuard();

    private async ValueTask<bool> EvaluateGuardOnlyCoreAsync(IWindowCloseGuard guard, CancellationToken cancellationToken)
    {
        _closeGuardInFlight = true;
        try
        {
            ValueTask<bool> guardTask = guard.CanCloseAsync(cancellationToken);
            return await _coordinator.AwaitOnUiOrClosed(guardTask, _closedToken, () => _isClosed);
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
            ValueTask<bool> guardTask = guard.CanCloseAsync(cancellationToken);
            bool allow = await _coordinator.AwaitOnUiOrClosed(guardTask, _closedToken, () => _isClosed);
            if (!allow || _isClosed)
            {
                return _isClosed;
            }

            MarkClosedForTeardown();
            return true;
        }
        finally
        {
            _closeGuardInFlight = false;
        }
    }

    private static async ValueTask<bool> CompleteWithRegistrationDisposeAsync(
        Task<bool> task,
        CancellationTokenRegistration shutdownReg,
        CancellationTokenRegistration windowReg)
    {
        try
        {
            return await task.ConfigureAwait(false);
        }
        finally
        {
            _ = shutdownReg.Unregister();
            _ = windowReg.Unregister();
        }
    }

    private static async Task AwaitCloseTaskAsync(ValueTask<bool> task, DesktopWindowCoordinator coordinator)
    {
        try
        {
            _ = await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Keep window open if a close guard cancels.
        }
        catch (Exception ex)
        {
            // Keep window open if a close guard throws, and report via diagnostics/crash sink.
            coordinator.ReportTeardownError(ex, "RequestGuardedCloseFromUser");
        }
    }

    private bool TryStepFrame(out double elapsedMs, long ticket = 0)
    {
        long start = Stopwatch.GetTimestamp();
        try
        {
            using (_backend.EnterAutoreleasePool())
            {
                FrameStepResult step = ticket == 0
                    ? _controller.StepIfDirty()
                    : _controller.StepScheduledFrame(ticket);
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
                    ? DesktopRendererStartupCoordinator.ClampMetricsForCpuResize(metrics)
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
