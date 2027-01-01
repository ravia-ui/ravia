using System.Text;
using Ravia.Navigation;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

/// <summary>
/// M12 Wave 5A edge cases that render components of <c>Ravia.Samples.M7d.Web</c>: built-in icons, image focal point
/// and zoom, atlas layout, and SPA links in the WebGPU host.
/// </summary>
[Collection("WebZeroGc")]
public sealed class Wave5AWebCoverageTests
{
    private sealed class BracketDimensionComponent : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId self)
        {
            b.OpenElement(
                WebNodeKind.Box,
                self.Value,
                1u,
                "w-[120px] h-[48px] min-w-[60px] min-h-[24px] max-w-[300px] max-h-[200px]"u8);
            b.Text(self.Value, 2u, "text-sm"u8, "Sized"u8);
            b.CloseElement();
        }
    }

    [Fact]
    public void WebTreeBuilder_BracketDimensionFallback_EmitsInlineStyleWhenNoCssRegistered()
    {
        try
        {
            RaviaWebCssRegistry.ResetForTests();
            using var dom = new InMemoryWebDomBackend();
            using var host = new RaviaWebHost(dom);
            host.MountRoot(new BracketDimensionComponent());
            string html = dom.RenderHtmlSnapshot();
            Assert.Contains("width:120px;", html, StringComparison.Ordinal);
            Assert.Contains("height:48px;", html, StringComparison.Ordinal);
            Assert.Contains("min-width:60px;", html, StringComparison.Ordinal);
            Assert.Contains("max-height:200px;", html, StringComparison.Ordinal);
        }
        finally
        {
            RaviaWebCssRegistry.ResetForTests();
            RaviaWebCssRegistry.RegisterProvider(
                "Ravia.Samples.M7d.Web",
                static () => Ravia.Samples.M7d.Web.RaviaWebGeneratedCss.Stylesheet);
        }
    }

    [Fact]
    public async Task WebGpuAtlasShowcase_NarrowViewport_NeverOverlapsGridRowsOrClipsHeaderButtons()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-narrow", 440f, 520f, 1f));

        host.MountRoot(new Ravia.Samples.M7d.Web.Showcases.WebGpuAtlasShowcase());
        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;

        // 1. Tag #1 pill (key 100) must sit strictly below the grid container (including 2nd-row cards) with >= 12px gap.
        LayoutBox gridBox = default;
        LayoutBox tag0Box = default;
        bool foundGrid = false;
        bool foundTag0 = false;
        float maxGridChildBottom = 0f;
        float maxButtonRight = 0f;

        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Style.IsGrid)
            {
                gridBox = boxes[i];
                foundGrid = true;
                uint c = nodes[i].FirstChildIndex;
                while (c != ElementNode.NoneIndex && c < (uint)nodes.Length)
                {
                    float bottom = boxes[(int)c].Y + boxes[(int)c].Height;
                    if (bottom > maxGridChildBottom) maxGridChildBottom = bottom;
                    c = nodes[(int)c].NextSiblingIndex;
                }
            }

            if (nodes[i].Style.FlexWrap == FlexWrap.Wrap)
            {
                tag0Box = boxes[i];
                foundTag0 = true;
            }

            if ((nodes[i].InteractionFlags & InteractionFlags.Clickable) != 0)
            {
                float right = boxes[i].X + boxes[i].Width;
                if (right > maxButtonRight) maxButtonRight = right;
            }
        }

        Assert.True(foundGrid && foundTag0);
        Assert.True(gridBox.Height >= maxGridChildBottom - gridBox.Y - 1f, $"Grid height ({gridBox.Height}) must enclose all rows ({maxGridChildBottom - gridBox.Y}).");
        Assert.True(tag0Box.Y >= maxGridChildBottom + 12f, $"Tag #1 (Y={tag0Box.Y}) overlapped 2nd-row grid card bottom ({maxGridChildBottom})!");
        Assert.True(maxButtonRight <= 440f, $"Header button overflowed narrow 440px viewport (right={maxButtonRight})!");

        // 2. Compiled Web CSS reset must include border-box so w-full + p-6 never overflows horizontally on HTML.
        Assert.Contains("box-sizing: border-box;", Ravia.Samples.M7d.Web.RaviaWebGeneratedCss.Stylesheet, StringComparison.Ordinal);
    }

    [Fact]
    public void WebBuiltinIcons_AllFiftySixResolveAndEmitDataIconSrcOnHtml()
    {
        int resolved = 0;
        foreach (RaviaIcon icon in Enum.GetValues<RaviaIcon>())
        {
            bool ok = RaviaWebBuiltinIcons.TryGetBuiltinIcon(icon, out ReadOnlySpan<byte> pathUtf8, out float strokeWidth);
            if (icon == RaviaIcon.None)
            {
                Assert.False(ok);
                Assert.True(pathUtf8.IsEmpty);
                Assert.Equal(0f, strokeWidth);
            }
            else
            {
                Assert.True(ok, $"Expected built-in icon path for {icon}");
                Assert.False(pathUtf8.IsEmpty);
                resolved++;
            }
        }

        Assert.Equal(56, resolved);

        var dom = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(dom);
        host.MountRoot<Ravia.Samples.M7d.Web.Showcases.WebGpuAtlasShowcase>("root");

        string html = dom.RenderHtmlSnapshot();
        Assert.Contains("data-ravia-icon=\"19\"", html, StringComparison.Ordinal); // RaviaIcon.Grid
        Assert.Contains("data-ravia-icon=\"45\"", html, StringComparison.Ordinal); // RaviaIcon.Star
        Assert.Contains("data-ravia-icon=\"55\"", html, StringComparison.Ordinal); // RaviaIcon.Play
        Assert.Contains("data-ravia-icon-src=\"data:image/svg+xml;utf8,", html, StringComparison.Ordinal);
    }

    [Fact]
    public void WebImage_FocalAndZoomEmitMatchingObjectPositionAndTransform()
    {
        var dom = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(dom);
        host.MountRoot<Ravia.Samples.M7d.Web.Showcases.WebGpuAtlasShowcase>("root");

        string html = dom.RenderHtmlSnapshot();
        Assert.Contains("overflow-hidden", html, StringComparison.Ordinal);
        Assert.Contains("object-position:35% 40%;", html, StringComparison.Ordinal);
        Assert.Contains("transform:scale(1.2);transform-origin:0% 0%;", html, StringComparison.Ordinal);

        // Exercise dynamic/interpolated/string Image overloads with bracket dimensions + focal/zoom.
        var compDom = new InMemoryWebDomBackend();
        using var compHost = new RaviaWebHost(compDom);
        compHost.MountRoot<ImageFocalZoomOverloadTestComponent>("root");

        string compHtml = compDom.RenderHtmlSnapshot();
        Assert.Contains("object-position:25% 75%;transform:scale(1.5);transform-origin:0% 100%;", compHtml, StringComparison.Ordinal);
        Assert.Contains("data-ravia-icon-src=\"data:image/svg+xml;utf8,", compHtml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WebGpuHost_CascadesNavigatorAndDispatchesSpaLinkClicks()
    {
        var routes = new RouteRegistry();
        routes.Map("/", static _ => new DummyRouteView());
        routes.Map("/docs", static _ => new DummyRouteView());
        routes.Map("/settings", static _ => new DummyRouteView());
        routes.Map("/locked", static _ => new DummyRouteView());
        var nav = new NavigationController(routes, initialPath: "/");

        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend, navigationController: nav);
        int wakeups = 0;
        host.SetWakeupCallback(() => wakeups++);
        Assert.True(await host.InitializeAsync("canvas", 720f, 640f, 1f));
        host.MountRoot<Ravia.Samples.M7d.Web.Showcases.WebCssSpaLinksShowcase>();

        Assert.Equal("/", nav.CurrentPath);

        // Locate the clickable <NavLink To="/docs" Text="Docs" /> box by finding the text "Docs" inside its parent link box.
        bool clickedDocs = ClickLinkByLabel(host, "Docs");
        Assert.True(clickedDocs, "Expected to find and click Docs NavLink on WebGPU canvas.");
        Assert.Equal("/docs", nav.CurrentPath);
        Assert.True(host.NeedsFrame);
        Assert.True(wakeups > 0);
        Assert.True(host.RenderFrame());

        bool clickedSettings = ClickLinkByLabel(host, "Settings (Replace)");
        Assert.True(clickedSettings, "Expected to find and click Settings (Replace) Link on WebGPU canvas.");
        Assert.Equal("/settings", nav.CurrentPath);
        Assert.True(host.RenderFrame());
    }

    [Fact]
    public async Task WebGpuAtlasShowcase_WrappedHeaderDoesNotOverlapGridAndRotatedCardClips()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("canvas", 560f, 900f, 1f));
        host.MountRoot<Ravia.Samples.M7d.Web.Showcases.WebGpuAtlasShowcase>();

        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;

        float maxHeaderTextBottom = 0f;
        LayoutBox gridBox = default;
        bool foundGrid = false;
        bool foundClippedTransformCard = false;

        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text && nodes[i].Style.FontSize >= 20f)
            {
                float bottom = boxes[i].Y + boxes[i].Height;
                if (bottom > maxHeaderTextBottom) maxHeaderTextBottom = bottom;
            }

            if (nodes[i].Style.IsGrid)
            {
                gridBox = boxes[i];
                foundGrid = true;
            }

            if (nodes[i].Style.Direction == FlexDirection.Column &&
                nodes[i].Style.EffectiveOverflowX != OverflowMode.Visible &&
                nodes[i].Style.EffectiveOverflowY != OverflowMode.Visible)
            {
                // Check if this column contains a rotated descendant pill.
                uint child = nodes[i].FirstChildIndex;
                while (child != ElementNode.NoneIndex && child < (uint)nodes.Length)
                {
                    if (nodes[(int)child].Style.VisualEffectIndex != 0)
                    {
                        foundClippedTransformCard = true;
                        break;
                    }

                    child = nodes[(int)child].NextSiblingIndex;
                }
            }
        }

        Assert.True(foundGrid);
        Assert.True(maxHeaderTextBottom > 0f);
        Assert.True(gridBox.Y >= maxHeaderTextBottom + 12f, $"3-card grid (Y={gridBox.Y}) overlapped wrapped header text bottom ({maxHeaderTextBottom})!");
        Assert.True(foundClippedTransformCard, "Backdrop & Transforms card must clip its rotated pill with overflow-hidden.");
    }

    private static bool ClickLinkByLabel(RaviaWebGpuHost host, string label)
    {
        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;
        ReadOnlySpan<byte> textBuf = host.Arena.ActiveUtf8Bytes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text && nodes[i].TextUtf8Length > 0)
            {
                string text = Encoding.UTF8.GetString(textBuf.Slice((int)nodes[i].TextUtf8Offset, (int)nodes[i].TextUtf8Length));
                if (string.Equals(text, label, StringComparison.Ordinal))
                {
                    LayoutBox b = boxes[i];
                    return host.DispatchPointerClick(b.X + (b.Width * 0.5f), b.Y + (b.Height * 0.5f));
                }
            }
        }

        return false;
    }

    private sealed class DummyRouteView : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b;
        }
    }

    private sealed class ImageFocalZoomOverloadTestComponent : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b) => _ = b.OpenBox(Style.Default);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "gap-2"u8);
            string dynCls = "w-full h-24";
            ImageSource memSrc = ImageSource.FromSvgMarkup("k", "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 10 10'/>");
            b.Image(selfId.Value, 2u, "w-full h-24"u8, "https://example.com/a.png", "a", 0, 0.25f, 0.75f, 1.5f);
            b.Image(selfId.Value, 3u, $"w-full {dynCls}", "https://example.com/b.png", "b", 0, 0.25f, 0.75f, 1.5f);
            b.Image(selfId.Value, 4u, dynCls, "https://example.com/c.png", "c", 0, 0.25f, 0.75f, 1.5f);
            b.Image(selfId.Value, 5u, $"w-full {dynCls}", in memSrc, "d", 0, 0.25f, 0.75f, 1.5f);
            b.Image(selfId.Value, 6u, dynCls, in memSrc, "e", 0, 0.5f, 0.5f, 1f);
            b.Icon(selfId.Value, 7u, $"w-4 {dynCls}", RaviaIcon.Star);
            b.Icon(selfId.Value, 8u, dynCls, RaviaIcon.Play);
            b.CloseElement();
        }
    }
}
