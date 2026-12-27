using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host.iOS;

/// <summary>
/// Bare <c>net11.0-ios</c> <see cref="UIApplicationDelegate"/> base class hosting a Ravia UI
/// <see cref="IRaviaScene"/> on a <see cref="CoreAnimation.CAMetalLayer"/> with zero <c>Microsoft.Maui.Controls</c>,
/// a <c>24 MiB</c> mobile GPU image cache budget, background memory purging, and a single pooled
/// <see cref="UITextField"/> overlay.
/// </summary>
public abstract partial class IosRaviaAppDelegate : UIApplicationDelegate
{
    /// <summary>Default mobile GPU image cache byte budget (<c>24 MiB</c> per <c>doc/05</c>).</summary>
    public const ulong DefaultMobileImageCacheBytes = 24UL * 1024 * 1024;

    /// <summary>Default mobile offscreen <c>&lt;GpuViewport&gt;</c> VRAM budget (<c>32 MiB</c>).</summary>
    public const ulong DefaultMobileViewportBytes = 32UL * 1024 * 1024;

    /// <summary>Default mobile <c>&lt;Video&gt;</c> GPU YUV texture VRAM budget (<c>32 MiB</c>).</summary>
    public const ulong DefaultMobileVideoBytes = 32UL * 1024 * 1024;

    private readonly IosAppleHostHooks _appleHooks = new();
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

    /// <summary>
    /// Creates the root <see cref="IRaviaScene"/> for this iOS application when not using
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

    /// <summary>Optional factory creating an <see cref="IVideoPlayerFactory"/> (e.g., <c>RaviaVideo.CreateDefaultFactory</c>).</summary>
    protected virtual Func<IVideoPlayerFactory>? VideoPlayerFactory => null;

    /// <summary>
    /// Opt-in Extended Dynamic Range (<c>Rgba16Float</c> + <c>kCGColorSpaceExtendedSRGB</c>) on Apple Metal
    /// displays (defaults to <c>false</c>; also enabled when <c>RaviaAppBuilder.UseEdr(true)</c> is configured).
    /// </summary>
    protected virtual bool EnableEdr => false;

