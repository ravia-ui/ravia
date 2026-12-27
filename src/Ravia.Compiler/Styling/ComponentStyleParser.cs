using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

/// <summary>
/// Zero-I/O <c>netstandard2.0</c> parser for project-root <c>Styles/*.ravia.css</c> design-system
/// stylesheets with <c>O(N)</c> LF/CRLF/CR <see cref="SourceSpan"/> tracking (<c>RS1035</c>-clean).
/// </summary>
internal static partial class ComponentStyleParser
{
    private static readonly string[] DirectPropertySuggestionCandidates = BuildDirectPropertySuggestionCandidates();

    private static string[] BuildDirectPropertySuggestionCandidates()
    {
        var list = new List<string>(StylePropertySchema.Entries.Length + 4);
        for (int i = 0; i < StylePropertySchema.Entries.Length; i++)
        {
            StylePropertySchemaEntry entry = StylePropertySchema.Entries[i];
            if (entry.CanonicalName.StartsWith("@apply:", StringComparison.Ordinal))
            {
                continue;
            }

            list.Add(entry.CanonicalName);
            if (entry.Alias is not null)
            {
                list.Add(entry.Alias);
            }
        }

        list.Sort(StringComparer.Ordinal);
        return list.ToArray();
    }
    public static ParsedStylesheetDocument Parse(StylesheetSourceFile source)
    {
        var themeTokens = new List<RawNonColorTokenSnapshot>();
        var blocks = new List<ParsedStyleBlock>();
        var diagnostics = new List<StylesheetDiagnostic>();
        var declaredScopes = new List<string>();

        var parser = new ParserState(source.Path, source.Content ?? string.Empty, themeTokens, blocks, diagnostics, declaredScopes);
        parser.ParseDocument();

        declaredScopes.Sort(StringComparer.Ordinal);
        return new ParsedStylesheetDocument(
            source.Path,
            source.SystemName,
            EquatableArray<RawNonColorTokenSnapshot>.FromList(themeTokens),
            EquatableArray<ParsedStyleBlock>.FromList(blocks),
            EquatableArray<StylesheetDiagnostic>.FromList(diagnostics),
            EquatableArray<string>.FromList(declaredScopes));
    }

    private struct ParserState
    {
        private readonly string _filePath;
        private readonly string _src;
        private readonly List<RawNonColorTokenSnapshot> _themeTokens;
        private readonly List<ParsedStyleBlock> _blocks;
        private readonly List<StylesheetDiagnostic> _diagnostics;
        private readonly List<string> _declaredScopes;
        private readonly HashSet<string> _seenScopes;
        private int _pos;
        private int _line;
        private int _col;

        public ParserState(
            string filePath,
            string src,
            List<RawNonColorTokenSnapshot> themeTokens,
            List<ParsedStyleBlock> blocks,
            List<StylesheetDiagnostic> diagnostics,
            List<string> declaredScopes)
        {
            _filePath = filePath;
            _src = src;
            _themeTokens = themeTokens;
            _blocks = blocks;
            _diagnostics = diagnostics;
            _declaredScopes = declaredScopes;
            _seenScopes = new HashSet<string>(StringComparer.Ordinal);
            _pos = 0;
            _line = 1;
            _col = 1;
        }

        private bool IsEnd => _pos >= _src.Length;

        private char Peek(int offset = 0)
        {
            int idx = _pos + offset;
            return idx >= 0 && idx < _src.Length ? _src[idx] : '\0';
        }

        private SourceSpan CurrentSpan(int length = 1) => new(_pos, length > 0 ? length : 1, _line, _col);

