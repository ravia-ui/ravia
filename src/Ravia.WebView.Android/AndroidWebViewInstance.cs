using System.Diagnostics.CodeAnalysis;
using Android.OS;
using Android.Webkit;
using AndroidX.WebKit;
using Ravia.Host.Android;
using AWebView = Android.Webkit.WebView;

namespace Ravia.WebView.Android;

/// <summary>One framework <c>android.webkit.WebView</c> driven by the shared <see cref="WebViewInstanceBase"/> state machine.</summary>
[ExcludeFromCodeCoverage]
internal sealed partial class AndroidWebViewInstance : WebViewInstanceBase, IAndroidLifecycleObserver
{
    /// <summary>Grace period after which a <c>window.open</c> popup that never navigated is destroyed.</summary>
    private const long PopupGraceMs = 10_000;

    private readonly AWebView _view;
    private readonly AndroidWebViewSurface _surface;
    private readonly IDisposable? _lifecycle;
    private readonly bool _bridgeInstalled;
    private readonly List<AWebView> _popups = [];

    public AndroidWebViewInstance(in WebViewOptions options, IWebViewEventSink sink, Activity activity, IAndroidHostHooks? hooks)
        : base(in options, sink)
    {
        _view = new AWebView(activity);
        WebSettings settings = _view.Settings;
        settings.JavaScriptEnabled = options.JavaScriptEnabled;
        settings.DomStorageEnabled = true;
        settings.AllowFileAccess = false;
        settings.AllowContentAccess = false;
        settings.JavaScriptCanOpenWindowsAutomatically = false;
        settings.MixedContentMode = MixedContentHandling.NeverAllow;
        settings.SetSupportMultipleWindows(true);
        if (!string.IsNullOrEmpty(options.UserAgentSuffix))
        {
            settings.UserAgentString = string.Concat(settings.UserAgentString, " ", options.UserAgentSuffix);
        }

#if DEBUG
        if (options.InspectableInDebug)
        {
            AWebView.SetWebContentsDebuggingEnabled(true);
        }
#endif

        _view.SetWebViewClient(new Client(this));
        _view.SetWebChromeClient(new ChromeClient(this));
        if (options.JavaScriptEnabled && !BridgePolicy.IsEmpty &&
            WebViewFeature.IsFeatureSupported(WebViewFeature.WebMessageListener))
        {
            var rules = new List<string>(BridgePolicy.Origins);
            WebViewCompat.AddWebMessageListener(_view, WebViewScript.BridgeObjectName, rules, new MessageListener(this));
            _bridgeInstalled = true;
        }

        _surface = new AndroidWebViewSurface(_view);
        _lifecycle = hooks?.RegisterLifecycleObserver(this);
    }

    public override INativeHostSurface Surface => _surface;

    private static Handler MainHandler { get; } = new(Looper.MainLooper!);

    /// <summary>URL of the last main-frame request this view allowed (not yet committed while its TLS handshake runs).</summary>
    private string? LastMainFrameRequest { get; set; }

    public void OnPause(Activity activity)
    {
        if (!IsDisposed)
        {
            _view.OnPause();
        }
    }

    public void OnResume(Activity activity)
    {
        if (!IsDisposed)
        {
            _view.OnResume();
        }
    }

    protected override void NavigateCore(string absoluteUrl)
    {
        NoteMainFrameRequest(absoluteUrl);
        _view.LoadUrl(absoluteUrl);
    }

    private void NoteMainFrameRequest(string url) => LastMainFrameRequest = url;

    private void TrackPopup(AWebView popup) => _popups.Add(popup);

    // Destroying a WebView inside its own client callback is unsafe: always defer to the next main-looper turn.
    // Idempotent: only a popup still tracked here is destroyed.
    private void ReleasePopup(AWebView popup)
    {
        if (_popups.Remove(popup))
        {
            _ = MainHandler.Post(popup.Destroy);
        }
    }

    protected override void LoadHtmlCore(string html, string? baseUrl) =>
        _view.LoadDataWithBaseURL(baseUrl, html, "text/html", "utf-8", null);

    protected override void GoBackCore()
    {
        if (_view.CanGoBack())
        {
            _view.GoBack();
        }
    }

    protected override void GoForwardCore()
    {
        if (_view.CanGoForward())
        {
            _view.GoForward();
        }
    }

    protected override void ReloadCore() => _view.Reload();

    protected override void StopCore() => _view.StopLoading();

    protected override void EvaluateCore(string script, long requestId) =>
        _view.EvaluateJavascript(script, new ScriptCallback(this, requestId));

    protected override void RunScriptCore(string script) => _view.EvaluateJavascript(script, null);

    protected override void DisposeCore()
    {
        _lifecycle?.Dispose();
        if (_bridgeInstalled)
        {
            WebViewCompat.RemoveWebMessageListener(_view, WebViewScript.BridgeObjectName);
        }

        _view.StopLoading();
        _view.SetWebViewClient(new WebViewClient());
        _view.SetWebChromeClient(null);
        if (_view.Parent is global::Android.Views.ViewGroup parent)
        {
            parent.RemoveView(_view);
        }

        _surface.NativeView = null;
        _view.Destroy();
        for (int i = _popups.Count - 1; i >= 0; i--)
        {
            ReleasePopup(_popups[i]);
        }
    }

    private void SyncHistory() => OnHistoryChanged(_view.CanGoBack(), _view.CanGoForward());
}
