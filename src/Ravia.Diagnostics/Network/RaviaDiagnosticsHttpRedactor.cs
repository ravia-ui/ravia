using System.Net.Http.Headers;
using System.Text;

namespace Ravia.Diagnostics;

/// <summary>
/// Redaction and content-type classification helpers for <see cref="RaviaDiagnosticsHttpHandler"/>.
/// Strips URI <c>userinfo</c>, redacts sensitive query/<c>#fragment</c>/form values and headers,
/// and excludes live streaming media types (<c>text/event-stream</c>, <c>application/x-ndjson</c>,
/// <c>application/ndjson</c>) from body peeking.
/// </summary>
internal static class RaviaDiagnosticsHttpRedactor
{
    private const string RedactedValue = "[REDACTED]";
    private const int MaxDisplayPathLength = 46;

    private static readonly string[] SensitiveKeySubstrings =
    [
        "token",
        "secret",
        "password",
        "passwd",
        "pwd",
        "apikey",
        "api_key",
        "sig",
        "signature",
        "auth",
        "credential",
        "cookie",
        "session",
        "jwt",
    ];

    public static void SanitizeUri(
        Uri? uri,
        bool redactQueryAndFragment,
        out string sanitizedUrl,
        out string displayPath)
    {
        if (uri is null)
        {
            sanitizedUrl = string.Empty;
            displayPath = "/";
            return;
        }

        if (!uri.IsAbsoluteUri)
        {
            string rawRel = uri.OriginalString;
            sanitizedUrl = redactQueryAndFragment ? SanitizeRelativeUriString(rawRel) : rawRel;
            displayPath = BuildDisplayPath(sanitizedUrl);
            return;
        }

        var sb = new StringBuilder(uri.OriginalString.Length + 16);
        sb.Append(uri.Scheme).Append("://");
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            sb.Append(RedactedValue).Append('@');
        }

        sb.Append(uri.Host);
        if (!uri.IsDefaultPort)
        {
            sb.Append(':').Append(uri.Port);
        }

        string path = uri.AbsolutePath;
        sb.Append(path);

        string query = uri.Query;
        string sanitizedQuery = string.Empty;
        if (!string.IsNullOrEmpty(query))
        {
            sanitizedQuery = redactQueryAndFragment
                ? "?" + RedactKeyValuePairs(query.AsSpan(1))
                : query;
            sb.Append(sanitizedQuery);
        }

        string fragment = uri.Fragment;
        if (!string.IsNullOrEmpty(fragment))
        {
            string sanitizedFragment = redactQueryAndFragment
                ? "#" + RedactFragment(fragment.AsSpan(1))
                : fragment;
            sb.Append(sanitizedFragment);
        }

        sanitizedUrl = sb.ToString();
        string compact = string.IsNullOrEmpty(sanitizedQuery) ? path : path + sanitizedQuery;
        if (string.IsNullOrEmpty(compact))
        {
            compact = "/";
        }

