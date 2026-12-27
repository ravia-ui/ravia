using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host.MacOS;
using Ravia.Host.MacOS.Bridge;

namespace Ravia.Host;

/// <summary>
/// Brownfield macOS add-to-app <c>NSView</c> hosting any <see cref="RaviaComponent"/> inside an existing
/// AppKit <c>NSWindow</c> / <c>NSView</c> hierarchy without taking over <c>[NSApp run]</c> or the host's
/// <see cref="SynchronizationContext"/>. Pauses rendering at 0.0% idle CPU when clean, hidden, or detached.
/// </summary>
/// <remarks>
/// See <see cref="RaviaViewOptions"/> for multi-instance GPU memory budget guidance (embed 1–2 panels/screens,
/// not unpooled per-row table/list cells).
/// </remarks>
[ExcludeFromCodeCoverage]
public sealed class RaviaView : IDisposable
{
    private readonly RaviaEmbeddedRuntime _runtime;
    private readonly MacOsEmbeddedMetalView _metalView;
    private readonly MacOsEmbeddedNativeHostBackend? _nativeHostBackend;
    private readonly MacOsRestorationHostSource _restorationSource;
    private readonly HostWindowLifecycleCoordinator _lifecycle;
    private readonly EmbeddedBridgeHostContext _hostContext;
    private RaviaGpuSurface? _surface;
    private int _disposedFlag;

