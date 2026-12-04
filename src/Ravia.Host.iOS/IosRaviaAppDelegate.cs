using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host.iOS;

/// <summary>
/// Bare <c>net11.0-ios</c> <see cref="UIApplicationDelegate"/> base class hosting a Ravia UI
/// <see cref="IRaviaScene"/> on a <see cref="CoreAnimation.CAMetalLayer"/> with zero <c>Microsoft.Maui.Controls</c>,
/// a <c>24 MiB</c> mobile GPU image cache budget, background memory purging, and a single pooled
/// <see cref="UITextField"/> overlay.
/// </summary>
public abstract class IosRaviaAppDelegate : UIApplicationDelegate
{
    /// <summary>Default mobile GPU image cache byte budget (<c>24 MiB</c> per <c>doc/05</c>).</summary>
    public const ulong DefaultMobileImageCacheBytes = 24UL * 1024 * 1024;

    /// <summary>Default mobile offscreen <c>&lt;GpuViewport&gt;</c> VRAM budget (<c>32 MiB</c>).</summary>
    public const ulong DefaultMobileViewportBytes = 32UL * 1024 * 1024;

    /// <summary>Default mobile <c>&lt;Video&gt;</c> GPU YUV texture VRAM budget (<c>32 MiB</c>).</summary>
    public const ulong DefaultMobileVideoBytes = 32UL * 1024 * 1024;

    private FrameArena? _arena;
    private RaviaGpuContext? _gpuContext;
    private RaviaGpuSurface? _surface;
    private GpuViewportManager? _viewportManager;
    private VideoManager? _videoManager;
    private NativeHostManager? _nativeHostManager;
    private IosNativeHostBackend? _nativeHostBackend;
    private ImageCacheManager? _imageManager;
    private IRaviaBridge? _bridge;
    private IRaviaScene? _scene;
    private FrameLoopController? _controller;
    private UIView? _rootView;
    private UIView? _underlayContainer;
    private IosMetalView? _metalView;
    private IosDisplayLinkDriver? _displayLink;
    private NativeTextInputOverlayCoordinator? _overlayCoordinator;
    private TouchScrollGestureRecognizer? _touchRecognizer;
    private IosAccessibilityProjection? _accessibility;
    private RaviaUiSynchronizationContext? _uiSyncContext;
    private CancellationTokenSource? _shutdownCts;

    /// <inheritdoc />
    public override UIWindow? Window { get; set; }

    /// <summary>Creates the root <see cref="IRaviaScene"/> for this iOS application.</summary>
    protected abstract IRaviaScene CreateScene();

    /// <summary>Optional factory creating platform <see cref="IRaviaBridge"/> services (e.g., <c>MauiEssentialsBridge.CreateDefault</c>).</summary>
    protected virtual Func<IBridgeHostContext, IRaviaBridge>? BridgeFactory => null;

    /// <summary>Optional lazy factory for remote HTTP(S) image fetching.</summary>
    protected virtual Func<IImageFetcher>? ImageFetcherFactory => null;

    /// <summary>Configured mobile GPU image cache byte budget (defaults to <c>24 MiB</c>).</summary>
    protected virtual ulong MaxImageCacheBytes => DefaultMobileImageCacheBytes;

    /// <summary>Configured mobile offscreen <c>&lt;GpuViewport&gt;</c> VRAM budget (defaults to <c>32 MiB</c>).</summary>
    protected virtual ulong MaxViewportBytes => DefaultMobileViewportBytes;

    /// <summary>Configured mobile <c>&lt;Video&gt;</c> GPU YUV texture VRAM budget (defaults to <c>32 MiB</c>).</summary>
    protected virtual ulong MaxVideoBytes => DefaultMobileVideoBytes;

    /// <summary>Optional factory creating an <see cref="IVideoPlayerFactory"/> (e.g., <c>RaviaVideo.CreateDefaultFactory</c>).</summary>
    protected virtual Func<IVideoPlayerFactory>? VideoPlayerFactory => null;

    /// <inheritdoc />
    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        // When UIApplicationSceneManifest is declared (required on iOS 27+), UIKit invokes
        // IosRaviaSceneDelegate.WillConnect immediately after FinishedLaunching.
        if (application.ConnectedScenes.AnyObject is UIWindowScene existingScene)
        {
            _ = AttachWindowScene(existingScene, application);
        }

