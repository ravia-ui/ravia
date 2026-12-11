using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Localization;

/// <summary>
/// Recursive-descent ICU MessageFormat subset parser supporting simple placeholders (<c>{name}</c>,
/// <c>{name:fmt}</c>, <c>{name, number/date/time[, style]}</c>), <c>plural</c> (with optional
/// <c>offset:N</c>, exact <c>=N</c>, CLDR categories, and nested <c>#</c>), <c>selectordinal</c>,
/// <c>select</c>, and ICU <c>DOUBLE_OPTIONAL</c> apostrophe escaping.
/// </summary>
internal struct IcuMessageParser
{
    private const int MaxDepth = 16;

    private static readonly HashSet<string> ValidPluralCategories = new(StringComparer.Ordinal)
    {
        "zero",
        "one",
        "two",
        "few",
        "many",
        "other",
    };

    private readonly string _text;
    private readonly string _filePath;
    private readonly string _key;
    private readonly SourceSpan _valueSpan;
    private readonly List<LocalizationDiagnosticInfo> _diagnostics;
    private int _pos;

    private IcuMessageParser(
        string text,
        string filePath,
        string key,
        SourceSpan valueSpan,
        List<LocalizationDiagnosticInfo> diagnostics)
    {
        _text = text;
        _filePath = filePath;
        _key = key;
        _valueSpan = valueSpan;
        _diagnostics = diagnostics;
        _pos = 0;
    }

    public static bool TryParse(
        string text,
        string filePath,
        string key,
        SourceSpan valueSpan,
        List<LocalizationDiagnosticInfo> diagnostics,
        out EquatableArray<IcuNode> nodes)
    {
        var parser = new IcuMessageParser(text ?? string.Empty, filePath, key, valueSpan, diagnostics);
        int diagBefore = diagnostics.Count;
        List<IcuNode> result = parser.ParseSegment(stopOnCloseBrace: false, inPluralScope: false, depth: 0);
        if (diagnostics.Count > diagBefore)
        {
            nodes = EquatableArray<IcuNode>.Empty;
            return false;
        }

        nodes = EquatableArray<IcuNode>.FromList(result);
        return true;
    }

    private List<IcuNode> ParseSegment(bool stopOnCloseBrace, bool inPluralScope, int depth)
    {
        var nodes = new List<IcuNode>();
        if (depth > MaxDepth)
        {
            ReportError($"ICU message nesting depth exceeded maximum supported depth ({MaxDepth})");
            return nodes;
        }

        var literal = new StringBuilder();
        while (_pos < _text.Length)
        {
            char c = _text[_pos];
            if (c == '}')
            {
                if (stopOnCloseBrace)
                {
                    FlushLiteral(literal, nodes);
                    return nodes;
                }

                ReportError("unexpected closing '}' without matching '{'");
                _pos++;
                return nodes;
            }

            if (c == '\'')
            {
                if (_pos + 1 < _text.Length && _text[_pos + 1] == '\'')
                {
                    literal.Append('\'');
                    _pos += 2;
                    continue;
                }

                if (_pos + 1 < _text.Length && IsQuotedStartTrigger(_text[_pos + 1]))
                {
                    _pos++; // consume opening '\''
                    bool closed = false;
                    while (_pos < _text.Length)
                    {
                        if (_text[_pos] == '\'')
                        {
                            if (_pos + 1 < _text.Length && _text[_pos + 1] == '\'')
                            {
                                literal.Append('\'');
                                _pos += 2;
                                continue;
                            }

                            _pos++; // consume closing '\''
                            closed = true;
                            break;
                        }

                        literal.Append(_text[_pos++]);
                    }

                    if (!closed)
                    {
                        ReportError("unterminated quoted ICU literal starting with apostrophe before metacharacter");
                        return nodes;
                    }

                    continue;
                }

                // Standalone apostrophe (e.g. "Don't", "L'élément") stays literal in ICU DOUBLE_OPTIONAL mode.
                literal.Append('\'');
                _pos++;
                continue;
            }

            if (c == '#')
            {
                if (!inPluralScope)
                {
                    ReportError("'#' count substitution is only valid inside a 'plural' or 'selectordinal' branch (quote as '#' for a literal '#')");
                    _pos++;
                    return nodes;
                }

                FlushLiteral(literal, nodes);
                nodes.Add(new IcuPoundNode());
                _pos++;
                continue;
            }

            if (c == '{')
            {
                FlushLiteral(literal, nodes);
                IcuNode? exprNode = ParseBraceExpression(inPluralScope, depth + 1);
                if (exprNode is null)
                {
                    return nodes;
                }

                nodes.Add(exprNode);
                continue;
            }

            literal.Append(c);
            _pos++;
        }

        if (stopOnCloseBrace)
        {
            ReportError("unterminated ICU branch; expected closing '}'");
            return nodes;
        }

        FlushLiteral(literal, nodes);
        return nodes;
    }

