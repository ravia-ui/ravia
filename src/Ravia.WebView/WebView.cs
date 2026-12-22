using Ravia.Bridge;

namespace Ravia.WebView;

/// <summary>
/// Declarative OS web view (<c>WKWebView</c> on iOS/macOS, <c>android.webkit.WebView</c> on Android) hosted as an
/// interactive <c>&lt;NativeHost&gt;</c> overlay above Ravia's GPU layer, for 3-D Secure checkout and legacy SSO pages.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>URL interception (<see cref="OnNavigating"/>) is the authoritative completion signal; the bridge carries UX hints.</item>
/// <item>While any Ravia <c>OverlayPortal</c> (modal, sheet, menu) intersects the view, the native view is hidden (state kept).</item>
/// <item>Not supported: hosting inside a <c>&lt;ScrollView&gt;</c> and rounded clipping (the clip is rectangular).</item>
/// <item>Steady-state re-render and placement sync allocate 0 B; the native view is created lazily on first render.</item>
/// </list>
/// </remarks>
public sealed class WebView : RaviaComponent, IWebViewEventSink, IWebViewOcclusionSink, IBackHandler
{
    private static readonly Style DefaultSurfaceStyle = Ravia.Style.Default with
    {
        Width = Dimension.Percent(100f),
        Height = Dimension.Px(320f),
        Background = ColorToken.FromTheme(ThemeColorId.Surface),
    };

    // Drawn inside the hole-punched host: visible only while the native view is hidden (occluded by an OverlayPortal).
    private static readonly Style OccludedFillStyle = Ravia.Style.Default with
    {
        Width = Dimension.Percent(100f),
        Height = Dimension.Percent(100f),
        Background = ColorToken.FromTheme(ThemeColorId.Surface),
    };

    private IWebViewService? _boundService;
    private IWebViewInstance? _instance;
    private WebViewController? _boundController;
    private string[] _activeOrigins = [];
    private IWebViewAssetBundle[] _activeBundles = [];
    private bool _activeJavaScript;
    private string? _activeUserAgent;
    private bool _activeEphemeral;
    private WebViewCookiePolicy _activeCookiePolicy;
    private string? _loadedSource;
    private string? _loadedHtml;
    private string? _loadedHtmlBaseUrl;
    private bool _backRegistered;
    private bool _isOccluded;
    private bool _snapshotAwaitingPresentation;
    private int _snapshotEpoch;
    private ImageHandle _snapshotHandle;
    private ImageCacheManager? _snapshotImages;

    // Native web callbacks arrive on the UI thread but outside Ravia's input dispatch, so the demand-driven host loop
    // would not step for them. One coalesced no-op post through the host's UI SynchronizationContext wakes it.
    private static readonly SendOrPostCallback s_wakeCompleted = static state => ((WebView)state!)._wakePosted = false;
    private SynchronizationContext? _uiContext;
    private bool _wakePosted;

    /// <summary>Optional compile-time <c>Class="..."</c> or programmatic style overrides.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Absolute URL to load; a change triggers exactly one navigation.</summary>
    [Parameter]
    public string? Source { get; set; }

    /// <summary>Inline HTML to load (takes precedence over <see cref="Source"/> when set).</summary>
    [Parameter]
    public string? Html { get; set; }

    /// <summary>Optional base URL for <see cref="Html"/>.</summary>
    [Parameter]
    public string? HtmlBaseUrl { get; set; }

    /// <summary>Imperative controller bound to this view.</summary>
    [Parameter]
    public WebViewController? Controller { get; set; }

    /// <summary>Enables page JavaScript (default <c>true</c>); changing it recreates the native view.</summary>
    [Parameter]
    public bool JavaScriptEnabled { get; set; } = true;

    /// <summary>
    /// Exact origins allowed to use <c>window.ravia</c>. Compared by content (a new list with the same origins each
    /// render is fine); changing the effective origin set recreates the native view.
    /// </summary>
    [Parameter]
    public IReadOnlyList<string>? AllowedBridgeOrigins { get; set; }

    /// <summary>Optional application name appended to the user agent; changing it recreates the native view.</summary>
    [Parameter]
    public string? UserAgentSuffix { get; set; }

    /// <summary>
    /// Optional local <c>ravia-asset://{packageId}</c> bundles hosted zero-reflection for this view. Compared by
    /// element reference via indexed <c>for</c> (0 B GC); changing the bundle set recreates the native view.
    /// </summary>
    [Parameter]
    public IReadOnlyList<IWebViewAssetBundle>? AssetBundles { get; set; }

