namespace Ravia.Compiler.Parsing;

internal sealed partial class RazorParser
{
    private static SourceSpan ComputeTrimmedInnerSpan(
        int openDelimiterPos,
        int openDelimiterLine,
        int openDelimiterCol,
        string rawInner,
        string trimmed)
    {
        int innerStart = openDelimiterPos + 1;
        int line = openDelimiterLine;
        int col = openDelimiterCol + 1;

        int leadingIdx = rawInner.IndexOf(trimmed, StringComparison.Ordinal);
        if (leadingIdx < 0)
        {
            return new SourceSpan(innerStart, trimmed.Length, line, col);
        }

        AdvanceLineColumn(rawInner, leadingIdx, ref line, ref col);
        return new SourceSpan(innerStart + leadingIdx, trimmed.Length, line, col);
    }

    private static SourceSpan ComputeAttributeValueSpan(
        int quoteOpenPos,
        int quoteOpenLine,
        int quoteOpenCol,
        string rawValue,
        string extracted,
        bool stripAt)
    {
        int innerStart = quoteOpenPos + 1;
        int line = quoteOpenLine;
        int col = quoteOpenCol + 1;

        if (extracted.Length == 0)
        {
            return new SourceSpan(innerStart, 0, line, col);
        }

        int searchFrom = 0;
        if (stripAt)
        {
            int trimmedStart = 0;
            while (trimmedStart < rawValue.Length && char.IsWhiteSpace(rawValue[trimmedStart]))
            {
                trimmedStart++;
            }

            if (trimmedStart < rawValue.Length && rawValue[trimmedStart] == '@')
            {
                searchFrom = trimmedStart + 1;
                if (searchFrom < rawValue.Length && rawValue[searchFrom] == '(')
                {
                    searchFrom++;
                }
            }
        }

        int idx = rawValue.IndexOf(extracted, searchFrom, StringComparison.Ordinal);
        if (idx < 0)
        {
            return new SourceSpan(innerStart, rawValue.Length, line, col);
        }

        AdvanceLineColumn(rawValue, idx, ref line, ref col);
        return new SourceSpan(innerStart + idx, extracted.Length, line, col);
    }

    internal static void AdvanceLineColumn(string text, int endIndex, ref int line, ref int col)
    {
        int limit = endIndex < text.Length ? endIndex : text.Length;
        for (int i = 0; i < limit; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                if (i + 1 < limit && text[i + 1] == '\n')
                {
                    i++;
                }

                line++;
                col = 1;
            }
            else if (c == '\n')
            {
                line++;
                col = 1;
            }
            else
            {
                col++;
            }
        }
    }
}
