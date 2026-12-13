using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Android.Graphics;
using Android.Net.Http;
using Android.OS;
using Android.Webkit;
using AndroidX.WebKit;
using AWebView = Android.Webkit.WebView;

namespace Ravia.WebView.Android;

/// <summary>
/// WebView/WebChrome clients, the AndroidX web message listener and the script callback. Every Java → managed callback
/// body is guarded: a managed exception escaping into the Java frame (for example from an app <c>OnNavigating</c> or
/// <c>OnMessage</c> handler) would abort the process. Navigation callbacks fail closed (cancel).
/// </summary>
internal sealed partial class AndroidWebViewInstance
{
    private WebResourceResponse? TryInterceptVirtualAssetRequest(IWebResourceRequest? request)
    {
        try
        {
            global::Android.Net.Uri? uri = request?.Url;
            string? host = uri?.Host;
            if (uri is null || !WebViewAssetOrigin.IsAndroidVirtualHost(host))
            {
                return null;
            }

            // Always intercept EVERY *.appassets.ravia.local request (never return null) so misses or unregistered
            // packages never leak to public DNS.
            string? scheme = uri.Scheme;
            int port = uri.Port;
            if (!string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase) ||
                (port != -1 && port != 443) ||
                !WebViewAssetOrigin.TryParseAndroidVirtualHost(host, out string pkg))
            {
                return CreateSyntheticAssetResponse(403, "Forbidden", exactOrigin: null);
            }

            string exactOrigin = WebViewAssetOrigin.FormatAndroidOrigin(pkg);
            string? method = request!.Method;
            string? secFetchSite = FindHeaderIgnoreCase(request.RequestHeaders, "Sec-Fetch-Site");
            string? rawPath = uri.EncodedPath ?? uri.Path;
            WebViewAssetLookupStatus status = ResolveAsset(pkg, rawPath, method, secFetchSite, out WebViewAssetResource? resource);
            if (status != WebViewAssetLookupStatus.Ok || resource is null)
            {
                return CreateSyntheticAssetResponse((int)status, AssetReasonFor(status), exactOrigin);
            }

            var headers = new Dictionary<string, string>(5, StringComparer.Ordinal)
            {
                ["X-Content-Type-Options"] = "nosniff",
                ["Cache-Control"] = "no-store",
                ["Access-Control-Allow-Origin"] = exactOrigin,
                ["Vary"] = "Origin",
            };
            if (resource.ContentLength >= 0)
            {
                headers["Content-Length"] = resource.ContentLength.ToString(CultureInfo.InvariantCulture);
            }

            (string mime, string? encoding) = WebViewMimeTypes.SplitContentType(resource.ContentType);
            if (string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase))
            {
                resource.Dispose();
                return new WebResourceResponse(mime, encoding, 200, "OK", headers, new MemoryStream([], writable: false));
            }