    /// <summary>When <c>true</c>, uses a non-persistent data store where supported; changing it recreates the native view.</summary>
    [Parameter]
    public bool Ephemeral { get; set; }

    /// <summary>Cookie storage/transmission policy; changing it recreates the native view.</summary>
    [Parameter]
    public WebViewCookiePolicy CookiePolicy { get; set; } = WebViewCookiePolicy.Default;

    /// <summary>
    /// Optional 1-shot frozen occlusion snapshot backdrop mode (default <see cref="WebViewOcclusionSnapshotMode.Disabled"/>).
    /// Toggling this parameter never recreates the native view.
    /// </summary>
    [Parameter]
    public WebViewOcclusionSnapshotMode OcclusionSnapshot { get; set; } = WebViewOcclusionSnapshotMode.Disabled;

    /// <summary>Accessibility label of the hosting container (the page's own a11y tree comes from the OS view).</summary>
    [Parameter]
    public string? AccessibilityLabel { get; set; }

    /// <summary>When <c>true</c>, the native view is detached (not disposed) and a placeholder box is rendered.</summary>
    [Parameter]
    public bool Hidden { get; set; }

    /// <summary>When <c>true</c> (default), Back/predictive-back navigates web history while the page can go back.</summary>
    [Parameter]
    public bool HandleBackNavigation { get; set; } = true;

    /// <summary>Synchronous navigation request (set <see cref="WebViewNavigatingArgs.Cancel"/>); the args instance is reused.</summary>
    [Parameter]
    public RaviaCallback<WebViewNavigatingArgs> OnNavigating { get; set; }

    /// <summary>Main-frame navigation finished or failed.</summary>
    [Parameter]
    public RaviaCallback<WebViewNavigationResult> OnNavigated { get; set; }

    /// <summary>Bridge message from an allowlisted main-frame page.</summary>
    [Parameter]
    public RaviaCallback<WebViewMessage> OnMessage { get; set; }

    /// <summary>URL/title/progress/history state changed.</summary>
    [Parameter]
    public RaviaCallback<WebViewController> OnStateChanged { get; set; }

    /// <summary>The live native instance (after the first render), or <c>null</c>.</summary>
    public IWebViewInstance? Instance => _instance;

    /// <summary>Active staged occlusion snapshot GPU handle, or <see cref="ImageHandle.None"/> (diagnostics/tests).</summary>
    internal ImageHandle ActiveSnapshotHandle => _snapshotHandle;

    /// <inheritdoc />
    public bool CanHandleBack => HandleBackNavigation && (_instance?.CanGoBack ?? false);

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId id = b.OwnerId;
        Reconcile();
        UpdateBackRegistration();

        Style resolved = DefaultSurfaceStyle;
        Style.ApplyTo(ref resolved);
        IWebViewInstance? instance = _instance;
        if (Hidden || instance is null)
        {
            _snapshotAwaitingPresentation = false;
            if (_snapshotHandle.IsValid)
            {
                _snapshotEpoch++;
                ReleaseSnapshot();
            }

            _ = b.Box(in resolved, id.Value, 1u);
            return;
        }

        INativeHostSurface surface = instance.Surface;
        if (surface is WebViewSurfaceBase layered)
        {
            layered.NodeKey = NativeHostNodeKey.Compose(id.Value, 1u);
        }

        _ = b.OpenNativeHost(in resolved, surface, id.Value, 1u, ariaLabel: AccessibilityLabel);
        if (_isOccluded && OcclusionSnapshot == WebViewOcclusionSnapshotMode.OneShot && _snapshotHandle.IsValid)
        {
            _snapshotAwaitingPresentation = false;
            ImageSource snapshotSource = ImageSource.FromHandle(_snapshotHandle);
            _ = b.Image(
                in OccludedFillStyle,
                in snapshotSource,
                fitOverride: ImageFit.Fill,
                componentId: id.Value,
                stableKey: 2u);
        }
        else
        {
            _ = b.Box(in OccludedFillStyle, id.Value, 2u);
        }

