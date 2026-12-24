using Ravia.Host;
using Ravia.Three.Components;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-4 review round: input that must not reach hidden or unrelated targets, unusual geometry, and what labels give back.</summary>
public sealed class LabelReviewTests
{
    private static int Node(Components.CanvasTestRig<InputLabelScene> rig, string testId)
    {
        var metadata = rig.Harness.Scene.Host.AccessibilityMetadata;
        for (int i = 0; i < rig.Harness.Arena.NodeCount; i++)
            if (metadata.TryGetTestIdForNode((uint)i, out string? id) && id == testId) return i;
        return -1;
    }

    private static bool Shown(Components.CanvasTestRig<InputLabelScene> rig) =>
        rig.Harness.Arena.TryGetActiveVisualEffect((uint)Node(rig, "field-label"), out VisualEffect fx, out _) && fx.Opacity > 0;

    private static uint Focused(Components.CanvasTestRig<InputLabelScene> rig)
    {
        rig.Controller.GetFocusedTarget(out uint component, out _);
        return component;
    }

    private static void Click(FrameLoopController controller, float x, float y)
    {
        controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary));
        controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary));
    }

    private static void Type(FrameLoopController controller)
    {
        controller.HandleTextInput("z"u8);
        controller.HandleKeyDown(KeyCode.Backspace);
        controller.HandleKeyDown(KeyCode.Backspace);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFieldInALabelThatTakesNoInputLosesFocusAndKeepsItsText(bool occlude)
    {
        var page = new InputLabelScene();
        using var rig = new Components.CanvasTestRig<InputLabelScene>(page, 200, 200) { UnmountOnDispose = true };
        rig.RunUntilIdle();
        Assert.True(Shown(rig));
        Click(rig.Controller, 100, 100);
        rig.RunUntilIdle();
        Assert.NotEqual(0u, Focused(rig));
        Assert.True(rig.Controller.HandleTextInput("c"u8));
        rig.RunUntilIdle();
        string typed = page.Text;
        Assert.Equal(3, typed.Length);

        page.Set(p =>
        {
            if (occlude) p.BlockerPosition = new(0, 0, 2);
            else p.Interactive = false;
        });
        for (int i = 0; i < 12; i++)
        {
            rig.Frame();
            // Switching input off must not make the label blink.
            if (!occlude) Assert.True(Shown(rig));
        }

        Assert.True(rig.IsIdle);
        Assert.Equal(!occlude, Shown(rig));
        Assert.Equal(0u, Focused(rig));
        Type(rig.Controller);
        rig.RunUntilIdle();
        Assert.Equal(typed, page.Text);

        page.Set(static p => { p.BlockerPosition = new(4, 0, 2); p.Interactive = true; });
        rig.RunUntilIdle();
        Assert.True(Shown(rig));
        Assert.Equal(typed, page.Text);
        Click(rig.Controller, 100, 100);
        rig.RunUntilIdle();
        Assert.NotEqual(0u, Focused(rig));
        Assert.True(rig.Controller.HandleTextInput("d"u8));
        rig.RunUntilIdle();
        Assert.Equal(4, page.Text.Length);
    }

    [Theory]
    [InlineData(1, false, "focus input change blur")]
    [InlineData(1, true, "focus input input change blur")]
    [InlineData(2, false, "focus blur")]
    public void HidingALabelEndsFocusLikeAnyOtherBlur(int kind, bool composing, string expected)
    {
        var page = new InputLabelScene { Kind = kind };
        using var rig = new Components.CanvasTestRig<InputLabelScene>(page, 200, 200) { UnmountOnDispose = true };
        rig.RunUntilIdle();
        int discarded = 0;
        rig.Controller.SetDiscardImeHandler(() => discarded++);
        if (kind == 1) Click(rig.Controller, 100, 100);
        else rig.Controller.HandleKeyDown(KeyCode.Tab);
        rig.RunUntilIdle();
        rig.Controller.HandleTextInput("c"u8);
        rig.RunUntilIdle();
        if (composing) Assert.True(rig.Controller.HandleImeSetMarkedText("か"u8, 1, 0, -1, 0));
        rig.RunUntilIdle();
        discarded = 0;

        page.Set(static p => p.BlockerPosition = new(0, 0, 2));
        rig.RunUntilIdle();
        Assert.False(Shown(rig));
        Assert.Equal(0u, Focused(rig));
        Assert.Equal(composing ? 1 : 0, discarded);
        // Composing reports its own input events; only that they come before the change matters.
        Assert.Equal(expected, string.Join(' ', page.Events));
        if (kind == 1)
        {
            var host = rig.Harness.Scene.Host;
            ElementNode field = rig.Harness.Arena.ActiveNodes[Node(rig, "field")];
            Assert.False(host.TextInputStates.TryGetSlot(field.ComponentId, field.StableKey)!.Buffer.HasMarkedText);
        }

        rig.RunUntilIdle();
        Assert.True(rig.IsIdle);
        Assert.Equal(expected, string.Join(' ', page.Events));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADraftIsCommittedBeforeTheLabelStopsTakingInput(bool occlude)
    {
        DraftProbe.Reset();
        var page = new InputLabelScene { Kind = 3 };
        using var rig = new Components.CanvasTestRig<InputLabelScene>(page, 200, 200) { UnmountOnDispose = true };
        rig.RunUntilIdle();
        Click(rig.Controller, 100, 100);
        rig.RunUntilIdle();
        Assert.Equal((42, 0), (DraftProbe.Draft, DraftProbe.Committed));
        page.Set(p =>
        {
            if (occlude) p.BlockerPosition = new(0, 0, 2);
            else p.Interactive = false;
        });
        rig.RunUntilIdle();
        Assert.True(rig.IsIdle);
        Assert.Equal(0u, Focused(rig));
        // Committed first; then drawn without input, which dropped the draft.
        Assert.Equal((0, 42), (DraftProbe.Draft, DraftProbe.Committed));
        Click(rig.Controller, 100, 100);
        Assert.Equal(0, DraftProbe.Draft);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALabelThatEndsFocusTakesNoOtherInput(bool focusInside)
    {
        var page = new InputLabelScene { Kind = 4 };
        using var rig = new Components.CanvasTestRig<InputLabelScene>(page, 200, 200) { UnmountOnDispose = true };
        rig.RunUntilIdle();
        const float Button = 120;
        Click(rig.Controller, Button, 100);
        Assert.Equal(["click"], page.Events);
        Click(rig.Controller, focusInside ? 80 : 10, focusInside ? 100 : 10);
        rig.RunUntilIdle();
        Assert.NotEqual(0u, Focused(rig));
        page.Events.Clear();

        page.Set(static p => p.Interactive = false);
        for (int i = 0; i < 5; i++)
        {
            rig.Frame();
            Click(rig.Controller, Button, 100);
            Assert.Empty(page.Events);
        }

        // Switched off and on again within one frame of each other: it works as before.
        page.Set(static p => p.Interactive = true);
        rig.RunUntilIdle();
        Click(rig.Controller, focusInside ? 80 : 10, focusInside ? 100 : 10);
        rig.RunUntilIdle();
        page.Events.Clear();
        page.Set(static p => p.Interactive = false);
        rig.Frame();
        page.Set(static p => p.Interactive = true);
        rig.RunUntilIdle();
        Assert.True(rig.IsIdle);
        Click(rig.Controller, Button, 100);
        Assert.Equal(["click"], page.Events);
    }

    [Theory]
    [InlineData(.2f, 100)]
    [InlineData(6, 0)]
    public void AClickOnMoreButtonsThanTheRouteHoldsActivatesNone(float scale, float at)
    {
        // The large ones cover the view's corner, where a click has the same position as one from the keyboard: none.
        var page = new ManyLabels { Meshes = 80, Stacked = true, MeshScale = new(scale, scale, scale) };
        using var rig = new Components.CanvasTestRig<ManyLabels>(page, 200, 200) { UnmountOnDispose = true };
        rig.RunUntilIdle();
        AccessibilityNode[] buttons = [.. rig.Controller.BuildAccessibilityTree().Nodes.ToArray().Where(static n => n.Role == AccessibilityRole.Button)];
        Assert.Equal(80, buttons.Length);
        Click(rig.Controller, at, at);
        rig.RunUntilIdle();
        Assert.Equal(0, page.Clicks);
        // The keyboard and assistive technology still work.
        rig.Controller.HandleKeyDown(KeyCode.Tab);
        rig.RunUntilIdle();
        rig.Controller.HandleKeyDown(KeyCode.Enter);
        Assert.Equal(1, page.Clicks);
        Assert.True(rig.Controller.PerformAccessibilityPress(buttons[7].ComponentId, buttons[7].StableKey, buttons[7].EventSlotId));
        Assert.Equal(2, page.Clicks);
    }

    [Theory]
    [InlineData(false, CoordinateSystem.WebGL, false)]
    [InlineData(false, CoordinateSystem.WebGPU, false)]
    [InlineData(false, CoordinateSystem.WebGPU, true)]
    [InlineData(true, CoordinateSystem.WebGL, false)]
    [InlineData(true, CoordinateSystem.WebGPU, false)]
    [InlineData(true, CoordinateSystem.WebGPU, true)]
    public void AnchorsOutsideTheDepthRangeAreRejected(bool orthographic, CoordinateSystem system, bool reversed)
    {
        // At z = 5 with planes 2 and 10 away: drawn between z = 3 and z = -5.
        Camera camera = orthographic ? new OrthographicCamera(-10, 10, 10, -10, 2, 10) : new PerspectiveCamera(90, 1, 2, 10);
        camera.Position.Set(0, 0, 5);
        camera.CoordinateSystem = system;
        camera.ReversedDepth = reversed;
        if (camera is PerspectiveCamera p) p.UpdateProjectionMatrix();
        else ((OrthographicCamera)camera).UpdateProjectionMatrix();
        camera.UpdateMatrixWorld();
        bool At(float z) => OverlayRegistry.TryProject(camera, (0, 0, z), 200, 200, 0, out _);
        Assert.True(At(2.99f));
        Assert.False(At(3.01f));
        Assert.True(At(-4.99f));
        Assert.False(At(-5.01f));
    }

    private static LabelRig Blocked(BufferGeometry geometry) => new(p =>
    {
        p.Occlude = p.ShowBlocker = true;
        p.BlockerGeometry = geometry;
    });

    private static void Settled(LabelRig rig) => Assert.True(SpinWait.SpinUntil(() =>
    {
        rig.State.Invalidate();
        rig.Rig.RunUntilIdle();
        return rig.Rig.IsIdle && rig.State.Overlay!.Html[rig.State.Overlay.HtmlOrder[0]].OcclusionKnown;
    }, TimeSpan.FromSeconds(10)));

    // The same triangle many times. The first (degenerate) ones hide nothing.
    private static BufferGeometry Triangles(int degenerate, int solid)
    {
        int[] index = new int[(degenerate + solid) * 3];
        for (int i = degenerate * 3; i < index.Length; i++) index[i] = i % 3;
        return new BufferGeometry()
            .SetAttribute("position", new Float32BufferAttribute([-1, -1, 0, 1, -1, 0, 0, 1, 0], 3))
            .SetIndex(index);
    }

    [Fact]
    public void ALargeMeshWithTooManyCandidatesHidesTheLabel()
    {
        // The tree query returns at most 4,096 triangles; this ray passes 4,100.
        using var rig = Blocked(Triangles(0, 4100));
        Settled(rig);
        Assert.False(rig.Shows("label-a"));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(20000, false)]
    public void ALargeMeshDrawnFromTheMiddleOfATriangleIsScannedUpToALimit(int degenerate, bool hides)
    {
        BufferGeometry geometry = Triangles(degenerate, 300);
        geometry.SetDrawRange(1, int.MaxValue);
        using var rig = Blocked(geometry);
        Settled(rig);
        Assert.Equal(!hides, rig.Shows("label-a"));
    }

    [Fact]
    public void GeometryThatIsNotDrawnIsSkipped()
    {
        using var rig = new LabelRig(static p => p.Occlude = true);
        LayoutBox before = rig.Proxy("Pump")!.Value.Bounds;
        var flat = new BufferGeometry().SetAttribute("position", new Float32BufferAttribute([-1, -1, 1, -1, 0, 1], 2));
        var data = new InterleavedBuffer(new float[9], 3);
        var outside = new BufferGeometry().SetAttribute("position", new InterleavedBufferAttribute(data, 3, 1));
        foreach (BufferGeometry bad in new[] { flat, outside })
        {
            var inFront = new Mesh(bad, new MeshBasicMaterial());
            inFront.Position.Set(0, 1, 2);
            rig.State.Scene.Add(inFront);
            rig.Page.Pump!.Object.Add(new Mesh(bad, new MeshBasicMaterial()));
        }

        // Out of the renderer's way: only the label code may look at these meshes.
        rig.State.Overlay!.Update();
        rig.Rig.RunUntilIdle();
        Assert.True(rig.Shows("label-a"));
        Assert.Equal(before, rig.Proxy("Pump")!.Value.Bounds);
    }

    [Fact]
    public void AMeshThatDrawsNoTriangleHasNoButton()
    {
        using var rig = new LabelRig(static p => p.ShowA = false);
        BufferGeometry geometry = rig.Page.Pump!.Object.Geometry;
        foreach ((int start, int count, bool drawn) in new[] { (0, 0, false), (0, int.MaxValue, true), (0, 2, false), (100, 30, false), (0, 3, true) })
        {
            geometry.SetDrawRange(start, count);
            rig.State.Invalidate();
            rig.Settle();
            Assert.Equal(drawn, rig.Proxy("Pump") is not null);
        }

        // A drawn child still gives the parent its button.
        geometry.SetDrawRange(0, 0);
        rig.Page.Pump.Object.Add(new Mesh(new BoxGeometry(), new MeshBasicMaterial()));
        rig.State.Invalidate();
        rig.Settle();
        Assert.NotNull(rig.Proxy("Pump"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheLastOccludingLabelGivesItsTreesBack(bool remove)
    {
        using var rig = new LabelRig(static p => p.ShowBlocker = true);
        long before = F3Admission.Interaction.Used;
        var geometry = new BoxGeometry(1, 1, 1, 8, 8, 8);
        rig.Set(p => { p.Occlude = true; p.BlockerGeometry = geometry; });
        Hidden(rig);
        Assert.Equal(PickingState.Ready, rig.State.Overlay!.OcclusionRays!.StateOf(geometry));
        rig.Set(p =>
        {
            if (remove) p.ShowA = false;
            else p.Occlude = false;
        });
        Assert.True(SpinWait.SpinUntil(() => F3Admission.Interaction.Used <= before, TimeSpan.FromSeconds(5)));
        // It works again afterwards.
        rig.Set(static p => p.ShowA = p.Occlude = true);
        Hidden(rig);
        rig.Settle();
    }

    [Fact]
    public void AManualCanvasGivesTheTreesBackWithoutAnotherFrame()
    {
        using var rig = new LabelRig(static p => { p.Loop = FrameLoop.Never; p.ShowBlocker = true; });
        long before = F3Admission.Interaction.Used;
        rig.Set(static p => { p.Occlude = true; p.BlockerGeometry = new BoxGeometry(1, 1, 1, 8, 8, 8); });
        double time = 0;
        Assert.True(SpinWait.SpinUntil(() =>
        {
            rig.State.Advance(time += 16);
            rig.Rig.RunUntilIdle();
            return rig.State.Overlay!.OcclusionRays?.StateOf(rig.Page.BlockerGeometry) == PickingState.Ready;
        }, TimeSpan.FromSeconds(10)));
        rig.Set(static p => p.Occlude = false);
        Assert.Null(rig.State.Overlay!.OcclusionRays);
        Assert.True(SpinWait.SpinUntil(() => F3Admission.Interaction.Used <= before, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void AManualCanvasPlacesNothingBeforeItsFirstFrame()
    {
        static void Aside(LabelScene page) => page.PumpPosition = new(2, 0, 0);
        using var drawn = new LabelRig(Aside);
        LayoutBox expected = drawn.Proxy("Pump")!.Value.Bounds;
        using var rig = new LabelRig(static p => { Aside(p); p.Loop = FrameLoop.Never; });
        // A resize or another redraw draws nothing either: there is no last scene yet.
        rig.State.View!.InvalidateFromAnyThread();
        rig.Settle();
        Assert.Null(rig.Proxy("Pump"));
        Assert.False(rig.Shows("label-a"));
        rig.State.Advance(16);
        rig.Settle();
        Assert.Equal(expected, rig.Proxy("Pump")!.Value.Bounds);
        Assert.True(rig.Shows("label-a"));
        Assert.Equal(drawn.Label("label-a"), rig.Label("label-a"));
    }

    [Fact]
    public void AHotReloadWithoutTheLastLabelGivesTheTreesBack()
    {
        // No accessible mesh either, so the canvas has nothing left to update.
        using var rig = new LabelRig(static p =>
        {
            p.PumpLabel = null;
            p.Occlude = p.ShowBlocker = true;
            p.BlockerGeometry = new BoxGeometry(1, 1, 1, 8, 8, 8);
        });
        Hidden(rig);
        Assert.NotNull(rig.State.Overlay!.OcclusionRays);
        RaviaHotReloadRegistry.NotifyHotReload([typeof(LabelScene)]);
        rig.Set(static p => p.ShowA = false);
        Assert.Equal((0, 0), (rig.State.Overlay.HtmlCount, rig.State.Overlay.ProxyCount));
        Assert.Null(rig.State.Overlay.OcclusionRays);
    }

    // A label already on screen stays until its first ray, so wait for the tree rather than for an answer.
    private static void Hidden(LabelRig rig) => Assert.True(SpinWait.SpinUntil(() =>
    {
        rig.State.Invalidate();
        rig.Rig.RunUntilIdle();
        return !rig.Shows("label-a");
    }, TimeSpan.FromSeconds(10)));

    [Fact]
    public void AClippedLabelIsNotInTheTabOrder()
    {
        // The label is 40 px wide and one world unit is 20 px: its centre is 30 px, then 15 px, outside the 200 px view.
        using var rig = new LabelRig(static p => { p.Interactive = true; p.APosition = new(6.5f, 0, 0); });
        Assert.False(rig.Shows("label-a"));
        Assert.False(Reachable(rig));
        rig.Set(static p => p.APosition = new(5.75f, 0, 0));
        Assert.True(rig.Shows("label-a"));
        Assert.True(Reachable(rig));
        rig.Set(static p => p.APosition = new(-6.5f, 0, 0));
        Assert.False(Reachable(rig));
        // 20 px high: 12 px above the view is out, 8 px is in.
        rig.Set(static p => p.APosition = new(0, 5.6f, 0));
        Assert.False(Reachable(rig));
        rig.Set(static p => p.APosition = new(0, 5.4f, 0));
        Assert.True(Reachable(rig));
    }

    private static bool Reachable(LabelRig rig)
    {
        ElementNode button = rig.Arena.ActiveNodes[rig.Node("body-button")];
        for (int i = 0; i < 6; i++)
        {
            rig.Controller.HandleKeyDown(KeyCode.Tab);
            rig.Settle();
            if (rig.Focus == (button.ComponentId, button.StableKey)) return true;
        }

        return false;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SwingingBetweenMoreLargeMeshesThanTreesAllocatesNothing(bool wait)
    {
        // Two sets of ten, beside the line of sight so that every one of them is tested; sixteen trees fit.
        using var rig = new LabelRig(static p => p.Occlude = true);
        Group[] sets = [new(), new()];
        var geometries = new BufferGeometry[2][];
        for (int k = 0; k < 2; k++)
        {
            geometries[k] = new BufferGeometry[10];
            for (int i = 0; i < 10; i++)
            {
                var mesh = new Mesh(geometries[k][i] = new BoxGeometry(1, 1, 1, 8, 8, 8), new MeshBasicMaterial());
                mesh.Position.Set(.6f, 1, 2);
                sets[k].Add(mesh);
            }

            rig.State.Scene.Add(sets[k]);
        }

        // Shows one set for eight frames, or until it has had all its trees for eight.
        long Swing(int to)
        {
            sets[to].Position.X = 0;
            sets[1 - to].Position.X = 9;
            long bytes = 0;
            for (int rested = 0, i = 0; rested < 8; i++)
            {
                Assert.True(i < 5000);
                long before = GC.GetAllocatedBytesForCurrentThread();
                rig.State.Invalidate();
                rig.Rig.Frame();
                bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                rested++;
                foreach (BufferGeometry geometry in geometries[to])
                    if (wait && rig.State.Overlay!.OcclusionRays!.StateOf(geometry) != PickingState.Ready) rested = 0;
                Thread.Sleep(1);
            }

            return bytes;
        }

        for (int i = 0; i < 8; i++) Swing(i & 1);
        int builds = PickingJob.Builds, jobs = PickingJob.Created;
        for (int i = 0; i < 16; i++) Assert.Equal(0, Swing(i & 1));
        // Sixteen of the twenty trees fit, so every full round trip builds at least four again.
        Assert.True(PickingJob.Builds - builds >= (wait ? 8 * 4 : 1));
        Assert.Equal(jobs, PickingJob.Created);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMeshThatChangesDuringItsBuildAllocatesNothing(bool blocked)
    {
        using var rig = Blocked(new BoxGeometry(1, 1, 1, 8, 8, 8));
        Hidden(rig);
        BufferAttribute positions = rig.Page.BlockerGeometry.GetAttribute("position")!;
        // Changed, at rest long enough for a build to start, changed again.
        long Cycle()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            positions.NeedsUpdate = true;
            for (int i = 0; i < 7; i++)
            {
                rig.State.Invalidate();
                rig.Rig.Frame();
            }

            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        for (int i = 0; i < 20; i++) Cycle();
        if (blocked) F3Admission.Heavy.Wait();
        try
        {
            Cycle();
            int jobs = PickingJob.Created;
            for (int i = 0; i < 30; i++) Assert.Equal(0, Cycle());
            Assert.Equal(jobs, PickingJob.Created);
            if (blocked)
            {
                rig.Rig.RunUntilIdle();
                Assert.True(rig.Rig.IsIdle);
            }
        }
        finally
        {
            if (blocked) F3Admission.Heavy.Release();
        }

        // Without another change the last vertices get their tree.
        Assert.True(SpinWait.SpinUntil(() =>
        {
            rig.Rig.RunUntilIdle();
            return rig.State.Overlay!.OcclusionRays!.StateOf(rig.Page.BlockerGeometry) == PickingState.Ready;
        }, TimeSpan.FromSeconds(10)));
        rig.Settle();
        Assert.False(rig.Shows("label-a"));
    }

    [Fact]
    public void ACanvasSleepsWhileABuildHoldsTheSlotItNeeds()
    {
        using var rig = new LabelRig(static p => p.Occlude = true);
        var meshes = new Mesh[PickingCache.Capacity + 1];
        for (int i = 0; i < meshes.Length; i++)
        {
            // Beside the line of sight, so none hides the label and every one is tested.
            meshes[i] = new Mesh(new BoxGeometry(1, 1, 1, 8, 8, 8), new MeshBasicMaterial());
            meshes[i].Position.Set(i < PickingCache.Capacity - 1 ? .6f : 9, 1, 2);
            rig.State.Scene.Add(meshes[i]);
        }

        PickingState Tree(int i) => rig.State.Overlay!.OcclusionRays!.StateOf(meshes[i].Geometry);
        void Until(Func<bool> done) => Assert.True(SpinWait.SpinUntil(() => { rig.Rig.RunUntilIdle(); return done(); }, TimeSpan.FromSeconds(10)));
        const int Last = PickingCache.Capacity - 1, Next = PickingCache.Capacity;
        rig.State.Invalidate();
        Until(() => Enumerable.Range(0, Last).All(i => Tree(i) == PickingState.Ready));
        F3Admission.Heavy.Wait();
        bool held = true;
        try
        {
            meshes[Last].Position.X = .6f;
            rig.State.Invalidate();
            rig.Settle();
            Assert.Equal(PickingState.Building, Tree(Last));
            meshes[Last].Position.X = 9;
            meshes[Next].Position.X = .6f;
            rig.State.Invalidate();
            for (int i = 0; i < 20; i++) rig.Rig.Frame();
            Assert.True(rig.Rig.IsIdle);
            F3Admission.Heavy.Release();
            held = false;
            Until(() => Tree(Next) == PickingState.Ready);
            rig.Settle();
        }
        finally
        {
            if (held) F3Admission.Heavy.Release();
        }
    }

    [Fact]
    public void ATreeBuildAllocatesNothingOnTheCallingThread()
    {
        // 39,366 vertices and 76,800 triangles: the copy is about 1.4 MB.
        var geometry = new BoxGeometry(1, 1, 1, 80, 80, 80);
        using var picker = new Raycaster();
        int jobs = 0;
        for (int i = 0; i < 12; i++)
        {
            // Every other time the last build is still running.
            geometry.GetAttribute("position")!.NeedsUpdate = true;
            Assert.True(SpinWait.SpinUntil(() =>
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                bool started = picker.Prepare(geometry);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                if (i > 3) Assert.Equal(0, bytes);
                return started;
            }, TimeSpan.FromSeconds(10)));
            if (i == 3) jobs = PickingJob.Created;
            if ((i & 1) == 0) Assert.True(SpinWait.SpinUntil(() => picker.StateOf(geometry) == PickingState.Ready, TimeSpan.FromSeconds(10)));
        }

        Assert.Equal(jobs, PickingJob.Created);
    }

    [Fact]
    public void ABuildNobodyNeedsPushesNoOtherTreeOut()
    {
        using PickingCache cache = PickingCache.Create()!;
        static BufferGeometry Large() => new BoxGeometry(1, 1, 1, 8, 8, 8);
        PickingStart Ask(BufferGeometry geometry) => cache.Prepare(geometry, geometry.GetAttribute("position")!, null, wakeWhenFree: true);
        var ready = new BufferGeometry[PickingCache.Capacity - 1];
        for (int i = 0; i < ready.Length; i++)
        {
            BufferGeometry geometry = ready[i] = Large();
            Assert.True(SpinWait.SpinUntil(() => Ask(geometry) == PickingStart.Started, TimeSpan.FromSeconds(10)));
            Assert.True(SpinWait.SpinUntil(() => cache.StateOf(geometry) == PickingState.Ready, TimeSpan.FromSeconds(10)));
        }

        BufferGeometry outdated = Large(), next = Large();
        F3Admission.Heavy.Wait();
        try
        {
            Assert.Equal(PickingStart.Started, Ask(outdated));
            outdated.GetAttribute("position")!.NeedsUpdate = true;
            Assert.Equal(PickingStart.Busy, Ask(next));
            Assert.All(ready, geometry => Assert.Equal(PickingState.Ready, cache.StateOf(geometry)));
        }
        finally
        {
            F3Admission.Heavy.Release();
        }

        Assert.True(SpinWait.SpinUntil(() => Ask(next) == PickingStart.Started, TimeSpan.FromSeconds(10)));
        Assert.All(ready, geometry => Assert.Equal(PickingState.Ready, cache.StateOf(geometry)));
    }

    [Fact]
    public void AnOutdatedPickingTreeIsGivenBackWhenItsBuildEnds()
    {
        using var rig = new LabelRig(static p => { p.ShowBlocker = true; p.BlockerGeometry = new BoxGeometry(1, 1, 1, 8, 8, 8); });
        Raycaster picking = rig.State.Picking;
        // The first tree also creates the cache, which stays.
        var other = new BoxGeometry(1, 1, 1, 8, 8, 8);
        Assert.True(SpinWait.SpinUntil(() => picking.Prepare(other) && picking.StateOf(other) == PickingState.Ready, TimeSpan.FromSeconds(10)));
        long before = F3Admission.Interaction.Used;
        F3Admission.Heavy.Wait();
        try
        {
            Assert.True(picking.Prepare(rig.Page.BlockerGeometry));
            rig.Page.BlockerGeometry.GetAttribute("position")!.NeedsUpdate = true;
            rig.State.Invalidate();
            rig.Settle();
            Assert.True(F3Admission.Interaction.Used > before);
        }
        finally
        {
            F3Admission.Heavy.Release();
        }

        // Only the host's own frames: nobody picks or prepares again.
        Assert.True(SpinWait.SpinUntil(() =>
        {
            rig.Rig.RunUntilIdle();
            return F3Admission.Interaction.Used <= before;
        }, TimeSpan.FromSeconds(5)));
        GC.KeepAlive(other);
    }

    [Fact]
    public void TreesSurviveWhenAnotherLabelTakesOverOcclusion()
    {
        var geometry = new BoxGeometry(1, 1, 1, 8, 8, 8);
        using var rig = Blocked(geometry);
        rig.Set(static p => p.ShowB = true);
        // The new label is hidden from the start, so that says nothing about its tree.
        Raycaster rays = rig.State.Overlay!.OcclusionRays!;
        Assert.True(SpinWait.SpinUntil(() => { rig.Rig.RunUntilIdle(); return rays.StateOf(geometry) == PickingState.Ready; }, TimeSpan.FromSeconds(10)));
        int builds = PickingJob.Builds;
        for (int i = 0; i < 4; i++)
        {
            // Label A registers before label B, so one of the two directions has a moment without any.
            rig.Set(static p => (p.Occlude, p.OccludeB) = (p.OccludeB, p.Occlude));
            Assert.Same(rays, rig.State.Overlay.OcclusionRays);
            Assert.Equal(PickingState.Ready, rays.StateOf(geometry));
        }

        // The same when the label that used it goes away.
        rig.Set(static p => (p.ShowA, p.OccludeB) = (false, true));
        Assert.Same(rays, rig.State.Overlay.OcclusionRays);
        Assert.Equal(builds, PickingJob.Builds);
        rig.Set(static p => p.ShowB = false);
        Assert.Null(rig.State.Overlay.OcclusionRays);
    }
}
