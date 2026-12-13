namespace Ravia.WebView;

/// <summary>
/// Shared, platform-neutral web view state machine used by the Apple, Android and InMemory adapters: URL/title/progress
/// state, reused <see cref="WebViewNavigatingArgs"/> + <see cref="WebViewNavigationPolicy"/>, exact-origin bridge
/// delivery, origin-gated <see cref="PostMessage"/>, and script request bookkeeping. All members run on the UI thread.
/// </summary>
public abstract class WebViewInstanceBase : IWebViewInstance
{
    private readonly WebViewNavigatingArgs _navigatingArgs = new();
    private readonly Dictionary<long, TaskCompletionSource<WebViewScriptResult>> _pendingScripts = [];
    private readonly IWebViewAssetBundle[] _assetBundles;
    private long _nextScriptId;
    private int _navigatingDepth;
    private bool _disposed;

    /// <summary>Creates the shared state for <paramref name="options"/> and <paramref name="sink"/>.</summary>
    protected WebViewInstanceBase(in WebViewOptions options, IWebViewEventSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        Options = options;
        Sink = sink;
        _assetBundles = SnapshotBundles(options.AssetBundles);
        BridgePolicy = options.JavaScriptEnabled ? new WebViewBridgePolicy(options.AllowedBridgeOrigins) : WebViewBridgePolicy.Disabled;
    }

    /// <summary>Creation options.</summary>
    public WebViewOptions Options { get; }

    /// <summary>Registered local <c>ravia-asset://</c> bundles scoped to this instance.</summary>
    public IReadOnlyList<IWebViewAssetBundle> AssetBundles => _assetBundles;

    /// <summary>Event sink (UI thread).</summary>
    protected IWebViewEventSink Sink { get; }

    /// <summary>Exact-origin bridge policy (empty when JavaScript is off or no origin is allowlisted).</summary>
    public WebViewBridgePolicy BridgePolicy { get; }

    /// <summary>True after <see cref="Dispose()"/>.</summary>
    public bool IsDisposed => _disposed;

    /// <summary>True when <see cref="PostMessage"/> can currently dispatch to an allowlisted main-frame origin.</summary>
    internal bool CanPostMessageNow
    {
        get
        {
            string? origin = CurrentOrigin;
            return !_disposed && !BridgePolicy.IsEmpty && origin is not null && BridgePolicy.IsAllowed(origin);
        }
    }

    /// <inheritdoc />
    public abstract INativeHostSurface Surface { get; }

    /// <inheritdoc />
    public Uri? Url { get; private set; }

    /// <inheritdoc />
    public string? Title { get; private set; }

    /// <inheritdoc />
    public double Progress { get; private set; }

    /// <inheritdoc />
    public bool IsLoading { get; private set; }

    /// <inheritdoc />
    public bool CanGoBack { get; private set; }

    /// <inheritdoc />
    public bool CanGoForward { get; private set; }

    /// <summary>Normalized origin of the current main-frame URL, or <c>null</c>.</summary>
    public string? CurrentOrigin => WebViewBridgePolicy.OriginOf(Url);

    /// <summary>
    /// Translates a normalized logical origin (e.g. <c>ravia-asset://{pkg}</c>) into the DOM <c>location.origin</c>
    /// checked by <see cref="WebViewScript.BuildPostMessageScript(string, string)"/>. Defaults to identity (Apple);
    /// Android overrides to map <c>ravia-asset://{pkg}</c> → <c>https://{pkg}.appassets.ravia.local</c>.
    /// </summary>
    protected virtual string ResolveDomOriginForPostMessage(string logicalOrigin) => logicalOrigin;

    /// <summary>
    /// Resolves a local bundle asset request scoped to this instance's <see cref="AssetBundles"/>.
    /// </summary>
    public WebViewAssetLookupStatus ResolveAsset(
        string? packageId,
        string? rawPath,
        string? httpMethod,
        string? secFetchSite,
        out WebViewAssetResource? resource) =>
        WebViewAssetPath.ResolveRequest(_assetBundles, packageId, rawPath, httpMethod, secFetchSite, out resource);