        return true;
    }

    internal UIWindow AttachWindowScene(UIWindowScene windowScene, UIApplication application)
    {
        if (Window is not null)
        {
            return Window;
        }

        Window = new UIWindow(windowScene);
        _rootView = new UIView(Window.Bounds)
        {
            BackgroundColor = UIColor.Black,
            AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
        };
        _underlayContainer = new UIView(_rootView.Bounds)
        {
            BackgroundColor = UIColor.Clear,
            ClipsToBounds = true,
            UserInteractionEnabled = false,
            AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
        };
        _metalView = new IosMetalView(_rootView.Bounds)
        {
            AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
        };
        _rootView.AddSubview(_underlayContainer);
        _rootView.AddSubview(_metalView);
        var rootController = new UIViewController { View = _rootView };
        Window.RootViewController = rootController;
        Window.MakeKeyAndVisible();

        ViewportMetrics initialMetrics = _metalView.ComputeMetrics();
        _arena = new FrameArena();
        _gpuContext = new RaviaGpuContext();
        var desc = new RaviaSurfaceDesc
        {
            NativeHandlePrimary = _metalView.MetalLayerHandle,
            NativeHandleSecondary = 0,
            Kind = RaviaSurfaceKind.CoreAnimationLayer,
            PresentMode = RaviaPresentMode.FifoVsync,
            PhysicalWidth = initialMetrics.PhysicalWidth,
            PhysicalHeight = initialMetrics.PhysicalHeight,
            DpiScale = initialMetrics.DpiScale,
            Reserved = 0,
        };
        _surface = new RaviaGpuSurface(in desc);
        _surface.SetImageCacheBudget(MaxImageCacheBytes);
        _surface.SetViewportBudget(MaxViewportBytes);
        _surface.SetVideoBudget(MaxVideoBytes);
        _viewportManager = new GpuViewportManager(_surface);
        _videoManager = new VideoManager(_surface, VideoPlayerFactory?.Invoke());
        _nativeHostBackend = new IosNativeHostBackend(_underlayContainer, _metalView);
        _nativeHostManager = new NativeHostManager(_nativeHostBackend);
        _imageManager = new ImageCacheManager(_gpuContext, remoteFetcherFactory: ImageFetcherFactory);
        _imageManager.SetTrimGpuCacheHandler(aggressive => _surface.TrimImageCache(_gpuContext, aggressive));

        _scene = CreateScene();
        var hostContext = new IosBridgeHostContext(Window, _rootView, application);
        _bridge = BridgeFactory is not null ? BridgeFactory(hostContext) : RaviaBridgeServices.Empty;
        _scene.AttachBridge(_bridge);
        _scene.AttachPlatformServices(_gpuContext, clipboard: null, _imageManager);
        _scene.AttachViewportManager(_viewportManager);
        _scene.AttachVideoManager(_videoManager);
        _scene.AttachNativeHostManager(_nativeHostManager);

        var renderer = new SurfaceRendererAdapter(_gpuContext, _surface);
        _controller = new FrameLoopController(_scene, _arena, renderer, initialMetrics);
        _displayLink = new IosDisplayLinkDriver(_controller);
        _scene.AttachWakeup(() => InvokeOnMainThread(_displayLink.RequestFrame));

        var textOverlay = new IosTextInputOverlay(_rootView, _displayLink.RequestFrame);
        _overlayCoordinator = new NativeTextInputOverlayCoordinator(_controller, textOverlay);
        textOverlay.AttachCoordinator(_overlayCoordinator);
        _touchRecognizer = new TouchScrollGestureRecognizer(_controller, _overlayCoordinator);
        _accessibility = new IosAccessibilityProjection(_metalView, _controller, _displayLink.RequestFrame);
        _controller.SetAccessibilityNotificationHandler(_accessibility.NotifyChanged);

        _metalView.AttachHost(_controller, _touchRecognizer, _displayLink, _accessibility);
        IRaviaDiagnosticsSession? diagSession = null;
        if (RaviaDiagnosticsRegistry.IsSupported)
        {
            diagSession = RaviaDiagnosticsRegistry.TryAttach(
                _controller,
                new IosDiagnosticsDispatcher(this),
                new RaviaDiagnosticsHostOptions(hostContext.ApplicationTitle));
        }

        _shutdownCts = new CancellationTokenSource();
        _uiSyncContext = new RaviaUiSynchronizationContext(
            action =>
            {
                if (_shutdownCts is { IsCancellationRequested: true } || _controller is null)
                {
                    return false;
                }

                BeginInvokeOnMainThread(() =>
                {
                    if (_shutdownCts is { IsCancellationRequested: true } || _controller is null)
                    {
                        return;
                    }

                    if (_uiSyncContext is not null && !ReferenceEquals(SynchronizationContext.Current, _uiSyncContext))
                    {
                        SynchronizationContext.SetSynchronizationContext(_uiSyncContext);
                    }

                    try
                    {
                        action();
                    }
                    finally
                    {
                        if (_controller is { IsDirty: true } or { HasActiveAnimations: true })
                        {
                            _displayLink?.RequestFrame();
                        }
                    }
                });
                return true;
            },
            static () => NSThread.IsMain,
            _shutdownCts.Token,
            diagSession is null ? null : diagSession.RecordRuntimeError);
        SynchronizationContext.SetSynchronizationContext(_uiSyncContext);

        _displayLink.RequestFrame();
        return Window;
    }

    internal void HandleDidEnterBackground()
    {
        _touchRecognizer?.Reset();
        _displayLink?.Pause();
        _controller?.HandleLifecycleChanged(AppLifecycleState.Background);
    }

    internal void HandleWillEnterForeground()
    {
        _controller?.HandleLifecycleChanged(AppLifecycleState.Active);
        _displayLink?.RequestFrame();
    }

    /// <inheritdoc />
    public override void DidEnterBackground(UIApplication application) => HandleDidEnterBackground();

    /// <inheritdoc />
    public override void WillEnterForeground(UIApplication application) => HandleWillEnterForeground();

    /// <inheritdoc />
    public override void ReceiveMemoryWarning(UIApplication application)
    {
        _controller?.HandleMemoryPressure(MemoryPressureLevel.Critical);
        if (_controller is { IsDirty: true })
        {
            _displayLink?.RequestFrame();
        }
    }

    /// <inheritdoc />
    public override void WillTerminate(UIApplication application)
    {
        _shutdownCts?.Cancel();
        _controller?.ReleaseDiagnosticsResources();
        _scene?.DetachWakeup();
        _scene?.AttachNativeHostManager(null);
        _scene?.AttachVideoManager(null);
        _scene?.AttachViewportManager(null);
        _accessibility?.Dispose();
        _overlayCoordinator?.Dispose();
        _displayLink?.Dispose();
        (_bridge as IDisposable)?.Dispose();
        _nativeHostManager?.Dispose();
        _nativeHostBackend?.Dispose();
        _videoManager?.Dispose();
        _viewportManager?.Dispose();
        _imageManager?.Dispose();
        _surface?.Dispose();
        _gpuContext?.Dispose();
        _arena?.Dispose();
        _shutdownCts?.Dispose();
        _shutdownCts = null;
        _uiSyncContext = null;
    }

    private sealed class SurfaceRendererAdapter(RaviaGpuContext context, RaviaGpuSurface surface) : IFrameRenderer
    {
        private ThemePalette _activePalette;
        private bool _hasPalette;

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
        public RaviaRenderStats RedrawCached()
        {
            if (_hasPalette)
            {
                surface.SetTheme(in _activePalette);
            }

            return surface.RedrawCached();
        }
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

        public RaviaStatus TryCaptureRgba8(
            Span<byte> rgbaOutput,
            out uint physicalWidth,
            out uint physicalHeight,
            out RaviaRenderStats stats) =>
            surface.TryCaptureRgba8(rgbaOutput, out physicalWidth, out physicalHeight, out stats);
    }

    private sealed class IosDiagnosticsDispatcher(IosRaviaAppDelegate owner) : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => true;
        public bool IsUiThread => NSThread.IsMain;

        public bool TryPost(Action callback)
        {
            if (owner._controller is null)
            {
                return false;
            }

            owner.BeginInvokeOnMainThread(() =>
            {
                if (owner._controller is null)
                {
                    return;
                }

                if (owner._uiSyncContext is not null && !ReferenceEquals(SynchronizationContext.Current, owner._uiSyncContext))
                {
                    SynchronizationContext.SetSynchronizationContext(owner._uiSyncContext);
                }

                try
                {
                    callback();
                }
                catch (Exception ex)
                {
                    owner._controller.DiagnosticsSession?.RecordRuntimeError(ex, "IosDiagnosticsDispatcher");
                    throw;
                }
                finally
                {
                    if (owner._controller is { IsDirty: true } or { HasActiveAnimations: true })
                    {
                        owner._displayLink?.RequestFrame();
                    }
                }
            });
            return true;
        }
    }

    private sealed class IosBridgeHostContext(UIWindow window, UIView view, UIApplication app) : IBridgeHostContext
    {
        public nint WindowHandle => window.Handle.Handle;
        public nint ViewHandle => view.Handle.Handle;
        public nint ApplicationHandle => app.Handle.Handle;
        public string ApplicationTitle => NSBundle.MainBundle.BundleIdentifier ?? "RaviaApp";
        public bool IsMainThread => NSThread.IsMain;
        public void PostMainThreadAction(Action action) => CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(action);
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height)
        {
            width = (float)view.Bounds.Width;
            height = (float)view.Bounds.Height;
        }
    }
}
