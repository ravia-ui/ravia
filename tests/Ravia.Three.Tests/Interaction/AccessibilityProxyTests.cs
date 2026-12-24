using Ravia.Three.Components;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-4 matrix 6: labeled clickable meshes as buttons for the keyboard and for screen readers.</summary>
public sealed class AccessibilityProxyTests
{
    private static LabelRig Mount(Action<LabelScene>? more = null) => new(p =>
    {
        p.ShowA = false;
        more?.Invoke(p);
    });

    private static void Redraw(LabelRig rig)
    {
        rig.State.Invalidate();
        rig.Settle();
    }

    private static void Tab(LabelRig rig, bool back = false)
    {
        rig.Controller.HandleKeyDown(KeyCode.Tab, back ? KeyModifiers.Shift : KeyModifiers.None);
        rig.Settle();
    }

    [Fact]
    public void TheCanvasGroupHoldsOneButtonOverTheMesh()
    {
        using var rig = Mount();
        AccessibilityNode group = Assert.Single(rig.Tree(AccessibilityRole.Group), static n => n.Label == "Parts viewer");
        Assert.Single(rig.Controller.BuildAccessibilityTree().Nodes.ToArray(), static n => n.Label == "Parts viewer");
        AccessibilityNode pump = rig.Proxy("Pump")!.Value;
        Assert.Equal(group.Index, pump.ParentIndex);
        Assert.Empty(pump.ChildIndices);
        // The near face is 4.5 away and one unit wide: 22.2 px.
        LayoutBox view = rig.View;
        Assert.Equal(view.X + 88.889f, pump.Bounds.X, .01f);
        Assert.Equal(view.Y + 88.889f, pump.Bounds.Y, .01f);
        Assert.Equal(22.222f, pump.Bounds.Width, .01f);
        Assert.Equal(22.222f, pump.Bounds.Height, .01f);
        Assert.True((pump.StableKey & 0x8000_0000) != 0);
    }

    [Fact]
    public void OnlyLabeledClickableMeshesInViewAreExposed()
    {
        using var rig = Mount();
        Assert.NotNull(rig.Proxy("Pump"));
        Mesh pump = rig.Page.Pump!.Object;
        pump.Visible = false;
        Redraw(rig);
        Assert.Null(rig.Proxy("Pump"));
        pump.Visible = true;
        pump.Parent!.Visible = false;
        Redraw(rig);
        Assert.Null(rig.Proxy("Pump"));
        pump.Parent.Visible = true;
        pump.Layers.Set(5);
        Redraw(rig);
        Assert.Null(rig.Proxy("Pump"));
        pump.Layers.Set(0);
        foreach (Vector3 away in new Vector3[] { (30, 0, 0), (0, 0, 9), (0, -30, 0) })
        {
            rig.Set(p => p.PumpPosition = away);
            Assert.Null(rig.Proxy("Pump"));
        }

        rig.Set(static p => p.PumpPosition = default);
        Assert.NotNull(rig.Proxy("Pump"));
        rig.Set(static p => p.PumpLabel = "Compressor");
        Assert.Null(rig.Proxy("Pump"));
        Assert.NotNull(rig.Proxy("Compressor"));
        rig.Set(static p => p.PumpLabel = "");
        Assert.Equal(0, rig.State.Overlay!.ProxyCount);
        Assert.Null(rig.Proxy("Compressor"));
    }

    [Fact]
    public void AMeshAroundTheCameraCoversTheViewInsteadOfDisappearing()
    {
        using var rig = Mount(static p => p.PumpPosition = new(0, 0, 4.8f));
        LayoutBox bounds = rig.Proxy("Pump")!.Value.Bounds;
        Assert.Equal(200, bounds.Width, .01f);
        Assert.Equal(200, bounds.Height, .01f);
    }

    [Fact]
    public void OrbitMovesTheBoundsButKeepsTheKey()
    {
        using var rig = Mount();
        AccessibilityNode before = rig.Proxy("Pump")!.Value;
        rig.State.Camera.Position.X = 1;
        Redraw(rig);
        AccessibilityNode after = rig.Proxy("Pump")!.Value;
        Assert.NotEqual(before.Bounds.X, after.Bounds.X);
        Assert.Equal((before.ComponentId, before.StableKey), (after.ComponentId, after.StableKey));
    }

