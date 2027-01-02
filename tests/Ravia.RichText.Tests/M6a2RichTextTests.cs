using System.Text;
using Xunit;

namespace Ravia.RichText.Tests;

public sealed class M6a2RichTextTests
{
    [Fact]
    public void RichDocument_MutationsCoalescingSplitMergeAndUndoRedo_PreserveValidUtf8Boundaries()
    {
        RichDocument doc = RichDocument.FromPlainText("Hello 🌍 world");
        Assert.Equal(1, doc.BlockCount);

        // Toggle bold over "Hello" (bytes 0..5) and verify coalescing on re-toggle.
        var helloRange = new RichDocumentSelection(new RichDocumentPosition(0, 0), new RichDocumentPosition(0, 5));
        Assert.True(doc.ToggleMark(RichInlineMarks.Bold, helloRange));
        Assert.True(doc.HasMark(RichInlineMarks.Bold, helloRange));
        Assert.Equal(2, doc.GetBlock(0).RunCount);

        // Toggle off coalesces back to 1 run.
        Assert.True(doc.ToggleMark(RichInlineMarks.Bold, helloRange));
        Assert.False(doc.HasMark(RichInlineMarks.Bold, helloRange));
        Assert.Equal(1, doc.GetBlock(0).RunCount);

        // Undo restores Bold; Redo removes it again.
        Assert.True(doc.CanUndo);
        Assert.True(doc.Undo());
        Assert.True(doc.HasMark(RichInlineMarks.Bold, helloRange));
        Assert.True(doc.CanRedo);
        Assert.True(doc.Redo());
        Assert.False(doc.HasMark(RichInlineMarks.Bold, helloRange));

        // Mid-emoji byte offset clamps cleanly to UTF-8 scalar boundary on split.
        int emojiStart = Encoding.UTF8.GetByteCount("Hello ");
        _ = doc.SplitBlock(new RichDocumentPosition(0, emojiStart + 2));
        Assert.Equal(2, doc.BlockCount);
        Assert.Equal("Hello ", doc.GetBlock(0).GetPlainText());
        Assert.Equal("🌍 world", doc.GetBlock(1).GetPlainText());

        // Block kind conversion + merge.
        Assert.True(doc.SetBlockKind(RichBlockKind.Heading2, RichDocumentSelection.Collapsed(0, 0)));
        Assert.Equal(RichBlockKind.Heading2, doc.GetBlock(0).Kind);
        Assert.True(doc.MergeBlockWithPrevious(1));
        Assert.Equal(1, doc.BlockCount);
        Assert.Equal("Hello 🌍 world", doc.GetBlock(0).GetPlainText());

        // Link and text color mutations + ClearFormatting.
        Assert.True(doc.SetLink("https://ravia.dev", helloRange));
        Assert.False(doc.SetLink("javascript:alert(1)", helloRange));
        Assert.True(doc.SetTextColor(ColorToken.FromRgba(255, 0, 0, 255), helloRange));
        Assert.Equal("https://ravia.dev", doc.GetCommonLinkUrl(helloRange));
        Assert.True(doc.ClearFormatting(helloRange));
        Assert.Null(doc.GetCommonLinkUrl(helloRange));

        // InsertUtf8 with explicit typing marks + newline splits blocks; DeleteRange across blocks merges them.
        Assert.True(doc.InsertUtf8("A\nB"u8, RichInlineMarks.Bold | RichInlineMarks.Italic, RichDocumentSelection.Collapsed(0, 0)));
        Assert.Equal(2, doc.BlockCount);
        Assert.True(doc.HasMark(RichInlineMarks.Bold, new RichDocumentSelection(new(0, 0), new(0, 1))));
        Assert.Equal("A\nB", doc.GetSelectedPlainText(new RichDocumentSelection(new(0, 0), new(1, 1))));
        Assert.True(doc.DeleteRange(new RichDocumentSelection(new RichDocumentPosition(0, 0), new RichDocumentPosition(1, 1))));
        Assert.Equal(1, doc.BlockCount);
    }

    [Fact]
    public void RichDocumentHtmlCodec_SanitizesXssEnforcesMaxNestingDepthAndRoundTripsAllowedMarkup()
    {
        string dirty =
            "<h1>Title</h1>" +
            "<p><strong>Bold</strong> <em>Italic</em> <u>Under</u> <s>Strike</s> <code>code</code> " +
            "<a href=\"https://ravia.dev/?a=1&amp;b=2\" onclick=\"steal()\">SafeLink</a> " +
            "<a href=\"javascript:alert(1)\">BadJs</a> " +
            "<a href=\"data:text/html,<script>x</script>\">BadData</a></p>" +
            "<script>alert('xss')</script>" +
            "<style>body{display:none}</style>" +
            "<iframe src=\"https://evil.example\"></iframe>" +
            "<ul><li>One</li><li>Two</li></ul>" +
            "<ol><li>First</li></ol>" +
            "<blockquote>Quote &lt;tag&gt;</blockquote>";

        RichDocument doc = RichDocument.FromHtml(dirty);
        string sanitized = doc.ToHtml();

        Assert.DoesNotContain("<script", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<style", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<iframe", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("data:text/html", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alert('xss')", sanitized, StringComparison.Ordinal);

        Assert.Contains("<h1>Title</h1>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<strong>Bold</strong>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<em>Italic</em>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<u>Under</u>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<s>Strike</s>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<code>code</code>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<a href=\"https://ravia.dev/?a=1&amp;b=2\">SafeLink</a>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<ul><li>One</li><li>Two</li></ul>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<ol><li>First</li></ol>", sanitized, StringComparison.Ordinal);
        Assert.Contains("<blockquote>Quote &lt;tag&gt;</blockquote>", sanitized, StringComparison.Ordinal);

        // Excessive nesting (> MaxNestingDepth = 32) parses iteratively without stack overflow or throwing.
        var deep = new StringBuilder();
        for (int i = 0; i < 200; i++)
        {
            deep.Append("<b>");
        }

        deep.Append("SafeDeepText");
        for (int i = 0; i < 200; i++)
        {
            deep.Append("</b>");
        }

        RichDocument deepDoc = RichDocument.FromHtml(deep.ToString());
        Assert.Equal("SafeDeepText", deepDoc.ToPlainText());
    }

    [Fact]
    public void RichDocumentMarkdownCodec_RoundTripsHeadingsListsBlockquoteAndInlineMarks()
    {
        string md = "# Heading\n## Sub\n- Bullet **bold** *italic* ~~strike~~ `code`\n1. Numbered [Link](https://ravia.dev)\n> Quoted";
        RichDocument doc = RichDocument.FromMarkdown(md);
        Assert.Equal(5, doc.BlockCount);
        Assert.Equal(RichBlockKind.Heading1, doc.GetBlock(0).Kind);
        Assert.Equal(RichBlockKind.Heading2, doc.GetBlock(1).Kind);
        Assert.Equal(RichBlockKind.BulletListItem, doc.GetBlock(2).Kind);
        Assert.Equal(RichBlockKind.NumberedListItem, doc.GetBlock(3).Kind);
        Assert.Equal(RichBlockKind.BlockQuote, doc.GetBlock(4).Kind);

        string exported = doc.ToMarkdown();
        Assert.Equal(md, exported);
    }
}