    private IcuNode? ParseBraceExpression(bool inPluralScope, int depth)
    {
        if (depth > MaxDepth)
        {
            ReportError($"ICU message nesting depth exceeded maximum supported depth ({MaxDepth})");
            return null;
        }

        _pos++; // consume '{'
        SkipWhitespace();

        string varName = ReadIdentifier();
        if (varName.Length == 0)
        {
            ReportError("expected placeholder identifier after '{'");
            return null;
        }

        SkipWhitespace();
        if (_pos >= _text.Length)
        {
            ReportError($"unterminated placeholder '{{{varName}'");
            return null;
        }

        char next = _text[_pos];
        if (next == '}')
        {
            _pos++;
            return new IcuPlaceholderNode(varName, IcuPlaceholderFormatKind.None, null);
        }

        if (next == ':')
        {
            _pos++;
            string fmt = ReadUntilCloseBrace();
            if (_pos >= _text.Length || _text[_pos] != '}')
            {
                ReportError($"unterminated formatted placeholder '{{{varName}:...'");
                return null;
            }

            _pos++; // '}'
            if (fmt.Length == 0)
            {
                ReportError($"empty format specifier after ':' in placeholder '{{{varName}:}}'");
                return null;
            }

            return new IcuPlaceholderNode(varName, IcuPlaceholderFormatKind.InlineDotNet, fmt);
        }

        if (next != ',')
        {
            ReportError($"expected '}}', ':', or ',' after placeholder name '{varName}', found '{next}'");
            return null;
        }

        _pos++; // ','
        SkipWhitespace();
        string keyword = ReadIdentifier();
        if (keyword.Length == 0)
        {
            ReportError($"expected ICU clause keyword after '{{{varName},'");
            return null;
        }

        SkipWhitespace();
        switch (keyword)
        {
            case "plural":
                return ParsePluralClause(varName, isOrdinal: false, depth);

            case "selectordinal":
                return ParsePluralClause(varName, isOrdinal: true, depth);

            case "select":
                return ParseSelectClause(varName, inPluralScope, depth);

            case "number":
                return ParseSimpleFormattedClause(varName, IcuPlaceholderFormatKind.Number);

            case "date":
                return ParseSimpleFormattedClause(varName, IcuPlaceholderFormatKind.Date);

            case "time":
                return ParseSimpleFormattedClause(varName, IcuPlaceholderFormatKind.Time);

            default:
                ReportError($"unsupported ICU clause keyword '{keyword}' (supported: plural, selectordinal, select, number, date, time)");
                return null;
        }
    }

    private IcuNode? ParseSimpleFormattedClause(string varName, IcuPlaceholderFormatKind kind)
    {
        if (_pos >= _text.Length)
        {
            ReportError($"unterminated ICU clause for '{varName}'");
            return null;
        }

        if (_text[_pos] == '}')
        {
            _pos++;
            return new IcuPlaceholderNode(varName, kind, null);
        }

        if (_text[_pos] != ',')
        {
            ReportError($"expected ',' or '}}' after ICU format type for '{varName}'");
            return null;
        }

        _pos++; // ','
        string style = ReadUntilCloseBrace().Trim();
        if (_pos >= _text.Length || _text[_pos] != '}')
        {
            ReportError($"unterminated ICU format clause for '{varName}'");
            return null;
        }

        _pos++; // '}'
        if (style.Length == 0)
        {
            ReportError($"empty format style in ICU clause for '{varName}'");
            return null;
        }

        return new IcuPlaceholderNode(varName, kind, style);
    }

