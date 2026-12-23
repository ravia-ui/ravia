using System.Globalization;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

internal static partial class CustomThemeParser
{
    private readonly struct RawNonColorTokenDef
    {
        public readonly ThemeTokenKind Kind;
        public readonly string TokenName;
        public readonly string RawValue;
        public readonly string SourcePath;
        public readonly SourceSpan Span;

        public RawNonColorTokenDef(ThemeTokenKind kind, string tokenName, string rawValue, string sourcePath, SourceSpan span)
        {
            Kind = kind;
            TokenName = tokenName;
            RawValue = rawValue;
            SourcePath = sourcePath;
            Span = span;
        }
    }

    private static bool TryParseNonColorThemeDeclaration(
        string filePath,
        string key,
        string val,
        bool isDarkBlock,
        SourceSpan span,
        Dictionary<string, RawNonColorTokenDef> target,
        List<CustomThemeDiagnostic> diagnostics)
    {
        if (!TryExtractNonColorPrefix(key, out ThemeTokenKind kind, out string tokenName))
        {
            return false;
        }

        if (isDarkBlock)
        {
            diagnostics.Add(new CustomThemeDiagnostic(
                filePath,
                key,
                $"non-color token '{key}' is not allowed inside '@theme dark' (dark overrides are color-only)",
                diagnosticId: "RAV092",
                span: span));
            return true;
        }

        if (!IsValidThemeTokenName(tokenName))
        {
            diagnostics.Add(new CustomThemeDiagnostic(
                filePath,
                key,
                "token name must match lowercase '[a-z][a-z0-9-]*'",
                diagnosticId: "RAV092",
                span: span));
            return true;
        }

        if (target.TryGetValue(key, out RawNonColorTokenDef existing))
        {
            if (!string.Equals(existing.RawValue, val, StringComparison.Ordinal))
            {
                diagnostics.Add(new CustomThemeDiagnostic(
                    filePath,
                    key,
                    $"conflicting duplicate declaration for '{key}' in '{Path.GetFileName(filePath)}'",
                    diagnosticId: "RAV092",
                    span: span));
            }

            return true;
        }

        target[key] = new RawNonColorTokenDef(kind, tokenName, val, filePath, span);
        return true;
    }

    private static bool TryExtractNonColorPrefix(string key, out ThemeTokenKind kind, out string tokenName)
    {
        if (key.StartsWith("--spacing-", StringComparison.Ordinal))
        {
            kind = ThemeTokenKind.Spacing;
            tokenName = key.Substring("--spacing-".Length);
            return true;
        }

        if (key.StartsWith("--radius-", StringComparison.Ordinal))
        {
            kind = ThemeTokenKind.Radius;
            tokenName = key.Substring("--radius-".Length);
            return true;
        }

        if (key.StartsWith("--font-size-", StringComparison.Ordinal))
        {
            kind = ThemeTokenKind.FontSize;
            tokenName = key.Substring("--font-size-".Length);
            return true;
        }

        kind = default;
        tokenName = string.Empty;
        return false;
    }

    private static EquatableArray<CustomThemeTokenEntry> ResolveNonColorTokens(
        Dictionary<string, RawNonColorTokenDef> rawTokens,
        List<CustomThemeDiagnostic> diagnostics)
    {
        if (rawTokens.Count == 0)
        {
            return EquatableArray<CustomThemeTokenEntry>.Empty;
        }

        var keys = new List<string>(rawTokens.Keys);
        keys.Sort(StringComparer.Ordinal);

        var resolvedValues = new Dictionary<string, float>(rawTokens.Count, StringComparer.Ordinal);
        var failedTokens = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<CustomThemeTokenEntry>(rawTokens.Count);
        var activeStack = new HashSet<string>(StringComparer.Ordinal);
        var path = new List<string>(16);

        for (int i = 0; i < keys.Count; i++)
        {
            string fullKey = keys[i];
            if (TryResolveNonColorTokenIterative(fullKey, rawTokens, resolvedValues, failedTokens, activeStack, path, diagnostics, out float px))
            {
                RawNonColorTokenDef def = rawTokens[fullKey];
                entries.Add(new CustomThemeTokenEntry(def.Kind, def.TokenName, px));
            }
        }

        return EquatableArray<CustomThemeTokenEntry>.FromList(entries);
    }

