using Ravia.Navigation;
using Ravia.Samples.M7d.Web.Showcases;
using Ravia.Web.Bridges;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

/// <summary>
/// Wave 5B Slice C5a (<c>M12c.1</c>) Web-layer integration tests wiring
/// <see cref="NavigationHistorySynchronizer"/> over <see cref="IBrowserNavigationInterop"/>
/// (<see cref="InMemoryBrowserInteropBridge"/>) + <see cref="BeforeUnloadGuardBridge"/> + <see cref="RaviaWebHost"/>
/// without registering legacy <see cref="IBrowserHistory"/> (Locked Decision <c>D10</c>, Must-Fail Matrix Row #8).
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneCW5aWebHistoryBridgeSyncTests
{
    private sealed class WebRoutePage(string label) : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b) =>
            b.Text(Style.Default, $"{label}", b.OwnerId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId) =>
            b.Text(selfId.Value, 1u, "text-sm"u8, $"{label}");
    }

    [Fact]
    public async Task BrowserNavigationHistoryTransport_And_WebControlsNavShowcase_RenderCleanlyOnHtmlAndWebGpu()
    {
        var interop = new InMemoryBrowserInteropBridge();
        interop.HistoryReplaceState("/", string.Empty, 0);
        using var transport = new BrowserNavigationHistoryTransport(interop);

        var routes = new RouteRegistry();
        routes.Map("/", static _ => new WebRoutePage("Home"));
        routes.Map("/docs", static _ => new WebRoutePage("Docs"));
        routes.Map("/settings", static _ => new WebRoutePage("Settings"));
        var nav = new NavigationController(routes, initialPath: "/");

        using (var sync = new NavigationHistorySynchronizer(nav, transport))
        {
            Assert.Equal("/", transport.CurrentUrl);
            Assert.Equal(0, transport.CurrentIndex);
            nav.Push("/docs");
            Assert.Equal("/docs", interop.HistoryGetCurrentUrl());
            Assert.Equal(1, transport.CurrentIndex);

            nav.Replace("/settings");
            Assert.Equal("/settings", interop.HistoryGetCurrentUrl());
            Assert.Equal(1, transport.CurrentIndex);

            interop.SimulatePopState("/", 0);
            Assert.Equal("/", nav.CurrentPath);
            Assert.Equal(0, transport.CurrentIndex);

            transport.Go(0);
            Assert.Equal(0, transport.CurrentIndex);
            transport.PushState("/docs", "Docs");
            transport.ReplaceState("/settings", "Settings");
            transport.Go(-1);
            Assert.Equal(0, transport.CurrentIndex);
            transport.SetBeforeUnloadAttached(true);
            Assert.True(transport.IsBeforeUnloadAttached);
            Assert.True(interop.IsBeforeUnloadAttached);
            transport.SetBeforeUnloadAttached(true); // no-op
            transport.SetBeforeUnloadAttached(false);
            Assert.False(transport.IsBeforeUnloadAttached);
            Assert.False(interop.IsBeforeUnloadAttached);
        }

        // Verify Dispose detaches active beforeunload cleanly
        transport.SetBeforeUnloadAttached(true);
        transport.Dispose();
        Assert.False(interop.IsBeforeUnloadAttached);
        transport.Dispose(); // idempotent

        // Verify merged C5a Controls + B6b WebFrameArenaTranslator ARIA projection on HTML host
        using var domBackend = new InMemoryWebDomBackend();
        using var htmlHost = new RaviaWebHost(domBackend, navigationController: nav);
        htmlHost.MountRoot<WebControlsNavShowcase>("c5a-root");
        Assert.True(domBackend.LastBatchPatchCount > 10);

        // Verify merged C5a Controls + A5b InteractionController on WebGPU host
        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend, navigationController: nav);
        Assert.True(await gpuHost.InitializeAsync("c5a-gpu", 800f, 600f, 1f));
        gpuHost.MountRoot<WebControlsNavShowcase>();
        Assert.True(gpuHost.Emitter.InstanceCount > 0);
    }
}
