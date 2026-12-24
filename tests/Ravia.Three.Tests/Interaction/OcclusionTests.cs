using Ravia.Host;
using Ravia.Three.Components;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-4 matrix 3: what hides an <c>Occlude</c> label, and what it costs.</summary>
public sealed class OcclusionTests
{
    private static LabelRig Blocked(Action<LabelScene>? more = null) => new(p =>
    {
        p.Occlude = p.ShowBlocker = true;
        more?.Invoke(p);
    });

    private static void Redraw(LabelRig rig)
    {
        rig.State.Invalidate();
        rig.Settle();
    }

    [Fact]
    public void OnlyAnOpaqueMeshInFrontHidesTheLabel()
    {
        using var rig = Blocked();
        Assert.True(rig.Node("label-a") >= 0);
        Assert.False(rig.Shows("label-a"));
        Material[] clear =
        [
            new MeshBasicMaterial { Transparent = true, Opacity = .5f },
            new MeshBasicMaterial { DepthWrite = false },
            new MeshBasicMaterial { Wireframe = true },
            new MeshBasicMaterial { Visible = false },
        ];
        foreach (Material material in clear)
        {
            rig.Set(p => p.BlockerMaterial = material);
            Assert.True(rig.Shows("label-a"));
            rig.Set(static p => p.BlockerMaterial = new MeshBasicMaterial());
            Assert.False(rig.Shows("label-a"));
        }

        rig.Set(static p => p.Occlude = false);
        Assert.True(rig.Shows("label-a"));
        rig.Set(static p => p.Occlude = true);
        Assert.False(rig.Shows("label-a"));
        // Behind the label, hidden, or on a layer the camera does not draw.
        rig.Set(static p => p.BlockerPosition = new(0, 1.4f, -2));
        Assert.True(rig.Shows("label-a"));
        rig.Set(static p => p.BlockerPosition = new(0, 1, 2));
        Mesh blocker = rig.Page.Blocker!.Object;
        blocker.Visible = false;
        Redraw(rig);
        Assert.True(rig.Shows("label-a"));
        blocker.Visible = true;
        blocker.Layers.Set(3);
        Redraw(rig);
        Assert.True(rig.Shows("label-a"));
    }

    public static TheoryData<Material, Material> SolidAndWireframe => new()
    {
        { new MeshStandardMaterial(), new MeshStandardMaterial { Wireframe = true } },
        { new MeshPhysicalMaterial(), new MeshPhysicalMaterial { Wireframe = true } },
        { new MeshLambertMaterial(), new MeshLambertMaterial { Wireframe = true } },
        { new MeshPhongMaterial(), new MeshPhongMaterial { Wireframe = true } },
        { new MeshToonMaterial(), new MeshToonMaterial { Wireframe = true } },
        { new MeshMatcapMaterial(), new MeshMatcapMaterial { Wireframe = true } },
        { new MeshNormalMaterial(), new MeshNormalMaterial { Wireframe = true } },
        { new MeshDepthMaterial(), new MeshDepthMaterial { Wireframe = true } },
    };

    [Theory]
    [MemberData(nameof(SolidAndWireframe), DisableDiscoveryEnumeration = true)]
    public void EverySolidMaterialHidesTheLabelAndNoWireframeDoes(Material solid, Material wireframe)
    {
        using var rig = Blocked(p => p.BlockerMaterial = solid);
        Assert.False(rig.Shows("label-a"));
        rig.Set(p => p.BlockerMaterial = wireframe);
        Assert.True(rig.Shows("label-a"));
    }

    [Fact]
    public void TheLabelsOwnMeshNeverHidesIt()
    {
        using var rig = new LabelRig(static p => { p.Occlude = true; p.APosition = new(0, 0, -1); });
        Assert.Equal(1, rig.State.Overlay!.Rays > 0 ? 1 : 0);
        Assert.True(rig.Shows("label-a"));
        rig.Set(static p => { p.ShowBlocker = true; p.BlockerPosition = new(0, 0, 2); });
        Assert.False(rig.Shows("label-a"));
    }

