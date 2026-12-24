using System.Diagnostics;
using Ravia.Host;
using Ravia.Three.Components;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-4: the limits hold, and nothing about them keeps the canvas awake.</summary>
public sealed class OverlayLimitTests(ITestOutputHelper output)
{
    private static void Settle(CanvasRig rig)
    {
        // Tree builds finish on workers and wake the canvas.
        var clock = Stopwatch.StartNew();
        int quiet = 0;
        while (quiet < 20)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), "The canvas never became idle.");
            quiet = rig.Rig.Frame() == FrameStepKind.Idle && rig.Rig.IsIdle ? quiet + 1 : 0;
            Thread.Sleep(5);
        }
    }

    private sealed class CanvasRig(ManyLabels page) : IDisposable
    {
        internal readonly ManyLabels Page = page;
        internal readonly Components.CanvasTestRig<ManyLabels> Rig = new(page, 200, 200) { UnmountOnDispose = true };
        internal ThreeState State => Page.Canvas!.State!;
        public void Dispose() => Rig.Dispose();
    }

    [Fact]
    public void ManyLargeOccludersSettleWithoutEvictingEachOther()
    {
        using var rig = new CanvasRig(new ManyLabels { Count = 1, Occluded = 1, Stacked = true });
        rig.Rig.RunUntilIdle();
        for (int i = 0; i < PickingCache.Capacity + 6; i++)
        {
            // All around the line of sight; none crosses it.
            float angle = i * .3f;
            rig.State.Scene.Add(new Mesh(new BoxGeometry(1, 1, 1, 8, 8, 8), new MeshBasicMaterial())
            {
                Position = (MathF.Cos(angle) * .75f, MathF.Sin(angle) * .75f, 1)
            });
        }

        rig.State.Invalidate();
        Settle(rig);
        Assert.Equal(1, rig.State.Overlay!.HtmlCount);
        long rays = rig.State.Overlay!.Rays;
        for (int i = 0; i < 20; i++) Assert.Equal(FrameStepKind.Idle, rig.Rig.Frame());
        Assert.Equal(rays, rig.State.Overlay.Rays);
    }

    [Fact]
    public void ABuildThatFailsIsNotRepeated()
    {
        using var rig = new CanvasRig(new ManyLabels { Count = 1, Occluded = 1, Stacked = true });
        rig.Rig.RunUntilIdle();
        // The index is out of range, so the native builder refuses the mesh.
        var geometry = new BoxGeometry(1, 1, 1, 8, 8, 8);
        ((Uint16BufferAttribute)geometry.Index!).Array[4] = 60000;
        rig.State.Scene.Add(new Mesh(geometry, new MeshBasicMaterial()) { Position = (0, 0, 2) });
        rig.State.Invalidate();
        Settle(rig);
        long rays = rig.State.Overlay!.Rays;
        rig.State.Invalidate();
        Settle(rig);
        // One frame, one ray: no build finished in between.
        Assert.Equal(rays + 1, rig.State.Overlay.Rays);
    }

    [Fact]
    public void TheNinthOccludeLabelIsShownAndTheFirstEightAreStable()
    {
        LabelBody.ResetCounters();
        using var rig = new CanvasRig(new ManyLabels { Count = 9, Occluded = 9, Stacked = true });
        rig.Rig.RunUntilIdle();
        rig.State.Scene.Add(new Mesh(new BoxGeometry(), new MeshBasicMaterial()) { Position = (0, 0, 2) });
        rig.State.Invalidate();
        rig.Rig.RunUntilIdle();
        var overlay = rig.State.Overlay!;
        var shown = overlay.Html.Where(static s => s.Sequence != 0).OrderBy(static s => s.Sequence).Select(static s => s.Drawn).ToArray();
        Assert.Equal([false, false, false, false, false, false, false, false, true], shown);
    }

    [Fact]
    public void HotReloadRegistersLabelsAgainAndKeepsProxies()
    {
        LabelBody.ResetCounters();
        using var rig = new CanvasRig(new ManyLabels { Count = 3, Meshes = 2 });
        rig.Rig.RunUntilIdle();
        var overlay = rig.State.Overlay!;
        uint sequence = overlay.Html.Max(static s => s.Sequence);
        RaviaHotReloadRegistry.NotifyHotReload([typeof(ManyLabels)]);
        rig.Page.Set(static _ => { });
        rig.Rig.RunUntilIdle();
        Assert.Equal((3, 2), (overlay.HtmlCount, overlay.ProxyCount));
        Assert.True(overlay.Html.Where(static s => s.Sequence != 0).All(s => s.Sequence > sequence && s.Drawn));
        Assert.Equal(3, LabelBody.Mounted.Count);
        Assert.Equal(2, rig.Rig.Controller.BuildAccessibilityTree().Nodes.ToArray().Count(static n => n.Role == AccessibilityRole.Button));
        Assert.True(rig.Rig.IsIdle);
    }

    [Fact]
    public void ProjectionAndOcclusionTimeIsLogged()
    {
        using var rig = new CanvasRig(new ManyLabels { Count = OverlayRegistry.HtmlLimit, Occluded = OverlayRegistry.OcclusionLimit, Meshes = OverlayRegistry.ProxyLimit });
        rig.Rig.RunUntilIdle();
        var overlay = rig.State.Overlay!;
        for (int i = 0; i < 200; i++) overlay.Update();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < 500; i++) overlay.Update();
        output.WriteLine($"H12 update {Stopwatch.GetElapsedTime(start).TotalMilliseconds / 500:F3} ms per canvas frame (64 Html, 8 Occlude, 256 proxies)");
    }
}
