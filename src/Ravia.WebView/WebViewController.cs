namespace Ravia.WebView;

/// <summary>
/// Imperative handle for a <see cref="WebView"/> (bind it with <c>Controller="@_web"</c>): history commands, script
/// evaluation, native → page messages, and live URL/title/progress state. Commands issued before the view is mounted
/// are ignored (state reads return defaults).
/// </summary>
public sealed class WebViewController
{
    private IWebViewInstance? _instance;

    /// <summary>True while a native web view is attached.</summary>
    public bool IsAttached => _instance is not null;

    /// <summary>Current main-frame URL.</summary>
    public Uri? Url => _instance?.Url;

    /// <summary>Current document title.</summary>
    public string? Title => _instance?.Title;

    /// <summary>Estimated load progress in <c>[0, 1]</c>.</summary>
    public double Progress => _instance?.Progress ?? 0d;

    /// <summary>True while loading.</summary>
    public bool IsLoading => _instance?.IsLoading ?? false;

    /// <summary>True when history can go back.</summary>
    public bool CanGoBack => _instance?.CanGoBack ?? false;

    /// <summary>True when history can go forward.</summary>
    public bool CanGoForward => _instance?.CanGoForward ?? false;

    /// <summary>The attached instance (advanced scenarios), or <c>null</c>.</summary>
    public IWebViewInstance? Instance => _instance;

    /// <summary>Starts loading <paramref name="url"/>.</summary>
    public void Navigate(Uri url) => _instance?.Navigate(url);

    /// <summary>Starts loading <paramref name="url"/> when it is an absolute URI.</summary>
    public void Navigate(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed))
        {
            _instance?.Navigate(parsed);
        }
    }

    /// <summary>Loads an HTML string.</summary>
    public void LoadHtml(string html, Uri? baseUrl = null) => _instance?.LoadHtml(html, baseUrl);

    /// <summary>Navigates back.</summary>
    public void GoBack() => _instance?.GoBack();

    /// <summary>Navigates forward.</summary>
    public void GoForward() => _instance?.GoForward();

    /// <summary>Reloads the page.</summary>
    public void Reload() => _instance?.Reload();

    /// <summary>Stops loading.</summary>
    public void Stop() => _instance?.Stop();

    /// <summary>Evaluates JavaScript in the main frame.</summary>
    public ValueTask<WebViewScriptResult> EvaluateJavaScriptAsync(string script, CancellationToken cancellationToken = default) =>
        _instance is { } instance
            ? instance.EvaluateJavaScriptAsync(script, cancellationToken)
            : new ValueTask<WebViewScriptResult>(new WebViewScriptResult(false, null, "not attached"));

    /// <summary>Posts a <c>ravia-message</c> to an allowlisted page; returns <c>false</c> otherwise.</summary>
    public bool PostMessage(string message) => _instance?.PostMessage(message) ?? false;

    /// <summary>Clears the requested site data categories for the attached web view.</summary>
    public ValueTask ClearSiteDataAsync(
        WebViewSiteDataKinds kinds = WebViewSiteDataKinds.All,
        CancellationToken cancellationToken = default) =>
        _instance is { } instance ? instance.ClearSiteDataAsync(kinds, cancellationToken) : ValueTask.CompletedTask;

    internal void Attach(IWebViewInstance? instance) => _instance = instance;

    /// <summary>Detaches <paramref name="expected"/> only if it is still the active attached instance.</summary>
    internal void Detach(IWebViewInstance? expected)
    {
        if (expected is not null && ReferenceEquals(_instance, expected))
        {
            _instance = null;
        }
    }
}
