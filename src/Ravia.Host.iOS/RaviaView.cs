using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host.iOS;

/// <summary>
/// Brownfield iOS add-to-app <see cref="UIView"/> hosting any <see cref="RaviaComponent"/> inside an
/// existing UIKit or SwiftUI (<c>UIViewRepresentable</c>) hierarchy without taking over
/// <see cref="UIApplicationDelegate"/> or the host's <see cref="SynchronizationContext"/>.
/// Safely defers initial Metal surface creation until <see cref="LayoutSubviews"/> resolves positive
/// bounds (supporting AutoLayout <c>CGRect.Empty</c>) and pauses at 0.0% idle CPU when hidden,
/// detached from a window, or backgrounded.
/// </summary>
/// <remarks>
/// See <see cref="RaviaViewOptions"/> for multi-instance GPU memory budget guidance (embed 1–2 screens/panels,
/// not unpooled per-row <c>UITableView</c> / <c>UICollectionView</c> cells).
/// </remarks>
[ExcludeFromCodeCoverage]
[Preserve(AllMembers = true)]
public sealed class RaviaView : UIView
{
    private readonly RaviaEmbeddedRuntime _runtime;
    private readonly UIView _underlayContainer;
    private readonly IosMetalView _metalView;
    private readonly IosNativeHostBackend _nativeHostBackend;
    private readonly IosDisplayLinkDriver _displayLink;
    private readonly NativeTextInputOverlayCoordinator _overlayCoordinator;
    private readonly TouchScrollGestureRecognizer _touchRecognizer;
    private readonly IosAccessibilityProjection _accessibility;
    private readonly EmbeddedIosHostContext _hostContext;
    private RaviaGpuSurface? _surface;
    private NSObject? _bgObserver;
    private NSObject? _fgObserver;
    private NSObject? _memObserver;
    private bool _explicitPaused;
    private bool _appBackgrounded;
    private int _disposedFlag;

    private RaviaView(
        RaviaAppConfiguration configuration,
        CGRect frame,
        RaviaViewOptions options)
        : base(frame)
    {
        RaviaViewOptions normalized = options.Normalize();
        BackgroundColor = UIColor.Clear;
        ClipsToBounds = true;

        _underlayContainer = new UIView(Bounds)
        {
            BackgroundColor = UIColor.Clear,
            ClipsToBounds = true,
            UserInteractionEnabled = false,
            AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
        };
        _metalView = new IosMetalView(Bounds)
        {
            AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
        };
        AddSubview(_underlayContainer);
        AddSubview(_metalView);

        _hostContext = new EmbeddedIosHostContext(this, OnAfterMainThreadAction);
        var gpuContext = new RaviaGpuContext();
        _nativeHostBackend = new IosNativeHostBackend(_underlayContainer, _metalView);

        _runtime = new RaviaEmbeddedRuntime(
            configuration,
            _hostContext,
            normalized,
            initialRenderer: null,
            initialMetrics: frame.Width > 0 && frame.Height > 0
                ? ViewportMetrics.FromLogical(
                    (float)frame.Width,
                    (float)frame.Height,
                    (float)Math.Max(1.0, _metalView.ContentScaleFactor),
                    initialModality: InputModality.Touch)
                : new ViewportMetrics(0f, 0f, (float)Math.Max(1.0, _metalView.ContentScaleFactor), 0u, 0u, InitialModality: InputModality.Touch),
            gpuContext: gpuContext,
            defaultNativeHostBackend: _nativeHostBackend,
            registerPlatformDefaults: static (services, ctx) =>
            {
                services.RegisterOrUpdateDefault<IAccessibilityAnnouncer>(() => new IosAccessibilityAnnouncer(ctx));
                services.RegisterIosBackgroundTasks();
            },
            onDisposeSurface: DisposeGpuSurface,
            onHostInfrastructureReady: _hostContext.AttachHostInfrastructure,
            initialAccessibilityPreferences: _metalView.QueryAccessibilityPreferences());

        _hostContext.AttachRuntime(_runtime);
        if (configuration.NativeHostBackend is null)
        {
            _runtime.Controller.NativeOverlaySink = _nativeHostBackend;
        }

        _displayLink = new IosDisplayLinkDriver(_runtime.Controller, () => _runtime.CanRenderFrame);
        CancellationToken shutdownToken = _runtime.ShutdownToken;
        _runtime.Scene.AttachWakeup(() =>
        {
            if (shutdownToken.IsCancellationRequested || Volatile.Read(ref _disposedFlag) != 0)
            {
                return;
            }

            BeginInvokeOnMainThread(() =>
            {
                if (shutdownToken.IsCancellationRequested ||
                    Volatile.Read(ref _disposedFlag) != 0 ||
                    !_runtime.NeedsFrame)
                {
                    return;
                }

                _displayLink.RequestFrame();
            });
        });

        var textOverlay = new IosTextInputOverlay(this, _displayLink.RequestFrame, _metalView);
        _overlayCoordinator = new NativeTextInputOverlayCoordinator(_runtime.Controller, textOverlay);
        textOverlay.AttachCoordinator(_overlayCoordinator);
        _touchRecognizer = new TouchScrollGestureRecognizer(_runtime.Controller, _overlayCoordinator);
        _accessibility = new IosAccessibilityProjection(_metalView, _runtime.Controller, _displayLink.RequestFrame);
        _runtime.Controller.SetAccessibilityNotificationHandler(_accessibility.NotifyChanged);
        // Wait for the Metal child to acquire the new screen scale before resuming.
        _metalView.EmbeddedRuntime = _runtime;
        _metalView.EmbeddedWindowChanged = SyncLifecyclePause;
        _metalView.AttachHost(_runtime.Controller, _touchRecognizer, _displayLink, _accessibility);

        _bgObserver = UIApplication.Notifications.ObserveDidEnterBackground((_, _) =>
        {
            _appBackgrounded = true;
            _touchRecognizer.Reset();
            SyncLifecyclePause();
        });
        _fgObserver = UIApplication.Notifications.ObserveWillEnterForeground((_, _) =>
        {
            _appBackgrounded = false;
            _metalView.SyncAccessibilityPreferences(renderIfDirty: false);
            SyncLifecyclePause();
        });
        _memObserver = UIApplication.Notifications.ObserveDidReceiveMemoryWarning((_, _) =>
        {
            _runtime.HandleMemoryPressure(MemoryPressureLevel.Critical);
            if (_runtime.NeedsFrame)
            {
                _displayLink.RequestFrame();
            }
        });

        SyncLifecyclePause();
    }