    private RaviaView(
        RaviaAppConfiguration config,
        float logicalWidth,
        float logicalHeight,
        RaviaViewOptions options)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("Ravia.Host.RaviaView is supported on macOS AppKit hosts.");
        }

        RaviaViewOptions normalized = options.Normalize();
        _lifecycle = new HostWindowLifecycleCoordinator(MacOsWindowBackend.AllocateNextWindowGeneration());
        _hostContext = new EmbeddedBridgeHostContext(config.Title, Environment.CurrentManagedThreadId, _lifecycle);

        // Construct the AppKit NSView BEFORE RaviaEmbeddedRuntime so ViewHandle, UnderlayLayerHandle,
        // and TryPostMainThreadAction are live during plugin registration and OnInitialized().
        _metalView = new MacOsEmbeddedMetalView(
            logicalWidth,
            logicalHeight,
            onResize: OnViewResized,
            onWindowAttachedChanged: OnWindowAttachedChanged,
            onVisibilityChanged: OnVisibilityChanged,
            onStepFrame: StepIfDirty,
            onAnimationTick: dt => _ = _runtime?.Controller.TickAnimations(dt),
            needsAnimationTimer: () => _runtime is not null && _runtime.CanRenderFrame && _runtime.Controller.HasActiveAnimations);
        _hostContext.AttachMetalView(_metalView);

        bool enableUnderlay = normalized.EnableNativeHostUnderlay || config.EnableNativeHostUnderlay;
        if (enableUnderlay)
        {
            _nativeHostBackend = new MacOsEmbeddedNativeHostBackend(_metalView);
        }

        var gpuContext = new RaviaGpuContext();
        RestorationOptions? restorationOptions = config.RestorationOptions;
        _restorationSource = new MacOsRestorationHostSource(
            _hostContext.ApplicationTitle,
            (restorationOptions ?? default(RestorationOptions)).Normalize());
        _hostContext.AttachRestorationSource(_restorationSource);

        _runtime = new RaviaEmbeddedRuntime(
            config,
            _hostContext,
            normalized,
            initialRenderer: null,
            initialMetrics: logicalWidth > 0f && logicalHeight > 0f
                ? ViewportMetrics.FromLogical(logicalWidth, logicalHeight, 1f, initialModality: InputModality.Pointer)
                : new ViewportMetrics(0f, 0f, 1f, 0u, 0u, InitialModality: InputModality.Pointer),
            gpuContext: gpuContext,
            defaultNativeHostBackend: _nativeHostBackend,
            registerPlatformDefaults: (services, ctx) => MacOsBridge.ConfigureDefaults(services, ctx, restorationOptions: restorationOptions),
            onDisposeSurface: DisposeGpuSurface,
            onHostInfrastructureReady: _hostContext.AttachHostInfrastructure,
            initialAccessibilityPreferences: _metalView.QueryCurrentAccessibilityPreferences(),
            postAppearanceFlush: _hostContext.TryPostCoalescedAction);

        _runtime.SetVisible(false);
        _hostContext.AttachRuntime(_runtime);
        _metalView.AttachController(_runtime.Controller);
        _metalView.SetAccessibilityPreferencesCallback(prefs =>
        {
            if (Volatile.Read(ref _disposedFlag) != 0)
            {
                return;
            }

            _ = _runtime.Controller.UpdateAccessibilityPreferences(in prefs, renderIfDirty: false);
            if (_runtime.NeedsFrame)
            {
                _metalView.PostWakeup();
            }
        });
        Controller.Recovery.Bind(_metalView.RequestRecovery, _metalView.StopAnimationTimer, () => _runtime.CanRenderFrame);
        _runtime.Scene.AttachWakeup(() =>
        {
            if (!Controller.IsSurfaceIsolated) _metalView.PostWakeup();
        });

        _ = _lifecycle.Publish(HostWindowLifecycleEvent.Created);
    }

    private bool _windowAttached;
    private bool _viewHidden;

    /// <summary>Creates a brownfield macOS <see cref="RaviaView"/> hosting <typeparamref name="TRoot"/>.</summary>
    public static RaviaView Create<TRoot>(
        float logicalWidth,
        float logicalHeight,
        Action<RaviaAppBuilder>? configure = null,
        RaviaViewOptions options = default)
        where TRoot : RaviaComponent, new()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create().UseRoot<TRoot>();
        configure?.Invoke(builder);
        return new RaviaView(builder.BuildConfiguration(), logicalWidth, logicalHeight, options);
    }

    /// <summary>Creates a brownfield macOS <see cref="RaviaView"/> from a pre-built <see cref="RaviaAppConfiguration"/>.</summary>
    public static RaviaView Create(
        RaviaAppConfiguration configuration,
        float logicalWidth,
        float logicalHeight,
        RaviaViewOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new RaviaView(configuration, logicalWidth, logicalHeight, options);
    }

    /// <summary>Underlying native AppKit <c>NSView*</c> handle.</summary>
    public nint Handle => _metalView.ViewHandle;

    /// <summary>Active <see cref="IRaviaBridge"/> bound to this embedded view.</summary>
    public IRaviaBridge Bridge => _runtime.Bridge;

    /// <summary>Active per-view <see cref="IAppearanceService"/> when configured, or <c>null</c>.</summary>
    public IAppearanceService? Appearance => _runtime.Appearance;

    /// <summary>Underlying demand-driven <see cref="FrameLoopController"/>.</summary>
    public FrameLoopController Controller => _runtime.Controller;

    /// <summary>Per-view <see cref="IBridgeHostContext"/> exposing <see cref="IMacOsWindowContext"/> and <see cref="IHostWindowLifecycle"/>.</summary>
    public IBridgeHostContext HostContext => _hostContext;

    /// <summary>Current embedded lifecycle state.</summary>
    public RaviaEmbeddedState State => _runtime.State;

    /// <summary>Attaches this view as a subview of an existing AppKit <paramref name="superviewHandle"/> (<c>NSView*</c>).</summary>
    public void AttachToSuperview(nint superviewHandle)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposedFlag) != 0, this);
        _metalView.AttachToSuperview(superviewHandle);
    }

    /// <summary>Detaches this view from its AppKit superview and pauses GPU work at 0.0% idle CPU.</summary>
    public void DetachFromSuperview()
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        _metalView.DetachFromSuperview();
        _runtime.SetVisible(false);
    }

    /// <summary>Updates the AppKit frame rectangle in superview logical points.</summary>
    public void SetFrame(float x, float y, float logicalWidth, float logicalHeight)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposedFlag) != 0, this);
        _metalView.SetFrame(x, y, logicalWidth, logicalHeight);
    }

    /// <summary>Pauses rendering and animations at 0.0% idle CPU.</summary>
    public void Pause()
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        _metalView.StopAnimationTimer();
        _runtime.SetPaused(true);
    }

    /// <summary>Resumes rendering and triggers a fresh frame if dirty.</summary>
    public void Resume()
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        _runtime.SetPaused(false);
        EnsureSurfaceCreated(_metalView.QueryCurrentMetrics());
        _metalView.PostWakeup();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
        {
            return;
        }

        _metalView.SetAccessibilityPreferencesCallback(null);
        DisposeManagedSequence(_runtime, _hostContext, _lifecycle, _restorationSource, _nativeHostBackend, _metalView);
    }

    internal static void DisposeManagedSequence(
        RaviaEmbeddedRuntime runtime,
        EmbeddedBridgeHostContext hostContext,
        HostWindowLifecycleCoordinator lifecycle,
        IDisposable? restorationSource,
        IDisposable? nativeHostBackend,
        IDisposable? metalView)
    {
        Exception? firstError = null;

        // Cancel ShutdownToken BEFORE publishing Closing so subscribers see ShutdownToken.IsCancellationRequested == true
        // while handles remain readable through unmount/GPU release, then publish Closed strictly before releasing _metalView.
        try { runtime.CancelShutdownToken(); }
        catch (Exception ex) { firstError ??= ex; }
        try { hostContext.BeginClosing(); }
        catch (Exception ex) { firstError ??= ex; }
        try { runtime.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }
        try { restorationSource?.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }
        try { nativeHostBackend?.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }
        try { _ = lifecycle.Publish(HostWindowLifecycleEvent.Closed); }
        catch (Exception ex) { firstError ??= ex; }
        try { lifecycle.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }
        try { metalView?.Dispose(); }
        catch (Exception ex) { firstError ??= ex; }

        if (firstError is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstError).Throw();
        }
    }

    private void OnViewResized(ViewportMetrics metrics)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _runtime is null)
        {
            return;
        }

        if (metrics.LogicalWidth <= 0f || metrics.LogicalHeight <= 0f)
        {
            _runtime.HandleResize(metrics);
            return;
        }

        EnsureSurfaceCreated(metrics);
        _ = _runtime.HandleResize(metrics);
    }

    private void OnWindowAttachedChanged(bool attached)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _runtime is null)
        {
            return;
        }

        _windowAttached = attached;
        if (!attached) Controller.ResetHeldInput();
        SyncWindowVisibility();
    }

    private void OnVisibilityChanged(bool visible)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _runtime is null)
        {
            return;
        }

        _viewHidden = !visible;
        SyncWindowVisibility();
    }

    private void SyncWindowVisibility()
    {
        if (!_windowAttached || _viewHidden)
        {
            _runtime.SetVisible(false);
            return;
        }

        ViewportMetrics metrics = _metalView.QueryCurrentMetrics();
        _runtime.HandleResize(metrics);
        EnsureSurfaceCreated(metrics);
        _runtime.SetVisible(true);
        _metalView.PostWakeup();
    }

    private void EnsureSurfaceCreated(ViewportMetrics metrics)
    {
        if (!_windowAttached || _viewHidden || _surface is not null ||
            Volatile.Read(ref _disposedFlag) != 0 ||
            _runtime.GpuContext is null ||
            metrics.LogicalWidth <= 0f ||
            metrics.LogicalHeight <= 0f ||
            metrics.PhysicalWidth == 0u ||
            metrics.PhysicalHeight == 0u)
        {
            return;
        }

        var desc = new RaviaSurfaceDesc
        {
            NativeHandlePrimary = _metalView.MetalLayerHandle,
            NativeHandleSecondary = 0,
            Kind = RaviaSurfaceKind.CoreAnimationLayer,
            PresentMode = RaviaPresentMode.FifoVsync,
            PhysicalWidth = metrics.PhysicalWidth,
            PhysicalHeight = metrics.PhysicalHeight,
            DpiScale = metrics.DpiScale,
            Flags = RaviaSurfaceFlags.None,
        };
        _surface = new RaviaGpuSurface(in desc);
        _surface.SetImageCacheBudget(_runtime.Options.MaxImageCacheBytes);
        _surface.SetViewportBudget(_runtime.Options.MaxViewportBytes);
        _surface.SetVideoBudget(_runtime.Options.MaxVideoBytes);
        _runtime.ImageManager?.SetTrimGpuCacheHandler(aggressive => _surface?.TrimImageCache(_runtime.GpuContext, aggressive));
        _runtime.ViewportManager?.RebindBackend(_surface);
        _runtime.VideoManager?.RebindBackend(_surface);

        var renderer = new EmbeddedSurfaceRendererAdapter(_runtime.GpuContext, _surface, _metalView);
        _runtime.AttachSurface(renderer, metrics);
        _metalView.PostWakeup();
    }

    private void StepIfDirty()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _runtime is null)
        {
            return;
        }

        _hostContext.DrainMainThreadActions();
        _ = _runtime.StepIfDirty();
    }

    private void DisposeGpuSurface()
    {
        if (!_runtime.IsDisposed)
        {
            _runtime.VideoManager?.RebindBackend(null);
            _runtime.ViewportManager?.RebindBackend(null);
            _runtime.ImageManager?.SetTrimGpuCacheHandler(null);
        }

        _surface?.Dispose();
        _surface = null;
    }

    private sealed class EmbeddedSurfaceRendererAdapter(
        RaviaGpuContext context,
        RaviaGpuSurface surface,
        MacOsEmbeddedMetalView metalView) : IFrameRenderer, ISurfaceFramePresenter
    {
        private ThemePalette _activePalette;
        private bool _hasPalette;

        public HostSubmission Present(FrameArena arena, in ThemePalette palette, in HostDeadline deadline,
            out long generation, out RaviaRenderStats stats)
        {
            _activePalette = palette;
            _hasPalette = true;
            return SurfacePresenter.Full(surface, context, arena, in palette, in deadline, out generation, out stats);
        }

        public HostSubmission PresentCached(long generation, in ThemePalette palette, out RaviaRenderStats stats)
        {
            _activePalette = palette;
            _hasPalette = true;
            return SurfacePresenter.Cached(surface, generation, in palette, out stats);
        }


        public void Resize(uint physicalWidth, uint physicalHeight) => surface.Resize(physicalWidth, physicalHeight);
        public void SetTheme(in ThemePalette palette) { _activePalette = palette; _hasPalette = true; }
        public RaviaRenderStats RenderFrame(FrameArena arena) => RenderFrame(arena, out _);
        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration) =>
            _hasPalette
                ? surface.RenderFrame(context, arena, in _activePalette, out cachedFrameGeneration)
                : surface.RenderFrame(context, arena, out cachedFrameGeneration);
        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _activePalette = palette;
            _hasPalette = true;
            return surface.RenderFrame(context, arena, in palette, out cachedFrameGeneration);
        }
        public bool ComputeLayoutOnly(FrameArena arena) { context.ComputeLayout(arena); return true; }
        public RaviaRenderStats RedrawCached() => surface.RedrawCached();
        public bool TryRedrawCached(out RaviaRenderStats stats) => surface.TryRedrawCached(out stats);
        public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats) =>
            _hasPalette
                ? surface.TrySetThemeAndRedraw(in _activePalette, expectedFrameGeneration, out stats)
                : surface.TryRedrawCached(expectedFrameGeneration, out stats);
        public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats)
        {
            _activePalette = palette;
            _hasPalette = true;
            return surface.TrySetThemeAndRedraw(in palette, expectedFrameGeneration, out stats);
        }
        public bool SetTransparentSwapchain(bool enabled)
        {
            bool ok = surface.SetTransparentSwapchain(enabled);
            if (ok)
            {
                metalView.SetMetalLayerOpaque(!enabled);
            }

            return ok;
        }
        public void GetConfiguredDimensions(out uint physicalWidth, out uint physicalHeight) =>
            surface.GetConfiguredDimensions(out physicalWidth, out physicalHeight);
    }

    internal sealed class EmbeddedBridgeHostContext : IBridgeHostContext
    {
        private readonly string _title;
        private readonly int _mainThreadId;
        private readonly HostWindowLifecycleCoordinator _lifecycle;
        private readonly IMacOsWindowContext _macContext;
        private readonly Lock _queueLock = new();
        private readonly Queue<Action> _actions = new();
        private RaviaEmbeddedRuntime? _runtime;
        private MacOsEmbeddedMetalView? _metalView;
        private IExternalTextureHost? _externalTextures;
        private IRestorationHostSource? _restorationSource;
        private CancellationToken _shutdownToken = CancellationToken.None;
        private int _closing;

        public EmbeddedBridgeHostContext(string title, int mainThreadId, HostWindowLifecycleCoordinator lifecycle)
        {
            _title = title;
            _mainThreadId = mainThreadId;
            _lifecycle = lifecycle;
            _macContext = MacOsWindowBackend.CreateContextSnapshotForTesting(
                () => _metalView?.WindowHandle ?? 0,
                () => _metalView?.ViewHandle ?? 0,
                lifecycle);
        }

        internal EmbeddedBridgeHostContext(
            string title,
            int mainThreadId,
            HostWindowLifecycleCoordinator lifecycle,
            Func<nint> getWindowHandle,
            Func<nint> getViewHandle)
        {
            _title = title;
            _mainThreadId = mainThreadId;
            _lifecycle = lifecycle;
            _macContext = MacOsWindowBackend.CreateContextSnapshotForTesting(
                getWindowHandle,
                getViewHandle,
                lifecycle);
        }

        public void BeginClosing()
        {
            Volatile.Write(ref _closing, 1);
            lock (_queueLock)
            {
                _actions.Clear();
            }

            _ = _lifecycle.Publish(HostWindowLifecycleEvent.Closing);
        }

        public void AttachHostInfrastructure(IExternalTextureHost externalTextures, CancellationToken shutdownToken)
        {
            _externalTextures = externalTextures;
            _shutdownToken = shutdownToken;
        }

        public void AttachRuntime(RaviaEmbeddedRuntime runtime)
        {
            _runtime = runtime;
            _shutdownToken = runtime.ShutdownToken;
        }
        public void AttachMetalView(MacOsEmbeddedMetalView view) => _metalView = view;
        public void AttachRestorationSource(IRestorationHostSource source) => _restorationSource = source;

        public void DrainMainThreadActions()
        {
            // Let the view step between batches, even when a worker keeps posting changes.
            int remaining;
            lock (_queueLock)
            {
                remaining = _actions.Count;
            }

            while (remaining-- > 0 && Volatile.Read(ref _closing) == 0)
            {
                Action? next;
                lock (_queueLock)
                {
                    next = _actions.Count > 0 ? _actions.Dequeue() : null;
                }

                if (next is null)
                {
                    return;
                }

                next();
            }
        }

        public nint WindowHandle => _macContext.NsWindowHandle;
        public nint ViewHandle => _macContext.NsViewHandle;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => _title;
        public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;
        public CancellationToken ShutdownToken => _shutdownToken;

        public void PostMainThreadAction(Action action) => _ = TryPostMainThreadAction(action);

        public bool TryPostMainThreadAction(Action action)
        {
            ArgumentNullException.ThrowIfNull(action);
            if (Volatile.Read(ref _closing) != 0 || _lifecycle.IsClosed || _runtime is { IsDisposed: true } || ShutdownToken.IsCancellationRequested)
            {
                return false;
            }

            if (IsMainThread)
            {
                action();
                if (_runtime is { NeedsFrame: true })
                {
                    _metalView?.PostWakeup();
                }

                return true;
            }

            return TryPostCoalescedAction(action);
        }

        internal bool TryPostCoalescedAction(Action action)
        {
            ArgumentNullException.ThrowIfNull(action);
            if (Volatile.Read(ref _closing) != 0 || _lifecycle.IsClosed || _runtime is { IsDisposed: true } || ShutdownToken.IsCancellationRequested)
            {
                return false;
            }

            lock (_queueLock)
            {
                if (Volatile.Read(ref _closing) != 0 || _lifecycle.IsClosed)
                {
                    return false;
                }

                _actions.Enqueue(action);
            }

            _metalView?.PostWakeup();
            return true;
        }

        public void RequestClose() { }

        public void GetLogicalContentSize(out float width, out float height)
        {
            ViewportMetrics m = _metalView?.QueryCurrentMetrics() ?? default;
            width = m.LogicalWidth;
            height = m.LogicalHeight;
        }

        public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (_macContext is TExtension macCtx)
            {
                extension = macCtx;
                return true;
            }

            if (_lifecycle is TExtension lifecycle)
            {
                extension = lifecycle;
                return true;
            }

            if ((_runtime?.ExternalTextures ?? _externalTextures) is TExtension extTex)
            {
                extension = extTex;
                return true;
            }

            if (_restorationSource is TExtension extRest)
            {
                extension = extRest;
                return true;
            }

            extension = null;
            return false;
        }
    }
}
