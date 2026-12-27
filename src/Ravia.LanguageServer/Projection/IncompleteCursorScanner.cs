using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Ravia.LanguageServer.Projection;

internal enum CursorContextKind : byte
{
    None = 0,
    TailwindClass = 1,
    TagName = 2,
    AttributeName = 3,
    CSharpMemberAccess = 4,
    CSharpExpression = 5,
    Directive = 6,
    PageRouteTemplate = 7,
    StyleVariantValue = 8,
    StyleScopeName = 9,
}

internal readonly record struct CursorContext(
    CursorContextKind Kind,
    string Prefix,
    string? TargetTagName = null,
    string? ReceiverExpression = null,
    int ReplaceStart = 0,
    int ReplaceLength = 0,
    bool IsPageConstraint = false,
    int TagStart = 0,
    string? AttributeName = null);

/// <summary>
/// Lexer-tolerant cursor context detector scanning raw <c>.ravia</c> source around the active caret
/// so completion still fires cleanly on incomplete/unclosed typing (<c>@msg.</c>, <c>OnInput="@</c>,
/// <c>&lt;Box Class="flex-col-</c>, <c>&lt;Scr</c>).
/// </summary>
internal static class IncompleteCursorScanner
{
    public static CursorContext Detect(string source, int offset)
    {
        if (string.IsNullOrEmpty(source))
        {
            return default;
        }

        int pos = Math.Clamp(offset, 0, source.Length);

        // 0. Check whether caret is inside `@page "..."` route template string literal.
        if (TryDetectPageRouteTemplateContext(source, pos, out CursorContext pageCtx))
        {
            return pageCtx;
        }

        // 1. Check whether caret is inside an open tag (`<Tag ...`) before any closing `>`.
        if (TryDetectOpenTagContext(source, pos, out CursorContext tagCtx))
        {
            return tagCtx;
        }

        // 2. Check for incomplete C# member access right before caret (e.g., `@msg.`, `@msg.Bo`, `@_items[0].`).
        if (TryDetectMemberAccessBeforeCaret(source, pos, out string receiver, out string memberPrefix, out int memberStart))
        {
            return new CursorContext(
                CursorContextKind.CSharpMemberAccess,
                memberPrefix,
                ReceiverExpression: receiver,
                ReplaceStart: memberStart,
                ReplaceLength: pos - memberStart);
        }

        // 3. Check for implicit `@ident` expression or top-level `@directive` before caret.
        if (TryDetectAtIdentifier(source, pos, out string identPrefix, out int identStart))
        {
            bool atLineStart = IsOnlyHorizontalWhitespaceOnLineBefore(source, identStart - 1);
            return new CursorContext(
                atLineStart && !IsInsideCSharpContext(source, identStart)
                    ? CursorContextKind.Directive
                    : CursorContextKind.CSharpExpression,
                identPrefix,
                ReplaceStart: identStart,
                ReplaceLength: pos - identStart);
        }

        return default;
    }

