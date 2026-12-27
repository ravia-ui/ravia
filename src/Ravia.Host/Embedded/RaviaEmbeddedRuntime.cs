using System.Runtime.CompilerServices;
using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>Lifecycle state of a brownfield <see cref="RaviaEmbeddedRuntime"/>.</summary>
public enum RaviaEmbeddedState : byte
{
    /// <summary>Constructed and mounted, waiting for a non-zero GPU surface attachment.</summary>
    Created = 0,

    /// <summary>Live GPU surface attached, visible, and unpaused.</summary>
    Attached = 1,

    /// <summary>Paused, hidden, backgrounded, or surface-detached (0.0% idle CPU).</summary>
    Paused = 2,

    /// <summary>Permanently disposed via 5-stage reverse teardown.</summary>
    Disposed = 3,
}

/// <summary>
/// Platform-agnostic lifecycle coordinator powering brownfield <c>RaviaView</c> across iOS (<c>UIView</c>),
/// Android (<c>FrameLayout</c>), macOS (<c>NSView</c>), and headless tests. Owns a 1:1 <see cref="FrameArena"/>,
/// <see cref="IRaviaScene"/>, <see cref="FrameLoopController"/>, plugins, and optional <see cref="RaviaGpuContext"/>,
/// gating Frame 1 on positive logical dimensions (<c>LogicalWidth &gt; 0 &amp;&amp; LogicalHeight &gt; 0</c>)
/// and executing idempotent 5-stage reverse disposal without ever disposing a caller-supplied
/// <see cref="RaviaViewOptions.SharedBridge"/>.
/// </summary>
public sealed class RaviaEmbeddedRuntime : IDisposable
{
    private readonly List<IDisposable> _pluginDisposables = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly CancellationToken _shutdownToken;
    private readonly FrameArena _arena;
    private readonly RaviaGpuContext? _gpuContext;
    private readonly ImageCacheManager? _imageManager;
    private readonly GpuViewportManager? _viewportManager;
    private readonly VideoManager? _videoManager;
    private readonly NativeHostManager? _nativeHostManager;
    private readonly ExternalTextureHost _externalTextures;
    private readonly RaviaBridgeServices _localBridgeServices;
    private readonly IRaviaBridge _bridge;
    private readonly IRaviaScene _scene;
    private readonly FrameLoopController _controller;
    private readonly RaviaViewOptions _options;
    private readonly Action? _onDisposeSurface;
    private readonly RaviaUiSynchronizationContext? _installedSyncContext;
    private readonly SynchronizationContext? _previousSyncContext;
    private RaviaCrashHookInstaller? _crashHookInstaller;
    private AppearanceHostWiring? _appearanceWiring;
    private RaviaEmbeddedState _state = RaviaEmbeddedState.Created;
    private bool _hasSurface;
    private bool _isVisible = true;
    private bool _isPaused;
    private ViewportMetrics _requested;
    private bool _forceResize;
    private int _shutdownCanceled;
    private int _disposedFlag;

    /// <summary>
    /// Creates a headless or GPU-backed <see cref="RaviaEmbeddedRuntime"/> from a <see cref="RaviaAppConfiguration"/>
    /// and <see cref="IBridgeHostContext"/>.
    /// </summary>
    public RaviaEmbeddedRuntime(
        RaviaAppConfiguration appConfig,
        IBridgeHostContext hostContext,
        RaviaViewOptions options = default,
        IFrameRenderer? initialRenderer = null,
        ViewportMetrics initialMetrics = default,
        RaviaGpuContext? gpuContext = null,
        INativeHostBackend? defaultNativeHostBackend = null,
        Action<RaviaBridgeServices, IBridgeHostContext>? registerPlatformDefaults = null,
        Action? onDisposeSurface = null,
        ScrollPhysicsProfile? scrollPhysicsProfile = null,
        Action<IExternalTextureHost, CancellationToken>? onHostInfrastructureReady = null)
        : this(
            appConfig,
            hostContext,
            options,
            initialRenderer,
            initialMetrics,
            gpuContext,
            defaultNativeHostBackend,
            registerPlatformDefaults,
            onDisposeSurface,
            scrollPhysicsProfile,
            onHostInfrastructureReady,
            initialAccessibilityPreferences: null,
            postAppearanceFlush: null)
    {
    }

