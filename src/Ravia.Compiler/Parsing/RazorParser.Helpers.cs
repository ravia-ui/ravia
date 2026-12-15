using System.Text;

namespace Ravia.Compiler.Parsing;

internal sealed partial class RazorParser
{
    private static readonly Dictionary<string, string> HtmlReplacements = new(StringComparer.OrdinalIgnoreCase)
    {
        ["div"] = "<Box>, <Row>, or <Col>",
        ["section"] = "<Col> or <Box>",
        ["main"] = "<Col>",
        ["header"] = "<Row>",
        ["footer"] = "<Row>",
        ["nav"] = "<Row> or <Col>",
        ["span"] = "<Text> or <Span> (inside <RichText>)",
        ["p"] = "<Text>",
        ["label"] = "<Text>",
        ["h1"] = "<Text>",
        ["h2"] = "<Text>",
        ["h3"] = "<Text>",
        ["h4"] = "<Text>",
        ["h5"] = "<Text>",
        ["h6"] = "<Text>",
        ["button"] = "<Button>",
        ["a"] = "<Button>",
        ["input"] = "<TextInput>",
        ["textarea"] = "<TextInput>",
        ["img"] = "<Image>",
        ["video"] = "<Video> (from Ravia.Video) or <VideoSurface>",
        ["table"] = "<Col> / <Row>",
        ["ul"] = "<Col>",
        ["ol"] = "<Col>",
        ["li"] = "<Row> or <Box>",
    };

    private static readonly Dictionary<string, string> ReservedPrimitives = new(StringComparer.Ordinal);

    private static void NormalizeNodeList(List<RazorNode> children, bool preserveBoundaryWhitespace = false, bool preserveLineBreaks = false)
    {
        var normalized = new List<RazorNode>(children.Count);
        var run = new List<RazorNode>();

        for (int i = 0; i < children.Count; i++)
        {
            RazorNode node = children[i];
            if (node is RazorTextNode or RazorExpressionNode or RazorLineBreakNode)
            {
                run.Add(node);
            }
            else
            {
                FlushInlineRun(run, normalized, preserveBoundaryWhitespace, preserveLineBreaks);
                normalized.Add(node);
            }
        }

        FlushInlineRun(run, normalized, preserveBoundaryWhitespace, preserveLineBreaks);

        children.Clear();
        children.AddRange(normalized);
    }