    private static bool TryDetectOpenTagContext(string source, int pos, out CursorContext ctx)
    {
        ctx = default;
        int lt = -1;

        // Scan backwards within a reasonable tag window (up to 2,048 chars) for the nearest `<TagName` start.
        // Distinguish C# generics (`Dictionary<string, int>`) from markup tags immediately following text
        // or expressions (`<Column>Line 1<Text Class="...`, `@(expr)<Text Class="...`) using syntactic context.
        int searchLimit = Math.Max(0, pos - 2048);
        for (int i = pos - 1; i >= searchLimit; i--)
        {
            if (source[i] == '<' && i + 1 < source.Length)
            {
                char next = source[i + 1];
                if (!char.IsLetter(next) && next != '_')
                {
                    continue;
                }

                if (i > 0)
                {
                    char prev = source[i - 1];
                    bool precededByIdent = char.IsLetterOrDigit(prev) || prev == '_';
                    if (precededByIdent && IsInsideCSharpContext(source, i))
                    {
                        continue;
                    }
                }

                lt = i;
                break;
            }
        }

        if (lt < 0)
        {
            return false;
        }

        // Read tag name after `<`.
        int tagStart = lt + 1;
        int tagEnd = tagStart;
        while (tagEnd < pos && (char.IsLetterOrDigit(source[tagEnd]) || source[tagEnd] == '_' || source[tagEnd] == '.'))
        {
            tagEnd++;
        }

        string tagName = source.Substring(tagStart, tagEnd - tagStart);
        if (tagEnd == pos)
        {
            ctx = new CursorContext(CursorContextKind.TagName, tagName, ReplaceStart: tagStart, ReplaceLength: pos - tagStart);
            return true;
        }

        // Walk forward from tagEnd to pos; if the tag closes (`>`) outside quotes before `pos`, caret is outside the tag.
        int i2 = tagEnd;
        string? currentAttr = null;
        int valueStart = -1;
        char activeQuote = '\0';
        bool inCSharpParenExpr = false;

        while (i2 < pos)
        {
            int iterStart = i2;
            char c = source[i2];
            if (activeQuote == '\0')
            {
                if (c == '>')
                {
                    return false;
                }

                if (char.IsWhiteSpace(c) || c == '/')
                {
                    i2++;
                    continue;
                }

                if (c != '@' && !char.IsLetter(c) && c != '_')
                {
                    // Unexpected punctuation outside attribute quotes (e.g. C# generics/expressions like `,` or `(`): not an open markup tag.
                    return false;
                }

                int attrStart = i2;
                if (c == '@')
                {
                    i2++;
                }

                while (i2 < pos && (char.IsLetterOrDigit(source[i2]) || source[i2] == '_' || source[i2] == '-' || source[i2] == ':'))
                {
                    i2++;
                }

                currentAttr = source.Substring(attrStart, i2 - attrStart);
                if (i2 == pos)
                {
                    ctx = new CursorContext(
                        CursorContextKind.AttributeName,
                        currentAttr,
                        TargetTagName: tagName,
                        TagStart: tagStart,
                        ReplaceStart: attrStart,
                        ReplaceLength: pos - attrStart);
                    return true;
                }

                while (i2 < pos && char.IsWhiteSpace(source[i2]))
                {
                    i2++;
                }

                if (i2 < pos && source[i2] == '=')
                {
                    i2++;
                    while (i2 < pos && char.IsWhiteSpace(source[i2]))
                    {
                        i2++;
                    }

                    if (i2 < pos && (source[i2] == '"' || source[i2] == '\''))
                    {
                        activeQuote = source[i2];
                        valueStart = i2 + 1;
                        i2++;
                    }
                }

                if (i2 == iterStart)
                {
                    return false;
                }
            }
            else
            {
                if (c == '@' && i2 + 1 < pos && source[i2 + 1] == '(')
                {
                    i2 = SkipBalancedCSharpParenthesized(source, i2 + 1, pos, out bool closed);
                    if (!closed)
                    {
                        // Caret lies inside an unclosed `@(...)` C# expression within the attribute value.
                        inCSharpParenExpr = true;
                        break;
                    }

                    continue;
                }

                if (c == activeQuote)
                {
                    activeQuote = '\0';
                    currentAttr = null;
                    valueStart = -1;
                }

                i2++;
            }
        }

        if (activeQuote == '\0')
        {
            ctx = new CursorContext(
                CursorContextKind.AttributeName,
                string.Empty,
                TargetTagName: tagName,
                TagStart: tagStart,
                ReplaceStart: pos,
                ReplaceLength: 0);
            return true;
        }

        // Inside a quoted attribute value.
        if (string.Equals(currentAttr, "Class", StringComparison.Ordinal))
        {
            if (inCSharpParenExpr)
            {
                ctx = default;
                return true;
            }

            int tokStart = pos;
            while (tokStart > valueStart &&
                   !char.IsWhiteSpace(source[tokStart - 1]) &&
                   source[tokStart - 1] != activeQuote)
            {
                tokStart--;
            }

            if (tokStart < source.Length && source[tokStart] == '@')
            {
                ctx = default;
                return true;
            }

            int tokEnd = pos;
            while (tokEnd < source.Length &&
                   !char.IsWhiteSpace(source[tokEnd]) &&
                   source[tokEnd] != activeQuote &&
                   source[tokEnd] != '>')
            {
                tokEnd++;
            }

            string tokenPrefix = source.Substring(tokStart, pos - tokStart);
            ctx = new CursorContext(
                CursorContextKind.TailwindClass,
                tokenPrefix,
                TargetTagName: tagName,
                ReplaceStart: tokStart,
                ReplaceLength: tokEnd - tokStart);
            return true;
        }

        // Inside `Variant="..."` / `Variant='...'`, `StyleVariant="..."` / `'...'`, or `<StyleScope Name="...">` / `'...'` literal values.
        string partialVal = source.Substring(valueStart, pos - valueStart);
        bool isLiteralM16Variant = !inCSharpParenExpr &&
            (string.Equals(currentAttr, "Variant", StringComparison.Ordinal) ||
             string.Equals(currentAttr, "StyleVariant", StringComparison.Ordinal)) &&
            !partialVal.StartsWith("@", StringComparison.Ordinal) &&
            !partialVal.Contains('.');
        if (isLiteralM16Variant)
        {
            int valEnd = pos;
            while (valEnd < source.Length && source[valEnd] != activeQuote && source[valEnd] != '>')
            {
                valEnd++;
            }

            ctx = new CursorContext(
                CursorContextKind.StyleVariantValue,
                partialVal,
                TargetTagName: tagName,
                ReplaceStart: valueStart,
                ReplaceLength: valEnd - valueStart,
                TagStart: tagStart,
                AttributeName: currentAttr);
            return true;
        }

        bool isStyleScopeTag = string.Equals(tagName, "StyleScope", StringComparison.Ordinal) ||
            string.Equals(tagName, "Ravia.StyleScope", StringComparison.Ordinal);
        if (!inCSharpParenExpr &&
            isStyleScopeTag &&
            string.Equals(currentAttr, "Name", StringComparison.Ordinal) &&
            !partialVal.StartsWith("@", StringComparison.Ordinal))
        {
            int valEnd = pos;
            while (valEnd < source.Length && source[valEnd] != activeQuote && source[valEnd] != '>')
            {
                valEnd++;
            }

            ctx = new CursorContext(
                CursorContextKind.StyleScopeName,
                partialVal,
                TargetTagName: tagName,
                ReplaceStart: valueStart,
                ReplaceLength: valEnd - valueStart,
                TagStart: tagStart,
                AttributeName: currentAttr);
            return true;
        }

        // Inside `Attr="@..."`, `@key="..."`, `@bind-<Prop>="..."`, or C# enum member access like `Variant="ChipVariant.|"`.
        bool isCSharpAttr = string.Equals(currentAttr, "@key", StringComparison.Ordinal) ||
            (currentAttr is not null && currentAttr.StartsWith("@bind-", StringComparison.Ordinal) && currentAttr.IndexOf(':') < 0) ||
            partialVal.StartsWith("@", StringComparison.Ordinal) ||
            (currentAttr is not null && currentAttr.StartsWith("On", StringComparison.Ordinal)) ||
            (string.Equals(currentAttr, "Variant", StringComparison.Ordinal) && partialVal.Contains('.'));
        if (isCSharpAttr)
        {
            if (TryDetectMemberAccessBeforeCaret(source, pos, out string recv, out string memPref, out int memStart))
            {
                ctx = new CursorContext(
                    CursorContextKind.CSharpMemberAccess,
                    memPref,
                    TargetTagName: tagName,
                    ReceiverExpression: recv,
                    ReplaceStart: memStart,
                    ReplaceLength: pos - memStart);
                return true;
            }

            int exprStart = pos;
            while (exprStart > valueStart && (char.IsLetterOrDigit(source[exprStart - 1]) || source[exprStart - 1] == '_'))
            {
                exprStart--;
            }

            ctx = new CursorContext(
                CursorContextKind.CSharpExpression,
                source.Substring(exprStart, pos - exprStart),
                TargetTagName: tagName,
                ReplaceStart: exprStart,
                ReplaceLength: pos - exprStart);
            return true;
        }

        return false;
    }