    /// <summary>
    /// Creates a headless or GPU-backed <see cref="RaviaEmbeddedRuntime"/> from a <see cref="RaviaAppConfiguration"/>
    /// and <see cref="IBridgeHostContext"/> with optional initial <see cref="AccessibilityPreferences"/> seeding
    /// and coalesced appearance flush callback (<c>D9b</c>).
    /// </summary>
    [OverloadResolutionPriority(-1)]
    public RaviaEmbeddedRuntime(
        RaviaAppConfiguration appConfig,
        IBridgeHostContext hostContext,
        RaviaViewOptions options = default,
        IFrameRenderer? initialRenderer = null,
        ViewportMetrics initialMetrics = default,
        RaviaGpuContext? gpuContext = null,
        INativeHostBackend? defaultNativeHostBackend = null,
        Action<RaviaBridgeServices, IBridgeHostContext>? registerPlatformDefaults = null,
        Action? onDisposeSurface = null,
        ScrollPhysicsProfile? scrollPhysicsProfile = null,
        Action<IExternalTextureHost, CancellationToken>? onHostInfrastructureReady = null,
        AccessibilityPreferences? initialAccessibilityPreferences = null,
        Func<Action, bool>? postAppearanceFlush = null)
    {
        ArgumentNullException.ThrowIfNull(appConfig);
        ArgumentNullException.ThrowIfNull(hostContext);

        _options = options.Normalize();
        _shutdownToken = _shutdownCts.Token;
        _onDisposeSurface = onDisposeSurface;
        _arena = new FrameArena();
        _gpuContext = gpuContext;

        ulong stagingBudget = appConfig.MaxExternalTextureStagingBytes > 0
            ? appConfig.MaxExternalTextureStagingBytes
            : _options.MaxExternalTextureStagingBytes;
        _externalTextures = new ExternalTextureHost(hostContext.TryPostMainThreadAction, stagingBudget);
        _localBridgeServices = _options.SharedBridge is not null
            ? RaviaBridgeServices.CreateScoped(_options.SharedBridge)
            : new RaviaBridgeServices();

        HostAppearanceCoordinator? pendingCoordinator = null;
        bool sceneMounted = false;
        try
        {
            onHostInfrastructureReady?.Invoke(_externalTextures, _shutdownToken);

            Func<IImageFetcher>? imageFetcherFactory = appConfig.ImageFetcherFactory;
            Func<IVideoPlayerFactory>? videoPlayerFactory = appConfig.VideoPlayerFactory;
            INativeHostBackend? nativeHostBackend = appConfig.NativeHostBackend;

            if (_options.SharedBridge is not null)
            {
                _bridge = new ScopedEmbeddedBridge(_options.SharedBridge, _localBridgeServices);
            }
            else
            {
                _bridge = _localBridgeServices;
                registerPlatformDefaults?.Invoke(_localBridgeServices, hostContext);
            }

            if (appConfig.HasAppearanceConfiguration)
            {
                pendingCoordinator = AppearanceHostWiring.CreateCoordinatorAndRegisterBridge(
                    appConfig,
                    _localBridgeServices,
                    initialOsScheme: initialAccessibilityPreferences?.SystemColorScheme ?? SystemColorScheme.Light,
                    postToUiThread: postAppearanceFlush ?? hostContext.TryPostMainThreadAction,
                    isUiThread: () => hostContext.IsMainThread,
                    registerOnBridge: true);
            }

            RaviaPluginContext pluginCtx = appConfig.ApplyToHost(
                hostContext,
                _localBridgeServices,
                _externalTextures,
                _pluginDisposables);
            imageFetcherFactory = pluginCtx.ImageFetcherFactory ?? imageFetcherFactory;
            videoPlayerFactory = pluginCtx.VideoPlayerFactory ?? videoPlayerFactory;
            nativeHostBackend = pluginCtx.NativeHostBackend ?? nativeHostBackend;

            if (_gpuContext is not null)
            {
                _imageManager = new ImageCacheManager(_gpuContext, remoteFetcherFactory: imageFetcherFactory);
                _viewportManager = new GpuViewportManager();
                _videoManager = new VideoManager(backend: null, videoPlayerFactory?.Invoke());
            }

            INativeHostBackend? effectiveNativeHost = nativeHostBackend ?? defaultNativeHostBackend;
            if (effectiveNativeHost is not null)
            {
                _nativeHostManager = new NativeHostManager(effectiveNativeHost);
            }

            bool preservePrebuiltScenePalette = false;
            if (appConfig.TryGetHostExtension<IRaviaScene>(out IRaviaScene? explicitScene))
            {
                _scene = explicitScene;
                preservePrebuiltScenePalette = AppearanceHostWiring.ShouldPreserveSceneInitialPalette(explicitScene);
            }
            else if (appConfig.RootFactory is not null)
            {
                _scene = ComponentSceneFactory.CreateDeferred(appConfig);
            }
            else
            {
                throw new InvalidOperationException(
                    "RaviaEmbeddedRuntime requires either UseRoot<TRoot>() or UseScene(...) on RaviaAppBuilder.");
            }

            if (appConfig.FocusRingMode is FocusRingMode mode)
            {
                _scene.ConfigureFocusRingMode(mode);
            }

            if (scrollPhysicsProfile is ScrollPhysicsProfile profile)
            {
                _scene.SetScrollPhysicsProfile(profile);
            }

            if (pendingCoordinator is not null)
            {
                HostAppearanceCoordinator coordinator = pendingCoordinator;
                pendingCoordinator = null;
                _appearanceWiring = AppearanceHostWiring.AttachSceneToCoordinator(
                    coordinator,
                    appConfig,
                    _bridge,
                    _scene,
                    preserveSceneInitialPalette: preservePrebuiltScenePalette);
            }
            else
            {
                _scene.AttachBridge(_bridge);
            }

            if (_gpuContext is not null)
            {
                _scene.AttachPlatformServices(_gpuContext, clipboard: null, _imageManager);
                _scene.AttachViewportManager(_viewportManager);
                _scene.AttachVideoManager(_videoManager);
            }

            if (_nativeHostManager is not null)
            {
                _scene.AttachNativeHostManager(_nativeHostManager);
            }

            if (_options.InstallSynchronizationContext)
            {
                _previousSyncContext = SynchronizationContext.Current;
                _installedSyncContext = new RaviaUiSynchronizationContext(
                    hostContext.TryPostMainThreadAction,
                    () => hostContext.IsMainThread,
                    _shutdownCts.Token);
                SynchronizationContext.SetSynchronizationContext(_installedSyncContext);
            }

            ComponentSceneFactory.MountDeferredRootIfPending(_scene);
            sceneMounted = true;

            IFrameRenderer renderer = initialRenderer ?? DetachedFrameRenderer.Instance;
            ViewportMetrics metrics = initialMetrics.DpiScale > 0f
                ? initialMetrics
                : new ViewportMetrics(0f, 0f, 1f, 0u, 0u);
            _requested = metrics;
            _controller = new FrameLoopController(_scene, _arena, renderer, metrics) { HostNativeHosts = _nativeHostManager };
            _appearanceWiring?.BindController(_controller);
            // Brownfield embedded views do not own top-level NSWindow/Activity chrome or EDR surfaces by default.
            _ = _controller.SetRenderCapabilities(RenderCapabilities.StandardGpu);
            if (initialAccessibilityPreferences is AccessibilityPreferences initPrefs)
            {
                _ = _controller.UpdateAccessibilityPreferences(in initPrefs, renderIfDirty: false);
            }

            if (initialRenderer is null)
            {
                _controller.SuspendSurface();
                _hasSurface = false;
                _state = RaviaEmbeddedState.Created;
            }
            else
            {
                _hasSurface = true;
                _state = RaviaEmbeddedState.Attached;
            }

            _crashHookInstaller = RaviaCrashHookInstaller.TryCreateAndAttach(
                appConfig,
                _bridge,
                _controller,
                syncContext: _installedSyncContext);
        }
        catch
        {
            RollbackAfterConstructorFailure(pendingCoordinator, sceneMounted);
            throw;
        }
    }

