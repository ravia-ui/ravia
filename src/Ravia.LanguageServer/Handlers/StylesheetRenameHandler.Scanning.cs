using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Handlers;

internal static partial class StylesheetRenameHandler
{
    private static void ScanCssClassRenameEdits(
        string filePath,
        string text,
        string oldName,
        string newName,
        Action<string, string, int, int, string> addEdit)
    {
        int i = 0;
        int len = text.Length;
        int braceDepth = 0;
        int stmtStart = 0;
        while (i < len)
        {
            if (text[i] == '/' && i + 1 < len && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close >= 0 ? close + 2 : len;
                continue;
            }

            if (text[i] == '{') { braceDepth++; i++; stmtStart = i; continue; }
            if (text[i] == '}') { braceDepth = Math.Max(0, braceDepth - 1); i++; stmtStart = i; continue; }
            if (text[i] == ';') { i++; stmtStart = i; continue; }

            // Top-level .class selector ONLY (must be preceded only by whitespace/comments since {, }, ;, or BOF,
            // so Button.primary or Acme/Button.primary variants are never corrupted).
            if (braceDepth == 0 && text[i] == '.' && IsOnlyWhitespaceAndComments(text, stmtStart, i))
            {
                int nameStart = i + 1;
                int nameEnd = nameStart;
                while (nameEnd < len && IsCssIdentChar(text[nameEnd])) nameEnd++;
                if (nameEnd > nameStart && nameEnd - nameStart == oldName.Length &&
                    string.Compare(text, nameStart, oldName, 0, oldName.Length, StringComparison.Ordinal) == 0)
                {
                    addEdit(filePath, text, nameStart, nameEnd - nameStart, newName);
                }

                i = nameEnd;
                continue;
            }

            // @apply token list inside rule bodies
            if (braceDepth > 0 && text[i] == '@' && StartsWithWord(text, i, "@apply"))
            {
                int p = i + "@apply".Length;
                while (p < len && text[p] != ';' && text[p] != '}')
                {
                    if (char.IsWhiteSpace(text[p])) { p++; continue; }
                    if (text[p] == '/' && p + 1 < len && text[p + 1] == '*')
                    {
                        int close = text.IndexOf("*/", p + 2, StringComparison.Ordinal);
                        p = close >= 0 ? close + 2 : len;
                        continue;
                    }

                    int tokStart = p;
                    while (p < len && !char.IsWhiteSpace(text[p]) && text[p] != ';' && text[p] != '}' &&
                        !(text[p] == '/' && p + 1 < len && text[p + 1] == '*'))
                    {
                        p++;
                    }

                    if (p - tokStart == oldName.Length && string.Compare(text, tokStart, oldName, 0, oldName.Length, StringComparison.Ordinal) == 0)
                    {
                        addEdit(filePath, text, tokStart, oldName.Length, newName);
                    }
                }

                i = p;
                continue;
            }

            i++;
        }
    }

    private static void ScanCssCustomPropertyOccurrences(
        string filePath,
        string text,
        string oldCssName,
        string newCssName,
        Action<string, string, int, int, string> addEdit)
    {
        int i = 0;
        int len = text.Length;
        while (i < len)
        {
            if (text[i] == '/' && i + 1 < len && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close >= 0 ? close + 2 : len;
                continue;
            }

            if (text[i] == '-' && i + oldCssName.Length <= len &&
                string.Compare(text, i, oldCssName, 0, oldCssName.Length, StringComparison.Ordinal) == 0)
            {
                bool prevBoundary = i == 0 || !IsCssIdentChar(text[i - 1]);
                int end = i + oldCssName.Length;
                bool nextBoundary = end == len || !IsCssIdentChar(text[end]);
                if (prevBoundary && nextBoundary)
                {
                    addEdit(filePath, text, i, oldCssName.Length, newCssName);
                    i = end;
                    continue;
                }
            }

            i++;
        }
    }