    internal static int SkipBalancedCSharpParenthesized(string text, int openParenIdx, int endLimit) =>
        SkipBalancedCSharpParenthesized(text, openParenIdx, endLimit, out _);

    internal static int SkipBalancedCSharpParenthesized(string text, int openParenIdx, int endLimit, out bool closed)
    {
        if (openParenIdx < 0 || openParenIdx >= endLimit || endLimit > text.Length || text[openParenIdx] != '(')
        {
            closed = false;
            return openParenIdx;
        }

        int remaining = endLimit - openParenIdx;
        int chunkLen = Math.Min(remaining, 128);
        while (true)
        {
            string slice = text.Substring(openParenIdx, chunkLen);
            int depth = 0;
            foreach (SyntaxToken token in SyntaxFactory.ParseTokens(slice, options: CSharpLexerOptions))
            {
                if (token.IsKind(SyntaxKind.OpenParenToken))
                {
                    depth++;
                }
                else if (token.IsKind(SyntaxKind.CloseParenToken))
                {
                    depth--;
                    if (depth == 0)
                    {
                        if (token.Span.End < chunkLen || chunkLen == remaining)
                        {
                            closed = true;
                            return openParenIdx + token.Span.End;
                        }

                        break;
                    }
                }
            }

            if (chunkLen >= remaining)
            {
                closed = false;
                return endLimit;
            }

            chunkLen = (int)Math.Min(remaining, (long)chunkLen * 4);
        }
    }

