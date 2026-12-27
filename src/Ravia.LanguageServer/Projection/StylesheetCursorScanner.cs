namespace Ravia.LanguageServer.Projection;

internal enum StylesheetCursorKind : byte
{
    None = 0,
    TopLevelSelector = 1,
    TargetAliasMember = 2,
    TargetVariant = 3,
    ScopeName = 4,
    InsideTargetRule = 5,
    InsideClassRule = 6,
    InsidePartRule = 7,
    PartName = 8,
    PropertyValue = 9,
    VarToken = 10,
    ApplyToken = 11,
    ThemeBlockProperty = 12,
    ThemeBlockValue = 13,
}

internal readonly record struct StylesheetCursorContext(
    StylesheetCursorKind Kind,
    string Prefix,
    int ReplaceStart,
    int ReplaceLength,
    string? TargetAlias = null,
    string? TargetLocalName = null,
    string? EnclosingClassName = null,
    string? EnclosingScopeName = null,
    string? EnclosingPartName = null,
    string? PropertyName = null,
    bool IsDarkThemeBlock = false);

/// <summary>
/// Comment-aware, unclosed-brace-tolerant cursor context scanner for <c>.ravia.css</c> and
/// <c>ravia.theme.css</c> files powering completions, hover, Go-to-Definition, and rename.
/// </summary>
internal static class StylesheetCursorScanner
{
    private enum BlockFrameKind : byte
    {
        ThemeLight = 0,
        ThemeDark = 1,
        Scope = 2,
        Class = 3,
        Target = 4,
        Part = 5,
    }

    private readonly record struct BlockFrame(
        BlockFrameKind Kind,
        string? Name,
        string? TargetAlias,
        string? TargetLocalName,
        string? VariantName);

    public static StylesheetCursorContext Detect(string source, int offset, bool isThemeCss)
    {
        if (string.IsNullOrEmpty(source))
        {
            return new StylesheetCursorContext(
                StylesheetCursorKind.TopLevelSelector,
                string.Empty,
                0,
                0);
        }

        int pos = Math.Clamp(offset, 0, source.Length);

        // If caret is inside a /* ... */ block comment, return None.
        if (IsInsideBlockComment(source, pos))
        {
            return default;
        }

        // Walk from 0..pos tracking open brace frames and statement boundaries.
        var stack = new Stack<BlockFrame>();
        int stmtStart = 0;
        int i = 0;
        while (i < pos)
        {
            char c = source[i];
            if (c == '/' && i + 1 < pos && source[i + 1] == '*')
            {
                int close = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0 || close + 2 > pos)
                {
                    return default;
                }

                i = close + 2;
                continue;
            }

            if (c == '{')
            {
                string header = StripComments(source.Substring(stmtStart, i - stmtStart)).Trim();
                stack.Push(ClassifyBlockHeader(header, stack));
                i++;
                stmtStart = i;
                continue;
            }

            if (c == '}')
            {
                if (stack.Count > 0)
                {
                    stack.Pop();
                }

                i++;
                stmtStart = i;
                continue;
            }

            if (c == ';')
            {
                i++;
                stmtStart = i;
                continue;
            }

            i++;
        }

        // Extract enclosing context from stack.
        BlockFrame? top = stack.Count > 0 ? stack.Peek() : null;
        string? enclosingScope = null;
        string? enclosingClass = null;
        string? targetAlias = null;
        string? targetLocal = null;
        string? enclosingPart = null;
        bool inTheme = false;
        bool isDarkTheme = false;

        foreach (BlockFrame f in stack)
        {
            switch (f.Kind)
            {
                case BlockFrameKind.ThemeLight:
                    inTheme = true;
                    break;
                case BlockFrameKind.ThemeDark:
                    inTheme = true;
                    isDarkTheme = true;
                    break;
                case BlockFrameKind.Scope:
                    enclosingScope ??= f.Name;
                    break;
                case BlockFrameKind.Class:
                    enclosingClass ??= f.Name;
                    break;
                case BlockFrameKind.Target:
                    targetAlias ??= f.TargetAlias;
                    targetLocal ??= f.TargetLocalName;
                    break;
                case BlockFrameKind.Part:
                    enclosingPart ??= f.Name;
                    break;
            }
        }

