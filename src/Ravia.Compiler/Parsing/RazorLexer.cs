namespace Ravia.Compiler.Parsing;

/// <summary>
/// Context-aware single-pass scanner over a <c>.razor</c> source string with exact 1-based
/// line/column tracking and C#-string/comment-aware balanced delimiter scanning.
/// </summary>
internal sealed partial class RazorLexer
{
    private readonly string _source;
    private int _pos;
    private int _line = 1;
    private int _col = 1;

    public RazorLexer(string source)
    {
        _source = source ?? string.Empty;
    }

    public int Position => _pos;
    public int Line => _line;
    public int Column => _col;
    public int Length => _source.Length;
    public bool IsEnd => _pos >= _source.Length;

    public string Slice(int start, int length) => _source.Substring(start, length);

    public char Peek(int offset = 0)
    {
        int idx = _pos + offset;
        return idx >= 0 && idx < _source.Length ? _source[idx] : '\0';
    }

    public bool StartsWith(string value)
    {
        if (_pos + value.Length > _source.Length)
        {
            return false;
        }

        return string.CompareOrdinal(_source, _pos, value, 0, value.Length) == 0;
    }

    public char Advance()
    {
        if (_pos >= _source.Length)
        {
            return '\0';
        }

        char c = _source[_pos++];
        if (c == '\r')
        {
            if (_pos < _source.Length && _source[_pos] == '\n')
            {
                _pos++;
            }

            _line++;
            _col = 1;
            return '\n';
        }

        if (c == '\n')
        {
            _line++;
            _col = 1;
            return '\n';
        }

        _col++;
        return c;
    }

    public SourceSpan CreateSpan(int startOffset, int startLine, int startCol) =>
        new(startOffset, Math.Max(1, _pos - startOffset), startLine, startCol);

    public SourceSpan CurrentPointSpan() => new(_pos, 1, _line, _col);

    public void SkipWhitespace()
    {
        while (!IsEnd && char.IsWhiteSpace(Peek()))
        {
            Advance();
        }
    }

    public void SkipHorizontalWhitespace()
    {
        while (!IsEnd)
        {
            char c = Peek();
            if (c == ' ' || c == '\t')
            {
                Advance();
            }
            else
            {
                break;
            }
        }
    }

    public bool SkipRazorComment()
    {
        if (!StartsWith("@*"))
        {
            return false;
        }

        Advance();
        Advance();
        while (!IsEnd)
        {
            if (StartsWith("*@"))
            {
                Advance();
                Advance();
                return true;
            }

            Advance();
        }

        return false;
    }

    public string ReadIdentifier()
    {
        int start = _pos;
        while (!IsEnd)
        {
            char c = Peek();
            if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
            {
                Advance();
            }
            else
            {
                break;
            }
        }

        return _source.Substring(start, _pos - start);
    }

    /// <summary>Reads an element attribute name, including <c>:</c> directive suffixes such as <c>bind-Value:event</c>.</summary>
    public string ReadAttributeName()
    {
        int start = _pos;
        while (!IsEnd)
        {
            char c = Peek();
            if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == ':')
            {
                Advance();
            }
            else
            {
                break;
            }
        }

