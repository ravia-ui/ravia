using Android.Content;
using Android.OS;
using Android.Views;
using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host.Android;

/// <summary>
/// Bare <c>net11.0-android</c> <see cref="Activity"/> base class hosting a Ravia UI <see cref="IRaviaScene"/>
/// inside a <see cref="FrameLayout"/> (<see cref="AndroidVulkanSurfaceView"/> beneath the single lazily
/// pooled <see cref="AndroidTextInputOverlay"/> <c>EditText</c>), with zero <c>AppCompatActivity</c>,
/// zero <c>Microsoft.Maui.Controls</c>, a <c>24 MiB</c> GPU image cache budget, and full Android Vulkan
/// <c>SurfaceDestroyed</c> / <c>SurfaceCreated</c> teardown and recreation safety.
/// </summary>
public abstract class AndroidRaviaActivity : Activity
{
    /// <summary>Default mobile GPU image cache byte budget (<c>24 MiB</c> per <c>doc/05</c>).</summary>
    public const ulong DefaultMobileImageCacheBytes = 24UL * 1024 * 1024;

    private FrameArena? _arena;
    private RaviaGpuContext? _gpuContext;
    private RaviaGpuSurface? _surface;
    private ImageCacheManager? _imageManager;
    private IRaviaBridge? _bridge;
    private IRaviaScene? _scene;
    private FrameLoopController? _controller;
    private AndroidChoreographerDriver? _choreographer;
    private NativeTextInputOverlayCoordinator? _overlayCoordinator;
    private TouchScrollGestureRecognizer? _touchRecognizer;
    private AndroidVulkanSurfaceView? _surfaceView;
    private FrameLayout? _rootLayout;

    /// <summary>Creates the root <see cref="IRaviaScene"/> for this Android activity.</summary>
    protected abstract IRaviaScene CreateScene();

    /// <summary>Optional factory creating platform <see cref="IRaviaBridge"/> services (e.g., <c>MauiEssentialsBridge.CreateDefault</c>).</summary>
    protected virtual Func<IBridgeHostContext, IRaviaBridge>? BridgeFactory => null;

    /// <summary>Optional lazy factory for remote HTTP(S) image fetching.</summary>
    protected virtual Func<IImageFetcher>? ImageFetcherFactory => null;

    /// <summary>Configured mobile GPU image cache byte budget (defaults to <c>24 MiB</c>).</summary>
    protected virtual ulong MaxImageCacheBytes => DefaultMobileImageCacheBytes;

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        if (OperatingSystem.IsAndroidVersionAtLeast(30) && !OperatingSystem.IsAndroidVersionAtLeast(35))
        {
#pragma warning disable CA1422 // Required on Android API 30-34; API 35+ enables edge-to-edge by default.
            Window?.SetDecorFitsSystemWindows(false);
#pragma warning restore CA1422
        }

        _rootLayout = new FrameLayout(this);
        _surfaceView = new AndroidVulkanSurfaceView(
            this,
            OnSurfaceCreated,
            OnSurfaceChanged,
            OnSurfaceDestroyed,
            OnSafeAreaChanged);
        _rootLayout.AddView(
            _surfaceView,
            new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        SetContentView(_rootLayout);

        _arena = new FrameArena();
        _gpuContext = new RaviaGpuContext();
        _imageManager = new ImageCacheManager(_gpuContext, remoteFetcherFactory: ImageFetcherFactory);

        _scene = CreateScene();
        _scene.SetScrollPhysicsProfile(ScrollPhysicsProfile.AndroidSplineFling);

        var hostContext = new AndroidBridgeHostContext(this, _rootLayout);
        _bridge = BridgeFactory is not null ? BridgeFactory(hostContext) : RaviaBridgeServices.Empty;
        _scene.AttachBridge(_bridge);
        _scene.AttachPlatformServices(_gpuContext, clipboard: null, _imageManager);

        float scale = _surfaceView.DpiScale;
        ViewportMetrics initialMetrics = ViewportMetrics.FromLogical(1f, 1f, scale);
        _controller = new FrameLoopController(_scene, _arena, DetachedFrameRenderer.Instance, initialMetrics);
        _controller.SuspendSurface();

        _choreographer = new AndroidChoreographerDriver(_controller);
        _scene.AttachWakeup(() => RunOnUiThread(_choreographer.RequestFrame));

        var textOverlay = new AndroidTextInputOverlay(this, _rootLayout, () => _surfaceView.DpiScale, _choreographer.RequestFrame);
        _overlayCoordinator = new NativeTextInputOverlayCoordinator(_controller, textOverlay);
        textOverlay.AttachCoordinator(_overlayCoordinator);
        _touchRecognizer = new TouchScrollGestureRecognizer(_controller, _overlayCoordinator);
        _surfaceView.AttachRuntime(_touchRecognizer, _choreographer, _controller);
    }

    /// <inheritdoc />
    protected override void OnStart()
    {
        base.OnStart();
        _controller?.HandleLifecycleChanged(AppLifecycleState.Active);
        _choreographer?.RequestFrame();
    }

    /// <inheritdoc />
    protected override void OnStop()
    {
        _touchRecognizer?.Reset();
        _choreographer?.Pause();
        _controller?.HandleLifecycleChanged(AppLifecycleState.Background);
        base.OnStop();
    }

