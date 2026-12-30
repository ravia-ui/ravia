using System.Diagnostics.CodeAnalysis;
using Android.Content;
using Android.Content.Res;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host.Android;

/// <summary>
/// Brownfield Android add-to-app <see cref="FrameLayout"/> hosting any <see cref="RaviaComponent"/>
/// inside an existing Android <see cref="Activity"/>, <c>Fragment</c>, <c>AppCompatActivity</c>, or
/// Jetpack Compose <c>AndroidView</c> without taking over <see cref="Activity.SetContentView(View)"/>
/// or the host's <see cref="SynchronizationContext"/>. Unwraps <see cref="ContextWrapper"/> to locate
/// the owning <see cref="Activity"/>, intersects <see cref="WindowInsets"/> against this view's bounds,
/// registers/unregisters Activity lifecycle callbacks symmetrically on attach/detach, and pauses at
/// 0.0% idle CPU when hidden, detached, or backgrounded.
/// </summary>
/// <remarks>
/// See <see cref="RaviaViewOptions"/> for multi-instance GPU memory budget guidance (embed 1–2 screens/panels,
/// not unpooled per-row <c>RecyclerView</c> items).
/// </remarks>
[ExcludeFromCodeCoverage]
public sealed class RaviaView : FrameLayout
{
    private readonly Activity? _activity;
    private readonly RaviaEmbeddedRuntime _runtime;
    private readonly FrameLayout? _underlayContainer;
    private readonly AndroidVulkanSurfaceView _surfaceView;
    private readonly AndroidNativeHostBackend _nativeHostBackend;
    private readonly AndroidChoreographerDriver _choreographer;
    private readonly NativeTextInputOverlayCoordinator _overlayCoordinator;
    private readonly TouchScrollGestureRecognizer _touchRecognizer;
    private readonly EmbeddedAndroidHostContext _hostContext;
    private readonly ActivityLifecycleAdapter? _activityCallbacks;
    private RaviaGpuSurface? _surface;
    private AndroidAccessibilitySettingsObserver? _accessibilitySettingsObserver;
    private AndroidPowerSaveReceiver? _powerSaveReceiver;
    private bool _powerSaveReceiverRegistered;
    private bool _lifecycleRegistered;
    private bool _explicitPaused;
    private bool _activityStopped;
    private bool _isAttachedToWindow;
    private int _disposedFlag;