            return new WebResourceResponse(mime, encoding, 200, "OK", headers, resource.Content);
        }
        catch (System.Exception)
        {
            return CreateSyntheticAssetResponse(500, "Internal Server Error", exactOrigin: null);
        }
    }

    private static WebResourceResponse CreateSyntheticAssetResponse(int statusCode, string reason, string? exactOrigin)
    {
        var headers = new Dictionary<string, string>(4, StringComparer.Ordinal)
        {
            ["X-Content-Type-Options"] = "nosniff",
            ["Cache-Control"] = "no-store",
        };
        if (!string.IsNullOrEmpty(exactOrigin))
        {
            headers["Access-Control-Allow-Origin"] = exactOrigin;
            headers["Vary"] = "Origin";
        }

        return new WebResourceResponse(
            "text/plain",
            "utf-8",
            statusCode,
            reason,
            headers,
            new MemoryStream([], writable: false));
    }

    private static string AssetReasonFor(WebViewAssetLookupStatus status) => status switch
    {
        WebViewAssetLookupStatus.Ok => "OK",
        WebViewAssetLookupStatus.Forbidden => "Forbidden",
        WebViewAssetLookupStatus.NotFound => "Not Found",
        WebViewAssetLookupStatus.MethodNotAllowed => "Method Not Allowed",
        _ => "Error",
    };

    private static string? FindHeaderIgnoreCase(IDictionary<string, string>? headers, string name)
    {
        if (headers is null || headers.Count == 0)
        {
            return null;
        }

        foreach (KeyValuePair<string, string> kvp in headers)
        {
            if (string.Equals(kvp.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return kvp.Value;
            }
        }

        return null;
    }

    [ExcludeFromCodeCoverage]
    private sealed class Client(AndroidWebViewInstance owner) : WebViewClient
    {
        public override WebResourceResponse? ShouldInterceptRequest(AWebView? view, IWebResourceRequest? request) =>
            owner.TryInterceptVirtualAssetRequest(request);

        public override bool ShouldOverrideUrlLoading(AWebView? view, IWebResourceRequest? request)
        {
            try
            {
                if (request?.Url is not { } url)
                {
                    return false;
                }

                WebViewNavigationType type = request.IsRedirect
                    ? WebViewNavigationType.Other
                    : request.HasGesture ? WebViewNavigationType.LinkActivated : WebViewNavigationType.Other;
                string target = url.ToString() ?? string.Empty;
                bool allowed = owner.OnNavigationRequested(target, type, request.IsForMainFrame);
                if (allowed && request.IsForMainFrame)
                {
                    bool rewritten = WebViewAssetOrigin.TryRewriteLogicalUrlToAndroid(target, out string androidUrl);
                    string loadTarget = rewritten ? androidUrl : target;
                    owner.NoteMainFrameRequest(loadTarget);
                    if (rewritten)
                    {
                        view?.LoadUrl(loadTarget);
                        return true;
                    }
                }

                return !allowed;
            }
            catch (System.Exception)
            {
                return true;
            }
        }

        public override void OnPageStarted(AWebView? view, string? url, Bitmap? favicon)
        {
            try
            {
                owner.OnUrlChanged(url);
                owner.OnLoadingChanged(true);
            }
            catch (System.Exception)
            {
                // See the type remarks: never unwind into the Java frame.
            }
        }

        public override void OnPageFinished(AWebView? view, string? url)
        {
            try
            {
                owner.OnLoadingChanged(false);
                owner.SyncHistory();
                owner.OnLoadFinished(url);
            }
            catch (System.Exception)
            {
                // See the type remarks: never unwind into the Java frame.
            }
        }

        public override void DoUpdateVisitedHistory(AWebView? view, string? url, bool isReload)
        {
            try
            {
                owner.OnUrlChanged(url);
                owner.SyncHistory();
            }
            catch (System.Exception)
            {
                // See the type remarks: never unwind into the Java frame.
            }
        }

        public override void OnReceivedError(AWebView? view, IWebResourceRequest? request, WebResourceError? error)
        {
            try
            {
                if (request is { IsForMainFrame: true })
                {
                    owner.OnLoadFailed(error?.Description?.ToString(), (int)(error?.ErrorCode ?? ClientError.Unknown));
                }
            }
            catch (System.Exception)
            {
                // See the type remarks: never unwind into the Java frame.
            }
        }

        // TLS is never bypassed. Only a main-frame failure is reported: a sub-resource certificate error (an image or
        // script on another host) is cancelled silently instead of failing the whole navigation. The main frame is
        // matched against the committed URL and against the last main-frame request this view allowed (link clicks,
        // redirects, programmatic and popup loads), which has not committed yet when its handshake fails.
        public override void OnReceivedSslError(AWebView? view, SslErrorHandler? handler, SslError? error)
        {
            handler?.Cancel();
            try
            {
                string? failed = error?.Url;
                if (!string.IsNullOrEmpty(failed) &&
                    (string.Equals(failed, view?.Url, StringComparison.Ordinal) ||
                     string.Equals(failed, owner.Url?.AbsoluteUri, StringComparison.Ordinal) ||
                     string.Equals(failed, owner.Url?.OriginalString, StringComparison.Ordinal) ||
                     string.Equals(failed, owner.LastMainFrameRequest, StringComparison.Ordinal)))
                {
                    owner.OnLoadFailed("TLS error", -11);
                }
            }
            catch (System.Exception)
            {
                // See the type remarks: never unwind into the Java frame.
            }
        }
    }

    [ExcludeFromCodeCoverage]
    private sealed class ChromeClient(AndroidWebViewInstance owner) : WebChromeClient
    {
        public override void OnProgressChanged(AWebView? view, int newProgress)
        {
            try
            {
                owner.OnProgressChanged(newProgress / 100d);
            }
            catch (System.Exception)
            {
                // See the type remarks: never unwind into the Java frame.
            }
        }

        public override void OnReceivedTitle(AWebView? view, string? title)
        {
            try
            {
                owner.OnTitleChanged(title);
            }
            catch (System.Exception)
            {
                // See the type remarks: never unwind into the Java frame.
            }
        }

        // window.open / target=_blank: the real target URL is only known once a WebView starts loading it (the hit-test
        // result is wrong for script-opened windows), so hand WebKit a transient WebView, read its first navigation,
        // route it through OnNavigating + the policy as NewWindow, and load it in this view unless cancelled.
        public override bool OnCreateWindow(AWebView? view, bool isDialog, bool isUserGesture, Message? resultMsg)
        {
            try
            {
                // JavaScriptCanOpenWindowsAutomatically=false already blocks script popups without a gesture; this keeps
                // a non-gesture request from ever allocating a transient WebView.
                if (!isUserGesture || owner.IsDisposed ||
                    view?.Context is not { } context || resultMsg?.Obj is not AWebView.WebViewTransport transport)
                {
                    return false;
                }

                var popup = new AWebView(context);

                // Known gap: WebKit may already have issued the popup's first request by the time OnPageStarted (the
                // fallback when ShouldOverrideUrlLoading is skipped) stops it. The transient view therefore runs with
                // the most restrictive settings so a page that slips through can't execute script or persist state.
                WebSettings settings = popup.Settings;
                settings.JavaScriptEnabled = false;
                settings.DomStorageEnabled = false;
                settings.AllowFileAccess = false;
                settings.AllowContentAccess = false;
                var client = new PopupClient(owner, view, popup);
                popup.SetWebViewClient(client);
                owner.TrackPopup(popup);
                transport.WebView = popup;
                resultMsg.SendToTarget();

                // A popup that never navigates (window.open() with no URL) is reclaimed after a grace period.
                _ = MainHandler.PostDelayed(client.Expire, PopupGraceMs);
                return true;
            }
            catch (System.Exception)
            {
                return false;
            }
        }
    }

    /// <summary>Captures the first URL of a transient <c>window.open</c> WebView, then destroys it (also on a main-frame
    /// error, after <see cref="PopupGraceMs"/> with no URL, and when the owning instance is disposed).</summary>
    [ExcludeFromCodeCoverage]
    private sealed class PopupClient(AndroidWebViewInstance owner, AWebView parent, AWebView popup) : WebViewClient
    {
        private bool _handled;

        public override WebResourceResponse? ShouldInterceptRequest(AWebView? view, IWebResourceRequest? request) =>
            owner.TryInterceptVirtualAssetRequest(request);

        public override bool ShouldOverrideUrlLoading(AWebView? view, IWebResourceRequest? request)
        {
            HandleFirstUrl(request?.Url?.ToString());
            return true;
        }

        public override void OnPageStarted(AWebView? view, string? url, Bitmap? favicon)
        {
            view?.StopLoading();
            HandleFirstUrl(url);
        }

        public override void OnReceivedError(AWebView? view, IWebResourceRequest? request, WebResourceError? error)
        {
            if (request is { IsForMainFrame: true })
            {
                Expire();
            }
        }

        /// <summary>Releases a popup that never produced a usable URL (also the delayed main-looper callback).</summary>
        public void Expire()
        {
            if (_handled)
            {
                return;
            }

            _handled = true;
            try
            {
                owner.ReleasePopup(popup);
            }
            catch (System.Exception)
            {
                // See the AndroidWebViewInstance client remarks: never unwind into the Java frame.
            }
        }

        private void HandleFirstUrl(string? url)
        {
            if (_handled || string.IsNullOrEmpty(url) || url == "about:blank")
            {
                return;
            }

            _handled = true;
            try
            {
                if (!owner.IsDisposed && owner.OnNavigationRequested(url, WebViewNavigationType.NewWindow, isMainFrame: true))
                {
                    string targetUrl = WebViewAssetOrigin.TryRewriteLogicalUrlToAndroid(url, out string androidUrl)
                        ? androidUrl
                        : url;
                    owner.NoteMainFrameRequest(targetUrl);
                    parent.LoadUrl(targetUrl);
                }
            }
            catch (System.Exception)
            {
                // See the AndroidWebViewInstance client remarks: never unwind into the Java frame.
            }
            finally
            {
                owner.ReleasePopup(popup);
            }
        }
    }

    [ExcludeFromCodeCoverage]
    private sealed class MessageListener(AndroidWebViewInstance owner) : Java.Lang.Object, WebViewCompat.IWebMessageListener
    {
        public void OnPostMessage(
            AWebView? view,
            WebMessageCompat? message,
            global::Android.Net.Uri? sourceOrigin,
            bool isMainFrame,
            JavaScriptReplyProxy? replyProxy)
        {
            try
            {
                // The bridge carries strings only: WebMessageCompat.getData() throws for ArrayBuffer messages.
                if (message is null || message.Type != WebMessageCompat.TypeString)
                {
                    return;
                }

                // Defense in depth: WebView already filters by allowedOriginRules; re-check main frame + exact origin.
                _ = owner.OnBridgeMessage(sourceOrigin?.ToString(), message.Data, isMainFrame);
            }
            catch (System.Exception)
            {
                // See the AndroidWebViewInstance client remarks: never unwind into the Java frame.
            }
        }
    }

    [ExcludeFromCodeCoverage]
    private sealed class ScriptCallback(AndroidWebViewInstance owner, long requestId) : Java.Lang.Object, IValueCallback
    {
        public void OnReceiveValue(Java.Lang.Object? value)
        {
            try
            {
                owner.OnScriptCompleted(requestId, succeeded: true, value?.ToString());
            }
            catch (System.Exception)
            {
                // See the AndroidWebViewInstance client remarks: never unwind into the Java frame.
            }
        }
    }

    [ExcludeFromCodeCoverage]
    private sealed class VoidValueCallback(TaskCompletionSource tcs) : Java.Lang.Object, IValueCallback
    {
        public void OnReceiveValue(Java.Lang.Object? value)
        {
            _ = value;
            _ = tcs.TrySetResult();
        }
    }
}
