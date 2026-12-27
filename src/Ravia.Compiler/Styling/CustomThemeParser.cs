using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

internal readonly struct ThemeSourceFile : IEquatable<ThemeSourceFile>
{
    public readonly string Path;
    public readonly string Content;
    public readonly bool IsCss;

    public ThemeSourceFile(string path, string content, bool isCss)
    {
        Path = path;
        Content = content;
        IsCss = isCss;
    }

    public bool Equals(ThemeSourceFile other) =>
        IsCss == other.IsCss &&
        string.Equals(Path, other.Path, StringComparison.Ordinal) &&
        string.Equals(Content, other.Content, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ThemeSourceFile other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(Path);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(Content);
            h = (h * 397) ^ (IsCss ? 1 : 0);
            return h;
        }
    }
}

/// <summary>
/// Zero-dependency <c>netstandard2.0</c> parser for project-root <c>ravia.theme.json</c> and
/// <c>ravia.theme.css</c> (<c>@theme { --color-*: #...; }</c> + <c>@theme dark { ... }</c>).
/// Operates strictly on in-memory strings (zero file I/O; <c>RS1035</c>-clean).
/// </summary>
internal static partial class CustomThemeParser
{
    private readonly struct RawColorDef
    {
        public readonly uint LightRgba8;
        public readonly uint DarkRgba8;
        public readonly string SourcePath;
        public readonly bool HasExplicitLight;
        public readonly bool HasExplicitDark;
        public readonly SourceSpan Span;

        public RawColorDef(
            uint lightRgba8,
            uint darkRgba8,
            string sourcePath,
            bool hasExplicitLight = true,
            bool hasExplicitDark = true,
            SourceSpan? span = null)
        {
            LightRgba8 = lightRgba8;
            DarkRgba8 = darkRgba8;
            SourcePath = sourcePath;
            HasExplicitLight = hasExplicitLight;
            HasExplicitDark = hasExplicitDark;
            Span = span ?? new SourceSpan(0, 1, 1, 1);
        }
    }

    private readonly struct CssColorEntry
    {
        public readonly uint Rgba;
        public readonly SourceSpan Span;

        public CssColorEntry(uint rgba, SourceSpan span)
        {
            Rgba = rgba;
            Span = span;
        }
    }

    public static bool IsRootThemeFile(string path, string? projectDir)
    {
        string fileName = Path.GetFileName(path);
        bool isJson = string.Equals(fileName, "ravia.theme.json", StringComparison.OrdinalIgnoreCase);
        bool isCss = string.Equals(fileName, "ravia.theme.css", StringComparison.OrdinalIgnoreCase);
        if (!isJson && !isCss)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(projectDir))
        {
            return true;
        }

