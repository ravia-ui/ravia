using System.Text;
using System.Text.RegularExpressions;

namespace Ravia.Cli.Plugins;

/// <summary>
/// Strips feed URL userinfo/query secrets and redacts bearer/basic/token/password fragments before any
/// string is written to stdout, stderr, JSON reports, lock files, or generated MSBuild props.
/// </summary>
public static partial class PluginCredentialRedactor
{
    private static readonly HashSet<string> SensitiveQueryKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "token",
        "access_token",
        "apikey",
        "api_key",
        "api-key",
        "sig",
        "signature",
        "password",
        "pwd",
        "secret",
        "auth",
        "key",
    };

    [GeneratedRegex(@"(?i)(https?://)([^/\s@]+)@", RegexOptions.CultureInvariant)]
    private static partial Regex UrlUserInfoRegex();

    [GeneratedRegex(@"(?i)\b(Bearer|Basic)\s+[A-Za-z0-9\-._~+/=:%]+", RegexOptions.CultureInvariant)]
    private static partial Regex AuthHeaderRegex();

    [GeneratedRegex(@"(?i)\b(token|access_token|apiKey|api_key|api-key|password|pwd|secret|sig|signature|auth)\s*=\s*[^\s&;""'<>]+", RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueSecretRegex();

    /// <summary>
    /// Returns a display-safe feed source string with URL userinfo removed and sensitive query parameters redacted.
    /// </summary>
    public static string SanitizeFeedSourceForDisplay(string? rawSource)
    {
        if (string.IsNullOrWhiteSpace(rawSource))
        {
            return string.Empty;
        }

        string trimmed = rawSource.Trim();
        if (trimmed.Contains("://", StringComparison.Ordinal) &&
            Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) &&
            (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            var sb = new StringBuilder();
            sb.Append(uri.Scheme.ToLowerInvariant());
            sb.Append("://");
            sb.Append(uri.Host);
            if (!uri.IsDefaultPort)
            {
                sb.Append(':');
                sb.Append(uri.Port);
            }

            sb.Append(uri.AbsolutePath);

            if (!string.IsNullOrEmpty(uri.Query))
            {
                string sanitizedQuery = SanitizeQueryString(uri.Query);
                if (!string.IsNullOrEmpty(sanitizedQuery))
                {
                    sb.Append('?');
                    sb.Append(sanitizedQuery);
                }
            }

            return RedactSecrets(sb.ToString());
        }

        return RedactSecrets(trimmed);
    }

    /// <summary>Redacts credential tokens, URL userinfo, and secret query/header pairs from arbitrary text.</summary>
    public static string RedactSecrets(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string sanitized = UrlUserInfoRegex().Replace(text, "$1<redacted>@");
        sanitized = AuthHeaderRegex().Replace(sanitized, "$1 <redacted>");
        sanitized = KeyValueSecretRegex().Replace(sanitized, "$1=<redacted>");
        return sanitized;
    }

    private static string SanitizeQueryString(string rawQuery)
    {
        string trimmed = rawQuery.StartsWith('?') ? rawQuery[1..] : rawQuery;
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        string[] pairs = trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>(pairs.Length);
        for (int i = 0; i < pairs.Length; i++)
        {
            string pair = pairs[i];
            int eq = pair.IndexOf('=');
            if (eq < 0)
            {
                result.Add(pair);
                continue;
            }

            string key = pair[..eq];
            if (SensitiveQueryKeys.Contains(key))
            {
                result.Add($"{key}=<redacted>");
            }
            else
            {
                result.Add(pair);
            }
        }

        return string.Join('&', result);
    }
}