    private RaviaView(
        Context context,
        RaviaAppConfiguration configuration,
        RaviaViewOptions options)
        : base(context)
    {
        ArgumentNullException.ThrowIfNull(context);
        RaviaViewOptions normalized = options.Normalize();
        _activity = ResolveHostingActivity(context);

        bool enableUnderlay = normalized.EnableNativeHostUnderlay || configuration.EnableNativeHostUnderlay;
        if (enableUnderlay)
        {
            _underlayContainer = new FrameLayout(context)
            {
                Visibility = ViewStates.Invisible,
            };
            AddView(
                _underlayContainer,
                new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        }

        _surfaceView = new AndroidVulkanSurfaceView(
            context,
            OnSurfaceCreated,
            OnSurfaceChanged,
            OnSurfaceDestroyed,
            OnSafeAreaChanged,
            intersectInsetsWithViewBounds: true);
        if (enableUnderlay)
        {
            _surfaceView.ConfigureUnderlay();
        }

        AddView(
            _surfaceView,
            new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _hostContext = new EmbeddedAndroidHostContext(context, _activity, this, OnAfterMainThreadAction);
        var gpuContext = new RaviaGpuContext();
        _nativeHostBackend = new AndroidNativeHostBackend(this, _underlayContainer, () => _surfaceView.DpiScale);

        Context appCtx = context.ApplicationContext ?? context;
        _runtime = new RaviaEmbeddedRuntime(
            configuration,
            _hostContext,
            normalized,
            initialRenderer: null,
            initialMetrics: new ViewportMetrics(0f, 0f, _surfaceView.DpiScale, 0u, 0u, InitialModality: InputModality.Touch),
            gpuContext: gpuContext,
            defaultNativeHostBackend: _nativeHostBackend,
            registerPlatformDefaults: (services, ctx) =>
            {
                services.RegisterOrUpdateDefault<IAccessibilityAnnouncer>(() => new AndroidAccessibilityAnnouncer(ctx, appCtx));
                AndroidHostBridge.RegisterAndroidBackgroundTasks(services, appCtx);
            },
            onDisposeSurface: DisposeGpuSurface,
            scrollPhysicsProfile: ScrollPhysicsProfile.AndroidSplineFling,
            onHostInfrastructureReady: _hostContext.AttachHostInfrastructure,
            initialAccessibilityPreferences: AndroidAccessibilityPreferencesReader.Query(context),
            postAppearanceFlush: _hostContext.TryPostCoalescedAction);

        _hostContext.AttachRuntime(_runtime);
        if (configuration.NativeHostBackend is null)
        {
            _runtime.Controller.NativeOverlaySink = _nativeHostBackend;
        }

        _choreographer = new AndroidChoreographerDriver(_runtime.Controller, () => _runtime.CanRenderFrame);
        CancellationToken shutdownToken = _runtime.ShutdownToken;
        _runtime.Scene.AttachWakeup(() =>
        {
            if (shutdownToken.IsCancellationRequested || Volatile.Read(ref _disposedFlag) != 0)
            {
                return;
            }

            _ = Post(() =>
            {
                if (shutdownToken.IsCancellationRequested ||
                    Volatile.Read(ref _disposedFlag) != 0 ||
                    !_runtime.NeedsFrame)
                {
                    return;
                }

                _choreographer.RequestFrame();
            });
        });

        var textOverlay = new AndroidTextInputOverlay(context, this, () => _surfaceView.DpiScale, _choreographer.RequestFrame);
        _overlayCoordinator = new NativeTextInputOverlayCoordinator(_runtime.Controller, textOverlay);
        textOverlay.AttachCoordinator(_overlayCoordinator);
        _touchRecognizer = new TouchScrollGestureRecognizer(_runtime.Controller, _overlayCoordinator);
        _surfaceView.AttachRuntime(_touchRecognizer, _choreographer, _runtime.Controller);

        if (_activity?.Application is not null)
        {
            _activityCallbacks = new ActivityLifecycleAdapter(this, _activity);
        }
    }

    /// <summary>
    /// Stands in for a disposed view. Android keeps calling a view that is still in its parent, and .NET for Android then creates
    /// a new .NET object with this constructor. Without it, that call recurses until the stack overflows.
    /// </summary>
#pragma warning disable CS8618, IDE0051 // Only the runtime calls it. Members that Android calls check _disposedFlag before using a field.
    private RaviaView(IntPtr handle, JniHandleOwnership transfer)
        : base(handle, transfer) => _disposedFlag = 1;
#pragma warning restore CS8618, IDE0051

    /// <summary>Creates a brownfield Android <see cref="RaviaView"/> hosting <typeparamref name="TRoot"/>.</summary>
    public static RaviaView Create<TRoot>(
        Context context,
        Action<RaviaAppBuilder>? configure = null,
        RaviaViewOptions options = default)
        where TRoot : RaviaComponent, new()
    {
        ArgumentNullException.ThrowIfNull(context);
        RaviaAppBuilder builder = RaviaAppBuilder.Create().UseRoot<TRoot>();
        configure?.Invoke(builder);
        return new RaviaView(context, builder.BuildConfiguration(), options);
    }

    /// <summary>Creates a brownfield Android <see cref="RaviaView"/> from a pre-built <see cref="RaviaAppConfiguration"/>.</summary>
    public static RaviaView Create(
        Context context,
        RaviaAppConfiguration configuration,
        RaviaViewOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(configuration);
        return new RaviaView(context, configuration, options);
    }

    /// <summary>Active <see cref="IRaviaBridge"/> bound to this embedded view.</summary>
    public IRaviaBridge Bridge => LiveRuntime.Bridge;

    /// <summary>Active per-view <see cref="IAppearanceService"/> when configured, or <c>null</c>.</summary>
    public IAppearanceService? Appearance => _runtime?.Appearance;

    /// <summary>Underlying demand-driven <see cref="FrameLoopController"/>.</summary>
    public FrameLoopController Controller => LiveRuntime.Controller;

    /// <summary>Current embedded lifecycle state.</summary>
    public RaviaEmbeddedState State => _runtime?.State ?? RaviaEmbeddedState.Disposed;

    // Null only in the stand-in for a disposed view, which an app gets when it fetches the view from its parent again.
    private RaviaEmbeddedRuntime LiveRuntime => _runtime ?? throw new ObjectDisposedException(nameof(RaviaView));

    /// <summary>Explicitly pauses GPU rendering and Choreographer callbacks at 0.0% idle CPU.</summary>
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
    public override bool DispatchKeyEvent(global::Android.Views.KeyEvent? e)
    {
        if (Volatile.Read(ref _disposedFlag) == 0 && AndroidVulkanSurfaceView.FilterKey(Controller, e)) return true;
        return base.DispatchKeyEvent(e);
    }

    /// <inheritdoc />
    protected override void OnConfigurationChanged(Configuration? newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        if (Volatile.Read(ref _disposedFlag) == 0)
        {
            SyncAccessibilityPreferences();
        }
    }

    /// <inheritdoc />
    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        _isAttachedToWindow = true;
        _activityStopped = false;
        RegisterActivityLifecycleCallbacks();
        RegisterAccessibilityObservers();
        SyncAccessibilityPreferences();
        SyncLifecyclePause();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromWindow()
    {
        _isAttachedToWindow = false;
        UnregisterAccessibilityObservers();
        UnregisterActivityLifecycleCallbacks();
        SyncLifecyclePause();
        base.OnDetachedFromWindow();
    }

    /// <inheritdoc />
    protected override void OnVisibilityChanged(View changedView, [GeneratedEnum] ViewStates visibility)
    {
        base.OnVisibilityChanged(changedView, visibility);
        if (Volatile.Read(ref _disposedFlag) == 0)
        {
            SyncLifecyclePause();
        }
    }

    /// <summary>
    /// Releases the GPU resources and leaves an empty view. Dispose it on the UI thread, for example from
    /// <c>Activity.OnDestroy</c>. It stays in its parent, so remove it first if the parent stays on screen.
    /// </summary>
    protected override void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref _disposedFlag, 1) == 0 && disposing)
        {
            try
            {
                // The parent is left alone: it may be looping over its children, or be a list that counts them. The views in here
                // must go, because they lose their .NET objects below. One by one: in a detach listener, removing them all at once
                // would detach each of them a second time.
                for (int i = ChildCount - 1; i >= 0; i--)
                {
                    RemoveViewAt(i);
                }
            }
            finally
            {
                // Runs even if the removal fails, because a second Dispose would skip it.
                ReleaseResources();
            }
        }

