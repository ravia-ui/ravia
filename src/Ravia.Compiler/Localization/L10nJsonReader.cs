using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Localization;

internal enum L10nJsonKind : byte
{
    Object = 0,
    Array = 1,
    String = 2,
    Number = 3,
    Boolean = 4,
    Null = 5,
}

internal sealed class L10nJsonProperty
{
    public readonly string Name;
    public readonly SourceSpan NameSpan;
    public readonly L10nJsonValue Value;

    public L10nJsonProperty(string name, SourceSpan nameSpan, L10nJsonValue value)
    {
        Name = name;
        NameSpan = nameSpan;
        Value = value;
    }
}

internal sealed class L10nJsonValue
{
    public readonly L10nJsonKind Kind;
    public readonly SourceSpan Span;
    public readonly string? StringValue;
    public readonly List<L10nJsonProperty>? Properties;

    public L10nJsonValue(
        L10nJsonKind kind,
        SourceSpan span,
        string? stringValue = null,
        List<L10nJsonProperty>? properties = null)
    {
        Kind = kind;
        Span = span;
        StringValue = stringValue;
        Properties = properties;
    }

    public bool TryGetProperty(string name, out L10nJsonProperty? property)
    {
        if (Properties is not null)
        {
            for (int i = 0; i < Properties.Count; i++)
            {
                if (string.Equals(Properties[i].Name, name, StringComparison.Ordinal))
                {
                    property = Properties[i];
                    return true;
                }
            }
        }

        property = null;
        return false;
    }
}

/// <summary>
/// Zero-dependency <c>netstandard2.0</c> RFC 8259 JSON parser for <c>.arb</c> and <c>.ravia.l10n.json</c>
/// files. Strips optional leading UTF-8 BOM (<c>\uFEFF</c>), decodes <c>\uXXXX</c> escapes and UTF-16
/// surrogate pairs, tracks exact 1-based line/column <see cref="SourceSpan"/>s, and reports duplicate keys.
/// </summary>
internal struct L10nJsonReader
{
    private const int MaxDepth = 64;

    private readonly string _src;
    private readonly string _filePath;
    private readonly List<LocalizationDiagnosticInfo> _diagnostics;
    private int _pos;
    private int _line;
    private int _col;

    private L10nJsonReader(string src, string filePath, List<LocalizationDiagnosticInfo> diagnostics)
    {
        _src = src;
        _filePath = filePath;
        _diagnostics = diagnostics;
        _pos = 0;
        _line = 1;
        _col = 1;

        // Strip optional UTF-8 BOM without shifting byte/char offset tracking for subsequent tokens.
        if (_src.Length > 0 && _src[0] == '\uFEFF')
        {
            _pos = 1;
            _col = 2;
        }
    }

    public static bool TryParseRootObject(
        string filePath,
        string content,
        List<LocalizationDiagnosticInfo> diagnostics,
        out L10nJsonValue? root)
    {
        var reader = new L10nJsonReader(content ?? string.Empty, filePath, diagnostics);
        reader.SkipWhitespace();
        if (reader.IsEof)
        {
            diagnostics.Add(new LocalizationDiagnosticInfo(
                "RAV040",
                filePath,
                reader.CurrentPointSpan(),
                Path.GetFileName(filePath),
                "localization file is empty; expected a JSON object '{ ... }'"));
            root = null;
            return false;
        }

        if (!reader.TryReadValue(depth: 0, out L10nJsonValue? parsed) || parsed is null)
        {
            root = null;
            return false;
        }

        reader.SkipWhitespace();
        if (!reader.IsEof)
        {
            diagnostics.Add(new LocalizationDiagnosticInfo(
                "RAV040",
                filePath,
                reader.CurrentPointSpan(),
                Path.GetFileName(filePath),
                "unexpected trailing tokens after root JSON value"));
            root = null;
            return false;
        }

        if (parsed.Kind != L10nJsonKind.Object)
        {
            diagnostics.Add(new LocalizationDiagnosticInfo(
                "RAV040",
                filePath,
                parsed.Span,
                Path.GetFileName(filePath),
                "expected top-level JSON object '{ ... }'"));
            root = null;
            return false;
        }

        root = parsed;
        return true;
    }

    private readonly bool IsEof => _pos >= _src.Length;

    private readonly char Peek() => _pos < _src.Length ? _src[_pos] : '\0';

    private readonly SourceSpan CurrentPointSpan() => new(_pos, _pos < _src.Length ? 1 : 0, _line, _col);

    private char Advance()
    {
        char c = _src[_pos++];
        if (c == '\r')
        {
            if (_pos < _src.Length && _src[_pos] == '\n')
            {
                _pos++;
            }

            _line++;
            _col = 1;
        }
        else if (c == '\n')
        {
            _line++;
            _col = 1;
        }
        else
        {
            _col++;
        }

        return c;
    }

