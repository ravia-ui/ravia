using System.Text;

namespace Ravia.RichText;

/// <summary>
/// Zero-reflection, iterative allowlist Safe HTML parser/sanitizer and serializer for <see cref="RichDocument"/>.
/// Enforces <see cref="MaxNestingDepth"/>, strips executable/unsupported tags (<c>&lt;script&gt;</c>,
/// <c>&lt;style&gt;</c>, <c>&lt;iframe&gt;</c>, <c>on*</c> attributes), validates <c>href</c> URL schemes
/// (<c>http:</c>, <c>https:</c>, <c>mailto:</c>), and escapes all output text and attributes.
/// </summary>
public static class RichDocumentHtmlCodec
{
    /// <summary>Hard maximum element nesting depth accepted by the iterative HTML parser.</summary>
    public const int MaxNestingDepth = 32;

    private readonly record struct OpenTag(
        string TagName,
        RichInlineMarks PreviousMarks,
        string? PreviousLink,
        bool OpenedBlock,
        bool IsListContainer,
        RichBlockKind PreviousListKind);

    /// <summary>
    /// Validates and normalizes a hyperlink URL, permitting only <c>http://</c>, <c>https://</c>,
    /// and <c>mailto:</c> schemes (rejecting <c>javascript:</c>, <c>data:</c>, <c>vbscript:</c>, and control chars).
    /// </summary>
    public static string? SanitizeUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return null;
        }

        string trimmed = rawUrl.Trim();
        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (c <= 0x1F || c == 0x7F)
            {
                return null;
            }
        }

        if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return null;
    }

    /// <summary>Parses and sanitizes untrusted HTML into a <see cref="RichDocument"/> iteratively without reflection.</summary>
    public static RichDocument Parse(string? html) => FromHtml(html);

    /// <summary>Parses and sanitizes untrusted HTML into a <see cref="RichDocument"/> iteratively without reflection.</summary>
    public static RichDocument FromHtml(string? html)
    {
        var doc = new RichDocument();
        if (string.IsNullOrEmpty(html))
        {
            return doc;
        }

        var blocks = new List<RichBlock>();
        RichBlock? currentBlock = null;
        var tagStack = new List<OpenTag>(16);
        RichInlineMarks activeMarks = RichInlineMarks.None;
        string? activeLink = null;
        RichBlockKind activeListItemKind = RichBlockKind.BulletListItem;
        string? skipUntilCloseTag = null;
        int skipDepth = 0;

        int i = 0;
        int len = html.Length;
        while (i < len)
        {
            int lt = html.IndexOf('<', i);
            if (lt < 0)
            {
                if (skipUntilCloseTag is null)
                {
                    AppendHtmlText(ref currentBlock, blocks, html.AsSpan(i), activeMarks, activeLink);
                }

                break;
            }

            if (lt > i && skipUntilCloseTag is null)
            {
                AppendHtmlText(ref currentBlock, blocks, html.AsSpan(i, lt - i), activeMarks, activeLink);
            }

            // HTML comment: <!-- ... -->
            if (lt + 3 < len && html[lt + 1] == '!' && html[lt + 2] == '-' && html[lt + 3] == '-')
            {
                int commentEnd = html.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                i = commentEnd >= 0 ? commentEnd + 3 : len;
                continue;
            }

            int gt = FindTagEnd(html, lt + 1);
            if (gt < 0)
            {
                break;
            }

            ReadOnlySpan<char> tagContent = html.AsSpan(lt + 1, gt - lt - 1).Trim();
            i = gt + 1;
            if (tagContent.IsEmpty)
            {
                continue;
            }

            bool isClosing = tagContent[0] == '/';
            if (isClosing)
            {
                tagContent = tagContent[1..].TrimStart();
            }

            bool selfClosing = !isClosing && tagContent.Length > 0 && tagContent[^1] == '/';
            if (selfClosing)
            {
                tagContent = tagContent[..^1].TrimEnd();
            }

            int nameEnd = 0;
            while (nameEnd < tagContent.Length && IsTagNameChar(tagContent[nameEnd]))
            {
                nameEnd++;
            }

            if (nameEnd == 0)
            {
                continue;
            }

            string tagName = tagContent[..nameEnd].ToString().ToLowerInvariant();
            ReadOnlySpan<char> attrSpan = tagContent[nameEnd..];

            if (skipUntilCloseTag is not null)
            {
                if (string.Equals(tagName, skipUntilCloseTag, StringComparison.Ordinal))
                {
                    if (isClosing)
                    {
                        skipDepth--;
                        if (skipDepth <= 0)
                        {
                            skipUntilCloseTag = null;
                            skipDepth = 0;
                        }
                    }
                    else if (!selfClosing)
                    {
                        skipDepth++;
                    }
                }

                continue;
            }

            if (isClosing)
            {
                PopTag(tagName, tagStack, ref activeMarks, ref activeLink, ref activeListItemKind, ref currentBlock);
                continue;
            }

            // Completely strip dangerous container subtrees.
            if (tagName is "script" or "style" or "iframe" or "object" or "embed" or "svg" or "math" or "noscript" or "template")
            {
                if (!selfClosing)
                {
                    skipUntilCloseTag = tagName;
                    skipDepth = 1;
                }

                continue;
            }

            if (tagName == "br")
            {
                EnsureBlock(ref currentBlock, blocks, RichBlockKind.Paragraph);
                currentBlock = new RichBlock(currentBlock!.Kind);
                blocks.Add(currentBlock);
                continue;
            }

            if (tagStack.Count >= MaxNestingDepth)
            {
                continue;
            }

            switch (tagName)
            {
                case "p":
                case "div":
                    currentBlock = new RichBlock(RichBlockKind.Paragraph);
                    blocks.Add(currentBlock);
                    if (!selfClosing)
                    {
                        tagStack.Add(new OpenTag(tagName, activeMarks, activeLink, OpenedBlock: true, IsListContainer: false, activeListItemKind));
                    }

                    break;

                case "h1":
                    currentBlock = new RichBlock(RichBlockKind.Heading1);
                    blocks.Add(currentBlock);
                    if (!selfClosing)
                    {
                        tagStack.Add(new OpenTag(tagName, activeMarks, activeLink, OpenedBlock: true, IsListContainer: false, activeListItemKind));
                    }

                    break;

                case "h2":
                    currentBlock = new RichBlock(RichBlockKind.Heading2);
                    blocks.Add(currentBlock);
                    if (!selfClosing)
                    {
                        tagStack.Add(new OpenTag(tagName, activeMarks, activeLink, OpenedBlock: true, IsListContainer: false, activeListItemKind));
                    }

                    break;

                case "h3":
                    currentBlock = new RichBlock(RichBlockKind.Heading3);
                    blocks.Add(currentBlock);
                    if (!selfClosing)
                    {
                        tagStack.Add(new OpenTag(tagName, activeMarks, activeLink, OpenedBlock: true, IsListContainer: false, activeListItemKind));
                    }

                    break;

                case "blockquote":
                    currentBlock = new RichBlock(RichBlockKind.BlockQuote);
                    blocks.Add(currentBlock);
                    if (!selfClosing)
                    {
                        tagStack.Add(new OpenTag(tagName, activeMarks, activeLink, OpenedBlock: true, IsListContainer: false, activeListItemKind));
                    }

                    break;

                case "ul":
                case "ol":
                    RichBlockKind prevList = activeListItemKind;
                    activeListItemKind = tagName == "ol" ? RichBlockKind.NumberedListItem : RichBlockKind.BulletListItem;
                    currentBlock = null;
                    if (!selfClosing)
                    {
                        tagStack.Add(new OpenTag(tagName, activeMarks, activeLink, OpenedBlock: false, IsListContainer: true, prevList));
                    }

                    break;

                case "li":
                    currentBlock = new RichBlock(activeListItemKind);
                    blocks.Add(currentBlock);
                    if (!selfClosing)
                    {
                        tagStack.Add(new OpenTag(tagName, activeMarks, activeLink, OpenedBlock: true, IsListContainer: false, activeListItemKind));
                    }

                    break;

                case "strong":
                case "b":
                    PushInlineTag(tagName, RichInlineMarks.Bold, selfClosing, tagStack, ref activeMarks, activeLink, activeListItemKind);
                    break;

                case "em":
                case "i":
                    PushInlineTag(tagName, RichInlineMarks.Italic, selfClosing, tagStack, ref activeMarks, activeLink, activeListItemKind);
                    break;

                case "u":
                    PushInlineTag(tagName, RichInlineMarks.Underline, selfClosing, tagStack, ref activeMarks, activeLink, activeListItemKind);
                    break;

                case "s":
                case "del":
                case "strike":
                    PushInlineTag(tagName, RichInlineMarks.Strikethrough, selfClosing, tagStack, ref activeMarks, activeLink, activeListItemKind);
                    break;

                case "code":
                    PushInlineTag(tagName, RichInlineMarks.Code, selfClosing, tagStack, ref activeMarks, activeLink, activeListItemKind);
                    break;

                case "a":
                    if (!selfClosing)
                    {
                        string? href = ExtractSanitizedHref(attrSpan);
                        tagStack.Add(new OpenTag(tagName, activeMarks, activeLink, OpenedBlock: false, IsListContainer: false, activeListItemKind));
                        activeLink = href;
                    }

                    break;
            }
        }

        doc.ReplaceAllBlocks(blocks);
        return doc;
    }

    /// <summary>Serializes <paramref name="document"/> to sanitized Safe HTML with full entity escaping.</summary>
    public static string ToHtml(RichDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var sb = new StringBuilder(256);
        RichBlockKind? openList = null;

        for (int i = 0; i < document.BlockCount; i++)
        {
            RichBlock block = document.GetBlock(i);
            bool isList = block.Kind is RichBlockKind.BulletListItem or RichBlockKind.NumberedListItem;
            if (isList)
            {
                if (openList != block.Kind)
                {
                    CloseOpenList(sb, ref openList);
                    sb.Append(block.Kind == RichBlockKind.NumberedListItem ? "<ol>" : "<ul>");
                    openList = block.Kind;
                }

                sb.Append("<li>");
                SerializeBlockRuns(sb, block);
                sb.Append("</li>");
            }
            else
            {
                CloseOpenList(sb, ref openList);
                string tag = block.Kind switch
                {
                    RichBlockKind.Heading1 => "h1",
                    RichBlockKind.Heading2 => "h2",
                    RichBlockKind.Heading3 => "h3",
                    RichBlockKind.BlockQuote => "blockquote",
                    _ => "p",
                };
                sb.Append('<').Append(tag).Append('>');
                SerializeBlockRuns(sb, block);
                sb.Append("</").Append(tag).Append('>');
            }
        }

        CloseOpenList(sb, ref openList);
        return sb.ToString();
    }

    private static void CloseOpenList(StringBuilder sb, ref RichBlockKind? openList)
    {
        if (openList == RichBlockKind.BulletListItem)
        {
            sb.Append("</ul>");
        }
        else if (openList == RichBlockKind.NumberedListItem)
        {
            sb.Append("</ol>");
        }

        openList = null;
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

            string? safeLink = SanitizeUrl(run.LinkUrl);
            if (safeLink is not null)
            {
                sb.Append("<a href=\"");
                AppendEscapedHtml(sb, safeLink);
                sb.Append("\">");
            }

            if ((run.Marks & RichInlineMarks.Bold) != 0)
            {
                sb.Append("<strong>");
            }

            if ((run.Marks & RichInlineMarks.Italic) != 0)
            {
                sb.Append("<em>");
            }

            if ((run.Marks & RichInlineMarks.Underline) != 0)
            {
                sb.Append("<u>");
            }

            if ((run.Marks & RichInlineMarks.Strikethrough) != 0)
            {
                sb.Append("<s>");
            }

            if ((run.Marks & RichInlineMarks.Code) != 0)
            {
                sb.Append("<code>");
            }

            string text = Encoding.UTF8.GetString(utf8.Slice(run.StartByte, run.LengthBytes));
            AppendEscapedHtml(sb, text);

            if ((run.Marks & RichInlineMarks.Code) != 0)
            {
                sb.Append("</code>");
            }

            if ((run.Marks & RichInlineMarks.Strikethrough) != 0)
            {
                sb.Append("</s>");
            }

            if ((run.Marks & RichInlineMarks.Underline) != 0)
            {
                sb.Append("</u>");
            }

            if ((run.Marks & RichInlineMarks.Italic) != 0)
            {
                sb.Append("</em>");
            }

            if ((run.Marks & RichInlineMarks.Bold) != 0)
            {
                sb.Append("</strong>");
            }

            if (safeLink is not null)
            {
                sb.Append("</a>");
            }
        }
    }

    private static void AppendEscapedHtml(StringBuilder sb, string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            switch (c)
            {
                case '&':
                    sb.Append("&amp;");
                    break;
                case '<':
                    sb.Append("&lt;");
                    break;
                case '>':
                    sb.Append("&gt;");
                    break;
                case '"':
                    sb.Append("&quot;");
                    break;
                case '\'':
                    sb.Append("&#39;");
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }
    }

    private static void PushInlineTag(
        string tagName,
        RichInlineMarks mark,
        bool selfClosing,
        List<OpenTag> tagStack,
        ref RichInlineMarks activeMarks,
        string? activeLink,
        RichBlockKind activeListItemKind)
    {
        if (selfClosing)
        {
            return;
        }

        tagStack.Add(new OpenTag(tagName, activeMarks, activeLink, OpenedBlock: false, IsListContainer: false, activeListItemKind));
        activeMarks |= mark;
    }

    private static void PopTag(
        string tagName,
        List<OpenTag> tagStack,
        ref RichInlineMarks activeMarks,
        ref string? activeLink,
        ref RichBlockKind activeListItemKind,
        ref RichBlock? currentBlock)
    {
        for (int idx = tagStack.Count - 1; idx >= 0; idx--)
        {
            if (!string.Equals(tagStack[idx].TagName, tagName, StringComparison.Ordinal))
            {
                continue;
            }

            OpenTag matched = tagStack[idx];
            activeMarks = matched.PreviousMarks;
            activeLink = matched.PreviousLink;
            if (matched.IsListContainer)
            {
                activeListItemKind = matched.PreviousListKind;
            }

            if (matched.OpenedBlock)
            {
                currentBlock = null;
            }

            tagStack.RemoveRange(idx, tagStack.Count - idx);
            return;
        }
    }

    private static void EnsureBlock(ref RichBlock? currentBlock, List<RichBlock> blocks, RichBlockKind defaultKind)
    {
        if (currentBlock is null)
        {
            currentBlock = new RichBlock(defaultKind);
            blocks.Add(currentBlock);
        }
    }

    private static void AppendHtmlText(
        ref RichBlock? currentBlock,
        List<RichBlock> blocks,
        ReadOnlySpan<char> raw,
        RichInlineMarks marks,
        string? link)
    {
        string decoded = DecodeHtmlEntities(raw);
        if (decoded.Length == 0)
        {
            return;
        }

        if (currentBlock is null && string.IsNullOrWhiteSpace(decoded))
        {
            return;
        }

        EnsureBlock(ref currentBlock, blocks, RichBlockKind.Paragraph);
        byte[] utf8 = Encoding.UTF8.GetBytes(decoded);
        currentBlock!.AppendRun(utf8, marks, default, link);
    }

    private static string DecodeHtmlEntities(ReadOnlySpan<char> raw)
    {
        if (raw.IndexOf('&') < 0)
        {
            return raw.ToString();
        }

        var sb = new StringBuilder(raw.Length);
        int i = 0;
        while (i < raw.Length)
        {
            if (raw[i] == '&')
            {
                int semi = raw[i..].IndexOf(';');
                if (semi > 1 && semi <= 10)
                {
                    ReadOnlySpan<char> entity = raw.Slice(i + 1, semi - 1);
                    if (TryDecodeEntity(entity, out string? replacement))
                    {
                        sb.Append(replacement);
                        i += semi + 1;
                        continue;
                    }
                }
            }

            sb.Append(raw[i]);
            i++;
        }

        return sb.ToString();
    }

    private static bool TryDecodeEntity(ReadOnlySpan<char> entity, out string? decoded)
    {
        if (entity.Equals("amp", StringComparison.OrdinalIgnoreCase))
        {
            decoded = "&";
            return true;
        }

        if (entity.Equals("lt", StringComparison.OrdinalIgnoreCase))
        {
            decoded = "<";
            return true;
        }

        if (entity.Equals("gt", StringComparison.OrdinalIgnoreCase))
        {
            decoded = ">";
            return true;
        }

        if (entity.Equals("quot", StringComparison.OrdinalIgnoreCase))
        {
            decoded = "\"";
            return true;
        }

        if (entity.Equals("#39", StringComparison.Ordinal) || entity.Equals("apos", StringComparison.OrdinalIgnoreCase))
        {
            decoded = "'";
            return true;
        }

        if (entity.Equals("nbsp", StringComparison.OrdinalIgnoreCase))
        {
            decoded = " ";
            return true;
        }

        if (entity.Length >= 2 && entity[0] == '#')
        {
            int codePoint;
            bool parsed = entity[1] is 'x' or 'X'
                ? int.TryParse(entity[2..], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out codePoint)
                : int.TryParse(entity[1..], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out codePoint);
            if (parsed && Rune.TryCreate(codePoint, out Rune rune))
            {
                decoded = rune.ToString();
                return true;
            }
        }

        decoded = null;
        return false;
    }

    private static string? ExtractSanitizedHref(ReadOnlySpan<char> attrs)
    {
        int i = 0;
        while (i < attrs.Length)
        {
            while (i < attrs.Length && char.IsWhiteSpace(attrs[i]))
            {
                i++;
            }

            int nameStart = i;
            while (i < attrs.Length && attrs[i] != '=' && !char.IsWhiteSpace(attrs[i]))
            {
                i++;
            }

            ReadOnlySpan<char> name = attrs[nameStart..i];
            while (i < attrs.Length && char.IsWhiteSpace(attrs[i]))
            {
                i++;
            }

            ReadOnlySpan<char> value = ReadOnlySpan<char>.Empty;
            if (i < attrs.Length && attrs[i] == '=')
            {
                i++;
                while (i < attrs.Length && char.IsWhiteSpace(attrs[i]))
                {
                    i++;
                }

                if (i < attrs.Length && attrs[i] is '"' or '\'')
                {
                    char quote = attrs[i++];
                    int valStart = i;
                    while (i < attrs.Length && attrs[i] != quote)
                    {
                        i++;
                    }

                    value = attrs[valStart..i];
                    if (i < attrs.Length)
                    {
                        i++;
                    }
                }
                else
                {
                    int valStart = i;
                    while (i < attrs.Length && !char.IsWhiteSpace(attrs[i]))
                    {
                        i++;
                    }

                    value = attrs[valStart..i];
                }
            }

            if (name.Equals("href", StringComparison.OrdinalIgnoreCase))
            {
                string decoded = DecodeHtmlEntities(value);
                return SanitizeUrl(decoded);
            }
        }

        return null;
    }

    private static int FindTagEnd(string html, int start)
    {
        char quote = '\0';
        for (int i = start; i < html.Length; i++)
        {
            char c = html[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '>')
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsTagNameChar(char c) =>
        (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-';
}