        return _source.Substring(start, _pos - start);
    }

    public string ReadTagName()
    {
        int start = _pos;
        while (!IsEnd)
        {
            char c = Peek();
            if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.')
            {
                Advance();
            }
            else
            {
                break;
            }
        }

        return _source.Substring(start, _pos - start);
    }

    public string ReadCSharpIdentifier()
    {
        int start = _pos;
        if (!IsEnd && (char.IsLetter(Peek()) || Peek() == '_'))
        {
            Advance();
            while (!IsEnd && (char.IsLetterOrDigit(Peek()) || Peek() == '_'))
            {
                Advance();
            }
        }

        return _source.Substring(start, _pos - start);
    }

    public string ReadToEndOfLine()
    {
        int start = _pos;
        while (!IsEnd && Peek() != '\r' && Peek() != '\n')
        {
            Advance();
        }

        string result = _source.Substring(start, _pos - start);
        if (!IsEnd)
        {
            Advance();
        }

        return result;
    }

    /// <summary>
    /// Reads a balanced <c>( ... )</c> or <c>{ ... }</c> C# block, skipping nested C# strings,
    /// verbatim strings, interpolated strings, raw strings, char literals, and comments.
    /// </summary>
    public bool TryReadBalancedCSharp(char openChar, char closeChar, out string innerText, out int innerStartLine)
    {
        innerText = string.Empty;
        innerStartLine = _line;
        if (Peek() != openChar)
        {
            return false;
        }

        Advance(); // consume openChar
        int contentStart = _pos;
        innerStartLine = _line;
        int depth = 1;

        while (!IsEnd && depth > 0)
        {
            if (TrySkipCSharpStringOrComment())
            {
                continue;
            }

            char c = Peek();
            if (c == openChar)
            {
                depth++;
                Advance();
            }
            else if (c == closeChar)
            {
                depth--;
                if (depth == 0)
                {
                    innerText = _source.Substring(contentStart, _pos - contentStart);
                    Advance(); // consume closeChar
                    return true;
                }

                Advance();
            }
            else
            {
                Advance();
            }
        }

        return false;
    }

    /// <summary>
    /// Reads a quoted attribute value (<c>"..."</c> or <c>'...'</c>), supporting escaped <c>@@</c>,
    /// nested <c>@(...)</c>, <c>@key="..."</c>, <c>@bind-*="..."</c>, event lambdas, and leading C# <c>@expr</c> attribute expressions.
    /// </summary>
    public bool TryReadQuotedAttributeValue(
        out string value,
        bool isKeyAttribute = false,
        bool isClassAttribute = false,
        bool isExpressionAttribute = false)
    {
        value = string.Empty;
        char quote = Peek();
        if (quote != '"' && quote != '\'')
        {
            return false;
        }

        Advance(); // opening quote
        int start = _pos;

        // @key="...", @bind-*="...", event lambdas, or any non-Class leading single @expr (excluding @@)
        // can contain C# strings/parens/brackets/braces.
        bool isFullCSharpExpr = isKeyAttribute || isExpressionAttribute ||
            (!isClassAttribute && Peek() == '@' && Peek(1) != '@' && Peek(1) != quote);

        if (isFullCSharpExpr)
        {
            if (Peek() == '@')
            {
                Advance(); // leading '@'
            }

            while (!IsEnd)
            {
                char c = Peek();
                if (c == quote)
                {
                    value = _source.Substring(start, _pos - start);
                    Advance(); // closing quote
                    return true;
                }

                if (c == '(')
                {
                    if (!TryReadBalancedCSharp('(', ')', out _, out _))
                    {
                        return false;
                    }

                    continue;
                }

                if (c == '[')
                {
                    if (!TryReadBalancedCSharp('[', ']', out _, out _))
                    {
                        return false;
                    }

                    continue;
                }

                if (c == '{')
                {
                    if (!TryReadBalancedCSharp('{', '}', out _, out _))
                    {
                        return false;
                    }

                    continue;
                }

                // Interpolated/verbatim/raw C# string or char literal inside @expr (e.g., @$"Count: {_n}")
                if ((c == '$' && (Peek(1) == '$' || Peek(1) == '"' || (Peek(1) == '@' && Peek(2) == '"'))) ||
                    (c == '@' && (Peek(1) == '"' || (Peek(1) == '$' && Peek(2) == '"'))) ||
                    (c == '\'' && quote != '\'') ||
                    (c == '"' && quote != '"'))
                {
                    if (!TrySkipCSharpStringOrComment())
                    {
                        return false;
                    }

                    continue;
                }

                Advance();
            }

            return false;
        }

        while (!IsEnd)
        {
            char c = Peek();
            if (c == quote)
            {
                value = _source.Substring(start, _pos - start);
                Advance(); // closing quote
                return true;
            }

            // Consume escaped @@ pair so @@(1 does not trigger @(...) C# expression scanning.
            if (c == '@' && Peek(1) == '@')
            {
                Advance();
                Advance();
                continue;
            }

            if (c == '@' && Peek(1) == '(')
            {
                Advance(); // '@'
                if (!TryReadBalancedCSharp('(', ')', out _, out _))
                {
                    return false;
                }

                continue;
            }

            Advance();
        }

        return false;
    }
}
