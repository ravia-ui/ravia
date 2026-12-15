using System.Text;

namespace Ravia.Compiler.Parsing;

/// <summary>
/// Recursive-descent parser turning portable Ravia <c>.razor</c> files into a value-equatable
/// <see cref="RazorDocumentModel"/> with exact source-mapped diagnostics.
/// </summary>
internal sealed partial class RazorParser
{
    private readonly RazorLexer _lexer;
    private readonly List<RazorDiagnosticInfo> _diagnostics = new();
    private readonly List<string> _usings = new();
    private readonly List<RazorImplementsDirective> _implements = new();
    private readonly List<RazorCodeBlock> _codeBlocks = new();
    private string? _explicitNamespace;

    private RazorParser(string source)
    {
        _lexer = new RazorLexer(source);
    }

    public static RazorDocumentModel Parse(
        string filePath,
        string source,
        string? rootNamespace,
        string? projectDir)
    {
        var parser = new RazorParser(source);
        bool isImports = IsImportsFilePath(filePath);
        var rootNodes = parser.ParseNodes(stopOnCloseBrace: false, parentTag: null);
        if (isImports)
        {
            parser.ValidateImportsFileOnly(rootNodes);
        }

        string componentName = SanitizeComponentName(Path.GetFileNameWithoutExtension(filePath));
        string ns = parser._explicitNamespace ?? ComputeDefaultNamespace(filePath, rootNamespace, projectDir);
        string hintName = ComputeHintName(filePath, projectDir);

        return new RazorDocumentModel(
            filePath,
            hintName,
            componentName,
            ns,
            EquatableArray<string>.FromList(parser._usings),
            EquatableArray<RazorNode>.FromList(rootNodes),
            EquatableArray<RazorCodeBlock>.FromList(parser._codeBlocks),
            EquatableArray<RazorDiagnosticInfo>.FromList(parser._diagnostics),
            EquatableArray<RazorImplementsDirective>.FromList(parser._implements),
            EquatableArray<RazorAttributeDirective>.FromList(parser._attributes),
            EquatableArray<RazorInjectDirective>.FromList(parser._injects),
            isImports,
            EquatableArray<RazorTypeParamDirective>.FromList(parser._typeParams),
            parser._inherits,
            EquatableArray<RazorPageDirective>.FromList(parser._pages));
    }

    private List<RazorNode> ParseNodes(bool stopOnCloseBrace, string? parentTag)
    {
        var nodes = new List<RazorNode>();

        while (!_lexer.IsEnd)
        {
            if (_lexer.StartsWith("@*"))
            {
                int start = _lexer.Position;
                int line = _lexer.Line;
                int col = _lexer.Column;
                if (!_lexer.SkipRazorComment())
                {
                    AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Unterminated Razor comment '@* ... *@'.");
                }

                continue;
            }

            if (stopOnCloseBrace && _lexer.Peek() == '}')
            {
                break;
            }

            if (parentTag is not null && _lexer.StartsWith("</"))
            {
                break;
            }

            if (_lexer.Peek() == '<')
            {
                if (_lexer.StartsWith("</"))
                {
                    int start = _lexer.Position;
                    int line = _lexer.Line;
                    int col = _lexer.Column;
                    _ = ReadClosingTagName();
                    AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Unexpected closing tag without a matching opening tag.");
                    continue;
                }

                RazorNode? element = ParseElement();
                if (element is not null)
                {
                    nodes.Add(element);
                }

                continue;
            }

            if (_lexer.Peek() == '@')
            {
                if (_lexer.Peek(1) == '@')
                {
                    int start = _lexer.Position;
                    int line = _lexer.Line;
                    int col = _lexer.Column;
                    _lexer.Advance();
                    _lexer.Advance();
                    nodes.Add(new RazorTextNode("@", _lexer.CreateSpan(start, line, col)));
                    continue;
                }

                if (ParseAtConstruct(nodes, parentTag))
                {
                    continue;
                }
            }

            ParseTextRun(nodes, stopOnCloseBrace);
        }

        if (nodes.Count > 0)
        {
            bool preserveBoundaryWhitespace = string.Equals(parentTag, "Span", StringComparison.Ordinal);
            bool preserveLineBreaks = preserveBoundaryWhitespace || string.Equals(parentTag, "RichText", StringComparison.Ordinal);
            NormalizeNodeList(nodes, preserveBoundaryWhitespace, preserveLineBreaks);
        }

        return nodes;
    }

