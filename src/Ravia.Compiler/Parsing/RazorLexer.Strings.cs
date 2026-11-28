using System;
using System.Collections.Generic;
using System.Text;

namespace Ravia.Compiler.Parsing;

internal sealed partial class RazorLexer
{
    public bool TrySkipCSharpStringOrComment() => TrySkipCSharpStringOrComment(interpolationHoles: null);

    private bool TrySkipCSharpStringOrComment(List<(string Expr, int LineOffset, int CharOffset)>? interpolationHoles)
    {
        char c = Peek();

        // Line comment
        if (c == '/' && Peek(1) == '/')
        {
            Advance();
            Advance();
            while (!IsEnd && Peek() != '\r' && Peek() != '\n')
            {
                Advance();
            }

            return true;
        }

        // Block comment
        if (c == '/' && Peek(1) == '*')
        {
            Advance();
            Advance();
            while (!IsEnd)
            {
                if (Peek() == '*' && Peek(1) == '/')
                {
                    Advance();
                    Advance();
                    break;
                }

                Advance();
            }

            return true;
        }

        // Char literal
        if (c == '\'')
        {
            Advance();
            while (!IsEnd)
            {
                char ch = Advance();
                if (ch == '\\' && !IsEnd)
                {
                    Advance();
                }
                else if (ch == '\'')
                {
                    break;
                }
            }

            return true;
        }

        // Raw string literal: """...""" or $"""..."""
        if (TrySkipRawStringLiteral(interpolationHoles))
        {
            return true;
        }

        // Verbatim or interpolated-verbatim string: @"...", $@"...", @$"..."
        if ((c == '@' && Peek(1) == '"') ||
            (c == '$' && Peek(1) == '@' && Peek(2) == '"') ||
            (c == '@' && Peek(1) == '$' && Peek(2) == '"'))
        {
            bool isInterpolated = c == '$' || Peek(1) == '$';
            Advance();
            if (isInterpolated)
            {
                Advance();
            }

            Advance(); // '"'
            SkipVerbatimStringBody(isInterpolated, interpolationHoles);
            return true;
        }

        // Interpolated string: $"..."
        if (c == '$' && Peek(1) == '"')
        {
            Advance();
            Advance();
            SkipRegularStringBody(isInterpolated: true, interpolationHoles);
            return true;
        }

        // Normal string: "..."
        if (c == '"')
        {
            Advance();
            SkipRegularStringBody(isInterpolated: false, interpolationHoles: null);
            return true;
        }

        return false;
    }

    private bool TrySkipRawStringLiteral(List<(string Expr, int LineOffset, int CharOffset)>? interpolationHoles)
    {
        int dollarCount = 0;
        while (Peek(dollarCount) == '$')
        {
            dollarCount++;
        }

        int quoteCount = 0;
        while (Peek(dollarCount + quoteCount) == '"')
        {
            quoteCount++;
        }

        if (quoteCount < 3)
        {
            return false;
        }

        for (int i = 0; i < dollarCount + quoteCount; i++)
        {
            Advance();
        }

        while (!IsEnd)
        {
            if (dollarCount > 0 && Peek() == '{')
            {
                int braceRun = 0;
                while (Peek(braceRun) == '{')
                {
                    braceRun++;
                }

                for (int i = 0; i < braceRun; i++)
                {
                    Advance();
                }

                if (braceRun >= dollarCount)
                {
                    SkipRawInterpolationHole(dollarCount, interpolationHoles);
                }

                continue;
            }

            if (Peek() == '"')
            {
                int run = 0;
                while (Peek(run) == '"')
                {
                    run++;
                }

                for (int i = 0; i < run; i++)
                {
                    Advance();
                }

                if (run >= quoteCount)
                {
                    return true;
                }
            }
            else
            {
                Advance();
            }
        }

        return true;
    }