    private static void ScanCssApplyColorUtilityOccurrences(
        string filePath,
        string text,
        string oldStem,
        string newStem,
        CustomThemeModel currentTheme,
        CustomThemeModel renamedTheme,
        Action<string, string, int, int, string> addEdit)
    {
        int i = 0;
        int len = text.Length;
        while (i < len)
        {
            if (text[i] == '/' && i + 1 < len && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close >= 0 ? close + 2 : len;
                continue;
            }

            if (text[i] == '@' && StartsWithWord(text, i, "@apply"))
            {
                int p = i + "@apply".Length;
                while (p < len && text[p] != ';' && text[p] != '}')
                {
                    if (char.IsWhiteSpace(text[p])) { p++; continue; }
                    if (text[p] == '/' && p + 1 < len && text[p + 1] == '*')
                    {
                        int close = text.IndexOf("*/", p + 2, StringComparison.Ordinal);
                        p = close >= 0 ? close + 2 : len;
                        continue;
                    }

                    int tokStart = p;
                    while (p < len && !char.IsWhiteSpace(text[p]) && text[p] != ';' && text[p] != '}' &&
                        !(text[p] == '/' && p + 1 < len && text[p + 1] == '*'))
                    {
                        p++;
                    }

                    string tok = text.Substring(tokStart, p - tokStart);
                    if (TryReplaceColorUtilityStem(tok, oldStem, newStem, currentTheme, renamedTheme, out string replaced))
                    {
                        addEdit(filePath, text, tokStart, tok.Length, replaced);
                    }
                }

                i = p;
                continue;
            }

            i++;
        }
    }

    private static void ScanCssVariantRenameEdits(
        string filePath,
        string text,
        string canonicalTarget,
        string oldVariant,
        string newVariant,
        StyleManifestTable manifestTable,
        Action<string, string, int, int, string> addEdit)
    {
        int i = 0;
        int len = text.Length;
        int braceDepth = 0;
        var scopeDepths = new HashSet<int>();
        int stmtStart = 0;

        while (i < len)
        {
            if (text[i] == '/' && i + 1 < len && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close >= 0 ? close + 2 : len;
                continue;
            }

            if (text[i] == '{')
            {
                (int headerStart, int headerEnd) = TrimHeaderWithComments(text, stmtStart, i);
                string trimmed = headerEnd > headerStart ? text.Substring(headerStart, headerEnd - headerStart) : string.Empty;

                if (trimmed.StartsWith("@scope", StringComparison.Ordinal))
                {
                    braceDepth++;
                    scopeDepths.Add(braceDepth);
                }
                else
                {
                    bool isSelectorPosition = braceDepth == 0 || scopeDepths.Contains(braceDepth);
                    if (isSelectorPosition &&
                        !trimmed.StartsWith("@", StringComparison.Ordinal) &&
                        !trimmed.StartsWith(".", StringComparison.Ordinal) &&
                        StylesheetNavigationHelper.TrySplitTargetSelector(trimmed, out string? alias, out string local, out string? variant) &&
                        string.Equals(variant, oldVariant, StringComparison.Ordinal) &&
                        manifestTable.TryResolveTarget(alias, local, out string resolvedCanonical, out _, out _, out _) &&
                        string.Equals(resolvedCanonical, canonicalTarget, StringComparison.Ordinal))
                    {
                        int dotIdx = trimmed.LastIndexOf('.');
                        if (dotIdx >= 0)
                        {
                            int varStart = headerStart + dotIdx + 1;
                            addEdit(filePath, text, varStart, oldVariant.Length, newVariant);
                        }
                    }

                    braceDepth++;
                }

                i++;
                stmtStart = i;
                continue;
            }

            if (text[i] == '}')
            {
                scopeDepths.Remove(braceDepth);
                braceDepth = Math.Max(0, braceDepth - 1);
                i++;
                stmtStart = i;
                continue;
            }

            if (text[i] == ';')
            {
                i++;
                stmtStart = i;
                continue;
            }

            i++;
        }
    }

    private static void ScanMarkupClassTokenOccurrences(
        string filePath,
        string text,
        string oldClassName,
        List<(string Path, string Text, int Start, int Length)> output)
    {
        EnumerateMarkupAttributeValues(text, (tagName, attrName, valStart, valLen) =>
        {
            _ = tagName;
            if (!string.Equals(attrName, "Class", StringComparison.Ordinal)) return;
            EnumerateLiteralClassTokens(text, valStart, valStart + valLen, (tokStart, tokLen) =>
            {
                if (tokLen == oldClassName.Length &&
                    string.Compare(text, tokStart, oldClassName, 0, oldClassName.Length, StringComparison.Ordinal) == 0)
                {
                    output.Add((filePath, text, tokStart, tokLen));
                }
            });
        });
    }

