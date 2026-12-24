using Ravia.Three.Components;
using Xunit;
using static System.FormattableString;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-4 matrix 1: where a label lands, how it scales and when it hides.</summary>
public sealed class HtmlProjectionTests
{
    private static PerspectiveCamera Perspective(float fov = 90, float aspect = 1, float z = 5)
    {
        var camera = new PerspectiveCamera(fov, aspect, .1f, 1000) { Position = (0, 0, z) };
        camera.UpdateProjectionMatrix();
        camera.UpdateMatrixWorld();
        return camera;
    }

    private static OrthographicCamera Orthographic(float zoom)
    {
        var camera = new OrthographicCamera(-100, 100, 50, -50, .1f, 1000) { Position = (0, 0, 5), Zoom = zoom };
        camera.UpdateProjectionMatrix();
        camera.UpdateMatrixWorld();
        return camera;
    }

    // Worked by hand: at depth d a 90 degree view is 2d units tall, so 100 px of half height cover d units.
    [Theory]
    [InlineData(0, 0, 0, 100, 100)]
    [InlineData(0, 1, 0, 100, 80)]
    [InlineData(-2, 0, 0, 60, 100)]
    [InlineData(1, 1, 3, 150, 50)]
    [InlineData(1, -1, -5, 110, 110)]
    public void PerspectiveAnchorsLandOnTheirPixel(float x, float y, float z, float px, float py)
    {
        Assert.True(OverlayRegistry.TryProject(Perspective(), (x, y, z), 200, 200, 0, out var p), Invariant($"({x}, {y}, {z})"));
        Assert.Equal(px, p.X, 3);
        Assert.Equal(py, p.Y, 3);
        Assert.Equal(1, p.Scale);
    }

    [Fact]
    public void WideViewUsesItsAspect()
    {
        Assert.True(OverlayRegistry.TryProject(Perspective(aspect: 2), (1, 0, 0), 400, 200, 0, out var p));
        Assert.Equal(220, p.X, 3);
        Assert.Equal(100, p.Y, 3);
    }

    [Theory]
    [InlineData(1, 10, 5, 110, 45)]
    [InlineData(2, 10, 5, 120, 40)]
    public void OrthographicAnchorsFollowZoom(float zoom, float x, float y, float px, float py)
    {
        Assert.True(OverlayRegistry.TryProject(Orthographic(zoom), (x, y, 0), 200, 100, 0, out var p));
        Assert.Equal(px, p.X, 3);
        Assert.Equal(py, p.Y, 3);
    }

    // drei Html objectScale * distanceFactor: factor / (2 tan(fov / 2) distance), or zoom * factor when orthographic.
    // 2 tan(45°) = 2, 2 tan(25°) = 0.9326153, 2 tan(37.5°) = 1.5346540.
    [Theory]
    [InlineData(90, 5, 10, 1f)]
    [InlineData(90, 20, 10, .25f)]
    [InlineData(50, 5, 10, 2.1445069f)]
    [InlineData(75, 8, 4, .3258063f)]
    public void PerspectiveScaleMatchesDrei(float fov, float distance, float factor, float expected)
    {
        Assert.True(OverlayRegistry.TryProject(Perspective(fov, 1, distance), default, 200, 200, factor, out var p));
        Assert.Equal(expected, p.Scale, 1e-4f);
        Assert.Equal(distance, p.Distance, 1e-4f);
    }

    [Theory]
    [InlineData(1, .5f, .5f)]
    [InlineData(3, .5f, 1.5f)]
    public void OrthographicScaleMatchesDrei(float zoom, float factor, float expected)
    {
        Assert.True(OverlayRegistry.TryProject(Orthographic(zoom), default, 200, 100, factor, out var p));
        Assert.Equal(expected, p.Scale, 1e-4f);
    }

    [Fact]
    public void ScaleUsesTheStraightLineDistance()
    {
        // Off axis the distance is the hypotenuse (3-4-5), not the depth.
        Assert.True(OverlayRegistry.TryProject(Perspective(), (3, 0, 1), 200, 200, 10, out var p));
        Assert.Equal(1f, p.Scale, 1e-4f);
        Assert.Equal(5f, p.Distance, 1e-4f);
    }

    [Theory]
    [InlineData(0f, 0f, 6f, 200f)]
    [InlineData(0f, 0f, 5f, 200f)]
    [InlineData(float.NaN, 0f, 0f, 200f)]
    [InlineData(float.PositiveInfinity, 0f, 0f, 200f)]
    [InlineData(0f, 0f, 0f, 0f)]
    public void BehindTheCameraInvalidOrZeroSizeIsRejected(float x, float y, float z, float width)
    {
        // Prove the same call accepts a good anchor first, so a projection that rejects everything fails here.
        Assert.True(OverlayRegistry.TryProject(Perspective(), default, 200, 200, 0, out _));
        Assert.False(OverlayRegistry.TryProject(Perspective(), (x, y, z), width, 200, 0, out _));
    }

    [Fact]
    public void BehindAnOrthographicCameraIsRejected()
    {
        Assert.True(OverlayRegistry.TryProject(Orthographic(1), default, 200, 100, 0, out _));
        Assert.False(OverlayRegistry.TryProject(Orthographic(1), (0, 0, 6), 200, 100, 0, out _));
    }

