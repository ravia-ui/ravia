using Xunit;

namespace Ravia.Three.Tests.Interaction;

public sealed class MapControlsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void R186Pose(bool map)
    {
        using var fixture = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Interaction", "controls.json")));
        var reference = fixture.RootElement.GetProperty(map ? "MapControls" : "OrbitControls");
        var camera = new PerspectiveCamera { Position = (0, 0, 5) };
        using Addons.Controls.OrbitControls controls = map ? new Addons.Controls.MapControls(camera) : new Addons.Controls.OrbitControls(camera);
        Assert.True(controls.Drag(30, map ? 10 : 0, 300, false));
        Assert.True(controls.Update(.016));
        for (int i = 0; i < 3; i++)
            Assert.InRange(MathF.Abs(reference[i].GetSingle() - camera.Position.GetComponent(i)), 0, 1e-5f);
    }

    [Fact]
    public void GroundAndZoom()
    {
        var camera = new PerspectiveCamera { Position = (0, 0, 5) };
        using var map = new Addons.Controls.MapControls(camera) { MinDistance = 4 };
        Assert.True(map.Drag(20, 10, 300, false));
        Assert.True(map.Update(.016));
        Assert.True(map.Target.X < 0);
        Assert.Equal(0, map.Target.Y);
        Assert.InRange(map.Zoom(1000), 223, 224);
        Assert.Equal(0, map.Zoom(1000));
        Assert.True(map.Update(.016));
        Assert.Equal(4, camera.Position.DistanceTo(map.Target), 4);
    }
}
