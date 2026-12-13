using System.Diagnostics.CodeAnalysis;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Android.Webkit;
using AndroidX.WebKit;
using Java.Nio;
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
        settings.CacheMode = options.Ephemeral ? CacheModes.NoCache : CacheModes.Default;
        if (!string.IsNullOrEmpty(options.UserAgentSuffix))
        {
            settings.UserAgentString = string.Concat(settings.UserAgentString, " ", options.UserAgentSuffix);
        }

        ApplyCookiePolicy(_view, options.CookiePolicy);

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
            List<string> rules = BuildAndroidOriginRules(BridgePolicy.Origins);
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

    protected override string ResolveDomOriginForPostMessage(string logicalOrigin) =>
        WebViewAssetOrigin.TryTranslateLogicalOriginToAndroid(logicalOrigin, out string androidOrigin)
            ? androidOrigin
            : logicalOrigin;

    protected override void NavigateCore(string absoluteUrl)
    {
        string targetUrl = WebViewAssetOrigin.TryRewriteLogicalUrlToAndroid(absoluteUrl, out string androidUrl)
            ? androidUrl
            : absoluteUrl;
        NoteMainFrameRequest(targetUrl);
        _view.LoadUrl(targetUrl);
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

    protected override void LoadHtmlCore(string html, string? baseUrl)
    {
        string? effectiveBase = !string.IsNullOrEmpty(baseUrl) &&
            WebViewAssetOrigin.TryRewriteLogicalUrlToAndroid(baseUrl, out string androidBase)
            ? androidBase
            : baseUrl;
        _view.LoadDataWithBaseURL(effectiveBase, html, "text/html", "utf-8", null);
    }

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

    protected override async ValueTask ClearSiteDataCoreAsync(WebViewSiteDataKinds kinds, CancellationToken cancellationToken)
    {
        if (IsDisposed || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        // Isolate per-view cache/history clearing from process-wide CookieManager/WebStorage clearing.
        if ((kinds & WebViewSiteDataKinds.Cache) != 0)
        {
            _view.ClearCache(includeDiskFiles: true);
        }

        if ((kinds & WebViewSiteDataKinds.History) != 0)
        {
            _view.ClearHistory();
        }

        if ((kinds & WebViewSiteDataKinds.Storage) != 0)
        {
            WebStorage.Instance?.DeleteAllData();
        }

        if ((kinds & WebViewSiteDataKinds.Cookies) != 0 && CookieManager.Instance is { } cookieManager)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using CancellationTokenRegistration reg = cancellationToken.Register(
                static state => _ = ((TaskCompletionSource)state!).TrySetResult(),
                tcs);
            cookieManager.RemoveAllCookies(new VoidValueCallback(tcs));
            await tcs.Task;
            cookieManager.Flush();
        }
    }

    protected override unsafe ValueTask<WebViewSnapshotResult?> CaptureOcclusionSnapshotCoreAsync(
        int maxEdgePx,
        CancellationToken cancellationToken)
    {
        if (IsDisposed || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<WebViewSnapshotResult?>(null);
        }

        // Draw the clipping FrameLayout when attached so scroll offset and overlay clipping match the visible viewport.
        View target = _view.Parent is FrameLayout { Width: > 0, Height: > 0 } clip ? clip : _view;
        int srcW = target.Width;
        int srcH = target.Height;
        if (srcW <= 0 || srcH <= 0)
        {
            return ValueTask.FromResult<WebViewSnapshotResult?>(null);
        }

        (uint dstW, uint dstH) = WebViewSnapshotHelper.ComputeCappedDimensions(srcW, srcH, maxEdgePx);
        if (dstW == 0 || dstH == 0)
        {
            return ValueTask.FromResult<WebViewSnapshotResult?>(null);
        }

        using Bitmap? bitmap = Bitmap.CreateBitmap((int)dstW, (int)dstH, Bitmap.Config.Argb8888!);
        if (bitmap is null)
        {
            return ValueTask.FromResult<WebViewSnapshotResult?>(null);
        }

        try
        {
            using (var canvas = new Canvas(bitmap))
            {
                canvas.Scale((float)dstW / srcW, (float)dstH / srcH);
                if (ReferenceEquals(target, _view))
                {
                    canvas.Translate(-_view.ScrollX, -_view.ScrollY);
                }

                target.Draw(canvas);
            }

            int byteCount = checked((int)((ulong)dstW * dstH * 4UL));
            using ByteBuffer? direct = ByteBuffer.AllocateDirect(byteCount);
            if (direct is null)
            {
                return ValueTask.FromResult<WebViewSnapshotResult?>(null);
            }

            bitmap.CopyPixelsToBuffer(direct);
            nint directPtr = JNIEnv.GetDirectBufferAddress(direct.Handle);
            if (directPtr == 0)
            {
                return ValueTask.FromResult<WebViewSnapshotResult?>(null);
            }

            WebViewSnapshotResult? result = WebViewSnapshotHelper.CopyFromNativeRgba8(
                (byte*)directPtr,
                byteCount,
                dstW,
                dstH,
                isPremultiplied: true);
            return ValueTask.FromResult(result);
        }
        finally
        {
            bitmap.Recycle();
        }
    }

    protected override void DisposeCore()
    {
        _lifecycle?.Dispose();
        if (_bridgeInstalled)
        {
            WebViewCompat.RemoveWebMessageListener(_view, WebViewScript.BridgeObjectName);
        }

        if (Options.Ephemeral)
        {
            _view.ClearCache(includeDiskFiles: true);
            _view.ClearHistory();
        }

        _view.StopLoading();
        _view.SetWebViewClient(new WebViewClient());
        _view.SetWebChromeClient(null);
        if (_view.Parent is ViewGroup parent)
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

    private static void ApplyCookiePolicy(AWebView view, WebViewCookiePolicy policy)
    {
        CookieManager? cm = CookieManager.Instance;
        if (cm is null)
        {
            return;
        }

        switch (policy)
        {
            case WebViewCookiePolicy.BlockAll:
                cm.SetAcceptCookie(false);
                cm.SetAcceptThirdPartyCookies(view, false);
                break;
            case WebViewCookiePolicy.BlockThirdParty:
                cm.SetAcceptCookie(true);
                cm.SetAcceptThirdPartyCookies(view, false);
                break;
            default:
                cm.SetAcceptCookie(true);
                cm.SetAcceptThirdPartyCookies(view, true);
                break;
        }
    }

    private static List<string> BuildAndroidOriginRules(IReadOnlyList<string> logicalOrigins)
    {
        var rules = new List<string>(logicalOrigins.Count);
        for (int i = 0; i < logicalOrigins.Count; i++)
        {
            string origin = logicalOrigins[i];
            rules.Add(WebViewAssetOrigin.TryTranslateLogicalOriginToAndroid(origin, out string androidOrigin)
                ? androidOrigin
                : origin);
        }

        return rules;
    }

    private void SyncHistory() => OnHistoryChanged(_view.CanGoBack(), _view.CanGoForward());
}