    /// <inheritdoc />
    public override void OnTrimMemory(TrimMemory level)
    {
        base.OnTrimMemory(level);
        if (level == TrimMemory.UiHidden || level >= TrimMemory.Background)
        {
            _controller?.HandleMemoryPressure(MemoryPressureLevel.Critical);
        }
        else if (!OperatingSystem.IsAndroidVersionAtLeast(34))
        {
#pragma warning disable CA1422 // Pre-API-34 running memory pressure levels.
            if (level >= TrimMemory.RunningCritical)
            {
                _controller?.HandleMemoryPressure(MemoryPressureLevel.Critical);
            }
            else if (level >= TrimMemory.RunningLow)
            {
                _controller?.HandleMemoryPressure(MemoryPressureLevel.Warning);
            }
#pragma warning restore CA1422
        }

        if (_controller is { IsDirty: true })
        {
            _choreographer?.RequestFrame();
        }
    }

    /// <inheritdoc />
    protected override void OnDestroy()
    {
        OnSurfaceDestroyed();
        _scene?.DetachWakeup();
        _overlayCoordinator?.Dispose();
        _choreographer?.Dispose();
        (_bridge as IDisposable)?.Dispose();
        _imageManager?.Dispose();
        _gpuContext?.Dispose();
        _arena?.Dispose();
        base.OnDestroy();
    }

    private void OnSurfaceCreated(nint nativeWindow, uint physicalWidth, uint physicalHeight, float dpiScale)
    {
        if (_gpuContext is null || _controller is null || _imageManager is null)
        {
            return;
        }

        var desc = new RaviaSurfaceDesc
        {
            NativeHandlePrimary = nativeWindow,
            NativeHandleSecondary = 0,
            Kind = RaviaSurfaceKind.AndroidNativeWindow,
            PresentMode = RaviaPresentMode.FifoVsync,
            PhysicalWidth = physicalWidth,
            PhysicalHeight = physicalHeight,
            DpiScale = dpiScale,
            Reserved = 0,
        };
        _surface = new RaviaGpuSurface(in desc);
        _surface.SetImageCacheBudget(MaxImageCacheBytes);
        _imageManager.SetTrimGpuCacheHandler(aggressive => _surface?.TrimImageCache(_gpuContext, aggressive));

        var renderer = new SurfaceRendererAdapter(_gpuContext, _surface);
        _controller.ResumeSurface(renderer);
        ViewportMetrics metrics = ViewportMetrics.FromLogical(
            physicalWidth / dpiScale,
            physicalHeight / dpiScale,
            dpiScale,
            _surfaceView?.CurrentSafeArea ?? SafeAreaInsets.Zero);
        _ = _controller.HandleResize(metrics);
        _choreographer?.RequestFrame();
    }

    private void OnSurfaceChanged(uint physicalWidth, uint physicalHeight, float dpiScale)
    {
        if (_controller is null)
        {
            return;
        }

        ViewportMetrics metrics = ViewportMetrics.FromLogical(
            physicalWidth / dpiScale,
            physicalHeight / dpiScale,
            dpiScale,
            _surfaceView?.CurrentSafeArea ?? SafeAreaInsets.Zero);
        _ = _controller.HandleResize(metrics);
        _choreographer?.RequestFrame();
    }

    private void OnSurfaceDestroyed()
    {
        _touchRecognizer?.Reset();
        _choreographer?.Pause();
        _imageManager?.TrimGpuCache(aggressive: true);
        _imageManager?.SetTrimGpuCacheHandler(null);
        _controller?.SuspendSurface();
        _surface?.Dispose();
        _surface = null;
    }

    private void OnSafeAreaChanged(SafeAreaInsets safeArea)
    {
        _controller?.HandleSafeAreaChanged(safeArea);
        _choreographer?.RequestFrame();
    }

    private sealed class DetachedFrameRenderer : IFrameRenderer
    {
        public static DetachedFrameRenderer Instance { get; } = new();
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena) => default;
        public RaviaRenderStats RedrawCached() => default;
    }

    private sealed class SurfaceRendererAdapter(RaviaGpuContext context, RaviaGpuSurface surface) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) => surface.Resize(physicalWidth, physicalHeight);
        public void SetTheme(in ThemePalette palette) => surface.SetTheme(in palette);
        public RaviaRenderStats RenderFrame(FrameArena arena) => surface.RenderFrame(context, arena);
        public bool ComputeLayoutOnly(FrameArena arena) { context.ComputeLayout(arena); return true; }
        public RaviaRenderStats RedrawCached() => surface.RedrawCached();
        public bool TryRedrawCached(out RaviaRenderStats stats) => surface.TryRedrawCached(out stats);
    }

    private sealed class AndroidBridgeHostContext(Activity activity, View rootView) : IBridgeHostContext
    {
        public nint WindowHandle => activity.Window?.Handle ?? 0;
        public nint ViewHandle => rootView.Handle;
        public nint ApplicationHandle => activity.Application?.Handle ?? 0;
        public string ApplicationTitle => activity.PackageName ?? "RaviaApp";
        public bool IsMainThread => Looper.MyLooper() == Looper.MainLooper;
        public void PostMainThreadAction(Action action) => activity.RunOnUiThread(action);
        public void RequestClose() => activity.Finish();
        public void GetLogicalContentSize(out float width, out float height)
        {
            float scale = activity.Resources?.DisplayMetrics?.Density is > 0f and float d ? d : 1f;
            width = rootView.Width / scale;
            height = rootView.Height / scale;
        }
    }
}
