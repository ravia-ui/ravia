using Ravia.Host;
using Ravia.Three.Components;
using Ravia.Three.Tests.Components;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

/// <summary>Mounts <see cref="LabelScene"/> on a 200 x 200 viewport (plus a button below it) and reads what was laid out.</summary>
internal sealed class LabelRig : IDisposable
{
    internal const int Size = 200;
    internal readonly LabelScene Page = new();
    internal readonly CanvasTestRig<LabelScene> Rig;

    internal LabelRig(Action<LabelScene>? setup = null)
    {
        LabelBody.ResetCounters();
        setup?.Invoke(Page);
        Rig = new CanvasTestRig<LabelScene>(Page, Size, Size + 40) { UnmountOnDispose = true };
        Rig.RunUntilIdle();
    }

    internal ThreeState State => Page.Canvas!.State!;

    internal FrameLoopController Controller => Rig.Controller;

    internal FrameArena Arena => Rig.Harness.Arena;

    /// <summary>The viewport's box; labels and proxies are placed relative to it.</summary>
    internal LayoutBox View
    {
        get
        {
            for (int i = 0; i < Arena.NodeCount; i++)
                if (Arena.ActiveNodes[i].Kind == ElementKind.GpuViewport) return Arena.ActiveLayoutBoxes[i];
            throw new InvalidOperationException("No viewport.");
        }
    }

    internal void Set(Action<LabelScene> change)
    {
        Page.Set(change);
        Settle();
    }

    /// <summary>A pick tree is built on another thread and wakes the canvas once when it is done, perhaps right after the last step.</summary>
    internal void Settle()
    {
        for (int i = 0; i < 3; i++)
        {
            Rig.RunUntilIdle();
            if (Rig.IsIdle) return;
        }

        Assert.Fail("The canvas did not become idle.");
    }

    internal int Node(string testId)
    {
        var metadata = Rig.Harness.Scene.Host.AccessibilityMetadata;
        for (int i = 0; i < Arena.NodeCount; i++)
            if (metadata.TryGetTestIdForNode((uint)i, out string? id) && id == testId) return i;
        return -1;
    }

    /// <summary>Where a label is drawn, relative to the viewport, and whether it is visible at all.</summary>
    internal (float X, float Y, float W, float H, float Scale, bool Visible) Label(string testId)
    {
        int node = Node(testId);
        if (node < 0) return default;
        LayoutBox box = Arena.ActiveLayoutBoxes[node];
        LayoutBox view = View;
        Assert.True(Arena.TryGetActiveVisualEffect((uint)node, out VisualEffect fx, out _));
        return (box.X + fx.TranslateX - view.X, box.Y + fx.TranslateY - view.Y, box.Width, box.Height, fx.ScaleX, fx.Opacity > 0);
    }

    internal bool Shows(string testId) => Label(testId).Visible;

    internal List<AccessibilityNode> Tree(AccessibilityRole role) => [.. Controller.BuildAccessibilityTree().Nodes.ToArray().Where(n => n.Role == role)];

    internal AccessibilityNode? Proxy(string label) =>
        Tree(AccessibilityRole.Button).Where(n => n.Label == label).Select(n => (AccessibilityNode?)n).SingleOrDefault();

    internal void Mouse(PointerEventKind kind, float x, float y)
    {
        LayoutBox view = View;
        Controller.HandlePointerEvent(new PointerInputEvent(kind, view.X + x, view.Y + y, PointerButton.Primary));
    }

    internal void Click(float x, float y)
    {
        Mouse(PointerEventKind.Down, x, y);
        Mouse(PointerEventKind.Up, x, y);
    }

    internal (uint Component, uint Key) Focus
    {
        get
        {
            Controller.GetFocusedTarget(out uint component, out uint key);
            return (component, key);
        }
    }

    public void Dispose() => Rig.Dispose();
}
