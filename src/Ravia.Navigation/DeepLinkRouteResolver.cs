using System.Diagnostics.CodeAnalysis;

namespace Ravia.Navigation;

/// <summary>
/// Reason why an incoming external URI was rejected by <see cref="DeepLinkRouteResolver"/> or
/// <see cref="UniversalLinkCoordinator"/>.
/// </summary>
public enum DeepLinkRejectionReason : byte
{
    /// <summary>No rejection (URI resolved and navigated cleanly).</summary>
    None = 0,

    /// <summary>The supplied URI was <c>null</c> or not an absolute URI.</summary>
    NullOrRelativeUri = 1,

    /// <summary>The URI scheme is disallowed by <see cref="UniversalLinkOptions.AllowedSchemes"/> or default safety rules.</summary>
    DisallowedScheme = 2,

    /// <summary>The URI host is missing or not listed in <see cref="UniversalLinkOptions.AllowedHosts"/>.</summary>
    DisallowedHost = 3,

    /// <summary>The raw or decoded URI path contained traversal segments (<c>.</c>, <c>..</c>, <c>%2e</c>, <c>%2f</c>, <c>%5c</c>, or <c>\</c>).</summary>
    PathTraversal = 4,

    /// <summary>The raw URI contained NUL bytes, control characters, or malformed authority syntax.</summary>
    InvalidCharacters = 5,

    /// <summary>The resolved path did not begin with <see cref="UniversalLinkOptions.PathPrefixToStrip"/>.</summary>
    PrefixMismatch = 6,

    /// <summary>The normalized route path did not match any route in <see cref="RouteRegistry"/>.</summary>
    UnmatchedRoute = 7,

    /// <summary>An active <see cref="ICanDeactivate"/> leave guard or pending transition cancelled navigation.</summary>
    CancelledByLeaveGuard = 8,
}

/// <summary>
/// Configuration policy for <see cref="DeepLinkRouteResolver"/>, <see cref="UniversalLinkCoordinator"/>,
/// and <see cref="UniversalLinkExtensions.UseUniversalLinks(RaviaAppBuilder, ShellNavigationController, UniversalLinkOptions?)"/>.
/// </summary>
public sealed class UniversalLinkOptions
{
    /// <summary>
    /// Optional explicit allowlist of URI schemes (case-insensitive, e.g. <c>["https", "myapp"]</c>).
    /// When <c>null</c> or empty, allows <c>https</c> and valid non-reserved custom app schemes while
    /// rejecting cleartext <c>http</c> and unsafe/reserved schemes (<c>javascript</c>, <c>vbscript</c>,
    /// <c>data</c>, <c>file</c>, <c>blob</c>, <c>about</c>, <c>mailto</c>, <c>tel</c>, <c>sms</c>,
    /// <c>ftp</c>, <c>intent</c>).
    /// </summary>
    public IReadOnlyList<string>? AllowedSchemes { get; set; }

    /// <summary>
    /// Optional allowlist of hostnames (case-insensitive, e.g. <c>["app.raviaui.dev"]</c>) enforced on
    /// <c>http</c>/<c>https</c> URIs (and custom schemes when <see cref="TreatCustomSchemeHostAsFirstSegment"/> is <c>false</c>).
    /// When omitted on <c>https</c>, any non-empty valid hostname is accepted.
    /// </summary>
    public IReadOnlyList<string>? AllowedHosts { get; set; }

    /// <summary>
    /// Optional leading URL path prefix (e.g. <c>"/app"</c>) required and stripped before matching routes.
    /// </summary>
    public string? PathPrefixToStrip { get; set; }

    /// <summary>
    /// When <c>true</c> (default), custom-scheme URIs such as <c>myapp://notes/42</c> treat the host
    /// token (<c>notes</c>) as the first route segment (matching <c>myapp:///notes/42</c> → <c>"/notes/42"</c>).
    /// </summary>
    public bool TreatCustomSchemeHostAsFirstSegment { get; set; } = true;

    /// <summary>Default transition kind passed to <c>NavigateDeepLinkAsync</c> (defaults to <see cref="NavTransitionKind.Auto"/>).</summary>
    public NavTransitionKind Transition { get; set; } = NavTransitionKind.Auto;

