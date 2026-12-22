using Ravia;
using Ravia.Testing;
using Xunit;

namespace RaviaNativePlugin.Tests;

public sealed class PluginIdentTests
{
    private sealed class ProbeComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId id = b.OwnerId;
            _ = Bridge.TryGetService<IPluginIdentService>(out IPluginIdentService? svc);
            b.Text(Style.Default, svc is not null && svc.IsSupported ? "ready"u8 : "unsupported"u8, id.Value, 1u);
        }
    }

    [Fact]
    public async Task PluginRegistration_ResolvesInMemoryFake_WithZeroSteadyStateGc()
    {
        var fake = new InMemoryPluginIdentService();
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UsePluginIdent()
            .ReplaceBridgeService<IPluginIdentService>(fake)
            .UseRoot<ProbeComponent>();

        using RaviaTestHost host = RaviaTestHost.Create(builder);
        Assert.True(host.Bridge.TryGetService<IPluginIdentService>(out IPluginIdentService? resolved));
        Assert.Same(fake, resolved);
        Assert.Equal(42, await resolved!.PingAsync(41));
        Assert.Equal(1, fake.PingCount);

        _ = host.Pump();
        ZeroGcAssert.AssertZeroAllocations(
            () => _ = host.Pump(),
            warmupIterations: 3,
            measuredIterations: 15,
            label: "PluginIdentSteadyState");
    }
}