    /// <inheritdoc />
    // Not `All`: that keeps the nested enums of NSObject and with them Enum.GetValues(Type), which NativeAOT refuses (IL3050).
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods, typeof(IosRaviaSceneDelegate))]
    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        _shutdownCts ??= new CancellationTokenSource();
        _appleHooks.AttachUiKit(application, Window);
        InitializeBackgroundTasksBeforeLaunchCompletes();

        if (launchOptions is not null &&
            launchOptions.TryGetValue(UIApplication.LaunchOptionsUrlKey, out NSObject? rawUrl) &&
            rawUrl is NSUrl launchUrl &&
            Uri.TryCreate(launchUrl.AbsoluteString, UriKind.Absolute, out Uri? parsedLaunchUri))
        {
            _appleHooks.Coordinator.CaptureInitialOpenUrl(parsedLaunchUri);
        }

        if (launchOptions is not null &&
            launchOptions.TryGetValue(UIApplication.LaunchOptionsRemoteNotificationKey, out NSObject? rawRemote) &&
            rawRemote is NSDictionary remoteUserInfo)
        {
            string? json = SerializeRemoteNotificationPayload(remoteUserInfo, identifier: null, actionIdentifier: null);
            if (!string.IsNullOrEmpty(json))
            {
                _appleHooks.Coordinator.CaptureInitialRemoteNotification(json);
            }
        }

        // When UIApplicationSceneManifest is declared (required on iOS 27+), UIKit invokes
        // IosRaviaSceneDelegate.WillConnect immediately after FinishedLaunching.
        if (application.ConnectedScenes.AnyObject is UIWindowScene existingScene)
        {
            _ = AttachWindowScene(existingScene, application, connectionOptions: null);
        }

        return true;
    }

    /// <inheritdoc />
    public override UISceneConfiguration GetConfiguration(
        UIApplication application,
        UISceneSession connectingSceneSession,
        UISceneConnectionOptions options)
    {
        var config = new UISceneConfiguration("Default Configuration", connectingSceneSession.Role)
        {
            DelegateType = typeof(IosRaviaSceneDelegate),
        };
        return config;
    }

    internal UIWindow AttachWindowScene(
        UIWindowScene windowScene,
        UIApplication application,
        UISceneConnectionOptions? connectionOptions = null,
        string? scenePersistentIdentifier = null,
        NSUserActivity? stateRestorationActivity = null)
    {
        if (Window is not null)
        {
            return Window;
        }

        _shutdownCts ??= new CancellationTokenSource();
        CaptureConnectionOptions(connectionOptions);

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
        _appleHooks.AttachUiKit(application, Window);

        RaviaAppConfiguration? appConfig = GetOrBuildAppConfiguration();
        InitializeRestorationSourceForScene(scenePersistentIdentifier, stateRestorationActivity, appConfig);
        ulong imageBudget = appConfig is { MaxImageCacheBytes: > 0 } ? appConfig.MaxImageCacheBytes : MaxImageCacheBytes;
        ulong viewportBudget = appConfig is { MaxViewportBytes: > 0 } ? appConfig.MaxViewportBytes : MaxViewportBytes;
        ulong videoBudget = appConfig is { MaxVideoBytes: > 0 } ? appConfig.MaxVideoBytes : MaxVideoBytes;
        ulong stagingBudget = appConfig is { MaxExternalTextureStagingBytes: > 0 }
            ? appConfig.MaxExternalTextureStagingBytes
            : ExternalTextureHost.DefaultMobileStagingBytes;

        ViewportMetrics initialMetrics = _metalView.ComputeMetrics();
        bool enableEdr = EnableEdr || (appConfig?.GetEdrEnabled() ?? false);
        _metalView.ConfigureEdr(enableEdr);
        _arena = new FrameArena();
        _gpuContext = new RaviaGpuContext();
        var desc = new RaviaSurfaceDesc
        {
            NativeHandlePrimary = _metalView.MetalLayerHandle,
            NativeHandleSecondary = 0,
            Kind = RaviaSurfaceKind.CoreAnimationLayer,
            PresentMode = RaviaPresentMode.FifoVsync,
            PhysicalWidth = Math.Max(1u, initialMetrics.PhysicalWidth),
            PhysicalHeight = Math.Max(1u, initialMetrics.PhysicalHeight),
            DpiScale = initialMetrics.DpiScale,
            Flags = AppleMaterialPolicy.ResolveSurfaceFlags(enableEdr, edrCapabilityEnabled: true),
        };
        _surface = new RaviaGpuSurface(in desc);
        _surface.SetImageCacheBudget(imageBudget);
        _surface.SetViewportBudget(viewportBudget);
        _surface.SetVideoBudget(videoBudget);
        _viewportManager = new GpuViewportManager(_surface);

        var hostContext = new IosBridgeHostContext(Window, _rootView, application, _appleHooks, _shutdownCts.Token);
        _externalTextures = new ExternalTextureHost(hostContext.TryPostMainThreadAction, stagingBudget);
        hostContext.AttachExternalTextureHost(_externalTextures);
        hostContext.AttachRestorationHostSource(_restorationSource);

        Func<IImageFetcher>? imageFetcherFactory = ImageFetcherFactory;
        Func<IVideoPlayerFactory>? videoPlayerFactory = VideoPlayerFactory;
        INativeHostBackend? nativeHostBackend = null;

        appConfig ??= RaviaAppConfiguration.TryCreateDefaultGeneratedPluginsConfiguration(imageFetcherFactory, videoPlayerFactory);
        AccessibilityPreferences initialPrefs = _metalView.QueryAccessibilityPreferences();
        HostAppearanceCoordinator? pendingCoordinator = null;

        try
        {
            if (appConfig is not null)
            {
                RaviaBridgeServices bridgeServices = RaviaAppConfiguration.ResolveBridgeServices(BridgeFactory, hostContext);
                bridgeServices.RegisterOrUpdateDefault<IAccessibilityAnnouncer>(() => new IosAccessibilityAnnouncer(hostContext));
                bridgeServices.RegisterDefaultIfMissing<IAppDirectories>(static () => new IosAppDirectories());
                RegisterDefaultD3cBridgeServices(bridgeServices, appConfig);
                pendingCoordinator = CreateAppearanceCoordinatorBeforePlugins(appConfig, bridgeServices, initialPrefs.SystemColorScheme);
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
                    rbs.RegisterOrUpdateDefault<IAccessibilityAnnouncer>(() => new IosAccessibilityAnnouncer(hostContext));
                    rbs.RegisterDefaultIfMissing<IAppDirectories>(static () => new IosAppDirectories());
                    RegisterDefaultD3cBridgeServices(rbs, appConfig: null);
                }
            }
            else
            {
                var bridgeServices = new RaviaBridgeServices();
                bridgeServices.RegisterOrUpdateDefault<IExternalTextureHost>(_externalTextures, ownsLifetime: false);
                bridgeServices.RegisterOrUpdateDefault<IAccessibilityAnnouncer>(() => new IosAccessibilityAnnouncer(hostContext));
                bridgeServices.RegisterDefaultIfMissing<IAppDirectories>(static () => new IosAppDirectories());
                RegisterDefaultD3cBridgeServices(bridgeServices, appConfig: null);
                _bridge = bridgeServices;
            }

            _videoManager = new VideoManager(_surface, videoPlayerFactory?.Invoke());
            _nativeHostBackend = new IosNativeHostBackend(_underlayContainer, _metalView);
            _nativeHostManager = new NativeHostManager(nativeHostBackend ?? _nativeHostBackend);
            _imageManager = new ImageCacheManager(_gpuContext, remoteFetcherFactory: imageFetcherFactory);
            _imageManager.SetTrimGpuCacheHandler(aggressive => _surface.TrimImageCache(_gpuContext, aggressive));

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
                    "IosRaviaAppDelegate requires either ConfigureApp(builder => builder.UseRoot<TRoot>()) or overriding CreateScene().");
            }

            if (appConfig?.FocusRingMode is FocusRingMode mode)
            {
                _scene.ConfigureFocusRingMode(mode);
            }

            HostAppearanceCoordinator? coordinatorToAttach = pendingCoordinator;
            pendingCoordinator = null;
            AttachSceneAppearance(coordinatorToAttach, appConfig, _bridge, _scene);
            _scene.AttachPlatformServices(_gpuContext, clipboard: null, _imageManager);
            _scene.AttachViewportManager(_viewportManager);
            _scene.AttachVideoManager(_videoManager);
            _scene.AttachNativeHostManager(_nativeHostManager);
            ComponentSceneFactory.MountDeferredRootIfPending(_scene);

            var renderer = new SurfaceRendererAdapter(_gpuContext, _surface);
            _controller = new FrameLoopController(_scene, _arena, renderer, initialMetrics) { HostNativeHosts = _nativeHostManager };
            BindAppearanceController(_controller);
        }
        catch
        {
            DisposeAppearanceWiring();
            pendingCoordinator?.Dispose();
            throw;
        }
        if (initialMetrics.PhysicalWidth == 0 || initialMetrics.PhysicalHeight == 0) _controller.HandleResize(default);
        if (nativeHostBackend is null)
        {
            _controller.NativeOverlaySink = _nativeHostBackend;
        }

        _displayLink = new IosDisplayLinkDriver(_controller);
        CancellationToken wakeupShutdownToken = _shutdownCts.Token;
        _scene.AttachWakeup(() =>
        {
            if (wakeupShutdownToken.IsCancellationRequested)
            {
                return;
            }

            BeginInvokeOnMainThread(() =>
            {
                if (wakeupShutdownToken.IsCancellationRequested ||
                    _controller is not { IsDirty: true } and not { HasActiveAnimations: true })
                {
                    return;
                }

                _displayLink?.RequestFrame();
            });
        });

        var textOverlay = new IosTextInputOverlay(_rootView, _displayLink.RequestFrame, _metalView);
        _overlayCoordinator = new NativeTextInputOverlayCoordinator(_controller, textOverlay);
        textOverlay.AttachCoordinator(_overlayCoordinator);
        _touchRecognizer = new TouchScrollGestureRecognizer(_controller, _overlayCoordinator);
        _accessibility = new IosAccessibilityProjection(_metalView, _controller, _displayLink.RequestFrame);
        _controller.SetAccessibilityNotificationHandler(_accessibility.NotifyChanged);

        _metalView.AttachHost(_controller, _touchRecognizer, _displayLink, _accessibility);
        _metalView.SyncAccessibilityPreferences(renderIfDirty: false);
        _ = _controller.SetRenderCapabilities(AppleMaterialPolicy.ResolveEffectiveCapabilities(
            RenderCapabilities.AllGpu,
            systemMaterialSupported: false,
            edrEnabled: enableEdr,
            edrHeadroom: _metalView.QueryEdrHeadroom()));
        IRaviaDiagnosticsSession? diagSession = null;
        if (RaviaDiagnosticsRegistry.IsSupported)
        {
            diagSession = RaviaDiagnosticsRegistry.TryAttach(
                _controller,
                new IosDiagnosticsDispatcher(this),
                new RaviaDiagnosticsHostOptions(hostContext.ApplicationTitle, appConfig?.DiagnosticsPort, appConfig?.DiagnosticsAuthToken));
        }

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
        AttachLifecycleCrashHooksAndActiveServices(appConfig);

        _displayLink.RequestFrame();
        return Window;
    }

    internal void HandleDidEnterBackground()
    {
        NotifyRestorationBackground();
        _touchRecognizer?.Reset();
        _displayLink?.Pause();
        _controller?.HandleLifecycleChanged(AppLifecycleState.Background);
    }

    internal void HandleWillEnterForeground()
    {
        NotifyRestorationForeground();
        _metalView?.SyncAccessibilityPreferences(renderIfDirty: false);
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

    internal void HandleOpenUrlContexts(NSSet<UIOpenUrlContext> urlContexts)
    {
        if (urlContexts is null)
        {
            return;
        }

        foreach (UIOpenUrlContext ctx in urlContexts)
        {
            if (Uri.TryCreate(ctx.Url?.AbsoluteString, UriKind.Absolute, out Uri? uri))
            {
                _ = _appleHooks.Coordinator.DispatchOpenUrl(uri, ctx.Options?.SourceApplication);
            }
        }
    }

    internal bool HandleContinueUserActivity(NSUserActivity userActivity)
    {
        if (userActivity is null)
        {
            return false;
        }

        Uri? webUrl = userActivity.WebPageUrl is not null &&
                      Uri.TryCreate(userActivity.WebPageUrl.AbsoluteString, UriKind.Absolute, out Uri? parsed)
            ? parsed
            : null;
        return _appleHooks.Coordinator.DispatchContinueUserActivity(
            new AppleUserActivity(userActivity.ActivityType ?? string.Empty, webUrl, userActivity.Title));
    }

    /// <inheritdoc />
    public override bool OpenUrl(UIApplication app, NSUrl url, NSDictionary options)
    {
        if (Uri.TryCreate(url?.AbsoluteString, UriKind.Absolute, out Uri? parsed))
        {
            return _appleHooks.Coordinator.DispatchOpenUrl(parsed);
        }

        return false;
    }

    /// <inheritdoc />
    public override bool ContinueUserActivity(
        UIApplication application,
        NSUserActivity userActivity,
        UIApplicationRestorationHandler completionHandler) =>
        HandleContinueUserActivity(userActivity);

    /// <inheritdoc />
    public override void RegisteredForRemoteNotifications(UIApplication application, NSData deviceToken)
    {
        if (deviceToken is not null && deviceToken.Length > 0)
        {
            _appleHooks.Coordinator.DispatchRemoteNotificationRegistration(deviceToken.ToArray());
        }
    }

    /// <inheritdoc />
    public override void FailedToRegisterForRemoteNotifications(UIApplication application, NSError error) =>
        _appleHooks.Coordinator.DispatchRemoteNotificationRegistrationFailed(error?.LocalizedDescription ?? "APNs registration failed.");

    /// <inheritdoc />
    public override void DidReceiveRemoteNotification(
        UIApplication application,
        NSDictionary userInfo,
        Action<UIBackgroundFetchResult> completionHandler)
    {
        string json = userInfo is not null ? SerializeSanitizedDictionary(userInfo) ?? "{}" : "{}";
        _appleHooks.Coordinator.DispatchRemoteNotificationReceived(json);
        completionHandler?.Invoke(UIBackgroundFetchResult.NoData);
    }

    /// <inheritdoc />
    public override void HandleEventsForBackgroundUrl(
        UIApplication application,
        string sessionIdentifier,
        Action completionHandler)
    {
        if (!_appleHooks.Coordinator.DispatchBackgroundUrlSession(sessionIdentifier, completionHandler))
        {
            completionHandler?.Invoke();
        }
    }

    private void CaptureConnectionOptions(UISceneConnectionOptions? connectionOptions)
    {
        if (connectionOptions is null)
        {
            return;
        }

        if (connectionOptions.UrlContexts is not null)
        {
            foreach (UIOpenUrlContext ctx in connectionOptions.UrlContexts)
            {
                if (Uri.TryCreate(ctx.Url?.AbsoluteString, UriKind.Absolute, out Uri? uri))
                {
                    _appleHooks.Coordinator.CaptureInitialOpenUrl(uri, ctx.Options?.SourceApplication);
                }
            }
        }

        if (connectionOptions.UserActivities is not null)
        {
            foreach (NSUserActivity act in connectionOptions.UserActivities)
            {
                if (act.WebPageUrl is not null &&
                    Uri.TryCreate(act.WebPageUrl.AbsoluteString, UriKind.Absolute, out Uri? uri))
                {
                    _appleHooks.Coordinator.CaptureInitialOpenUrl(uri, act.ActivityType);
                }
            }
        }

        if (connectionOptions.NotificationResponse is UserNotifications.UNNotificationResponse response &&
            response.Notification?.Request?.Trigger is UserNotifications.UNPushNotificationTrigger)
        {
            string? json = SerializeRemoteNotificationPayload(
                response.Notification.Request.Content?.UserInfo,
                response.Notification.Request.Identifier,
                response.ActionIdentifier?.ToString());
            if (!string.IsNullOrEmpty(json))
            {
                _appleHooks.Coordinator.CaptureInitialRemoteNotification(json);
            }
        }
    }

    private static string? SerializeSanitizedDictionary(NSDictionary dict)
    {
        (NSObject sanitized, bool owned) = SanitizeJsonObject(dict);
        try
        {
            if (!NSJsonSerialization.IsValidJSONObject(sanitized))
            {
                return null;
            }

            using NSData? data = NSJsonSerialization.Serialize(sanitized, 0, out _);
            if (data is null)
            {
                return null;
            }

            using NSString? jsonStr = NSString.FromData(data, NSStringEncoding.UTF8);
            return jsonStr?.ToString();
        }
        finally
        {
            if (owned)
            {
                sanitized.Dispose();
            }
        }
    }

    private static string? SerializeRemoteNotificationPayload(
        NSDictionary? userInfo,
        string? identifier,
        string? actionIdentifier)
    {
        using var wrapper = new NSMutableDictionary();
        if (!string.IsNullOrEmpty(identifier))
        {
            using var k = new NSString("identifier");
            using var v = new NSString(identifier);
            wrapper[k] = v;
        }

        if (!string.IsNullOrEmpty(actionIdentifier))
        {
            using var k = new NSString("actionIdentifier");
            using var v = new NSString(actionIdentifier);
            wrapper[k] = v;
        }

        if (userInfo is not null)
        {
            using var k = new NSString("userInfo");
            (NSObject sanitized, bool owned) = SanitizeJsonObject(userInfo);
            try
            {
                wrapper[k] = sanitized;
            }
            finally
            {
                if (owned)
                {
                    sanitized.Dispose();
                }
            }
        }

        if (!NSJsonSerialization.IsValidJSONObject(wrapper))
        {
            return null;
        }

        using NSData? data = NSJsonSerialization.Serialize(wrapper, 0, out _);
        if (data is null)
        {
            return null;
        }

        using NSString? jsonStr = NSString.FromData(data, NSStringEncoding.UTF8);
        return jsonStr?.ToString();
    }

    private static (NSObject Value, bool Owned) SanitizeJsonObject(NSObject value)
    {
        switch (value)
        {
            case NSString str:
                return (new NSString(str.ToString()), true);
            case NSNumber num:
                double d = num.DoubleValue;
                if (double.IsNaN(d) || double.IsInfinity(d))
                {
                    return (NSNull.Null, false);
                }

                return (num, false);
            case NSNull:
                return (NSNull.Null, false);
            case NSDate date:
                double ms = date.SecondsSince1970 * 1000.0;
                if (double.IsNaN(ms) || double.IsInfinity(ms))
                {
                    return (NSNull.Null, false);
                }

                return (NSNumber.FromInt64((long)ms), false);
            case NSData rawData:
                return (new NSString(rawData.GetBase64EncodedString(NSDataBase64EncodingOptions.None)), true);
            case NSDictionary dict:
                var sanitizedDict = new NSMutableDictionary();
                foreach (KeyValuePair<NSObject, NSObject> entry in dict)
                {
                    using var keyStr = new NSString(entry.Key?.ToString() ?? string.Empty);
                    (NSObject valObj, bool valOwned) = entry.Value is not null
                        ? SanitizeJsonObject(entry.Value)
                        : (NSNull.Null, false);
                    try
                    {
                        sanitizedDict[keyStr] = valObj;
                    }
                    finally
                    {
                        if (valOwned)
                        {
                            valObj.Dispose();
                        }
                    }
                }

                return (sanitizedDict, true);
            case NSArray arr:
                var sanitizedArr = new NSMutableArray(arr.Count);
                for (nuint i = 0; i < arr.Count; i++)
                {
                    NSObject? elem = arr.GetItem<NSObject>(i);
                    (NSObject valObj, bool valOwned) = elem is not null
                        ? SanitizeJsonObject(elem)
                        : (NSNull.Null, false);
                    try
                    {
                        sanitizedArr.Add(valObj);
                    }
                    finally
                    {
                        if (valOwned)
                        {
                            valObj.Dispose();
                        }
                    }
                }

                return (sanitizedArr, true);
            default:
                return (new NSString(value.Description ?? string.Empty), true);
        }
    }

    /// <inheritdoc />
    public override void WillTerminate(UIApplication application)
    {
        _shutdownCts?.Cancel();
        DisposeLifecycleD3c();
        _controller?.ReleaseDiagnosticsResources();
        DisposeAppearanceWiring();
        _scene?.UnmountScene();
        _scene?.DetachWakeup();
        _scene?.AttachNativeHostManager(null);
        _scene?.AttachVideoManager(null);
        _scene?.AttachViewportManager(null);
        _scene?.AttachBridge(null);
        _accessibility?.Dispose();
        _overlayCoordinator?.Dispose();
        _displayLink?.Dispose();
        DisposePluginsAndExternalTextures();
        _appleHooks.Dispose();
        _nativeHostManager?.Dispose();
        _nativeHostBackend?.Dispose();
        _metalView?.Dispose();
        _metalView = null;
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

    private sealed class IosBridgeHostContext(
        UIWindow window,
        UIView view,
        UIApplication app,
        IosAppleHostHooks appleHooks,
        CancellationToken shutdownToken) : IBridgeHostContext
    {
        private IExternalTextureHost? _externalTextureHost;
        private IRestorationHostSource? _restorationHostSource;

        public void AttachExternalTextureHost(IExternalTextureHost? host) => _externalTextureHost = host;

        public void AttachRestorationHostSource(IRestorationHostSource? source) => _restorationHostSource = source;

        public nint WindowHandle => window.Handle.Handle;
        public nint ViewHandle => view.Handle.Handle;
        public nint ApplicationHandle => app.Handle.Handle;
        public string ApplicationTitle => NSBundle.MainBundle.BundleIdentifier ?? "RaviaApp";
        public bool IsMainThread => NSThread.IsMain;
        public CancellationToken ShutdownToken => shutdownToken;

        public void PostMainThreadAction(Action action) => CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(action);

        public bool TryPostMainThreadAction(Action action)
        {
            if (shutdownToken.IsCancellationRequested)
            {
                return false;
            }

            CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                if (!shutdownToken.IsCancellationRequested)
                {
                    action();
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

        public bool TryGetHostExtension<TExtension>([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (appleHooks is TExtension hooks)
            {
                extension = hooks;
                return true;
            }

            if (appleHooks.Coordinator is TExtension deepLinkSource)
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
