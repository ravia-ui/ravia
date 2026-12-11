namespace Ravia;

/// <summary>
/// Zero-GC BCP-47 culture tag helpers shared across <see cref="ILocalization"/>,
/// <see cref="RaviaLocalization"/>, and <c>RaviaCompiledLocalizationBase</c>.
/// </summary>
public static class LocalizationCultureHelper
{
    /// <summary>
    /// Returns <c>true</c> when BCP-47 <paramref name="cultureTag"/> resolves to a Right-to-Left (RTL)
    /// writing system (<c>0 B</c> GC, <c>InvariantGlobalization</c>-safe).
    /// </summary>
    /// <remarks>
    /// Explicit ISO-15924 script subtags take precedence over primary language subtags
    /// (for example, <c>"ar-Latn"</c> and <c>"az-Latn"</c> return <c>false</c>, while
    /// <c>"pa-Arab"</c> and <c>"ku-Arab"</c> return <c>true</c>).
    /// </remarks>
    public static bool IsRtlCulture(string? cultureTag) =>
        cultureTag is not null && IsRtlCulture(cultureTag.AsSpan());

    /// <summary>
    /// Returns <c>true</c> when BCP-47 <paramref name="cultureTag"/> resolves to a Right-to-Left (RTL)
    /// writing system (<c>0 B</c> GC, <c>InvariantGlobalization</c>-safe).
    /// </summary>
    public static bool IsRtlCulture(ReadOnlySpan<char> cultureTag)
    {
        ReadOnlySpan<char> trimmed = cultureTag.Trim();
        if (trimmed.IsEmpty)
        {
            return false;
        }

        // Split primary language subtag (before first '-' or '_').
        int sep = FindSeparator(trimmed);
        ReadOnlySpan<char> primary = sep >= 0 ? trimmed[..sep] : trimmed;

        // Inspect subsequent subtags for an explicit 4-letter ISO-15924 script subtag.
        if (sep >= 0)
        {
            ReadOnlySpan<char> rest = trimmed[(sep + 1)..];
            while (!rest.IsEmpty)
            {
                int nextSep = FindSeparator(rest);
                ReadOnlySpan<char> subtag = nextSep >= 0 ? rest[..nextSep] : rest;
                if (subtag.Length == 1)
                {
                    // Extension or private-use singleton ('x', 'u', 't', etc.) terminates script/region subtags.
                    break;
                }

                if (subtag.Length == 4 && IsAllAsciiLetters(subtag))
                {
                    if (subtag.Equals("Arab", StringComparison.OrdinalIgnoreCase) ||
                        subtag.Equals("Hebr", StringComparison.OrdinalIgnoreCase) ||
                        subtag.Equals("Thaa", StringComparison.OrdinalIgnoreCase) ||
                        subtag.Equals("Syrc", StringComparison.OrdinalIgnoreCase) ||
                        subtag.Equals("Nkoo", StringComparison.OrdinalIgnoreCase) ||
                        subtag.Equals("Adlm", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    // Explicit non-RTL script (e.g. Latn, Cyrl, Deva, Hans) overrides primary language.
                    return false;
                }

                if (nextSep < 0)
                {
                    break;
                }

                rest = rest[(nextSep + 1)..];
            }
        }

        return IsRtlPrimaryLanguage(primary);
    }

    private static int FindSeparator(ReadOnlySpan<char> span)
    {
        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (c == '-' || c == '_')
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsAllAsciiLetters(ReadOnlySpan<char> span)
    {
        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsRtlPrimaryLanguage(ReadOnlySpan<char> primary) =>
        primary.Length switch
        {
            2 => primary.Equals("ar", StringComparison.OrdinalIgnoreCase) ||
                 primary.Equals("he", StringComparison.OrdinalIgnoreCase) ||
                 primary.Equals("iw", StringComparison.OrdinalIgnoreCase) ||
                 primary.Equals("fa", StringComparison.OrdinalIgnoreCase) ||
                 primary.Equals("ur", StringComparison.OrdinalIgnoreCase) ||
                 primary.Equals("ps", StringComparison.OrdinalIgnoreCase) ||
                 primary.Equals("sd", StringComparison.OrdinalIgnoreCase) ||
                 primary.Equals("ug", StringComparison.OrdinalIgnoreCase) ||
                 primary.Equals("yi", StringComparison.OrdinalIgnoreCase) ||
                 primary.Equals("dv", StringComparison.OrdinalIgnoreCase),
            3 => primary.Equals("ckb", StringComparison.OrdinalIgnoreCase) ||
                 primary.Equals("syr", StringComparison.OrdinalIgnoreCase) ||
                 primary.Equals("prs", StringComparison.OrdinalIgnoreCase) ||
                 primary.Equals("pbt", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
}
