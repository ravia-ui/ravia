using Ravia.Bridge;
using Ravia.Navigation;
using Ravia.Samples.M7d.Web.Showcases;
using Ravia.Web.Bridges;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneBW6aWebCssAndAssetTests
{
    private sealed class AssetAndIconFixture : RaviaComponent, IRaviaWebRenderable
    {
        public ImageSource ImageSrc { get; set; }
        public RaviaIconAsset? IconAssetValue { get; set; }
        public string RawImageUri { get; set; } = string.Empty;
        public byte[] RawIconSrcUtf8 { get; set; } = Array.Empty<byte>();
        public string BoxClass { get; set; } = "w-[100px] sm:w-[320px]";

        public void Refresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Text(Style.Default, "fallback"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, BoxClass);
            if (!string.IsNullOrEmpty(RawImageUri))
            {
                b.Image(selfId.Value, 2u, "w-8 h-8"u8, RawImageUri, alt: "RawUri");
            }

            if (ImageSrc.Kind != ImageSourceKind.None)
            {
                b.Image(selfId.Value, 3u, "w-6 h-6"u8, ImageSrc, alt: "TypedSrc");
            }

            if (IconAssetValue is not null)
            {
                b.IconAsset(selfId.Value, 4u, "w-5 h-5"u8, IconAssetValue, ariaLabel: "AssetIcon", testId: "ic-asset");
            }

            if (RawIconSrcUtf8.Length > 0)
            {
                b.IconSrc(selfId.Value, 5u, "w-5 h-5"u8, RawIconSrcUtf8, ariaLabel: "RawSrcIcon", testId: "ic-rawsrc");
            }

            b.CloseElement();
        }
    }

    private sealed class DummyPage : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b) =>
            b.Text(Style.Default, "page"u8, b.OwnerId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId) =>
            b.Text(selfId.Value, 1u, "text-sm"u8, "page"u8);
    }

    private static void RestoreSampleCssProvider()
    {
        RaviaWebCssRegistry.RegisterProvider(
            "Ravia.Samples.M7d.Web",
            static () => Ravia.Samples.M7d.Web.RaviaWebGeneratedCss.Stylesheet);
    }

    // Must-Fail Matrix Row #7 (Hot Reload CSS re-sync) + Multi-assembly ordering + Bracket dimension guard
    [Fact]
    public void WebCssRegistry_ComposesMultiAssembly_ResyncsOnHotReload_AndSkipsInlineBracketStyle()
    {
        try
        {
            RaviaWebCssRegistry.ResetForTests();

            string dynamicCss = ".demo-v1{color:red;}";
            RaviaWebCssRegistry.RegisterProvider("Z.App", () => dynamicCss);
            RaviaWebCssRegistry.RegisterProvider("A.DesignSystem", static () => ".ds-base{display:flex;}");

            string combined = RaviaWebCssRegistry.GetCombinedStylesheet();
            Assert.StartsWith(RaviaWebCssRegistry.M16LayerOrderDeclaration, combined, StringComparison.Ordinal);
            int dsIdx = combined.IndexOf(".ds-base{display:flex;}", StringComparison.Ordinal);
            int appIdx = combined.IndexOf(".demo-v1{color:red;}", StringComparison.Ordinal);
            Assert.True(dsIdx >= 0 && appIdx > dsIdx, "Providers must compose deterministically in ordinal AssemblyKey order.");

            using var backend = new InMemoryWebDomBackend();
            using var host = new RaviaWebHost(backend);

            var fixture = new AssetAndIconFixture { BoxClass = "w-[100px] sm:w-[320px]" };
            host.MountRoot(fixture);

            Assert.Contains(".demo-v1{color:red;}", backend.GeneratedCss, StringComparison.Ordinal);
            int initialCssUpdates = backend.GeneratedCssUpdateCount;

            // Bracket dimension inline style must be skipped when generated CSS is registered so responsive sm:w-[320px] works!
            string html = backend.RenderHtmlSnapshot();
            Assert.DoesNotContain("width:100px;", html, StringComparison.Ordinal);

            // Simulate Hot Reload modifying generated stylesheet getter -> RaviaHotReloadRegistry.UpdateCount bumps -> host re-syncs!
            dynamicCss = ".demo-v2{color:blue;}";
            RaviaHotReloadRegistry.NotifyHotReload(updatedTypes: null);
            Assert.True(host.NeedsFrame);
            host.RenderFrame();

            Assert.Contains(".demo-v2{color:blue;}", backend.GeneratedCss, StringComparison.Ordinal);
            Assert.True(backend.GeneratedCssUpdateCount > initialCssUpdates);

            // Round 2 Regression (Fix #1 & #2): verify ravia-web.css unified layer order & nested .ravia-link-disabled.
            string raviaWebCssPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Ravia.Web", "wwwroot", "ravia-web.css"));
            if (File.Exists(raviaWebCssPath))
            {
                string webCss = File.ReadAllText(raviaWebCssPath);
                Assert.Contains(RaviaWebCssRegistry.M16LayerOrderDeclaration, webCss, StringComparison.Ordinal);
                int fallbackStart = webCss.IndexOf("@layer ravia-fallback {", StringComparison.Ordinal);
                int iconMaskIdx = webCss.IndexOf(".ravia-icon-mask {", StringComparison.Ordinal);
                int wFullIdx = webCss.IndexOf(".w-full {", StringComparison.Ordinal);
                int origDefaultIdx = webCss.IndexOf("@layer ravia-orig-default {", StringComparison.Ordinal);
                int r3Idx = webCss.IndexOf("@layer ravia-r3 {", StringComparison.Ordinal);
                int activeIdx = webCss.IndexOf(".ravia-link-active {", StringComparison.Ordinal);
                int disabledLayerIdx = webCss.IndexOf("@layer ravia-disabled {", StringComparison.Ordinal);
                int disabledIdx = webCss.IndexOf(".ravia-link-disabled {", StringComparison.Ordinal);
                Assert.True(fallbackStart >= 0 && iconMaskIdx > fallbackStart && wFullIdx > iconMaskIdx, ".ravia-icon-mask must live in @layer ravia-fallback before utility classes.");
                Assert.True(origDefaultIdx > wFullIdx && r3Idx > origDefaultIdx && activeIdx > r3Idx, ".ravia-link-active must live inside @layer ravia-r3 after @layer ravia-orig-default.");
                Assert.True(disabledLayerIdx > activeIdx && disabledIdx > disabledLayerIdx, ".ravia-link-disabled must live inside @layer ravia-disabled.");
            }
        }
        finally
        {
            RaviaWebCssRegistry.ResetForTests();
            RestoreSampleCssProvider();
        }
    }

    // Must-Fail Matrix Row #8: 0 B steady-state GC allocation on real compiled WebCssSpaLinksShowcase!
    [Fact]
    public void SteadyStateRenderLoop_WithWebCssAssetsAndSpaLinks_AllocatesZeroBytesGc()
    {
        RestoreSampleCssProvider();

        var routes = new RouteRegistry();
        routes.Map("/", static _ => new DummyPage());
        routes.Map("/docs", static _ => new DummyPage());
        routes.Map("/settings", static _ => new DummyPage());

        using var nav = new NavigationController(routes, initialPath: "/");
        var interop = new InMemoryBrowserInteropBridge();
        using var bridgeServices = new RaviaBridgeServices();
        bridgeServices.RegisterBrowserBridges(interop);

        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridgeServices, nav);

        var showcase = new WebCssSpaLinksShowcase();
        ComponentId rootId = host.MountRoot(showcase);

        // Verify generated CSS from Ravia.Samples.M7d.Web was injected and showcase HTML is rich.
        Assert.Contains(".ps-4 { padding-inline-start: 16px; }", backend.GeneratedCss, StringComparison.Ordinal);
        string initialHtml = backend.RenderHtmlSnapshot();
        Assert.Contains("<a href=\"/\" data-ravia-link=\"1\" aria-current=\"page\"", initialHtml, StringComparison.Ordinal);
        Assert.Contains("bg-accent text-white font-semibold", initialHtml, StringComparison.Ordinal);
        Assert.Contains("<a href=\"https://ravia.dev\"", initialHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"https://ravia.dev\" data-ravia-link=\"1\"", initialHtml, StringComparison.Ordinal);

        // Idle check: NeedsFrame must be false after mount frame completes (0% idle CPU).
        Assert.False(host.NeedsFrame);
        Assert.Equal(0, host.RenderFrame());

        // Warm up dirty render path.
        for (int i = 0; i < 5; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        // Measure 20 steady-state dirty RenderFrame passes -> strictly 0 B GC!
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
        Assert.False(host.NeedsFrame);
    }
}