    private static void FlushInlineRun(List<RazorNode> run, List<RazorNode> output, bool preserveBoundaryWhitespace = false, bool preserveLineBreaks = false)
    {
        if (run.Count == 0)
        {
            return;
        }

        // Coalesce adjacent RazorTextNodes (e.g., separated by @* comments *@ or @@) before whitespace normalization.
        for (int i = 0; i < run.Count - 1; i++)
        {
            if (run[i] is RazorTextNode first && run[i + 1] is RazorTextNode second)
            {
                run[i] = first with { Text = first.Text + second.Text };
                run.RemoveAt(i + 1);
                i--;
            }
        }

        bool hasTextOrExpr = false;
        int lineBreakCount = 0;
        SourceSpan firstLineBreakSpan = default;
        SourceSpan firstTextSpan = default;
        bool hasAnyTextNode = false;
        for (int i = 0; i < run.Count; i++)
        {
            if (run[i] is RazorExpressionNode)
            {
                hasTextOrExpr = true;
            }
            else if (run[i] is RazorTextNode t)
            {
                if (!hasAnyTextNode)
                {
                    firstTextSpan = t.Span;
                    hasAnyTextNode = true;
                }

                if (!string.IsNullOrWhiteSpace(t.Text))
                {
                    hasTextOrExpr = true;
                }
            }
            else if (run[i] is RazorLineBreakNode lb)
            {
                if (lineBreakCount == 0)
                {
                    firstLineBreakSpan = lb.Span;
                }

                lineBreakCount++;
            }
        }

        if (!hasTextOrExpr && lineBreakCount == 0)
        {
            if (preserveBoundaryWhitespace && hasAnyTextNode)
            {
                output.Add(new RazorTextNode(" ", firstTextSpan));
            }

            run.Clear();
            return;
        }

        // Standalone <Br /> / <br /> run between block elements: 1 break = 1 line height (" "), N breaks = N line heights.
        // Inside inline <RichText>/<Span>, preserve explicit RazorLineBreakNode instances so both native and web emit real breaks.
        if (!hasTextOrExpr)
        {
            if (preserveLineBreaks)
            {
                for (int i = 0; i < run.Count; i++)
                {
                    if (run[i] is RazorLineBreakNode lb)
                    {
                        output.Add(lb);
                    }
                }

                run.Clear();
                return;
            }

            string spacer = lineBreakCount == 1 ? " " : new string('\n', lineBreakCount - 1);
            output.Add(new RazorTextNode(spacer, firstLineBreakSpan));
            run.Clear();
            return;
        }

        var normalizedRun = new List<RazorNode>(run.Count);
        for (int i = 0; i < run.Count; i++)
        {
            if (run[i] is RazorTextNode textNode)
            {
                bool trimStart = (!preserveBoundaryWhitespace && i == 0) || (i > 0 && run[i - 1] is RazorLineBreakNode);
                bool trimEnd = (!preserveBoundaryWhitespace && i == run.Count - 1) || (i < run.Count - 1 && run[i + 1] is RazorLineBreakNode);
                string collapsed = RazorLexer.NormalizeTextWhitespace(textNode.Text, trimStart: trimStart, trimEnd: trimEnd);
                if (collapsed.Length > 0)
                {
                    normalizedRun.Add(textNode with { Text = collapsed });
                }
            }
            else if (run[i] is RazorLineBreakNode lb)
            {
                normalizedRun.Add(new RazorTextNode("\n", lb.Span));
            }
            else
            {
                normalizedRun.Add(run[i]);
            }
        }

        // Coalesce adjacent text/newline pieces into minimal static literals or interpolated segments.
        for (int i = 0; i < normalizedRun.Count; i++)
        {
            if (output.Count > 0 &&
                output[output.Count - 1] is RazorTextNode prev &&
                normalizedRun[i] is RazorTextNode curr)
            {
                output[output.Count - 1] = prev with { Text = prev.Text + curr.Text };
            }
            else
            {
                output.Add(normalizedRun[i]);
            }
        }

        run.Clear();
    }

    private static string StripLeadingAtExpression(string raw)
    {
        string trimmed = RazorLexer.TrimCSharpExpression(raw);
        bool hadLeadingAt = trimmed.StartsWith("@", StringComparison.Ordinal);
        if (hadLeadingAt)
        {
            trimmed = RazorLexer.TrimCSharpExpression(trimmed.Substring(1));
        }

        if (hadLeadingAt && trimmed.Length >= 2 && trimmed[0] == '(' && trimmed[trimmed.Length - 1] == ')')
        {
            var scanner = new RazorLexer(trimmed);
            if (scanner.TryReadBalancedCSharp('(', ')', out string inner, out _))
            {
                scanner.SkipWhitespace();
                if (scanner.IsEnd && !ContainsTopLevelComma(inner))
                {
                    return RazorLexer.TrimCSharpExpression(inner);
                }
            }
        }

        return trimmed;
    }

    private static bool ContainsTopLevelComma(string expr)
    {
        var scanner = new RazorLexer(expr);
        int depth = 0;
        while (!scanner.IsEnd)
        {
            if (scanner.TrySkipCSharpStringOrComment())
            {
                continue;
            }

            char c = scanner.Peek();
            if (c == '(' || c == '[' || c == '{')
            {
                depth++;
            }
            else if (c == ')' || c == ']' || c == '}')
            {
                if (depth > 0)
                {
                    depth--;
                }
            }
            else if (depth == 0 && c == ',')
            {
                return true;
            }

            scanner.Advance();
        }

        return false;
    }

