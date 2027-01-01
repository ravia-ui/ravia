using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// <see cref="RaviaWebHost"/> marks its frame builder as HTML fallback. The parity scenarios of the sample are in
/// <c>Ravia.Samples.M7d.Web.Tests</c>.
/// </summary>
[Collection("WebZeroGc")]
public sealed class ParityScenarioCatalogSmokeTests
{
    [Fact]
    public void RaviaWebHost_SetsHtmlFallbackOnFrameBuilder_SoFxSuppressesRafTicks()
    {
        var domBackend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(domBackend);
        host.UpdateViewport(400f, 300f, 1f);
        var probe = new HtmlFallbackProbeComponent();
        host.MountRoot(probe, "probe-root");

        Assert.True(probe.ObservedHtmlFallback);
    }

    private sealed class HtmlFallbackProbeComponent : RaviaComponent
    {
        public bool ObservedHtmlFallback { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId self = b.OwnerId;
            ObservedHtmlFallback = b.IsHtmlFallback;
            _ = b.Box(Style.Default, self.Value, 1u);
        }
    }
}
