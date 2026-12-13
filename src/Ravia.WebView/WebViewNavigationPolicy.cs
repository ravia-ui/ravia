namespace Ravia.WebView;

/// <summary>
/// Security policy applied <b>after</b> the app's <c>OnNavigating</c> callback (D12): <c>file:</c>, top-level
/// <c>javascript:</c> and <c>intent:</c> are always cancelled; <c>http</c>/<c>https</c>, <c>about:blank</c>/<c>about:srcdoc</c>
/// and <c>data:</c>/<c>blob:</c> sub-resources are allowed; any other (custom) scheme is cancelled unless the app called
/// <see cref="WebViewNavigatingArgs.AllowCustomScheme"/>. URL interception is the authoritative 3DS/SSO completion signal.
/// </summary>
public static class WebViewNavigationPolicy
{
    /// <summary>Cached <c>about:blank</c> URI.</summary>
    public static Uri AboutBlank { get; } = new("about:blank");

    /// <summary>Classifies <paramref name="url"/> for a main-frame or sub-frame navigation.</summary>
    public static WebViewNavigationDecision Evaluate(Uri url, bool isMainFrame)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri)
        {
            return WebViewNavigationDecision.Cancel;
        }

        string scheme = url.Scheme;
        if (scheme == Uri.UriSchemeHttps || scheme == Uri.UriSchemeHttp)
        {
            return WebViewNavigationDecision.Allow;
        }

        if (scheme == Uri.UriSchemeFile || string.Equals(scheme, "intent", StringComparison.OrdinalIgnoreCase))
        {
            return WebViewNavigationDecision.Cancel;
        }

        if (string.Equals(scheme, "javascript", StringComparison.OrdinalIgnoreCase))
        {
            return isMainFrame ? WebViewNavigationDecision.Cancel : WebViewNavigationDecision.Allow;
        }

        if (string.Equals(scheme, "about", StringComparison.OrdinalIgnoreCase))
        {
            string rest = url.OriginalString.Length > 6 ? url.OriginalString[6..] : string.Empty;
            return rest.Equals("blank", StringComparison.OrdinalIgnoreCase) || rest.Equals("srcdoc", StringComparison.OrdinalIgnoreCase)
                ? WebViewNavigationDecision.Allow
                : WebViewNavigationDecision.Cancel;
        }

        if (string.Equals(scheme, "data", StringComparison.OrdinalIgnoreCase))
        {
            return isMainFrame ? WebViewNavigationDecision.Cancel : WebViewNavigationDecision.Allow;
        }

        if (string.Equals(scheme, "blob", StringComparison.OrdinalIgnoreCase))
        {
            return WebViewNavigationDecision.Allow;
        }

        return WebViewNavigationDecision.AskApp;
    }

    /// <summary>
    /// Runs the app sink first, then the policy, and returns whether the platform should allow the request.
    /// <paramref name="args"/> must already be <see cref="WebViewNavigatingArgs.Prepare"/>d.
    /// </summary>
    public static bool Resolve(IWebViewEventSink? sink, WebViewNavigatingArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        sink?.OnNavigating(args);
        if (args.Cancel || !args.IsWellFormed)
        {
            return false;
        }

        return Evaluate(args.Url, args.IsMainFrame) switch
        {
            WebViewNavigationDecision.Allow => true,
            WebViewNavigationDecision.AskApp => args.CustomSchemeAllowed,
            _ => false,
        };
    }
}
