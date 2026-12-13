namespace Ravia.WebView;

/// <summary>
/// Exact-origin allowlist for the page → native bridge (D13). Origins are normalized to lower-case
/// <c>scheme://host[:port]</c> with default ports elided (a WebKit <c>securityOrigin.port == 0</c> means the default port).
/// Messages are delivered only from the main frame of an exactly allowlisted origin; no wildcards.
/// </summary>
public sealed class WebViewBridgePolicy
{
    private readonly string[] _origins;

    /// <summary>Creates a policy from raw origins; invalid or wildcard entries are dropped.</summary>
    public WebViewBridgePolicy(IReadOnlyList<string>? origins)
    {
        _origins = WebViewOriginRules.Build(origins);
    }

    /// <summary>A policy that allows nothing (bridge disabled).</summary>
    public static WebViewBridgePolicy Disabled { get; } = new(null);

    /// <summary>Normalized allowlisted origins.</summary>
    public IReadOnlyList<string> Origins => _origins;

    /// <summary>True when no origin is allowlisted (the bridge is not installed at all).</summary>
    public bool IsEmpty => _origins.Length == 0;

    /// <summary>
    /// Normalizes <paramref name="value"/> (an origin or a URL) to <c>scheme://host[:port]</c>. Fails for wildcards,
    /// non-network schemes, user info, or origins carrying a path, query, or fragment.
    /// </summary>
    public static bool TryNormalizeOrigin(string? value, out string origin)
    {
        origin = string.Empty;
        if (string.IsNullOrWhiteSpace(value) || value.Contains('*', StringComparison.Ordinal))
        {
            return false;
        }

        string trimmed = value.Trim();
        if (trimmed.EndsWith(":0", StringComparison.Ordinal))
        {
            trimmed = trimmed[..^2];
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            string.IsNullOrEmpty(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            (uri.AbsolutePath.Length > 1))
        {
            return false;
        }

        string host = uri.IdnHost.ToLowerInvariant();
        if (uri.HostNameType == UriHostNameType.IPv6)
        {
            host = "[" + host.Trim('[', ']') + "]";
        }

        origin = uri.IsDefaultPort
            ? string.Concat(uri.Scheme, "://", host)
            : string.Concat(uri.Scheme, "://", host, ":", uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return true;
    }

    /// <summary>Returns the normalized origin of an absolute URL (used to gate <c>PostMessage</c>), or <c>null</c>.</summary>
    public static string? OriginOf(Uri? url)
    {
        if (url is null || !url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        return TryNormalizeOrigin(url.GetLeftPart(UriPartial.Authority), out string origin) ? origin : null;
    }

    /// <summary>True when <paramref name="origin"/> normalizes to an allowlisted origin.</summary>
    public bool IsAllowed(string? origin)
    {
        if (_origins.Length == 0 || !TryNormalizeOrigin(origin, out string normalized))
        {
            return false;
        }

        for (int i = 0; i < _origins.Length; i++)
        {
            if (string.Equals(_origins[i], normalized, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Defense-in-depth delivery check: main frame and exact allowlisted origin.</summary>
    public bool ShouldDeliver(string? origin, bool isMainFrame) => isMainFrame && IsAllowed(origin);

    /// <summary>True when the bridge set of this policy equals <paramref name="origins"/> after normalization.</summary>
    public bool SameAs(IReadOnlyList<string>? origins)
    {
        string[] other = WebViewOriginRules.Build(origins);
        return other.AsSpan().SequenceEqual(_origins);
    }
}