    private bool ParseAtConstruct(List<RazorNode> nodes, string? parentTag)
    {
        int start = _lexer.Position;
        int line = _lexer.Line;
        int col = _lexer.Column;
        _lexer.Advance(); // consume '@'

        if (_lexer.Peek() == '(')
        {
            int openPos = _lexer.Position;
            int openLine = _lexer.Line;
            int openCol = _lexer.Column;
            if (!_lexer.TryReadBalancedCSharp('(', ')', out string inner, out _))
            {
                AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Unterminated '@(...)' expression.");
                return true;
            }

            string trimmed = RazorLexer.TrimCSharpExpression(inner);
            if (trimmed.Length == 0)
            {
                AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Empty '@()' expression.");
                return true;
            }

            if (RazorLexer.ContainsForbiddenJsInterop(trimmed, out string jsToken, out _, out _))
            {
                AddDiag("RAV002", _lexer.CreateSpan(start, line, col), jsToken);
            }

            bool isInterpolated = RazorLexer.IsStandaloneInterpolatedString(trimmed);
            SourceSpan exprSpan = ComputeTrimmedInnerSpan(openPos, openLine, openCol, inner, trimmed);
            nodes.Add(new RazorExpressionNode(trimmed, isInterpolated, _lexer.CreateSpan(start, line, col), exprSpan));
            return true;
        }

        string keyword = _lexer.ReadCSharpIdentifier();
        if (keyword.Length == 0)
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Expected directive, control-flow keyword, or C# expression after '@'.");
            return true;
        }

