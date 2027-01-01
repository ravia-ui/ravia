using Ravia.Samples.M7d.Web.Showcases;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneBW6bTopLayerAndRichTextTests
{
    private sealed class NativeRichTextComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default, selfId.Value, 1u);
            b.BeginRichText(Style.Default, default, selfId.Value, 2u, InteractionFlags.Clickable, eventSlotId: 5);
            b.AddRichTextSpan("Intro.\nLine 2 "u8);
            var linkSpan = new RichTextSpan
            {
                Color = ColorToken.FromRgba(59, 130, 246, 255),
                FontSize = 15f,
                FontWeight = 700,
                Flags = RichTextSpanFlags.Underline,
                LinkId = 42,
            };
            b.AddRichTextSpan("Docs"u8, in linkSpan);
            b.EndRichText();
            b.CloseCol();
        }
    }

    [Fact]
    public void RichText_MultiSpanClickableAndSelectionArea_DomParity()
    {
        // Part A: Compiled .ravia <RichText> with styled <Span>, clickable <Span OnClick>, <br/>, @if, and <SelectionArea>/<SelectionOptOut>.
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var showcase = new WebDomParityShowcase();

        host.MountRoot(showcase, "#app");
        host.RenderFrame();

        string html = backend.RenderHtmlSnapshot();
        Assert.Contains("data-testid=\"b6b-selection\"", html, StringComparison.Ordinal);
        Assert.Contains("select-text", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"b6b-optout\"", html, StringComparison.Ordinal);
        Assert.Contains("select-none", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"b6b-richtext\"", html, StringComparison.Ordinal);
        Assert.Contains("<p ", html, StringComparison.Ordinal);
        Assert.Contains("<br />", html, StringComparison.Ordinal);
        Assert.Contains("role=\"link\"", html, StringComparison.Ordinal);
        Assert.Contains("tabindex=\"0\"", html, StringComparison.Ordinal);
        Assert.Contains("release notes", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Notes opened", html, StringComparison.Ordinal);

        // Find the clickable <Span OnClick> by role="link" and dispatch Click.
        Assert.True(backend.TryFindNodeByRole("link", out uint spanComp, out uint spanKey, out ushort spanSlot));
        Assert.NotEqual((ushort)0, spanSlot);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(spanComp, spanKey, spanSlot, UiEventKind.Click)));
        Assert.Equal(1, showcase.SpanClicks);

        host.RenderFrame();
        Assert.Contains("Notes opened", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // Part B: FrameArena Tier-3 translation of native ElementKind.RichText (ActiveRichTextSpans + LinkId).
        var nativeBackend = new InMemoryWebDomBackend();
        using var nativeHost = new RaviaWebHost(nativeBackend);
        var nativeRt = new NativeRichTextComponent();
        nativeHost.MountRoot(nativeRt, "#app");
        nativeHost.RenderFrame();

        string nativeHtml = nativeBackend.RenderHtmlSnapshot();
        Assert.Contains("ravia-richtext", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("Intro.", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("<br />", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("Line 2 ", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("Docs", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("role=\"link\"", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("tabindex=\"0\"", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("text-decoration:underline;", nativeHtml, StringComparison.Ordinal);
    }
}