    /// <summary>Optional callback invoked after an incoming URI successfully navigates to a resolved route path.</summary>
    public Action<Uri, string>? OnNavigated { get; set; }

    /// <summary>Optional callback invoked whenever an incoming URI is rejected or cancelled.</summary>
    public Action<Uri, DeepLinkRejectionReason>? OnRejected { get; set; }
}

/// <summary>
/// Hardened, NativeAOT-safe URI-to-route normalizer validating <see cref="Uri.OriginalString"/> and decoded
/// path segments against path traversal, disallowed schemes/hosts, and fragment corruption before routing.
/// </summary>
public static class DeepLinkRouteResolver
{
    private static readonly string[] DefaultDisallowedSchemes =
    [
        "http",
        "javascript",
        "vbscript",
        "data",
        "file",
        "blob",
        "about",
        "mailto",
        "tel",
        "sms",
        "ftp",
        "intent",
    ];

    /// <summary>
    /// Validates <paramref name="uri"/> against <paramref name="options"/> and resolves it into a normalized
    /// Ravia route path with optional query string and no <c>#fragment</c> (e.g. <c>"/notes/42?mode=Edit"</c>).
    /// </summary>
    public static bool TryResolveRoutePath(
        Uri? uri,
        UniversalLinkOptions? options,
        [MaybeNullWhen(false)] out string routePath,
        out DeepLinkRejectionReason rejectionReason)
    {
        routePath = null;
        if (uri is null || !uri.IsAbsoluteUri)
        {
            rejectionReason = DeepLinkRejectionReason.NullOrRelativeUri;
            return false;
        }

        string original = uri.OriginalString;
        if (string.IsNullOrWhiteSpace(original) || ContainsControlOrNull(original.AsSpan()))
        {
            rejectionReason = DeepLinkRejectionReason.InvalidCharacters;
            return false;
        }

        string scheme = uri.Scheme;
        if (!IsSchemeAllowed(scheme, options?.AllowedSchemes))
        {
            rejectionReason = DeepLinkRejectionReason.DisallowedScheme;
            return false;
        }

        bool isWebScheme = IsWebScheme(scheme);
        bool treatHostAsSegment = !isWebScheme && (options?.TreatCustomSchemeHostAsFirstSegment ?? true);

        if (isWebScheme)
        {
            if (string.IsNullOrWhiteSpace(uri.Host) || !IsHostAllowed(uri.Host, options?.AllowedHosts))
            {
                rejectionReason = DeepLinkRejectionReason.DisallowedHost;
                return false;
            }
        }
        else if (!treatHostAsSegment && options?.AllowedHosts is { Count: > 0 } && !IsHostAllowed(uri.Host, options.AllowedHosts))
        {
            rejectionReason = DeepLinkRejectionReason.DisallowedHost;
            return false;
        }

        // Split OriginalString into before-query/fragment and query (strictly stripping #fragment).
        ReadOnlySpan<char> origSpan = original.AsSpan().Trim();
        int hashIdx = origSpan.IndexOf('#');
        ReadOnlySpan<char> withoutFragment = hashIdx >= 0 ? origSpan[..hashIdx] : origSpan;
        int queryIdx = withoutFragment.IndexOf('?');
        ReadOnlySpan<char> beforeQuery = queryIdx >= 0 ? withoutFragment[..queryIdx] : withoutFragment;
        ReadOnlySpan<char> querySpan = queryIdx >= 0 ? withoutFragment[(queryIdx + 1)..] : ReadOnlySpan<char>.Empty;

        // Inspect raw pre-canonicalization URI path for backslashes and percent-encoded traversal/separators.
        if (ContainsEncodedTraversalOrSlash(beforeQuery))
        {
            rejectionReason = DeepLinkRejectionReason.PathTraversal;
            return false;
        }

        int colonIdx = beforeQuery.IndexOf(':');
        if (colonIdx < 0)
        {
            rejectionReason = DeepLinkRejectionReason.InvalidCharacters;
            return false;
        }

        ReadOnlySpan<char> afterScheme = beforeQuery[(colonIdx + 1)..];
        ReadOnlySpan<char> rawAuthority;
        ReadOnlySpan<char> rawPath;
        if (afterScheme.StartsWith("//".AsSpan(), StringComparison.Ordinal))
        {
            ReadOnlySpan<char> rest = afterScheme[2..];
            int slashIdx = rest.IndexOf('/');
            if (slashIdx < 0)
            {
                rawAuthority = rest;
                rawPath = ReadOnlySpan<char>.Empty;
            }
            else
            {
                rawAuthority = rest[..slashIdx];
                rawPath = rest[slashIdx..];
            }
        }
        else
        {
            rawAuthority = ReadOnlySpan<char>.Empty;
            rawPath = afterScheme;
        }

        if (HasDotOrInvalidRawSegment(rawPath))
        {
            rejectionReason = DeepLinkRejectionReason.PathTraversal;
            return false;
        }

        string combinedPath;
        if (treatHostAsSegment && !rawAuthority.IsEmpty)
        {
            if (rawAuthority.Contains('@') || rawAuthority.Contains(':'))
            {
                rejectionReason = DeepLinkRejectionReason.InvalidCharacters;
                return false;
            }

            if (IsDotSegment(rawAuthority))
            {
                rejectionReason = DeepLinkRejectionReason.PathTraversal;
                return false;
            }

            string decodedAuthority = Uri.UnescapeDataString(rawAuthority.ToString());
            if (IsUnsafeDecodedSegment(decodedAuthority))
            {
                rejectionReason = DeepLinkRejectionReason.PathTraversal;
                return false;
            }

            combinedPath = rawPath.IsEmpty
                ? string.Concat("/", rawAuthority.ToString())
                : string.Concat("/", rawAuthority.ToString(), rawPath.ToString());
        }
        else
        {
            combinedPath = rawPath.IsEmpty ? "/" : rawPath.ToString();
        }

        if (!ValidateDecodedSegments(combinedPath.AsSpan()))
        {
            rejectionReason = DeepLinkRejectionReason.PathTraversal;
            return false;
        }

        string normalizedPath = NormalizePath(combinedPath.AsSpan());
        if (!TryStripPrefix(normalizedPath, options?.PathPrefixToStrip, out normalizedPath))
        {
            rejectionReason = DeepLinkRejectionReason.PrefixMismatch;
            return false;
        }

        routePath = querySpan.IsEmpty ? normalizedPath : string.Concat(normalizedPath, "?", querySpan.ToString());
        rejectionReason = DeepLinkRejectionReason.None;
        return true;
    }