    private void RollbackAfterConstructorFailure(HostAppearanceCoordinator? pendingCoordinator, bool sceneMounted)
    {
        try { CancelShutdownToken(); } catch { }
        try { _crashHookInstaller?.Dispose(); } catch { }
        _crashHookInstaller = null;
        try { _appearanceWiring?.Dispose(); } catch { }
        _appearanceWiring = null;
        try { pendingCoordinator?.Dispose(); } catch { }

        if (_installedSyncContext is not null && ReferenceEquals(SynchronizationContext.Current, _installedSyncContext))
        {
            try { SynchronizationContext.SetSynchronizationContext(_previousSyncContext); } catch { }
        }

        if (_scene is not null)
        {
            if (sceneMounted)
            {
                try { _scene.UnmountScene(); } catch { }
            }

            try { _scene.DetachWakeup(); } catch { }
            try { _scene.AttachNativeHostManager(null); } catch { }
            try { _scene.AttachVideoManager(null); } catch { }
            try { _scene.AttachViewportManager(null); } catch { }
            try { _scene.AttachBridge(null); } catch { }
        }

        DisposePluginsReverseBestEffort();
        try { _localBridgeServices.Dispose(); } catch { }
        try { _externalTextures.Dispose(); } catch { }
        try { _nativeHostManager?.Dispose(); } catch { }
        try { _videoManager?.Dispose(); } catch { }
        try { _viewportManager?.Dispose(); } catch { }
        try { _imageManager?.Dispose(); } catch { }
        try { _gpuContext?.Dispose(); } catch { }
        try { _arena.Dispose(); } catch { }
        try { _shutdownCts.Dispose(); } catch { }
    }

