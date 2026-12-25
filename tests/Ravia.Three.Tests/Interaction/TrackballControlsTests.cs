using Ravia.Host;
using Ravia.Three.Addons.Controls;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-3 matrix 5, second half: orbiting without a fixed up direction.</summary>
public sealed class TrackballControlsTests
{
    private static PerspectiveCamera Camera() => new(50, 1, .1f, 100) { Position = (0, 0, 5) };

    [Fact]
    public void ADragTurnsByItsLengthOverHalfTheWidth()
    {
        // r186: 30 px of a 200 px wide view is 0.3 radians; the axis is the drag direction crossed with the eye.
        PerspectiveCamera camera = Camera();
        using var controls = new TrackballControls(camera);
        Assert.True(controls.Drag(30, 0, 200, 100, false));
        Assert.True(controls.Update(.016));
        Near(new(-5 * MathF.Sin(.3f), 0, 5 * MathF.Cos(.3f)), camera.Position);
        Near(new(0, 1, 0), camera.Up);

        controls.Reset();
        controls.RotateSpeed = 2;
        Assert.True(controls.Drag(0, 20, 200, 100, false));
        controls.Update(.016);
        Near(new(0, 5 * MathF.Sin(.4f), 5 * MathF.Cos(.4f)), camera.Position);
        Near(new(0, MathF.Cos(.4f), -MathF.Sin(.4f)), camera.Up);

        controls.Reset();
        controls.RotateSpeed = 1;
        controls.Drag(30, 40, 200, 100, false);
        controls.Update(.016);
        Vector3 expected = new(0, 0, 5);
        expected.ApplyAxisAngle(new(-.8f, -.6f, 0), .5f);
        Near(expected, camera.Position);
    }

    [Fact]
    public void KeepsTurningOverThePole()
    {
        PerspectiveCamera camera = Camera();
        using var controls = new TrackballControls(camera);
        float lowest = 1;
        for (int i = 0; i < 80; i++)
        {
            controls.Drag(0, 8, 200, 100, false);
            controls.Update(.016);
            lowest = MathF.Min(lowest, camera.Up.Y);
            Assert.Equal(5, camera.Position.Length(), 1e-3f);
            Vector3 look = default;
            Assert.Equal(-1, camera.GetWorldDirection(ref look).Dot(camera.Position.Clone().Normalize()), 1e-4f);
        }

        // 6.4 radians: once around, upside down on the far side.
        Assert.True(lowest < -.99f);
        Assert.True(camera.Up.Y > .99f);
        controls.Reset();
        Assert.Equal(new Vector3(0, 0, 5), camera.Position);
        Assert.Equal(new Vector3(0, 1, 0), camera.Up);
        Assert.Equal(new Quaternion(), camera.Quaternion);
    }

    [Fact]
    public void DampingFadesOutToRest()
    {
        PerspectiveCamera camera = Camera();
        using var controls = new TrackballControls(camera) { EnableDamping = true, DampingFactor = .1f };
        Assert.False(controls.Update(.016));
        controls.Drag(40, 10, 200, 100, false);
        controls.Drag(10, 5, 200, 100, true);
        controls.Zoom(50);
        Assert.False(controls.Update(0));
        Vector3 last = camera.Position;
        int steps = 0;
        while (controls.Pending && steps++ < 1000) controls.Update(1 / 60d);
        Assert.InRange(steps, 10, 300);
        Assert.NotEqual(last, camera.Position);
        last = camera.Position;
        Assert.False(controls.Update(.016));
        Assert.Equal(last, camera.Position);
        Assert.Throws<ArgumentOutOfRangeException>(() => controls.DampingFactor = 0);
    }