    /// <summary>
    /// Iteratively resolves <paramref name="startKey"/> across arbitrary-length alias chains without
    /// consuming C# call-stack depth (immune to stack overflow on deep acyclic chains or long cycles).
    /// </summary>
    private static bool TryResolveNonColorTokenIterative(
        string startKey,
        Dictionary<string, RawNonColorTokenDef> rawTokens,
        Dictionary<string, float> resolvedValues,
        HashSet<string> failedTokens,
        HashSet<string> activeStack,
        List<string> path,
        List<CustomThemeDiagnostic> diagnostics,
        out float valuePx)
    {
        if (resolvedValues.TryGetValue(startKey, out valuePx))
        {
            return true;
        }

        if (failedTokens.Contains(startKey))
        {
            valuePx = 0f;
            return false;
        }

        activeStack.Clear();
        path.Clear();
        string current = startKey;

        while (true)
        {
            if (resolvedValues.TryGetValue(current, out valuePx))
            {
                for (int i = 0; i < path.Count; i++)
                {
                    resolvedValues[path[i]] = valuePx;
                }

                return true;
            }

            if (failedTokens.Contains(current))
            {
                MarkPathFailed(path, failedTokens);
                valuePx = 0f;
                return false;
            }

            RawNonColorTokenDef def = rawTokens[current];
            if (!activeStack.Add(current))
            {
                diagnostics.Add(new CustomThemeDiagnostic(
                    def.SourcePath,
                    current,
                    $"cyclic token alias detected while resolving '{current}'",
                    diagnosticId: "RAV092",
                    span: def.Span));
                MarkPathFailed(path, failedTokens);
                _ = failedTokens.Add(current);
                valuePx = 0f;
                return false;
            }

            path.Add(current);
            string raw = def.RawValue.Trim();
            if (TryParseVarReference(raw, out string targetCssVar))
            {
                if (!StylePropertySchema.TryClassifyThemeToken(targetCssVar, out ThemeTokenKind targetKind, out _))
                {
                    diagnostics.Add(new CustomThemeDiagnostic(
                        def.SourcePath,
                        current,
                        $"unsupported var() target '{targetCssVar}' (expected same-kind '{StylePropertySchema.GetThemeTokenPrefix(def.Kind)}*' token)",
                        diagnosticId: "RAV092",
                        span: def.Span));
                    MarkPathFailed(path, failedTokens);
                    valuePx = 0f;
                    return false;
                }

                if (targetKind != def.Kind)
                {
                    diagnostics.Add(new CustomThemeDiagnostic(
                        def.SourcePath,
                        current,
                        $"token kind mismatch: '{current}' ({def.Kind}) cannot alias '{targetCssVar}' ({targetKind})",
                        diagnosticId: "RAV092",
                        span: def.Span));
                    MarkPathFailed(path, failedTokens);
                    valuePx = 0f;
                    return false;
                }

                if (!rawTokens.ContainsKey(targetCssVar))
                {
                    diagnostics.Add(new CustomThemeDiagnostic(
                        def.SourcePath,
                        current,
                        $"unknown token alias target '{targetCssVar}'",
                        diagnosticId: "RAV092",
                        span: def.Span));
                    MarkPathFailed(path, failedTokens);
                    valuePx = 0f;
                    return false;
                }

                current = targetCssVar;
                continue;
            }

            if (!TryParseLogicalPx(raw, out valuePx))
            {
                diagnostics.Add(new CustomThemeDiagnostic(
                    def.SourcePath,
                    current,
                    $"invalid logical pixel length '{raw}' (expected finite '<number>px' or '0' or same-kind 'var(--...)')",
                    diagnosticId: "RAV092",
                    span: def.Span));
                MarkPathFailed(path, failedTokens);
                return false;
            }

            if (def.Kind == ThemeTokenKind.FontSize)
            {
                if (valuePx <= 0f)
                {
                    diagnostics.Add(new CustomThemeDiagnostic(
                        def.SourcePath,
                        current,
                        $"font-size token '{current}' must be strictly positive (got '{raw}')",
                        diagnosticId: "RAV092",
                        span: def.Span));
                    MarkPathFailed(path, failedTokens);
                    return false;
                }
            }
            else if (valuePx < 0f)
            {
                diagnostics.Add(new CustomThemeDiagnostic(
                    def.SourcePath,
                    current,
                    $"non-color token '{current}' must be nonnegative (got '{raw}')",
                    diagnosticId: "RAV092",
                    span: def.Span));
                MarkPathFailed(path, failedTokens);
                return false;
            }

            for (int i = 0; i < path.Count; i++)
            {
                resolvedValues[path[i]] = valuePx;
            }

            return true;
        }
    }

    private static void MarkPathFailed(List<string> path, HashSet<string> failedTokens)
    {
        for (int i = 0; i < path.Count; i++)
        {
            _ = failedTokens.Add(path[i]);
        }
    }

    private static bool TryParseVarReference(string raw, out string cssVarName)
    {
        cssVarName = string.Empty;
        if (!raw.StartsWith("var(", StringComparison.Ordinal) || !raw.EndsWith(")", StringComparison.Ordinal))
        {
            return false;
        }

        string inner = raw.Substring(4, raw.Length - 5).Trim();
        if (inner.Length == 0 || inner.IndexOf(',') >= 0)
        {
            return false;
        }

        cssVarName = inner;
        return true;
    }

    private static bool TryParseLogicalPx(string raw, out float valuePx)
    {
        valuePx = 0f;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        string numPart;
        if (trimmed.EndsWith("px", StringComparison.Ordinal))
        {
            numPart = trimmed.Substring(0, trimmed.Length - 2);
        }
        else if (string.Equals(trimmed, "0", StringComparison.Ordinal))
        {
            valuePx = 0f;
            return true;
        }
        else
        {
            return false;
        }

        if (numPart.Length == 0)
        {
            return false;
        }

        const NumberStyles strictCssNumber =
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
        if (!float.TryParse(numPart, strictCssNumber, CultureInfo.InvariantCulture, out float parsed))
        {
            return false;
        }

        if (float.IsNaN(parsed) || float.IsInfinity(parsed))
        {
            return false;
        }

        valuePx = parsed == 0f ? 0f : parsed;
        return true;
    }
}
