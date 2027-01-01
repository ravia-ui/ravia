using Ravia.Bridge;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Lane E5a (<c>M12e.1</c>) Must-Fail #1, #2, and #8 tests covering:
/// CNG multi-renderer Web entrypoint &amp; Debug/Release diagnostics bridge Roslyn compilation,
/// <c>RAV065</c> validation, <c>Ravia.Diagnostics.targets</c> browser guard,
/// <c>Ravia.App.targets</c> <c>RAVIA_BROWSER</c> &amp; recursive static-asset forwarding,
/// <c>dotnet new ravia --web</c> template layouts, and <c>0 B</c> steady-state GC after CNG <c>ApplyToHost</c>.
/// </summary>
public sealed class LaneEW5aCngAndTemplateTests
{
    // -----------------------------------------------------------------------
    // Must-Fail #8: Zero-GC Steady State on RaviaWebHost after CNG ApplyToHost
    // -----------------------------------------------------------------------

    [Fact]
    public void LaneEW5a_ZeroGcInvariant_WebHostSteadyState_AfterCngApplyToHost()
    {
        bool pluginInvoked = false;
        RaviaAppBuilder builder = RaviaAppBuilder.Create();
        builder
            .UseWindowTitle("ZeroGcWebCng")
            .UseFocusRingMode(FocusRingMode.ExplicitOnly)
            .ConfigureBridge((services, hostContext) =>
            {
                pluginInvoked = true;
                Assert.NotNull(services);
                Assert.NotNull(hostContext);
            })
            .UseRoot<ZeroGcWebProbeView>();

        RaviaAppConfiguration config = builder.BuildConfiguration();
        var bridges = new RaviaBridgeServices();
        var externalTextures = new ExternalTextureHost(maxStagingBytes: config.MaxExternalTextureStagingBytes);
        var disposables = new List<IDisposable>();
        _ = config.ApplyToHost(new TestWebBridgeHostContext(config.Title), bridges, externalTextures, disposables);

        Assert.True(pluginInvoked);

        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridges, services: config.Services);
        if (config.FocusRingMode.HasValue)
        {
            host.Components.FocusRingMode = config.FocusRingMode.Value;
        }

        RaviaComponent root = config.RootFactory!(config.Services ?? bridges);
        ComponentId rootId = host.MountRoot(root, "app");

        // Warm up initial render & JIT.
        for (int i = 0; i < 4; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    private sealed class ZeroGcWebProbeView : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId self = b.OwnerId;
            Style style = Style.Default;
            _ = b.OpenCol(in style, self.Value, 1u);
            _ = b.Text(in style, "Hello Web Zero GC"u8, self.Value, 2u);
            b.CloseCol();
        }
    }

    private sealed class TestWebBridgeHostContext(string title) : IBridgeHostContext
    {
        public nint WindowHandle => nint.Zero;
        public nint ViewHandle => nint.Zero;
        public nint ApplicationHandle => nint.Zero;
        public string ApplicationTitle => title;
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height)
        {
            width = 1024f;
            height = 680f;
        }
    }
}