    private void SkipRawInterpolationHole(int dollarCount, List<(string Expr, int LineOffset, int CharOffset)>? interpolationHoles)
    {
        int exprStart = _pos;
        int exprEnd = -1;
        int exprLine = _line;
        int depth = 0;
        bool inFormat = false;

        while (!IsEnd)
        {
            if (inFormat)
            {
                if (Peek() == '}')
                {
                    int closeRun = 0;
                    while (Peek(closeRun) == '}')
                    {
                        closeRun++;
                    }

                    if (closeRun >= dollarCount)
                    {
                        for (int i = 0; i < dollarCount; i++)
                        {
                            Advance();
                        }

                        interpolationHoles?.Add((_source.Substring(exprStart, exprEnd - exprStart), exprLine - 1, exprStart));
                        return;
                    }

                    for (int i = 0; i < closeRun; i++)
                    {
                        Advance();
                    }

                    continue;
                }

                Advance();
                continue;
            }

            if (TrySkipCSharpStringOrComment(interpolationHoles: null))
            {
                continue;
            }

            char c = Peek();
            if (c == '(' || c == '[' || c == '{')
            {
                depth++;
                Advance();
                continue;
            }

            if (c == ')' || c == ']')
            {
                if (depth > 0)
                {
                    depth--;
                }

                Advance();
                continue;
            }

            if (c == '}')
            {
                if (depth > 0)
                {
                    depth--;
                    Advance();
                    continue;
                }

                int closeRun = 0;
                while (Peek(closeRun) == '}')
                {
                    closeRun++;
                }

                if (closeRun >= dollarCount)
                {
                    exprEnd = _pos;
                    for (int i = 0; i < dollarCount; i++)
                    {
                        Advance();
                    }

                    interpolationHoles?.Add((_source.Substring(exprStart, exprEnd - exprStart), exprLine - 1, exprStart));
                    return;
                }

                for (int i = 0; i < closeRun; i++)
                {
                    Advance();
                }

                continue;
            }

            if (depth == 0 && c == ':')
            {
                if (Peek(1) == ':')
                {
                    Advance();
                    Advance();
                    continue;
                }

                exprEnd = _pos;
                inFormat = true;
                Advance();
                continue;
            }

            Advance();
        }
    }

    private void SkipRegularStringBody(bool isInterpolated, List<(string Expr, int LineOffset, int CharOffset)>? interpolationHoles)
    {
        while (!IsEnd)
        {
            char c = Peek();
            if (c == '\\')
            {
                Advance();
                if (!IsEnd)
                {
                    Advance();
                }

                continue;
            }

            if (c == '"')
            {
                Advance();
                return;
            }

            if (isInterpolated && c == '{')
            {
                if (Peek(1) == '{')
                {
                    Advance();
                    Advance();
                    continue;
                }

                SkipInterpolationHole(isVerbatim: false, interpolationHoles);
                continue;
            }

            Advance();
        }
    }

    private void SkipVerbatimStringBody(bool isInterpolated, List<(string Expr, int LineOffset, int CharOffset)>? interpolationHoles)
    {
        while (!IsEnd)
        {
            char c = Peek();
            if (c == '"')
            {
                if (Peek(1) == '"')
                {
                    Advance();
                    Advance();
                    continue;
                }

                Advance();
                return;
            }

            if (isInterpolated && c == '{')
            {
                if (Peek(1) == '{')
                {
                    Advance();
                    Advance();
                    continue;
                }

                SkipInterpolationHole(isVerbatim: true, interpolationHoles);
                continue;
            }

            Advance();
        }
    }

    private void SkipInterpolationHole(bool isVerbatim, List<(string Expr, int LineOffset, int CharOffset)>? interpolationHoles)
    {
        Advance(); // '{'
        int exprStart = _pos;
        int exprEnd = -1;
        int exprLine = _line;
        int depth = 0;
        bool inFormat = false;

        while (!IsEnd)
        {
            if (inFormat)
            {
                char fc = Peek();
                if (!isVerbatim && fc == '\\')
                {
                    Advance();
                    if (!IsEnd)
                    {
                        Advance();
                    }

                    continue;
                }

                if (fc == '}')
                {
                    Advance();
                    interpolationHoles?.Add((_source.Substring(exprStart, exprEnd - exprStart), exprLine - 1, exprStart));
                    return;
                }

                Advance();
                continue;
            }

            if (TrySkipCSharpStringOrComment(interpolationHoles: null))
            {
                continue;
            }

            char c = Peek();
            if (c == '(' || c == '[' || c == '{')
            {
                depth++;
                Advance();
                continue;
            }

            if (c == ')' || c == ']')
            {
                if (depth > 0)
                {
                    depth--;
                }

                Advance();
                continue;
            }

            if (c == '}')
            {
                if (depth > 0)
                {
                    depth--;
                    Advance();
                    continue;
                }

                exprEnd = _pos;
                Advance();
                interpolationHoles?.Add((_source.Substring(exprStart, exprEnd - exprStart), exprLine - 1, exprStart));
                return;
            }

            if (depth == 0 && c == ':')
            {
                if (Peek(1) == ':')
                {
                    Advance();
                    Advance();
                    continue;
                }

                exprEnd = _pos;
                inFormat = true;
                Advance();
                continue;
            }

            Advance();
        }
    }