        switch (keyword)
        {
            case "namespace":
                ParseNamespaceDirective(start, line, col);
                return true;
            case "using":
                ParseUsingDirective(start, line, col);
                return true;
            case "implements":
                ParseImplementsDirective(start, line, col);
                return true;
            case "attribute":
                ParseAttributeDirective(start, line, col);
                return true;
            case "inject":
                ParseInjectDirective(start, line, col);
                return true;
            case "typeparam":
                ParseTypeParamDirective(start, line, col);
                return true;
            case "inherits":
                ParseInheritsDirective(start, line, col);
                return true;
            case "page":
                ParsePageDirective(start, line, col);
                return true;
            case "code":
                ParseCodeBlock(start, line, col);
                return true;
            case "if":
                nodes.Add(ParseIfStatement(start, line, col, parentTag));
                return true;
            case "foreach":
                nodes.Add(ParseLoopStatement(isForEach: true, start, line, col, parentTag));
                return true;
            case "for":
                nodes.Add(ParseLoopStatement(isForEach: false, start, line, col, parentTag));
                return true;
            case "switch":
                nodes.Add(ParseSwitchStatement(start, line, col, parentTag));
                return true;
            default:
                {
                    // Continue reading implicit member/indexer/call chain after the initial identifier.
                    var exprBuilder = new StringBuilder(keyword);
                    while (!_lexer.IsEnd)
                    {
                        char c = _lexer.Peek();
                        if (c == '.' && (char.IsLetter(_lexer.Peek(1)) || _lexer.Peek(1) == '_'))
                        {
                            _lexer.Advance();
                            exprBuilder.Append('.');
                            exprBuilder.Append(_lexer.ReadCSharpIdentifier());
                        }
                        else if (c == '?' && _lexer.Peek(1) == '.' && (char.IsLetter(_lexer.Peek(2)) || _lexer.Peek(2) == '_'))
                        {
                            _lexer.Advance();
                            _lexer.Advance();
                            exprBuilder.Append("?.");
                            exprBuilder.Append(_lexer.ReadCSharpIdentifier());
                        }
                        else if (c == '?' && _lexer.Peek(1) == '[')
                        {
                            _lexer.Advance();
                            if (_lexer.TryReadBalancedCSharp('[', ']', out string nullIdx, out _))
                            {
                                exprBuilder.Append("?[").Append(nullIdx).Append(']');
                            }
                            else
                            {
                                AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Unterminated null-conditional indexer in '@...' expression.");
                                break;
                            }
                        }
                        else if (c == '!' && IsNullForgivingContinuation())
                        {
                            _lexer.Advance();
                            exprBuilder.Append('!');
                        }
                        else if (c == '(')
                        {
                            if (_lexer.TryReadBalancedCSharp('(', ')', out string args, out _))
                            {
                                exprBuilder.Append('(').Append(args).Append(')');
                            }
                            else
                            {
                                AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Unterminated method call in '@...' expression.");
                                break;
                            }
                        }
                        else if (c == '[')
                        {
                            if (_lexer.TryReadBalancedCSharp('[', ']', out string idx, out _))
                            {
                                exprBuilder.Append('[').Append(idx).Append(']');
                            }
                            else
                            {
                                AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Unterminated indexer in '@...' expression.");
                                break;
                            }
                        }
                        else
                        {
                            break;
                        }
                    }

                    string expr = exprBuilder.ToString();
                    if (RazorLexer.ContainsForbiddenJsInterop(expr, out string jsToken, out _, out _))
                    {
                        AddDiag("RAV002", _lexer.CreateSpan(start, line, col), jsToken);
                    }

                    SourceSpan exprSpan = new SourceSpan(start + 1, expr.Length, line, col + 1);
                    nodes.Add(new RazorExpressionNode(expr, false, _lexer.CreateSpan(start, line, col), exprSpan));
                    return true;
                }
        }
    }

    private void ParseNamespaceDirective(int start, int line, int col)
    {
        _lexer.SkipHorizontalWhitespace();
        string value = StripDirectiveComments(_lexer.ReadToEndOfLine());
        if (value.Length == 0)
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Expected namespace identifier after '@namespace'.");
            return;
        }

        _explicitNamespace = value;
    }

    private void ParseUsingDirective(int start, int line, int col)
    {
        _lexer.SkipHorizontalWhitespace();
        string value = StripDirectiveComments(_lexer.ReadToEndOfLine());
        if (value.Length == 0)
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Expected namespace after '@using'.");
            return;
        }

        if (RazorLexer.ContainsForbiddenJsInterop(value, out string jsToken, out _, out _))
        {
            AddDiag("RAV002", _lexer.CreateSpan(start, line, col), jsToken);
            return;
        }

        _usings.Add(value);
    }

    private void ParseImplementsDirective(int start, int line, int col)
    {
        _lexer.SkipHorizontalWhitespace();
        int typeStart = _lexer.Position;
        int typeLine = _lexer.Line;
        int typeCol = _lexer.Column;
        string raw = _lexer.ReadToEndOfLine();
        string value = StripDirectiveComments(raw);
        SourceSpan fullSpan = _lexer.CreateSpan(start, line, col);
        if (value.Length == 0)
        {
            AddDiag("RAV003", fullSpan, "Expected interface type name after '@implements'.");
            return;
        }

        if (RazorLexer.ContainsForbiddenJsInterop(value, out string jsToken, out _, out _))
        {
            AddDiag("RAV002", fullSpan, jsToken);
            return;
        }

        var typeSpan = new SourceSpan(typeStart, value.Length, typeLine, typeCol);
        _implements.Add(new RazorImplementsDirective(value, fullSpan, typeSpan));
    }

    private void ParseCodeBlock(int start, int line, int col)
    {
        SkipWhitespaceAndRazorComments();
        int braceOpenPos = _lexer.Position;
        if (!_lexer.TryReadBalancedCSharp('{', '}', out string body, out int bodyStartLine))
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Expected balanced '{ ... }' body after '@code'.");
            return;
        }

        // Trim a single leading newline immediately after '{' so #line points to the first body line accurately.
        int startLine = bodyStartLine;
        int bodyOffset = braceOpenPos + 1;
        string normalized = body;
        if (normalized.StartsWith("\r\n", StringComparison.Ordinal))
        {
            normalized = normalized.Substring(2);
            bodyOffset += 2;
            startLine++;
        }
        else if (normalized.StartsWith("\n", StringComparison.Ordinal) || normalized.StartsWith("\r", StringComparison.Ordinal))
        {
            normalized = normalized.Substring(1);
            bodyOffset += 1;
            startLine++;
        }

        if (RazorLexer.ContainsForbiddenJsInterop(normalized, out string jsToken, out int jsLineOffset, out int jsCharOffset))
        {
            AddDiag("RAV002", new SourceSpan(bodyOffset + jsCharOffset, jsToken.Length, startLine + jsLineOffset, 1), jsToken);
        }

        _codeBlocks.Add(new RazorCodeBlock(normalized, startLine, bodyOffset));
    }

    private RazorIfNode ParseIfStatement(int start, int line, int col, string? parentTag)
    {
        var branches = new List<RazorIfBranch>();
        var elseBody = new List<RazorNode>();
        bool hasElse = false;

        SkipWhitespaceAndRazorComments();
        int condOpenPos = _lexer.Position;
        int condOpenLine = _lexer.Line;
        int condOpenCol = _lexer.Column;
        if (!_lexer.TryReadBalancedCSharp('(', ')', out string cond, out _))
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Expected '(condition)' after '@if'.");
            return new RazorIfNode(EquatableArray<RazorIfBranch>.Empty, EquatableArray<RazorNode>.Empty, false, _lexer.CreateSpan(start, line, col));
        }

        List<RazorNode> body = ParseBracedMarkupBlock(start, line, col, "'@if'", parentTag);
        string condTrimmed = RazorLexer.TrimCSharpExpression(cond);
        SourceSpan condSpan = ComputeTrimmedInnerSpan(condOpenPos, condOpenLine, condOpenCol, cond, condTrimmed);
        CheckForbiddenJsInterop(condTrimmed, _lexer.CreateSpan(start, line, col));
        branches.Add(new RazorIfBranch(condTrimmed, EquatableArray<RazorNode>.FromList(body), _lexer.CreateSpan(start, line, col), condSpan));

        while (true)
        {
            SkipWhitespaceAndRazorComments();
            if (!_lexer.StartsWith("else") || IsIdentifierPart(_lexer.Peek(4)))
            {
                break;
            }

            int elseStart = _lexer.Position;
            int elseLine = _lexer.Line;
            int elseCol = _lexer.Column;
            for (int i = 0; i < 4; i++)
            {
                _lexer.Advance();
            }

            SkipWhitespaceAndRazorComments();
            if (_lexer.StartsWith("if") && !IsIdentifierPart(_lexer.Peek(2)))
            {
                _lexer.Advance();
                _lexer.Advance();
                SkipWhitespaceAndRazorComments();
                int eiOpenPos = _lexer.Position;
                int eiOpenLine = _lexer.Line;
                int eiOpenCol = _lexer.Column;
                if (!_lexer.TryReadBalancedCSharp('(', ')', out string elseIfCond, out _))
                {
                    AddDiag("RAV003", _lexer.CreateSpan(elseStart, elseLine, elseCol), "Expected '(condition)' after 'else if'.");
                    break;
                }

                List<RazorNode> elseIfBody = ParseBracedMarkupBlock(elseStart, elseLine, elseCol, "'else if'", parentTag);
                string elseIfTrimmed = RazorLexer.TrimCSharpExpression(elseIfCond);
                SourceSpan eiSpan = ComputeTrimmedInnerSpan(eiOpenPos, eiOpenLine, eiOpenCol, elseIfCond, elseIfTrimmed);
                CheckForbiddenJsInterop(elseIfTrimmed, _lexer.CreateSpan(elseStart, elseLine, elseCol));
                branches.Add(new RazorIfBranch(elseIfTrimmed, EquatableArray<RazorNode>.FromList(elseIfBody), _lexer.CreateSpan(elseStart, elseLine, elseCol), eiSpan));
            }
            else
            {
                elseBody = ParseBracedMarkupBlock(elseStart, elseLine, elseCol, "'else'", parentTag);
                hasElse = true;
                break;
            }
        }

        return new RazorIfNode(
            EquatableArray<RazorIfBranch>.FromList(branches),
            EquatableArray<RazorNode>.FromList(elseBody),
            hasElse,
            _lexer.CreateSpan(start, line, col));
    }

    private RazorNode ParseLoopStatement(bool isForEach, int start, int line, int col, string? parentTag)
    {
        string kw = isForEach ? "@foreach" : "@for";
        SkipWhitespaceAndRazorComments();
        int hdrOpenPos = _lexer.Position;
        int hdrOpenLine = _lexer.Line;
        int hdrOpenCol = _lexer.Column;
        if (!_lexer.TryReadBalancedCSharp('(', ')', out string header, out _))
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), $"Expected '(...)' header after '{kw}'.");
            return isForEach
                ? new RazorForEachNode(string.Empty, EquatableArray<RazorNode>.Empty, _lexer.CreateSpan(start, line, col))
                : new RazorForNode(string.Empty, EquatableArray<RazorNode>.Empty, _lexer.CreateSpan(start, line, col));
        }

        string headerTrimmed = RazorLexer.TrimCSharpExpression(header);
        SourceSpan hdrSpan = ComputeTrimmedInnerSpan(hdrOpenPos, hdrOpenLine, hdrOpenCol, header, headerTrimmed);
        CheckForbiddenJsInterop(headerTrimmed, _lexer.CreateSpan(start, line, col));
        List<RazorNode> body = ParseBracedMarkupBlock(start, line, col, $"'{kw}'", parentTag);
        return isForEach
            ? new RazorForEachNode(headerTrimmed, EquatableArray<RazorNode>.FromList(body), _lexer.CreateSpan(start, line, col), hdrSpan)
            : new RazorForNode(headerTrimmed, EquatableArray<RazorNode>.FromList(body), _lexer.CreateSpan(start, line, col), hdrSpan);
    }

    private RazorSwitchNode ParseSwitchStatement(int start, int line, int col, string? parentTag)
    {
        SkipWhitespaceAndRazorComments();
        int swOpenPos = _lexer.Position;
        int swOpenLine = _lexer.Line;
        int swOpenCol = _lexer.Column;
        if (!_lexer.TryReadBalancedCSharp('(', ')', out string expr, out _))
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Expected '(expression)' after '@switch'.");
            return new RazorSwitchNode(string.Empty, EquatableArray<RazorSwitchSection>.Empty, _lexer.CreateSpan(start, line, col));
        }

        string exprTrimmed = RazorLexer.TrimCSharpExpression(expr);
        SourceSpan swSpan = ComputeTrimmedInnerSpan(swOpenPos, swOpenLine, swOpenCol, expr, exprTrimmed);
        CheckForbiddenJsInterop(exprTrimmed, _lexer.CreateSpan(start, line, col));

        SkipWhitespaceAndRazorComments();
        if (_lexer.Peek() != '{')
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Expected '{' after '@switch (...)'.");
            return new RazorSwitchNode(exprTrimmed, EquatableArray<RazorSwitchSection>.Empty, _lexer.CreateSpan(start, line, col), swSpan);
        }

        _lexer.Advance(); // '{'
        var sections = new List<RazorSwitchSection>();
        bool closedBrace = false;

        while (!_lexer.IsEnd)
        {
            SkipSwitchTrivia();
            if (_lexer.Peek() == '}')
            {
                _lexer.Advance();
                closedBrace = true;
                break;
            }

            if (_lexer.IsEnd)
            {
                break;
            }

            int secStart = _lexer.Position;
            int secLine = _lexer.Line;
            int secCol = _lexer.Column;
            var labels = new List<string>();

            while (!_lexer.IsEnd)
            {
                SkipSwitchTrivia();
                if (_lexer.StartsWith("case") && !IsIdentifierPart(_lexer.Peek(4)))
                {
                    string label = ReadSwitchLabel(secStart, secLine, secCol);
                    CheckForbiddenJsInterop(label, _lexer.CreateSpan(secStart, secLine, secCol));
                    labels.Add(label);
                }
                else if (_lexer.StartsWith("default") && !IsIdentifierPart(_lexer.Peek(7)))
                {
                    string label = ReadSwitchLabel(secStart, secLine, secCol);
                    labels.Add(label);
                }
                else
                {
                    break;
                }
            }

            if (labels.Count == 0)
            {
                AddDiag("RAV003", _lexer.CreateSpan(secStart, secLine, secCol), "Expected 'case ...:' or 'default:' inside '@switch'.");
                while (!_lexer.IsEnd && _lexer.Peek() != '}')
                {
                    _lexer.Advance();
                }

                if (_lexer.Peek() == '}')
                {
                    _lexer.Advance();
                    closedBrace = true;
                }

                break;
            }

            var body = new List<RazorNode>();
            while (!_lexer.IsEnd)
            {
                SkipSwitchTrivia();
                if (_lexer.IsEnd ||
                    _lexer.Peek() == '}' ||
                    (_lexer.StartsWith("case") && !IsIdentifierPart(_lexer.Peek(4))) ||
                    (_lexer.StartsWith("default") && !IsIdentifierPart(_lexer.Peek(7))))
                {
                    break;
                }

                if (_lexer.StartsWith("break") && !IsIdentifierPart(_lexer.Peek(5)))
                {
                    for (int i = 0; i < 5; i++)
                    {
                        _lexer.Advance();
                    }

                    SkipSwitchTrivia();
                    if (_lexer.Peek() == ';')
                    {
                        _lexer.Advance();
                    }

                    break;
                }

                if (_lexer.Peek() == '<')
                {
                    if (_lexer.StartsWith("</"))
                    {
                        int closeStart = _lexer.Position;
                        int closeLine = _lexer.Line;
                        int closeCol = _lexer.Column;
                        _ = ReadClosingTagName();
                        AddDiag("RAV003", _lexer.CreateSpan(closeStart, closeLine, closeCol), "Unexpected closing tag without a matching opening tag.");
                    }
                    else
                    {
                        RazorNode? el = ParseElement();
                        if (el is not null)
                        {
                            body.Add(el);
                        }
                    }
                }
                else if (_lexer.Peek() == '@')
                {
                    if (_lexer.Peek(1) == '@')
                    {
                        int atStart = _lexer.Position;
                        int atLine = _lexer.Line;
                        int atCol = _lexer.Column;
                        _lexer.Advance();
                        _lexer.Advance();
                        body.Add(new RazorTextNode("@", _lexer.CreateSpan(atStart, atLine, atCol)));
                    }
                    else
                    {
                        _ = ParseAtConstruct(body, parentTag);
                    }
                }
                else
                {
                    AddDiag("RAV003", _lexer.CurrentPointSpan(), "Unexpected token inside '@switch' section.");
                    _lexer.Advance();
                }
            }

            if (body.Count > 0)
            {
                NormalizeNodeList(body);
            }

            sections.Add(new RazorSwitchSection(
                EquatableArray<string>.FromList(labels),
                EquatableArray<RazorNode>.FromList(body),
                _lexer.CreateSpan(secStart, secLine, secCol)));
        }

        if (!closedBrace)
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Missing closing '}' for '@switch' block.");
        }

        return new RazorSwitchNode(exprTrimmed, EquatableArray<RazorSwitchSection>.FromList(sections), _lexer.CreateSpan(start, line, col), swSpan);
    }

    private bool IsNullForgivingContinuation()
    {
        char next = _lexer.Peek(1);
        if (next == '(' || next == '[')
        {
            return true;
        }

        if (next == '.' && (char.IsLetter(_lexer.Peek(2)) || _lexer.Peek(2) == '_'))
        {
            return true;
        }

        if (next == '?')
        {
            char after = _lexer.Peek(2);
            return after == '[' || (after == '.' && (char.IsLetter(_lexer.Peek(3)) || _lexer.Peek(3) == '_'));
        }

        return false;
    }

    private void CheckForbiddenJsInterop(string expr, SourceSpan span)
    {
        if (RazorLexer.ContainsForbiddenJsInterop(expr, out string jsToken, out _, out _))
        {
            AddDiag("RAV002", span, jsToken);
        }
    }

    private List<RazorNode> ParseBracedMarkupBlock(int start, int line, int col, string constructName, string? parentTag)
    {
        SkipWhitespaceAndRazorComments();
        if (_lexer.Peek() != '{')
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), $"Expected '{{' after {constructName}.");
            return new List<RazorNode>();
        }

        _lexer.Advance(); // '{'
        List<RazorNode> body = ParseNodes(stopOnCloseBrace: true, parentTag: parentTag);
        if (_lexer.Peek() == '}')
        {
            _lexer.Advance();
        }
        else
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), $"Missing closing '}}' for {constructName} block.");
        }

        return body;
    }

    private RazorNode? ParseElement()
    {
        int start = _lexer.Position;
        int line = _lexer.Line;
        int col = _lexer.Column;
        _lexer.Advance(); // '<'

        string tagName = _lexer.ReadTagName();
        if (tagName.Length == 0)
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Expected element tag name after '<'.");
            return null;
        }

        SourceSpan openTagSpan = _lexer.CreateSpan(start, line, col);
        var attributes = new List<RazorAttributeNode>();
        ParseElementAttributes(tagName, attributes, out bool selfClosing, out bool closedOpenTag);

        // Line-break inline tag (<Br /> / <br /> / <Br> / <br> / <Br></Br> / <br></br>)
        if (string.Equals(tagName, "Br", StringComparison.Ordinal) ||
            string.Equals(tagName, "br", StringComparison.Ordinal))
        {
            if (!closedOpenTag)
            {
                AddDiag("RAV003", openTagSpan, $"Unclosed opening tag '<{tagName}'; expected '>' or '/>'.");
                return null;
            }

            for (int i = 0; i < attributes.Count; i++)
            {
                AddDiag("RAV004", attributes[i].Span, $"Unsupported attribute '{attributes[i].Name}' on '<{tagName}>'; line breaks do not accept attributes.");
            }

            if (!selfClosing)
            {
                TryConsumeMatchingLineBreakCloseTag(tagName);
            }

            return new RazorLineBreakNode(openTagSpan);
        }

        if (!closedOpenTag)
        {
            AddDiag("RAV003", openTagSpan, $"Unclosed opening tag '<{tagName}'; expected '>' or '/>'.");
            return null;
        }

        // Tag-level validation (raw HTML & reserved M2/M3 primitives)
        if (char.IsLower(tagName[0]) && tagName.IndexOf('.') < 0)
        {
            string suggestion = HtmlReplacements.TryGetValue(tagName, out string? mapped) ? mapped : "<Box>, <Row>, <Col>, or <Text>";
            AddDiag("RAV001", openTagSpan, tagName, suggestion);
        }
        else if (ReservedPrimitives.TryGetValue(tagName, out string? milestone))
        {
            AddDiag("RAV005", openTagSpan, tagName, milestone);
        }

        var children = new List<RazorNode>();
        if (!selfClosing)
        {
            children = ParseNodes(stopOnCloseBrace: false, parentTag: tagName);
            if (_lexer.StartsWith("</"))
            {
                int closeStart = _lexer.Position;
                int closeLine = _lexer.Line;
                int closeCol = _lexer.Column;
                string closeName = ReadClosingTagName();
                if (!string.Equals(closeName, tagName, StringComparison.Ordinal))
                {
                    AddDiag("RAV003", _lexer.CreateSpan(closeStart, closeLine, closeCol),
                        $"Mismatched closing tag '</{closeName}>' for opening tag '<{tagName}>'.");
                }
            }
            else
            {
                AddDiag("RAV003", openTagSpan, $"Unclosed element '<{tagName}>'; expected '</{tagName}>'.");
            }
        }

        return new RazorElementNode(
            tagName,
            selfClosing,
            EquatableArray<RazorAttributeNode>.FromList(attributes),
            EquatableArray<RazorNode>.FromList(children),
            openTagSpan);
    }

    private string ReadClosingTagName()
    {
        _lexer.Advance(); // '<'
        _lexer.Advance(); // '/'
        _lexer.SkipWhitespace();
        string name = _lexer.ReadTagName();
        _lexer.SkipWhitespace();
        if (_lexer.Peek() == '>')
        {
            _lexer.Advance();
        }

        return name;
    }

    private void ParseTextRun(List<RazorNode> nodes, bool stopOnCloseBrace)
    {
        int start = _lexer.Position;
        int line = _lexer.Line;
        int col = _lexer.Column;
        var sb = new StringBuilder();

        while (!_lexer.IsEnd)
        {
            char c = _lexer.Peek();
            if (c == '<' || c == '@' || (stopOnCloseBrace && c == '}'))
            {
                break;
            }

            sb.Append(_lexer.Advance());
        }

        string raw = sb.ToString();
        if (raw.Length == 0)
        {
            return;
        }

        string decoded = raw.IndexOf('&') >= 0 ? DecodeMarkupEntities(raw) : raw;
        nodes.Add(new RazorTextNode(decoded, _lexer.CreateSpan(start, line, col)));
    }

    private static string DecodeMarkupEntities(string text)
    {
        var sb = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '&')
            {
                int semi = text.IndexOf(';', i + 1);
                if (semi > i + 1 && semi - i <= 12)
                {
                    string entity = text.Substring(i + 1, semi - i - 1);
                    if (TryDecodeEntity(entity, out string? replacement))
                    {
                        sb.Append(replacement);
                        i = semi + 1;
                        continue;
                    }
                }
            }

            sb.Append(c);
            i++;
        }

        return sb.ToString();
    }

    private static bool TryDecodeEntity(string entity, out string? replacement)
    {
        switch (entity)
        {
            case "amp":
                replacement = "&";
                return true;
            case "lt":
                replacement = "<";
                return true;
            case "gt":
                replacement = ">";
                return true;
            case "quot":
                replacement = "\"";
                return true;
            case "apos":
                replacement = "'";
                return true;
            case "nbsp":
                replacement = "\u00A0";
                return true;
        }

        if (entity.Length >= 2 && entity[0] == '#')
        {
            int codePoint;
            bool parsed;
            if (entity.Length >= 3 && (entity[1] == 'x' || entity[1] == 'X'))
            {
                parsed = int.TryParse(
                    entity.Substring(2),
                    System.Globalization.NumberStyles.AllowHexSpecifier,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out codePoint);
            }
            else
            {
                parsed = int.TryParse(
                    entity.Substring(1),
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out codePoint);
            }

            if (parsed && codePoint >= 0 && codePoint <= 0x10FFFF && (codePoint < 0xD800 || codePoint > 0xDFFF))
            {
                replacement = char.ConvertFromUtf32(codePoint);
                return true;
            }
        }

        replacement = null;
        return false;
    }
}
