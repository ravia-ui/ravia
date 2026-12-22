using System.Text;
using Ravia.RichText;
using Ravia.Samples.M7d.Web.Showcases;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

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

    [Fact]
    public async Task CoordinatorSection8_WebGpuRichText_PasteAndMultilineIme()
    {
        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend);
        Assert.True(await gpuHost.InitializeAsync("ravia-webgpu-canvas", 800f, 600f, 1f));

        var doc = RichDocument.FromPlainText("Base");
        var editor = new RichTextEditor { Document = doc, AriaLabel = "GPU Notes" };
        ComponentId rootId = gpuHost.MountRoot(editor);
        _ = gpuHost.RenderFrame();

        // Focus EditorSurfaceKey via pointer click on the rendered editor.
        Assert.True(gpuHost.DispatchPointerDown(20f, 60f));
        Assert.True(gpuHost.DispatchPointerUp(20f, 60f));
        _ = gpuHost.RenderFrame();

        WebGpuImeOverlayState ime = gpuHost.GetImeOverlayState();
        Assert.True(ime.IsVisible);
        Assert.True(ime.IsMultiline);

        doc.Selection = RichDocumentSelection.Collapsed(0, doc.GetBlock(0).LengthBytes);
        byte[] pasted = Encoding.UTF8.GetBytes(" + pasted");
        Assert.True(gpuHost.DispatchImePaste(pasted));
        Assert.Equal("Base + pasted", doc.ToPlainText());
    }

    [Fact]
    public async Task WebGpuUnboundExternalSurface_DoesNotEmitAtlasKindImage()
    {
        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend);
        Assert.True(await gpuHost.InitializeAsync("ravia-webgpu-canvas", 800f, 600f, 1f));

        gpuHost.MountRoot(new UnboundVideoAndViewportComponent());
        _ = gpuHost.RenderFrame();

        for (int i = 0; i < gpuBackend.LastInstances.Length; i++)
        {
            uint kind = gpuBackend.LastInstances[i].PackedMeta & 0x0Fu;
            Assert.NotEqual(WebGpuPrimitiveInstance.KindImage, kind);
        }
    }

    private sealed class UnboundVideoAndViewportComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(400f),
                Height = Dimension.Px(400f),
                GapRow = 8f,
            };
            b.OpenCol(in root, selfId.Value, 1u);

            Style media = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(160f),
            };
            VideoProps videoProps = default;
            _ = b.OpenVideo(in media, in videoProps, selfId.Value, 2u);
            b.CloseVideo();

            _ = b.OpenGpuViewport(in media, viewport: null, selfId.Value, 3u);
            b.CloseGpuViewport();

            b.CloseCol();
        }
    }
}
