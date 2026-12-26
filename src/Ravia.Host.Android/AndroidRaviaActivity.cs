using Android.Content;
using Android.Content.Res;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Window;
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
public abstract partial class AndroidRaviaActivity : Activity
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
    private AndroidNativeHostBackend? _nativeHostBackend;
    private ImageCacheManager? _imageManager;
    private IRaviaBridge? _bridge;
    private IRaviaScene? _scene;
    private FrameLoopController? _controller;
    private AndroidChoreographerDriver? _choreographer;
    private NativeTextInputOverlayCoordinator? _overlayCoordinator;
    private TouchScrollGestureRecognizer? _touchRecognizer;
    private AndroidVulkanSurfaceView? _surfaceView;
    private FrameLayout? _underlayContainer;
    private FrameLayout? _rootLayout;
    private IOnBackInvokedCallback? _backInvokedCallback;
    private bool _backCallbackRegistered;
    private AndroidPowerSaveReceiver? _powerSaveReceiver;
    private bool _powerSaveReceiverRegistered;
    private RaviaUiSynchronizationContext? _uiSyncContext;
    private CancellationTokenSource? _shutdownCts;
    private ulong _effectiveImageCacheBytes;
    private ulong _effectiveViewportBytes;
    private ulong _effectiveVideoBytes;
    private DisplayFeatureRect[] _activeDisplayFeatures = Array.Empty<DisplayFeatureRect>();

    /// <summary>
    /// Creates the root <see cref="IRaviaScene"/> for this Android activity when not using
    /// <see cref="ConfigureApp(RaviaAppBuilder)"/>.
    /// </summary>
    protected virtual IRaviaScene? CreateScene() => null;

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

    /// <summary>Optional factory creating an <see cref="IVideoPlayerFactory"/> (e.g., <see cref="AndroidRaviaVideo.CreateDefaultFactory"/>).</summary>
    protected virtual Func<IVideoPlayerFactory>? VideoPlayerFactory => null;

    /// <summary>
    /// Opt-in flag enabling transparent <c>SurfaceView</c> z-order media overlay compositing for
    /// sibling <c>&lt;NativeHost&gt;</c> and DRM <c>&lt;Video&gt;</c> underlays. Defaults to <c>false</c>
    /// so standard apps keep opaque HWC fast-path compositing with zero extra SurfaceFlinger blending cost.
    /// </summary>
    protected virtual bool EnableNativeHostUnderlay => false;

    /// <inheritdoc />
    public override bool DispatchKeyEvent(global::Android.Views.KeyEvent? e)
    {
        if (AndroidVulkanSurfaceView.FilterKey(_controller, e)) return true;
        return base.DispatchKeyEvent(e);
    }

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

        _shutdownCts = new CancellationTokenSource();
        _androidHooks = new AndroidHostHooks(this, savedInstanceState);
        RaviaAppConfiguration? appConfig = TryBuildAppConfiguration();
        InitializeRestorationAndBackgroundTasks(savedInstanceState, appConfig);
        bool enableUnderlay = EnableNativeHostUnderlay || (appConfig?.EnableNativeHostUnderlay ?? false);
        _effectiveImageCacheBytes = appConfig is { MaxImageCacheBytes: > 0 } ? appConfig.MaxImageCacheBytes : MaxImageCacheBytes;
        _effectiveViewportBytes = appConfig is { MaxViewportBytes: > 0 } ? appConfig.MaxViewportBytes : MaxViewportBytes;
        _effectiveVideoBytes = appConfig is { MaxVideoBytes: > 0 } ? appConfig.MaxVideoBytes : MaxVideoBytes;
        ulong stagingBudget = appConfig is { MaxExternalTextureStagingBytes: > 0 }
            ? appConfig.MaxExternalTextureStagingBytes
            : ExternalTextureHost.DefaultMobileStagingBytes;

        _rootLayout = new FrameLayout(this);
        if (enableUnderlay)
        {
            _underlayContainer = new FrameLayout(this)
            {
                Visibility = ViewStates.Invisible,
            };
            _rootLayout.AddView(
                _underlayContainer,
                new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        }

        _surfaceView = new AndroidVulkanSurfaceView(
            this,
            OnSurfaceCreated,
            OnSurfaceChanged,
            OnSurfaceDestroyed,
            OnSafeAreaChanged);
        if (enableUnderlay)
        {
            _surfaceView.ConfigureUnderlay();
        }

        _rootLayout.AddView(
            _surfaceView,
            new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        SetContentView(_rootLayout);

        _arena = new FrameArena();
        _gpuContext = new RaviaGpuContext();
        _viewportManager = new GpuViewportManager();

        var hostContext = new AndroidBridgeHostContext(this, _rootLayout, _androidHooks, _shutdownCts.Token);
        _externalTextures = new ExternalTextureHost(hostContext.TryPostMainThreadAction, stagingBudget);
        hostContext.AttachExternalTextureHost(_externalTextures);
        hostContext.AttachRestorationHostSource(_restorationSource);

        Func<IImageFetcher>? imageFetcherFactory = ImageFetcherFactory;
        Func<IVideoPlayerFactory>? videoPlayerFactory = VideoPlayerFactory;
        INativeHostBackend? nativeHostBackend = null;

        appConfig ??= RaviaAppConfiguration.TryCreateDefaultGeneratedPluginsConfiguration(imageFetcherFactory, videoPlayerFactory);

        if (appConfig is not null)
        {
            RaviaBridgeServices bridgeServices = RaviaAppConfiguration.ResolveBridgeServices(BridgeFactory, hostContext);
            bridgeServices.RegisterOrUpdateDefault<IAccessibilityAnnouncer>(() => new AndroidAccessibilityAnnouncer(hostContext, this));
            bridgeServices.RegisterDefaultIfMissing<IAppDirectories>(() => new AndroidAppDirectories(this));
            RegisterDefaultD3cBridgeServices(bridgeServices, appConfig);
            RaviaPluginContext pluginContext = appConfig.ApplyToHost(
                hostContext,
                bridgeServices,
                _externalTextures,
                _pluginDisposables,
                imageFetcherFactory,
                videoPlayerFactory);
            _bridge = bridgeServices;
            imageFetcherFactory = pluginContext.ImageFetcherFactory ?? imageFetcherFactory;
            videoPlayerFactory = pluginContext.VideoPlayerFactory ?? videoPlayerFactory;
            nativeHostBackend = pluginContext.NativeHostBackend;
        }
        else if (BridgeFactory is not null)
        {
            _bridge = BridgeFactory(hostContext);
            if (_bridge is RaviaBridgeServices rbs)
            {
                rbs.RegisterOrUpdateDefault<IExternalTextureHost>(_externalTextures, ownsLifetime: false);
                rbs.RegisterOrUpdateDefault<IAccessibilityAnnouncer>(() => new AndroidAccessibilityAnnouncer(hostContext, this));
                rbs.RegisterDefaultIfMissing<IAppDirectories>(() => new AndroidAppDirectories(this));
                RegisterDefaultD3cBridgeServices(rbs, appConfig: null);
            }
        }
        else
        {
            var bridgeServices = new RaviaBridgeServices();
            bridgeServices.RegisterOrUpdateDefault<IExternalTextureHost>(_externalTextures, ownsLifetime: false);
            bridgeServices.RegisterOrUpdateDefault<IAccessibilityAnnouncer>(() => new AndroidAccessibilityAnnouncer(hostContext, this));
            bridgeServices.RegisterDefaultIfMissing<IAppDirectories>(() => new AndroidAppDirectories(this));
            RegisterDefaultD3cBridgeServices(bridgeServices, appConfig: null);
            _bridge = bridgeServices;
        }

        _videoManager = new VideoManager(backend: null, videoPlayerFactory?.Invoke());
        // D23: always created so interactive overlays (e.g. WebView) work without the true-underlay opt-in.
        _nativeHostBackend = new AndroidNativeHostBackend(_rootLayout, _underlayContainer, () => _surfaceView.DpiScale);

        _nativeHostManager = new NativeHostManager(nativeHostBackend ?? _nativeHostBackend);
        _imageManager = new ImageCacheManager(_gpuContext, remoteFetcherFactory: imageFetcherFactory);

        if (appConfig is not null && appConfig.TryGetHostExtension<IRaviaScene>(out IRaviaScene? explicitScene))
        {
            _scene = explicitScene;
        }
        else if (appConfig?.RootFactory is not null)
        {
            _scene = ComponentSceneFactory.CreateDeferred(appConfig);
        }
        else
        {
            _scene = CreateScene() ?? throw new InvalidOperationException(
                "AndroidRaviaActivity requires either ConfigureApp(builder => builder.UseRoot<TRoot>()) or overriding CreateScene().");
        }

        if (appConfig?.FocusRingMode is FocusRingMode mode)
        {
            _scene.ConfigureFocusRingMode(mode);
        }

        _scene.SetScrollPhysicsProfile(ScrollPhysicsProfile.AndroidSplineFling);
        _scene.AttachBridge(_bridge);
        _scene.AttachPlatformServices(_gpuContext, clipboard: null, _imageManager);
        _scene.AttachViewportManager(_viewportManager);
        _scene.AttachVideoManager(_videoManager);
        _scene.AttachNativeHostManager(_nativeHostManager);
        ComponentSceneFactory.MountDeferredRootIfPending(_scene);

        float scale = _surfaceView.DpiScale;
        _activeDisplayFeatures = CopyDisplayFeatures(_androidHooks.DisplayFeatures);
        ViewportMetrics initialMetrics = ViewportMetrics
            .FromLogical(1f, 1f, scale, initialModality: InputModality.Touch)
            .WithDisplayFeatures(_activeDisplayFeatures);
        _controller = new FrameLoopController(_scene, _arena, DetachedFrameRenderer.Instance, initialMetrics) { HostNativeHosts = _nativeHostManager };
        _ = _controller.SetRenderCapabilities(RenderCapabilities.StandardGpu);
        if (nativeHostBackend is null)
        {
            _controller.NativeOverlaySink = _nativeHostBackend;
        }
        AccessibilityPreferences initialPrefs = QueryAndroidAccessibilityPreferences();
        _ = _controller.UpdateAccessibilityPreferences(in initialPrefs, renderIfDirty: false);
        _controller.SuspendSurface();
        _androidHooks.DisplayFeaturesChanged += OnDisplayFeaturesChanged;

        _choreographer = new AndroidChoreographerDriver(_controller);
        CancellationToken wakeupShutdownToken = _shutdownCts.Token;
        _scene.AttachWakeup(() =>
        {
            if (IsDestroyed || wakeupShutdownToken.IsCancellationRequested)
            {
                return;
            }

            RunOnUiThread(() =>
            {
                if (IsDestroyed ||
                    wakeupShutdownToken.IsCancellationRequested ||
                    _controller is not { IsDirty: true } and not { HasActiveAnimations: true })
                {
                    return;
                }

                _choreographer?.RequestFrame();
            });
        });

        var textOverlay = new AndroidTextInputOverlay(this, _rootLayout, () => _surfaceView.DpiScale, _choreographer.RequestFrame);
        _overlayCoordinator = new NativeTextInputOverlayCoordinator(_controller, textOverlay);
        textOverlay.AttachCoordinator(_overlayCoordinator);
        _touchRecognizer = new TouchScrollGestureRecognizer(_controller, _overlayCoordinator);
        _surfaceView.AttachRuntime(_touchRecognizer, _choreographer, _controller);
        IRaviaDiagnosticsSession? diagSession = null;
        if (RaviaDiagnosticsRegistry.IsSupported)
        {
            diagSession = RaviaDiagnosticsRegistry.TryAttach(
                _controller,
                new AndroidDiagnosticsDispatcher(this),
                new RaviaDiagnosticsHostOptions(hostContext.ApplicationTitle, appConfig?.DiagnosticsPort, appConfig?.DiagnosticsAuthToken));
        }

        _uiSyncContext = new RaviaUiSynchronizationContext(
            action =>
            {
                if (IsDestroyed || _shutdownCts is { IsCancellationRequested: true } || _controller is null)
                {
                    return false;
                }

                RunOnUiThread(() =>
                {
                    if (IsDestroyed || _shutdownCts is { IsCancellationRequested: true } || _controller is null)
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
                            _choreographer?.RequestFrame();
                        }
                    }
                });
                return true;
            },
            static () => Looper.MyLooper() == Looper.MainLooper,
            _shutdownCts.Token,
            diagSession is null ? null : diagSession.RecordRuntimeError);
        SynchronizationContext.SetSynchronizationContext(_uiSyncContext);
        AttachLifecycleCrashHooksAndActiveServices(appConfig);
        InitializeAndroidBackNavigation();
    }

    /// <inheritdoc />
    public override void OnBackPressed()
    {
        if (_controller?.BackBlocked == true) return;
        if (_controller is not null && _controller.HandleBack())
        {
            _choreographer?.RequestFrame();
            return;
        }

#pragma warning disable CA1422 // Required for Android API < 33 back fallback.
        base.OnBackPressed();
#pragma warning restore CA1422
    }

    /// <inheritdoc />
    protected override void OnStart()
    {
        base.OnStart();
        RegisterPowerSaveReceiver();
        _androidHooks?.DispatchStart();
        _controller?.HandleLifecycleChanged(AppLifecycleState.Active);
        _choreographer?.RequestFrame();
    }

    /// <inheritdoc />
    protected override void OnResume()
    {
        base.OnResume();
        _androidHooks?.DispatchResume();
        SyncAndroidAccessibilityPreferences();
    }

    /// <inheritdoc />
    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        SyncAndroidAccessibilityPreferences();
    }

    /// <inheritdoc />
    protected override void OnPause()
    {
        _androidHooks?.DispatchPause();
        base.OnPause();
    }

    /// <inheritdoc />
    protected override void OnStop()
    {
        UnregisterPowerSaveReceiver();
        _touchRecognizer?.Reset();
        _choreographer?.Pause();
        _controller?.HandleLifecycleChanged(AppLifecycleState.Background);
        _androidHooks?.DispatchStop();
        base.OnStop();
    }

    /// <inheritdoc />
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (intent is not null)
        {
            Intent = intent;
        }

        _androidHooks?.DispatchNewIntent(intent);
    }

    /// <inheritdoc />
    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (_androidHooks is not null && _androidHooks.DispatchActivityResult(requestCode, resultCode, data))
        {
            return;
        }