    private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static string SanitizeComponentName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "RaviaComponentView";
        }

        var sb = new StringBuilder(name.Length);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                if (sb.Length == 0 && char.IsDigit(c))
                {
                    sb.Append('_');
                }

                sb.Append(c);
            }
            else
            {
                sb.Append('_');
            }
        }

        return sb.Length == 0 ? "RaviaComponentView" : sb.ToString();
    }

    private static string ComputeDefaultNamespace(string filePath, string? rootNamespace, string? projectDir)
    {
        string baseNs = string.IsNullOrWhiteSpace(rootNamespace) ? "Ravia.Generated" : rootNamespace!.Trim();
        if (string.IsNullOrWhiteSpace(projectDir))
        {
            return baseNs;
        }

        string relDir = GetRelativeDirectory(filePath, projectDir!);
        if (relDir.Length == 0)
        {
            return baseNs;
        }

        string[] parts = relDir.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder(baseNs);
        for (int i = 0; i < parts.Length; i++)
        {
            string segment = SanitizeComponentName(parts[i]);
            if (segment.Length > 0)
            {
                sb.Append('.').Append(segment);
            }
        }

        return sb.ToString();
    }

    private static string ComputeHintName(string filePath, string? projectDir)
    {
        string normalizedPath = filePath.Replace('\\', '/');
        string relPath = normalizedPath;
        if (!string.IsNullOrWhiteSpace(projectDir))
        {
            string normalizedDir = projectDir!.Replace('\\', '/');
            if (!normalizedDir.EndsWith("/", StringComparison.Ordinal))
            {
                normalizedDir += "/";
            }

            if (normalizedPath.StartsWith(normalizedDir, StringComparison.OrdinalIgnoreCase))
            {
                relPath = normalizedPath.Substring(normalizedDir.Length);
            }
        }

        var sb = new StringBuilder(relPath.Length + 16);
        bool replacedAny = false;
        for (int i = 0; i < relPath.Length; i++)
        {
            char c = relPath[i];
            if (char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '-')
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('_');
                replacedAny = true;
            }
        }

        string hint = sb.ToString();
        string suffix = ".ravia.g.cs";
        if (hint.EndsWith(".ravia", StringComparison.OrdinalIgnoreCase))
        {
            hint = hint.Substring(0, hint.Length - ".ravia".Length);
        }
        else if (hint.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
        {
            hint = hint.Substring(0, hint.Length - ".razor".Length);
            suffix = ".razor.ravia.g.cs";
        }

        // Never emit a ".razor.g.cs" (or ".cshtml.g.cs" / ".g.i.cs") suffix: Roslyn's
        // Edit-and-Continue analyzer hardcodes IsRazorDesignTimeOnlyDocument() on those suffixes,
        // causing ENC0080 (Contract.ThrowIfFalse(SupportsEditAndContinue)) in Rider and dotnet watch.
        if (replacedAny)
        {
            uint hash = ComputeFnv1a32(relPath);
            return hint + "_" + hash.ToString("x8", System.Globalization.CultureInfo.InvariantCulture) + suffix;
        }

        return hint + suffix;
    }

    private static uint ComputeFnv1a32(string text)
    {
        unchecked
        {
            uint h = 2166136261u;
            for (int i = 0; i < text.Length; i++)
            {
                h ^= text[i];
                h *= 16777619u;
            }

            return h;
        }
    }

    private static string GetRelativeDirectory(string filePath, string projectDir)
    {
        string normFile = filePath.Replace('\\', '/');
        string normDir = projectDir.Replace('\\', '/');
        if (!normDir.EndsWith("/", StringComparison.Ordinal))
        {
            normDir += "/";
        }

        if (!normFile.StartsWith(normDir, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        string rel = normFile.Substring(normDir.Length);
        int lastSlash = rel.LastIndexOf('/');
        return lastSlash > 0 ? rel.Substring(0, lastSlash) : string.Empty;
    }

    private void AddDiag(string id, SourceSpan span, string arg0, string? arg1 = null) =>
        _diagnostics.Add(new RazorDiagnosticInfo(id, span, arg0, arg1));

    private static string StripDirectiveComments(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        int i = 0;
        while (i < raw.Length)
        {
            if (raw[i] == '/' && i + 1 < raw.Length && raw[i + 1] == '/')
            {
                break;
            }

            if (raw[i] == '/' && i + 1 < raw.Length && raw[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < raw.Length && !(raw[i] == '*' && raw[i + 1] == '/'))
                {
                    i++;
                }

                i = i + 1 < raw.Length ? i + 2 : raw.Length;
                continue;
            }

            if (raw[i] == '@' && i + 1 < raw.Length && raw[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < raw.Length && !(raw[i] == '*' && raw[i + 1] == '@'))
                {
                    i++;
                }

                i = i + 1 < raw.Length ? i + 2 : raw.Length;
                continue;
            }

            sb.Append(raw[i++]);
        }

        return sb.ToString().Trim().TrimEnd(';').Trim();
    }

    private void SkipWhitespaceAndRazorComments()
    {
        while (!_lexer.IsEnd)
        {
            _lexer.SkipWhitespace();
            if (_lexer.StartsWith("@*"))
            {
                int cStart = _lexer.Position;
                int cLine = _lexer.Line;
                int cCol = _lexer.Column;
                if (!_lexer.SkipRazorComment())
                {
                    AddDiag("RAV003", _lexer.CreateSpan(cStart, cLine, cCol), "Unterminated Razor comment '@* ... *@'.");
                }

                continue;
            }

            break;
        }
    }

    private void SkipSwitchTrivia()
    {
        while (!_lexer.IsEnd)
        {
            SkipWhitespaceAndRazorComments();
            if ((_lexer.Peek() == '/' && (_lexer.Peek(1) == '/' || _lexer.Peek(1) == '*')) &&
                _lexer.TrySkipCSharpStringOrComment())
            {
                continue;
            }

            break;
        }
    }

    private string ProcessLiteralAttributeValue(string rawValue, string attrName, string tagName, SourceSpan attrSpan)
    {
        if (rawValue.IndexOf('@') < 0)
        {
            return rawValue;
        }

        var sb = new StringBuilder(rawValue.Length);
        bool reportedInlineExpr = false;
        int i = 0;
        while (i < rawValue.Length)
        {
            if (rawValue[i] == '@' && i + 1 < rawValue.Length && rawValue[i + 1] == '@')
            {
                sb.Append('@');
                i += 2;
                continue;
            }

            if (rawValue[i] == '@' && i + 1 < rawValue.Length && rawValue[i + 1] == '(')
            {
                var exprLexer = new RazorLexer(rawValue.Substring(i + 1));
                if (exprLexer.TryReadBalancedCSharp('(', ')', out string innerExpr, out _))
                {
                    CheckForbiddenJsInterop(innerExpr, attrSpan);
                    if (!reportedInlineExpr)
                    {
                        reportedInlineExpr = true;
                        AddDiag(
                            "RAV004",
                            attrSpan,
                            $"Inline Razor expression inside attribute '{attrName}' on '<{tagName}>' is not supported; use '{attrName}=\"@($\"...\")\"' or escape literal '@' as '@@'.");
                    }

                    sb.Append(rawValue, i, 1 + exprLexer.Position);
                    i += 1 + exprLexer.Position;
                    continue;
                }
            }

            if (rawValue[i] == '@' &&
                i + 1 < rawValue.Length &&
                (char.IsLetter(rawValue[i + 1]) || rawValue[i + 1] == '_') &&
                (i == 0 || !char.IsLetterOrDigit(rawValue[i - 1])))
            {
                int identEnd = i + 1;
                while (identEnd < rawValue.Length && (IsIdentifierPart(rawValue[identEnd]) || rawValue[identEnd] == '.'))
                {
                    identEnd++;
                }

                CheckForbiddenJsInterop(rawValue.Substring(i + 1, identEnd - (i + 1)), attrSpan);
                if (!reportedInlineExpr)
                {
                    reportedInlineExpr = true;
                    AddDiag(
                        "RAV004",
                        attrSpan,
                        $"Inline Razor expression inside attribute '{attrName}' on '<{tagName}>' is not supported; use '{attrName}=\"@($\"...\")\"' or escape literal '@' as '@@'.");
                }

                sb.Append(rawValue, i, identEnd - i);
                i = identEnd;
                continue;
            }

            sb.Append(rawValue[i++]);
        }

        return sb.ToString();
    }

    private string ReadSwitchLabel(int secStart, int secLine, int secCol)
    {
        int labelStart = _lexer.Position;
        int depth = 0;
        bool inWhenGuard = false;
        bool inIsPattern = false;
        bool afterTypeKeyword = false;
        int typeAngleDepth = 0;
        int typeParenStartDepth = -1;
        int typeBracketStartDepth = -1;
        bool prevWasIdent = false;
        bool prevWasWs = true;
        int ternaryDepth = 0;
        bool foundColon = false;

        while (!_lexer.IsEnd)
        {
            if (_lexer.TrySkipCSharpStringOrComment())
            {
                prevWasIdent = false;
                prevWasWs = false;
                if (typeAngleDepth == 0)
                {
                    afterTypeKeyword = false;
                }

                continue;
            }

            char c = _lexer.Peek();
            if (depth == 0 && !prevWasIdent && (char.IsLetter(c) || c == '_'))
            {
                string ident = _lexer.ReadCSharpIdentifier();
                if (!inWhenGuard && string.Equals(ident, "when", StringComparison.Ordinal))
                {
                    inWhenGuard = true;
                    inIsPattern = false;
                    afterTypeKeyword = false;
                    typeAngleDepth = 0;
                    typeParenStartDepth = -1;
                    typeBracketStartDepth = -1;
                }
                else if (inWhenGuard)
                {
                    if (string.Equals(ident, "is", StringComparison.Ordinal))
                    {
                        inIsPattern = true;
                        afterTypeKeyword = true;
                        typeAngleDepth = 0;
                        typeParenStartDepth = -1;
                        typeBracketStartDepth = -1;
                    }
                    else if (string.Equals(ident, "as", StringComparison.Ordinal))
                    {
                        inIsPattern = false;
                        afterTypeKeyword = true;
                        typeAngleDepth = 0;
                        typeParenStartDepth = -1;
                        typeBracketStartDepth = -1;
                    }
                    else if (inIsPattern &&
                             (string.Equals(ident, "or", StringComparison.Ordinal) ||
                              string.Equals(ident, "and", StringComparison.Ordinal) ||
                              string.Equals(ident, "not", StringComparison.Ordinal)))
                    {
                        afterTypeKeyword = true;
                    }
                    else if (!afterTypeKeyword && typeAngleDepth == 0)
                    {
                        afterTypeKeyword = false;
                    }
                }

                prevWasIdent = true;
                prevWasWs = false;
                continue;
            }

            if (c == '(' || c == '[' || c == '{')
            {
                if (c == '(' && depth == 0 && afterTypeKeyword && typeParenStartDepth < 0)
                {
                    typeParenStartDepth = 0;
                }
                else if (c == '[' && depth == 0 && afterTypeKeyword && typeBracketStartDepth < 0)
                {
                    typeBracketStartDepth = 0;
                }

                depth++;
                _lexer.Advance();
                prevWasIdent = false;
                prevWasWs = false;
                if (typeAngleDepth == 0 && typeParenStartDepth < 0 && typeBracketStartDepth < 0)
                {
                    afterTypeKeyword = false;
                }

                continue;
            }

            if (c == ')' || c == ']' || c == '}')
            {
                if (depth > 0)
                {
                    depth--;
                    _lexer.Advance();
                    prevWasIdent = false;
                    prevWasWs = false;
                    if (c == ')' && typeParenStartDepth == depth)
                    {
                        typeParenStartDepth = -1;
                        afterTypeKeyword = true;
                    }
                    else if (c == ']' && typeBracketStartDepth == depth)
                    {
                        typeBracketStartDepth = -1;
                        afterTypeKeyword = true;
                    }
                    else if (typeAngleDepth == 0 && typeParenStartDepth < 0 && typeBracketStartDepth < 0)
                    {
                        afterTypeKeyword = false;
                    }

                    continue;
                }

                if (c == '}')
                {
                    break;
                }

                _lexer.Advance();
                prevWasIdent = false;
                prevWasWs = false;
                afterTypeKeyword = false;
                continue;
            }

            if (depth == 0 && afterTypeKeyword && c == '<')
            {
                typeAngleDepth++;
                _lexer.Advance();
                prevWasIdent = false;
                prevWasWs = false;
                continue;
            }

            if (depth == 0 && typeAngleDepth > 0 && c == '>')
            {
                typeAngleDepth--;
                _lexer.Advance();
                prevWasIdent = false;
                prevWasWs = false;
                continue;
            }

            if (c == ':' && _lexer.Peek(1) == ':')
            {
                // Skip alias qualifier '::' (e.g., case global::Ravia.UiEventKind.Click:)
                _lexer.Advance();
                _lexer.Advance();
                prevWasIdent = false;
                prevWasWs = false;
                continue;
            }

            if (depth == 0 && inWhenGuard && c == '?')
            {
                char next = _lexer.Peek(1);
                if (next == '?' || next == '.' || next == '[')
                {
                    _lexer.Advance();
                    _lexer.Advance();
                    if (next == '[')
                    {
                        depth++;
                    }

                    afterTypeKeyword = false;
                    typeAngleDepth = 0;
                }
                else if ((afterTypeKeyword && !prevWasWs) || (!prevWasWs && IsFollowedByGenericCloseOrComma()))
                {
                    // Nullable type suffix (e.g., `when o as int?`, `List<int?>`, `EqualityComparer<int?>.Default`)
                    _lexer.Advance();
                    if (typeAngleDepth == 0)
                    {
                        afterTypeKeyword = false;
                    }
                }
                else
                {
                    ternaryDepth++;
                    _lexer.Advance();
                    afterTypeKeyword = false;
                    inIsPattern = false;
                }

                prevWasIdent = false;
                prevWasWs = false;
                continue;
            }

            if (depth == 0 && c == ':')
            {
                if (ternaryDepth > 0)
                {
                    ternaryDepth--;
                    _lexer.Advance();
                    prevWasIdent = false;
                    prevWasWs = false;
                    afterTypeKeyword = false;
                    typeAngleDepth = 0;
                    continue;
                }

                _lexer.Advance();
                foundColon = true;
                break;
            }

            if (depth == 0 && (c == ';' || (c == '<' && _lexer.Peek(1) == '/')))
            {
                break;
            }

            if (c != '.' && c != ',' && !char.IsWhiteSpace(c) && typeAngleDepth == 0 && typeParenStartDepth < 0 && typeBracketStartDepth < 0)
            {
                afterTypeKeyword = false;
                if (c == '&' || c == '|' || c == '=' || c == '!' || c == '<' || c == '>' || c == '+' || c == '-' || c == '*' || c == '/')
                {
                    inIsPattern = false;
                }
            }

            prevWasWs = char.IsWhiteSpace(c);
            prevWasIdent = IsIdentifierPart(c);
            _lexer.Advance();
        }

        if (!foundColon)
        {
            AddDiag("RAV003", _lexer.CreateSpan(secStart, secLine, secCol), "Missing ':' in '@switch' case/default label.");
        }

        return _lexer.Slice(labelStart, _lexer.Position - labelStart).Trim();
    }

    private bool IsFollowedByGenericCloseOrComma()
    {
        int offset = 1;
        while (true)
        {
            char next = _lexer.Peek(offset);
            if (next == '\0')
            {
                return false;
            }

            if (char.IsWhiteSpace(next))
            {
                offset++;
                continue;
            }

            return next == '>' || next == ',';
        }
    }

    private void TryConsumeMatchingLineBreakCloseTag(string openTagName)
    {
        int offset = 0;
        while (true)
        {
            char c = _lexer.Peek(offset);
            if (c == '\0')
            {
                return;
            }

            if (char.IsWhiteSpace(c))
            {
                offset++;
                continue;
            }

            if (c == '@' && _lexer.Peek(offset + 1) == '*')
            {
                offset += 2;
                while (true)
                {
                    char cc = _lexer.Peek(offset);
                    if (cc == '\0')
                    {
                        return;
                    }

                    if (cc == '*' && _lexer.Peek(offset + 1) == '@')
                    {
                        offset += 2;
                        break;
                    }

                    offset++;
                }

                continue;
            }

            break;
        }

        if (_lexer.Peek(offset) != '<' || _lexer.Peek(offset + 1) != '/')
        {
            return;
        }

        offset += 2;
        while (char.IsWhiteSpace(_lexer.Peek(offset)))
        {
            offset++;
        }

        for (int i = 0; i < openTagName.Length; i++)
        {
            if (_lexer.Peek(offset + i) != openTagName[i])
            {
                return;
            }
        }

        offset += openTagName.Length;
        while (char.IsWhiteSpace(_lexer.Peek(offset)))
        {
            offset++;
        }

        if (_lexer.Peek(offset) != '>')
        {
            return;
        }

        int targetPos = _lexer.Position + offset + 1;
        while (_lexer.Position < targetPos)
        {
            _lexer.Advance();
        }
    }
}