    /// <summary>
    /// <c>true</c> when the platform engine itself raises a policy callback (<see cref="OnNavigationRequested"/>) for
    /// programmatic loads (WebKit <c>decidePolicyFor</c> does; Android <c>loadUrl</c> does not). Such adapters only get
    /// the policy-level pre-check in <see cref="Navigate"/>, so the app's <c>OnNavigating</c> is asked exactly once.
    /// </summary>
    protected virtual bool PlatformRaisesProgrammaticNavigationPolicy => false;

    /// <inheritdoc />
    /// <remarks>
    /// Programmatic navigation (<c>Source</c>, <see cref="WebViewController.Navigate(Uri)"/>) goes through the same
    /// <c>OnNavigating</c> + <see cref="WebViewNavigationPolicy"/> gate as page navigation, so <c>javascript:</c>,
    /// <c>file:</c> and un-allowed custom schemes never load.
    /// </remarks>
    public void Navigate(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (_disposed || !url.IsAbsoluteUri)
        {
            return;
        }

        bool allowed = PlatformRaisesProgrammaticNavigationPolicy
            ? WebViewNavigationPolicy.Evaluate(url, isMainFrame: true, _assetBundles) != WebViewNavigationDecision.Cancel
            : OnNavigationRequested(url.AbsoluteUri, WebViewNavigationType.Other, isMainFrame: true);

        // Belt and braces: whatever the app handler did (including re-entering Navigate), the URL actually loaded must
        // itself pass the policy.
        allowed &= WebViewNavigationPolicy.Evaluate(url, isMainFrame: true, _assetBundles) != WebViewNavigationDecision.Cancel;
        if (allowed && !_disposed)
        {
            NavigateCore(url.AbsoluteUri);
        }
    }

    /// <inheritdoc />
    public void LoadHtml(string html, Uri? baseUrl = null)
    {
        ArgumentNullException.ThrowIfNull(html);
        if (_disposed)
        {
            return;
        }

        // Align Url/CurrentOrigin eagerly: clear Url immediately when baseUrl is null or not allowlisted so stale
        // origins never authorize PostMessage on untrusted HTML, and seed allowlisted baseUrl immediately so cold-load
        // PostMessage does not race ahead of async platform KVO URL updates.
        string? baseOrigin = WebViewBridgePolicy.OriginOf(baseUrl);
        if (baseUrl is not null && baseOrigin is not null && BridgePolicy.IsAllowed(baseOrigin))
        {
            Url = WebViewAssetOrigin.TryRewriteAndroidUrlToLogical(baseUrl.AbsoluteUri, out string logical) &&
                  Uri.TryCreate(logical, UriKind.Absolute, out Uri? logicalUri)
                ? logicalUri
                : baseUrl;
        }
        else
        {
            Url = null;
        }

        LoadHtmlCore(html, baseUrl?.AbsoluteUri);
    }

    /// <inheritdoc />
    public void GoBack()
    {
        if (!_disposed)
        {
            GoBackCore();
        }
    }

    /// <inheritdoc />
    public void GoForward()
    {
        if (!_disposed)
        {
            GoForwardCore();
        }
    }

