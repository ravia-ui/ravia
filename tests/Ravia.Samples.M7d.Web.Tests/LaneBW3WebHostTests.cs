using Ravia.Bridge;
using Ravia.Maps;
using Ravia.Web.Bridges;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneBW3WebHostTests
{
    [Fact]
    public void WebHost_PopoverCssAnchor_VideoHtml5_MapLibreDeclarativeSync()
    {
        var interop = new InMemoryBrowserInteropBridge();
        using var services = new RaviaBridgeServices();
        services.RegisterBrowserBridges(interop);

        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, services);
        RaviaWebMediaAdapters.Register(host);

        var app = new WebShowcaseApp();
        host.MountRoot(app, "app");

        string html = backend.RenderHtmlSnapshot();
        // Tooltip back-patches parent anchor-name and uses CSS Anchor Positioning without JS layout polling.
        Assert.Contains("anchor-name:--ravia-a-", html, StringComparison.Ordinal);
        Assert.Contains("role=\"tooltip\"", html, StringComparison.Ordinal);
        Assert.Contains("position-anchor:--ravia-a-", html, StringComparison.Ordinal);
        Assert.Contains("position-area:bottom span-right", html, StringComparison.Ordinal);

        // Video emits semantic HTML5 <video controls src="media/demo.mp4">.
        Assert.Contains("<video ", html, StringComparison.Ordinal);
        Assert.Contains("src=\"media/demo.mp4\"", html, StringComparison.Ordinal);
        Assert.Contains("controls", html, StringComparison.Ordinal);

        // MapView emits SyncMap once on mount with Warsaw HQ marker.
        Assert.Equal(1, backend.SyncMapCount);
        Assert.Contains("Warsaw HQ", html, StringComparison.Ordinal);

        // Clicking the unrelated counter button MUST NOT re-emit SyncMap (declarative hash unchanged!).
        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "Clicks:", out uint cComp, out uint cKey, out ushort cSlot));
        host.DispatchWebEvent(new WebInputEvent(cComp, cKey, cSlot, UiEventKind.Click));
        _ = host.RenderFrame();
        Assert.Equal(1, backend.SyncMapCount);

        // Toggling Popover emits anchored popover="manual" with CSS Anchor Positioning.
        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "Toggle Popover", out uint pComp, out uint pKey, out ushort pSlot));
        host.DispatchWebEvent(new WebInputEvent(pComp, pKey, pSlot, UiEventKind.Click));
        _ = host.RenderFrame();
        string htmlWithPopover = backend.RenderHtmlSnapshot();
        Assert.Contains("popover=\"manual\"", htmlWithPopover, StringComparison.Ordinal);
        Assert.Contains("Anchored popover", htmlWithPopover, StringComparison.Ordinal);

        // Moving the MapController camera emits exactly one new SyncMap patch!
        app.MapController.SetView(new GeoPoint(50.0647, 19.9450), zoom: 12.0);
        host.Components.MarkComponentDirty(host.Components.RootId);
        _ = host.RenderFrame();
        Assert.Equal(2, backend.SyncMapCount);
    }

    [Fact]
    public void Web_ZeroTrimAotWarnings_CA1416Clean_And_ZeroIjsRuntime()
    {
        // Verify Ravia.Web, Ravia.WebGpu, and Ravia.Samples.M7d.Web assemblies have ZERO references to IJSRuntime or Microsoft.JSInterop.
        var assemblies = new[]
        {
            typeof(RaviaWebHost).Assembly,
            typeof(RaviaWebGpuHost).Assembly,
            typeof(WebShowcaseApp).Assembly,
        };

        foreach (System.Reflection.Assembly asm in assemblies)
        {
            foreach (System.Reflection.AssemblyName refAsm in asm.GetReferencedAssemblies())
            {
                Assert.DoesNotContain("JSInterop", refAsm.Name ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Verify browser interop types carry [SupportedOSPlatform("browser")] so desktop/mobile NativeAOT stays CA1416-clean.
        var browserTypes = new[]
        {
            typeof(BrowserWebDomBackend),
            typeof(BrowserJsInteropBridge),
            typeof(BrowserWebGpuBackend),
        };

        foreach (Type t in browserTypes)
        {
            var attrs = t.GetCustomAttributes(typeof(System.Runtime.Versioning.SupportedOSPlatformAttribute), inherit: false)
                .Cast<System.Runtime.Versioning.SupportedOSPlatformAttribute>()
                .ToArray();
            Assert.Contains(attrs, static a => string.Equals(a.PlatformName, "browser", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task M7dWeb_Showcase_SelfCheck_RunsBothHtmlAndWebGpu()
    {
        int exitCode = await Program.RunSelfCheckAsync();
        Assert.Equal(0, exitCode);
    }

    private sealed class MapChildTextHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        private static readonly RenderFragmentDelegate s_markerTextNative = static (object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey) =>
            b.Text(Style.Default, "Krakow\nOffice"u8, ownerId.Value, RaviaKeys.Combine(55u, scopeKey));

        private static readonly RenderFragmentDelegate s_mapChildNative = static (object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey) =>
            b.Box(Style.Default, ownerId.Value, scopeKey);

        private static readonly WebRenderFragmentDelegate s_mapChildWeb = static (object owner, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scopeKey) =>
        {
            if (!b.TryGetChild<MapMarker>(ownerId, 1u, scopeKey, out MapMarker? marker, out ComponentId markerId))
            {
                marker = new MapMarker { Latitude = 50.0647, Longitude = 19.9450 };
                markerId = b.MountChild(ownerId, 1u, scopeKey, marker);
            }

            marker.ChildContent = new RenderFragment(owner, ownerId, s_markerTextNative, scopeKey);
            b.RenderChild(marker, markerId, false, forceRender: true);
        };

        public override void Render(scoped ref FrameBuilder b) =>
            b.Box(Style.Default, b.OwnerId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild<MapView>(selfId, 1u, 0u, out MapView? mv, out ComponentId mvId))
            {
                mv = new MapView();
                mvId = b.MountChild(selfId, 1u, 0u, mv);
            }

            var frag = new RenderFragment(this, selfId, s_mapChildNative, 0u);
            b.RegisterWebFragment(in frag, s_mapChildWeb);
            mv.ChildContent = frag;
            b.RenderChild(mv, mvId, false, forceRender: true);
        }
    }

    [Fact]
    public void WebHost_MapMarker_FallsBackToChildContentText_WhenAriaLabelIsNull()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        RaviaWebMediaAdapters.Register(host);

        ComponentId rootId = host.MountRoot(new MapChildTextHostComponent(), "app");
        string html = backend.RenderHtmlSnapshot();
        Assert.Contains("Krakow\\nOffice", html, StringComparison.Ordinal);

        for (int i = 0; i < 4; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);
    }
}