    private static bool IsInsideCSharpContext(string source, int offset)
    {
        // 1. Inside `@code { ... }` block (C#-aware brace-balanced check skipping strings and comments).
        int codeIdx = source.LastIndexOf("@code", offset, StringComparison.Ordinal);
        if (codeIdx >= 0)
        {
            int openBrace = source.IndexOf('{', codeIdx + 5);
            if (openBrace >= 0 && openBrace < offset && ComputeCSharpBraceDepth(source, openBrace, offset) > 0)
            {
                return true;
            }
        }

        // 1b. Inside `@attribute [ ... ]` bracket list (prevents generic attributes like `[MyAttr<int>]` from triggering `<Tag>`).
        if (IsInsideAttributeDirectiveBrackets(source, offset))
        {
            return true;
        }

        // 2. Inside unclosed parentheses of `@(...)`, `@foreach (...)`, `@if (...)`, `@for (...)`, `@switch (...)`.
        int parenBalance = 0;
        int limit = Math.Max(0, offset - 512);
        for (int i = offset - 1; i >= limit; i--)
        {
            char c = source[i];
            if (c == ')')
            {
                parenBalance++;
            }
            else if (c == '(')
            {
                if (parenBalance == 0)
                {
                    int k = i - 1;
                    while (k >= limit && char.IsWhiteSpace(source[k]))
                    {
                        k--;
                    }

                    if (k >= 0 && source[k] == '@')
                    {
                        return true;
                    }

                    int wordEnd = k + 1;
                    while (k >= limit && (char.IsLetter(source[k]) || source[k] == '@'))
                    {
                        k--;
                    }

                    string kw = source.Substring(k + 1, wordEnd - (k + 1));
                    if (kw is "@if" or "@foreach" or "@for" or "@switch" or "if")
                    {
                        return true;
                    }

                    return false;
                }

                parenBalance--;
            }
            else if (c == '>' && parenBalance == 0)
            {
                return false;
            }
        }

        return false;
    }

    private static readonly CSharpParseOptions CSharpLexerOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private static int ComputeCSharpBraceDepth(string source, int start, int end)
    {
        string slice = source.Substring(start, end - start);
        int depth = 0;
        foreach (SyntaxToken token in SyntaxFactory.ParseTokens(slice, options: CSharpLexerOptions))
        {
            if (token.IsKind(SyntaxKind.OpenBraceToken))
            {
                depth++;
            }
            else if (token.IsKind(SyntaxKind.CloseBraceToken))
            {
                depth--;
                if (depth <= 0)
                {
                    return 0;
                }
            }
        }

        return depth;
    }

    private static bool TryDetectMemberAccessBeforeCaret(
        string source,
        int pos,
        out string receiver,
        out string memberPrefix,
        out int memberStart)
    {
        receiver = string.Empty;
        memberPrefix = string.Empty;
        memberStart = pos;

        int i = pos;
        while (i > 0 && (char.IsLetterOrDigit(source[i - 1]) || source[i - 1] == '_'))
        {
            i--;
        }

        memberStart = i;
        memberPrefix = source.Substring(i, pos - i);

        if (i <= 0 || source[i - 1] != '.')
        {
            return false;
        }

        int dotPos = i - 1;
        int recvEnd = dotPos;
        if (recvEnd > 0 && source[recvEnd - 1] == '?')
        {
            recvEnd--;
        }

        if (recvEnd > 0 && source[recvEnd - 1] == '!')
        {
            recvEnd--;
        }

        int recvStart = recvEnd;
        int bracketDepth = 0;
        int parenDepth = 0;
        while (recvStart > 0)
        {
            char prev = source[recvStart - 1];
            if (bracketDepth > 0)
            {
                if (prev == ']') bracketDepth++;
                else if (prev == '[') bracketDepth--;
                recvStart--;
                continue;
            }

            if (parenDepth > 0)
            {
                if (prev == ')') parenDepth++;
                else if (prev == '(') parenDepth--;
                recvStart--;
                continue;
            }

            if (prev == ']')
            {
                bracketDepth = 1;
                recvStart--;
                continue;
            }

            if (prev == ')')
            {
                parenDepth = 1;
                recvStart--;
                continue;
            }

            if (char.IsLetterOrDigit(prev) || prev == '_' || prev == '.' || prev == '?' || prev == '!')
            {
                recvStart--;
                continue;
            }

            break;
        }

        if (bracketDepth != 0 || parenDepth != 0 || recvStart == recvEnd)
        {
            return false;
        }

        receiver = source.Substring(recvStart, recvEnd - recvStart);
        return receiver.Length > 0 && (char.IsLetter(receiver[0]) || receiver[0] == '_');
    }

