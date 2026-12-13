namespace Ravia.WebView;

/// <summary>
/// Builds exact <c>allowedOriginRules</c> for Android <c>WebViewCompat.addWebMessageListener</c> (and the Apple shim
/// allowlist): normalized <c>scheme://host[:port]</c> strings, de-duplicated, sorted, never containing <c>*</c>.
/// </summary>
public static class WebViewOriginRules
{
    /// <summary>Normalizes and de-duplicates <paramref name="origins"/>; invalid or wildcard entries are skipped.</summary>
    public static string[] Build(IReadOnlyList<string>? origins)
    {
        if (origins is null || origins.Count == 0)
        {
            return [];
        }

        var result = new List<string>(origins.Count);
        for (int i = 0; i < origins.Count; i++)
        {
            if (WebViewBridgePolicy.TryNormalizeOrigin(origins[i], out string normalized) &&
                !result.Contains(normalized, StringComparer.Ordinal))
            {
                result.Add(normalized);
            }
        }

        result.Sort(StringComparer.Ordinal);
        return [.. result];
    }
}
