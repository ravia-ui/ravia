namespace Ravia.WebView;

/// <summary>
/// Default <see cref="IWebViewService"/> when no platform adapter is registered: <see cref="IsSupported"/> is
/// <c>false</c> and <see cref="WebView"/> renders a placeholder box. <see cref="Create"/> returns an inert instance.
/// </summary>
public sealed class UnsupportedWebViewService : IWebViewService
{
    /// <summary>Shared instance.</summary>
    public static UnsupportedWebViewService Instance { get; } = new();

    private UnsupportedWebViewService()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public WebViewCapabilities Capabilities => WebViewCapabilities.None;

    /// <inheritdoc />
    public IWebViewInstance Create(in WebViewOptions options, IWebViewEventSink sink) => new InertInstance(in options, sink);

    private sealed class InertSurface : WebViewSurfaceBase
    {
    }

    private sealed class InertInstance(in WebViewOptions options, IWebViewEventSink sink) : WebViewInstanceBase(in options, sink)
    {
        private readonly InertSurface _surface = new();

        public override INativeHostSurface Surface => _surface;

        protected override void NavigateCore(string absoluteUrl)
        {
        }

        protected override void LoadHtmlCore(string html, string? baseUrl)
        {
        }

        protected override void GoBackCore()
        {
        }

        protected override void GoForwardCore()
        {
        }

        protected override void ReloadCore()
        {
        }

        protected override void StopCore()
        {
        }

        protected override void EvaluateCore(string script, long requestId) =>
            OnScriptCompleted(requestId, succeeded: false, "WebView is not supported on this platform");

        protected override void RunScriptCore(string script)
        {
        }

        protected override void DisposeCore()
        {
        }
    }
}