    private static bool TryDetectAtIdentifier(string source, int pos, out string prefix, out int start)
    {
        prefix = string.Empty;
        start = pos;
        int i = pos;
        while (i > 0 && (char.IsLetterOrDigit(source[i - 1]) || source[i - 1] == '_'))
        {
            i--;
        }

        if (i > 0 && source[i - 1] == '@' && (i < 2 || source[i - 2] != '@'))
        {
            start = i;
            prefix = source.Substring(i, pos - i);
            return true;
        }

        return false;
    }

    private static bool IsOnlyHorizontalWhitespaceOnLineBefore(string source, int atOffset)
    {
        for (int i = atOffset - 1; i >= 0; i--)
        {
            char c = source[i];
            if (c is '\n' or '\r')
            {
                return true;
            }

            if (c is not (' ' or '\t'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsInsideAttributeDirectiveBrackets(string source, int offset)
    {
        int bracketBalance = 0;
        int limit = Math.Max(0, offset - 1024);
        for (int i = offset - 1; i >= limit; i--)
        {
            char c = source[i];
            if (c == ']')
            {
                bracketBalance++;
            }
            else if (c == '[')
            {
                if (bracketBalance == 0)
                {
                    int k = i - 1;
                    while (k >= limit && (source[k] is ' ' or '\t'))
                    {
                        k--;
                    }

                    const string Directive = "@attribute";
                    int start = k - Directive.Length + 1;
                    return start >= 0 &&
                        string.Compare(source, start, Directive, 0, Directive.Length, StringComparison.Ordinal) == 0;
                }

                bracketBalance--;
            }
            else if (c is '\n' or '\r')
            {
                return false;
            }
        }

        return false;
    }

    private static bool TryDetectPageRouteTemplateContext(string source, int pos, out CursorContext ctx)
    {
        ctx = default;

        // Find the start of the current line.
        int lineStart = pos;
        while (lineStart > 0 && source[lineStart - 1] != '\n' && source[lineStart - 1] != '\r')
        {
            lineStart--;
        }

        int i = lineStart;
        while (i < pos && (source[i] == ' ' || source[i] == '\t'))
        {
            i++;
        }

        const string PageDirective = "@page";
        if (i + PageDirective.Length >= pos ||
            string.Compare(source, i, PageDirective, 0, PageDirective.Length, StringComparison.Ordinal) != 0)
        {
            return false;
        }

        int afterKw = i + PageDirective.Length;
        if (afterKw >= source.Length || !char.IsWhiteSpace(source[afterKw]))
        {
            return false;
        }

        int quoteStart = afterKw;
        while (quoteStart < pos && (source[quoteStart] == ' ' || source[quoteStart] == '\t'))
        {
            quoteStart++;
        }

        if (quoteStart < pos && source[quoteStart] == '@')
        {
            quoteStart++;
        }

        if (quoteStart >= pos || source[quoteStart] != '"')
        {
            return false;
        }

        int contentStart = quoteStart + 1;
        // Verify we haven't already closed the string literal before `pos`.
        for (int k = contentStart; k < pos; k++)
        {
            if (source[k] == '\\' && k + 1 < pos)
            {
                k++;
                continue;
            }

            if (source[k] == '"')
            {
                return false;
            }
        }

        // Check whether caret is inside `{Param` or `{Param:constraint`.
        int openBrace = -1;
        int colon = -1;
        for (int k = pos - 1; k >= contentStart; k--)
        {
            char ch = source[k];
            if (ch == '}' || ch == '/')
            {
                break;
            }

            if (ch == ':' && colon < 0)
            {
                colon = k;
            }
            else if (ch == '{')
            {
                openBrace = k;
                break;
            }
        }

        if (openBrace < 0)
        {
            return false;
        }

        if (colon > openBrace)
        {
            int tokenStart = colon + 1;
            string prefix = source.Substring(tokenStart, pos - tokenStart);
            ctx = new CursorContext(
                CursorContextKind.PageRouteTemplate,
                prefix,
                ReplaceStart: tokenStart,
                ReplaceLength: pos - tokenStart,
                IsPageConstraint: true);
            return true;
        }
        else
        {
            int tokenStart = openBrace + 1;
            string prefix = source.Substring(tokenStart, pos - tokenStart);
            ctx = new CursorContext(
                CursorContextKind.PageRouteTemplate,
                prefix,
                ReplaceStart: tokenStart,
                ReplaceLength: pos - tokenStart,
                IsPageConstraint: false);
            return true;
        }
    }
}
