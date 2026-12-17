namespace Ravia.RichText;

/// <summary>Structural block kind for a paragraph or container element inside a <see cref="RichDocument"/>.</summary>
public enum RichBlockKind : byte
{
    /// <summary>Standard body paragraph (<c>&lt;p&gt;</c>).</summary>
    Paragraph = 0,

    /// <summary>Top-level heading (<c>&lt;h1&gt;</c>).</summary>
    Heading1 = 1,

    /// <summary>Second-level heading (<c>&lt;h2&gt;</c>).</summary>
    Heading2 = 2,

    /// <summary>Third-level heading (<c>&lt;h3&gt;</c>).</summary>
    Heading3 = 3,

    /// <summary>Unordered bulleted list item (<c>&lt;ul&gt;&lt;li&gt;</c>).</summary>
    BulletListItem = 4,

    /// <summary>Ordered numbered list item (<c>&lt;ol&gt;&lt;li&gt;</c>).</summary>
    NumberedListItem = 5,

    /// <summary>Indented block quotation (<c>&lt;blockquote&gt;</c>).</summary>
    BlockQuote = 6,
}

/// <summary>Inline character formatting marks applied to a <see cref="RichSpanRun"/>.</summary>
[Flags]
public enum RichInlineMarks : byte
{
    /// <summary>Plain unstyled text.</summary>
    None = 0,

    /// <summary>Bold weight (<c>&lt;strong&gt;</c>).</summary>
    Bold = 1 << 0,

    /// <summary>Italic slant (<c>&lt;em&gt;</c>).</summary>
    Italic = 1 << 1,

    /// <summary>Underline decoration (<c>&lt;u&gt;</c>).</summary>
    Underline = 1 << 2,

    /// <summary>Strikethrough decoration (<c>&lt;s&gt;</c>).</summary>
    Strikethrough = 1 << 3,

    /// <summary>Inline monospace code style (<c>&lt;code&gt;</c>).</summary>
    Code = 1 << 4,
}

/// <summary>Built-in toolbar presets for <see cref="RichTextEditor"/>.</summary>
public enum RichTextToolbarMode : byte
{
    /// <summary>Full formatting toolbar: Bold, Italic, Underline, Strike, Code, Headings, Lists, Quote, Undo, Redo.</summary>
    Standard = 0,

    /// <summary>Compact chat/comment toolbar: Bold, Italic, Underline, Code, Undo, Redo.</summary>
    Minimal = 1,

    /// <summary>Hides the built-in toolbar so apps can render custom controls bound to <see cref="RichDocument"/>.</summary>
    None = 2,
}

/// <summary>
/// A contiguous UTF-8 byte span inside a <see cref="RichBlock"/> carrying uniform inline marks,
/// optional foreground color override, and optional sanitized hyperlink URL.
/// </summary>
public readonly record struct RichSpanRun(
    int StartByte,
    int LengthBytes,
    RichInlineMarks Marks,
    ColorToken TextColor = default,
    string? LinkUrl = null)
{
    /// <summary>Exclusive end UTF-8 byte offset (<c>StartByte + LengthBytes</c>).</summary>
    public int EndByte => StartByte + LengthBytes;

    /// <summary>Returns <c>true</c> when formatting metadata (excluding byte range) matches <paramref name="other"/>.</summary>
    public bool HasSameStyleAs(in RichSpanRun other) =>
        Marks == other.Marks &&
        TextColor.Equals(other.TextColor) &&
        string.Equals(LinkUrl, other.LinkUrl, StringComparison.Ordinal);

    /// <inheritdoc />
    public bool Equals(RichSpanRun other) =>
        StartByte == other.StartByte &&
        LengthBytes == other.LengthBytes &&
        Marks == other.Marks &&
        TextColor.Equals(other.TextColor) &&
        string.Equals(LinkUrl, other.LinkUrl, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        unchecked
        {
            int h = StartByte;
            h = (h * 397) ^ LengthBytes;
            h = (h * 397) ^ (int)Marks;
            h = (h * 397) ^ TextColor.GetHashCode();
            h = (h * 397) ^ (LinkUrl is null ? 0 : StringComparer.Ordinal.GetHashCode(LinkUrl));
            return h;
        }
    }
}

/// <summary>Zero-based block index and UTF-8 byte offset within a <see cref="RichDocument"/>.</summary>
public readonly record struct RichDocumentPosition(int BlockIndex, int ByteOffset)
{
    /// <inheritdoc />
    public bool Equals(RichDocumentPosition other) =>
        BlockIndex == other.BlockIndex && ByteOffset == other.ByteOffset;

    /// <inheritdoc />
    public override int GetHashCode() => unchecked((BlockIndex * 397) ^ ByteOffset);
}

/// <summary>Anchor and focus positions describing a collapsed caret or multi-block selection.</summary>
public readonly record struct RichDocumentSelection(
    RichDocumentPosition Anchor,
    RichDocumentPosition Focus)
{
    /// <summary>Returns <c>true</c> when the selection spans zero bytes.</summary>
    public bool IsCollapsed => Anchor.Equals(Focus);

    /// <inheritdoc />
    public bool Equals(RichDocumentSelection other) =>
        Anchor.Equals(other.Anchor) && Focus.Equals(other.Focus);

    /// <inheritdoc />
    public override int GetHashCode() => unchecked((Anchor.GetHashCode() * 397) ^ Focus.GetHashCode());

    /// <summary>Normalized start position (earlier in document order).</summary>
    public RichDocumentPosition Start => IsBackward ? Focus : Anchor;

    /// <summary>Normalized end position (later in document order).</summary>
    public RichDocumentPosition End => IsBackward ? Anchor : Focus;

    /// <summary>Returns <c>true</c> when <see cref="Focus"/> precedes <see cref="Anchor"/>.</summary>
    public bool IsBackward =>
        Focus.BlockIndex < Anchor.BlockIndex ||
        (Focus.BlockIndex == Anchor.BlockIndex && Focus.ByteOffset < Anchor.ByteOffset);

    /// <summary>Creates a collapsed caret selection at (<paramref name="blockIndex"/>, <paramref name="byteOffset"/>).</summary>
    public static RichDocumentSelection Collapsed(int blockIndex, int byteOffset)
    {
        var pos = new RichDocumentPosition(Math.Max(0, blockIndex), Math.Max(0, byteOffset));
        return new RichDocumentSelection(pos, pos);
    }
}

/// <summary>Immutable snapshot of a <see cref="RichDocument"/> used for bounded undo/redo history.</summary>
public sealed class RichDocumentSnapshot
{
    internal RichDocumentSnapshot(BlockSnapshot[] blocks, RichDocumentSelection selection)
    {
        Blocks = blocks;
        Selection = selection;
    }

    internal BlockSnapshot[] Blocks { get; }

    /// <summary>Selection recorded when this snapshot was captured.</summary>
    public RichDocumentSelection Selection { get; }

    /// <summary>Number of blocks stored in this snapshot.</summary>
    public int BlockCount => Blocks.Length;

    internal readonly record struct BlockSnapshot(
        RichBlockKind Kind,
        byte[] Utf8Bytes,
        RichSpanRun[] Runs);
}
