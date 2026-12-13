namespace Ravia.WebView;

/// <summary>
/// Deterministic headless <see cref="IWebViewService"/> for tests and previews: records commands and exposes
/// <c>Simulate*</c> hooks that drive the same navigation policy, bridge policy and state machine as the platform adapters.
/// </summary>
public sealed class InMemoryWebViewService : IWebViewService
{
    private readonly List<InMemoryWebViewInstance> _instances = [];

    /// <summary>Creates a service reporting <paramref name="capabilities"/>.</summary>
    public InMemoryWebViewService(
        WebViewCapabilities capabilities = WebViewCapabilities.Bridge | WebViewCapabilities.BridgeFrameIsolation)
    {
        Capabilities = capabilities;
    }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public WebViewCapabilities Capabilities { get; }

    /// <summary>Every instance created so far (including disposed ones).</summary>
    public IReadOnlyList<InMemoryWebViewInstance> Instances => _instances;

    /// <summary>The most recently created instance, or <c>null</c>.</summary>
    public InMemoryWebViewInstance? LastInstance => _instances.Count == 0 ? null : _instances[^1];

    /// <inheritdoc />
    public IWebViewInstance Create(in WebViewOptions options, IWebViewEventSink sink)
    {
        var instance = new InMemoryWebViewInstance(in options, sink);
        _instances.Add(instance);
        return instance;
    }
}

/// <summary>Interactive-overlay surface used by <see cref="InMemoryWebViewInstance"/> (no native view).</summary>
public sealed class InMemoryWebViewSurface : WebViewSurfaceBase
{
}

/// <summary>Headless web view recording every command; drive it with the <c>Simulate*</c> methods.</summary>
public sealed class InMemoryWebViewInstance : WebViewInstanceBase
{
    private readonly InMemoryWebViewSurface _surface = new();
    private readonly Queue<WebViewScriptResult> _scriptResults = new();
    private readonly List<string> _navigations = [];
    private readonly List<string> _loadedHtml = [];
    private readonly List<string> _evaluated = [];
    private readonly List<string> _postedScripts = [];
    private readonly List<WebViewSiteDataKinds> _clearedSiteData = [];
    private Func<int, CancellationToken, ValueTask<WebViewSnapshotResult?>>? _snapshotProvider;
    private Func<string, string>? _domOriginResolver;

    /// <summary>Creates an instance (normally via <see cref="InMemoryWebViewService.Create"/>).</summary>
    public InMemoryWebViewInstance(in WebViewOptions options, IWebViewEventSink sink)
        : base(in options, sink)
    {
    }

    /// <inheritdoc />
    public override INativeHostSurface Surface => _surface;

    /// <summary>Typed surface.</summary>
    public InMemoryWebViewSurface TypedSurface => _surface;

    /// <summary>URLs passed to <see cref="IWebViewInstance.Navigate"/>.</summary>
    public IReadOnlyList<string> Navigations => _navigations;

    /// <summary>HTML strings passed to <see cref="IWebViewInstance.LoadHtml"/>.</summary>
    public IReadOnlyList<string> LoadedHtml => _loadedHtml;

    /// <summary>Scripts passed to <see cref="IWebViewInstance.EvaluateJavaScriptAsync"/>.</summary>
    public IReadOnlyList<string> EvaluatedScripts => _evaluated;

    /// <summary>Fire-and-forget scripts (native → page messages).</summary>
    public IReadOnlyList<string> PostedScripts => _postedScripts;

    /// <summary>Site data categories passed to <see cref="IWebViewInstance.ClearSiteDataAsync"/>.</summary>
    public IReadOnlyList<WebViewSiteDataKinds> ClearedSiteData => _clearedSiteData;

    /// <summary>Number of <see cref="IWebViewInstance.CaptureOcclusionSnapshotAsync"/> invocations.</summary>
    public int SnapshotCaptureCount { get; private set; }

    /// <summary>Last <c>maxEdgePx</c> argument received by <see cref="IWebViewInstance.CaptureOcclusionSnapshotAsync"/>.</summary>
    public int LastSnapshotMaxEdgePx { get; private set; }

    /// <summary>Synthetic snapshot dimensions produced by the default in-memory snapshot generator (defaults to 64x32).</summary>
    public (uint Width, uint Height) SyntheticSnapshotSize { get; set; } = (64u, 32u);

    /// <summary>Optional custom snapshot provider for testing async or late/stale snapshot completions.</summary>
    public Func<int, CancellationToken, ValueTask<WebViewSnapshotResult?>>? SnapshotProvider
    {
        get => _snapshotProvider;
        set => _snapshotProvider = value;
    }

    /// <summary>Optional DOM origin translator override for simulating platform origin mapping (e.g. Android virtual HTTPS).</summary>
    public Func<string, string>? DomOriginResolver
    {
        get => _domOriginResolver;
        set => _domOriginResolver = value;
    }

    /// <summary>Number of <c>GoBack</c> calls.</summary>
    public int GoBackCount { get; private set; }

    /// <summary>Number of <c>GoForward</c> calls.</summary>
    public int GoForwardCount { get; private set; }

    /// <summary>Number of <c>Reload</c> calls.</summary>
    public int ReloadCount { get; private set; }

    /// <summary>Number of <c>Stop</c> calls.</summary>
    public int StopCount { get; private set; }

