namespace Ravia.WebView;

/// <summary>
/// Platform web view factory registered on <c>RaviaBridgeServices</c> (<c>UseWebView()</c> + <c>UseAppleWebView()</c> /
/// <c>UseAndroidWebView()</c>). Unreferenced packages trim to 0 B.
/// </summary>
public interface IWebViewService
{
    /// <summary>True when this platform can create native web views.</summary>
    bool IsSupported { get; }

    /// <summary>Optional capabilities (bridge, frame isolation, inspector).</summary>
    WebViewCapabilities Capabilities { get; }

    /// <summary>Creates a native web view on the UI thread; events are delivered to <paramref name="sink"/> on the UI thread.</summary>
    IWebViewInstance Create(in WebViewOptions options, IWebViewEventSink sink);
}

/// <summary>A live native web view owned by one <see cref="WebView"/> component (or app code).</summary>
public interface IWebViewInstance : IDisposable
{
    /// <summary>Interactive overlay surface mounted through <c>&lt;NativeHost&gt;</c>.</summary>
    INativeHostSurface Surface { get; }

    /// <summary>Current main-frame URL.</summary>
    Uri? Url { get; }

    /// <summary>Current document title.</summary>
    string? Title { get; }

    /// <summary>Estimated load progress in <c>[0, 1]</c>.</summary>
    double Progress { get; }

    /// <summary>True while a load is in progress.</summary>
    bool IsLoading { get; }

    /// <summary>True when history can go back.</summary>
    bool CanGoBack { get; }

    /// <summary>True when history can go forward.</summary>
    bool CanGoForward { get; }

    /// <summary>Starts loading <paramref name="url"/>.</summary>
    void Navigate(Uri url);

    /// <summary>Loads an HTML string with an optional base URL.</summary>
    void LoadHtml(string html, Uri? baseUrl = null);

    /// <summary>Navigates back in history.</summary>
    void GoBack();

    /// <summary>Navigates forward in history.</summary>
    void GoForward();

    /// <summary>Reloads the current page.</summary>
    void Reload();

    /// <summary>Stops the current load.</summary>
    void Stop();

    /// <summary>Evaluates <paramref name="script"/> in the main frame and returns its JSON-encoded result.</summary>
    ValueTask<WebViewScriptResult> EvaluateJavaScriptAsync(string script, CancellationToken cancellationToken = default);

    /// <summary>
    /// Dispatches a <c>ravia-message</c> <c>MessageEvent</c> to the page; returns <c>false</c> when the current main-frame
    /// origin is not allowlisted (or the bridge is disabled).
    /// </summary>
    bool PostMessage(string message);
}

/// <summary>Receives web view events on the UI thread.</summary>
public interface IWebViewEventSink
{
    /// <summary>Synchronous navigation request; set <see cref="WebViewNavigatingArgs.Cancel"/> to block it.</summary>
    void OnNavigating(WebViewNavigatingArgs args);

    /// <summary>Main-frame navigation finished or failed.</summary>
    void OnNavigated(in WebViewNavigationResult result);

    /// <summary>URL, title, progress, loading, or history state changed.</summary>
    void OnStateChanged();

    /// <summary>An allowlisted main-frame page posted a bridge message.</summary>
    void OnMessage(in WebViewMessage message);
}
