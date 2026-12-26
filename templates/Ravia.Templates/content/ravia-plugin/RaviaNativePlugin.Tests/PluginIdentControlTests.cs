using Ravia;
using Ravia.Testing;
using Xunit;

namespace RaviaNativePlugin.Tests;

public sealed class PluginIdentControlTests
{
    [Fact]
    public void PortableControl_RendersWithZeroSteadyStateGc()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseRoot<PluginIdentControl>();

        using RaviaTestHost host = RaviaTestHost.Create(builder);
        _ = host.Pump();
        ZeroGcAssert.AssertZeroAllocations(
            () => _ = host.Pump(),
            warmupIterations: 3,
            measuredIterations: 15,
            label: "PluginIdentPortableControlSteadyState");
    }
}
