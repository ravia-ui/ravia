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
    private long _nextScriptId;
    private int _navigatingDepth;
    private bool _disposed;

    /// <summary>Creates the shared state for <paramref name="options"/> and <paramref name="sink"/>.</summary>
    protected WebViewInstanceBase(in WebViewOptions options, IWebViewEventSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        Options = options;
        Sink = sink;
        BridgePolicy = options.JavaScriptEnabled ? new WebViewBridgePolicy(options.AllowedBridgeOrigins) : WebViewBridgePolicy.Disabled;
    }

    /// <summary>Creation options.</summary>
    public WebViewOptions Options { get; }

    /// <summary>Event sink (UI thread).</summary>
    protected IWebViewEventSink Sink { get; }

    /// <summary>Exact-origin bridge policy (empty when JavaScript is off or no origin is allowlisted).</summary>
    public WebViewBridgePolicy BridgePolicy { get; }

    /// <summary>True after <see cref="Dispose()"/>.</summary>
    public bool IsDisposed => _disposed;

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
            ? WebViewNavigationPolicy.Evaluate(url, isMainFrame: true) != WebViewNavigationDecision.Cancel
            : OnNavigationRequested(url.AbsoluteUri, WebViewNavigationType.Other, isMainFrame: true);

        // Belt and braces: whatever the app handler did (including re-entering Navigate), the URL actually loaded must
        // itself pass the policy.
        allowed &= WebViewNavigationPolicy.Evaluate(url, isMainFrame: true) != WebViewNavigationDecision.Cancel;
        if (allowed && !_disposed)
        {
            NavigateCore(url.AbsoluteUri);
        }
    }

    /// <inheritdoc />
    public void LoadHtml(string html, Uri? baseUrl = null)
    {
        ArgumentNullException.ThrowIfNull(html);
        if (!_disposed)
        {
            LoadHtmlCore(html, baseUrl?.AbsoluteUri);
        }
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
        RunScriptCore(WebViewScript.BuildPostMessageScript(message, origin));
        return true;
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
        WebViewNavigatingArgs args = _navigatingDepth == 0 ? _navigatingArgs : new WebViewNavigatingArgs();
        _navigatingDepth++;
        try
        {
            args.Prepare(rawUrl, type, isMainFrame);
            return WebViewNavigationPolicy.Resolve(Sink, args);
        }
        finally
        {
            _navigatingDepth--;
        }
    }

    /// <summary>Platform hook: main-frame URL changed.</summary>
    protected void OnUrlChanged(string? rawUrl)
    {
        Uri? next = !string.IsNullOrEmpty(rawUrl) && Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? parsed) ? parsed : null;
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

    /// <summary>Platform: release native resources.</summary>
    protected abstract void DisposeCore();

    private void RaiseStateChanged()
    {
        if (!_disposed)
        {
            Sink.OnStateChanged();
        }
    }
}