    [Fact]
    public void PansAndZoomsLikeOrbit()
    {
        foreach (Camera camera in new Camera[] { Camera(), new OrthographicCamera(-4, 4, 2, -2) { Position = (0, 0, 5) } })
        {
            var twin = (Camera)camera.Clone();
            using var trackball = new TrackballControls(camera) { MinDistance = 2, MaxDistance = 6 };
            using var orbit = new OrbitControls(twin) { MinDistance = 2, MaxDistance = 6 };
            foreach (float wheel in new[] { 120f, -900, 5000 })
            {
                Assert.Equal(orbit.Drag(20, 10, 100, true, 200), trackball.Drag(20, 10, 200, 100, true));
                Assert.Equal(orbit.Zoom(wheel), trackball.Zoom(wheel));
                Assert.Equal(orbit.Update(.016), trackball.Update(.016));
                Near(orbit.Target, trackball.Target);
                Near(twin.Position, camera.Position);
                Assert.Equal((twin as OrthographicCamera)?.Zoom, (camera as OrthographicCamera)?.Zoom);
            }

            trackball.Reset();
            Assert.Equal(default, trackball.Target);
            Assert.Equal(1, (camera as OrthographicCamera)?.Zoom ?? 1);
        }
    }

    [Fact]
    public void DisabledPartsAndBadInputDoNothing()
    {
        PerspectiveCamera camera = Camera();
        using var controls = new TrackballControls(camera) { EnablePan = false, EnableRotate = false, EnableZoom = false };
        Assert.False(controls.Drag(5, 5, 200, 100, false));
        Assert.False(controls.Drag(5, 5, 200, 100, true));
        Assert.Equal(0, controls.Zoom(10));
        controls.EnableRotate = true;
        Assert.False(controls.Drag(float.NaN, 5, 200, 100, false));
        Assert.False(controls.Drag(5, 5, 0, 100, false));
        Assert.True(controls.Drag(5, 5, 200, 100, false));
        controls.Enabled = false;
        Assert.False(controls.Pending);
        Assert.False(controls.Drag(5, 5, 200, 100, false));
        controls.Enabled = true;
        controls.Dispose();
        Assert.False(controls.Drag(5, 5, 200, 100, false));
        Assert.Equal(new Vector3(0, 0, 5), camera.Position);
        Assert.Throws<ArgumentNullException>(() => new TrackballControls(null!));
    }

    [Fact]
    public void LookingAlongUpStillTurns()
    {
        var camera = new PerspectiveCamera(50, 1, .1f, 100) { Position = (0, 5, 0) };
        camera.LookAt(default);
        using var controls = new TrackballControls(camera);
        controls.Drag(30, 0, 200, 100, false);
        Assert.True(controls.Update(.016));
        Assert.Equal(5, camera.Position.Length(), 1e-3f);
        Assert.True(camera.Position.Y < 4.9f);
    }

    [Fact]
    public void WorksAsACanvasControllerAndComesToRest()
    {
        using var rig = new EditorRig(static p => p.ShowBall = true);
        Assert.IsType<Addons.Components.TrackballControls>(rig.State.Control);
        Vector3 start = rig.State.Camera.Position;
        rig.DragTo(20, 20, 60, 60);
        Assert.True(rig.Rig.IsIdle);
        Assert.True(rig.State.Camera.Position.DistanceTo(start) > .5f);
        rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, 100, 100, scrollDeltaY: 60));
        rig.Settle();
        Assert.True(rig.State.Camera.Position.Length() < 4.99f);
        Assert.NotEqual(1, rig.State.Camera.Up.Y);
        rig.Page.Ball!.Reset();
        rig.Settle();
        Near(start, rig.State.Camera.Position);
        Near(new(0, 1, 0), rig.State.Camera.Up);
        rig.Set(static p => { p.ShowBall = false; p.ShowOrbit = true; });
        Assert.IsType<Addons.Components.OrbitControls>(rig.State.Control);
    }

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(expected.DistanceTo(actual) <= 1e-4f * MathF.Max(1, expected.Length()), $"expected {expected}, got {actual}");
}