    private IcuNode? ParsePluralClause(string varName, bool isOrdinal, int depth)
    {
        if (_pos >= _text.Length || _text[_pos] != ',')
        {
            ReportError($"expected ',' after '{(isOrdinal ? "selectordinal" : "plural")}' in placeholder '{varName}'");
            return null;
        }

        _pos++; // ','
        SkipWhitespace();

        long offset = 0;
        if (StartsWithOrdinal("offset:"))
        {
            _pos += "offset:".Length;
            SkipWhitespace();
            int numStart = _pos;
            while (_pos < _text.Length && !char.IsWhiteSpace(_text[_pos]) && _text[_pos] != '{' && _text[_pos] != '}')
            {
                _pos++;
            }

            string offsetText = _text.Substring(numStart, _pos - numStart);
            if (!long.TryParse(offsetText, NumberStyles.Integer, CultureInfo.InvariantCulture, out offset) || offset < 0)
            {
                ReportError($"invalid plural offset '{offsetText}'; offset must be a non-negative integer");
                return null;
            }

            SkipWhitespace();
        }

        var branches = new List<IcuPluralBranch>();
        var seenSelectors = new HashSet<string>(StringComparer.Ordinal);
        bool hasOther = false;

        while (_pos < _text.Length && _text[_pos] != '}')
        {
            string selector = ReadSelectorToken();
            if (selector.Length == 0)
            {
                ReportError($"expected plural selector (e.g. '=0', 'one', 'other') inside '{varName}'");
                return null;
            }

            bool isExact = false;
            long exactVal = 0;
            if (selector[0] == '=')
            {
                string rawNum = selector.Substring(1);
                if (!long.TryParse(rawNum, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exactVal))
                {
                    ReportError($"invalid exact plural selector '{selector}'; expected '=N' with an integer");
                    return null;
                }

                isExact = true;
            }
            else if (!ValidPluralCategories.Contains(selector))
            {
                ReportError($"invalid plural category '{selector}' (expected '=N', 'zero', 'one', 'two', 'few', 'many', or 'other')");
                return null;
            }

            if (string.Equals(selector, "other", StringComparison.Ordinal))
            {
                hasOther = true;
            }

            if (!seenSelectors.Add(selector))
            {
                ReportError($"duplicate plural selector '{selector}' in placeholder '{varName}'");
                return null;
            }

            SkipWhitespace();
            if (_pos >= _text.Length || _text[_pos] != '{')
            {
                ReportError($"expected '{{' after plural selector '{selector}'");
                return null;
            }

            _pos++; // '{'
            int diagBefore = _diagnostics.Count;
            List<IcuNode> body = ParseSegment(stopOnCloseBrace: true, inPluralScope: true, depth: depth + 1);
            if (_diagnostics.Count > diagBefore)
            {
                return null;
            }

            if (_pos >= _text.Length || _text[_pos] != '}')
            {
                ReportError($"unterminated plural branch '{selector}'");
                return null;
            }

            _pos++; // '}'
            branches.Add(new IcuPluralBranch(selector, isExact, exactVal, EquatableArray<IcuNode>.FromList(body)));
            SkipWhitespace();
        }

        if (_pos >= _text.Length || _text[_pos] != '}')
        {
            ReportError($"unterminated {(isOrdinal ? "selectordinal" : "plural")} block for '{varName}'");
            return null;
        }

        _pos++; // closing '}' of plural expression
        if (!hasOther)
        {
            ReportError($"{(isOrdinal ? "selectordinal" : "plural")} block for '{varName}' must include a mandatory 'other{{...}}' branch");
            return null;
        }

        return new IcuPluralNode(varName, isOrdinal, offset, EquatableArray<IcuPluralBranch>.FromList(branches));
    }