    /// <summary>Outstanding script requests.</summary>
    public int PendingScripts => PendingScriptCount;

    /// <summary>Queues the result returned by the next evaluated script (otherwise the request stays pending).</summary>
    public void EnqueueScriptResult(WebViewScriptResult result) => _scriptResults.Enqueue(result);

    /// <summary>Simulates a platform navigation request; returns whether it was allowed.</summary>
    public bool SimulateNavigation(string url, WebViewNavigationType type = WebViewNavigationType.LinkActivated, bool isMainFrame = true) =>
        OnNavigationRequested(url, type, isMainFrame);

    /// <summary>Simulates a committed main-frame URL (sets <see cref="WebViewInstanceBase.CurrentOrigin"/>).</summary>
    public void SimulateMainFrameOrigin(string url) => OnUrlChanged(url);

    /// <summary>Simulates a finished load of <paramref name="url"/> with an optional title.</summary>
    public void SimulateLoaded(string url, string? title = null)
    {
        OnUrlChanged(url);
        if (title is not null)
        {
            OnTitleChanged(title);
        }

        OnProgressChanged(1d);
        OnLoadingChanged(false);
        OnLoadFinished(url);
    }

    /// <summary>Simulates a failed load.</summary>
    public void SimulateFailed(string error, int code = -1) => OnLoadFailed(error, code);

    /// <summary>Simulates a progress update (and sets <c>IsLoading</c> while below 1).</summary>
    public void SimulateProgress(double progress)
    {
        OnLoadingChanged(progress < 1d);
        OnProgressChanged(progress);
    }

    /// <summary>Simulates history availability.</summary>
    public void SimulateHistory(bool canGoBack, bool canGoForward = false) => OnHistoryChanged(canGoBack, canGoForward);

    /// <summary>Simulates a page bridge message; returns whether it was delivered.</summary>
    public bool SimulateMessage(string origin, string body, bool isMainFrame = true) => OnBridgeMessage(origin, body, isMainFrame);

    /// <summary>Creates a synthetic zero-LOH <see cref="WebViewSnapshotResult"/> capped at <paramref name="maxEdgePx"/>.</summary>
    public static WebViewSnapshotResult CreateSyntheticSnapshot(double sourceWidth, double sourceHeight, int maxEdgePx = WebViewSnapshotHelper.MaxSnapshotEdgePx)
    {
        (uint w, uint h) = WebViewSnapshotHelper.ComputeCappedDimensions(sourceWidth, sourceHeight, maxEdgePx);
        int byteCount = checked((int)((ulong)w * h * 4UL));
        var buffer = new UnmanagedByteBuffer(byteCount);
        Span<byte> span = buffer.GetWritableSpan(byteCount)[..byteCount];
        for (int i = 0; i < byteCount; i += 4)
        {
            span[i] = 32;
            span[i + 1] = 128;
            span[i + 2] = 224;
            span[i + 3] = 255;
        }

        buffer.SetLength(byteCount);
        return new WebViewSnapshotResult(buffer, w, h);
    }

    /// <inheritdoc />
    protected override string ResolveDomOriginForPostMessage(string logicalOrigin) =>
        _domOriginResolver is not null ? _domOriginResolver(logicalOrigin) : base.ResolveDomOriginForPostMessage(logicalOrigin);

    /// <inheritdoc />
    protected override ValueTask ClearSiteDataCoreAsync(WebViewSiteDataKinds kinds, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        _clearedSiteData.Add(kinds);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    protected override ValueTask<WebViewSnapshotResult?> CaptureOcclusionSnapshotCoreAsync(
        int maxEdgePx,
        CancellationToken cancellationToken)
    {
        SnapshotCaptureCount++;
        LastSnapshotMaxEdgePx = maxEdgePx;
        if (_snapshotProvider is not null)
        {
            return _snapshotProvider(maxEdgePx, cancellationToken);
        }

        (uint w, uint h) = SyntheticSnapshotSize;
        return w == 0 || h == 0
            ? ValueTask.FromResult<WebViewSnapshotResult?>(null)
            : ValueTask.FromResult<WebViewSnapshotResult?>(CreateSyntheticSnapshot(w, h, maxEdgePx));
    }

    /// <inheritdoc />
    protected override void NavigateCore(string absoluteUrl)
    {
        _navigations.Add(absoluteUrl);
        OnLoadingChanged(true);
    }

    /// <inheritdoc />
    protected override void LoadHtmlCore(string html, string? baseUrl) => _loadedHtml.Add(html);

    /// <inheritdoc />
    protected override void GoBackCore() => GoBackCount++;

    /// <inheritdoc />
    protected override void GoForwardCore() => GoForwardCount++;

    /// <inheritdoc />
    protected override void ReloadCore() => ReloadCount++;

    /// <inheritdoc />
    protected override void StopCore()
    {
        StopCount++;
        OnLoadingChanged(false);
    }

    /// <inheritdoc />
    protected override void EvaluateCore(string script, long requestId)
    {
        _evaluated.Add(script);
        if (_scriptResults.TryDequeue(out WebViewScriptResult result))
        {
            OnScriptCompleted(requestId, result.Succeeded, result.Succeeded ? result.Json : result.Error);
        }
    }

    /// <inheritdoc />
    protected override void RunScriptCore(string script) => _postedScripts.Add(script);

    /// <inheritdoc />
    protected override void DisposeCore()
    {
    }
}
