using Xunit;

namespace Ravia.Controls.Tests;

public sealed class LaneCW3bViewerTests
{
    // ───────────────────────────── Pure math ─────────────────────────────
    [Fact]
    public void ViewerTransformMath_ZoomClampRubberBandInertiaInterpolation()
    {
        ViewerTransform z = ViewerTransformMath.ZoomAbout(ViewerTransform.Identity, 2f, 100f, 50f, 1f, 4f);
        Assert.Equal(new ViewerTransform(2f, -100f, -50f), z);
        Assert.Equal(4f, ViewerTransformMath.ZoomAbout(z, 40f, 0f, 0f, 1f, 4f).Scale);
        Assert.Equal(1f, ViewerTransformMath.ZoomAbout(z, 0.1f, 0f, 0f, 1f, 4f).Scale);

        ViewerTransformMath.GetBounds(400f, 200f, 1f, 10f, out float min, out float max);
        Assert.Equal(100f, min);
        Assert.Equal(100f, max);
        ViewerTransformMath.GetBounds(400f, 800f, 1f, 10f, out min, out max);
        Assert.Equal(-410f, min);
        Assert.Equal(10f, max);
        Assert.True(ViewerTransformMath.CanPanAxis(400f, 800f, 1f, 0f));
        Assert.False(ViewerTransformMath.CanPanAxis(400f, 200f, 1.5f, 0f));

        ViewerTransform clamped = ViewerTransformMath.Clamp(new ViewerTransform(1f, 50f, -900f), 400f, 300f, 800f, 600f, 0f);
        Assert.Equal(new ViewerTransform(1f, 0f, -300f), clamped);

        Assert.Equal(-20f, ViewerTransformMath.RubberBand(-10f, -10f, -100f, 0f));
        Assert.Equal(10f, ViewerTransformMath.RubberBand(-10f, 30f, -100f, 0f)); // −10 → 0 inside, then 20·0.5 past the bound.
        Assert.Equal(15f, ViewerTransformMath.RubberBand(20f, -5f, -100f, 0f)); // Moving back in is unresisted.
        Assert.Equal(-110f, ViewerTransformMath.RubberBand(-100f, -20f, -100f, 0f));

        Assert.Equal(-100f, ViewerTransformMath.ProjectInertia(-10f, -5000f, -100f, 0f, out float v1));
        Assert.Equal(-5000f, v1);
        Assert.Equal(0f, ViewerTransformMath.ProjectInertia(30f, 2000f, -100f, 0f, out float v2));
        Assert.Equal(0f, v2); // Released past a bound: outward velocity discarded.
        Assert.Equal(-50f + (100f * ViewerTransformMath.InertiaHorizonSeconds), ViewerTransformMath.ProjectInertia(-50f, 100f, -100f, 0f, out _), 3);

        Assert.Equal(2f, ViewerTransformMath.InterpolateLog(1f, 4f, 0.5f), 3);
        var from = new ViewerTransform(1f, 0f, 0f);
        var to = new ViewerTransform(2f, -100f, -40f);
        Assert.Equal(from, ViewerTransformMath.InterpolateZoom(from, to, 0f));
        ViewerTransform end = ViewerTransformMath.InterpolateZoom(from, to, 1f);
        Assert.Equal(to.Scale, end.Scale, 4);
        Assert.Equal(to.TranslateX, end.TranslateX, 3);
        Assert.Equal(to.TranslateY, end.TranslateY, 3);
        ViewerTransform mid = ViewerTransformMath.InterpolateZoom(from, to, 0.5f);
        Assert.Equal(MathF.Sqrt(2f), mid.Scale, 3);
        // Fixed point (100, 40) stays fixed mid-transition.
        Assert.Equal(100f, mid.TranslateX + (mid.Scale * 100f), 2);
        ViewerTransform pan = ViewerTransformMath.InterpolateZoom(from, new ViewerTransform(1f, -50f, 20f), 0.5f);
        Assert.Equal(new ViewerTransform(1f, -25f, 10f), pan);

        new ViewerTransform(2f, -100f, -50f).ViewportToContent(100f, 50f, out float cx, out float cy);
        Assert.Equal(100f, cx);
        Assert.Equal(50f, cy);

        var controller = new InteractiveViewerController();
        for (int i = 0; i < 10; i++)
        {
            controller.PanBy(i, 0f);
        }

        Assert.Equal(8, controller.PendingCommandCount); // Fixed ring; the oldest commands are dropped.
    }
}