        private void Advance()
        {
            if (_pos >= _src.Length) return;
            char c = _src[_pos++];
            if (c == '\r')
            {
                if (_pos < _src.Length && _src[_pos] == '\n') _pos++;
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
        }

        private void AddDiag(string id, SourceSpan span, string subject, string message) =>
            _diagnostics.Add(new StylesheetDiagnostic(id, _filePath, span, subject, message));

        private void SkipWhitespaceAndComments()
        {
            while (!IsEnd)
            {
                char c = Peek();
                if (char.IsWhiteSpace(c)) { Advance(); continue; }
                if (c == '/' && Peek(1) == '*')
                {
                    SourceSpan commentStart = CurrentSpan(2);
                    Advance();
                    Advance();
                    bool closed = false;
                    while (!IsEnd)
                    {
                        if (Peek() == '*' && Peek(1) == '/') { Advance(); Advance(); closed = true; break; }
                        Advance();
                    }

                    if (!closed)
                    {
                        AddDiag("RAV090", commentStart, "/*", "unterminated '/* ... */' comment");
                        return;
                    }

                    continue;
                }

                break;
            }
        }

        public void ParseDocument()
        {
            while (true)
            {
                SkipWhitespaceAndComments();
                if (IsEnd) return;

                char c = Peek();
                if (c == '@') ParseTopLevelAtRule();
                else if (c == '.') ParseClassRule();
                else if (c == '}') { AddDiag("RAV090", CurrentSpan(1), "}", "unexpected closing '}'"); Advance(); }
                else ParseTargetRule(scopeName: null);
            }
        }

        private void ParseTopLevelAtRule()
        {
            SourceSpan start = CurrentSpan(1);
            string atName = ReadAtKeyword();
            if (string.Equals(atName, "@theme", StringComparison.Ordinal)) { ParseThemeBlock(start); return; }
            if (string.Equals(atName, "@scope", StringComparison.Ordinal)) { ParseScopeBlock(start); return; }

            AddDiag(
                "RAV090",
                new SourceSpan(start.StartOffset, Math.Max(1, atName.Length), start.Line, start.Column),
                atName,
                $"unsupported at-rule '{atName}' in '.ravia.css' (supported top-level at-rules: '@theme', '@scope')");
            SkipUnknownAtRuleRemainder();
        }

        private string ReadAtKeyword()
        {
            int start = _pos;
            Advance(); // '@'
            while (!IsEnd && (char.IsLetterOrDigit(Peek()) || Peek() == '-' || Peek() == '_')) Advance();
            return _src.Substring(start, _pos - start);
        }

        private void ParseThemeBlock(SourceSpan startSpan)
        {
            SkipWhitespaceAndComments();
            if (StartsWithWord("dark"))
            {
                AddDiag("RAV092", CurrentSpan(4), "@theme dark", "'@theme dark' is not allowed inside 'Styles/*.ravia.css'; declare color schemes in project-root 'ravia.theme.css'");
                SkipUnknownAtRuleRemainder();
                return;
            }

            if (IsEnd || Peek() != '{')
            {
                AddDiag("RAV090", CurrentSpan(1), "@theme", "expected '{' after '@theme'");
                SkipUnknownAtRuleRemainder();
                return;
            }

            Advance();
            var seenInBlock = new Dictionary<string, string>(StringComparer.Ordinal);
            while (true)
            {
                SkipWhitespaceAndComments();
                if (IsEnd) { AddDiag("RAV090", startSpan, "@theme", "unterminated '@theme { ... }' block"); return; }
                if (Peek() == '}') { Advance(); return; }
                if (Peek() == ';') { Advance(); continue; }

                SourceSpan declStart = CurrentSpan(1);
                if (!TryReadDeclarationKeyValue(out string key, out string rawVal, out SourceSpan keySpan, out bool syntaxError))
                {
                    if (!syntaxError) AddDiag("RAV090", declStart, "@theme", "expected '--<token>: <value>;' declaration inside '@theme'");
                    continue;
                }

                if (key.StartsWith("--color-", StringComparison.Ordinal))
                {
                    AddDiag("RAV092", keySpan, key, $"color token '{key}' is not allowed inside 'Styles/*.ravia.css'; declare colors in project-root 'ravia.theme.css'");
                    continue;
                }

                if (!StylePropertySchema.TryClassifyThemeToken(key, out ThemeTokenKind kind, out string tokenName) || kind == ThemeTokenKind.Color)
                {
                    AddDiag("RAV092", keySpan, key, "only non-color '--spacing-*', '--radius-*', and '--font-size-*' tokens are allowed inside 'Styles/*.ravia.css' '@theme'");
                    continue;
                }

                if (seenInBlock.TryGetValue(key, out string? existingVal) && !string.Equals(existingVal, rawVal, StringComparison.Ordinal))
                {
                    AddDiag("RAV092", keySpan, key, $"conflicting duplicate declaration for '{key}' in the same '@theme' block");
                    continue;
                }

                seenInBlock[key] = rawVal;
                _themeTokens.Add(new RawNonColorTokenSnapshot(key, kind, tokenName, rawVal, _filePath, keySpan));
            }
        }

        private void ParseScopeBlock(SourceSpan startSpan)
        {
            SkipWhitespaceAndComments();
            SourceSpan nameSpan = CurrentSpan(1);
            string header = ReadHeaderUntilOpenBrace(out bool foundBrace);
            if (!foundBrace) { AddDiag("RAV090", startSpan, "@scope", "expected '@scope <name> { ... }'"); return; }

            string scopeName = header.Trim();
            if (!IsValidSimpleIdentifier(scopeName))
            {
                AddDiag("RAV090", new SourceSpan(nameSpan.StartOffset, Math.Max(1, scopeName.Length), nameSpan.Line, nameSpan.Column), scopeName, $"invalid '@scope' name '{scopeName}' (expected a single identifier without combinators)");
                SkipBalancedBlockAfterOpenBrace();
                return;
            }

            if (_seenScopes.Add(scopeName))
            {
                _declaredScopes.Add(scopeName);
            }

            while (true)
            {
                SkipWhitespaceAndComments();
                if (IsEnd) { AddDiag("RAV090", startSpan, scopeName, $"unterminated '@scope {scopeName} {{ ... }}' block"); return; }
                char c = Peek();
                if (c == '}') { Advance(); return; }
                if (c == '@')
                {
                    SourceSpan nestedAtSpan = CurrentSpan(1);
                    string nestedAt = ReadAtKeyword();
                    AddDiag("RAV090", new SourceSpan(nestedAtSpan.StartOffset, Math.Max(1, nestedAt.Length), nestedAtSpan.Line, nestedAtSpan.Column), nestedAt, $"'{nestedAt}' is not allowed inside '@scope {scopeName}' (only target rules are permitted)");
                    SkipUnknownAtRuleRemainder();
                    continue;
                }

                if (c == '.')
                {
                    SourceSpan dotSpan = CurrentSpan(1);
                    string clsHeader = ReadHeaderUntilOpenBrace(out bool clsHasBrace).Trim();
                    AddDiag("RAV090", new SourceSpan(dotSpan.StartOffset, Math.Max(1, clsHeader.Length), dotSpan.Line, dotSpan.Column), clsHeader, $"class rule '{clsHeader}' is not allowed inside '@scope {scopeName}' (declare classes at top level)");
                    if (clsHasBrace) SkipBalancedBlockAfterOpenBrace();
                    continue;
                }

                ParseTargetRule(scopeName);
            }
        }

        private void ParseClassRule()
        {
            SourceSpan startSpan = CurrentSpan(1);
            string trimmed = ReadHeaderUntilOpenBrace(out bool foundBrace).Trim();
            SourceSpan headerSpan = new(startSpan.StartOffset, Math.Max(1, trimmed.Length), startSpan.Line, startSpan.Column);
            if (!foundBrace) { AddDiag("RAV090", headerSpan, trimmed, $"expected '{{' after class selector '{trimmed}'"); return; }

            if (trimmed.Length < 2 || trimmed[0] != '.' || !IsValidClassName(trimmed.Substring(1)))
            {
                AddDiag("RAV090", headerSpan, trimmed, $"invalid class selector '{trimmed}' (expected '.<identifier>' without combinators or pseudo-classes)");
                SkipBalancedBlockAfterOpenBrace();
                return;
            }

            string className = trimmed.Substring(1);
            ParseRuleBody(headerSpan, trimmed, allowParts: false, out EquatableArray<ParsedStyleDeclaration> decls, out _);
            _blocks.Add(new ParsedStyleBlock(ParsedStyleRuleKind.ClassHelper, className, null, className, null, null, decls, EquatableArray<ParsedPartBlock>.Empty, headerSpan));
        }

        private void ParseTargetRule(string? scopeName)
        {
            SourceSpan startSpan = CurrentSpan(1);
            string trimmed = ReadHeaderUntilOpenBrace(out bool foundBrace).Trim();
            SourceSpan headerSpan = new(startSpan.StartOffset, Math.Max(1, trimmed.Length), startSpan.Line, startSpan.Column);
            if (!foundBrace) { AddDiag("RAV090", headerSpan, trimmed, $"expected '{{' after selector '{trimmed}'"); return; }

            if (!TryParseTargetSelector(trimmed, out string? alias, out string localTarget, out string? variant))
            {
                AddDiag("RAV090", headerSpan, trimmed, $"unsupported selector '{trimmed}' (expected 'Target', 'Alias/Target', 'Target.variant', or 'Alias/Target.variant'; CSS combinators, pseudo-classes, '#id', '[attr]', and '*' are forbidden)");
                SkipBalancedBlockAfterOpenBrace();
                return;
            }

            ParseRuleBody(headerSpan, trimmed, allowParts: true, out EquatableArray<ParsedStyleDeclaration> decls, out EquatableArray<ParsedPartBlock> parts);
            string canonicalTarget = alias is null ? localTarget : alias + "/" + localTarget;
            _blocks.Add(new ParsedStyleBlock(scopeName is null ? ParsedStyleRuleKind.Target : ParsedStyleRuleKind.ScopedTarget, canonicalTarget, alias, localTarget, variant, scopeName, decls, parts, headerSpan));
        }

        private void ParseRuleBody(
            SourceSpan blockSpan,
            string blockSubject,
            bool allowParts,
            out EquatableArray<ParsedStyleDeclaration> declarations,
            out EquatableArray<ParsedPartBlock> parts)
        {
            var declList = new List<ParsedStyleDeclaration>();
            var partList = allowParts ? new List<ParsedPartBlock>() : null;
            var seenCanonicalProps = new HashSet<string>(StringComparer.Ordinal);

            while (true)
            {
                SkipWhitespaceAndComments();
                if (IsEnd) { AddDiag("RAV090", blockSpan, blockSubject, $"unterminated rule block '{blockSubject} {{ ... }}'"); break; }
                char c = Peek();
                if (c == '}') { Advance(); break; }
                if (c == ';') { Advance(); continue; }

                if (c == '@')
                {
                    if (StartsWithAtApplyColon()) { ParseDirectDeclaration(declList, seenCanonicalProps); continue; }
                    SourceSpan atSpan = CurrentSpan(1);
                    string atName = ReadAtKeyword();
                    if (string.Equals(atName, "@apply", StringComparison.Ordinal)) { ParseApplyDirective(atSpan, declList); continue; }
                    if (string.Equals(atName, "@part", StringComparison.Ordinal))
                    {
                        if (!allowParts)
                        {
                            AddDiag("RAV090", atSpan, "@part", "'@part' blocks are only allowed directly inside component target rules");
                            SkipUnknownAtRuleRemainder();
                            continue;
                        }

                        ParsePartBlock(atSpan, partList!);
                        continue;
                    }

                    AddDiag("RAV090", atSpan, atName, $"unsupported directive '{atName}' inside rule block");
                    SkipUnknownAtRuleRemainder();
                    continue;
                }

                ParseDirectDeclaration(declList, seenCanonicalProps);
            }

            declarations = EquatableArray<ParsedStyleDeclaration>.FromList(declList);
            parts = partList is null ? EquatableArray<ParsedPartBlock>.Empty : EquatableArray<ParsedPartBlock>.FromList(partList);
        }

        private void ParsePartBlock(SourceSpan startSpan, List<ParsedPartBlock> parts)
        {
            SkipWhitespaceAndComments();
            SourceSpan nameSpan = CurrentSpan(1);
            string partName = ReadHeaderUntilOpenBrace(out bool foundBrace).Trim();
            if (!foundBrace) { AddDiag("RAV090", startSpan, "@part", "expected '@part <name> { ... }'"); return; }

            SourceSpan fullSpan = new(nameSpan.StartOffset, Math.Max(1, partName.Length), nameSpan.Line, nameSpan.Column);
            if (!IsValidSimpleIdentifier(partName))
            {
                AddDiag("RAV090", fullSpan, partName, $"invalid '@part' name '{partName}' (expected a single identifier)");
                SkipBalancedBlockAfterOpenBrace();
                return;
            }

            ParseRuleBody(fullSpan, "@part " + partName, allowParts: false, out EquatableArray<ParsedStyleDeclaration> decls, out _);
            parts.Add(new ParsedPartBlock(partName, decls, fullSpan));
        }

        private void ParseApplyDirective(SourceSpan atSpan, List<ParsedStyleDeclaration> declList)
        {
            var tokens = new List<ParsedApplyToken>();
            int applyStartLine = atSpan.Line;

            while (!IsEnd)
            {
                SkipWhitespaceAndComments();
                if (IsEnd) { AddDiag("RAV090", atSpan, "@apply", "unterminated '@apply' directive (missing ';' or '}')"); return; }

                char c = Peek();
                if (c == ';') { Advance(); break; }
                if (c == '}') break;
                if (c == '{') { AddDiag("RAV090", CurrentSpan(1), "{", "missing ';' after '@apply' directive"); Advance(); SkipBalancedBlockAfterOpenBrace(); return; }
                if (c == '@') { AddDiag("RAV090", CurrentSpan(1), "@apply", "missing ';' between '@apply' directive and subsequent '@' directive"); return; }

                SourceSpan tokSpan = CurrentSpan(1);
                string tok = ReadApplyToken();
                if (tok.Length == 0) { Advance(); continue; }

                SourceSpan fullTokSpan = new(tokSpan.StartOffset, tok.Length, tokSpan.Line, tokSpan.Column);
                if (tok.EndsWith(":", StringComparison.Ordinal) || (tokSpan.Line > applyStartLine && LooksLikePropertyColonToken(tok)))
                {
                    AddDiag("RAV090", fullTokSpan, tok, $"missing ';' after '@apply' directive before '{tok}'");
                    SkipToEndOfStatement();
                    return;
                }

                tokens.Add(new ParsedApplyToken(tok, fullTokSpan));
            }

            if (tokens.Count == 0)
            {
                AddDiag("RAV090", atSpan, "@apply", "'@apply' requires at least one utility token or helper class name");
                return;
            }

            declList.Add(new ParsedStyleDeclaration(ParsedStyleDeclKind.Apply, "@apply", "@apply", default, EquatableArray<ParsedApplyToken>.FromList(tokens), atSpan));
        }

        private void ParseDirectDeclaration(List<ParsedStyleDeclaration> declList, HashSet<string> seenCanonicalProps)
        {
            SourceSpan declStart = CurrentSpan(1);
            if (!TryReadDeclarationKeyValue(out string rawName, out string rawValue, out SourceSpan keySpan, out bool syntaxError))
            {
                if (!syntaxError) AddDiag("RAV090", declStart, rawName.Length > 0 ? rawName : "declaration", "expected '<property>: <value>;' declaration");
                return;
            }

            if (!StylePropertySchema.TryGetProperty(rawName, out StylePropertySchemaEntry schemaEntry))
            {
                string suggestion = TailwindSuggestions.FormatDidYouMeanFromList(rawName, DirectPropertySuggestionCandidates, maxDistance: 2);
                AddDiag("RAV091", keySpan, rawName, $"unknown style property '{rawName}'{suggestion}");
                return;
            }

            if (schemaEntry.ValueKind == StylePropertyValueKind.EffectUtilityGroup)
            {
                AddDiag("RAV091", keySpan, rawName, $"effect property '{rawName}' cannot be authored as a direct declaration; use '@apply' with the corresponding utility token");
                return;
            }

            if (!seenCanonicalProps.Add(schemaEntry.CanonicalName))
            {
                AddDiag("RAV091", keySpan, rawName, $"duplicate declaration for property '{rawName}' (canonical '{schemaEntry.CanonicalName}') in the same rule block");
                return;
            }

            if (TryParsePropertyValue(schemaEntry, rawValue, out ParsedStyleValue parsedValue, out string diagId, out string errorMsg))
            {
                declList.Add(new ParsedStyleDeclaration(ParsedStyleDeclKind.DirectProperty, schemaEntry.CanonicalName, rawName, parsedValue, EquatableArray<ParsedApplyToken>.Empty, keySpan));
            }
            else
            {
                AddDiag(diagId, keySpan, rawName, errorMsg);
            }
        }

        private bool TryReadDeclarationKeyValue(out string key, out string value, out SourceSpan keySpan, out bool syntaxErrorReported)
        {
            key = string.Empty;
            value = string.Empty;
            syntaxErrorReported = false;
            SourceSpan startSpan = CurrentSpan(1);
            var keySb = new StringBuilder(24);

            bool allowFirstColonInKey = StartsWithAtApplyColon();
            bool consumedInternalColon = false;
            while (!IsEnd)
            {
                char c = Peek();
                if (c == '/' && Peek(1) == '*')
                {
                    SkipWhitespaceAndComments();
                    if (keySb.Length > 0 && keySb[keySb.Length - 1] != ' ') keySb.Append(' ');
                    continue;
                }

                if (c == ':')
                {
                    if (allowFirstColonInKey && !consumedInternalColon) { consumedInternalColon = true; keySb.Append(c); Advance(); continue; }
                    break;
                }

                if (c is ';' or '}' or '{' or '\r' or '\n') break;
                keySb.Append(c);
                Advance();
            }

            key = keySb.ToString().Trim();
            keySpan = new SourceSpan(startSpan.StartOffset, Math.Max(1, key.Length), startSpan.Line, startSpan.Column);

            if (IsEnd || Peek() != ':')
            {
                if (!IsEnd && Peek() == '{')
                {
                    AddDiag("RAV090", keySpan, key, $"unexpected nested block '{{' after '{key}'");
                    syntaxErrorReported = true;
                    Advance();
                    SkipBalancedBlockAfterOpenBrace();
                }
                else
                {
                    SkipToEndOfStatement();
                }

                return false;
            }

            Advance(); // ':'
            var valSb = new StringBuilder(32);
            while (!IsEnd)
            {
                char c = Peek();
                if (c == ';') { Advance(); break; }
                if (c == '}') break;
                if (c == '/' && Peek(1) == '*') { SkipWhitespaceAndComments(); valSb.Append(' '); continue; }
                if (c is ':' or '{' or '@')
                {
                    AddDiag("RAV090", CurrentSpan(1), key, $"missing ';' after declaration for '{key}'");
                    syntaxErrorReported = true;
                    if (c == '{') { Advance(); SkipBalancedBlockAfterOpenBrace(); }
                    else SkipToEndOfStatement();
                    return false;
                }

                valSb.Append(c);
                Advance();
            }

            value = valSb.ToString().Trim();
            if (key.Length == 0 || value.Length == 0)
            {
                AddDiag("RAV090", keySpan, key.Length > 0 ? key : "declaration", "declaration requires both property name and value");
                syntaxErrorReported = true;
                return false;
            }

            return true;
        }

        private string ReadHeaderUntilOpenBrace(out bool foundBrace)
        {
            var sb = new StringBuilder(32);
            foundBrace = false;
            while (!IsEnd)
            {
                char c = Peek();
                if (c == '{') { Advance(); foundBrace = true; return sb.ToString(); }
                if (c is ';' or '}') { if (c == ';') Advance(); return sb.ToString(); }
                if (c == '/' && Peek(1) == '*') { SkipWhitespaceAndComments(); sb.Append(' '); continue; }
                sb.Append(c);
                Advance();
            }

            return sb.ToString();
        }

        private string ReadApplyToken()
        {
            int start = _pos;
            int bracketDepth = 0;
            while (!IsEnd)
            {
                char c = Peek();
                if (c == '[') bracketDepth++;
                else if (c == ']' && bracketDepth > 0) bracketDepth--;
                else if (bracketDepth == 0 && (char.IsWhiteSpace(c) || c is ';' or '}' or '{')) break;
                if (c == '/' && Peek(1) == '*') break;
                Advance();
            }

            return _src.Substring(start, _pos - start);
        }

        private void SkipBalancedBlockAfterOpenBrace()
        {
            int depth = 1;
            while (!IsEnd && depth > 0)
            {
                if (Peek() == '/' && Peek(1) == '*') { SkipWhitespaceAndComments(); continue; }
                char c = Peek();
                if (c == '{') depth++;
                else if (c == '}') depth--;
                Advance();
            }
        }

        private void SkipUnknownAtRuleRemainder()
        {
            while (!IsEnd)
            {
                if (Peek() == '/' && Peek(1) == '*') { SkipWhitespaceAndComments(); continue; }
                char c = Peek();
                if (c == ';') { Advance(); return; }
                if (c == '{') { Advance(); SkipBalancedBlockAfterOpenBrace(); return; }
                if (c == '}') return;
                Advance();
            }
        }

        private void SkipToEndOfStatement()
        {
            while (!IsEnd)
            {
                if (Peek() == '/' && Peek(1) == '*') { SkipWhitespaceAndComments(); continue; }
                char c = Peek();
                if (c == ';') { Advance(); return; }
                if (c == '}') return;
                if (c == '{') { Advance(); SkipBalancedBlockAfterOpenBrace(); return; }
                Advance();
            }
        }

        private bool StartsWithWord(string word)
        {
            if (_pos + word.Length > _src.Length || string.Compare(_src, _pos, word, 0, word.Length, StringComparison.Ordinal) != 0)
            {
                return false;
            }

            int after = _pos + word.Length;
            return after >= _src.Length || (!char.IsLetterOrDigit(_src[after]) && _src[after] != '-' && _src[after] != '_');
        }

        private bool StartsWithAtApplyColon() =>
            _pos + 7 <= _src.Length && string.Compare(_src, _pos, "@apply:", 0, 7, StringComparison.Ordinal) == 0;

        private static bool LooksLikePropertyColonToken(string token)
        {
            int colon = token.IndexOf(':');
            return colon > 0 && StylePropertySchema.TryGetProperty(token.Substring(0, colon), out _);
        }
    }
}
