using System.Text;

namespace Ravia.A2Ui;

/// <summary>
/// Pre-parsed inline Markdown span cached per text slot so steady-state <c>&lt;RichText&gt;</c>
/// emission allocates 0 B on the managed GC heap.
/// </summary>
internal readonly struct A2UiMarkdownSpan
{
    public readonly byte[] Utf8;
    public readonly ushort FontWeight;
    public readonly bool Italic;
    public readonly bool IsCode;
    public readonly string? LinkUrl;

    public A2UiMarkdownSpan(byte[] utf8, ushort fontWeight, bool italic, bool isCode, string? linkUrl)
    {
        Utf8 = utf8;
        FontWeight = fontWeight;
        Italic = italic;
        IsCode = isCode;
        LinkUrl = linkUrl;
    }
}

/// <summary>
/// Fast, non-backtracking inline Markdown parser (<c>**bold**</c>, <c>*italic*</c>, <c>`code`</c>,
/// <c>[label](url)</c>) run strictly on ingestion or data change (never per steady-state frame).
/// </summary>
internal static class A2UiMarkdownParser
{
    /// <summary>Returns <c>true</c> if <paramref name="text"/> might contain inline Markdown formatting.</summary>
    public static bool ContainsMarkdownTokens(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '*' or '`' or '[')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Parses inline Markdown tokens into flat pre-encoded UTF-8 spans.
    /// Returns <c>null</c> when no valid Markdown constructs were found (caller uses plain <c>FrameBuilder.Text</c>).
    /// </summary>
    public static A2UiMarkdownSpan[]? TryParse(string text)
    {
        if (string.IsNullOrEmpty(text) || !ContainsMarkdownTokens(text))
        {
            return null;
        }

        var spans = new List<A2UiMarkdownSpan>(4);
        var plain = new StringBuilder(text.Length);
        bool foundFormatting = false;

        int i = 0;
        while (i < text.Length)
        {
            // Inline code: `...`
            if (text[i] == '`')
            {
                int close = text.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    FlushPlain(plain, spans);
                    string code = text.Substring(i + 1, close - i - 1);
                    spans.Add(new A2UiMarkdownSpan(Encoding.UTF8.GetBytes(code), fontWeight: 600, italic: false, isCode: true, linkUrl: null));
                    foundFormatting = true;
                    i = close + 1;
                    continue;
                }
            }

            // Bold: **...**
            if (text[i] == '*' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int close = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    FlushPlain(plain, spans);
                    string bold = text.Substring(i + 2, close - (i + 2));
                    spans.Add(new A2UiMarkdownSpan(Encoding.UTF8.GetBytes(bold), fontWeight: 700, italic: false, isCode: false, linkUrl: null));
                    foundFormatting = true;
                    i = close + 2;
                    continue;
                }
            }

            // Italic: *...*
            if (text[i] == '*')
            {
                int close = text.IndexOf('*', i + 1);
                if (close > i + 1)
                {
                    FlushPlain(plain, spans);
                    string italicText = text.Substring(i + 1, close - (i + 1));
                    spans.Add(new A2UiMarkdownSpan(Encoding.UTF8.GetBytes(italicText), fontWeight: 0, italic: true, isCode: false, linkUrl: null));
                    foundFormatting = true;
                    i = close + 1;
                    continue;
                }
            }

            // Link: [label](url)
            if (text[i] == '[')
            {
                int closeBracket = text.IndexOf(']', i + 1);
                if (closeBracket > i + 1 && closeBracket + 1 < text.Length && text[closeBracket + 1] == '(')
                {
                    int closeParen = text.IndexOf(')', closeBracket + 2);
                    if (closeParen > closeBracket + 2)
                    {
                        FlushPlain(plain, spans);
                        string label = text.Substring(i + 1, closeBracket - (i + 1));
                        string url = text.Substring(closeBracket + 2, closeParen - (closeBracket + 2)).Trim();
                        bool safeScheme = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                                          url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
                        spans.Add(new A2UiMarkdownSpan(
                            Encoding.UTF8.GetBytes(label),
                            fontWeight: safeScheme ? (ushort)600 : (ushort)0,
                            italic: false,
                            isCode: false,
                            linkUrl: safeScheme ? url : null));
                        foundFormatting = true;
                        i = closeParen + 1;
                        continue;
                    }
                }
            }

            plain.Append(text[i++]);
        }

        if (!foundFormatting)
        {
            return null;
        }

        FlushPlain(plain, spans);
        return spans.ToArray();
    }

    private static void FlushPlain(StringBuilder plain, List<A2UiMarkdownSpan> spans)
    {
        if (plain.Length == 0)
        {
            return;
        }

        string chunk = plain.ToString();
        plain.Clear();
        spans.Add(new A2UiMarkdownSpan(Encoding.UTF8.GetBytes(chunk), fontWeight: 0, italic: false, isCode: false, linkUrl: null));
    }
}
