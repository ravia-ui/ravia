using System.Globalization;

namespace Ravia.LanguageServer.Workspace;

/// <summary>
/// Recursive-descent evaluator for MSBuild <c>Condition</c> expressions used by
/// <see cref="FallbackMsBuildEvaluator"/>.
/// </summary>
internal ref struct FallbackMsBuildConditionParser
{
    private readonly string _src;
    private readonly string _currentDir;
    private readonly IReadOnlyDictionary<string, string> _props;
    private int _pos;

    public FallbackMsBuildConditionParser(string src, string currentDir, IReadOnlyDictionary<string, string> props)
    {
        _src = src;
        _currentDir = currentDir;
        _props = props;
        _pos = 0;
    }

    public bool? Parse()
    {
        bool? result = ParseOr();
        SkipWs();
        return _pos == _src.Length ? result : null;
    }

    private bool? ParseOr()
    {
        bool? left = ParseAnd();
        while (MatchKeyword("or"))
        {
            bool? right = ParseAnd();
            if (left == true || right == true) left = true;
            else if (left == false && right == false) left = false;
            else left = null;
        }

        return left;
    }

    private bool? ParseAnd()
    {
        bool? left = ParseNot();
        while (MatchKeyword("and"))
        {
            bool? right = ParseNot();
            if (left == false || right == false) left = false;
            else if (left == true && right == true) left = true;
            else left = null;
        }

        return left;
    }

    private bool? ParseNot()
    {
        SkipWs();
        if (_pos < _src.Length && _src[_pos] == '!' && !PeekChar(1, '='))
        {
            _pos++;
            bool? inner = ParseNot();
            return inner.HasValue ? !inner.Value : null;
        }

        return ParseComparison();
    }

    private bool? ParseComparison()
    {
        SkipWs();
        if (_pos < _src.Length && _src[_pos] == '(')
        {
            _pos++;
            bool? inner = ParseOr();
            SkipWs();
            if (_pos >= _src.Length || _src[_pos] != ')') return null;
            _pos++;
            return inner;
        }

        if (!TryReadOperand(out string? leftVal, out bool? leftBool, out bool leftUnknown))
        {
            return null;
        }

        SkipWs();
        string? op = TryReadComparisonOp();
        if (op is null)
        {
            if (leftUnknown) return null;
            if (leftBool.HasValue) return leftBool.Value;
            if (TryParseBoolLiteral(leftVal, out bool parsedBool)) return parsedBool;
            return null;
        }

        if (!TryReadOperand(out string? rightVal, out bool? rightBool, out bool rightUnknown))
        {
            return null;
        }

        if (leftUnknown || rightUnknown)
        {
            return null;
        }

        string l = leftVal ?? (leftBool == true ? "true" : "false");
        string r = rightVal ?? (rightBool == true ? "true" : "false");
        return op switch
        {
            "==" => string.Equals(l, r, StringComparison.OrdinalIgnoreCase),
            "!=" => !string.Equals(l, r, StringComparison.OrdinalIgnoreCase),
            "<" or "<=" or ">" or ">=" => CompareNumeric(l, r, op),
            _ => null,
        };
    }

    private bool TryReadOperand(out string? stringValue, out bool? boolValue, out bool hasUnknown)
    {
        stringValue = null;
        boolValue = null;
        hasUnknown = false;
        SkipWs();
        if (_pos >= _src.Length) return false;

        if (_src[_pos] == '\'')
        {
            _pos++;
            int start = _pos;
            while (_pos < _src.Length && _src[_pos] != '\'')
            {
                if (_src[_pos] == '$' && PeekChar(1, '('))
                {
                    int close = FallbackMsBuildEvaluator.FindMatchingCloseParen(_src, _pos + 2);
                    if (close >= 0)
                    {
                        _pos = close + 1;
                        continue;
                    }
                }

                _pos++;
            }

            if (_pos >= _src.Length) return false;
            string raw = _src.Substring(start, _pos - start);
            _pos++;
            stringValue = FallbackMsBuildEvaluator.ExpandProperties(raw, _props, _currentDir, out hasUnknown);
            return true;
        }

        if (_src[_pos] == '$' && PeekChar(1, '('))
        {
            int close = FallbackMsBuildEvaluator.FindMatchingCloseParen(_src, _pos + 2);
            if (close < 0) return false;
            string raw = _src.Substring(_pos, close - _pos + 1);
            _pos = close + 1;
            stringValue = FallbackMsBuildEvaluator.ExpandProperties(raw, _props, _currentDir, out hasUnknown);
            return true;
        }

        int tokenStart = _pos;
        while (_pos < _src.Length && (char.IsLetterOrDigit(_src[_pos]) || _src[_pos] is '_' or '-' or '.'))
        {
            _pos++;
        }

        if (_pos == tokenStart) return false;
        string token = _src.Substring(tokenStart, _pos - tokenStart);

        SkipWs();
        if (_pos < _src.Length && _src[_pos] == '(')
        {
            int close = FallbackMsBuildEvaluator.FindMatchingCloseParen(_src, _pos + 1);
            if (close < 0) return false;
            string innerArg = _src.Substring(_pos + 1, close - (_pos + 1)).Trim();
            _pos = close + 1;

            if (innerArg.Length >= 2 && innerArg[0] == '\'' && innerArg[^1] == '\'')
            {
                innerArg = innerArg.Substring(1, innerArg.Length - 2);
            }

            string expandedArg = FallbackMsBuildEvaluator.ExpandProperties(innerArg, _props, _currentDir, out bool argUnknown);
            if (argUnknown)
            {
                hasUnknown = true;
                return true;
            }

            if (string.Equals(token, "Exists", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(expandedArg))
                {
                    boolValue = false;
                    return true;
                }

                string normalized = expandedArg.Replace('\\', Path.DirectorySeparatorChar);
                try
                {
                    string resolved = Path.GetFullPath(Path.Combine(_currentDir, normalized));
                    boolValue = File.Exists(resolved) || Directory.Exists(resolved);
                }
                catch
                {
                    boolValue = false;
                }

                return true;
            }

            if (string.Equals(token, "HasTrailingSlash", StringComparison.OrdinalIgnoreCase))
            {
                boolValue = expandedArg.EndsWith('/') || expandedArg.EndsWith('\\');
                return true;
            }

            hasUnknown = true;
            return true;
        }

        if (TryParseBoolLiteral(token, out bool b))
        {
            boolValue = b;
        }

        stringValue = token;
        return true;
    }

    private string? TryReadComparisonOp()
    {
        if (_pos + 1 < _src.Length)
        {
            char a = _src[_pos];
            char b = _src[_pos + 1];
            if ((a == '=' && b == '=') || (a == '!' && b == '=') || (a == '<' && b == '=') || (a == '>' && b == '='))
            {
                _pos += 2;
                return _src.Substring(_pos - 2, 2);
            }
        }

        if (_pos < _src.Length && (_src[_pos] == '<' || _src[_pos] == '>'))
        {
            _pos++;
            return _src.Substring(_pos - 1, 1);
        }

        return null;
    }

    private bool MatchKeyword(string keyword)
    {
        SkipWs();
        if (_pos + keyword.Length > _src.Length) return false;
        if (!string.Equals(_src.Substring(_pos, keyword.Length), keyword, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int after = _pos + keyword.Length;
        if (after < _src.Length && (char.IsLetterOrDigit(_src[after]) || _src[after] == '_'))
        {
            return false;
        }

        _pos = after;
        return true;
    }

    private void SkipWs()
    {
        while (_pos < _src.Length && char.IsWhiteSpace(_src[_pos])) _pos++;
    }

    private bool PeekChar(int offset, char expected) =>
        _pos + offset < _src.Length && _src[_pos + offset] == expected;

    private static bool TryParseBoolLiteral(string? s, out bool value)
    {
        if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase))
        {
            value = true;
            return true;
        }

        if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase))
        {
            value = false;
            return true;
        }

        value = false;
        return false;
    }

    private static bool? CompareNumeric(string left, string right, string op)
    {
        if (double.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out double ld) &&
            double.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out double rd))
        {
            return op switch
            {
                "<" => ld < rd,
                "<=" => ld <= rd,
                ">" => ld > rd,
                ">=" => ld >= rd,
                _ => null,
            };
        }

        if (Version.TryParse(left, out Version? lv) && Version.TryParse(right, out Version? rv))
        {
            int cmp = lv.CompareTo(rv);
            return op switch
            {
                "<" => cmp < 0,
                "<=" => cmp <= 0,
                ">" => cmp > 0,
                ">=" => cmp >= 0,
                _ => null,
            };
        }

        return null;
    }
}