    private void SkipWhitespace()
    {
        while (_pos < _src.Length)
        {
            char c = _src[_pos];
            if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
            {
                _ = Advance();
            }
            else
            {
                break;
            }
        }
    }

    private bool TryReadValue(int depth, out L10nJsonValue? value)
    {
        SkipWhitespace();
        if (depth > MaxDepth)
        {
            _diagnostics.Add(new LocalizationDiagnosticInfo(
                "RAV040",
                _filePath,
                CurrentPointSpan(),
                Path.GetFileName(_filePath),
                "JSON nesting depth exceeded maximum supported depth (64)"));
            value = null;
            return false;
        }

        if (IsEof)
        {
            _diagnostics.Add(new LocalizationDiagnosticInfo(
                "RAV040",
                _filePath,
                CurrentPointSpan(),
                Path.GetFileName(_filePath),
                "unexpected end of JSON input"));
            value = null;
            return false;
        }

        char c = Peek();
        if (c == '{') return TryReadObject(depth, out value);
        if (c == '[') return TryReadArray(depth, out value);
        if (c == '"')
        {
            if (TryReadString(out string? str, out SourceSpan span) && str is not null)
            {
                value = new L10nJsonValue(L10nJsonKind.String, span, stringValue: str);
                return true;
            }

            value = null;
            return false;
        }

        if (c == 't' || c == 'f') return TryReadBoolean(out value);
        if (c == 'n') return TryReadNull(out value);
        if (c == '-' || (c >= '0' && c <= '9')) return TryReadNumber(out value);

        _diagnostics.Add(new LocalizationDiagnosticInfo(
            "RAV040",
            _filePath,
            CurrentPointSpan(),
            Path.GetFileName(_filePath),
            $"unexpected character '{c}' in JSON"));
        value = null;
        return false;
    }

    private bool TryReadObject(int depth, out L10nJsonValue? value)
    {
        int startPos = _pos;
        int startLine = _line;
        int startCol = _col;
        _ = Advance(); // '{'

        var props = new List<L10nJsonProperty>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        SkipWhitespace();
        if (!IsEof && Peek() == '}')
        {
            _ = Advance();
            value = new L10nJsonValue(L10nJsonKind.Object, new SourceSpan(startPos, _pos - startPos, startLine, startCol), properties: props);
            return true;
        }

        while (true)
        {
            SkipWhitespace();
            if (IsEof || Peek() != '"')
            {
                _diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV040",
                    _filePath,
                    CurrentPointSpan(),
                    Path.GetFileName(_filePath),
                    "expected JSON property name string"));
                value = null;
                return false;
            }

            if (!TryReadString(out string? propName, out SourceSpan nameSpan) || propName is null)
            {
                value = null;
                return false;
            }