    private void DisposePluginsReverseBestEffort()
    {
        for (int i = _pluginDisposables.Count - 1; i >= 0; i--)
        {
            try
            {
                _pluginDisposables[i].Dispose();
            }
            catch
            {
                // Isolate per-plugin disposal faults so remaining plugins and resources still tear down.
            }
        }

        _pluginDisposables.Clear();
    }

    /// <summary>Current lifecycle state.</summary>
    public RaviaEmbeddedState State => _state;

    /// <summary>Normalized embedded view options.</summary>
    public RaviaViewOptions Options => _options;

    /// <summary>Underlying demand-driven <see cref="FrameLoopController"/>.</summary>
    public FrameLoopController Controller => _controller;

    /// <summary>Mounted root <see cref="IRaviaScene"/>.</summary>
    public IRaviaScene Scene => _scene;

    /// <summary>Active <see cref="IRaviaBridge"/> bound to this embedded view.</summary>
    public IRaviaBridge Bridge => _bridge;

    /// <summary>Active per-window <see cref="IAppearanceService"/> when configured, or <c>null</c>.</summary>
    public IAppearanceService? Appearance => _appearanceWiring?.Handle;

    /// <summary>Host-owned external GPU texture registry.</summary>
    public IExternalTextureHost ExternalTextures => _externalTextures;

    /// <summary>Optional GPU context owned by this embedded runtime (null in pure headless tests).</summary>
    public RaviaGpuContext? GpuContext => _gpuContext;

    /// <summary>Optional image cache manager owned by this embedded runtime.</summary>
    public ImageCacheManager? ImageManager => _imageManager;

    /// <summary>Optional GPU viewport manager owned by this embedded runtime.</summary>
    public GpuViewportManager? ViewportManager => _viewportManager;

    /// <summary>Optional video manager owned by this embedded runtime.</summary>
    public VideoManager? VideoManager => _videoManager;

    /// <summary>Shutdown cancellation token signaled when <see cref="Dispose"/> begins.</summary>
    public CancellationToken ShutdownToken => _shutdownToken;

    /// <summary>
    /// Idempotently cancels <see cref="ShutdownToken"/> prior to publishing
    /// <see cref="HostWindowLifecycleEvent.Closing"/> so observers see cancellation immediately.
    /// </summary>
    internal void CancelShutdownToken()
    {
        if (Interlocked.Exchange(ref _shutdownCanceled, 1) == 0 && Volatile.Read(ref _disposedFlag) == 0)
        {
            _shutdownCts.Cancel();
        }
    }

    /// <summary>True when a live surface is attached, visible, unpaused, and has positive logical bounds.</summary>
    public bool CanRenderFrame =>
        Volatile.Read(ref _disposedFlag) == 0 &&
        _hasSurface &&
        _isVisible &&
        !_isPaused &&
        _requested.LogicalWidth > 0f && _requested.LogicalHeight > 0f &&
        _requested.PhysicalWidth > 0 && _requested.PhysicalHeight > 0;

    /// <summary>True when the runtime needs a vsync frame step.</summary>
    public bool NeedsFrame => CanRenderFrame && (_controller.IsDirty || _controller.HasActiveAnimations);

    /// <summary>True once <see cref="Dispose"/> has completed.</summary>
    public bool IsDisposed => Volatile.Read(ref _disposedFlag) != 0;

    /// <summary>Attaches a live <see cref="IFrameRenderer"/> and initial surface <paramref name="metrics"/>.</summary>
    public void AttachSurface(IFrameRenderer renderer, ViewportMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        _controller.SuspendRecovery();
        _requested = metrics;
        _forceResize = true;
        _hasSurface = true;
        _controller.ResumeSurface(renderer);
        SyncLifecycleState();
    }

