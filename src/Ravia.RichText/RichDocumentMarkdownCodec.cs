using System.Text;

namespace Ravia.RichText;

/// <summary>
/// Zero-reflection Markdown and PlainText parser/serializer for <see cref="RichDocument"/>.
/// Supports headings (<c>#</c>–<c>###</c>), bullet/numbered lists, blockquotes, and inline
/// bold (<c>**...**</c>), italic (<c>*...*</c>), strikethrough (<c>~~...~~</c>), code (<c>`...`</c>),
/// and sanitized links (<c>[label](url)</c>).
/// </summary>
public static class RichDocumentMarkdownCodec
{
    /// <summary>Creates a <see cref="RichDocument"/> from newline-separated plain text.</summary>
    public static RichDocument FromPlainText(string? text)
    {
        var doc = new RichDocument();
        if (string.IsNullOrEmpty(text))
        {
            return doc;
        }

        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string[] lines = normalized.Split('\n');
        var blocks = new List<RichBlock>(lines.Length);
        for (int i = 0; i < lines.Length; i++)
        {
            var block = new RichBlock(RichBlockKind.Paragraph);
            if (lines[i].Length > 0)
            {
                block.SetPlainUtf8(Encoding.UTF8.GetBytes(lines[i]));
            }

            blocks.Add(block);
        }

        doc.ReplaceAllBlocks(blocks);
        return doc;
    }

    /// <summary>Serializes <paramref name="document"/> to newline-separated plain text.</summary>
    public static string ToPlainText(RichDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var sb = new StringBuilder(128);
        for (int i = 0; i < document.BlockCount; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            sb.Append(document.GetBlock(i).GetPlainText());
        }

        return sb.ToString();
    }

    /// <summary>Parses a Markdown string into a <see cref="RichDocument"/>.</summary>
    public static RichDocument FromMarkdown(string? markdown)
    {
        var doc = new RichDocument();
        if (string.IsNullOrEmpty(markdown))
        {
            return doc;
        }

        string normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string[] lines = normalized.Split('\n');
        var blocks = new List<RichBlock>(lines.Length);

        for (int i = 0; i < lines.Length; i++)
        {
            ReadOnlySpan<char> line = lines[i].AsSpan();
            RichBlockKind kind = ParseBlockPrefix(line, out ReadOnlySpan<char> content);
            var block = new RichBlock(kind);
            ParseInlineMarkdown(block, content);
            blocks.Add(block);
        }

        doc.ReplaceAllBlocks(blocks);
        return doc;
    }

    /// <summary>Serializes <paramref name="document"/> to Markdown.</summary>
    public static string ToMarkdown(RichDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var sb = new StringBuilder(256);
        int numberedIndex = 0;

        for (int i = 0; i < document.BlockCount; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            RichBlock block = document.GetBlock(i);
            if (block.Kind == RichBlockKind.NumberedListItem)
            {
                numberedIndex++;
                sb.Append(numberedIndex).Append(". ");
            }
            else
            {
                numberedIndex = 0;
                switch (block.Kind)
                {
                    case RichBlockKind.Heading1:
                        sb.Append("# ");
                        break;
                    case RichBlockKind.Heading2:
                        sb.Append("## ");
                        break;
                    case RichBlockKind.Heading3:
                        sb.Append("### ");
                        break;
                    case RichBlockKind.BulletListItem:
                        sb.Append("- ");
                        break;
                    case RichBlockKind.BlockQuote:
                        sb.Append("> ");
                        break;
                }
            }

            SerializeBlockRuns(sb, block);
        }

        return sb.ToString();
    }

    private static RichBlockKind ParseBlockPrefix(ReadOnlySpan<char> line, out ReadOnlySpan<char> content)
    {
        if (line.StartsWith("### ", StringComparison.Ordinal))
        {
            content = line[4..];
            return RichBlockKind.Heading3;
        }

        if (line.StartsWith("## ", StringComparison.Ordinal))
        {
            content = line[3..];
            return RichBlockKind.Heading2;
        }

        if (line.StartsWith("# ", StringComparison.Ordinal))
        {
            content = line[2..];
            return RichBlockKind.Heading1;
        }

        if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
        {
            content = line[2..];
            return RichBlockKind.BulletListItem;
        }

        if (line.StartsWith("> ", StringComparison.Ordinal))
        {
            content = line[2..];
            return RichBlockKind.BlockQuote;
        }

        int digits = 0;
        while (digits < line.Length && char.IsAsciiDigit(line[digits]))
        {
            digits++;
        }

        if (digits > 0 && digits + 1 < line.Length && line[digits] == '.' && line[digits + 1] == ' ')
        {
            content = line[(digits + 2)..];
            return RichBlockKind.NumberedListItem;
        }

        content = line;
        return RichBlockKind.Paragraph;
    }

