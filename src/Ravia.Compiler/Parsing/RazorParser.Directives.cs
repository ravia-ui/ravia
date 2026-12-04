namespace Ravia.Compiler.Parsing;

internal sealed partial class RazorParser
{
    private readonly List<RazorAttributeDirective> _attributes = new();
    private readonly List<RazorInjectDirective> _injects = new();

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