    private IcuNode? ParseSelectClause(string varName, bool inPluralScope, int depth)
    {
        if (_pos >= _text.Length || _text[_pos] != ',')
        {
            ReportError($"expected ',' after 'select' in placeholder '{varName}'");
            return null;
        }

        _pos++; // ','
        SkipWhitespace();

        var branches = new List<IcuSelectBranch>();
        var seenSelectors = new HashSet<string>(StringComparer.Ordinal);
        bool hasOther = false;

        while (_pos < _text.Length && _text[_pos] != '}')
        {
            string selector = ReadSelectorToken();
            if (selector.Length == 0)
            {
                ReportError($"expected select case label inside '{varName}'");
                return null;
            }

            if (string.Equals(selector, "other", StringComparison.Ordinal))
            {
                hasOther = true;
            }

            if (!seenSelectors.Add(selector))
            {
                ReportError($"duplicate select case '{selector}' in placeholder '{varName}'");
                return null;
            }

            SkipWhitespace();
            if (_pos >= _text.Length || _text[_pos] != '{')
            {
                ReportError($"expected '{{' after select case '{selector}'");
                return null;
            }

            _pos++; // '{'
            int diagBefore = _diagnostics.Count;
            // Preserve enclosing inPluralScope so '#' inside select-in-plural binds to the innermost enclosing plural!
            List<IcuNode> body = ParseSegment(stopOnCloseBrace: true, inPluralScope: inPluralScope, depth: depth + 1);
            if (_diagnostics.Count > diagBefore)
            {
                return null;
            }

            if (_pos >= _text.Length || _text[_pos] != '}')
            {
                ReportError($"unterminated select branch '{selector}'");
                return null;
            }

            _pos++; // '}'
            branches.Add(new IcuSelectBranch(selector, EquatableArray<IcuNode>.FromList(body)));
            SkipWhitespace();
        }

        if (_pos >= _text.Length || _text[_pos] != '}')
        {
            ReportError($"unterminated select block for '{varName}'");
            return null;
        }

        _pos++; // closing '}' of select expression
        if (!hasOther)
        {
            ReportError($"select block for '{varName}' must include a mandatory 'other{{...}}' branch");
            return null;
        }

        return new IcuSelectNode(varName, EquatableArray<IcuSelectBranch>.FromList(branches));
    }

    private static bool IsQuotedStartTrigger(char next) =>
        next == '{' || next == '}' || next == '#';

    private static void FlushLiteral(StringBuilder literal, List<IcuNode> nodes)
    {
        if (literal.Length > 0)
        {
            nodes.Add(new IcuLiteralNode(literal.ToString()));
            literal.Length = 0;
        }
    }

    private void SkipWhitespace()
    {
        while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos]))
        {
            _pos++;
        }
    }

    private string ReadIdentifier()
    {
        int start = _pos;
        if (_pos < _text.Length && (char.IsLetter(_text[_pos]) || _text[_pos] == '_'))
        {
            _pos++;
            while (_pos < _text.Length && (char.IsLetterOrDigit(_text[_pos]) || _text[_pos] == '_'))
            {
                _pos++;
            }
        }

        return _pos > start ? _text.Substring(start, _pos - start) : string.Empty;
    }

    private string ReadSelectorToken()
    {
        int start = _pos;
        while (_pos < _text.Length && !char.IsWhiteSpace(_text[_pos]) && _text[_pos] != '{' && _text[_pos] != '}')
        {
            _pos++;
        }

        return _pos > start ? _text.Substring(start, _pos - start) : string.Empty;
    }

    private string ReadUntilCloseBrace()
    {
        int start = _pos;
        while (_pos < _text.Length && _text[_pos] != '}')
        {
            _pos++;
        }

        return _text.Substring(start, _pos - start);
    }

    private readonly bool StartsWithOrdinal(string prefix)
    {
        if (_pos + prefix.Length > _text.Length)
        {
            return false;
        }

        for (int i = 0; i < prefix.Length; i++)
        {
            if (_text[_pos + i] != prefix[i])
            {
                return false;
            }
        }

        return true;
    }

    private void ReportError(string message)
    {
        _diagnostics.Add(new LocalizationDiagnosticInfo(
            "RAV043",
            _filePath,
            _valueSpan,
            _key,
            message));
    }
}