    /// <summary>
    /// Trims surrounding whitespace from a C# expression while preserving a trailing newline
    /// whenever the trimmed expression ends inside a single-line <c>//</c> comment so closing
    /// delimiters emitted by the generator never get commented out.
    /// </summary>
    public static string TrimCSharpExpression(string raw)
    {
        string trimmed = raw.Trim();
        if (trimmed.Length < 2 || trimmed.IndexOf("//", StringComparison.Ordinal) < 0)
        {
            return trimmed;
        }

        var scanner = new RazorLexer(trimmed);
        bool endsInLineComment = false;
        while (!scanner.IsEnd)
        {
            if (scanner.Peek() == '/' && scanner.Peek(1) == '/')
            {
                _ = scanner.TrySkipCSharpStringOrComment();
                if (scanner.IsEnd)
                {
                    endsInLineComment = true;
                }

                continue;
            }

            if (scanner.TrySkipCSharpStringOrComment())
            {
                continue;
            }

            scanner.Advance();
        }

        return endsInLineComment ? trimmed + "\n" : trimmed;
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="expression"/> is a single standalone C# interpolated
    /// string literal (<c>$"..."</c>, <c>$@"..."</c>, <c>@$"..."</c>, or <c>$+"""..."""</c>) with no
    /// trailing operators, allowing zero-GC unwrapping into <c>FrameBuilder.Text(style, $"...")</c>.
    /// </summary>
    public static bool IsStandaloneInterpolatedString(string expression)
    {
        string trimmed = expression.Trim();
        bool startsRegular = trimmed.Length >= 3 && trimmed[0] == '$' && trimmed[1] == '"';
        bool startsVerbatim = trimmed.Length >= 4 &&
            ((trimmed[0] == '$' && trimmed[1] == '@' && trimmed[2] == '"') ||
             (trimmed[0] == '@' && trimmed[1] == '$' && trimmed[2] == '"'));
        bool startsRawInterpolated = false;
        if (trimmed.Length >= 7 && trimmed[0] == '$')
        {
            int dollars = 0;
            while (dollars < trimmed.Length && trimmed[dollars] == '$')
            {
                dollars++;
            }

            int quotes = 0;
            while (dollars + quotes < trimmed.Length && trimmed[dollars + quotes] == '"')
            {
                quotes++;
            }

            startsRawInterpolated = dollars >= 1 && quotes >= 3;
        }

        if (!startsRegular && !startsVerbatim && !startsRawInterpolated)
        {
            return false;
        }

        var scanner = new RazorLexer(trimmed);
        if (!scanner.TrySkipCSharpStringOrComment())
        {
            return false;
        }

        scanner.SkipWhitespace();
        return scanner.IsEnd;
    }

    /// <summary>
    /// Scans C# code (skipping comments and literal string text, while still scanning C#
    /// interpolation holes inside <c>$"..."</c>, <c>$@"..."</c>, <c>@$"..."</c>, and <c>$"""..."""</c>)
    /// for forbidden browser JS interop identifiers (<c>IJSRuntime</c>, <c>IJSInProcessRuntime</c>,
    /// <c>IJSObjectReference</c>, <c>JSInterop</c>).
    /// </summary>
    public static bool ContainsForbiddenJsInterop(string code, out string matchedToken, out int lineOffset, out int charOffset)
    {
        var scanner = new RazorLexer(code);
        var holes = new List<(string Expr, int LineOffset, int CharOffset)>();
        while (!scanner.IsEnd)
        {
            holes.Clear();
            if (scanner.TrySkipCSharpStringOrComment(holes))
            {
                for (int i = 0; i < holes.Count; i++)
                {
                    if (ContainsForbiddenJsInterop(holes[i].Expr, out matchedToken, out int innerLine, out int innerChar))
                    {
                        lineOffset = holes[i].LineOffset + innerLine;
                        charOffset = holes[i].CharOffset + innerChar;
                        return true;
                    }
                }

                continue;
            }

            char c = scanner.Peek();
            if (char.IsLetter(c) || c == '_')
            {
                int startLine = scanner.Line;
                int startPos = scanner.Position;
                string ident = scanner.ReadCSharpIdentifier();
                if (string.Equals(ident, "IJSRuntime", StringComparison.Ordinal) ||
                    string.Equals(ident, "IJSInProcessRuntime", StringComparison.Ordinal) ||
                    string.Equals(ident, "IJSObjectReference", StringComparison.Ordinal) ||
                    string.Equals(ident, "JSInterop", StringComparison.Ordinal))
                {
                    matchedToken = ident;
                    lineOffset = startLine - 1;
                    charOffset = startPos;
                    return true;
                }

                continue;
            }

            scanner.Advance();
        }

        matchedToken = string.Empty;
        lineOffset = 0;
        charOffset = 0;
        return false;
    }

    /// <summary>Collapses interior whitespace runs and trims ends for Razor text content.</summary>
    public static string NormalizeTextWhitespace(string raw, bool trimStart, bool trimEnd)
    {
        if (raw.Length == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(raw.Length);
        bool inSpace = false;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (char.IsWhiteSpace(c))
            {
                if (!inSpace)
                {
                    sb.Append(' ');
                    inSpace = true;
                }
            }
            else
            {
                sb.Append(c);
                inSpace = false;
            }
        }

        int start = 0;
        int end = sb.Length;
        if (trimStart && start < end && sb[start] == ' ')
        {
            start++;
        }

        if (trimEnd && end > start && sb[end - 1] == ' ')
        {
            end--;
        }

        return sb.ToString(start, end - start);
    }
}
