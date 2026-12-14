using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Ravia.Sqlite.Generators;

internal static class SqliteRazorCodeScanner
{
    internal static ImmutableArray<SqliteDiagInfo> ScanRazorCodeBlocks(AdditionalText additionalText, CancellationToken ct)
    {
        SourceText? sourceText = additionalText.GetText(ct);
        if (sourceText is null)
        {
            return ImmutableArray<SqliteDiagInfo>.Empty;
        }

        string text = sourceText.ToString();
        if (text.IndexOf("RaviaSqlRow", StringComparison.Ordinal) < 0 ||
            text.IndexOf("@code", StringComparison.Ordinal) < 0)
        {
            return ImmutableArray<SqliteDiagInfo>.Empty;
        }

        var builder = ImmutableArray.CreateBuilder<SqliteDiagInfo>();
        int idx = 0;
        while (idx < text.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (text[idx] != '@')
            {
                idx++;
                continue;
            }

            // Skip Razor comments: @* ... *@
            if (idx + 1 < text.Length && text[idx + 1] == '*')
            {
                int closeComment = text.IndexOf("*@", idx + 2, StringComparison.Ordinal);
                if (closeComment < 0)
                {
                    break;
                }

                idx = closeComment + 2;
                continue;
            }

            // Skip escaped literal '@' sequences: @@
            if (idx + 1 < text.Length && text[idx + 1] == '@')
            {
                idx += 2;
                continue;
            }

            // Match '@code' directive followed by optional whitespace and '{'.
            if (idx + 5 <= text.Length &&
                string.CompareOrdinal(text, idx, "@code", 0, 5) == 0 &&
                (idx + 5 == text.Length || !IsIdentifierPart(text[idx + 5])))
            {
                int afterCode = idx + 5;
                while (afterCode < text.Length && char.IsWhiteSpace(text[afterCode]))
                {
                    afterCode++;
                }

                if (afterCode < text.Length && text[afterCode] == '{')
                {
                    int blockEnd = ScanSingleCodeBlock(text, afterCode, additionalText.Path, sourceText, builder, ct);
                    idx = blockEnd > afterCode ? blockEnd : afterCode + 1;
                    continue;
                }
            }

            idx++;
        }

        return builder.ToImmutable();
    }

    private static int ScanSingleCodeBlock(
        string text,
        int openBracePos,
        string filePath,
        SourceText sourceText,
        ImmutableArray<SqliteDiagInfo>.Builder builder,
        CancellationToken ct)
    {
        int depth = 0;
        int bracketDepth = 0;
        int parenDepth = 0;
        bool inAttributeList = false;
        bool expectAttrName = false;
        bool prevClosedAttrList = false;
        SyntaxKind prevKind = SyntaxKind.None;

        foreach (SyntaxToken token in SyntaxFactory.ParseTokens(text.Substring(openBracePos)))
        {
            ct.ThrowIfCancellationRequested();
            SyntaxKind kind = token.Kind();

            if (kind == SyntaxKind.OpenBraceToken)
            {
                depth++;
                inAttributeList = false;
                bracketDepth = 0;
                parenDepth = 0;
                expectAttrName = false;
                prevClosedAttrList = false;
                prevKind = kind;
                continue;
            }

            if (kind == SyntaxKind.CloseBraceToken)
            {
                depth--;
                inAttributeList = false;
                bracketDepth = 0;
                parenDepth = 0;
                expectAttrName = false;
                prevClosedAttrList = false;
                if (depth <= 0)
                {
                    return openBracePos + token.Span.End;
                }

                prevKind = kind;
                continue;
            }

            if (depth <= 0)
            {
                break;
            }

            bool closedAttrListThisToken = false;
            if (kind == SyntaxKind.OpenBracketToken)
            {
                if (!inAttributeList &&
                    (prevKind is SyntaxKind.OpenBraceToken or SyntaxKind.CloseBraceToken or SyntaxKind.SemicolonToken ||
                     prevClosedAttrList))
                {
                    inAttributeList = true;
                    bracketDepth = 1;
                    parenDepth = 0;
                    expectAttrName = true;
                }
                else if (inAttributeList)
                {
                    bracketDepth++;
                }
            }
            else if (kind == SyntaxKind.CloseBracketToken)
            {
                if (inAttributeList)
                {
                    bracketDepth--;
                    if (bracketDepth <= 0)
                    {
                        inAttributeList = false;
                        bracketDepth = 0;
                        parenDepth = 0;
                        expectAttrName = false;
                        closedAttrListThisToken = true;
                    }
                }
            }
            else if (inAttributeList && bracketDepth == 1)
            {
                if (kind == SyntaxKind.OpenParenToken)
                {
                    parenDepth++;
                    expectAttrName = false;
                }
                else if (kind == SyntaxKind.CloseParenToken)
                {
                    if (parenDepth > 0)
                    {
                        parenDepth--;
                    }
                }
                else if (parenDepth == 0)
                {
                    if (kind is SyntaxKind.CommaToken or SyntaxKind.ColonToken)
                    {
                        expectAttrName = true;
                    }
                    else if (expectAttrName && kind == SyntaxKind.IdentifierToken)
                    {
                        string val = token.ValueText;
                        if (string.Equals(val, "RaviaSqlRow", StringComparison.Ordinal) ||
                            string.Equals(val, "RaviaSqlRowAttribute", StringComparison.Ordinal))
                        {
                            var span = new TextSpan(openBracePos + token.SpanStart, token.Span.Length);
                            LinePositionSpan lineSpan = sourceText.Lines.GetLinePositionSpan(span);
                            builder.Add(new SqliteDiagInfo(
                                "RSQL006",
                                filePath,
                                span,
                                lineSpan,
                                ImmutableArray<string>.Empty));
                            expectAttrName = false;
                        }
                    }
                    else if (kind is not (SyntaxKind.DotToken or SyntaxKind.ColonColonToken))
                    {
                        expectAttrName = false;
                    }
                }
            }

            prevClosedAttrList = closedAttrListThisToken;
            prevKind = kind;
        }

        return text.Length;
    }

    private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';
}