    private static bool IsWebScheme(string scheme) =>
        string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(scheme, "http", StringComparison.OrdinalIgnoreCase);

    private static bool IsSchemeAllowed(string scheme, IReadOnlyList<string>? allowedSchemes)
    {
        if (string.IsNullOrWhiteSpace(scheme) || !IsValidRfc3986Scheme(scheme.AsSpan()))
        {
            return false;
        }

        if (allowedSchemes is { Count: > 0 })
        {
            for (int i = 0; i < allowedSchemes.Count; i++)
            {
                string? allowed = allowedSchemes[i];
                if (!string.IsNullOrWhiteSpace(allowed) &&
                    string.Equals(scheme, allowed.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        for (int i = 0; i < DefaultDisallowedSchemes.Length; i++)
        {
            if (string.Equals(scheme, DefaultDisallowedSchemes[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidRfc3986Scheme(ReadOnlySpan<char> scheme)
    {
        if (scheme.IsEmpty || !char.IsAsciiLetter(scheme[0]))
        {
            return false;
        }

        for (int i = 1; i < scheme.Length; i++)
        {
            char c = scheme[i];
            if (!char.IsAsciiLetterOrDigit(c) && c != '+' && c != '.' && c != '-')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsHostAllowed(string host, IReadOnlyList<string>? allowedHosts)
    {
        if (allowedHosts is null || allowedHosts.Count == 0)
        {
            return true;
        }

        for (int i = 0; i < allowedHosts.Count; i++)
        {
            string? allowed = allowedHosts[i];
            if (!string.IsNullOrWhiteSpace(allowed) &&
                string.Equals(host, allowed.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsControlOrNull(ReadOnlySpan<char> value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c < 0x20 || c == 0x7F)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsEncodedTraversalOrSlash(ReadOnlySpan<char> rawBeforeQuery)
    {
        for (int i = 0; i < rawBeforeQuery.Length; i++)
        {
            char c = rawBeforeQuery[i];
            if (c == '\\')
            {
                return true;
            }

            if (c == '%' && i + 2 < rawBeforeQuery.Length)
            {
                char h1 = char.ToLowerInvariant(rawBeforeQuery[i + 1]);
                char h2 = char.ToLowerInvariant(rawBeforeQuery[i + 2]);
                if ((h1 == '2' && (h2 == 'e' || h2 == 'f')) ||
                    (h1 == '5' && h2 == 'c') ||
                    (h1 == '0' && h2 == '0'))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasDotOrInvalidRawSegment(ReadOnlySpan<char> rawPath)
    {
        int start = 0;
        for (int i = 0; i <= rawPath.Length; i++)
        {
            if (i == rawPath.Length || rawPath[i] == '/')
            {
                ReadOnlySpan<char> seg = rawPath[start..i];
                if (IsDotSegment(seg))
                {
                    return true;
                }

                start = i + 1;
            }
        }

        return false;
    }

    private static bool ValidateDecodedSegments(ReadOnlySpan<char> combinedPath)
    {
        int start = 0;
        for (int i = 0; i <= combinedPath.Length; i++)
        {
            if (i == combinedPath.Length || combinedPath[i] == '/')
            {
                ReadOnlySpan<char> seg = combinedPath[start..i];
                if (!seg.IsEmpty)
                {
                    if (IsDotSegment(seg))
                    {
                        return false;
                    }

                    if (seg.Contains('%'))
                    {
                        string decoded = Uri.UnescapeDataString(seg.ToString());
                        if (IsUnsafeDecodedSegment(decoded))
                        {
                            return false;
                        }
                    }
                }

                start = i + 1;
            }
        }

        return true;
    }

    private static bool IsDotSegment(ReadOnlySpan<char> seg) =>
        (seg.Length == 1 && seg[0] == '.') ||
        (seg.Length == 2 && seg[0] == '.' && seg[1] == '.');

    private static bool IsUnsafeDecodedSegment(string decoded)
    {
        ReadOnlySpan<char> span = decoded.AsSpan();
        return IsDotSegment(span) || span.Contains('/') || span.Contains('\\') || span.Contains('\0');
    }

    private static string NormalizePath(ReadOnlySpan<char> path)
    {
        ReadOnlySpan<char> trimmed = path.Trim().Trim('/');
        if (trimmed.IsEmpty)
        {
            return "/";
        }

        // Collapse any redundant internal slashes (e.g. "//notes//42" -> "/notes/42").
        var sb = new System.Text.StringBuilder(trimmed.Length + 1);
        int pos = 0;
        while (pos < trimmed.Length)
        {
            while (pos < trimmed.Length && trimmed[pos] == '/')
            {
                pos++;
            }

            if (pos >= trimmed.Length)
            {
                break;
            }

            int start = pos;
            while (pos < trimmed.Length && trimmed[pos] != '/')
            {
                pos++;
            }

            sb.Append('/');
            sb.Append(trimmed[start..pos]);
        }

        return sb.Length == 0 ? "/" : sb.ToString();
    }

    private static bool TryStripPrefix(string normalizedPath, string? prefix, out string result)
    {
        if (string.IsNullOrWhiteSpace(prefix))
        {
            result = normalizedPath;
            return true;
        }

        string normPrefix = NormalizePath(prefix.AsSpan());
        if (string.Equals(normPrefix, "/", StringComparison.Ordinal))
        {
            result = normalizedPath;
            return true;
        }

        if (string.Equals(normalizedPath, normPrefix, StringComparison.Ordinal))
        {
            result = "/";
            return true;
        }

        if (normalizedPath.Length > normPrefix.Length &&
            normalizedPath.StartsWith(normPrefix, StringComparison.Ordinal) &&
            normalizedPath[normPrefix.Length] == '/')
        {
            result = normalizedPath[normPrefix.Length..];
            return true;
        }

        result = normalizedPath;
        return false;
    }
}
