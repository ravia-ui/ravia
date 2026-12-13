namespace Ravia.WebView;

/// <summary>
/// Validation and platform-origin translation helpers for local <c>ravia-asset://{packageId}</c> web bundles.
/// </summary>
/// <remarks>
/// Public Ravia URLs, <see cref="WebViewMessage.Origin"/>, and <see cref="WebViewOptions.AllowedBridgeOrigins"/> always
/// use the portable logical origin <c>ravia-asset://{packageId}</c>. On Apple (<c>WKURLSchemeHandler</c>), the DOM
/// origin matches the logical origin directly; on Android (<c>ShouldInterceptRequest</c>), Chromium loads the bundle
/// under the virtual HTTPS origin <c>https://{packageId}.appassets.ravia.local</c> so ES modules, <c>fetch()</c>, and
/// <c>WebViewCompat.addWebMessageListener</c> work with full same-origin security.
/// </remarks>
public static class WebViewAssetOrigin
{
    /// <summary>Portable logical URL scheme for local Ravia web bundles.</summary>
    public const string LogicalScheme = "ravia-asset";

    /// <summary>Virtual HTTPS host suffix used on Android for local Ravia web bundles.</summary>
    public const string AndroidHostSuffix = ".appassets.ravia.local";

    /// <summary>Bare virtual root domain reserved on Android so requests never leak to public DNS.</summary>
    public const string AndroidRootDomain = "appassets.ravia.local";

    /// <summary>
    /// Validates and normalizes a bundle package identifier (<c>1..63</c> ASCII lowercase letters, digits, or internal
    /// hyphens — a single DNS label so both <c>ravia-asset://{pkg}</c> and <c>https://{pkg}.appassets.ravia.local</c>
    /// are unambiguous).
    /// </summary>
    public static bool TryValidatePackageId(string? packageId, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(packageId))
        {
            return false;
        }

        ReadOnlySpan<char> span = packageId.AsSpan().Trim();
        if (span.Length == 0 || span.Length > 63 || span[0] == '-' || span[^1] == '-')
        {
            return false;
        }