            SkipWhitespace();
            if (IsEof || Peek() != ':')
            {
                _diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV040",
                    _filePath,
                    CurrentPointSpan(),
                    propName,
                    "expected ':' after JSON property name"));
                value = null;
                return false;
            }

            _ = Advance(); // ':'
            if (!TryReadValue(depth + 1, out L10nJsonValue? propVal) || propVal is null)
            {
                value = null;
                return false;
            }

            if (!seen.Add(propName))
            {
                _diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV044",
                    _filePath,
                    nameSpan,
                    propName,
                    $"duplicate JSON key '{propName}' in '{Path.GetFileName(_filePath)}'"));
            }
            else
            {
                props.Add(new L10nJsonProperty(propName, nameSpan, propVal));
            }

            SkipWhitespace();
            if (IsEof)
            {
                _diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV040",
                    _filePath,
                    CurrentPointSpan(),
                    Path.GetFileName(_filePath),
                    "unterminated JSON object; expected ',' or '}'"));
                value = null;
                return false;
            }

            char next = Peek();
            if (next == ',')
            {
                _ = Advance();
                continue;
            }

            if (next == '}')
            {
                _ = Advance();
                value = new L10nJsonValue(L10nJsonKind.Object, new SourceSpan(startPos, _pos - startPos, startLine, startCol), properties: props);
                return true;
            }

            _diagnostics.Add(new LocalizationDiagnosticInfo(
                "RAV040",
                _filePath,
                CurrentPointSpan(),
                Path.GetFileName(_filePath),
                $"expected ',' or '}}' in JSON object, found '{next}'"));
            value = null;
            return false;
        }
    }

    private bool TryReadArray(int depth, out L10nJsonValue? value)
    {
        int startPos = _pos;
        int startLine = _line;
        int startCol = _col;
        _ = Advance(); // '['

        SkipWhitespace();
        if (!IsEof && Peek() == ']')
        {
            _ = Advance();
            value = new L10nJsonValue(L10nJsonKind.Array, new SourceSpan(startPos, _pos - startPos, startLine, startCol));
            return true;
        }

        while (true)
        {
            if (!TryReadValue(depth + 1, out _))
            {
                value = null;
                return false;
            }

            SkipWhitespace();
            if (IsEof)
            {
                _diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV040",
                    _filePath,
                    CurrentPointSpan(),
                    Path.GetFileName(_filePath),
                    "unterminated JSON array"));
                value = null;
                return false;
            }

            char next = Peek();
            if (next == ',')
            {
                _ = Advance();
                continue;
            }

            if (next == ']')
            {
                _ = Advance();
                value = new L10nJsonValue(L10nJsonKind.Array, new SourceSpan(startPos, _pos - startPos, startLine, startCol));
                return true;
            }

            _diagnostics.Add(new LocalizationDiagnosticInfo(
                "RAV040",
                _filePath,
                CurrentPointSpan(),
                Path.GetFileName(_filePath),
                $"expected ',' or ']' in JSON array, found '{next}'"));
            value = null;
            return false;
        }
    }

    private bool TryReadString(out string? result, out SourceSpan span)
    {
        int startPos = _pos;
        int startLine = _line;
        int startCol = _col;
        _ = Advance(); // '"'

        var sb = new StringBuilder(32);
        while (!IsEof)
        {
            char c = Advance();
            if (c == '"')
            {
                result = sb.ToString();
                span = new SourceSpan(startPos, _pos - startPos, startLine, startCol);
                return true;
            }

            if (c < 0x20)
            {
                _diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV040",
                    _filePath,
                    CurrentPointSpan(),
                    Path.GetFileName(_filePath),
                    "unescaped control character inside JSON string"));
                result = null;
                span = new SourceSpan(startPos, _pos - startPos, startLine, startCol);
                return false;
            }

            if (c == '\\')
            {
                if (IsEof)
                {
                    break;
                }

                char esc = Advance();
                switch (esc)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (!TryReadHex4(out int codeUnit))
                        {
                            _diagnostics.Add(new LocalizationDiagnosticInfo(
                                "RAV040",
                                _filePath,
                                CurrentPointSpan(),
                                Path.GetFileName(_filePath),
                                "invalid '\\uXXXX' Unicode escape in JSON string"));
                            result = null;
                            span = new SourceSpan(startPos, _pos - startPos, startLine, startCol);
                            return false;
                        }

                        char ch = (char)codeUnit;
                        if (char.IsHighSurrogate(ch))
                        {
                            if (_pos + 5 < _src.Length && _src[_pos] == '\\' && _src[_pos + 1] == 'u')
                            {
                                _ = Advance(); // '\'
                                _ = Advance(); // 'u'
                                if (!TryReadHex4(out int lowUnit) || !char.IsLowSurrogate((char)lowUnit))
                                {
                                    _diagnostics.Add(new LocalizationDiagnosticInfo(
                                        "RAV040",
                                        _filePath,
                                        CurrentPointSpan(),
                                        Path.GetFileName(_filePath),
                                        "invalid UTF-16 low surrogate in '\\uXXXX\\uYYYY' escape"));
                                    result = null;
                                    span = new SourceSpan(startPos, _pos - startPos, startLine, startCol);
                                    return false;
                                }

                                sb.Append(ch);
                                sb.Append((char)lowUnit);
                            }
                            else
                            {
                                _diagnostics.Add(new LocalizationDiagnosticInfo(
                                    "RAV040",
                                    _filePath,
                                    CurrentPointSpan(),
                                    Path.GetFileName(_filePath),
                                    "unpaired UTF-16 high surrogate '\\uXXXX' escape"));
                                result = null;
                                span = new SourceSpan(startPos, _pos - startPos, startLine, startCol);
                                return false;
                            }
                        }
                        else if (char.IsLowSurrogate(ch))
                        {
                            _diagnostics.Add(new LocalizationDiagnosticInfo(
                                "RAV040",
                                _filePath,
                                CurrentPointSpan(),
                                Path.GetFileName(_filePath),
                                "unpaired UTF-16 low surrogate '\\uXXXX' escape"));
                            result = null;
                            span = new SourceSpan(startPos, _pos - startPos, startLine, startCol);
                            return false;
                        }
                        else
                        {
                            sb.Append(ch);
                        }

                        break;

                    default:
                        _diagnostics.Add(new LocalizationDiagnosticInfo(
                            "RAV040",
                            _filePath,
                            CurrentPointSpan(),
                            Path.GetFileName(_filePath),
                            $"invalid JSON escape sequence '\\{esc}'"));
                        result = null;
                        span = new SourceSpan(startPos, _pos - startPos, startLine, startCol);
                        return false;
                }
            }
            else
            {
                sb.Append(c);
            }
        }

        _diagnostics.Add(new LocalizationDiagnosticInfo(
            "RAV040",
            _filePath,
            new SourceSpan(startPos, _pos - startPos, startLine, startCol),
            Path.GetFileName(_filePath),
            "unterminated JSON string literal"));
        result = null;
        span = new SourceSpan(startPos, _pos - startPos, startLine, startCol);
        return false;
    }

    private bool TryReadHex4(out int value)
    {
        value = 0;
        for (int i = 0; i < 4; i++)
        {
            if (IsEof)
            {
                return false;
            }

            char c = Advance();
            int digit = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'a' and <= 'f' => 10 + (c - 'a'),
                >= 'A' and <= 'F' => 10 + (c - 'A'),
                _ => -1,
            };
            if (digit < 0)
            {
                return false;
            }

            value = (value << 4) | digit;
        }

        return true;
    }

    private bool TryReadBoolean(out L10nJsonValue? value)
    {
        int startPos = _pos;
        int startLine = _line;
        int startCol = _col;
        if (TryConsumeLiteral("true"))
        {
            value = new L10nJsonValue(L10nJsonKind.Boolean, new SourceSpan(startPos, _pos - startPos, startLine, startCol), "true");
            return true;
        }

        if (TryConsumeLiteral("false"))
        {
            value = new L10nJsonValue(L10nJsonKind.Boolean, new SourceSpan(startPos, _pos - startPos, startLine, startCol), "false");
            return true;
        }

        _diagnostics.Add(new LocalizationDiagnosticInfo(
            "RAV040",
            _filePath,
            CurrentPointSpan(),
            Path.GetFileName(_filePath),
            "invalid boolean literal in JSON"));
        value = null;
        return false;
    }

    private bool TryReadNull(out L10nJsonValue? value)
    {
        int startPos = _pos;
        int startLine = _line;
        int startCol = _col;
        if (TryConsumeLiteral("null"))
        {
            value = new L10nJsonValue(L10nJsonKind.Null, new SourceSpan(startPos, _pos - startPos, startLine, startCol));
            return true;
        }

        _diagnostics.Add(new LocalizationDiagnosticInfo(
            "RAV040",
            _filePath,
            CurrentPointSpan(),
            Path.GetFileName(_filePath),
            "invalid null literal in JSON"));
        value = null;
        return false;
    }

    private bool TryReadNumber(out L10nJsonValue? value)
    {
        int startPos = _pos;
        int startLine = _line;
        int startCol = _col;

        if (!IsEof && Peek() == '-')
        {
            _ = Advance();
        }

        if (IsEof || Peek() < '0' || Peek() > '9')
        {
            _diagnostics.Add(new LocalizationDiagnosticInfo(
                "RAV040",
                _filePath,
                new SourceSpan(startPos, _pos - startPos, startLine, startCol),
                Path.GetFileName(_filePath),
                "malformed JSON number"));
            value = null;
            return false;
        }

        if (Peek() == '0')
        {
            _ = Advance();
        }
        else
        {
            while (!IsEof && Peek() >= '0' && Peek() <= '9')
            {
                _ = Advance();
            }
        }

        if (!IsEof && Peek() == '.')
        {
            _ = Advance();
            if (IsEof || Peek() < '0' || Peek() > '9')
            {
                _diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV040",
                    _filePath,
                    CurrentPointSpan(),
                    Path.GetFileName(_filePath),
                    "malformed fractional JSON number"));
                value = null;
                return false;
            }

            while (!IsEof && Peek() >= '0' && Peek() <= '9')
            {
                _ = Advance();
            }
        }

        if (!IsEof && (Peek() == 'e' || Peek() == 'E'))
        {
            _ = Advance();
            if (!IsEof && (Peek() == '+' || Peek() == '-'))
            {
                _ = Advance();
            }

            if (IsEof || Peek() < '0' || Peek() > '9')
            {
                _diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV040",
                    _filePath,
                    CurrentPointSpan(),
                    Path.GetFileName(_filePath),
                    "malformed JSON number exponent"));
                value = null;
                return false;
            }

            while (!IsEof && Peek() >= '0' && Peek() <= '9')
            {
                _ = Advance();
            }
        }

        string raw = _src.Substring(startPos, _pos - startPos);
        _ = raw.ToString(CultureInfo.InvariantCulture);
        value = new L10nJsonValue(L10nJsonKind.Number, new SourceSpan(startPos, _pos - startPos, startLine, startCol), raw);
        return true;
    }

    private bool TryConsumeLiteral(string literal)
    {
        if (_pos + literal.Length > _src.Length)
        {
            return false;
        }

        for (int i = 0; i < literal.Length; i++)
        {
            if (_src[_pos + i] != literal[i])
            {
                return false;
            }
        }

        for (int i = 0; i < literal.Length; i++)
        {
            _ = Advance();
        }

        return true;
    }
}
