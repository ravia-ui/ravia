using System.Text;

namespace Ravia.Compiler.Parsing;

internal sealed partial class RazorParser
{
    private readonly List<RazorPageDirective> _pages = new();

    private void ParsePageDirective(int start, int line, int col)
    {
        _lexer.SkipHorizontalWhitespace();
        int argStart = _lexer.Position;
        int argLine = _lexer.Line;
        int argCol = _lexer.Column;

        string rawLine = _lexer.ReadToEndOfLine();
        SourceSpan fullSpan = _lexer.CreateSpan(start, line, col);
        string stripped = StripDirectiveComments(rawLine).TrimEnd();
        if (stripped.EndsWith(";", StringComparison.Ordinal))
        {
            stripped = stripped.Substring(0, stripped.Length - 1).TrimEnd();
        }

        if (RazorLexer.ContainsForbiddenJsInterop(stripped, out string jsToken, out _, out _))
        {
            AddDiag("RAV002", fullSpan, jsToken);
            return;
        }

        if (stripped.Length == 0)
        {
            AddDiag("RAV061", fullSpan, "@page", "expected a double-quoted route template literal (for example, '@page \"/items/{Id:int}\"').");
            return;
        }

        if (!TryParsePageStringLiteral(stripped, out string template, out int innerOffset, out int innerLength, out string? error))
        {
            AddDiag("RAV061", fullSpan, stripped, error ?? "expected a double-quoted route template literal.");
            return;
        }

        var templateSpan = new SourceSpan(
            argStart + innerOffset,
            Math.Max(0, innerLength),
            argLine,
            argCol + innerOffset);
        _pages.Add(new RazorPageDirective(template, fullSpan, templateSpan));
    }

    private static bool TryParsePageStringLiteral(
        string text,
        out string value,
        out int innerOffset,
        out int innerLength,
        out string? error)
    {
        value = string.Empty;
        innerOffset = 0;
        innerLength = 0;
        error = null;

        int pos = 0;
        bool verbatim = false;
        if (pos < text.Length && text[pos] == '@' && pos + 1 < text.Length && text[pos + 1] == '"')
        {
            verbatim = true;
            pos += 2;
        }
        else if (pos < text.Length && text[pos] == '"')
        {
            pos += 1;
        }
        else
        {
            error = "route template must be a double-quoted C# string literal (for example, '@page \"/notes/{Id:int}\"').";
            return false;
        }

        int contentStart = pos;
        var sb = new StringBuilder(text.Length);
        bool closed = false;

        if (verbatim)
        {
            while (pos < text.Length)
            {
                char c = text[pos++];
                if (c == '"')
                {
                    if (pos < text.Length && text[pos] == '"')
                    {
                        sb.Append('"');
                        pos++;
                    }
                    else
                    {
                        closed = true;
                        innerOffset = contentStart;
                        innerLength = (pos - 1) - contentStart;
                        break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
        }
        else
        {
            while (pos < text.Length)
            {
                char c = text[pos++];
                if (c == '"')
                {
                    closed = true;
                    innerOffset = contentStart;
                    innerLength = (pos - 1) - contentStart;
                    break;
                }

                if (c == '\\')
                {
                    if (pos >= text.Length)
                    {
                        error = "unterminated escape sequence in '@page' string literal.";
                        return false;
                    }

                    char esc = text[pos++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case '0': sb.Append('\0'); break;
                        default:
                            error = $"unsupported escape sequence '\\{esc}' in '@page' route literal.";
                            return false;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
        }

        if (!closed)
        {
            error = "unterminated string literal in '@page' directive.";
            return false;
        }

        while (pos < text.Length && char.IsWhiteSpace(text[pos]))
        {
            pos++;
        }

        if (pos < text.Length)
        {
            error = $"unexpected trailing tokens '{text.Substring(pos)}' after '@page' route literal.";
            return false;
        }

        value = sb.ToString();
        return true;
    }
}
