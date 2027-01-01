using Ravia.Samples.M7d.Web.Showcases;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

/// <summary>
/// Lane A5a (<c>M12a.1</c>): a percent-sized warm image settles on frame 1, and <c>WebGpuAtlasShowcase</c> renders
/// without allocations. The adapter cases are in <c>Ravia.Web.Tests</c>.
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneAW5aAtlasAndImageTests
{
    private const string SimpleBadgeSvg =
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 48 48'>" +
        "<rect x='4' y='4' width='40' height='40' rx='8' fill='#2563eb' />" +
        "<circle cx='24' cy='24' r='10' fill='#ffffff' />" +
        "</svg>";

    private sealed class PercentWarmImageComponent : RaviaComponent
    {
        private readonly ImageSource _svgSource = ImageSource.FromSvgMarkup("a5a:percent-svg", SimpleBadgeSvg);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            b.OpenCol(in root, selfId.Value, 1u);

            Style imgStyle = Style.Default with
            {
                Width = Dimension.Percent(50f),
                Height = Dimension.Px(96f),
            };
            b.Image(in imgStyle, in _svgSource, componentId: selfId.Value, stableKey: 2u);
            b.CloseCol();
        }
    }

    [Fact]
    public async Task NiceToHave_PercentSizedWarmImage_SettlesOnFrame1_AndWebGpuAtlasShowcase_ZeroGc()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        host.ImageCache.SynchronousMode = true;
        Assert.True(await host.InitializeAsync("ravia-canvas", 960f, 640f, 2f));

        var pctComp = new PercentWarmImageComponent();
        host.MountRoot(pctComp);
        Assert.True(host.Emitter.ImageInstanceCount >= 1);

        using var showcaseBackend = new MockWebGpuBackend();
        using var showcaseHost = new RaviaWebGpuHost(showcaseBackend);
        showcaseHost.ImageCache.SynchronousMode = true;
        Assert.True(await showcaseHost.InitializeAsync("ravia-canvas", 1024f, 720f, 1.5f));

        var showcase = new WebGpuAtlasShowcase();
        showcaseHost.MountRoot(showcase);
        Assert.True(showcaseHost.Emitter.GlyphInstanceCount > 0);
        Assert.True(showcaseHost.Emitter.ImageInstanceCount >= 2);
        Assert.True(showcaseHost.Emitter.GradientCount >= 1);

        for (int i = 0; i < 2; i++)
        {
            showcaseHost.Components.MarkComponentDirty(showcaseHost.Components.RootId);
            Assert.True(showcaseHost.RenderFrame());
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < 30; f++)
        {
            showcaseHost.Components.MarkComponentDirty(showcaseHost.Components.RootId);
            Assert.True(showcaseHost.RenderFrame());
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }
}
