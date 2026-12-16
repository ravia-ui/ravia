using Ravia.Three.Addons.Controls;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

public sealed class OrbitControlsTests
{
    [Fact]
    public void OrthographicWheelUpdatesProjectionAndResetRestoresZoom()
    {
        var camera = new OrthographicCamera(-1, 1, 1, -1) { Position = (0, 0, 5) };
        using var orbit = new OrbitControls(camera);
        var projection = camera.ProjectionMatrix;
        Assert.Equal(100, orbit.Zoom(100));
        Assert.True(orbit.Update(0));
        Assert.True(camera.Zoom > 1);
        Assert.NotEqual(projection, camera.ProjectionMatrix);
        orbit.Reset();
        Assert.Equal(1, camera.Zoom);
        Assert.Equal(projection, camera.ProjectionMatrix);
        orbit.Drag(50, 0, 300, false);
        orbit.Enabled = false;
        orbit.Enabled = true;
        Assert.False(orbit.Update(.01));
    }

    [Fact]
    public void RestAndDamping()
    {
        var camera = new PerspectiveCamera();
        camera.Position.Z = 5;
        using var orbit = new OrbitControls(camera) { EnableDamping = true };
        Assert.Throws<ArgumentOutOfRangeException>(() => orbit.DampingFactor = float.NaN);
        Assert.False(orbit.Update(.01));
        orbit.Drag(30, 0, 300, false);
        Assert.False(orbit.Update(0));
        Assert.True(orbit.Update(.016));
        Assert.True(camera.Position.X < 0);
        for (int i = 0; i < 300; i++) orbit.Update(.016);
        Assert.False(orbit.Update(.016));
        orbit.Reset();
        Assert.Equal(5, camera.Position.Z);
    }

    [Fact]
    public void UnrepresentableDampingSettles()
    {
        using var orbit = new OrbitControls(new PerspectiveCamera { Position = (0, 0, 5) })
        { EnableDamping = true, DampingFactor = float.Epsilon };
        orbit.Drag(40, 0, 200, false);
        orbit.Update(.016);
        Assert.False(orbit.Pending);
    }

    [Fact]
    public void WidthAndHeightAreIndependentAndDisabledAxesYield()
    {
        var camera = new OrthographicCamera(-4, 4, 1, -1) { Position = (0, 0, 5) };
        using var orbit = new OrbitControls(camera);
        Assert.True(orbit.Drag(20, 10, 100, true, 200));
        Assert.True(orbit.Update(.01));
        Assert.Equal(-.8f, orbit.Target.X, 5);
        Assert.Equal(.2f, orbit.Target.Y, 5);
        orbit.EnablePan = orbit.EnableZoom = orbit.EnableRotate = false;
        Assert.False(orbit.Drag(10, 5, 100, true, 200));
        Assert.False(orbit.Drag(10, 5, 100, false, 200));
        Assert.Equal(0, orbit.Zoom(100));
        Assert.False(orbit.Pending);
        ICameraController wrapper = new Addons.Components.OrbitControls { EnablePan = false, EnableZoom = false };
        Assert.False(wrapper.CanPinch);
    }
}
