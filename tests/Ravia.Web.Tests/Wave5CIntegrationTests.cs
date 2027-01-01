using System.Text;
using Ravia.RichText;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class Wave5CIntegrationTests
{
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
