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

    /// <summary>Classifies <paramref name="url"/> for a main-frame or sub-frame navigation (no registered local bundles).</summary>
    public static WebViewNavigationDecision Evaluate(Uri url, bool isMainFrame) =>
        Evaluate(url, isMainFrame, assetBundles: null);

    /// <summary>
    /// Classifies <paramref name="url"/> for a main-frame or sub-frame navigation, allowing <c>ravia-asset://{pkg}</c>
    /// and Android virtual <c>https://{pkg}.appassets.ravia.local</c> URLs only when <c>{pkg}</c> is registered in
    /// <paramref name="assetBundles"/>.
    /// </summary>
    public static WebViewNavigationDecision Evaluate(
        Uri url,
        bool isMainFrame,
        IReadOnlyList<IWebViewAssetBundle>? assetBundles)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri)
        {
            return WebViewNavigationDecision.Cancel;
        }

        string scheme = url.Scheme;
        if (string.Equals(scheme, WebViewAssetOrigin.LogicalScheme, StringComparison.OrdinalIgnoreCase))
        {
            return WebViewAssetOrigin.TryParseLogicalUrl(url, out string pkg, out _) && HasBundle(assetBundles, pkg)
                ? WebViewNavigationDecision.Allow
                : WebViewNavigationDecision.Cancel;
        }

        if (scheme == Uri.UriSchemeHttps || scheme == Uri.UriSchemeHttp)
        {
            if (WebViewAssetOrigin.IsAndroidVirtualHost(url.Host))
            {
                return scheme == Uri.UriSchemeHttps &&
                       url.IsDefaultPort &&
                       WebViewAssetOrigin.TryParseAndroidVirtualHost(url.Host, out string pkg) &&
                       HasBundle(assetBundles, pkg)
                    ? WebViewNavigationDecision.Allow
                    : WebViewNavigationDecision.Cancel;
            }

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
    public static bool Resolve(IWebViewEventSink? sink, WebViewNavigatingArgs args) =>
        Resolve(sink, args, assetBundles: null);

    /// <summary>
    /// Runs the app sink first, then the instance-scoped policy (with <paramref name="assetBundles"/>), and returns
    /// whether the platform should allow the request.
    /// </summary>
    public static bool Resolve(
        IWebViewEventSink? sink,
        WebViewNavigatingArgs args,
        IReadOnlyList<IWebViewAssetBundle>? assetBundles)
    {
        ArgumentNullException.ThrowIfNull(args);
        sink?.OnNavigating(args);
        if (args.Cancel || !args.IsWellFormed)
        {
            return false;
        }

        return Evaluate(args.Url, args.IsMainFrame, assetBundles) switch
        {
            WebViewNavigationDecision.Allow => true,
            WebViewNavigationDecision.AskApp => args.CustomSchemeAllowed,
            _ => false,
        };
    }

    private static bool HasBundle(IReadOnlyList<IWebViewAssetBundle>? assetBundles, string packageId)
    {
        if (assetBundles is null || assetBundles.Count == 0)
        {
            return false;
        }

        for (int i = 0; i < assetBundles.Count; i++)
        {
            IWebViewAssetBundle bundle = assetBundles[i];
            if (bundle is not null && string.Equals(bundle.PackageId, packageId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