        base.Dispose(disposing);
    }

    private void ReleaseResources()
    {
        DetachAccessibilityObservers();
        UnregisterActivityLifecycleCallbacks();
        _overlayCoordinator.Dispose();
        _choreographer.Dispose();
        OnSurfaceDestroyed();
        _runtime.Dispose();
        _nativeHostBackend.Dispose();
        _surfaceView.Dispose();
        _underlayContainer?.Dispose();
        // _activityCallbacks is not disposed: Android calls a copy of the callback list, so it may still be called when another
        // callback disposes this view. Without its .NET peer that call recurses until the stack overflows.
    }

    private void OnSurfaceCreated(nint nativeWindow, uint physicalWidth, uint physicalHeight, float dpiScale)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _runtime.GpuContext is null)
        {
            return;
        }

        DisposeGpuSurface();
        if (physicalWidth == 0u || physicalHeight == 0u)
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
            Flags = _surfaceView.GetWindowFlags(_runtime.Controller, _nativeHostBackend),
        };
        _surface = new RaviaGpuSurface(in desc);
        _nativeHostBackend.RequiresLowerSurface = _surface.RequiresLowerSurface;
        _surface.SetImageCacheBudget(_runtime.Options.MaxImageCacheBytes);
        _surface.SetViewportBudget(_runtime.Options.MaxViewportBytes);
        _surface.SetVideoBudget(_runtime.Options.MaxVideoBytes);
        _runtime.ImageManager?.SetTrimGpuCacheHandler(aggressive => _surface?.TrimImageCache(_runtime.GpuContext, aggressive));
        _runtime.ViewportManager?.RebindBackend(_surface);
        _runtime.VideoManager?.RebindBackend(_surface);

        ViewportMetrics metrics = ViewportMetrics.FromLogical(
            physicalWidth / dpiScale,
            physicalHeight / dpiScale,
            dpiScale,
            _surfaceView.CurrentSafeArea,
            InputModality.Touch);
        var renderer = new EmbeddedAndroidSurfaceRenderer(_runtime.GpuContext, _surface);
        _runtime.AttachSurface(renderer, metrics);
        SyncLifecyclePause();
    }

    private void OnSurfaceChanged(uint physicalWidth, uint physicalHeight, float dpiScale)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _surface is null)
        {
            return;
        }

        if (physicalWidth == 0 || physicalHeight == 0)
        {
            _runtime.HandleResize(default);
            return;
        }

        ViewportMetrics metrics = ViewportMetrics.FromLogical(
            physicalWidth / dpiScale,
            physicalHeight / dpiScale,
            dpiScale,
            _surfaceView.CurrentSafeArea,
            InputModality.Touch);
        _ = _runtime.HandleResize(metrics);
        if (_runtime.NeedsFrame)
        {
            _choreographer.RequestFrame();
        }
    }

    private void OnSurfaceDestroyed()
    {
        _choreographer.Pause();
        _runtime.DetachSurface();
        DisposeGpuSurface();
    }

    private void OnSafeAreaChanged(SafeAreaInsets safeArea)
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        _ = _runtime.HandleSafeAreaChanged(safeArea);
        if (_runtime.NeedsFrame)
        {
            _choreographer.RequestFrame();
        }
    }

    private void OnHostActivityStarted()
    {
        if (Volatile.Read(ref _disposedFlag) != 0) return;
        _activityStopped = false;
        SyncAccessibilityPreferences();
        SyncLifecyclePause();
    }

    private void OnHostActivityStopped()
    {
        if (Volatile.Read(ref _disposedFlag) != 0) return;
        _activityStopped = true;
        _touchRecognizer.Reset();
        SyncLifecyclePause();
    }

    private void SyncLifecyclePause()
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        bool visible = Visibility == ViewStates.Visible && IsShown;
        bool shouldPause = _explicitPaused || _activityStopped || !_isAttachedToWindow || !visible;
        if (shouldPause)
        {
            _choreographer.Pause();
            _runtime.SetPaused(true);
        }
        else
        {
            _runtime.SetPaused(false);
            if (_runtime.NeedsFrame)
            {
                _choreographer.RequestFrame();
            }
        }
    }

    private void RegisterActivityLifecycleCallbacks()
    {
        if (_lifecycleRegistered || _activityCallbacks is null || _activity?.Application is null)
        {
            return;
        }

        _activity.Application.RegisterActivityLifecycleCallbacks(_activityCallbacks);
        _lifecycleRegistered = true;
    }

    private void UnregisterActivityLifecycleCallbacks()
    {
        if (!_lifecycleRegistered || _activityCallbacks is null || _activity?.Application is null)
        {
            return;
        }

        _activity.Application.UnregisterActivityLifecycleCallbacks(_activityCallbacks);
        _lifecycleRegistered = false;
    }

    private void OnAfterMainThreadAction()
    {
        if (Volatile.Read(ref _disposedFlag) == 0 && _runtime is { NeedsFrame: true })
        {
            _choreographer?.RequestFrame();
        }
    }

    private void SyncAccessibilityPreferences()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _runtime is null || Context is null)
        {
            return;
        }

        AccessibilityPreferences prefs = AndroidAccessibilityPreferencesReader.Query(Context);
        _ = _runtime.Controller.UpdateAccessibilityPreferences(in prefs, renderIfDirty: false);
        if (_runtime.NeedsFrame)
        {
            _choreographer?.RequestFrame();
        }
    }

    private void RegisterAccessibilityObservers()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || Context is null)
        {
            return;
        }

        _accessibilitySettingsObserver ??= new AndroidAccessibilitySettingsObserver(SyncAccessibilityPreferences);
        _accessibilitySettingsObserver.Register(Context.ContentResolver);

        if (!_powerSaveReceiverRegistered)
        {
            _powerSaveReceiver ??= new AndroidPowerSaveReceiver(SyncAccessibilityPreferences);
            using var filter = new IntentFilter(PowerManager.ActionPowerSaveModeChanged);
            try
            {
                if (OperatingSystem.IsAndroidVersionAtLeast(33))
                {
                    _ = Context.RegisterReceiver(_powerSaveReceiver, filter, ReceiverFlags.NotExported);
                }
                else
                {
#pragma warning disable CA1422 // Pre-API-33 BroadcastReceiver registration without ReceiverFlags.
                    _ = Context.RegisterReceiver(_powerSaveReceiver, filter);
#pragma warning restore CA1422
                }

                _powerSaveReceiverRegistered = true;
            }
            catch
            {
                // Ignore restricted BroadcastReceiver registration.
            }
        }
    }

    private void UnregisterAccessibilityObservers()
    {
        _accessibilitySettingsObserver?.Unregister(Context?.ContentResolver);
        UnregisterPowerSaveReceiver();
    }

    private void DetachAccessibilityObservers()
    {
        _accessibilitySettingsObserver?.UnregisterAndDetach(Context?.ContentResolver);
        _accessibilitySettingsObserver = null;
        UnregisterPowerSaveReceiver();
        _powerSaveReceiver?.Detach();
        _powerSaveReceiver = null;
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
            Context?.UnregisterReceiver(_powerSaveReceiver);
        }
        catch
        {
            // Ignore already-unregistered receiver during teardown.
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
        _nativeHostBackend.RequiresLowerSurface = false;
    }

    private static Activity? ResolveHostingActivity(Context? context)
    {
        Context? current = context;
        for (int depth = 0; depth < 16 && current is not null; depth++)
        {
            if (current is Activity activity)
            {
                return activity;
            }

            if (current is ContextWrapper wrapper && !ReferenceEquals(wrapper.BaseContext, current))
            {
                current = wrapper.BaseContext;
            }
            else
            {
                break;
            }
        }

        return null;
    }

    private sealed class ActivityLifecycleAdapter(RaviaView owner, Activity targetActivity)
        : Java.Lang.Object, Application.IActivityLifecycleCallbacks
    {
        public void OnActivityCreated(Activity activity, Bundle? savedInstanceState) { }
        public void OnActivityDestroyed(Activity activity) { }
        public void OnActivityPaused(Activity activity) { }
        public void OnActivityResumed(Activity activity) { }
        public void OnActivitySaveInstanceState(Activity activity, Bundle outState) { }

        public void OnActivityStarted(Activity activity)
        {
            if (IsTargetActivity(activity))
            {
                owner.OnHostActivityStarted();
            }
        }

        public void OnActivityStopped(Activity activity)
        {
            if (IsTargetActivity(activity))
            {
                owner.OnHostActivityStopped();
            }
        }

        private bool IsTargetActivity(Activity activity) =>
            ReferenceEquals(activity, targetActivity) ||
            (targetActivity.PeerReference.IsValid && activity.Equals(targetActivity));
    }

    private sealed class EmbeddedAndroidSurfaceRenderer(RaviaGpuContext context, RaviaGpuSurface surface) : IFrameRenderer, ISurfaceFramePresenter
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

    private sealed class EmbeddedAndroidHostContext(
        Context context,
        Activity? activity,
        RaviaView view,
        Action onAfterMainThreadAction) : IBridgeHostContext
    {
        // Cached async MainLooper handler for coalesced appearance flushes; never disposed so queued
        // Looper messages remain JNI-peer-safe during teardown.
        private readonly Handler _mainHandler = new(Looper.MainLooper!);
        private RaviaEmbeddedRuntime? _runtime;
        private IExternalTextureHost? _externalTextures;
        private CancellationToken _shutdownToken = CancellationToken.None;

        public void AttachHostInfrastructure(IExternalTextureHost externalTextures, CancellationToken shutdownToken)
        {
            _externalTextures = externalTextures;
            _shutdownToken = shutdownToken;
        }

        public void AttachRuntime(RaviaEmbeddedRuntime runtime) => _runtime = runtime;

        public nint WindowHandle => activity?.Window?.Handle ?? 0;
        public nint ViewHandle => view.Handle;
        public nint ApplicationHandle => activity?.Application?.Handle ?? 0;
        public string ApplicationTitle => context.PackageName ?? "RaviaView";
        public bool IsMainThread => Looper.MyLooper() == Looper.MainLooper;
        public CancellationToken ShutdownToken => _runtime?.ShutdownToken ?? _shutdownToken;

        public void PostMainThreadAction(Action action) => _ = TryPostMainThreadAction(action);

        internal bool TryPostCoalescedAction(Action action)
        {
            ArgumentNullException.ThrowIfNull(action);
            if (ShutdownToken.IsCancellationRequested)
            {
                return false;
            }

            return _mainHandler.Post(() =>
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
        }

        public bool TryPostMainThreadAction(Action action)
        {
            if (ShutdownToken.IsCancellationRequested)
            {
                return false;
            }

            if (activity is not null && !activity.IsDestroyed)
            {
                activity.RunOnUiThread(() =>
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

            return view.Post(() =>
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
        }

        public void RequestClose() { }

        public void GetLogicalContentSize(out float width, out float height)
        {
            float scale = context.Resources?.DisplayMetrics?.Density is > 0f and float d ? d : 1f;
            width = view.Width / scale;
            height = view.Height / scale;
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