    [Fact]
    public void TabReachesTheMeshAndDrawsARingAndEnterAndSpaceClickIt()
    {
        using var rig = Mount();
        AccessibilityNode pump = rig.Proxy("Pump")!.Value;
        int nodes = (int)rig.Arena.NodeCount;
        Tab(rig);
        Assert.Equal((pump.ComponentId, pump.StableKey), rig.Focus);
        // The ring is one box without input flags, over the mesh, painted after the view.
        Assert.Equal(nodes + 1, (int)rig.Arena.NodeCount);
        int view = Enumerable.Range(0, nodes).Single(i => rig.Arena.ActiveNodes[i].Kind == ElementKind.GpuViewport);
        Assert.Contains(Enumerable.Range(view + 1, nodes - view), i =>
            rig.Arena.ActiveNodes[i].InteractionFlags == InteractionFlags.None &&
            MathF.Abs(rig.Arena.ActiveLayoutBoxes[i].X - pump.Bounds.X) < 3 &&
            MathF.Abs(rig.Arena.ActiveLayoutBoxes[i].Width - pump.Bounds.Width) < 6);

        rig.Controller.HandleKeyDown(KeyCode.Enter);
        rig.Controller.HandleKeyDown(KeyCode.Space);
        Assert.True(rig.Controller.PerformAccessibilityPress(pump.ComponentId, pump.StableKey, pump.EventSlotId));
        // Each press reaches the mesh, then the outer group past the inner one without a handler.
        Assert.Equal(6, rig.Page.Clicks.Count);
        Mesh mesh = rig.Page.Pump!.Object;
        for (int i = 0; i < 6; i++)
        {
            ThreePointerEvent e = rig.Page.Clicks[i];
            Assert.True(e.IsKeyboard);
            Assert.Equal(0, e.PointerId);
            Assert.False(e.HasIntersection);
            Assert.Same(mesh, e.Object);
            Assert.Same(i % 2 == 0 ? mesh : mesh.Parent!.Parent, e.EventObject);
            Assert.Equal(default, e.Face);
            Assert.Null(e.Uv);
        }

        Tab(rig);
        Assert.NotEqual(pump.ComponentId, rig.Focus.Component);
        Assert.NotEqual(0u, rig.Focus.Component);
        rig.Controller.HandleKeyDown(KeyCode.Enter);
        Assert.Equal(1, rig.Page.After);
        Assert.Equal(6, rig.Page.Clicks.Count);
        Tab(rig, back: true);
        Assert.Equal((pump.ComponentId, pump.StableKey), rig.Focus);
    }

    [Fact]
    public void AFocusTrapKeepsTabAwayFromTheMeshes()
    {
        using var rig = Mount();
        AccessibilityNode pump = rig.Proxy("Pump")!.Value;
        Tab(rig);
        Assert.Equal((pump.ComponentId, pump.StableKey), rig.Focus);
        rig.Set(static p => p.ShowTrap = true);
        for (int i = 0; i < 6; i++)
        {
            Tab(rig, back: i > 2);
            Assert.NotEqual(0u, rig.Focus.Component);
            Assert.NotEqual(pump.ComponentId, rig.Focus.Component);
        }

        rig.Set(static p => p.ShowTrap = false);
        bool reached = false;
        for (int i = 0; i < 3 && !reached; i++)
        {
            Tab(rig);
            reached = rig.Focus == (pump.ComponentId, pump.StableKey);
        }

        Assert.True(reached);
    }

    [Fact]
    public void ALabelWithoutAClickHandlerIsNotAButton()
    {
        using var rig = Mount(static p => p.Clickable = false);
        Assert.Null(rig.Proxy("Pump"));
        Assert.Null(rig.State.Overlay);
        rig.Set(static p => p.Clickable = true);
        Assert.NotNull(rig.Proxy("Pump"));
        rig.Set(static p => p.Clickable = false);
        Assert.Null(rig.Proxy("Pump"));
    }

    [Fact]
    public void StopPropagationEndsAKeyboardClick()
    {
        using var rig = Mount(static p => p.StopAtPump = true);
        Tab(rig);
        rig.Controller.HandleKeyDown(KeyCode.Enter);
        Assert.Same(rig.Page.Pump!.Object, Assert.Single(rig.Page.Clicks).EventObject);
    }

    [Fact]
    public void KeyboardClickCannotCaptureThePointerOrDisturbAHeldPress()
    {
        using var r = new PointerRig();
        var trace = new List<string>();
        r.Add(r.Cube, default(PointerHandlers) with
        {
            Click = new(trace, static (o, e) =>
            {
                ((List<string>)o).Add(e.IsKeyboard ? "key" : "mouse");
                if (e.IsKeyboard) e.SetPointerCapture();
            }),
            PointerMove = new(trace, static (o, e) => ((List<string>)o).Add(e.HasIntersection ? "move" : "captured"))
        });
        r.Send(ViewAction.Down);
        Assert.True(r.Dispatcher.DispatchKeyboardClick(r.Cube, KeyModifiers.None));
        r.Send(ViewAction.Move, 99);
        r.Send(ViewAction.Move, 50);
        Assert.Equal(new[] { "key", "move" }, trace);
        r.Dispatcher.Dispose();
        Assert.False(r.Dispatcher.DispatchKeyboardClick(r.Cube, KeyModifiers.None));
    }