    [Fact]
    public void AMovingMeshIsSeenWhileTheCameraStandsStill()
    {
        using var rig = Blocked();
        Assert.False(rig.Shows("label-a"));
        rig.Page.Blocker!.Object.Position.X = 3;
        Redraw(rig);
        Assert.True(rig.Shows("label-a"));
        rig.Page.Blocker.Object.Position.X = 0;
        Redraw(rig);
        Assert.False(rig.Shows("label-a"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrthographicRaysRunAlongTheView(bool orthographic)
    {
        // Straight in front of the label along z, but above the line from a perspective camera to it.
        using var rig = Blocked(p =>
        {
            p.BlockerPosition = new(0, 1.4f, 3.5f);
            if (orthographic) p.View = new CanvasCamera { Orthographic = true, Zoom = 10 };
        });
        Assert.True(rig.State.Overlay!.Rays > 0);
        Assert.Equal(!orthographic, rig.Shows("label-a"));
    }

    private static void Until(LabelRig rig, bool shown) => Assert.True(SpinWait.SpinUntil(() =>
    {
        rig.Rig.RunUntilIdle();
        return rig.Shows("label-a") == shown;
    }, TimeSpan.FromSeconds(10)));

    /// <summary>Waits until rays decided about the first label.</summary>
    private static void Known(LabelRig rig) => Assert.True(SpinWait.SpinUntil(() =>
    {
        Redraw(rig);
        return rig.State.Overlay!.Html[rig.State.Overlay.HtmlOrder[0]].OcclusionKnown;
    }, TimeSpan.FromSeconds(10)));

    [Fact]
    public void ABuildInTheWayKeepsANewLabelHiddenAndWakesTheCanvasLater()
    {
        bool held = F3Admission.Heavy.Wait(0);
        Assert.True(held);
        try
        {
            var geometry = new BoxGeometry(1, 1, 1, 8, 8, 8);
            using var other = new Raycaster();
            Assert.True(other.Prepare(geometry));
            // Beside the line of sight, as in the next test; the same geometry is already being built elsewhere.
            using var rig = Blocked(p =>
            {
                p.BlockerGeometry = geometry;
                p.BlockerPosition = new(.6f, 1, 2);
            });
            Assert.False(rig.Shows("label-a"));
            Assert.True(rig.Rig.IsIdle);
            F3Admission.Heavy.Release();
            held = false;
            Until(rig, shown: true);
            Assert.True(rig.Rig.IsIdle);
            // It has a tree of its own now.
            rig.Page.Blocker!.Object.Position.X = 0;
            Redraw(rig);
            Assert.False(rig.Shows("label-a"));
        }
        finally
        {
            if (held) F3Admission.Heavy.Release();
        }
    }

    [Fact]
    public void MoreLargeMeshesThanTreesTakeTurns()
    {
        using var rig = Blocked(static p => p.BlockerPosition = new(3, 1, 2));
        Assert.True(rig.Shows("label-a"));
        var geometries = new List<BufferGeometry>();
        for (int i = 0; i < PickingCache.Capacity + 4; i++)
        {
            BufferGeometry geometry = new BoxGeometry(1, 1, 1, 8, 8, 8);
            geometries.Add(geometry);
            rig.Set(p => { p.BlockerGeometry = geometry; p.BlockerPosition = new(0, 1, 2); });
            Until(rig, shown: false);
            rig.Set(static p => p.BlockerPosition = new(3, 1, 2));
            Assert.True(rig.Shows("label-a"));
        }

        // The first one lost its tree; it gets another.
        rig.Set(p => { p.BlockerGeometry = geometries[0]; p.BlockerPosition = new(0, 1, 2); });
        Until(rig, shown: false);
        GC.KeepAlive(geometries);
    }

    [Fact]
    public void TooManyLargeMeshesAtOnceLetTheCanvasSleep()
    {
        using var rig = Blocked(static p => p.BlockerPosition = new(3, 1, 2));
        // All beside the line, so none hides the label and every one is tested.
        for (int i = 0; i < PickingCache.Capacity + 2; i++)
        {
            var mesh = new Mesh(new BoxGeometry(1, 1, 1, 8, 8, 8), new MeshBasicMaterial());
            mesh.Position.Set(.6f, 1, 2);
            rig.State.Scene.Add(mesh);
        }

        rig.State.Invalidate();
        Assert.True(SpinWait.SpinUntil(() =>
        {
            for (int i = 0; i < 60 && !rig.Rig.IsIdle; i++) rig.Rig.Frame();
            Thread.Sleep(20);
            return rig.Rig.IsIdle && rig.Shows("label-a");
        }, TimeSpan.FromSeconds(20)));
        for (int i = 0; i < 20; i++) Assert.Equal(FrameStepKind.Idle, rig.Rig.Frame());

        // All of them leave and one without a tree comes, in a single frame.
        Object3D[] crowd = [.. rig.State.Scene.Children.Items.OfType<Mesh>().Where(static m => m.Position.X == .6f)];
        Assert.Equal(PickingCache.Capacity + 2, crowd.Length);
        foreach (Object3D mesh in crowd) mesh.Position.X = 3;
        var last = new Mesh(new BoxGeometry(1, 1, 1, 8, 8, 8), new MeshBasicMaterial());
        last.Position.Set(0, 1, 2);
        rig.State.Scene.Add(last);
        rig.State.Invalidate();
        Until(rig, shown: false);
        rig.Settle();
    }

    [Fact]
    public void AnUnusedTreeMakesRoomWhenMemoryIsShort()
    {
        const int Id = -7;
        long taken = 0;
        while (PickingBudget.TryStart(Id, 0, 1024, null) == PickingStart.Started)
        {
            PickingBudget.Wake(PickingBudget.Finish(Id, 0));
            taken += 1024;
        }

        try
        {
            // Room for one tree of 768 triangles (17,408 bytes) and no second one.
            PickingBudget.Release(24 * 1024);
            taken -= 24 * 1024;
            var second = new BoxGeometry(1, 1, 1, 8, 8, 8);
            using var rig = Blocked(static p => p.BlockerGeometry = new BoxGeometry(1, 1, 1, 8, 8, 8));
            BufferGeometry first = rig.Page.BlockerGeometry;
            Known(rig);
            Assert.False(rig.Shows("label-a"));
            rig.Set(static p => p.BlockerMaterial = new MeshBasicMaterial { Transparent = true });
            Assert.True(rig.Shows("label-a"));
            rig.Set(p => { p.BlockerGeometry = second; p.BlockerMaterial = new MeshBasicMaterial(); });
            Until(rig, shown: false);
            rig.Settle();
            GC.KeepAlive(first);
        }
        finally
        {
            PickingBudget.Release(taken);
        }
    }

    [Fact]
    public void AMeshThatKeepsChangingCostsNothingAndHidesTheLabelAgainAtRest()
    {
        using var rig = Blocked(static p => p.BlockerGeometry = new BoxGeometry(1, 1, 1, 8, 8, 8));
        Until(rig, shown: false);
        Known(rig);
        Assert.False(rig.Shows("label-a"));
        BufferAttribute positions = rig.Page.BlockerGeometry.GetAttribute("position")!;
        void Change()
        {
            positions.NeedsUpdate = true;
            rig.State.Invalidate();
            rig.Rig.Frame();
        }

        for (int i = 0; i < 4; i++) Change();
        Assert.False(rig.Shows("label-a"));
        for (int i = 0; i < 40; i++) Change();
        Assert.True(rig.Shows("label-a"));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) Change();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Until(rig, shown: false);
        rig.Settle();
    }

    [Fact]
    public void ALargeMeshWaitsForItsTreeAndWakesTheCanvasOnce()
    {
        bool held = F3Admission.Heavy.Wait(0);
        Assert.True(held);
        try
        {
            // 768 triangles beside the line of sight: its bounding sphere is crossed, the box is not.
            using var rig = Blocked(static p =>
            {
                p.BlockerGeometry = new BoxGeometry(1, 1, 1, 8, 8, 8);
                p.BlockerPosition = new(.6f, 1, 2);
            });
            Assert.True(rig.Node("label-a") >= 0);
            Assert.False(rig.Shows("label-a"));
            F3Admission.Heavy.Release();
            held = false;
            Assert.True(SpinWait.SpinUntil(() =>
            {
                rig.Rig.RunUntilIdle();
                return rig.Shows("label-a");
            }, TimeSpan.FromSeconds(10)));
            Assert.True(rig.Rig.IsIdle);
            rig.Page.Blocker!.Object.Position.X = 0;
            Redraw(rig);
            Assert.False(rig.Shows("label-a"));
        }
        finally
        {
            if (held) F3Admission.Heavy.Release();
        }
    }

    [Fact]
    public void AtMostEightRaysPerCanvasFrameAndNoneWithoutOne()
    {
        LabelBody.ResetCounters();
        var page = new ManyLabels { Count = 12, Occluded = 12 };
        using var rig = new Components.CanvasTestRig<ManyLabels>(page, 200, 200) { UnmountOnDispose = true };
        rig.RunUntilIdle();
        var state = page.Canvas!.State!;
        var overlay = state.Overlay!;
        long rays = overlay.Rays, frames = state.FrameCount;
        state.Invalidate();
        rig.RunUntilIdle();
        Assert.Equal(frames + 1, state.FrameCount);
        Assert.Equal(rays + OverlayRegistry.OcclusionLimit, overlay.Rays);
        rays = overlay.Rays;
        page.Set(static _ => { });
        rig.RunUntilIdle();
        Assert.Equal(frames + 1, state.FrameCount);
        Assert.Equal(rays, overlay.Rays);
        Assert.Equal(FrameStepKind.Idle, rig.Frame());
    }
}