        displayPath = BuildDisplayPath(compact);
    }

    public static string RedactKeyValuePairs(ReadOnlySpan<char> input)
    {
        if (input.IsEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(input.Length + 16);
        int start = 0;
        while (start <= input.Length)
        {
            int ampIdx = input[start..].IndexOf('&');
            ReadOnlySpan<char> pair = ampIdx < 0 ? input[start..] : input.Slice(start, ampIdx);
            if (start > 0)
            {
                sb.Append('&');
            }

            int eqIdx = pair.IndexOf('=');
            if (eqIdx >= 0)
            {
                ReadOnlySpan<char> key = pair[..eqIdx];
                ReadOnlySpan<char> val = pair[(eqIdx + 1)..];
                sb.Append(key).Append('=');
                if (IsSensitiveKey(key))
                {
                    sb.Append(RedactedValue);
                }
                else
                {
                    sb.Append(val);
                }
            }
            else
            {
                sb.Append(pair);
            }

            if (ampIdx < 0)
            {
                break;
            }

            start += ampIdx + 1;
        }

        return sb.ToString();
    }

    public static DiagnosticsHttpHeader[] CollectHeaders(
        HttpHeaders primary,
        HttpContentHeaders? contentHeaders,
        NetworkInspectorOptions options)
    {
        var list = new List<DiagnosticsHttpHeader>();
        AppendHeaders(list, primary, options);
        if (contentHeaders is not null)
        {
            AppendHeaders(list, contentHeaders, options);
        }

        return list.Count == 0 ? Array.Empty<DiagnosticsHttpHeader>() : list.ToArray();
    }

    /// <summary>
    /// Returns <c>true</c> for bounded textual media types safe to peek for preview, explicitly excluding
    /// open-ended streaming formats (<c>text/event-stream</c>, <c>application/x-ndjson</c>, <c>application/ndjson</c>).
    /// </summary>
    public static bool IsTextualContentType(MediaTypeHeaderValue? contentType)
    {
        string? media = contentType?.MediaType;
        if (string.IsNullOrEmpty(media))
        {
            return false;
        }

        if (string.Equals(media, "text/event-stream", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(media, "application/x-ndjson", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(media, "application/ndjson", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return media.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
               media.Contains("json", StringComparison.OrdinalIgnoreCase) ||
               media.Contains("xml", StringComparison.OrdinalIgnoreCase) ||
               media.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) ||
               media.Contains("javascript", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsFormUrlEncoded(MediaTypeHeaderValue? contentType) =>
        contentType?.MediaType is { } media &&
        media.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase);

    private static string SanitizeRelativeUriString(string raw)
    {
        int hashIdx = raw.IndexOf('#');
        string beforeHash = hashIdx >= 0 ? raw[..hashIdx] : raw;
        string afterHash = hashIdx >= 0 ? raw[(hashIdx + 1)..] : string.Empty;

        int qIdx = beforeHash.IndexOf('?');
        string path = qIdx >= 0 ? beforeHash[..qIdx] : beforeHash;
        string query = qIdx >= 0 ? beforeHash[(qIdx + 1)..] : string.Empty;

        var sb = new StringBuilder(raw.Length + 16);
        sb.Append(path);
        if (qIdx >= 0)
        {
            sb.Append('?').Append(RedactKeyValuePairs(query.AsSpan()));
        }

        if (hashIdx >= 0)
        {
            sb.Append('#').Append(RedactFragment(afterHash.AsSpan()));
        }

        return sb.ToString();
    }

    private static string BuildDisplayPath(string candidate)
    {
        if (string.IsNullOrEmpty(candidate))
        {
            return "/";
        }

        return candidate.Length <= MaxDisplayPathLength
            ? candidate
            : string.Concat(candidate.AsSpan(0, MaxDisplayPathLength - 1), "…");
    }

    private static string RedactFragment(ReadOnlySpan<char> fragment)
    {
        if (fragment.IsEmpty)
        {
            return string.Empty;
        }

        if (fragment.Contains('='))
        {
            return RedactKeyValuePairs(fragment);
        }

        return IsSensitiveKey(fragment) ? RedactedValue : fragment.ToString();
    }

    private static bool IsSensitiveKey(ReadOnlySpan<char> rawKey)
    {
        if (rawKey.IsEmpty)
        {
            return false;
        }

        string decoded = rawKey.Contains('%') || rawKey.Contains('+')
            ? Uri.UnescapeDataString(rawKey.ToString().Replace('+', ' '))
            : rawKey.ToString();
        string normalized = NormalizeIdentifier(decoded);
        if (normalized.Length == 0)
        {
            return false;
        }

        if (string.Equals(normalized, "key", StringComparison.Ordinal) ||
            string.Equals(normalized, "code", StringComparison.Ordinal))
        {
            return true;
        }

        for (int i = 0; i < SensitiveKeySubstrings.Length; i++)
        {
            if (normalized.Contains(SensitiveKeySubstrings[i], StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSensitiveHeader(string headerName, NetworkInspectorOptions options)
    {
        if (!options.RedactSensitiveHeaders)
        {
            return false;
        }

        if (options.AdditionalRedactedHeaders is not null)
        {
            for (int i = 0; i < options.AdditionalRedactedHeaders.Count; i++)
            {
                if (string.Equals(headerName, options.AdditionalRedactedHeaders[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        if (string.Equals(headerName, "Authorization", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(headerName, "Proxy-Authorization", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(headerName, "Cookie", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(headerName, "Set-Cookie", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string normalized = NormalizeIdentifier(headerName);
        return normalized.Contains("token", StringComparison.Ordinal) ||
               normalized.Contains("secret", StringComparison.Ordinal) ||
               normalized.Contains("password", StringComparison.Ordinal) ||
               normalized.Contains("apikey", StringComparison.Ordinal) ||
               normalized.Contains("api_key", StringComparison.Ordinal) ||
               normalized.Contains("credential", StringComparison.Ordinal) ||
               normalized.Contains("cookie", StringComparison.Ordinal) ||
               normalized.Contains("auth", StringComparison.Ordinal);
    }

    private static string NormalizeIdentifier(string input)
    {
        Span<char> buf = input.Length <= 128 ? stackalloc char[input.Length] : new char[input.Length];
        int len = 0;
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c is '-' or ' ' or '.')
            {
                continue;
            }

            buf[len++] = char.ToLowerInvariant(c);
        }

        return new string(buf[..len]);
    }

    private static void AppendHeaders(
        List<DiagnosticsHttpHeader> dest,
        HttpHeaders headers,
        NetworkInspectorOptions options)
    {
        foreach (KeyValuePair<string, IEnumerable<string>> kvp in headers)
        {
            string val = IsSensitiveHeader(kvp.Key, options)
                ? RedactedValue
                : string.Join(", ", kvp.Value);
            dest.Add(new DiagnosticsHttpHeader(kvp.Key, val));
        }
    }
}
