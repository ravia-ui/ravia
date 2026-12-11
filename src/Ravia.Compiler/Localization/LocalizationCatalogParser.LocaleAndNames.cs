using System.Text;
using Microsoft.CodeAnalysis.CSharp;

namespace Ravia.Compiler.Localization;

internal static partial class LocalizationCatalogParser
{
    internal static string? InferLocaleFromFileName(string filePath)
    {
        string fileName = Path.GetFileName(filePath);
        string stem;
        if (fileName.EndsWith(".ravia.l10n.json", StringComparison.OrdinalIgnoreCase))
        {
            stem = fileName.Substring(0, fileName.Length - ".ravia.l10n.json".Length);
        }
        else if (fileName.EndsWith(".arb", StringComparison.OrdinalIgnoreCase))
        {
            stem = fileName.Substring(0, fileName.Length - ".arb".Length);
        }
        else
        {
            return null;
        }

        // 1. Dot-separated suffix (e.g. strings.pl.ravia.l10n.json, strings.en-US.ravia.l10n.json, app.en.arb).
        int dot = stem.LastIndexOf('.');
        if (dot >= 0 && dot + 1 < stem.Length)
        {
            string dotCandidate = stem.Substring(dot + 1);
            if (TryNormalizeBcp47(dotCandidate, out string dotNorm))
            {
                return dotNorm;
            }
        }

        // 2. Right-to-left underscore-delimited BCP-47 subtags:
        //    [prefix...]_<lang>[_<Script>][_<REGION>] or [prefix...]_<lang-tag>
        //    e.g. my_app_pl.arb -> "pl", my_app_en_US.arb -> "en-US", strings_en_US.ravia.l10n.json -> "en-US",
        //    my_app_zh_Hans_CN.arb -> "zh-Hans-CN", separator-free app.ravia.l10n.json -> null.
        string[] segs = stem.Split('_');
        if (segs.Length < 2)
        {
            return null;
        }

        string last = segs[segs.Length - 1];
        if (last.IndexOf('-') >= 0 && TryNormalizeBcp47(last, out string hyphenNorm))
        {
            return hyphenNorm;
        }

        int cur = segs.Length - 1;
        string? region = null;
        string? script = null;

        if (cur >= 2 && IsBcp47RegionSegment(segs[cur]))
        {
            region = segs[cur--];
        }

        if (cur >= 2 && IsBcp47ScriptSegment(segs[cur]))
        {
            script = segs[cur--];
        }

        if (cur >= 1 && IsBcp47LanguageSegment(segs[cur]))
        {
            string tag = segs[cur];
            if (script is not null) tag += "-" + script;
            if (region is not null) tag += "-" + region;
            return TryNormalizeBcp47(tag, out string norm) ? norm : null;
        }

        return null;
    }

    private static bool IsBcp47LanguageSegment(string s)
    {
        if (s.Length < 2 || s.Length > 3) return false;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] < 'a' || s[i] > 'z') return false;
        }

        return true;
    }

    private static bool IsBcp47ScriptSegment(string s)
    {
        if (s.Length != 4) return false;
        for (int i = 0; i < 4; i++)
        {
            char c = s[i];
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))) return false;
        }

        return true;
    }

    private static bool IsBcp47RegionSegment(string s)
    {
        if (s.Length == 2)
        {
            return s[0] >= 'A' && s[0] <= 'Z' && s[1] >= 'A' && s[1] <= 'Z';
        }

        if (s.Length == 3)
        {
            return s[0] >= '0' && s[0] <= '9' && s[1] >= '0' && s[1] <= '9' && s[2] >= '0' && s[2] <= '9';
        }

        return false;
    }

    internal static bool TryNormalizeBcp47(string raw, out string normalized)
    {
        normalized = string.Empty;
        string trimmed = raw.Trim().Replace('_', '-');
        if (trimmed.Length < 2)
        {
            return false;
        }

        string[] parts = trimmed.Split('-');
        if (parts.Length == 0)
        {
            return false;
        }

        string primary = parts[0];
        if (primary.Length < 2 || primary.Length > 3)
        {
            return false;
        }

        for (int i = 0; i < primary.Length; i++)
        {
            char c = primary[i];
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')))
            {
                return false;
            }
        }

        var sb = new StringBuilder(trimmed.Length);
        sb.Append(primary.ToLowerInvariant());

        for (int p = 1; p < parts.Length; p++)
        {
            string seg = parts[p];
            if (seg.Length == 0 || seg.Length > 8)
            {
                return false;
            }

            for (int i = 0; i < seg.Length; i++)
            {
                char c = seg[i];
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')))
                {
                    return false;
                }
            }

            sb.Append('-');
            if (seg.Length == 4 && char.IsLetter(seg[0]))
            {
                sb.Append(char.ToUpperInvariant(seg[0]));
                sb.Append(seg.Substring(1).ToLowerInvariant());
            }
            else if (seg.Length == 2 && char.IsLetter(seg[0]) && char.IsLetter(seg[1]))
            {
                sb.Append(seg.ToUpperInvariant());
            }
            else
            {
                sb.Append(seg);
            }
        }

        normalized = sb.ToString();
        return true;
    }

    private static bool IsValidPlaceholderIdentifier(string name)
    {
        if (string.IsNullOrEmpty(name) || !(char.IsLetter(name[0]) || name[0] == '_'))
        {
            return false;
        }

        for (int i = 1; i < name.Length; i++)
        {
            if (!(char.IsLetterOrDigit(name[i]) || name[i] == '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static string EscapeCSharpIdentifier(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    private static bool IsValidCSharpTypeIdentifier(string name) =>
        IsValidPlaceholderIdentifier(name) && SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None;

    private static bool IsValidCSharpNamespace(string ns)
    {
        string[] parts = ns.Split('.');
        if (parts.Length == 0)
        {
            return false;
        }

        for (int i = 0; i < parts.Length; i++)
        {
            if (!IsValidCSharpTypeIdentifier(parts[i]))
            {
                return false;
            }
        }

        return true;
    }
}