    [Theory]
    [InlineData(10.4f, 1, 10)]
    [InlineData(10.4f, 2, 10.5f)]
    [InlineData(10.4f, 3, 10.333333f)]
    [InlineData(10.4f, 0, 10)]
    public void TranslationSnapsToDevicePixels(float value, float dpr, float expected) =>
        Assert.Equal(expected, OverlayRegistry.Snap(value, dpr), 4);

    [Fact]
    public void LabelIsCentredOnItsAnchor()
    {
        using var rig = new LabelRig();
        Assert.Equal((80f, 70f, 40f, 20f, 1f, true), rig.Label("label-a"));
        rig.Set(p => p.Wide = true);
        Assert.Equal((60f, 70f, 80f, 20f, 1f, true), rig.Label("label-a"));
        rig.Set(p => p.APosition = new(-1, 0, 0));
        Assert.Equal((40f, 90f, 80f, 20f, 1f, true), rig.Label("label-a"));
    }

    [Fact]
    public void BadFactorsAreIgnoredAndGoodOnesScaleAroundTheCentre()
    {
        using var rig = new LabelRig(static p => p.Factor = 20);
        var label = rig.Label("label-a");
        float expected = 20 / (2 * MathF.Sqrt(26));
        Assert.Equal(expected, label.Scale, 1e-4f);
        Assert.Equal((80f, 70f, true), (label.X, label.Y, label.Visible));
        foreach (float bad in new[] { 0f, -3f, float.NaN, float.PositiveInfinity })
        {
            rig.Set(p => p.Factor = bad);
            Assert.Equal(1f, rig.Label("label-a").Scale);
            Assert.True(rig.Shows("label-a"));
        }
    }

    [Fact]
    public void LabelHidesBehindTheCameraAndPastTheEdgeOnly()
    {
        using var rig = new LabelRig();
        Assert.True(rig.Shows("label-a"));
        rig.Set(p => p.APosition = new(0, 0, 6));
        Assert.False(rig.Shows("label-a"));
        // Anchor 10 px outside: part of the 40 px label is still inside.
        rig.Set(p => p.APosition = new(5.5f, 0, 0));
        Assert.True(rig.Shows("label-a"));
        rig.Set(p => p.APosition = new(8, 0, 0));
        Assert.False(rig.Shows("label-a"));
        rig.Set(p => p.APosition = new(0, float.NaN, 0));
        Assert.False(rig.Shows("label-a"));
        rig.Set(p => p.APosition = new(0, 1, 0));
        Assert.True(rig.Shows("label-a"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void OffsetViewportAndPixelRatioKeepLogicalPlacement(float dpi)
    {
        LabelBody.ResetCounters();
        var page = new LabelOffsetScene();
        using var harness = new Rendering.HeadlessHarness(page, (int)(300 * dpi), (int)(260 * dpi), dpi);
        for (int i = 0; i < 12; i++)
        {
            harness.Controller.TickAnimations(1f / 60);
            harness.Controller.StepIfDirty();
        }

        // The view is 200 x 200 at (30, 25); the label's anchor is its centre at depth 5, moved 0.33 units right.
        var arena = harness.Arena;
        var metadata = harness.Scene.Host.AccessibilityMetadata;
        int node = Enumerable.Range(0, (int)arena.NodeCount).Single(i => metadata.TryGetTestIdForNode((uint)i, out var id) && id == "offset-label");
        var box = arena.ActiveLayoutBoxes[node];
        Assert.True(arena.TryGetActiveVisualEffect((uint)node, out var fx, out _));
        float x = MathF.Round(86.6f * dpi) / dpi;
        Assert.Equal(30 + x, box.X + fx.TranslateX, 3);
        Assert.Equal(25 + 90, box.Y + fx.TranslateY, 3);
        Assert.Equal(1, fx.Opacity);
    }

    [Fact]
    public void ResizeMovesTheLabelWithoutACanvasFrame()
    {
        using var rig = new LabelRig();
        Assert.Equal((80f, 70f), (rig.Label("label-a").X, rig.Label("label-a").Y));
        long frames = rig.State.FrameCount;
        rig.Controller.HandleResize(Host.ViewportMetrics.FromLogical(400, 440, 1));
        rig.Settle();
        Assert.Equal(frames, rig.State.FrameCount);
        Assert.Equal(400f, rig.View.Width);
        Assert.Equal((180f, 70f, true), (rig.Label("label-a").X, rig.Label("label-a").Y, rig.Shows("label-a")));
    }

    [Fact]
    public void AnotherPixelRatioSnapsLabelsAgainWithoutAMove()
    {
        using var rig = new LabelRig(static p => p.APosition = new(.27f, 1, 0));
        Assert.Equal(85f, rig.Label("label-a").X, 3);
        rig.Controller.HandleResize(Host.ViewportMetrics.FromLogical(200, 240, 2));
        rig.Settle();
        Assert.Equal(85.5f, rig.Label("label-a").X, 3);
    }

    [Fact]
    public void OrthographicCanvasPlacesLabelsInPixels()
    {
        using var rig = new LabelRig(static p =>
        {
            p.View = new CanvasCamera { Orthographic = true, Zoom = 10 };
            p.Factor = .1f;
        });
        Assert.Equal((80f, 80f, 1f, true), (rig.Label("label-a").X, rig.Label("label-a").Y, rig.Label("label-a").Scale, rig.Shows("label-a")));
    }
}