    /// <summary>Detaches the live GPU surface while keeping component state alive for clean recreation.</summary>
    public void DetachSurface()
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        _hasSurface = false;
        _controller.SuspendSurface();
        _state = RaviaEmbeddedState.Paused;
    }

    /// <summary>Updates visibility (hiding pauses GPU work at 0.0% idle CPU).</summary>
    public void SetVisible(bool visible)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _isVisible == visible)
        {
            return;
        }

        if (!visible) _forceResize = true;
        _isVisible = visible;
        SyncLifecycleState();
    }

    /// <summary>Pauses or resumes rendering and animations explicitly (0.0% idle CPU while paused).</summary>
    public void SetPaused(bool paused)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _isPaused == paused)
        {
            return;
        }

        _isPaused = paused;
        SyncLifecycleState();
    }

    /// <summary>
    /// Updates viewport metrics. Non-positive logical/physical bounds are safely ignored until layout resolves
    /// (protecting pre-layout <c>0×0</c> AutoLayout / Compose views from premature Frame 1).
    /// </summary>
    public FrameStepResult HandleResize(ViewportMetrics newMetrics)
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return new FrameStepResult(FrameStepKind.Idle, default);
        }

        bool previous = CanRenderFrame;
        _requested = newMetrics;
        if (!CanRenderFrame)
        {
            if (previous)
            {
                _forceResize = true;
                _controller.SuspendRecovery();
            }
            return default;
        }

        if (!previous) _controller.RestoreRecovery();
        return ApplyRequested();
    }

    internal void RefreshWindowMetrics(ViewportMetrics metrics)
    {
        _forceResize = true;
        HandleResize(metrics);
    }

    internal FrameStepResult HandleSafeAreaChanged(SafeAreaInsets insets) =>
        HandleResize(_requested.WithSafeArea(insets));

    private FrameStepResult ApplyRequested()
    {
        bool force = _forceResize;
        _forceResize = false;
        return _controller.ResizeSurface(_requested, force);
    }

    /// <summary>Forwards an OS memory-pressure notification to <see cref="FrameLoopController"/>.</summary>
    public void HandleMemoryPressure(MemoryPressureLevel level)
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        _controller.HandleMemoryPressure(level);
    }

    /// <summary>
    /// Steps at most one frame when attached, visible, unpaused, and sized to positive logical dimensions
    /// (<c>LogicalWidth &gt; 0 &amp;&amp; LogicalHeight &gt; 0</c>). Returns <see cref="FrameStepKind.Idle"/>
    /// with zero GPU work otherwise.
    /// </summary>
    public FrameStepResult StepIfDirty()
    {
        if (!CanRenderFrame)
        {
            return new FrameStepResult(FrameStepKind.Idle, default);
        }

        return _controller.StepIfDirty();
    }

    /// <summary>
    /// Pure C# helper intersecting root window system-bar and IME insets against an embedded view's
    /// window-space rectangle so embedded Android <c>RaviaView</c>s never get crushed by non-overlapping
    /// status bars, navigation bars, or soft keyboards.
    /// </summary>
    public static SafeAreaInsets ComputeViewIntersectedInsets(
        int viewLeftPx,
        int viewTopPx,
        int viewRightPx,
        int viewBottomPx,
        int rootWidthPx,
        int rootHeightPx,
        int barsTopPx,
        int barsRightPx,
        int barsBottomPx,
        int barsLeftPx,
        int imeBottomPx,
        float scale)
    {
        if (viewRightPx <= viewLeftPx || viewBottomPx <= viewTopPx || rootWidthPx <= 0 || rootHeightPx <= 0)
        {
            return default;
        }

        float safeScale = float.IsFinite(scale) && scale > 0f ? scale : 1f;
        int topOverlap = Math.Max(0, Math.Min(Math.Max(0, barsTopPx), viewBottomPx) - viewTopPx);
        int leftOverlap = Math.Max(0, Math.Min(Math.Max(0, barsLeftPx), viewRightPx) - viewLeftPx);
        int rightBandStart = rootWidthPx - Math.Max(0, barsRightPx);
        int rightOverlap = Math.Max(0, viewRightPx - Math.Max(viewLeftPx, rightBandStart));
        int bottomBandStart = rootHeightPx - Math.Max(0, barsBottomPx);
        int bottomOverlap = Math.Max(0, viewBottomPx - Math.Max(viewTopPx, bottomBandStart));
        int imeBandStart = rootHeightPx - Math.Max(0, imeBottomPx);
        int imeOverlap = Math.Max(0, viewBottomPx - Math.Max(viewTopPx, imeBandStart));

        return SafeAreaInsets.Sanitize(
            topOverlap / safeScale,
            rightOverlap / safeScale,
            bottomOverlap / safeScale,
            leftOverlap / safeScale,
            imeOverlap / safeScale);
    }

    /// <summary>
    /// Pure C# helper converting a bottom-left AppKit <c>NSView</c>-local point (after
    /// <c>[view convertPoint:loc fromView:nil]</c>) into top-left Ravia logical coordinates.
    /// </summary>
    public static (float LogicalX, float LogicalY) ConvertAppKitLocalPointToRavia(
        double localX,
        double localY,
        double boundsHeight) =>
        ((float)localX, (float)(boundsHeight - localY));

    /// <summary>
    /// Executes idempotent 5-stage reverse teardown: (1) unmount scene &amp; detach crash hooks,
    /// (2) dispose plugins in reverse order &amp; owned bridge (never disposing <see cref="RaviaViewOptions.SharedBridge"/>),
    /// (3) dispose <see cref="ExternalTextureHost"/>, (4) dispose native-host/media/GPU managers then GPU surface,
    /// (5) dispose <see cref="RaviaGpuContext"/> &amp; <see cref="FrameArena"/>.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
        {
            return;
        }

        _state = RaviaEmbeddedState.Disposed;
        _hasSurface = false;
        if (Interlocked.Exchange(ref _shutdownCanceled, 1) == 0)
        {
            try { _shutdownCts.Cancel(); } catch { }
        }

        // Stage 1: Unmount scene and detach crash hooks while plugins & GPU remain live.
        try { _appearanceWiring?.Dispose(); } catch { }
        _appearanceWiring = null;
        try { _crashHookInstaller?.Dispose(); } catch { }
        _crashHookInstaller = null;
        if (_installedSyncContext is not null && ReferenceEquals(SynchronizationContext.Current, _installedSyncContext))
        {
            try { SynchronizationContext.SetSynchronizationContext(_previousSyncContext); } catch { }
        }

        try { _controller.ReleaseDiagnosticsResources(); } catch { }
        try { _scene.UnmountScene(); } catch { }
        try { _scene.DetachWakeup(); } catch { }
        try { _scene.AttachNativeHostManager(null); } catch { }
        try { _scene.AttachVideoManager(null); } catch { }
        try { _scene.AttachViewportManager(null); } catch { }
        try { _scene.AttachBridge(null); } catch { }

        // Stage 2: Reverse-dispose plugins and per-view bridge registrations (never dispose caller's SharedBridge).
        DisposePluginsReverseBestEffort();
        try { _localBridgeServices.Dispose(); } catch { }

        // Stage 3: Dispose external texture host before surface/context teardown.
        try { _externalTextures.Dispose(); } catch { }

        // Stage 4: Dispose GPU/media/native-host managers BEFORE tearing down the GPU surface.
        try { _controller.SuspendSurface(); } catch { }
        try { _nativeHostManager?.Dispose(); } catch { }
        try { _videoManager?.Dispose(); } catch { }
        try { _viewportManager?.Dispose(); } catch { }
        try { _imageManager?.Dispose(); } catch { }
        try { _onDisposeSurface?.Invoke(); } catch { }

        // Stage 5: Dispose GPU context, FrameArena, and shutdown CTS.
        try { _gpuContext?.Dispose(); } catch { }
        try { _arena.Dispose(); } catch { }
        try { _shutdownCts.Dispose(); } catch { }
    }

    private void SyncLifecycleState()
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        bool active = _hasSurface && _isVisible && !_isPaused;
        _state = active ? RaviaEmbeddedState.Attached : RaviaEmbeddedState.Paused;
        _controller.HandleLifecycleChanged(active ? AppLifecycleState.Active : AppLifecycleState.Background);
        if (CanRenderFrame) _ = ApplyRequested();
    }

    private sealed class DetachedFrameRenderer : IFrameRenderer
    {
        internal static readonly DetachedFrameRenderer Instance = new();
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena) => default;
        public RaviaRenderStats RedrawCached() => default;
    }
}