    private static void ScanMarkupColorUtilityOccurrences(
        string filePath,
        string text,
        string oldStem,
        string newStem,
        CustomThemeModel currentTheme,
        CustomThemeModel renamedTheme,
        Action<string, string, int, int, string> addEdit)
    {
        EnumerateMarkupAttributeValues(text, (tagName, attrName, valStart, valLen) =>
        {
            _ = tagName;
            if (!string.Equals(attrName, "Class", StringComparison.Ordinal)) return;
            EnumerateLiteralClassTokens(text, valStart, valStart + valLen, (tokStart, tokLen) =>
            {
                string tok = text.Substring(tokStart, tokLen);
                if (TryReplaceColorUtilityStem(tok, oldStem, newStem, currentTheme, renamedTheme, out string replaced))
                {
                    addEdit(filePath, text, tokStart, tokLen, replaced);
                }
            });
        });
    }

    private static void ScanMarkupVariantRenameEdits(
        string filePath,
        string text,
        string canonicalTarget,
        string oldVariant,
        string newVariant,
        string pageNamespace,
        EquatableArray<string> pageUsings,
        ComponentMetadataTable compMeta,
        Action<string, string, int, int, string> addEdit)
    {
        EnumerateMarkupAttributeValues(text, (tagName, attrName, valStart, valLen) =>
        {
            bool isVariantAttr = string.Equals(attrName, "Variant", StringComparison.Ordinal);
            bool isStyleVariantAttr = string.Equals(attrName, "StyleVariant", StringComparison.Ordinal);
            if (!isVariantAttr && !isStyleVariantAttr) return;

            string rawVal = text.Substring(valStart, valLen);
            if (rawVal.StartsWith("@", StringComparison.Ordinal)) return;
            if (!string.Equals(rawVal, oldVariant, StringComparison.Ordinal)) return;

            string? tagCanonical = StylesheetCompletionHelper.ResolveCanonicalTargetForMarkupTag(
                tagName,
                attrName,
                pageNamespace,
                pageUsings,
                compMeta);
            if (string.Equals(tagCanonical, canonicalTarget, StringComparison.Ordinal))
            {
                addEdit(filePath, text, valStart, valLen, newVariant);
            }
        });
    }

    private static void ScanMarkupScopeRenameEdits(
        string filePath,
        string text,
        string oldScope,
        string newScope,
        Action<string, string, int, int, string> addEdit)
    {
        EnumerateMarkupAttributeValues(text, (tagName, attrName, valStart, valLen) =>
        {
            if (!(string.Equals(tagName, "StyleScope", StringComparison.Ordinal) ||
                  string.Equals(tagName, "Ravia.StyleScope", StringComparison.Ordinal)))
            {
                return;
            }

            if (!string.Equals(attrName, "Name", StringComparison.Ordinal)) return;
            string rawVal = text.Substring(valStart, valLen);
            if (!rawVal.StartsWith("@", StringComparison.Ordinal) &&
                string.Equals(rawVal, oldScope, StringComparison.Ordinal))
            {
                addEdit(filePath, text, valStart, valLen, newScope);
            }
        });
    }