        Span<char> buf = stackalloc char[span.Length];
        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (c is >= 'A' and <= 'Z')
            {
                buf[i] = (char)(c + ('a' - 'A'));
            }
            else if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')
            {
                buf[i] = c;
            }
            else
            {
                return false;
            }
        }

        normalized = new string(buf);
        return true;
    }

    /// <summary>Formats the normalized logical origin <c>ravia-asset://{packageId}</c>.</summary>
    public static string FormatLogicalOrigin(string packageId)
    {
        if (!TryValidatePackageId(packageId, out string normalized))
        {
            throw new ArgumentException($"Invalid Ravia web asset package id '{packageId}'.", nameof(packageId));
        }

        return string.Concat(LogicalScheme, "://", normalized);
    }

    /// <summary>Formats the normalized Android virtual DOM origin <c>https://{packageId}.appassets.ravia.local</c>.</summary>
    public static string FormatAndroidOrigin(string packageId)
    {
        if (!TryValidatePackageId(packageId, out string normalized))
        {
            throw new ArgumentException($"Invalid Ravia web asset package id '{packageId}'.", nameof(packageId));
        }

        return string.Concat("https://", normalized, AndroidHostSuffix);
    }

    /// <summary>
    /// Parses a bare logical origin (<c>ravia-asset://{pkg}</c>, optional trailing slash, no path/query/fragment/port).
    /// </summary>
    public static bool TryParseLogicalOrigin(string? value, out string packageId, out string normalizedOrigin)
    {
        packageId = string.Empty;
        normalizedOrigin = string.Empty;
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
            !string.Equals(uri.Scheme, LogicalScheme, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            uri.AbsolutePath.Length > 1 ||
            uri.Port > 0 ||
            !TryValidatePackageId(uri.Host, out string pkg))
        {
            return false;
        }

        packageId = pkg;
        normalizedOrigin = string.Concat(LogicalScheme, "://", pkg);
        return true;
    }

    /// <summary>
    /// Parses a raw logical asset URL string (<c>ravia-asset://{pkg}/...</c>) without <see cref="Uri"/> dot-segment or
    /// backslash canonicalization so traversal sequences (<c>..</c>, <c>%2e%2e</c>, <c>\</c>) reach
    /// <see cref="WebViewAssetPath.TryNormalizeRelativePath"/> untouched and are rejected with HTTP <c>403</c>.
    /// </summary>
    public static bool TryParseLogicalUrl(string? rawUrl, out string packageId, out string rawPath)
    {
        packageId = string.Empty;
        rawPath = string.Empty;
        if (string.IsNullOrEmpty(rawUrl))
        {
            return false;
        }

        const string prefix = LogicalScheme + "://";
        if (!rawUrl.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        ReadOnlySpan<char> rest = rawUrl.AsSpan(prefix.Length);
        int authorityEnd = rest.IndexOfAny("/?#\\".AsSpan());
        ReadOnlySpan<char> authority = authorityEnd < 0 ? rest : rest[..authorityEnd];
        if (authority.IsEmpty ||
            char.IsWhiteSpace(authority[0]) ||
            char.IsWhiteSpace(authority[^1]) ||
            authority.IndexOfAny('@', ':') >= 0)
        {
            return false;
        }

        if (!TryValidatePackageId(authority.ToString(), out string pkg))
        {
            return false;
        }

        if (authorityEnd < 0)
        {
            packageId = pkg;
            rawPath = "/";
            return true;
        }

        ReadOnlySpan<char> pathAndTail = rest[authorityEnd..];
        int tailEnd = pathAndTail.IndexOfAny('?', '#');
        ReadOnlySpan<char> pathSpan = tailEnd < 0 ? pathAndTail : pathAndTail[..tailEnd];
        packageId = pkg;
        rawPath = pathSpan.IsEmpty ? "/" : pathSpan.ToString();
        return true;
    }

    /// <summary>
    /// Parses a logical asset URL (<c>ravia-asset://{pkg}/...</c>) into its normalized package identifier and
    /// un-canonicalized path slice (with query/fragment stripped).
    /// </summary>
    public static bool TryParseLogicalUrl(Uri? uri, out string packageId, out string rawPath)
    {
        if (uri is not null && TryParseLogicalUrl(uri.OriginalString, out packageId, out rawPath))
        {
            return true;
        }

        packageId = string.Empty;
        rawPath = string.Empty;
        if (uri is null ||
            !uri.IsAbsoluteUri ||
            !string.Equals(uri.Scheme, LogicalScheme, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            uri.Port > 0 ||
            !TryValidatePackageId(uri.Host, out string pkg))
        {
            return false;
        }

        packageId = pkg;
        rawPath = uri.AbsolutePath;
        return true;
    }

    /// <summary>
    /// Returns <c>true</c> for any host under <c>appassets.ravia.local</c> (including invalid or multi-label subdomains)
    /// so Android <c>ShouldInterceptRequest</c> intercepts every request and never leaks to public DNS.
    /// </summary>
    public static bool IsAndroidVirtualHost(string? host)
    {
        if (string.IsNullOrEmpty(host))
        {
            return false;
        }

        return string.Equals(host, AndroidRootDomain, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(AndroidHostSuffix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Extracts the validated single-label <paramref name="packageId"/> from an Android virtual host
    /// (<c>{pkg}.appassets.ravia.local</c>).
    /// </summary>
    public static bool TryParseAndroidVirtualHost(string? host, out string packageId)
    {
        packageId = string.Empty;
        if (string.IsNullOrEmpty(host) || !host.EndsWith(AndroidHostSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string prefix = host[..^AndroidHostSuffix.Length];
        return TryValidatePackageId(prefix, out packageId);
    }

    /// <summary>
    /// Parses an Android virtual HTTPS asset URL (<c>https://{pkg}.appassets.ravia.local/...</c>) into its normalized
    /// package identifier and <see cref="Uri.AbsolutePath"/>.
    /// </summary>
    public static bool TryParseAndroidVirtualUrl(Uri? uri, out string packageId, out string rawPath)
    {
        packageId = string.Empty;
        rawPath = string.Empty;
        if (uri is null ||
            !uri.IsAbsoluteUri ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !TryParseAndroidVirtualHost(uri.Host, out string pkg))
        {
            return false;
        }

        packageId = pkg;
        rawPath = uri.AbsolutePath;
        return true;
    }

    /// <summary>Translates a logical origin <c>ravia-asset://{pkg}</c> to <c>https://{pkg}.appassets.ravia.local</c>.</summary>
    public static bool TryTranslateLogicalOriginToAndroid(string? logicalOrigin, out string androidOrigin)
    {
        if (TryParseLogicalOrigin(logicalOrigin, out string pkg, out _))
        {
            androidOrigin = string.Concat("https://", pkg, AndroidHostSuffix);
            return true;
        }

        androidOrigin = string.Empty;
        return false;
    }

    /// <summary>Translates an Android virtual origin <c>https://{pkg}.appassets.ravia.local</c> to <c>ravia-asset://{pkg}</c>.</summary>
    public static bool TryTranslateAndroidOriginToLogical(string? androidOrigin, out string logicalOrigin)
    {
        logicalOrigin = string.Empty;
        if (string.IsNullOrWhiteSpace(androidOrigin) ||
            !Uri.TryCreate(androidOrigin.Trim(), UriKind.Absolute, out Uri? uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            uri.AbsolutePath.Length > 1 ||
            !TryParseAndroidVirtualHost(uri.Host, out string pkg))
        {
            return false;
        }

        logicalOrigin = string.Concat(LogicalScheme, "://", pkg);
        return true;
    }

    /// <summary>Rewrites a logical URL (<c>ravia-asset://{pkg}/...</c>) to its Android virtual HTTPS equivalent.</summary>
    public static bool TryRewriteLogicalUrlToAndroid(string? rawUrl, out string androidUrl)
    {
        androidUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        string trimmed = rawUrl.Trim();
        if (!TryParseLogicalUrl(trimmed, out string pkg, out _))
        {
            return false;
        }

        const string prefix = LogicalScheme + "://";
        ReadOnlySpan<char> rest = trimmed.AsSpan(prefix.Length);
        int tailStart = rest.IndexOfAny("/?#\\".AsSpan());
        string tail = tailStart < 0
            ? "/"
            : rest[tailStart] == '/'
                ? rest[tailStart..].ToString()
                : string.Concat("/", rest[tailStart..].ToString());
        androidUrl = string.Concat("https://", pkg, AndroidHostSuffix, tail);
        return true;
    }

    /// <summary>Rewrites an Android virtual HTTPS URL (<c>https://{pkg}.appassets.ravia.local/...</c>) back to its logical <c>ravia-asset://{pkg}/...</c> URL.</summary>
    public static bool TryRewriteAndroidUrlToLogical(string? rawUrl, out string logicalUrl)
    {
        logicalUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(rawUrl) ||
            !Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri) ||
            !TryParseAndroidVirtualUrl(uri, out string pkg, out _))
        {
            return false;
        }

        string pathAndQuery = uri.PathAndQuery;
        if (string.IsNullOrEmpty(pathAndQuery))
        {
            pathAndQuery = "/";
        }

        logicalUrl = string.Concat(LogicalScheme, "://", pkg, pathAndQuery, uri.Fragment);
        return true;
    }
}