    /// <summary>Creates a brownfield iOS <see cref="RaviaView"/> hosting <typeparamref name="TRoot"/>.</summary>
    public static RaviaView Create<TRoot>(
        CGRect frame,
        Action<RaviaAppBuilder>? configure = null,
        RaviaViewOptions options = default)
        where TRoot : RaviaComponent, new()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create().UseRoot<TRoot>();
        configure?.Invoke(builder);
        return new RaviaView(builder.BuildConfiguration(), frame, options);
    }

    /// <summary>Creates a brownfield iOS <see cref="RaviaView"/> from a pre-built <see cref="RaviaAppConfiguration"/>.</summary>
    public static RaviaView Create(
        RaviaAppConfiguration configuration,
        CGRect frame,
        RaviaViewOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new RaviaView(configuration, frame, options);
    }

    /// <summary>Active <see cref="IRaviaBridge"/> bound to this embedded view.</summary>
    public IRaviaBridge Bridge => _runtime.Bridge;

    /// <summary>Active per-view <see cref="IAppearanceService"/> when configured, or <c>null</c>.</summary>
    public new IAppearanceService? Appearance => _runtime.Appearance;

    /// <summary>Underlying demand-driven <see cref="FrameLoopController"/>.</summary>
    public FrameLoopController Controller => _runtime.Controller;

    /// <summary>Current embedded lifecycle state.</summary>
    public RaviaEmbeddedState State => _runtime.State;

    /// <inheritdoc />
    public override bool Hidden
    {
        get => base.Hidden;
        set
        {
            base.Hidden = value;
            SyncLifecyclePause();
        }
    }

    /// <summary>Explicitly pauses GPU rendering and vsync at 0.0% idle CPU.</summary>
    public void Pause()
    {
        _explicitPaused = true;
        SyncLifecyclePause();
    }

    /// <summary>Resumes GPU rendering and schedules a frame if dirty.</summary>
    public void Resume()
    {
        _explicitPaused = false;
        SyncLifecyclePause();
    }

    /// <inheritdoc />
    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        _underlayContainer.Frame = Bounds;
        _metalView.Frame = Bounds;

        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            _runtime.HandleResize(default);
            return;
        }

        // AutoLayout / SwiftUI views often initialize with CGRect.Empty (0x0) and obtain positive
        // bounds strictly during LayoutSubviews(). Create the Metal surface here once valid.
        if (Window is not null && Bounds.Width > 0 && Bounds.Height > 0)
        {
            EnsureSurfaceCreated();
            _ = _runtime.HandleResize(_metalView.ComputeMetrics());
            if (_runtime.NeedsFrame)
            {
                _displayLink.RequestFrame();
            }
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref _disposedFlag, 1) == 0 && disposing)
        {
            _bgObserver?.Dispose();
            _fgObserver?.Dispose();
            _memObserver?.Dispose();
            _bgObserver = null;
            _fgObserver = null;
            _memObserver = null;

            _accessibility.Dispose();
            _overlayCoordinator.Dispose();
            _displayLink.Dispose();
            _runtime.Dispose();
            _nativeHostBackend.Dispose();
            _metalView.Dispose();
            _underlayContainer.Dispose();
        }

        base.Dispose(disposing);
    }

    private void EnsureSurfaceCreated()
    {
        if (_surface is not null ||
            Volatile.Read(ref _disposedFlag) != 0 ||
            _runtime.GpuContext is null ||
            Window is null ||
            Bounds.Width <= 0 ||
            Bounds.Height <= 0)
        {
            return;
        }

        ViewportMetrics metrics = _metalView.ComputeMetrics();
        if (metrics.LogicalWidth <= 0f || metrics.LogicalHeight <= 0f ||
            metrics.PhysicalWidth == 0u || metrics.PhysicalHeight == 0u)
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

        var renderer = new EmbeddedIosSurfaceRenderer(_runtime.GpuContext, _surface);
        _runtime.AttachSurface(renderer, metrics);
        _metalView.SyncAccessibilityPreferences(renderIfDirty: false);
    }

    private void SyncLifecyclePause()
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        bool shouldPause = _explicitPaused || _appBackgrounded || Window is null || _metalView.Window != Window || Hidden;
        if (shouldPause)
        {
            _displayLink.Pause();
            _runtime.SetPaused(true);
        }
        else
        {
            _runtime.SetPaused(false);
            if (Bounds.Width > 0 && Bounds.Height > 0)
            {
                EnsureSurfaceCreated();
                if (_runtime.NeedsFrame)
                {
                    _displayLink.RequestFrame();
                }
            }
        }
    }

    private void OnAfterMainThreadAction()
    {
        if (Volatile.Read(ref _disposedFlag) == 0 && _runtime is { NeedsFrame: true })
        {
            _displayLink?.RequestFrame();
        }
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

    private sealed class EmbeddedIosSurfaceRenderer(RaviaGpuContext context, RaviaGpuSurface surface) : IFrameRenderer, ISurfaceFramePresenter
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
        public bool SetTransparentSwapchain(bool enabled) => surface.SetTransparentSwapchain(enabled);
        public void GetConfiguredDimensions(out uint physicalWidth, out uint physicalHeight) =>
            surface.GetConfiguredDimensions(out physicalWidth, out physicalHeight);
    }

    private sealed class EmbeddedIosHostContext(RaviaView view, Action onAfterMainThreadAction) : IBridgeHostContext
    {
        private RaviaEmbeddedRuntime? _runtime;
        private IExternalTextureHost? _externalTextures;
        private CancellationToken _shutdownToken = CancellationToken.None;

        public void AttachHostInfrastructure(IExternalTextureHost externalTextures, CancellationToken shutdownToken)
        {
            _externalTextures = externalTextures;
            _shutdownToken = shutdownToken;
        }

        public void AttachRuntime(RaviaEmbeddedRuntime runtime) => _runtime = runtime;

        public nint WindowHandle => view.Window?.Handle.Handle ?? 0;
        public nint ViewHandle => view.Handle.Handle;
        public nint ApplicationHandle => UIApplication.SharedApplication.Handle.Handle;
        public string ApplicationTitle => NSBundle.MainBundle.BundleIdentifier ?? "RaviaView";
        public bool IsMainThread => NSThread.IsMain;
        public CancellationToken ShutdownToken => _runtime?.ShutdownToken ?? _shutdownToken;

        public void PostMainThreadAction(Action action) => CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(action);

        public bool TryPostMainThreadAction(Action action)
        {
            if (ShutdownToken.IsCancellationRequested)
            {
                return false;
            }

            CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                if (!ShutdownToken.IsCancellationRequested)
                {
                    try
                    {
                        action();
                    }
                    finally
                    {
                        onAfterMainThreadAction();
                    }
                }
            });
            return true;
        }

        public void RequestClose() { }

        public void GetLogicalContentSize(out float width, out float height)
        {
            width = (float)view.Bounds.Width;
            height = (float)view.Bounds.Height;
        }

        public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if ((_runtime?.ExternalTextures ?? _externalTextures) is TExtension extTex)
            {
                extension = extTex;
                return true;
            }

            extension = null;
            return false;
        }
    }
}
