using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    private static void ApplyTokenListWithSpans(
        string tokenList,
        CompiledStyleSpec spec,
        SourceSpan valueSpan,
        int baseCharOffsetInValue,
        string fullRawValue,
        List<RazorDiagnosticInfo>? diagnostics,
        CustomThemeModel customTheme = default,
        bool resolveLogicalAsRtl = false,
        StylesheetPublicClassCatalog publicClasses = default)
    {
        if (string.IsNullOrWhiteSpace(tokenList))
        {
            return;
        }

        int i = 0;
        int len = tokenList.Length;
        while (i < len)
        {
            while (i < len && IsTokenWhitespace(tokenList[i]))
            {
                i++;
            }

            if (i >= len)
            {
                break;
            }

            int tokStart = i;
            while (i < len && !IsTokenWhitespace(tokenList[i]))
            {
                i++;
            }

            string token = tokenList.Substring(tokStart, i - tokStart);
            SourceSpan tokenSpan = ComputeSubSpan(valueSpan, fullRawValue, baseCharOffsetInValue + tokStart, token.Length);
            ParseSingleToken(token, spec, tokenSpan, diagnostics, customTheme, resolveLogicalAsRtl, publicClasses);
        }
    }

    internal static SourceSpan ComputeSubSpan(
        SourceSpan valueSpan,
        string fullRawValue,
        int relativeOffset,
        int length)
    {
        if (relativeOffset < 0 || valueSpan.Length == 0)
        {
            return valueSpan;
        }

        int line = valueSpan.Line;
        int col = valueSpan.Column;
        RazorParser.AdvanceLineColumn(fullRawValue, relativeOffset, ref line, ref col);
        return new SourceSpan(valueSpan.StartOffset + relativeOffset, length, line, col);
    }

    internal static bool TryLocateConditionalSubSpans(
        string rawValue,
        int atIdx,
        string innerExpr,
        string condExpr,
        string trueTokens,
        string falseTokens,
        out int condOffset,
        out int trueOffset,
        out int falseOffset)
    {
        int innerStart = atIdx + 2; // right after "@("
        condOffset = FindSubstringInSlice(rawValue, innerStart, innerExpr.Length, condExpr, 0);
        int afterCond = condOffset >= 0 ? condOffset + condExpr.Length : innerStart;
        int qMark = afterCond < rawValue.Length ? rawValue.IndexOf('?', afterCond) : -1;
        if (qMark < 0)
        {
            trueOffset = -1;
            falseOffset = -1;
            return false;
        }

        int firstQuote = qMark + 1 < rawValue.Length ? rawValue.IndexOf('"', qMark + 1) : -1;
        trueOffset = firstQuote >= 0 ? firstQuote + 1 : -1;
        int afterTrue = firstQuote >= 0 ? Math.Min(rawValue.Length, firstQuote + 1 + trueTokens.Length) : rawValue.Length;
        int colon = afterTrue < rawValue.Length ? rawValue.IndexOf(':', afterTrue) : -1;
        int secondQuote = colon >= 0 && colon + 1 < rawValue.Length ? rawValue.IndexOf('"', colon + 1) : -1;
        falseOffset = secondQuote >= 0 ? secondQuote + 1 : -1;
        return condOffset >= 0 && trueOffset >= 0 && falseOffset >= 0;
    }

    private static int FindSubstringInSlice(string source, int sliceStart, int sliceLength, string needle, int startAfter)
    {
        if (needle.Length == 0 || sliceStart < 0 || sliceStart >= source.Length)
        {
            return -1;
        }

        int maxEnd = Math.Min(source.Length, sliceStart + sliceLength);
        int searchStart = Math.Min(maxEnd, sliceStart + startAfter);
        int found = source.IndexOf(needle, searchStart, maxEnd - searchStart, StringComparison.Ordinal);
        return found;
    }

    private static bool IsTokenWhitespace(char c) => c == ' ' || c == '\t' || c == '\r' || c == '\n';
}
