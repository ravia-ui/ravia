using Ravia.RichText;
using Ravia.Samples.M7d.Web.Showcases;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

[Collection("WebZeroGc")]
public sealed class Wave5CIntegrationTests
{
    [Fact]
    public void CoordinatorSection8_HtmlFocusTabIndex_CustomTextInput_AndRangeOnlyValueText()
    {
        var dom = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(dom);
        var doc = RichDocument.FromPlainText("Hello");
        var editor = new RichTextEditor { Document = doc, AriaLabel = "Notes", TestId = "rt-c8" };
        ComponentId rootId = host.MountRoot(editor, "ravia-root");
        _ = host.RenderFrame();

        // §8.2: Focusable non-native EditorSurfaceKey receives tabindex="0".
        Assert.True(dom.TryGetNodeAttribute(rootId.Value, RichTextEditor.EditorSurfaceKey, "tabindex", out string tabIndex));
        Assert.Equal("0", tabIndex);

        // §8.3: DispatchCustomTextInput routes printable UTF-8 text into RichTextEditor at 0 B GC.
        doc.Selection = RichDocumentSelection.Collapsed(0, doc.GetBlock(0).LengthBytes);
        Assert.True(host.DispatchCustomTextInput(rootId.Value, RichTextEditor.EditorBodyKey, "!"u8));
        Assert.Equal("Hello!", doc.ToPlainText());

        // Non-editable or unknown keys return false cleanly.
        Assert.False(host.DispatchCustomTextInput(rootId.Value, 999999u, "x"u8));
        Assert.False(host.DispatchCustomTextInput(0u, RichTextEditor.EditorBodyKey, "x"u8));

        // §8.1: Range roles (Slider) keep aria-valuetext, while non-range roles (Tabs / ChoicePicker / Group) omit it.
        var showcaseDom = new InMemoryWebDomBackend();
        using var showcaseHost = new RaviaWebHost(showcaseDom);
        ComponentId scRoot = showcaseHost.MountRoot<WebRichTextA2UiShowcase>("ravia-root");
        _ = showcaseHost.RenderFrame();
        string html = showcaseDom.RenderHtmlSnapshot();
        Assert.Contains("aria-valuetext=\"80\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-valuetext=\"Selected\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-valuetext=\"Unselected\"", html, StringComparison.Ordinal);

        // §8.1: Full WebRichTextA2UiShowcase dirty-frame RaviaWebHost render allocates 0 B managed GC
        // (WebTreeBuilder.RenderChild re-translates Tier-3 children on every dirty RenderWeb frame).
        for (int w = 0; w < 5; w++)
        {
            showcaseHost.Components.MarkComponentDirty(scRoot);
            _ = showcaseHost.RenderFrame();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < 20; f++)
        {
            showcaseHost.Components.MarkComponentDirty(scRoot);
            _ = showcaseHost.RenderFrame();
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }
}
