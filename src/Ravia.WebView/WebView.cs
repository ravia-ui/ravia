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
public sealed class WebView : RaviaComponent, IWebViewEventSink, IBackHandler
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
    private bool _activeJavaScript;
    private string? _activeUserAgent;
    private string? _loadedSource;
    private string? _loadedHtml;
    private bool _backRegistered;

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

    /// <inheritdoc />
    public bool CanHandleBack => HandleBackNavigation && (_instance?.CanGoBack ?? false);

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId id)
    {
        Reconcile();
        UpdateBackRegistration();

        Style resolved = DefaultSurfaceStyle;
        Style.ApplyTo(ref resolved);
        IWebViewInstance? instance = _instance;
        if (Hidden || instance is null)
        {
            _ = b.Box(in resolved, id.Value, 1u);
            return;
        }

        INativeHostSurface surface = instance.Surface;
        if (surface is WebViewSurfaceBase layered)
        {
            layered.NodeKey = NativeHostNodeKey.Compose(id.Value, 1u);
        }

        _ = b.OpenNativeHost(in resolved, surface, id.Value, 1u, ariaLabel: AccessibilityLabel);
        _ = b.Box(in OccludedFillStyle, id.Value, 2u);
        b.CloseNativeHost();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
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
        _ = Bridge.TryGetService<IWebViewService>(out IWebViewService? service);
        service ??= UnsupportedWebViewService.Instance;

        bool recreate = _instance is null ||
            !ReferenceEquals(service, _boundService) ||
            _activeJavaScript != JavaScriptEnabled ||
            !SameOrigins(AllowedBridgeOrigins) ||
            !string.Equals(_activeUserAgent, UserAgentSuffix, StringComparison.Ordinal);
        if (recreate)
        {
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
            var options = new WebViewOptions(JavaScriptEnabled, UserAgentSuffix, InspectableInDebug: true, AllowedBridgeOrigins);
            _uiContext = SynchronizationContext.Current;
            _instance = service.Create(in options, this);
            _loadedSource = null;
            _loadedHtml = null;
        }

        BindController();
        IWebViewInstance? instance = _instance;
        if (instance is null)
        {
            return;
        }

        if (Html is not null)
        {
            if (!ReferenceEquals(Html, _loadedHtml) && !string.Equals(Html, _loadedHtml, StringComparison.Ordinal))
            {
                _loadedHtml = Html;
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
            if (Uri.TryCreate(Source, UriKind.Absolute, out Uri? url))
            {
                instance.Navigate(url);
            }
        }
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
            _boundController?.Attach(null);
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
        _boundController?.Attach(null);
        instance?.Dispose();
    }
}