    /// <inheritdoc />
    public void Reload()
    {
        if (!_disposed)
        {
            ReloadCore();
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        if (!_disposed)
        {
            StopCore();
        }
    }

    /// <inheritdoc />
    public ValueTask<WebViewScriptResult> EvaluateJavaScriptAsync(string script, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(script);
        if (_disposed)
        {
            return new ValueTask<WebViewScriptResult>(new WebViewScriptResult(false, null, "disposed"));
        }

        if (!Options.JavaScriptEnabled)
        {
            return new ValueTask<WebViewScriptResult>(new WebViewScriptResult(false, null, "JavaScript is disabled"));
        }

        long id = ++_nextScriptId;
        var tcs = new TaskCompletionSource<WebViewScriptResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingScripts[id] = tcs;
        if (cancellationToken.CanBeCanceled)
        {
            _ = cancellationToken.Register(static state =>
            {
                var t = (TaskCompletionSource<WebViewScriptResult>)state!;
                _ = t.TrySetResult(new WebViewScriptResult(false, null, "cancelled"));
            }, tcs);
        }

        EvaluateCore(script, id);
        return new ValueTask<WebViewScriptResult>(tcs.Task);
    }

    /// <inheritdoc />
    public bool PostMessage(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        string? origin = CurrentOrigin;
        if (_disposed || BridgePolicy.IsEmpty || origin is null || !BridgePolicy.IsAllowed(origin))
        {
            return false;
        }

        // The script re-checks top frame + location.origin itself: the page may navigate before it runs.
        string domOrigin = ResolveDomOriginForPostMessage(origin);
        RunScriptCore(WebViewScript.BuildPostMessageScript(message, domOrigin));
        return true;
    }

    /// <inheritdoc />
    public ValueTask ClearSiteDataAsync(
        WebViewSiteDataKinds kinds = WebViewSiteDataKinds.All,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || kinds == WebViewSiteDataKinds.None || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.CompletedTask;
        }

        return ClearSiteDataCoreAsync(kinds, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<WebViewSnapshotResult?> CaptureOcclusionSnapshotAsync(
        int maxEdgePx = WebViewSnapshotHelper.MaxSnapshotEdgePx,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<WebViewSnapshotResult?>(null);
        }

        int clampedMax = Math.Clamp(maxEdgePx, 1, WebViewSnapshotHelper.MaxSnapshotEdgePx);
        return CaptureOcclusionSnapshotCoreAsync(clampedMax, cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (TaskCompletionSource<WebViewScriptResult> pending in _pendingScripts.Values)
        {
            _ = pending.TrySetResult(new WebViewScriptResult(false, null, "disposed"));
        }

        _pendingScripts.Clear();
        DisposeCore();
        GC.SuppressFinalize(this);
    }

    /// <summary>Platform hook: synchronous navigation request. Returns <c>true</c> to allow.</summary>
    protected bool OnNavigationRequested(string rawUrl, WebViewNavigationType type, bool isMainFrame)
    {
        if (_disposed)
        {
            return false;
        }

        // A handler that re-enters navigation (for example calls Navigate from OnNavigating) gets its own args, so the
        // inner request can never overwrite the URL / Cancel the outer decision is evaluated against. The reused
        // instance keeps the common, non-re-entrant path at 0 B.
        string publicUrl = WebViewAssetOrigin.TryRewriteAndroidUrlToLogical(rawUrl, out string logical) ? logical : rawUrl;
        WebViewNavigatingArgs args = _navigatingDepth == 0 ? _navigatingArgs : new WebViewNavigatingArgs();
        _navigatingDepth++;
        try
        {
            args.Prepare(publicUrl, type, isMainFrame);
            return WebViewNavigationPolicy.Resolve(Sink, args, _assetBundles);
        }
        finally
        {
            _navigatingDepth--;
        }
    }

    /// <summary>Platform hook: main-frame URL changed.</summary>
    protected void OnUrlChanged(string? rawUrl)
    {
        string? publicUrl = !string.IsNullOrEmpty(rawUrl) && WebViewAssetOrigin.TryRewriteAndroidUrlToLogical(rawUrl, out string logical)
            ? logical
            : rawUrl;
        Uri? next = !string.IsNullOrEmpty(publicUrl) && Uri.TryCreate(publicUrl, UriKind.Absolute, out Uri? parsed) ? parsed : null;
        if (next == Url)
        {
            return;
        }

        Url = next;
        RaiseStateChanged();
    }

    /// <summary>Platform hook: title changed.</summary>
    protected void OnTitleChanged(string? title)
    {
        string? next = string.IsNullOrEmpty(title) ? null : title;
        if (string.Equals(next, Title, StringComparison.Ordinal))
        {
            return;
        }

        Title = next;
        RaiseStateChanged();
    }

    /// <summary>Platform hook: progress changed.</summary>
    protected void OnProgressChanged(double progress)
    {
        double next = double.IsFinite(progress) ? Math.Clamp(progress, 0d, 1d) : 0d;
        if (next.Equals(Progress))
        {
            return;
        }

        Progress = next;
        RaiseStateChanged();
    }

    /// <summary>Platform hook: loading flag changed.</summary>
    protected void OnLoadingChanged(bool isLoading)
    {
        if (isLoading == IsLoading)
        {
            return;
        }

        IsLoading = isLoading;
        RaiseStateChanged();
    }

    /// <summary>Platform hook: history state changed.</summary>
    protected void OnHistoryChanged(bool canGoBack, bool canGoForward)
    {
        if (canGoBack == CanGoBack && canGoForward == CanGoForward)
        {
            return;
        }

        CanGoBack = canGoBack;
        CanGoForward = canGoForward;
        RaiseStateChanged();
    }

    /// <summary>Platform hook: main-frame load finished.</summary>
    protected void OnLoadFinished(string? rawUrl)
    {
        if (_disposed)
        {
            return;
        }

        if (!string.IsNullOrEmpty(rawUrl))
        {
            OnUrlChanged(rawUrl);
        }

        var result = new WebViewNavigationResult(Url, Succeeded: true);
        Sink.OnNavigated(in result);
    }

    /// <summary>Platform hook: main-frame load failed.</summary>
    protected void OnLoadFailed(string? error, int code)
    {
        if (_disposed)
        {
            return;
        }

        var result = new WebViewNavigationResult(Url, Succeeded: false, error, code);
        Sink.OnNavigated(in result);
    }

    /// <summary>Platform hook: page bridge message; delivered only for the main frame of an allowlisted origin.</summary>
    protected bool OnBridgeMessage(string? origin, string? body, bool isMainFrame)
    {
        if (_disposed || !BridgePolicy.ShouldDeliver(origin, isMainFrame) ||
            !WebViewBridgePolicy.TryNormalizeOrigin(origin, out string normalized))
        {
            return false;
        }

        var message = new WebViewMessage(normalized, body ?? string.Empty);
        Sink.OnMessage(in message);
        return true;
    }

    /// <summary>Platform hook: completes a pending <see cref="EvaluateJavaScriptAsync"/> request.</summary>
    protected void OnScriptCompleted(long requestId, bool succeeded, string? payload)
    {
        if (!_pendingScripts.Remove(requestId, out TaskCompletionSource<WebViewScriptResult>? tcs))
        {
            return;
        }

        _ = tcs.TrySetResult(succeeded
            ? new WebViewScriptResult(true, string.IsNullOrEmpty(payload) ? "null" : payload)
            : new WebViewScriptResult(false, null, payload));
    }

    /// <summary>Number of outstanding script requests (diagnostics/tests).</summary>
    protected int PendingScriptCount => _pendingScripts.Count;

    /// <summary>Platform: load a URL.</summary>
    protected abstract void NavigateCore(string absoluteUrl);

    /// <summary>Platform: load an HTML string.</summary>
    protected abstract void LoadHtmlCore(string html, string? baseUrl);

    /// <summary>Platform: history back.</summary>
    protected abstract void GoBackCore();

    /// <summary>Platform: history forward.</summary>
    protected abstract void GoForwardCore();

    /// <summary>Platform: reload.</summary>
    protected abstract void ReloadCore();

    /// <summary>Platform: stop loading.</summary>
    protected abstract void StopCore();

    /// <summary>Platform: evaluate <paramref name="script"/> and later call <see cref="OnScriptCompleted"/>.</summary>
    protected abstract void EvaluateCore(string script, long requestId);

    /// <summary>Platform: run a fire-and-forget script in the main frame.</summary>
    protected abstract void RunScriptCore(string script);

    /// <summary>Platform: clear requested site data categories.</summary>
    protected virtual ValueTask ClearSiteDataCoreAsync(WebViewSiteDataKinds kinds, CancellationToken cancellationToken)
    {
        _ = kinds;
        _ = cancellationToken;
        return ValueTask.CompletedTask;
    }

    /// <summary>Platform: capture a 1-shot straight-alpha RGBA8 occlusion snapshot capped at <paramref name="maxEdgePx"/>.</summary>
    protected virtual ValueTask<WebViewSnapshotResult?> CaptureOcclusionSnapshotCoreAsync(
        int maxEdgePx,
        CancellationToken cancellationToken)
    {
        _ = maxEdgePx;
        _ = cancellationToken;
        return ValueTask.FromResult<WebViewSnapshotResult?>(null);
    }

    /// <summary>Platform: release native resources.</summary>
    protected abstract void DisposeCore();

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

    private void RaiseStateChanged()
    {
        if (!_disposed)
        {
            Sink.OnStateChanged();
        }
    }
}