        // Trim leading whitespace/comments from active statement fragment [stmtStart..pos].
        int fragStart = stmtStart;
        while (fragStart < pos)
        {
            if (char.IsWhiteSpace(source[fragStart]))
            {
                fragStart++;
                continue;
            }

            if (source[fragStart] == '/' && fragStart + 1 < pos && source[fragStart + 1] == '*')
            {
                int close = source.IndexOf("*/", fragStart + 2, StringComparison.Ordinal);
                if (close < 0 || close + 2 > pos) break;
                fragStart = close + 2;
                continue;
            }

            break;
        }

        string fragment = source.Substring(fragStart, pos - fragStart);

        // 1. Inside @theme / @theme dark block.
        if (inTheme)
        {
            return DetectInsideThemeBlock(source, fragStart, pos, fragment, isDarkTheme);
        }

        // 2. Inside a Class, Target, or Part rule body.
        if (top.HasValue && top.Value.Kind is BlockFrameKind.Class or BlockFrameKind.Target or BlockFrameKind.Part)
        {
            return DetectInsideRuleBody(
                source,
                fragStart,
                pos,
                fragment,
                top.Value.Kind,
                targetAlias,
                targetLocal,
                enclosingClass,
                enclosingScope,
                enclosingPart);
        }

        // 3. Top-level or inside @scope { ... } header/selector position.
        return DetectSelectorContext(source, fragStart, pos, fragment, enclosingScope, isThemeCss);
    }

    private static StylesheetCursorContext DetectInsideThemeBlock(
        string source,
        int fragStart,
        int pos,
        string fragment,
        bool isDarkTheme)
    {
        int colon = fragment.IndexOf(':');
        if (colon < 0)
        {
            int end = ScanTokenEnd(source, pos, stopOnColon: true);
            return new StylesheetCursorContext(
                StylesheetCursorKind.ThemeBlockProperty,
                fragment.Trim(),
                fragStart,
                Math.Max(0, end - fragStart),
                IsDarkThemeBlock: isDarkTheme);
        }

        string propName = fragment.Substring(0, colon).Trim();
        int valStart = fragStart + colon + 1;
        while (valStart < pos && char.IsWhiteSpace(source[valStart]))
        {
            valStart++;
        }

        if (TryDetectVarToken(source, valStart, pos, out int varStart, out int varLen, out string varPrefix))
        {
            return new StylesheetCursorContext(
                StylesheetCursorKind.VarToken,
                varPrefix,
                varStart,
                varLen,
                PropertyName: propName,
                IsDarkThemeBlock: isDarkTheme);
        }

        int valEnd = ScanValueTokenEnd(source, pos);
        int tokStart = ScanValueTokenStart(source, valStart, pos);
        return new StylesheetCursorContext(
            StylesheetCursorKind.ThemeBlockValue,
            source.Substring(tokStart, pos - tokStart),
            tokStart,
            Math.Max(0, valEnd - tokStart),
            PropertyName: propName,
            IsDarkThemeBlock: isDarkTheme);
    }

    private static StylesheetCursorContext DetectInsideRuleBody(
        string source,
        int fragStart,
        int pos,
        string fragment,
        BlockFrameKind frameKind,
        string? targetAlias,
        string? targetLocal,
        string? enclosingClass,
        string? enclosingScope,
        string? enclosingPart)
    {
        // Check `@apply ...`
        if (StartsWithDirective(fragment, "@apply"))
        {
            int afterApply = fragStart + "@apply".Length;
            if (pos > afterApply && char.IsWhiteSpace(source[afterApply]))
            {
                int tokStart = pos;
                while (tokStart > afterApply && !char.IsWhiteSpace(source[tokStart - 1]))
                {
                    tokStart--;
                }

                int tokEnd = pos;
                while (tokEnd < source.Length && !char.IsWhiteSpace(source[tokEnd]) && source[tokEnd] != ';' && source[tokEnd] != '}')
                {
                    tokEnd++;
                }

                return new StylesheetCursorContext(
                    StylesheetCursorKind.ApplyToken,
                    source.Substring(tokStart, pos - tokStart),
                    tokStart,
                    Math.Max(0, tokEnd - tokStart),
                    TargetAlias: targetAlias,
                    TargetLocalName: targetLocal,
                    EnclosingClassName: enclosingClass,
                    EnclosingScopeName: enclosingScope,
                    EnclosingPartName: enclosingPart);
            }
        }

        // Check `@part ...` inside a Target rule.
        if (frameKind == BlockFrameKind.Target && StartsWithDirective(fragment, "@part"))
        {
            int afterPart = fragStart + "@part".Length;
            if (pos > afterPart && char.IsWhiteSpace(source[afterPart]))
            {
                int tokStart = afterPart;
                while (tokStart < pos && char.IsWhiteSpace(source[tokStart]))
                {
                    tokStart++;
                }

                int tokEnd = pos;
                while (tokEnd < source.Length && IsIdentChar(source[tokEnd]))
                {
                    tokEnd++;
                }

                return new StylesheetCursorContext(
                    StylesheetCursorKind.PartName,
                    source.Substring(tokStart, pos - tokStart),
                    tokStart,
                    Math.Max(0, tokEnd - tokStart),
                    TargetAlias: targetAlias,
                    TargetLocalName: targetLocal,
                    EnclosingScopeName: enclosingScope);
            }
        }

        // Check `property: value`
        int colon = fragment.IndexOf(':');
        if (colon >= 0)
        {
            string propName = fragment.Substring(0, colon).Trim();
            int valStart = fragStart + colon + 1;
            while (valStart < pos && char.IsWhiteSpace(source[valStart]))
            {
                valStart++;
            }

            if (TryDetectVarToken(source, valStart, pos, out int varStart, out int varLen, out string varPrefix))
            {
                return new StylesheetCursorContext(
                    StylesheetCursorKind.VarToken,
                    varPrefix,
                    varStart,
                    varLen,
                    TargetAlias: targetAlias,
                    TargetLocalName: targetLocal,
                    EnclosingClassName: enclosingClass,
                    EnclosingScopeName: enclosingScope,
                    EnclosingPartName: enclosingPart,
                    PropertyName: propName);
            }

            int tokStart = ScanValueTokenStart(source, valStart, pos);
            int tokEnd = ScanValueTokenEnd(source, pos);
            return new StylesheetCursorContext(
                StylesheetCursorKind.PropertyValue,
                source.Substring(tokStart, pos - tokStart),
                tokStart,
                Math.Max(0, tokEnd - tokStart),
                TargetAlias: targetAlias,
                TargetLocalName: targetLocal,
                EnclosingClassName: enclosingClass,
                EnclosingScopeName: enclosingScope,
                EnclosingPartName: enclosingPart,
                PropertyName: propName);
        }

        // Property name / `@apply` / `@part` inside rule body.
        int propEnd = ScanTokenEnd(source, pos, stopOnColon: true);
        StylesheetCursorKind ruleKind = frameKind switch
        {
            BlockFrameKind.Class => StylesheetCursorKind.InsideClassRule,
            BlockFrameKind.Part => StylesheetCursorKind.InsidePartRule,
            _ => StylesheetCursorKind.InsideTargetRule,
        };
        return new StylesheetCursorContext(
            ruleKind,
            fragment.Trim(),
            fragStart,
            Math.Max(0, propEnd - fragStart),
            TargetAlias: targetAlias,
            TargetLocalName: targetLocal,
            EnclosingClassName: enclosingClass,
            EnclosingScopeName: enclosingScope,
            EnclosingPartName: enclosingPart);
    }

    private static StylesheetCursorContext DetectSelectorContext(
        string source,
        int fragStart,
        int pos,
        string fragment,
        string? enclosingScope,
        bool isThemeCss)
    {
        if (!isThemeCss && StartsWithDirective(fragment, "@scope"))
        {
            int afterScope = fragStart + "@scope".Length;
            if (pos > afterScope && char.IsWhiteSpace(source[afterScope]))
            {
                int nameStart = afterScope;
                while (nameStart < pos && char.IsWhiteSpace(source[nameStart]))
                {
                    nameStart++;
                }

                int nameEnd = pos;
                while (nameEnd < source.Length && IsIdentChar(source[nameEnd]))
                {
                    nameEnd++;
                }

                return new StylesheetCursorContext(
                    StylesheetCursorKind.ScopeName,
                    source.Substring(nameStart, pos - nameStart),
                    nameStart,
                    Math.Max(0, nameEnd - nameStart));
            }
        }

        if (!isThemeCss && fragment.Length > 0 && fragment[0] != '.' && fragment[0] != '@')
        {
            // Check Target.variant (e.g., `Button.pri` or `Acme/Button.pri`)
            int slashIdx = fragment.IndexOf('/');
            int dotSearchStart = slashIdx >= 0 ? slashIdx + 1 : 0;
            int dotIdx = fragment.IndexOf('.', dotSearchStart);
            if (dotIdx > dotSearchStart)
            {
                string alias = slashIdx >= 0 ? fragment.Substring(0, slashIdx).Trim() : string.Empty;
                string local = fragment.Substring(dotSearchStart, dotIdx - dotSearchStart).Trim();
                int varStart = fragStart + dotIdx + 1;
                int varEnd = pos;
                while (varEnd < source.Length && IsIdentChar(source[varEnd]))
                {
                    varEnd++;
                }

                return new StylesheetCursorContext(
                    StylesheetCursorKind.TargetVariant,
                    source.Substring(varStart, pos - varStart),
                    varStart,
                    Math.Max(0, varEnd - varStart),
                    TargetAlias: alias.Length > 0 ? alias : null,
                    TargetLocalName: local,
                    EnclosingScopeName: enclosingScope);
            }

            // Check Alias/Target (e.g., `Acme/Me` or `ravia/But`)
            if (slashIdx > 0)
            {
                string alias = fragment.Substring(0, slashIdx).Trim();
                int memStart = fragStart + slashIdx + 1;
                int memEnd = pos;
                while (memEnd < source.Length && IsIdentChar(source[memEnd]))
                {
                    memEnd++;
                }

                return new StylesheetCursorContext(
                    StylesheetCursorKind.TargetAliasMember,
                    source.Substring(memStart, pos - memStart),
                    memStart,
                    Math.Max(0, memEnd - memStart),
                    TargetAlias: alias,
                    EnclosingScopeName: enclosingScope);
            }
        }

        int selEnd = pos;
        while (selEnd < source.Length && !char.IsWhiteSpace(source[selEnd]) && source[selEnd] != '{' && source[selEnd] != '}')
        {
            selEnd++;
        }

        return new StylesheetCursorContext(
            StylesheetCursorKind.TopLevelSelector,
            fragment.Trim(),
            fragStart,
            Math.Max(0, selEnd - fragStart),
            EnclosingScopeName: enclosingScope);
    }

    private static BlockFrame ClassifyBlockHeader(string header, Stack<BlockFrame> outerStack)
    {
        if (header.StartsWith("@theme", StringComparison.Ordinal))
        {
            string rest = header.Substring("@theme".Length).Trim();
            return new BlockFrame(
                string.Equals(rest, "dark", StringComparison.Ordinal) ? BlockFrameKind.ThemeDark : BlockFrameKind.ThemeLight,
                null, null, null, null);
        }

        if (header.StartsWith("@scope", StringComparison.Ordinal))
        {
            string scopeName = header.Substring("@scope".Length).Trim();
            return new BlockFrame(BlockFrameKind.Scope, scopeName, null, null, null);
        }

        if (header.StartsWith("@part", StringComparison.Ordinal))
        {
            string partName = header.Substring("@part".Length).Trim();
            string? alias = null;
            string? local = null;
            foreach (BlockFrame f in outerStack)
            {
                if (f.Kind == BlockFrameKind.Target)
                {
                    alias = f.TargetAlias;
                    local = f.TargetLocalName;
                    break;
                }
            }

            return new BlockFrame(BlockFrameKind.Part, partName, alias, local, null);
        }

        if (header.StartsWith(".", StringComparison.Ordinal))
        {
            return new BlockFrame(BlockFrameKind.Class, header.Substring(1).Trim(), null, null, null);
        }

        // Target selector: `[Alias/]LocalTarget[.variant]`
        string? tAlias = null;
        string tRest = header;
        int slash = header.IndexOf('/');
        if (slash > 0)
        {
            tAlias = header.Substring(0, slash).Trim();
            tRest = header.Substring(slash + 1).Trim();
        }

        string? variant = null;
        int dot = tRest.IndexOf('.');
        string tLocal = dot >= 0 ? tRest.Substring(0, dot).Trim() : tRest.Trim();
        if (dot >= 0)
        {
            variant = tRest.Substring(dot + 1).Trim();
        }

        return new BlockFrame(BlockFrameKind.Target, header, tAlias, tLocal, variant);
    }

    private static bool TryDetectVarToken(
        string source,
        int valStart,
        int pos,
        out int tokenStart,
        out int tokenLength,
        out string prefix)
    {
        tokenStart = 0;
        tokenLength = 0;
        prefix = string.Empty;

        if (pos <= valStart || valStart < 0 || pos > source.Length)
        {
            return false;
        }

        string valueSlice = source.Substring(valStart, pos - valStart);
        int relVarIdx = valueSlice.LastIndexOf("var(", StringComparison.Ordinal);
        if (relVarIdx < 0)
        {
            return false;
        }

        int varIdx = valStart + relVarIdx;
        int argStart = varIdx + "var(".Length;
        while (argStart < pos && char.IsWhiteSpace(source[argStart]))
        {
            argStart++;
        }

        // Ensure var(...) was not already closed before pos.
        for (int k = argStart; k < pos; k++)
        {
            if (source[k] == ')' || source[k] == ';')
            {
                return false;
            }
        }

        int argEnd = pos;
        while (argEnd < source.Length && source[argEnd] != ')' && source[argEnd] != ';' && !char.IsWhiteSpace(source[argEnd]))
        {
            argEnd++;
        }

        tokenStart = argStart;
        tokenLength = Math.Max(0, argEnd - argStart);
        prefix = source.Substring(argStart, pos - argStart);
        return true;
    }

    private static bool IsInsideBlockComment(string source, int pos)
    {
        int i = 0;
        while (i + 1 < pos)
        {
            if (source[i] == '/' && source[i + 1] == '*')
            {
                int close = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0 || close + 2 > pos)
                {
                    return true;
                }

                i = close + 2;
                continue;
            }

            i++;
        }

        return false;
    }

    private static string StripComments(string text)
    {
        int start = text.IndexOf("/*", StringComparison.Ordinal);
        if (start < 0) return text;
        var sb = new System.Text.StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0) break;
                i = close + 2;
                continue;
            }

            sb.Append(text[i++]);
        }

        return sb.ToString();
    }

    private static bool StartsWithDirective(string fragment, string directive) =>
        fragment.StartsWith(directive, StringComparison.Ordinal) &&
        (fragment.Length == directive.Length || char.IsWhiteSpace(fragment[directive.Length]));

    private static int ScanTokenEnd(string source, int pos, bool stopOnColon)
    {
        int end = pos;
        while (end < source.Length &&
               !char.IsWhiteSpace(source[end]) &&
               source[end] != ';' &&
               source[end] != '}' &&
               source[end] != '{' &&
               (!stopOnColon || source[end] != ':'))
        {
            end++;
        }

        return end;
    }

    private static int ScanValueTokenStart(string source, int valStart, int pos)
    {
        int start = pos;
        while (start > valStart && !char.IsWhiteSpace(source[start - 1]) && source[start - 1] != '(' && source[start - 1] != ',')
        {
            start--;
        }

        return start;
    }

    private static int ScanValueTokenEnd(string source, int pos)
    {
        int end = pos;
        while (end < source.Length && !char.IsWhiteSpace(source[end]) && source[end] != ';' && source[end] != '}' && source[end] != ')')
        {
            end++;
        }

        return end;
    }

    private static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c == '-' || c == '_';
}
