using Microsoft.CodeAnalysis.CSharp;

namespace Ravia.Compiler.Parsing;

internal sealed partial class RazorParser
{
    private readonly List<RazorAttributeDirective> _attributes = new();
    private readonly List<RazorInjectDirective> _injects = new();
    private readonly List<RazorTypeParamDirective> _typeParams = new();
    private RazorInheritsDirective? _inherits;

    internal static bool IsImportsFilePath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        string fileName = Path.GetFileName(filePath!);
        return string.Equals(fileName, "_Imports.ravia", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "_Imports.razor", StringComparison.OrdinalIgnoreCase);
    }

    private void ParseAttributeDirective(int start, int line, int col)
    {
        _lexer.SkipHorizontalWhitespace();
        int contentStart = _lexer.Position;
        int contentLine = _lexer.Line;
        int contentCol = _lexer.Column;

        if (_lexer.Peek() != '[')
        {
            string rest = StripDirectiveComments(_lexer.ReadToEndOfLine());
            SourceSpan span = _lexer.CreateSpan(start, line, col);
            if (RazorLexer.ContainsForbiddenJsInterop(rest, out string jsToken, out _, out _))
            {
                AddDiag("RAV002", span, jsToken);
                return;
            }

            AddDiag("RAV003", span, "Expected '[Attribute(...)]' list after '@attribute'.");
            return;
        }

        if (!_lexer.TryReadBalancedCSharp('[', ']', out string inner, out _))
        {
            AddDiag("RAV003", _lexer.CreateSpan(start, line, col), "Unterminated '[...]' attribute list after '@attribute'.");
            return;
        }

        string attributeList = "[" + inner + "]";
        string trimmedInner = inner.Trim();
        SourceSpan fullSpan = _lexer.CreateSpan(start, line, col);

        // Consume any trailing horizontal whitespace or line comment on the directive line.
        _lexer.SkipHorizontalWhitespace();
        if (_lexer.StartsWith("//"))
        {
            _ = _lexer.ReadToEndOfLine();
        }
        else if (_lexer.Peek() == '\r')
        {
            _lexer.Advance();
            if (_lexer.Peek() == '\n')
            {
                _lexer.Advance();
            }
        }
        else if (_lexer.Peek() == '\n')
        {
            _lexer.Advance();
        }

        if (trimmedInner.Length == 0)
        {
            AddDiag("RAV003", fullSpan, "Empty '[]' attribute list after '@attribute'.");
            return;
        }

        if (RazorLexer.ContainsForbiddenJsInterop(attributeList, out string forbidden, out _, out _))
        {
            AddDiag("RAV002", fullSpan, forbidden);
            return;
        }

        var contentSpan = new SourceSpan(contentStart, attributeList.Length, contentLine, contentCol);
        _attributes.Add(new RazorAttributeDirective(attributeList, fullSpan, contentSpan));
    }

    private void ParseInjectDirective(int start, int line, int col)
    {
        _lexer.SkipHorizontalWhitespace();
        int contentStart = _lexer.Position;
        int contentLine = _lexer.Line;
        int contentCol = _lexer.Column;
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

        if (!TrySplitInjectTypeAndName(stripped, out string typeName, out int typeOffset, out string propName, out int nameOffset))
        {
            AddDiag("RAV033", fullSpan, stripped.Length == 0 ? "@inject" : stripped, "expected '@inject <ServiceType> <PropertyName>'");
            return;
        }

        for (int i = 0; i < _injects.Count; i++)
        {
            if (string.Equals(_injects[i].PropertyName, propName, StringComparison.Ordinal))
            {
                AddDiag("RAV033", fullSpan, propName, "duplicate '@inject' property name in the same file");
                return;
            }
        }

        bool isNullable = typeName.EndsWith("?", StringComparison.Ordinal) ||
            typeName.StartsWith("Nullable<", StringComparison.Ordinal) ||
            typeName.StartsWith("System.Nullable<", StringComparison.Ordinal) ||
            typeName.StartsWith("global::System.Nullable<", StringComparison.Ordinal);
        var typeSpan = new SourceSpan(contentStart + typeOffset, typeName.Length, contentLine, contentCol + typeOffset);
        var nameSpan = new SourceSpan(contentStart + nameOffset, propName.Length, contentLine, contentCol + nameOffset);
        _injects.Add(new RazorInjectDirective(typeName, propName, isNullable, fullSpan, typeSpan, nameSpan));
    }

    private void ParseTypeParamDirective(int start, int line, int col)
    {
        _lexer.SkipHorizontalWhitespace();
        int contentStart = _lexer.Position;
        int contentLine = _lexer.Line;
        int contentCol = _lexer.Column;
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

        int pos = 0;
        while (pos < stripped.Length && char.IsWhiteSpace(stripped[pos]))
        {
            pos++;
        }

        if (pos >= stripped.Length)
        {
            AddDiag("RAV046", fullSpan, "@typeparam", "expected '@typeparam <TypeParameterName> [where <TypeParameterName> : <constraints>]'");
            return;
        }

        int nameStart = pos;
        while (pos < stripped.Length && (char.IsLetterOrDigit(stripped[pos]) || stripped[pos] == '_'))
        {
            pos++;
        }

        string paramName = stripped.Substring(nameStart, pos - nameStart);
        if (!IsValidTypeParameterIdentifier(paramName))
        {
            AddDiag("RAV046", fullSpan, stripped, $"'{(paramName.Length == 0 ? stripped : paramName)}' is not a valid C# type parameter identifier");
            return;
        }

        for (int i = 0; i < _typeParams.Count; i++)
        {
            if (string.Equals(_typeParams[i].Name, paramName, StringComparison.Ordinal))
            {
                AddDiag("RAV046", fullSpan, paramName, "duplicate '@typeparam' name in the same component");
                return;
            }
        }

        var nameSpan = new SourceSpan(contentStart + nameStart, paramName.Length, contentLine, contentCol + nameStart);

        while (pos < stripped.Length && char.IsWhiteSpace(stripped[pos]))
        {
            pos++;
        }

        string? constraintClause = null;
        SourceSpan constraintSpan = default;
        if (pos < stripped.Length)
        {
            int whereOffset = pos;
            int wordStart = pos;
            while (pos < stripped.Length && (char.IsLetterOrDigit(stripped[pos]) || stripped[pos] == '_'))
            {
                pos++;
            }

            string keyword = stripped.Substring(wordStart, pos - wordStart);
            if (!string.Equals(keyword, "where", StringComparison.Ordinal) || pos >= stripped.Length || !char.IsWhiteSpace(stripped[pos]))
            {
                AddDiag("RAV046", fullSpan, stripped, "expected optional 'where <T> : <constraints>' clause after '@typeparam' name");
                return;
            }

            while (pos < stripped.Length && char.IsWhiteSpace(stripped[pos]))
            {
                pos++;
            }

            int targetStart = pos;
            while (pos < stripped.Length && (char.IsLetterOrDigit(stripped[pos]) || stripped[pos] == '_'))
            {
                pos++;
            }

            string targetName = stripped.Substring(targetStart, pos - targetStart);
            if (!string.Equals(targetName, paramName, StringComparison.Ordinal))
            {
                AddDiag("RAV046", fullSpan, stripped, $"constraint target '{targetName}' must match '@typeparam' identifier '{paramName}'");
                return;
            }

            while (pos < stripped.Length && char.IsWhiteSpace(stripped[pos]))
            {
                pos++;
            }

            if (pos >= stripped.Length || stripped[pos] != ':')
            {
                AddDiag("RAV046", fullSpan, stripped, $"expected ':' after 'where {paramName}'");
                return;
            }

            pos++; // ':'
            while (pos < stripped.Length && char.IsWhiteSpace(stripped[pos]))
            {
                pos++;
            }

            string constraintList = pos < stripped.Length ? stripped.Substring(pos).Trim() : string.Empty;
            if (constraintList.Length == 0 || !IsBalancedTypeExpression(constraintList))
            {
                AddDiag("RAV046", fullSpan, stripped, "generic constraint list is empty or has unbalanced brackets/parentheses");
                return;
            }

            if (ContainsAllowsRefStructConstraint(constraintList))
            {
                AddDiag("RAV046", fullSpan, stripped, "'allows ref struct' anti-constraints are not supported on Ravia '@typeparam' components");
                return;
            }

            constraintClause = stripped.Substring(whereOffset).TrimEnd();
            constraintSpan = new SourceSpan(contentStart + whereOffset, constraintClause.Length, contentLine, contentCol + whereOffset);
        }

        _typeParams.Add(new RazorTypeParamDirective(paramName, constraintClause, fullSpan, nameSpan, constraintSpan));
    }

    private void ParseInheritsDirective(int start, int line, int col)
    {
        _lexer.SkipHorizontalWhitespace();
        int typeStart = _lexer.Position;
        int typeLine = _lexer.Line;
        int typeCol = _lexer.Column;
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

        if (_inherits is not null)
        {
            AddDiag("RAV048", fullSpan, stripped.Length == 0 ? "@inherits" : stripped, "duplicate '@inherits' directive; a component may declare at most one base class");
            return;
        }

        int leadTrim = 0;
        while (leadTrim < stripped.Length && char.IsWhiteSpace(stripped[leadTrim]))
        {
            leadTrim++;
        }

        string baseType = stripped.Substring(leadTrim).TrimEnd();
        if (baseType.Length == 0 || !IsBalancedTypeExpression(baseType) || !IsValidInheritsTypeSyntax(baseType))
        {
            AddDiag("RAV048", fullSpan, baseType.Length == 0 ? "@inherits" : baseType, "expected a valid base component class name after '@inherits'");
            return;
        }

        var typeSpan = new SourceSpan(typeStart + leadTrim, baseType.Length, typeLine, typeCol + leadTrim);
        _inherits = new RazorInheritsDirective(baseType, fullSpan, typeSpan);
    }

    private static bool IsValidTypeParameterIdentifier(string ident) =>
        IsValidIdentifierToken(ident) && SyntaxFacts.GetKeywordKind(ident) == SyntaxKind.None;

    private static bool IsValidInheritsTypeSyntax(string typeText)
    {
        if (typeText.Length == 0 || !(char.IsLetter(typeText[0]) || typeText[0] == '_'))
        {
            return false;
        }

        int angleDepth = 0;
        bool sawSpaceAtTop = false;
        for (int i = 0; i < typeText.Length; i++)
        {
            char c = typeText[i];
            if (c == '<')
            {
                angleDepth++;
            }
            else if (c == '>')
            {
                angleDepth--;
                if (angleDepth < 0)
                {
                    return false;
                }
            }
            else if (angleDepth == 0 && c == ',')
            {
                return false;
            }
            else if (angleDepth == 0 && char.IsWhiteSpace(c))
            {
                sawSpaceAtTop = true;
            }
            else if (angleDepth == 0 && sawSpaceAtTop)
            {
                return false;
            }
        }

        return angleDepth == 0;
    }

    private static bool ContainsAllowsRefStructConstraint(string constraintList)
    {
        int state = 0; // 0 = start, 1 = saw "allows", 2 = saw "ref"
        int i = 0;
        while (i < constraintList.Length)
        {
            char c = constraintList[i];
            if (char.IsLetter(c) || c == '_')
            {
                int start = i;
                while (i < constraintList.Length && (char.IsLetterOrDigit(constraintList[i]) || constraintList[i] == '_'))
                {
                    i++;
                }

                string token = constraintList.Substring(start, i - start);
                if (state == 0 && string.Equals(token, "allows", StringComparison.Ordinal))
                {
                    state = 1;
                }
                else if (state == 1 && string.Equals(token, "ref", StringComparison.Ordinal))
                {
                    state = 2;
                }
                else if (state == 2 && string.Equals(token, "struct", StringComparison.Ordinal))
                {
                    return true;
                }
                else
                {
                    state = string.Equals(token, "allows", StringComparison.Ordinal) ? 1 : 0;
                }
            }
            else
            {
                if (!char.IsWhiteSpace(c))
                {
                    state = 0;
                }

                i++;
            }
        }

        return false;
    }

    private void ValidateImportsFileOnly(List<RazorNode> rootNodes)
    {
        if (!string.IsNullOrEmpty(_explicitNamespace))
        {
            AddDiag("RAV003", new SourceSpan(0, 1, 1, 1), "Only '@using' and '@inject' directives are allowed in '_Imports.ravia' ('@namespace' is not allowed).");
        }

        for (int i = 0; i < _implements.Count; i++)
        {
            AddDiag("RAV003", _implements[i].Span, "Only '@using' and '@inject' directives are allowed in '_Imports.ravia' ('@implements' is not allowed).");
        }

        for (int i = 0; i < _attributes.Count; i++)
        {
            AddDiag("RAV003", _attributes[i].Span, "Only '@using' and '@inject' directives are allowed in '_Imports.ravia' ('@attribute' is not allowed).");
        }

        for (int i = 0; i < _typeParams.Count; i++)
        {
            AddDiag("RAV003", _typeParams[i].Span, "Only '@using' and '@inject' directives are allowed in '_Imports.ravia' ('@typeparam' is not allowed).");
        }

        if (_inherits is not null)
        {
            AddDiag("RAV003", _inherits.Span, "Only '@using' and '@inject' directives are allowed in '_Imports.ravia' ('@inherits' is not allowed).");
        }

        for (int i = 0; i < _pages.Count; i++)
        {
            AddDiag("RAV003", _pages[i].Span, "Only '@using' and '@inject' directives are allowed in '_Imports.ravia' ('@page' is not allowed).");
        }

        for (int i = 0; i < _codeBlocks.Count; i++)
        {
            AddDiag("RAV003", new SourceSpan(_codeBlocks[i].StartOffset, 1, _codeBlocks[i].StartLine, 1), "Only '@using' and '@inject' directives are allowed in '_Imports.ravia' ('@code' is not allowed).");
        }

        for (int i = 0; i < rootNodes.Count; i++)
        {
            if (rootNodes[i] is RazorTextNode txt && string.IsNullOrWhiteSpace(txt.Text))
            {
                continue;
            }

            if (rootNodes[i] is RazorLineBreakNode)
            {
                continue;
            }

            AddDiag("RAV003", rootNodes[i].Span, "Only '@using' and '@inject' directives are allowed in '_Imports.ravia' (markup is not allowed).");
        }
    }

    private static bool TrySplitInjectTypeAndName(
        string text,
        out string typeName,
        out int typeOffset,
        out string propName,
        out int nameOffset)
    {
        typeName = string.Empty;
        typeOffset = 0;
        propName = string.Empty;
        nameOffset = 0;

        int end = text.Length;
        while (end > 0 && char.IsWhiteSpace(text[end - 1]))
        {
            end--;
        }

        int start = 0;
        while (start < end && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        if (start >= end)
        {
            return false;
        }

        // Scan backward for the property identifier (must be preceded by whitespace at top level).
        int nameStart = end;
        while (nameStart > start && (char.IsLetterOrDigit(text[nameStart - 1]) || text[nameStart - 1] == '_'))
        {
            nameStart--;
        }

        if (nameStart == end || nameStart == start || !char.IsWhiteSpace(text[nameStart - 1]))
        {
            return false;
        }

        string candidateName = text.Substring(nameStart, end - nameStart);
        if (!IsValidIdentifierToken(candidateName))
        {
            return false;
        }

        int typeEnd = nameStart;
        while (typeEnd > start && char.IsWhiteSpace(text[typeEnd - 1]))
        {
            typeEnd--;
        }

        if (typeEnd <= start)
        {
            return false;
        }

        string candidateType = text.Substring(start, typeEnd - start);
        if (!IsBalancedTypeExpression(candidateType))
        {
            return false;
        }

        typeName = candidateType;
        typeOffset = start;
        propName = candidateName;
        nameOffset = nameStart;
        return true;
    }

    private static bool IsValidIdentifierToken(string ident)
    {
        if (ident.Length == 0)
        {
            return false;
        }

        if (!(char.IsLetter(ident[0]) || ident[0] == '_'))
        {
            return false;
        }

        for (int i = 1; i < ident.Length; i++)
        {
            if (!(char.IsLetterOrDigit(ident[i]) || ident[i] == '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsBalancedTypeExpression(string typeText)
    {
        int angleDepth = 0;
        int bracketDepth = 0;
        int parenDepth = 0;
        for (int i = 0; i < typeText.Length; i++)
        {
            char c = typeText[i];
            switch (c)
            {
                case '<': angleDepth++; break;
                case '>':
                    if (--angleDepth < 0) return false;
                    break;
                case '[': bracketDepth++; break;
                case ']':
                    if (--bracketDepth < 0) return false;
                    break;
                case '(': parenDepth++; break;
                case ')':
                    if (--parenDepth < 0) return false;
                    break;
                case ';':
                case '{':
                case '}':
                    return false;
            }
        }

        return angleDepth == 0 && bracketDepth == 0 && parenDepth == 0;
    }
}

internal static class RazorImportsResolver
{
    public static RazorDocumentModel MergeForDocument(
        RazorDocumentModel doc,
        EquatableArray<RazorDocumentModel> importsFiles,
        EquatableArray<string> globalUsings,
        string? projectDir)
    {
        if (doc.IsImportsFile || (importsFiles.IsEmpty && globalUsings.IsEmpty))
        {
            return doc;
        }

        string? docDir = NormalizeDir(Path.GetDirectoryName(doc.FilePath));
        string? rootDir = NormalizeDir(projectDir);

        // Collect applicable _Imports files from outermost ancestor (ProjectDir) to innermost (docDir).
        var applicable = new List<(int Depth, int KindOrder, RazorDocumentModel Doc)>(4);
        if (docDir is not null)
        {
            for (int i = 0; i < importsFiles.Length; i++)
            {
                RazorDocumentModel imp = importsFiles[i];
                string? impDir = NormalizeDir(Path.GetDirectoryName(imp.FilePath));
                if (impDir is null)
                {
                    continue;
                }

                if (rootDir is not null && !IsSameOrDescendantDir(impDir, rootDir))
                {
                    continue;
                }

                if (!IsSameOrDescendantDir(docDir, impDir))
                {
                    continue;
                }

                int kindOrder = imp.FilePath.EndsWith(".razor", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                applicable.Add((impDir.Length, kindOrder, imp));
            }
        }

        if (applicable.Count == 0 && globalUsings.IsEmpty)
        {
            return doc;
        }

        applicable.Sort(static (a, b) =>
        {
            int cmp = a.Depth.CompareTo(b.Depth);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = a.KindOrder.CompareTo(b.KindOrder);
            return cmp != 0 ? cmp : StringComparer.OrdinalIgnoreCase.Compare(a.Doc.FilePath, b.Doc.FilePath);
        });

        // Merge usings: globalUsings -> ancestor _Imports (outer->inner) -> component own usings.
        var mergedUsings = new List<string>(globalUsings.Length + doc.Usings.Length + (applicable.Count * 2));
        var seenUsings = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < globalUsings.Length; i++)
        {
            if (seenUsings.Add(globalUsings[i]))
            {
                mergedUsings.Add(globalUsings[i]);
            }
        }

        for (int i = 0; i < applicable.Count; i++)
        {
            EquatableArray<string> impUsings = applicable[i].Doc.Usings;
            for (int j = 0; j < impUsings.Length; j++)
            {
                if (seenUsings.Add(impUsings[j]))
                {
                    mergedUsings.Add(impUsings[j]);
                }
            }
        }

        for (int i = 0; i < doc.Usings.Length; i++)
        {
            if (seenUsings.Add(doc.Usings[i]))
            {
                mergedUsings.Add(doc.Usings[i]);
            }
        }

        // Merge @inject directives: outer->inner->component; inner/component shadows outer on identical property name.
        var mergedInjects = new List<RazorInjectDirective>(doc.Injects.Length + applicable.Count);
        var injectIndexByName = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < applicable.Count; i++)
        {
            string impFilePath = applicable[i].Doc.FilePath;
            EquatableArray<RazorInjectDirective> impInjects = applicable[i].Doc.Injects;
            for (int j = 0; j < impInjects.Length; j++)
            {
                RazorInjectDirective inj = impInjects[j] with { SourceFilePath = impFilePath };
                if (injectIndexByName.TryGetValue(inj.PropertyName, out int existingIdx))
                {
                    mergedInjects[existingIdx] = inj;
                }
                else
                {
                    injectIndexByName[inj.PropertyName] = mergedInjects.Count;
                    mergedInjects.Add(inj);
                }
            }
        }

        for (int i = 0; i < doc.Injects.Length; i++)
        {
            RazorInjectDirective inj = doc.Injects[i];
            if (injectIndexByName.TryGetValue(inj.PropertyName, out int existingIdx))
            {
                mergedInjects[existingIdx] = inj;
            }
            else
            {
                injectIndexByName[inj.PropertyName] = mergedInjects.Count;
                mergedInjects.Add(inj);
            }
        }

        return doc with
        {
            Usings = EquatableArray<string>.FromList(mergedUsings),
            Injects = EquatableArray<RazorInjectDirective>.FromList(mergedInjects),
        };
    }

    private static string? NormalizeDir(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string norm = path!.Replace('\\', '/').TrimEnd('/');
        return norm.Length == 0 ? "/" : norm;
    }

    private static bool IsSameOrDescendantDir(string candidateDir, string ancestorDir)
    {
        if (string.Equals(candidateDir, ancestorDir, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(ancestorDir, "/", StringComparison.Ordinal))
        {
            return candidateDir.StartsWith("/", StringComparison.Ordinal);
        }

        return candidateDir.Length > ancestorDir.Length &&
               candidateDir.StartsWith(ancestorDir, StringComparison.OrdinalIgnoreCase) &&
               candidateDir[ancestorDir.Length] == '/';
    }
}