        string? fileDir = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(fileDir))
        {
            return true;
        }

        string normFileDir = fileDir!.Replace('\\', '/').TrimEnd('/');
        string normProjDir = projectDir!.Replace('\\', '/').TrimEnd('/');
        return string.Equals(normFileDir, normProjDir, StringComparison.OrdinalIgnoreCase);
    }

    public static CustomThemeModel Parse(EquatableArray<ThemeSourceFile> files)
    {
        if (files.IsEmpty)
        {
            return CustomThemeModel.Empty;
        }

        var rawColors = new Dictionary<string, RawColorDef>(StringComparer.Ordinal);
        var rawNonColorTokens = new Dictionary<string, RawNonColorTokenDef>(StringComparer.Ordinal);
        var diagnostics = new List<CustomThemeDiagnostic>();

        // Sort deterministically (JSON before CSS).
        var ordered = new List<ThemeSourceFile>(files.Length);
        for (int i = 0; i < files.Length; i++)
        {
            ordered.Add(files[i]);
        }

        ordered.Sort(static (a, b) =>
        {
            int cmp = a.IsCss.CompareTo(b.IsCss);
            return cmp != 0 ? cmp : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path);
        });

        for (int i = 0; i < ordered.Count; i++)
        {
            ThemeSourceFile file = ordered[i];
            if (file.IsCss)
            {
                ParseCssTheme(file.Path, file.Content, rawColors, rawNonColorTokens, diagnostics);
            }
            else
            {
                ParseJsonTheme(file.Path, file.Content, rawColors, diagnostics);
            }
        }

        // Validate and assign slots: built-in semantic names override slots 1..23; custom names get sorted slots 24..63.
        IReadOnlyDictionary<string, string> semanticMap = TailwindColorTable.GetSemanticColorEntries();
        var builtInEntries = new List<CustomThemeColorEntry>();
        var customNames = new List<string>();
        var seenBuiltInMembers = new HashSet<string>(StringComparer.Ordinal);

        foreach (KeyValuePair<string, RawColorDef> kv in rawColors)
        {
            string name = kv.Key;
            RawColorDef def = kv.Value;

            if (!IsValidThemeTokenName(name))
            {
                diagnostics.Add(new CustomThemeDiagnostic(
                    def.SourcePath,
                    name,
                    "color token name must match lowercase '[a-z][a-z0-9-]*'",
                    span: def.Span));
                continue;
            }

            if (IsReservedColorTokenName(name))
            {
                diagnostics.Add(new CustomThemeDiagnostic(
                    def.SourcePath,
                    name,
                    $"reserved Tailwind color token '{name}' cannot be redefined",
                    span: def.Span));
                continue;
            }

            if (semanticMap.TryGetValue(name, out string? builtInMember) && builtInMember is not null)
            {
                if (!seenBuiltInMembers.Add(builtInMember))
                {
                    diagnostics.Add(new CustomThemeDiagnostic(
                        def.SourcePath,
                        name,
                        $"built-in semantic color slot '{builtInMember}' is overridden more than once (via alias '{name}')",
                        span: def.Span));
                    continue;
                }

                builtInEntries.Add(new CustomThemeColorEntry(
                    name,
                    slotIndex: 0,
                    isBuiltInOverride: true,
                    builtInMember,
                    def.LightRgba8,
                    def.DarkRgba8,
                    def.HasExplicitLight,
                    def.HasExplicitDark));
            }
            else
            {
                customNames.Add(name);
            }
        }

        customNames.Sort(StringComparer.Ordinal);
        builtInEntries.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.TokenName, b.TokenName));

        if (customNames.Count > CustomThemeModel.MaxCustomColors)
        {
            diagnostics.Add(new CustomThemeDiagnostic(
                ordered[0].Path,
                "colors",
                $"declared {customNames.Count} custom theme colors, exceeding the GPU ThemePalette limit of {CustomThemeModel.MaxCustomColors} custom slots (24..63)"));
        }

        var entries = new List<CustomThemeColorEntry>(builtInEntries.Count + Math.Min(customNames.Count, CustomThemeModel.MaxCustomColors));
        entries.AddRange(builtInEntries);

        int customLimit = Math.Min(customNames.Count, CustomThemeModel.MaxCustomColors);
        for (int i = 0; i < customLimit; i++)
        {
            string name = customNames[i];
            RawColorDef def = rawColors[name];
            entries.Add(new CustomThemeColorEntry(
                name,
                (ushort)(CustomThemeModel.FirstCustomSlot + i),
                isBuiltInOverride: false,
                builtInEnumMember: null,
                def.LightRgba8,
                def.DarkRgba8,
                def.HasExplicitLight,
                def.HasExplicitDark));
        }

        EquatableArray<CustomThemeTokenEntry> resolvedNonColor = ResolveNonColorTokens(rawNonColorTokens, diagnostics);

        return new CustomThemeModel(
            EquatableArray<CustomThemeColorEntry>.FromList(entries),
            EquatableArray<CustomThemeDiagnostic>.FromList(diagnostics),
            resolvedNonColor,
            ExportRawNonColorTokens(rawNonColorTokens));
    }

    internal static bool IsReservedColorTokenName(string name) =>
        string.Equals(name, "transparent", StringComparison.Ordinal) ||
        string.Equals(name, "black", StringComparison.Ordinal) ||
        string.Equals(name, "white", StringComparison.Ordinal) ||
        string.Equals(name, "badge", StringComparison.Ordinal);

    internal static bool IsValidThemeTokenName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        char first = name[0];
        if (first < 'a' || first > 'z')
        {
            return false;
        }

        for (int i = 1; i < name.Length; i++)
        {
            char c = name[i];
            if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-'))
            {
                return false;
            }
        }

        return name[name.Length - 1] != '-';
    }

    private static void AddOrCheckConflict(
        string filePath,
        string name,
        uint lightRgba,
        uint darkRgba,
        Dictionary<string, RawColorDef> target,
        List<CustomThemeDiagnostic> diagnostics,
        bool hasExplicitLight = true,
        bool hasExplicitDark = true,
        SourceSpan? span = null)
    {
        if (target.TryGetValue(name, out RawColorDef existing))
        {
            if (existing.LightRgba8 != lightRgba || existing.DarkRgba8 != darkRgba)
            {
                diagnostics.Add(new CustomThemeDiagnostic(
                    filePath,
                    name,
                    $"conflicting definition for custom theme color '{name}' (already defined in '{Path.GetFileName(existing.SourcePath)}')",
                    span: span));
            }
            else if ((hasExplicitLight && !existing.HasExplicitLight) || (hasExplicitDark && !existing.HasExplicitDark))
            {
                target[name] = new RawColorDef(
                    lightRgba,
                    darkRgba,
                    existing.SourcePath,
                    existing.HasExplicitLight || hasExplicitLight,
                    existing.HasExplicitDark || hasExplicitDark,
                    existing.Span);
            }

            return;
        }

        target[name] = new RawColorDef(lightRgba, darkRgba, filePath, hasExplicitLight, hasExplicitDark, span);
    }

    private static void ParseJsonTheme(
        string filePath,
        string content,
        Dictionary<string, RawColorDef> target,
        List<CustomThemeDiagnostic> diagnostics)
    {
        var reader = new MiniJsonReader(content);
        reader.SkipWhitespace();
        if (!reader.TryConsume('{'))
        {
            diagnostics.Add(new CustomThemeDiagnostic(filePath, "ravia.theme.json", "expected top-level JSON object '{ ... }'"));
            return;
        }

        bool sawColors = false;
        reader.SkipWhitespace();
        if (!reader.TryConsume('}'))
        {
            while (true)
            {
                reader.SkipWhitespace();
                if (!reader.TryReadString(out string? propName) || propName is null)
                {
                    diagnostics.Add(new CustomThemeDiagnostic(filePath, "ravia.theme.json", "expected JSON property name"));
                    return;
                }

                reader.SkipWhitespace();
                if (!reader.TryConsume(':'))
                {
                    diagnostics.Add(new CustomThemeDiagnostic(filePath, propName, "expected ':' after JSON property name"));
                    return;
                }

                reader.SkipWhitespace();
                if (string.Equals(propName, "colors", StringComparison.Ordinal))
                {
                    sawColors = true;
                    if (!ParseJsonColorsObject(filePath, ref reader, target, diagnostics))
                    {
                        return;
                    }
                }
                else
                {
                    if (!reader.TrySkipValue())
                    {
                        diagnostics.Add(new CustomThemeDiagnostic(filePath, propName, "malformed JSON value"));
                        return;
                    }
                }

                reader.SkipWhitespace();
                if (reader.TryConsume(','))
                {
                    continue;
                }

                if (reader.TryConsume('}'))
                {
                    break;
                }

                diagnostics.Add(new CustomThemeDiagnostic(filePath, "ravia.theme.json", "expected ',' or '}' in top-level JSON object"));
                return;
            }
        }

        if (!sawColors)
        {
            diagnostics.Add(new CustomThemeDiagnostic(filePath, "ravia.theme.json", "missing required 'colors' object"));
        }
    }

    private static bool ParseJsonColorsObject(
        string filePath,
        ref MiniJsonReader reader,
        Dictionary<string, RawColorDef> target,
        List<CustomThemeDiagnostic> diagnostics)
    {
        if (!reader.TryConsume('{'))
        {
            diagnostics.Add(new CustomThemeDiagnostic(filePath, "colors", "expected JSON object '{ ... }' for 'colors'"));
            return false;
        }

        reader.SkipWhitespace();
        if (reader.TryConsume('}'))
        {
            return true;
        }

        while (true)
        {
            reader.SkipWhitespace();
            if (!reader.TryReadString(out string? tokenName) || tokenName is null)
            {
                diagnostics.Add(new CustomThemeDiagnostic(filePath, "colors", "expected color token name string"));
                return false;
            }

            reader.SkipWhitespace();
            if (!reader.TryConsume(':'))
            {
                diagnostics.Add(new CustomThemeDiagnostic(filePath, tokenName, "expected ':' after color token name"));
                return false;
            }

            reader.SkipWhitespace();
            if (reader.Peek() == '"')
            {
                if (!reader.TryReadString(out string? hexVal) || hexVal is null ||
                    !TryParseHexColorString(hexVal, out uint rgba))
                {
                    diagnostics.Add(new CustomThemeDiagnostic(filePath, tokenName, $"invalid hex color '{hexVal}' (expected #RGB, #RRGGBB, or #RRGGBBAA)"));
                }
                else
                {
                    AddOrCheckConflict(filePath, tokenName, rgba, rgba, target, diagnostics);
                }
            }
            else if (reader.TryConsume('{'))
            {
                uint? light = null;
                uint? dark = null;
                reader.SkipWhitespace();
                if (!reader.TryConsume('}'))
                {
                    while (true)
                    {
                        reader.SkipWhitespace();
                        if (!reader.TryReadString(out string? modeKey) || modeKey is null)
                        {
                            diagnostics.Add(new CustomThemeDiagnostic(filePath, tokenName, "expected 'light' or 'dark' property"));
                            return false;
                        }

                        reader.SkipWhitespace();
                        if (!reader.TryConsume(':'))
                        {
                            diagnostics.Add(new CustomThemeDiagnostic(filePath, tokenName, "expected ':' after mode property"));
                            return false;
                        }

                        reader.SkipWhitespace();
                        if (!reader.TryReadString(out string? modeHex) || modeHex is null)
                        {
                            diagnostics.Add(new CustomThemeDiagnostic(filePath, tokenName, $"expected hex color string for '{modeKey}'"));
                            return false;
                        }

                        if (!TryParseHexColorString(modeHex, out uint rgba))
                        {
                            diagnostics.Add(new CustomThemeDiagnostic(filePath, tokenName, $"invalid hex color '{modeHex}' for '{modeKey}'"));
                        }
                        else if (string.Equals(modeKey, "light", StringComparison.OrdinalIgnoreCase))
                        {
                            light = rgba;
                        }
                        else if (string.Equals(modeKey, "dark", StringComparison.OrdinalIgnoreCase))
                        {
                            dark = rgba;
                        }
                        else
                        {
                            diagnostics.Add(new CustomThemeDiagnostic(filePath, tokenName, $"unknown mode '{modeKey}'; expected 'light' or 'dark'"));
                        }

                        reader.SkipWhitespace();
                        if (reader.TryConsume(','))
                        {
                            continue;
                        }

                        if (reader.TryConsume('}'))
                        {
                            break;
                        }

                        diagnostics.Add(new CustomThemeDiagnostic(filePath, tokenName, "expected ',' or '}' in color mode object"));
                        return false;
                    }
                }

                if (!light.HasValue && !dark.HasValue)
                {
                    diagnostics.Add(new CustomThemeDiagnostic(filePath, tokenName, "color object must specify at least 'light' or 'dark'"));
                }
                else
                {
                    uint effectiveLight = light ?? dark!.Value;
                    uint effectiveDark = dark ?? light!.Value;
                    AddOrCheckConflict(filePath, tokenName, effectiveLight, effectiveDark, target, diagnostics, light.HasValue, dark.HasValue);
                }
            }
            else
            {
                diagnostics.Add(new CustomThemeDiagnostic(filePath, tokenName, "expected hex string or '{ \"light\": ..., \"dark\": ... }' object"));
                return false;
            }

            reader.SkipWhitespace();
            if (reader.TryConsume(','))
            {
                continue;
            }

            if (reader.TryConsume('}'))
            {
                return true;
            }

            diagnostics.Add(new CustomThemeDiagnostic(filePath, "colors", "expected ',' or '}' in 'colors' object"));
            return false;
        }
    }

    private static void ParseCssTheme(
        string filePath,
        string content,
        Dictionary<string, RawColorDef> target,
        Dictionary<string, RawNonColorTokenDef> nonColorTarget,
        List<CustomThemeDiagnostic> diagnostics)
    {
        string stripped = StripCssComments(content);
        var lightMap = new Dictionary<string, CssColorEntry>(StringComparer.Ordinal);
        var darkMap = new Dictionary<string, CssColorEntry>(StringComparer.Ordinal);

        int pos = 0;
        int len = stripped.Length;
        int spanCursorOffset = 0;
        int spanCursorLine = 1;
        int spanCursorCol = 1;
        while (pos < len)
        {
            SkipWs(stripped, ref pos);
            if (pos >= len)
            {
                break;
            }

            if (!StartsWithAt(stripped, pos, "@theme"))
            {
                diagnostics.Add(new CustomThemeDiagnostic(filePath, "ravia.theme.css", "expected '@theme { ... }' or '@theme dark { ... }' block"));
                return;
            }

            pos += "@theme".Length;
            SkipWs(stripped, ref pos);
            bool isDarkBlock = false;
            if (StartsWithAt(stripped, pos, "dark"))
            {
                isDarkBlock = true;
                pos += "dark".Length;
                SkipWs(stripped, ref pos);
            }

            if (pos >= len || stripped[pos] != '{')
            {
                diagnostics.Add(new CustomThemeDiagnostic(filePath, "@theme", "expected '{' after '@theme'"));
                return;
            }

            pos++;
            int bodyStart = pos;
            int closeBrace = stripped.IndexOf('}', pos);
            if (closeBrace < 0)
            {
                diagnostics.Add(new CustomThemeDiagnostic(filePath, "@theme", "unterminated '@theme { ... }' block"));
                return;
            }

            int declCursor = bodyStart;
            while (declCursor < closeBrace)
            {
                int semi = stripped.IndexOf(';', declCursor, closeBrace - declCursor);
                int declEnd = semi >= 0 ? semi : closeBrace;
                int trimStart = declCursor;
                while (trimStart < declEnd && char.IsWhiteSpace(stripped[trimStart]))
                {
                    trimStart++;
                }

                int trimEnd = declEnd;
                while (trimEnd > trimStart && char.IsWhiteSpace(stripped[trimEnd - 1]))
                {
                    trimEnd--;
                }

                declCursor = semi >= 0 ? semi + 1 : closeBrace;
                if (trimStart >= trimEnd)
                {
                    continue;
                }

                string decl = stripped.Substring(trimStart, trimEnd - trimStart);
                AdvanceCssLineCol(content, ref spanCursorOffset, ref spanCursorLine, ref spanCursorCol, trimStart);

                int colon = decl.IndexOf(':');
                if (colon <= 0)
                {
                    int firstLineLen = SingleLineLength(decl);
                    SourceSpan malformedSpan = new(trimStart, firstLineLen > 0 ? firstLineLen : 1, spanCursorLine, spanCursorCol);
                    diagnostics.Add(new CustomThemeDiagnostic(filePath, decl, "expected '--color-<name>: #RRGGBB;' declaration", span: malformedSpan));
                    continue;
                }

                string key = decl.Substring(0, colon).Trim();
                int keySpanLen = SingleLineLength(key);
                SourceSpan declSpan = new(trimStart, keySpanLen > 0 ? keySpanLen : 1, spanCursorLine, spanCursorCol);
                string val = decl.Substring(colon + 1).Trim();
                if (TryParseNonColorThemeDeclaration(filePath, key, val, isDarkBlock, declSpan, nonColorTarget, diagnostics))
                {
                    continue;
                }

                if (!key.StartsWith("--color-", StringComparison.Ordinal))
                {
                    diagnostics.Add(new CustomThemeDiagnostic(filePath, key, "only '--color-*', '--spacing-*', '--radius-*', and '--font-size-*' custom properties are supported in '@theme'", span: declSpan));
                    continue;
                }

                string tokenName = key.Substring("--color-".Length);
                if (!TryParseHexColorString(val, out uint rgba))
                {
                    diagnostics.Add(new CustomThemeDiagnostic(filePath, tokenName, $"invalid hex color '{val}' (expected #RGB, #RRGGBB, or #RRGGBBAA)", span: declSpan));
                    continue;
                }

                Dictionary<string, CssColorEntry> targetMap = isDarkBlock ? darkMap : lightMap;
                if (targetMap.TryGetValue(tokenName, out CssColorEntry existingEntry))
                {
                    if (existingEntry.Rgba != rgba)
                    {
                        diagnostics.Add(new CustomThemeDiagnostic(
                            filePath,
                            tokenName,
                            $"conflicting duplicate declaration for '--color-{tokenName}' in '{Path.GetFileName(filePath)}'",
                            span: declSpan));
                    }

                    continue;
                }

                targetMap[tokenName] = new CssColorEntry(rgba, declSpan);
            }

            pos = closeBrace + 1;
        }

        var allCssNames = new HashSet<string>(lightMap.Keys, StringComparer.Ordinal);
        foreach (string k in darkMap.Keys)
        {
            allCssNames.Add(k);
        }

        foreach (string name in allCssNames)
        {
            bool hasLight = lightMap.TryGetValue(name, out CssColorEntry lEntry);
            bool hasDark = darkMap.TryGetValue(name, out CssColorEntry dEntry);
            uint effLight = hasLight ? lEntry.Rgba : dEntry.Rgba;
            uint effDark = hasDark ? dEntry.Rgba : lEntry.Rgba;
            SourceSpan entrySpan = hasLight ? lEntry.Span : dEntry.Span;
            AddOrCheckConflict(filePath, name, effLight, effDark, target, diagnostics, hasLight, hasDark, entrySpan);
        }
    }

    private static string StripCssComments(string input)
    {
        if (input.IndexOf("/*", StringComparison.Ordinal) < 0)
        {
            return input;
        }

        // Preserve exact character offsets and line breaks so SourceSpan points to exact source lines/columns.
        var sb = new StringBuilder(input.Length);
        int i = 0;
        while (i < input.Length)
        {
            if (i + 1 < input.Length && input[i] == '/' && input[i + 1] == '*')
            {
                int end = input.IndexOf("*/", i + 2, StringComparison.Ordinal);
                int commentEnd = end < 0 ? input.Length : end + 2;
                for (int k = i; k < commentEnd; k++)
                {
                    char c = input[k];
                    sb.Append(c == '\r' || c == '\n' ? c : ' ');
                }

                i = commentEnd;
                continue;
            }

            sb.Append(input[i++]);
        }

        return sb.ToString();
    }

    private static void AdvanceCssLineCol(string source, ref int offset, ref int line, ref int col, int targetOffset)
    {
        int clampedTarget = targetOffset < offset ? offset : (targetOffset > source.Length ? source.Length : targetOffset);
        while (offset < clampedTarget)
        {
            char c = source[offset++];
            if (c == '\r')
            {
                if (offset < source.Length && source[offset] == '\n')
                {
                    offset++;
                }

                line++;
                col = 1;
            }
            else if (c == '\n')
            {
                line++;
                col = 1;
            }
            else
            {
                col++;
            }
        }
    }

    private static int SingleLineLength(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r' || c == '\n')
            {
                return i;
            }
        }

        return text.Length;
    }

    private static bool TryParseHexColorString(string raw, out uint rgba8)
    {
        rgba8 = 0;
        string trimmed = raw.Trim();
        if (!trimmed.StartsWith("#", StringComparison.Ordinal))
        {
            return false;
        }

        return TailwindColorTable.TryParseHexRgbaPublic(trimmed.Substring(1), out rgba8);
    }

    private static void SkipWs(string s, ref int pos)
    {
        while (pos < s.Length && char.IsWhiteSpace(s[pos]))
        {
            pos++;
        }
    }

    private static bool StartsWithAt(string s, int pos, string token) =>
        pos + token.Length <= s.Length &&
        string.Compare(s, pos, token, 0, token.Length, StringComparison.Ordinal) == 0;

    private struct MiniJsonReader
    {
        private readonly string _src;
        private int _pos;

        public MiniJsonReader(string src)
        {
            _src = src;
            _pos = 0;
        }

        public char Peek() => _pos < _src.Length ? _src[_pos] : '\0';

        public void SkipWhitespace()
        {
            while (_pos < _src.Length && char.IsWhiteSpace(_src[_pos]))
            {
                _pos++;
            }
        }

        public bool TryConsume(char expected)
        {
            if (_pos < _src.Length && _src[_pos] == expected)
            {
                _pos++;
                return true;
            }

            return false;
        }

        public bool TryReadString(out string? value)
        {
            value = null;
            if (!TryConsume('"'))
            {
                return false;
            }

            var sb = new StringBuilder(16);
            while (_pos < _src.Length)
            {
                char c = _src[_pos++];
                if (c == '"')
                {
                    value = sb.ToString();
                    return true;
                }

                if (c == '\\')
                {
                    if (_pos >= _src.Length)
                    {
                        return false;
                    }

                    char esc = _src[_pos++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        default: sb.Append(esc); break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }

            return false;
        }

        public bool TrySkipValue()
        {
            SkipWhitespace();
            char c = Peek();
            if (c == '"')
            {
                return TryReadString(out _);
            }

            if (c == '{')
            {
                _pos++;
                SkipWhitespace();
                if (TryConsume('}')) return true;
                while (true)
                {
                    SkipWhitespace();
                    if (!TryReadString(out _)) return false;
                    SkipWhitespace();
                    if (!TryConsume(':')) return false;
                    if (!TrySkipValue()) return false;
                    SkipWhitespace();
                    if (TryConsume(',')) continue;
                    return TryConsume('}');
                }
            }

            if (c == '[')
            {
                _pos++;
                SkipWhitespace();
                if (TryConsume(']')) return true;
                while (true)
                {
                    if (!TrySkipValue()) return false;
                    SkipWhitespace();
                    if (TryConsume(',')) continue;
                    return TryConsume(']');
                }
            }

            int start = _pos;
            while (_pos < _src.Length && !char.IsWhiteSpace(_src[_pos]) && _src[_pos] != ',' && _src[_pos] != '}' && _src[_pos] != ']')
            {
                _pos++;
            }

            return _pos > start;
        }
    }
}