#pragma warning disable CA1422 // Bare Android.App.Activity result dispatch (zero AppCompatActivity).
        base.OnActivityResult(requestCode, resultCode, data);
#pragma warning restore CA1422
    }

    /// <inheritdoc />
    public override void OnRequestPermissionsResult(
        int requestCode,
        string[] permissions,
        global::Android.Content.PM.Permission[] grantResults)
    {
        _androidHooks?.DispatchPermissionResult(requestCode, permissions, grantResults);
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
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
        _shutdownCts?.Cancel();
        UnregisterPowerSaveReceiver();
        _powerSaveReceiver?.Dispose();
        _powerSaveReceiver = null;
        DisposeLifecycleD3c();
        _controller?.ReleaseDiagnosticsResources();
        if (_controller is not null)
        {
            _controller.CanHandleBackChanged -= OnCanHandleBackChanged;
        }

        SyncAndroidBackInvokedRegistration(false);
        // Not disposed: Android does not cancel back events that are already queued, and calling the callback without its .NET
        // peer recurses until the stack overflows. The handlers ignore calls once the activity is destroyed.
        _backInvokedCallback = null;
        // D4 5-stage teardown: unmount scene while plugins/GPU are live, then dispose plugins/bridge/ExternalTextureHost, then GPU surface.
        _scene?.UnmountScene();
        _scene?.DetachWakeup();
        _scene?.AttachNativeHostManager(null);
        _scene?.AttachVideoManager(null);
        _scene?.AttachViewportManager(null);
        _scene?.AttachBridge(null);
        _overlayCoordinator?.Dispose();
        _choreographer?.Dispose();
        if (_androidHooks is not null)
        {
            _androidHooks.DisplayFeaturesChanged -= OnDisplayFeaturesChanged;
        }

        _androidHooks?.DispatchDestroy();
        DisposePluginsAndExternalTextures();
        _androidHooks?.Dispose();
        _androidHooks = null;
        OnSurfaceDestroyed();
        _nativeHostManager?.Dispose();
        _nativeHostBackend?.Dispose();
        _videoManager?.Dispose();
        _viewportManager?.Dispose();
        _imageManager?.Dispose();
        _gpuContext?.Dispose();
        _arena?.Dispose();
        _shutdownCts?.Dispose();
        _shutdownCts = null;
        _uiSyncContext = null;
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
            Flags = _surfaceView?.GetWindowFlags(_controller, _nativeHostBackend) ?? RaviaSurfaceFlags.None,
        };
        _surface = new RaviaGpuSurface(in desc);
        if (_nativeHostBackend is not null) _nativeHostBackend.RequiresLowerSurface = _surface.RequiresLowerSurface;
        _surface.SetImageCacheBudget(_effectiveImageCacheBytes);
        _surface.SetViewportBudget(_effectiveViewportBytes);
        _surface.SetVideoBudget(_effectiveVideoBytes);
        _viewportManager?.RebindBackend(_surface);
        _videoManager?.RebindBackend(_surface);
        _imageManager.SetTrimGpuCacheHandler(aggressive => _surface?.TrimImageCache(_gpuContext, aggressive));

        var renderer = new SurfaceRendererAdapter(_gpuContext, _surface);
        _controller.ResumeSurface(renderer);
        ViewportMetrics metrics = ViewportMetrics.FromLogical(
            physicalWidth / dpiScale,
            physicalHeight / dpiScale,
            dpiScale,
            _surfaceView?.CurrentSafeArea ?? SafeAreaInsets.Zero,
            InputModality.Touch)
            .WithDisplayFeatures(_activeDisplayFeatures);
        _ = _controller.ResizeSurface(metrics, force: true);
        _choreographer?.RequestFrame();
    }

    private void OnSurfaceChanged(uint physicalWidth, uint physicalHeight, float dpiScale)
    {
        if (_controller is null)
        {
            return;
        }

        if (physicalWidth == 0 || physicalHeight == 0)
        {
            _controller.HandleResize(default);
            return;
        }

        ViewportMetrics metrics = ViewportMetrics.FromLogical(
            physicalWidth / dpiScale,
            physicalHeight / dpiScale,
            dpiScale,
            _surfaceView?.CurrentSafeArea ?? SafeAreaInsets.Zero,
            InputModality.Touch)
            .WithDisplayFeatures(_activeDisplayFeatures);
        _ = _controller.HandleResize(metrics);
        _choreographer?.RequestFrame();
    }

    private void OnDisplayFeaturesChanged(IReadOnlyList<DisplayFeatureRect> features)
    {
        DisplayFeatureRect[] snapshot = CopyDisplayFeatures(features);
        RunOnUiThread(() =>
        {
            if (IsDestroyed || _controller is null)
            {
                return;
            }

            _activeDisplayFeatures = snapshot;
            _ = _controller.UpdateDisplayFeatures(_activeDisplayFeatures);
            _choreographer?.RequestFrame();
        });
    }

    private static DisplayFeatureRect[] CopyDisplayFeatures(IReadOnlyList<DisplayFeatureRect>? features)
    {
        if (features is null || features.Count == 0)
        {
            return Array.Empty<DisplayFeatureRect>();
        }

        var copy = new DisplayFeatureRect[features.Count];
        for (int i = 0; i < features.Count; i++)
        {
            copy[i] = features[i];
        }

        return copy;
    }

    private AccessibilityPreferences QueryAndroidAccessibilityPreferences()
    {
        Configuration? cfg = Resources?.Configuration;
        bool isDark = cfg is not null && (cfg.UiMode & UiMode.NightMask) == UiMode.NightYes;
        float fontScale = cfg is not null && float.IsFinite(cfg.FontScale) && cfg.FontScale > 0f
            ? Math.Clamp(cfg.FontScale, 0.5f, 4.0f)
            : 1f;

        bool reduceMotion = false;
        bool reduceTransparency = false;
        bool highContrast = false;
        bool invertColors = false;

        ContentResolver? resolver = ContentResolver;
        if (resolver is not null)
        {
            try
            {
                float animScale = Settings.Global.GetFloat(resolver, Settings.Global.AnimatorDurationScale, 1f);
                reduceMotion = animScale <= 0f;
            }
            catch
            {
                // Ignore restricted Settings queries.
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                try
                {
                    // Check explicit developer/accessibility "disable_window_blurs" setting rather than
                    // WindowManager.IsCrossWindowBlurEnabled so Android emulators do not false-positive degrade glass.
                    reduceTransparency = Settings.Global.GetInt(resolver, "disable_window_blurs", 0) != 0;
                }
                catch
                {
                    // Ignore restricted Settings queries.
                }
            }

            try
            {
                highContrast = Settings.Secure.GetInt(resolver, "high_text_contrast_enabled", 0) != 0;
            }
            catch
            {
                // Ignore restricted Settings queries.
            }

            try
            {
                invertColors = Settings.Secure.GetInt(resolver, Settings.Secure.AccessibilityDisplayInversionEnabled, 0) != 0;
            }
            catch
            {
                // Ignore restricted Settings queries.
            }
        }

        bool lowPowerMode = false;
        try
        {
            if (GetSystemService(PowerService) is PowerManager powerManager)
            {
                lowPowerMode = powerManager.IsPowerSaveMode;
            }
        }
        catch
        {
            // Ignore restricted PowerManager queries.
        }

        return new AccessibilityPreferences(
            prefersReducedMotion: reduceMotion,
            prefersReducedTransparency: reduceTransparency,
            prefersHighContrast: highContrast,
            invertColors: invertColors,
            systemColorScheme: isDark ? SystemColorScheme.Dark : SystemColorScheme.Light,
            osTextScale: fontScale,
            lowPowerMode: lowPowerMode);
    }

    private void RegisterPowerSaveReceiver()
    {
        if (_powerSaveReceiverRegistered || IsDestroyed)
        {
            return;
        }

        _powerSaveReceiver ??= new AndroidPowerSaveReceiver(OnPowerSaveModeChanged);
        using var filter = new IntentFilter(PowerManager.ActionPowerSaveModeChanged);
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                _ = RegisterReceiver(_powerSaveReceiver, filter, ReceiverFlags.NotExported);
            }
            else
            {
#pragma warning disable CA1422 // Pre-API-33 BroadcastReceiver registration without ReceiverFlags.
                _ = RegisterReceiver(_powerSaveReceiver, filter);
#pragma warning restore CA1422
            }

            _powerSaveReceiverRegistered = true;
        }
        catch
        {
            // Ignore restricted BroadcastReceiver registration.
        }
    }

    private void UnregisterPowerSaveReceiver()
    {
        if (!_powerSaveReceiverRegistered || _powerSaveReceiver is null)
        {
            return;
        }

        _powerSaveReceiverRegistered = false;
        try
        {
            UnregisterReceiver(_powerSaveReceiver);
        }
        catch
        {
            // Ignore already-unregistered receiver during teardown.
        }
    }

    private void OnPowerSaveModeChanged()
    {
        if (IsDestroyed || _controller is null)
        {
            return;
        }

        SyncAndroidAccessibilityPreferences();
    }

    private void SyncAndroidAccessibilityPreferences()
    {
        if (_controller is null)
        {
            return;
        }

        AccessibilityPreferences prefs = QueryAndroidAccessibilityPreferences();
        _ = _controller.UpdateAccessibilityPreferences(in prefs);
        if (_controller.IsDirty)
        {
            _choreographer?.RequestFrame();
        }
    }

    private void OnSurfaceDestroyed()
    {
        _touchRecognizer?.Reset();
        _choreographer?.Pause();
        _imageManager?.TrimGpuCache(aggressive: true);
        _imageManager?.SetTrimGpuCacheHandler(null);
        RaviaGpuSurface? oldSurface = _surface;
        try
        {
            _viewportManager?.RebindBackend(null);
            _videoManager?.RebindBackend(null);
        }
        finally
        {
            _controller?.SuspendSurface();
            oldSurface?.Dispose();
            if (oldSurface is not null)
            {
                _viewportManager?.NotifyBackendDisposed(oldSurface);
            }

            _surface = null;
            if (_nativeHostBackend is not null) _nativeHostBackend.RequiresLowerSurface = false;
        }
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

    private sealed class SurfaceRendererAdapter(RaviaGpuContext context, RaviaGpuSurface surface) : IFrameRenderer, ISurfaceFramePresenter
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

    private sealed class AndroidDiagnosticsDispatcher(AndroidRaviaActivity owner) : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => true;
        public bool IsUiThread => Looper.MyLooper() == Looper.MainLooper;

        public bool TryPost(Action callback)
        {
            if (owner.IsDestroyed || owner._controller is null)
            {
                return false;
            }

            owner.RunOnUiThread(() =>
            {
                if (owner.IsDestroyed || owner._controller is null)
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
                    owner._controller.DiagnosticsSession?.RecordRuntimeError(ex, "AndroidDiagnosticsDispatcher");
                    throw;
                }
                finally
                {
                    if (owner._controller is { IsDirty: true } or { HasActiveAnimations: true })
                    {
                        owner._choreographer?.RequestFrame();
                    }
                }
            });
            return true;
        }
    }

    private sealed class AndroidBridgeHostContext(
        Activity activity,
        View rootView,
        AndroidHostHooks hooks,
        CancellationToken shutdownToken) : IBridgeHostContext
    {
        private IExternalTextureHost? _externalTextureHost;
        private IRestorationHostSource? _restorationHostSource;

        public void AttachExternalTextureHost(IExternalTextureHost? host) => _externalTextureHost = host;

        public void AttachRestorationHostSource(IRestorationHostSource? source) => _restorationHostSource = source;

        public nint WindowHandle => activity.Window?.Handle ?? 0;
        public nint ViewHandle => rootView.Handle;
        public nint ApplicationHandle => activity.Application?.Handle ?? 0;
        public string ApplicationTitle => activity.PackageName ?? "RaviaApp";
        public bool IsMainThread => Looper.MyLooper() == Looper.MainLooper;
        public CancellationToken ShutdownToken => shutdownToken;

        public void PostMainThreadAction(Action action) => activity.RunOnUiThread(action);

        public bool TryPostMainThreadAction(Action action)
        {
            if (activity.IsDestroyed || shutdownToken.IsCancellationRequested)
            {
                return false;
            }

            activity.RunOnUiThread(() =>
            {
                if (!activity.IsDestroyed && !shutdownToken.IsCancellationRequested)
                {
                    action();
                }
            });
            return true;
        }

        public void RequestClose() => activity.Finish();

        public void GetLogicalContentSize(out float width, out float height)
        {
            float scale = activity.Resources?.DisplayMetrics?.Density is > 0f and float d ? d : 1f;
            width = rootView.Width / scale;
            height = rootView.Height / scale;
        }

        public bool TryGetHostExtension<TExtension>([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (hooks is TExtension androidHooks)
            {
                extension = androidHooks;
                return true;
            }

            if (hooks.Coordinator is TExtension deepLinkSource)
            {
                extension = deepLinkSource;
                return true;
            }

            if (_externalTextureHost is TExtension extTex)
            {
                extension = extTex;
                return true;
            }

            if (_restorationHostSource is TExtension restSrc)
            {
                extension = restSrc;
                return true;
            }

            extension = null;
            return false;
        }
    }
}
