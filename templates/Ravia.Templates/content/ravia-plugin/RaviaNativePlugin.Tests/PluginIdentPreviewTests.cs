using Ravia;
using Ravia.Testing;
using Xunit;

namespace RaviaNativePlugin.Tests;

public sealed class PluginIdentPreviewTests
{
    [Fact]
    public void NativeViewPreview_RendersWithInMemoryAdapter_ZeroGc()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseNativeView<PluginIdentPreviewProps>(
                PluginIdentPreview.ViewKey,
                static () => new InMemoryNativeViewAdapter<PluginIdentPreviewProps>())
            .UseRoot<PluginIdentPreview>();

        using RaviaTestHost host = RaviaTestHost.Create(builder);
        _ = host.Pump();
        ZeroGcAssert.AssertZeroAllocations(
            () => _ = host.Pump(),
            warmupIterations: 3,
            measuredIterations: 15,
            label: "PluginIdentPreviewSteadyState");
    }
}