    private static void EnumerateMarkupAttributeValues(
        string text,
        Action<string, string, int, int> callback)
    {
        int i = 0;
        int len = text.Length;
        while (i < len)
        {
            // Skip Razor comments `@* ... *@`.
            if (text[i] == '@' && i + 1 < len && text[i + 1] == '*')
            {
                int close = text.IndexOf("*@", i + 2, StringComparison.Ordinal);
                i = close >= 0 ? close + 2 : len;
                continue;
            }

            // Skip HTML comments `<!-- ... -->`.
            if (text[i] == '<' && i + 3 < len && text[i + 1] == '!' && text[i + 2] == '-' && text[i + 3] == '-')
            {
                int close = text.IndexOf("-->", i + 4, StringComparison.Ordinal);
                i = close >= 0 ? close + 3 : len;
                continue;
            }

            // Skip brace-balanced `@code { ... }` blocks (requiring word boundary after `@code`).
            if (text[i] == '@' && i + 5 <= len &&
                string.Compare(text, i, "@code", 0, 5, StringComparison.Ordinal) == 0 &&
                (i + 5 == len || char.IsWhiteSpace(text[i + 5]) || text[i + 5] == '{'))
            {
                int p = i + 5;
                while (p < len && char.IsWhiteSpace(text[p])) p++;
                if (p < len && text[p] == '{')
                {
                    i = SkipBalancedCodeBlock(text, p);
                    continue;
                }
            }

            if (text[i] != '<' || i + 1 >= len || (!char.IsLetter(text[i + 1]) && text[i + 1] != '_'))
            {
                i++;
                continue;
            }

            int tagStart = i + 1;
            int tagEnd = tagStart;
            while (tagEnd < len && (char.IsLetterOrDigit(text[tagEnd]) || text[tagEnd] is '_' or '.')) tagEnd++;
            string tagName = text.Substring(tagStart, tagEnd - tagStart);
            i = tagEnd;

            while (i < len && text[i] != '>')
            {
                if (char.IsWhiteSpace(text[i]) || text[i] == '/') { i++; continue; }
                int attrStart = i;
                if (text[i] == '@') i++;
                while (i < len && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '-' or ':')) i++;
                string attrName = text.Substring(attrStart, i - attrStart);
                while (i < len && char.IsWhiteSpace(text[i])) i++;
                if (i < len && text[i] == '=')
                {
                    i++;
                    while (i < len && char.IsWhiteSpace(text[i])) i++;
                    if (i < len && (text[i] == '"' || text[i] == '\''))
                    {
                        char quote = text[i];
                        int valStart = ++i;
                        while (i < len)
                        {
                            if (text[i] == '@' && i + 1 < len && text[i + 1] == '(')
                            {
                                i = IncompleteCursorScanner.SkipBalancedCSharpParenthesized(text, i + 1, len);
                                continue;
                            }

                            if (text[i] == quote) break;
                            i++;
                        }

                        int valLen = i - valStart;
                        if (i < len && text[i] == quote) i++;
                        callback(tagName, attrName, valStart, valLen);
                    }
                }
                else
                {
                    if (i == attrStart) i++;
                }
            }

            if (i < len && text[i] == '>') i++;
        }
    }

    private static void EnumerateLiteralClassTokens(string text, int start, int end, Action<int, int> callback)
    {
        int i = start;
        while (i < end)
        {
            if (char.IsWhiteSpace(text[i])) { i++; continue; }
            if (text[i] == '@' && i + 1 < end && text[i + 1] == '(')
            {
                i = IncompleteCursorScanner.SkipBalancedCSharpParenthesized(text, i + 1, end);
                continue;
            }

            int tokStart = i;
            while (i < end && !char.IsWhiteSpace(text[i])) i++;
            if (text[tokStart] == '@')
            {
                // Skip `@identifier` C# expressions inside Class="..." attributes.
                continue;
            }

            callback(tokStart, i - tokStart);
        }
    }

    private static bool TryFindLiteralMarkupClassTokenAtOffset(
        string text,
        int offset,
        out int tokStart,
        out int tokLen,
        out string token)
    {
        int foundStart = 0;
        int foundLen = 0;
        bool found = false;

        EnumerateMarkupAttributeValues(text, (tagName, attrName, valStart, valLen) =>
        {
            _ = tagName;
            if (found || !string.Equals(attrName, "Class", StringComparison.Ordinal))
            {
                return;
            }

            if (offset < valStart || offset > valStart + valLen)
            {
                return;
            }

            EnumerateLiteralClassTokens(text, valStart, valStart + valLen, (s, l) =>
            {
                if (!found && offset >= s && offset <= s + l)
                {
                    found = true;
                    foundStart = s;
                    foundLen = l;
                }
            });
        });

        if (found && foundLen > 0)
        {
            tokStart = foundStart;
            tokLen = foundLen;
            token = text.Substring(foundStart, foundLen);
            return true;
        }

        tokStart = 0;
        tokLen = 0;
        token = string.Empty;
        return false;
    }

    private static bool TryFindLiteralMarkupAttributeValueAtOffset(
        string text,
        int offset,
        string expectedAttrName,
        out int valStartOut,
        out int valLenOut,
        out string value)
    {
        int foundStart = 0;
        int foundLen = 0;
        bool found = false;

        EnumerateMarkupAttributeValues(text, (tagName, attrName, valStart, valLen) =>
        {
            _ = tagName;
            if (found || !string.Equals(attrName, expectedAttrName, StringComparison.Ordinal))
            {
                return;
            }

            if (offset < valStart || offset > valStart + valLen || valLen <= 0)
            {
                return;
            }

            if (text[valStart] == '@')
            {
                return;
            }

            found = true;
            foundStart = valStart;
            foundLen = valLen;
        });

        if (found)
        {
            valStartOut = foundStart;
            valLenOut = foundLen;
            value = text.Substring(foundStart, foundLen);
            return true;
        }

        valStartOut = 0;
        valLenOut = 0;
        value = string.Empty;
        return false;
    }

    private static bool IsOnlyWhitespaceAndComments(string text, int start, int end)
    {
        int i = start;
        while (i < end)
        {
            if (char.IsWhiteSpace(text[i])) { i++; continue; }
            if (text[i] == '/' && i + 1 < end && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0 || close + 2 > end) return false;
                i = close + 2;
                continue;
            }

            return false;
        }

        return true;
    }

    private static (int Start, int End) TrimHeaderWithComments(string text, int start, int end)
    {
        int s = start;
        while (s < end)
        {
            if (char.IsWhiteSpace(text[s])) { s++; continue; }
            if (text[s] == '/' && s + 1 < end && text[s + 1] == '*')
            {
                int close = text.IndexOf("*/", s + 2, StringComparison.Ordinal);
                s = close >= 0 && close + 2 <= end ? close + 2 : end;
                continue;
            }

            break;
        }

        int e = end;
        while (e > s)
        {
            if (char.IsWhiteSpace(text[e - 1])) { e--; continue; }
            if (e - 4 >= s && text[e - 2] == '*' && text[e - 1] == '/')
            {
                int open = text.LastIndexOf("/*", e - 3, e - 2 - s, StringComparison.Ordinal);
                if (open >= s) { e = open; continue; }
            }

            break;
        }

        return (s, e);
    }

    private static int SkipBalancedCodeBlock(string text, int openBraceIdx)
    {
        int i = openBraceIdx + 1;
        int len = text.Length;
        int depth = 1;
        while (i < len && depth > 0)
        {
            char c = text[i];
            if (c == '/' && i + 1 < len && text[i + 1] == '/')
            {
                int nl = text.IndexOf('\n', i + 2);
                i = nl >= 0 ? nl + 1 : len;
                continue;
            }

            if (c == '/' && i + 1 < len && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close >= 0 ? close + 2 : len;
                continue;
            }

            // Char literal: 'x', '\'', '}'
            if (c == '\'')
            {
                i++;
                while (i < len && text[i] != '\'')
                {
                    if (text[i] == '\\' && i + 1 < len) i += 2;
                    else i++;
                }

                if (i < len) i++;
                continue;
            }

            // Verbatim string literal: @"...", $@"...", @$"..." (escaped quotes via "", no backslash escapes)
            if ((c == '@' && i + 1 < len && text[i + 1] == '"') ||
                (c == '$' && i + 2 < len && text[i + 1] == '@' && text[i + 2] == '"') ||
                (c == '@' && i + 2 < len && text[i + 1] == '$' && text[i + 2] == '"'))
            {
                i += c == '@' && text[i + 1] == '"' ? 2 : 3;
                while (i < len)
                {
                    if (text[i] == '"')
                    {
                        if (i + 1 < len && text[i + 1] == '"') { i += 2; continue; }
                        i++;
                        break;
                    }

                    i++;
                }

                continue;
            }

            if (c == '"')
            {
                i++;
                while (i < len && text[i] != '"')
                {
                    if (text[i] == '\\' && i + 1 < len) i += 2;
                    else i++;
                }

                if (i < len) i++;
                continue;
            }

            if (c == '{') depth++;
            else if (c == '}') depth--;
            i++;
        }

        return i;
    }

    private static string NormalizeDir(string? dir) =>
        string.IsNullOrWhiteSpace(dir) ? string.Empty : dir!.Replace('\\', '/').TrimEnd('/');

    private static LspWorkspaceEdit BuildWorkspaceEdit(
        Dictionary<string, List<(int Start, int Length, string NewText)>> editsByUri,
        Dictionary<string, string> textByUri)
    {
        var edit = new LspWorkspaceEdit();
        foreach (KeyValuePair<string, List<(int Start, int Length, string NewText)>> kvp in editsByUri)
        {
            var mapper = new PositionMapper(textByUri[kvp.Key]);
            List<(int Start, int Length, string NewText)> list = kvp.Value;
            list.Sort(static (a, b) =>
            {
                int cmp = a.Start.CompareTo(b.Start);
                return cmp != 0 ? cmp : a.Length.CompareTo(b.Length);
            });

            var lspEdits = new List<LspTextEdit>(list.Count);
            int lastEnd = -1;
            for (int i = 0; i < list.Count; i++)
            {
                (int s, int len, string newText) = list[i];
                if (s < lastEnd) continue; // Deduplicate / prevent overlap.
                lastEnd = s + len;
                lspEdits.Add(new LspTextEdit
                {
                    Range = mapper.GetRange(s, len),
                    NewText = newText,
                });
            }

            if (lspEdits.Count > 0)
            {
                edit.Changes[kvp.Key] = lspEdits;
            }
        }

        return edit;
    }

    private static string FindSourceText(string filePath, StylesheetIdeContext ctx)
    {
        for (int i = 0; i < ctx.ThemeFiles.Count; i++)
        {
            if (StylesheetPathComparer.FilePathsEqual(ctx.ThemeFiles[i].Path, filePath)) return ctx.ThemeFiles[i].Content;
        }

        for (int i = 0; i < ctx.SourceFiles.Count; i++)
        {
            if (StylesheetPathComparer.FilePathsEqual(ctx.SourceFiles[i].Path, filePath)) return ctx.SourceFiles[i].Content;
        }

        for (int i = 0; i < ctx.ThemeFiles.Count; i++)
        {
            if (PathsMatch(ctx.ThemeFiles[i].Path, filePath)) return ctx.ThemeFiles[i].Content;
        }

        for (int i = 0; i < ctx.SourceFiles.Count; i++)
        {
            if (PathsMatch(ctx.SourceFiles[i].Path, filePath)) return ctx.SourceFiles[i].Content;
        }

        try
        {
            return File.ReadAllText(filePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new LspRequestException(
                InternalErrorCode,
                $"Cannot complete rename because stylesheet file '{filePath}' could not be read: {ex.Message}");
        }
    }

    private static bool TryGetCssTokenSpan(string text, int offset, bool stopAtDot, out int start, out int len, out string token)
    {
        start = 0;
        len = 0;
        token = string.Empty;
        if (string.IsNullOrEmpty(text)) return false;
        int p = Math.Clamp(offset, 0, text.Length);
        if (p == text.Length && p > 0) p--;
        if (p > 0 && IsStopChar(text[p], stopAtDot) && !IsStopChar(text[p - 1], stopAtDot)) p--;
        if (IsStopChar(text[p], stopAtDot)) return false;
        start = p;
        while (start > 0 && !IsStopChar(text[start - 1], stopAtDot)) start--;
        int end = p + 1;
        while (end < text.Length && !IsStopChar(text[end], stopAtDot)) end++;
        len = end - start;
        token = text.Substring(start, len);
        return len > 0;
    }

    private static bool IsStopChar(char c, bool stopAtDot) =>
        char.IsWhiteSpace(c) || c is '{' or '}' or ';' or ':' or '(' or ')' or ',' or '"' or '\'' || (stopAtDot && c == '.');

    private static bool IsCssIdentChar(char c) => char.IsLetterOrDigit(c) || c is '-' or '_';

    private static bool IsValidClassIdentifier(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.StartsWith("--", StringComparison.Ordinal)) return false;
        char first = text[0];
        if (!(char.IsLetter(first) || first is '_' or '-')) return false;
        for (int i = 1; i < text.Length; i++)
        {
            if (!IsCssIdentChar(text[i])) return false;
        }

        return true;
    }

    private static bool IsTailwindUtilityName(string name, CustomThemeModel customTheme)
    {
        if (name is "hover" or "focus" or "active" or "disabled" or "sm" or "md" or "lg" or "xl"
            or "inline-flex" or "overflow-auto" or "overflow-x-auto" or "overflow-y-auto" or "select-none" or "select-text")
        {
            return true;
        }

        var diags = new List<RazorDiagnosticInfo>(2);
        _ = TailwindParser.ParseTokenList(name, default, diags, customTheme);
        return diags.Count == 0;
    }

    private static bool StartsWithWord(string text, int index, string word)
    {
        if (index < 0 || index + word.Length > text.Length) return false;
        if (string.Compare(text, index, word, 0, word.Length, StringComparison.Ordinal) != 0) return false;
        int end = index + word.Length;
        return end == text.Length || !IsCssIdentChar(text[end]);
    }

    private static bool HasClassBlock(ParsedStylesheetDocument parsed, string className)
    {
        for (int i = 0; i < parsed.Blocks.Length; i++)
        {
            ParsedStyleBlock blk = parsed.Blocks[i];
            if (blk.Kind == ParsedStyleRuleKind.ClassHelper &&
                string.Equals(blk.Name, className, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool PathsMatch(string a, string b) =>
        StylesheetPathComparer.AreSameFilePath(a, b);
}