    private static void ParseInlineMarkdown(RichBlock block, ReadOnlySpan<char> text)
    {
        int i = 0;
        int plainStart = 0;

        while (i < text.Length)
        {
            // Inline code: `...`
            if (text[i] == '`')
            {
                int close = text[(i + 1)..].IndexOf('`');
                if (close > 0)
                {
                    FlushPlain(block, text[plainStart..i]);
                    AppendUtf8(block, text.Slice(i + 1, close), RichInlineMarks.Code);
                    i = i + 1 + close + 1;
                    plainStart = i;
                    continue;
                }
            }

            // Bold: **...**
            if (i + 1 < text.Length && text[i] == '*' && text[i + 1] == '*')
            {
                int close = text[(i + 2)..].IndexOf("**", StringComparison.Ordinal);
                if (close > 0)
                {
                    FlushPlain(block, text[plainStart..i]);
                    AppendUtf8(block, text.Slice(i + 2, close), RichInlineMarks.Bold);
                    i = i + 2 + close + 2;
                    plainStart = i;
                    continue;
                }
            }

            // Strikethrough: ~~...~~
            if (i + 1 < text.Length && text[i] == '~' && text[i + 1] == '~')
            {
                int close = text[(i + 2)..].IndexOf("~~", StringComparison.Ordinal);
                if (close > 0)
                {
                    FlushPlain(block, text[plainStart..i]);
                    AppendUtf8(block, text.Slice(i + 2, close), RichInlineMarks.Strikethrough);
                    i = i + 2 + close + 2;
                    plainStart = i;
                    continue;
                }
            }

            // Italic: *...*
            if (text[i] == '*')
            {
                int close = text[(i + 1)..].IndexOf('*');
                if (close > 0)
                {
                    FlushPlain(block, text[plainStart..i]);
                    AppendUtf8(block, text.Slice(i + 1, close), RichInlineMarks.Italic);
                    i = i + 1 + close + 1;
                    plainStart = i;
                    continue;
                }
            }

            // Link: [label](url)
            if (text[i] == '[')
            {
                int closeBracket = text[(i + 1)..].IndexOf(']');
                if (closeBracket > 0 &&
                    i + 1 + closeBracket + 1 < text.Length &&
                    text[i + 1 + closeBracket + 1] == '(')
                {
                    int urlStart = i + 1 + closeBracket + 2;
                    int closeParen = text[urlStart..].IndexOf(')');
                    if (closeParen > 0)
                    {
                        FlushPlain(block, text[plainStart..i]);
                        ReadOnlySpan<char> label = text.Slice(i + 1, closeBracket);
                        string? safeUrl = RichDocumentHtmlCodec.SanitizeUrl(text.Slice(urlStart, closeParen).ToString());
                        AppendUtf8(block, label, RichInlineMarks.None, safeUrl);
                        i = urlStart + closeParen + 1;
                        plainStart = i;
                        continue;
                    }
                }
            }

            i++;
        }

        FlushPlain(block, text[plainStart..]);
    }

    private static void FlushPlain(RichBlock block, ReadOnlySpan<char> slice)
    {
        if (!slice.IsEmpty)
        {
            AppendUtf8(block, slice, RichInlineMarks.None);
        }
    }

    private static void AppendUtf8(RichBlock block, ReadOnlySpan<char> slice, RichInlineMarks marks, string? linkUrl = null)
    {
        if (slice.IsEmpty)
        {
            return;
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(slice.ToString());
        block.AppendRun(utf8, marks, default, linkUrl);
    }

    private static void SerializeBlockRuns(StringBuilder sb, RichBlock block)
    {
        ReadOnlySpan<byte> utf8 = block.Utf8Span;
        ReadOnlySpan<RichSpanRun> runs = block.Runs;
        for (int i = 0; i < runs.Length; i++)
        {
            RichSpanRun run = runs[i];
            if (run.LengthBytes <= 0 || run.StartByte < 0 || run.EndByte > utf8.Length)
            {
                continue;
            }

            string text = Encoding.UTF8.GetString(utf8.Slice(run.StartByte, run.LengthBytes));
            string? safeLink = RichDocumentHtmlCodec.SanitizeUrl(run.LinkUrl);

            if (safeLink is not null)
            {
                sb.Append('[');
            }

            if ((run.Marks & RichInlineMarks.Bold) != 0)
            {
                sb.Append("**");
            }

            if ((run.Marks & RichInlineMarks.Italic) != 0)
            {
                sb.Append('*');
            }

            if ((run.Marks & RichInlineMarks.Strikethrough) != 0)
            {
                sb.Append("~~");
            }

            if ((run.Marks & RichInlineMarks.Code) != 0)
            {
                sb.Append('`');
            }

            sb.Append(text);

            if ((run.Marks & RichInlineMarks.Code) != 0)
            {
                sb.Append('`');
            }

            if ((run.Marks & RichInlineMarks.Strikethrough) != 0)
            {
                sb.Append("~~");
            }

            if ((run.Marks & RichInlineMarks.Italic) != 0)
            {
                sb.Append('*');
            }

            if ((run.Marks & RichInlineMarks.Bold) != 0)
            {
                sb.Append("**");
            }

            if (safeLink is not null)
            {
                sb.Append("](").Append(safeLink).Append(')');
            }
        }
    }
}