        b.CloseNativeHost();
    }

    /// <inheritdoc />
    protected override void OnLifecycleChanged(AppLifecycleState state)
    {
        if (state == AppLifecycleState.Background)
        {
            EvictSnapshot();
        }

        base.OnLifecycleChanged(state);
    }

    /// <inheritdoc />
    protected override void OnMemoryPressure(MemoryPressureLevel level)
    {
        if (level != MemoryPressureLevel.Normal)
        {
            EvictSnapshot();
        }

        base.OnMemoryPressure(level);
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        EvictSnapshot();
        if (_backRegistered)
        {
            UnregisterBackHandler(this);
            _backRegistered = false;
        }

        DisposeInstance();
        base.OnUnmount();
    }

    /// <inheritdoc />
    public bool HandleBack()
    {
        if (!CanHandleBack)
        {
            return false;
        }

        _instance!.GoBack();
        return true;
    }

    void IWebViewEventSink.OnNavigating(WebViewNavigatingArgs args)
    {
        OnNavigating.Invoke(args);
        RequestHostFrame();
    }

    void IWebViewEventSink.OnNavigated(in WebViewNavigationResult result)
    {
        OnNavigated.Invoke(result);
        StateHasChanged();
        RequestHostFrame();
    }

    void IWebViewEventSink.OnStateChanged()
    {
        if (_boundController is not null)
        {
            OnStateChanged.Invoke(_boundController);
        }

        StateHasChanged();
        RequestHostFrame();
    }

    void IWebViewEventSink.OnMessage(in WebViewMessage message)
    {
        OnMessage.Invoke(message);
        RequestHostFrame();
    }

    bool IWebViewOcclusionSink.IsOcclusionSnapshotPending => _isOccluded && _snapshotAwaitingPresentation;

    void IWebViewOcclusionSink.OnSurfaceOcclusionChanged(bool occluded)
    {
        if (occluded)
        {
            _isOccluded = true;
            if (OcclusionSnapshot == WebViewOcclusionSnapshotMode.OneShot &&
                _instance is { } instance &&
                !Hidden &&
                !IsUnmounted)
            {
                ReleaseSnapshot();
                int epoch = ++_snapshotEpoch;
                _snapshotAwaitingPresentation = true;
                StartSnapshotCapture(instance, epoch);
            }
            else
            {
                _snapshotAwaitingPresentation = false;
            }

            return;
        }

        _isOccluded = false;
        _snapshotAwaitingPresentation = false;
        bool hadHandle = _snapshotHandle.IsValid;
        _snapshotEpoch++;
        ReleaseSnapshot();
        if (hadHandle)
        {
            StateHasChanged();
            RequestHostFrame();
        }
    }

    void IWebViewOcclusionSink.OnSurfaceResizedWhileOccluded(in NativeHostPlacement placement)
    {
        _ = placement;
        if (_isOccluded)
        {
            EvictSnapshot();
        }
    }

    /// <summary><c>true</c> while a coalesced host wake-up is queued on the UI context (diagnostics/tests).</summary>
    internal bool IsHostWakePending => _wakePosted;

    private void RequestHostFrame()
    {
        SynchronizationContext? context = _uiContext;
        if (_wakePosted || context is null)
        {
            return;
        }

        _wakePosted = true;
        context.Post(s_wakeCompleted, this);
    }

    private void Reconcile()
    {
        SynchronizationContext? currentContext = SynchronizationContext.Current;
        if (currentContext is not null)
        {
            _uiContext = currentContext;
        }

        _ = Bridge.TryGetService<IWebViewService>(out IWebViewService? service);
        service ??= UnsupportedWebViewService.Instance;

        bool recreate = _instance is null ||
            !ReferenceEquals(service, _boundService) ||
            _activeJavaScript != JavaScriptEnabled ||
            !SameOrigins(AllowedBridgeOrigins) ||
            !string.Equals(_activeUserAgent, UserAgentSuffix, StringComparison.Ordinal) ||
            _activeEphemeral != Ephemeral ||
            _activeCookiePolicy != CookiePolicy ||
            !SameAssetBundles(AssetBundles);
        if (recreate)
        {
            EvictSnapshot();
            _isOccluded = false;
            DisposeInstance();
            _boundService = service;
            if (!service.IsSupported)
            {
                BindController();
                return;
            }

            _activeJavaScript = JavaScriptEnabled;
            _activeOrigins = Snapshot(AllowedBridgeOrigins);
            _activeUserAgent = UserAgentSuffix;
            _activeEphemeral = Ephemeral;
            _activeCookiePolicy = CookiePolicy;
            _activeBundles = SnapshotBundles(AssetBundles);
            var options = new WebViewOptions(
                JavaScriptEnabled,
                UserAgentSuffix,
                InspectableInDebug: true,
                AllowedBridgeOrigins,
                Ephemeral,
                CookiePolicy,
                OcclusionSnapshot,
                _activeBundles);
            _instance = service.Create(in options, this);
            if (_instance.Surface is WebViewSurfaceBase layeredSurface)
            {
                layeredSurface.SetOcclusionSink(this);
            }

            _loadedSource = null;
            _loadedHtml = null;
            _loadedHtmlBaseUrl = null;
        }
        else if (OcclusionSnapshot == WebViewOcclusionSnapshotMode.Disabled && (_snapshotHandle.IsValid || _snapshotAwaitingPresentation))
        {
            _snapshotAwaitingPresentation = false;
            _snapshotEpoch++;
            ReleaseSnapshot();
        }

        BindController();
        IWebViewInstance? instance = _instance;
        if (instance is null)
        {
            return;
        }

        if (Html is not null)
        {
            bool htmlChanged = !ReferenceEquals(Html, _loadedHtml) && !string.Equals(Html, _loadedHtml, StringComparison.Ordinal);
            bool baseChanged = !ReferenceEquals(HtmlBaseUrl, _loadedHtmlBaseUrl) && !string.Equals(HtmlBaseUrl, _loadedHtmlBaseUrl, StringComparison.Ordinal);
            if (htmlChanged || baseChanged)
            {
                _loadedHtml = Html;
                _loadedHtmlBaseUrl = HtmlBaseUrl;
                _loadedSource = null;
                Uri? baseUrl = Uri.TryCreate(HtmlBaseUrl, UriKind.Absolute, out Uri? parsedBase) ? parsedBase : null;
                instance.LoadHtml(Html, baseUrl);
            }
        }
        else if (Source is not null &&
            !ReferenceEquals(Source, _loadedSource) &&
            !string.Equals(Source, _loadedSource, StringComparison.Ordinal))
        {
            _loadedSource = Source;
            _loadedHtml = null;
            _loadedHtmlBaseUrl = null;
            if (Uri.TryCreate(Source, UriKind.Absolute, out Uri? url))
            {
                instance.Navigate(url);
            }
        }
    }

    private void StartSnapshotCapture(IWebViewInstance instance, int epoch)
    {
        ValueTask<WebViewSnapshotResult?> pending;
        try
        {
            pending = instance.CaptureOcclusionSnapshotAsync(WebViewSnapshotHelper.MaxSnapshotEdgePx);
        }
        catch
        {
            CancelPendingSnapshotPresentation(epoch);
            return;
        }

        if (pending.IsCompletedSuccessfully)
        {
            ApplyCapturedSnapshot(instance, epoch, pending.Result);
            return;
        }

        _ = AwaitSnapshotCaptureAsync(pending, instance, epoch);
    }

    private async Task AwaitSnapshotCaptureAsync(ValueTask<WebViewSnapshotResult?> pending, IWebViewInstance instance, int epoch)
    {
        WebViewSnapshotResult? result;
        try
        {
            result = await pending;
        }
        catch
        {
            result = null;
        }

        if (_uiContext is { } ctx && !ReferenceEquals(SynchronizationContext.Current, ctx))
        {
            ctx.Post(
                static state =>
                {
                    (WebView self, IWebViewInstance inst, int ep, WebViewSnapshotResult? snap) =
                        ((WebView, IWebViewInstance, int, WebViewSnapshotResult?))state!;
                    self.ApplyCapturedSnapshot(inst, ep, snap);
                },
                (this, instance, epoch, result));
            return;
        }

        ApplyCapturedSnapshot(instance, epoch, result);
    }

    private void ApplyCapturedSnapshot(IWebViewInstance instance, int epoch, WebViewSnapshotResult? result)
    {
        if (result is null)
        {
            CancelPendingSnapshotPresentation(epoch);
            return;
        }

        using (result)
        {
            if (result.IsEmpty ||
                epoch != _snapshotEpoch ||
                !_isOccluded ||
                OcclusionSnapshot != WebViewOcclusionSnapshotMode.OneShot ||
                !ReferenceEquals(_instance, instance) ||
                IsUnmounted ||
                Hidden)
            {
                CancelPendingSnapshotPresentation(epoch);
                return;
            }

            ImageCacheManager? images = Images;
            if (images is null)
            {
                CancelPendingSnapshotPresentation(epoch);
                return;
            }

            ReleaseSnapshot();
            if (images.TryStageRawRgba8(result.Rgba8, result.Width, result.Height, out ImageHandle staged))
            {
                _snapshotHandle = staged;
                _snapshotImages = images;
                StateHasChanged();
                RequestHostFrame();
            }
            else
            {
                CancelPendingSnapshotPresentation(epoch);
            }
        }
    }

    private void CancelPendingSnapshotPresentation(int epoch)
    {
        if (epoch != _snapshotEpoch || !_snapshotAwaitingPresentation)
        {
            return;
        }

        _snapshotAwaitingPresentation = false;
        if (!IsUnmounted)
        {
            StateHasChanged();
            RequestHostFrame();
        }
    }

    private void EvictSnapshot()
    {
        bool hadHandle = _snapshotHandle.IsValid;
        bool wasPending = _snapshotAwaitingPresentation;
        _snapshotAwaitingPresentation = false;
        _snapshotEpoch++;
        ReleaseSnapshot();
        if ((hadHandle || wasPending) && !IsUnmounted)
        {
            StateHasChanged();
            RequestHostFrame();
        }
    }

    private void ReleaseSnapshot()
    {
        ImageHandle handle = _snapshotHandle;
        ImageCacheManager? images = _snapshotImages ?? Images;
        _snapshotHandle = ImageHandle.None;
        _snapshotImages = null;
        if (!handle.IsValid)
        {
            return;
        }

        images?.ReleaseRawImage(handle);
    }

    private bool SameAssetBundles(IReadOnlyList<IWebViewAssetBundle>? bundles)
    {
        IWebViewAssetBundle[] active = _activeBundles;
        int count = bundles?.Count ?? 0;
        if (count != active.Length)
        {
            return false;
        }

        for (int i = 0; i < count; i++)
        {
            if (!ReferenceEquals(bundles![i], active[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static IWebViewAssetBundle[] SnapshotBundles(IReadOnlyList<IWebViewAssetBundle>? bundles)
    {
        if (bundles is null || bundles.Count == 0)
        {
            return [];
        }

        var copy = new IWebViewAssetBundle[bundles.Count];
        for (int i = 0; i < copy.Length; i++)
        {
            copy[i] = bundles[i];
        }

        return copy;
    }

    /// <summary>
    /// 0 B content comparison against the snapshot taken at creation: an inline list rebuilt every render never recreates
    /// the view. Only when the raw entries differ is the normalized set compared (allocates; rare by construction).
    /// </summary>
    private bool SameOrigins(IReadOnlyList<string>? origins)
    {
        string[] active = _activeOrigins;
        int count = origins?.Count ?? 0;
        if (count == active.Length)
        {
            bool equal = true;
            for (int i = 0; i < count && equal; i++)
            {
                equal = string.Equals(origins![i], active[i], StringComparison.Ordinal);
            }

            if (equal)
            {
                return true;
            }
        }

        if (!WebViewOriginRules.Build(origins).AsSpan().SequenceEqual(WebViewOriginRules.Build(active)))
        {
            return false;
        }

        // Same effective set spelled differently (order, case, default port): adopt the new spelling.
        _activeOrigins = Snapshot(origins);
        return true;
    }

    private static string[] Snapshot(IReadOnlyList<string>? origins)
    {
        if (origins is null || origins.Count == 0)
        {
            return [];
        }

        string[] copy = new string[origins.Count];
        for (int i = 0; i < copy.Length; i++)
        {
            copy[i] = origins[i];
        }

        return copy;
    }

    private void BindController()
    {
        if (!ReferenceEquals(_boundController, Controller))
        {
            _boundController?.Detach(_instance);
            _boundController = Controller;
        }

        _boundController?.Attach(_instance);
    }

    private void UpdateBackRegistration()
    {
        bool want = CanHandleBack;
        if (want && !_backRegistered)
        {
            RegisterBackHandler(this);
            _backRegistered = true;
        }
        else if (!want && _backRegistered)
        {
            UnregisterBackHandler(this);
            _backRegistered = false;
        }
    }

    private void DisposeInstance()
    {
        IWebViewInstance? instance = _instance;
        _instance = null;
        _boundService = null;
        if (instance?.Surface is WebViewSurfaceBase layeredSurface)
        {
            layeredSurface.SetOcclusionSink(null);
        }

        _boundController?.Detach(instance);
        instance?.Dispose();
    }
}
