using Ravia.MapLibre;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class MapLibreWebGpuLayoutTests
{
    [Theory]
    [InlineData(320f, 1f)]
    [InlineData(900f, 2f)]
    public async Task NavigationStaysInTopRightCorner(float width, float dpi)
    {
        using var controller = new MapLibreController(
            options: MapLibreOptions.Default, engineFactory: static _ => new MockMapLibreEngine());
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("map", width, 240f, dpi));
        host.MountRoot(new MapLibreView { Controller = controller });
        host.RenderFrame();
        host.RenderFrame();

        var nodes = host.Arena.ActiveNodes;
        var boxes = host.Arena.ActiveLayoutBoxes;
        for (int i = 0; i < host.Arena.NodeCount; i++)
        {
            if (nodes[i].Kind != ElementKind.GpuViewport) continue;
            var viewport = boxes[i];
            uint group = nodes[i].FirstChildIndex;
            Assert.NotEqual(ElementNode.NoneIndex, group);
            var controls = boxes[(int)group];
            Assert.InRange(controls.Width, 32f, 34f);
            Assert.Equal(viewport.X + viewport.Width - 12f, controls.X + controls.Width, 2);
            Assert.Equal(viewport.Y + 12f, controls.Y, 2);
            Assert.True(controls.X > viewport.X + viewport.Width / 2);
            return;
        }

        Assert.Fail("Map viewport was not rendered.");
    }
}