    [Fact]
    public void AThrowingKeyboardHandlerLeavesTheDispatcherUsable()
    {
        using var r = new PointerRig();
        var box = new int[1];
        r.Add(r.Cube, default(PointerHandlers) with
        {
            Click = new(box, static (o, _) =>
            {
                if (((int[])o)[0]++ == 0) throw new InvalidOperationException("handler");
            })
        });
        Assert.Throws<InvalidOperationException>(() => r.Dispatcher.DispatchKeyboardClick(r.Cube, KeyModifiers.None));
        Assert.True(r.Dispatcher.DispatchKeyboardClick(r.Cube, KeyModifiers.None));
        Assert.Equal(2, box[0]);
    }

    [Fact]
    public void RemovingTheFocusedMeshParksFocusOnTheViewUntilTab()
    {
        using var rig = Mount();
        AccessibilityNode pump = rig.Proxy("Pump")!.Value;
        Tab(rig);
        Assert.Equal((pump.ComponentId, pump.StableKey), rig.Focus);
        rig.Set(static p => p.ShowPump = false);
        Assert.Null(rig.Proxy("Pump"));
        Assert.Equal((pump.ComponentId, pump.StableKey), rig.Focus);
        AccessibilityNode anchor = Assert.Single(rig.Controller.BuildAccessibilityTree().Nodes.ToArray(), n => n.StableKey == pump.StableKey && n.ComponentId == pump.ComponentId);
        Assert.Equal((AccessibilityRole.Group, "Parts viewer"), (anchor.Role, anchor.Label));
        Assert.Equal(200, anchor.Bounds.Width);
        Assert.Equal(1, FullRings(rig));
        rig.Controller.HandleKeyDown(KeyCode.Enter);
        rig.Controller.HandleKeyDown(KeyCode.Space);
        Assert.False(rig.Controller.PerformAccessibilityPress(pump.ComponentId, pump.StableKey, 1));
        Assert.Empty(rig.Page.Clicks);
        // A new mesh gets a new key; the parked one is never recycled.
        rig.Set(static p => p.ShowPump = true);
        Assert.NotEqual(pump.StableKey, rig.Proxy("Pump")!.Value.StableKey);
        rig.Set(static p => p.ShowPump = false);
        Tab(rig);
        Assert.Equal(0, FullRings(rig));
        Assert.NotEqual(pump.ComponentId, rig.Focus.Component);
        Assert.DoesNotContain(rig.Controller.BuildAccessibilityTree().Nodes.ToArray(), n => n.StableKey == pump.StableKey && n.ComponentId == pump.ComponentId);
    }

    /// <summary>Bordered boxes over the whole view, after it in paint order.</summary>
    private static int FullRings(LabelRig rig)
    {
        int rings = 0;
        bool after = false;
        for (int i = 0; i < rig.Arena.NodeCount; i++)
        {
            ref readonly ElementNode node = ref rig.Arena.ActiveNodes[i];
            after |= node.Kind == ElementKind.GpuViewport;
            LayoutBox box = rig.Arena.ActiveLayoutBoxes[i];
            if (after && node.Style.BorderWidth == 2 && box.Width == 200 && box.Height == 200) rings++;
        }

        return rings;
    }

    [Fact]
    public void RemovingTheCanvasClearsFocus()
    {
        using var rig = Mount();
        Tab(rig);
        Assert.NotEqual(0u, rig.Focus.Component);
        rig.Set(static p => p.ShowCanvas = false);
        Assert.Equal((0u, 0u), rig.Focus);
    }

    [Fact]
    public void OverflowIsCappedAtTheLimit()
    {
        var page = new ManyLabels { Meshes = OverlayRegistry.ProxyLimit + 4 };
        using var rig = new Components.CanvasTestRig<ManyLabels>(page, 200, 200) { UnmountOnDispose = true };
        rig.RunUntilIdle();
        var overlay = page.Canvas!.State!.Overlay!;
        Assert.Equal(OverlayRegistry.ProxyLimit, overlay.ProxyCount);
        Assert.True(overlay.Overflowed);
        Assert.True(rig.IsIdle);
    }
}
