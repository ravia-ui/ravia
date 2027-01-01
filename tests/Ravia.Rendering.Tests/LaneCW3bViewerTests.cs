using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneCW3bViewerTests;

namespace Ravia.Rendering.Tests;

/// <summary>Lane C3b (M8a.2b) Pass 2: MF4 <see cref="InteractiveViewer"/> (GPU-only pan/zoom, clamped inertia, arbitration, tap latency) + math.</summary>
public sealed class LaneCW3bViewerTests
{
    // ───────────────────────────── MF4 ─────────────────────────────
    [Fact]
    public async Task InteractiveViewer_GpuOnly_ClampedInertia_PinchToPan()
    {
        var scene = new ViewerScene { Constrained = false, ContentW = 800f, ContentH = 600f };
        using RaviaTestHost<ViewerScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 800f });
        _ = host.PumpAndSettle();
        InteractiveViewer viewer = scene.ViewerRef!;
        UiElementRef vp = (await host.FindByKeyAsync("viewer"))!;
        Assert.Equal(VpW, vp.Bounds.Width, 1);
        Assert.Equal(ViewerTransform.Identity, viewer.Transform);

        // Pinch ×3 about a focal point: the content point under the focal stays put (≤ 0.5 pt).
        ulong solvesBefore = host.GetFrameMetrics().LayoutSolveCount;
        float fx = vp.Bounds.X + 200f;
        float fy = vp.Bounds.Y + 150f;
        await host.PinchAsync(new UiPoint(fx, fy), 3f);
        _ = host.PumpAndSettle();
        ViewerTransform t = viewer.Transform;
        Assert.Equal(3f, t.Scale, 2);
        Assert.InRange(MathF.Abs(t.TranslateX + (t.Scale * 200f) - 200f), 0f, 0.5f);
        Assert.InRange(MathF.Abs(t.TranslateY + (t.Scale * 150f) - 150f), 0f, 0.5f);
        await host.PinchAsync(new UiPoint(fx, fy), 3f);
        _ = host.PumpAndSettle();
        Assert.Equal(4f, viewer.Transform.Scale, 3);
        Assert.Equal(solvesBefore, host.GetFrameMetrics().LayoutSolveCount);

        // Same viewer, reset; a high-velocity fling: every sampled inertia frame stays inside the bounds (no overshoot).
        scene.Controller.Reset(animated: false);
        _ = host.PumpAndSettle();
        Assert.Equal(ViewerTransform.Identity, viewer.Transform);
        Assert.True(viewer.CanPan);
        float sx = vp.Bounds.X + 300f;
        float sy = vp.Bounds.Y + 150f;
        Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, sx, sy);
        for (int i = 1; i <= 4; i++)
        {
            Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, sx - (i * 40f), sy - (i * 10f));
        }

        Assert.True(viewer.IsInteracting);
        solvesBefore = host.GetFrameMetrics().LayoutSolveCount;
        Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, sx - 160f, sy - 40f);
        Assert.True(viewer.IsAnimating);
        float minX = VpW - 800f;
        float minY = VpH - 600f;
        int frames = 0;
        while (viewer.IsAnimating && frames < 240)
        {
            _ = host.AdvanceTime(1f / 60f);
            ViewerTransform f = viewer.Transform;
            Assert.InRange(f.TranslateX, minX - 0.01f, 0.01f);
            Assert.InRange(f.TranslateY, minY - 0.01f, 0.01f);
            frames++;
        }

        Assert.False(viewer.IsAnimating);
        Assert.Equal(minX, viewer.Transform.TranslateX, 1);
        Assert.Equal(solvesBefore, host.GetFrameMetrics().LayoutSolveCount);
        Assert.Equal(0, host.ComponentHost.Animations.ActiveCount);

        // Double-tap on the background toggles 1 ↔ DoubleTapScale (2).
        scene.Controller.Reset(animated: false);
        _ = host.PumpAndSettle();
        await host.DoubleTapAsync(UiTarget.At(vp.Bounds.X + 320f, vp.Bounds.Y + 240f));
        _ = host.PumpAndSettle();
        Assert.Equal(2f, viewer.Transform.Scale, 2);
        await host.DoubleTapAsync(UiTarget.At(vp.Bounds.X + 320f, vp.Bounds.Y + 240f));
        _ = host.PumpAndSettle();
        Assert.Equal(1f, viewer.Transform.Scale, 2);

        // Ctrl+wheel zooms about the pointer.
        await host.SendWheelAsync(vp.Bounds.X + 100f, vp.Bounds.Y + 100f, 0f, 200f, KeyModifiers.Control);
        _ = host.PumpAndSettle();
        Assert.True(viewer.Transform.Scale > 1.3f);
        Assert.True(scene.InteractionEnds > 0);
    }

    [Fact]
    public async Task InteractiveViewer_Arbitration_ParentScroll_PlainWheelBubbles_PinchedViewerPans()
    {
        var scene = new ViewerScene { Constrained = true, InScroll = true };
        using RaviaTestHost<ViewerScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 700f });
        _ = host.PumpAndSettle();
        InteractiveViewer viewer = scene.ViewerRef!;
        UiElementRef vp = (await host.FindByKeyAsync("viewer"))!;
        float cx = vp.Bounds.X + (vp.Bounds.Width * 0.5f);
        float cy = vp.Bounds.Y + (vp.Bounds.Height * 0.5f);
        Assert.False(viewer.CanPan);

        // Content fits: a plain wheel bubbles to the parent ScrollView (viewer unchanged).
        await host.SendWheelAsync(cx, cy, 0f, -120f);
        _ = host.PumpAndSettle();
        Assert.True(scene.OuterScrollY() > 1f);
        Assert.Equal(ViewerTransform.Identity, viewer.Transform);
        scene.ScrollOuterTo(0f);
        _ = host.PumpAndSettle();

        // Touch: an unzoomed viewer yields the vertical drag to the parent ScrollView (non-eager Pan).
        await host.SetViewportAsync(600f, 700f, modality: InputModality.Touch);
        _ = host.PumpAndSettle();
        vp = (await host.FindByKeyAsync("viewer"))!;
        cx = vp.Bounds.X + (vp.Bounds.Width * 0.5f);
        cy = vp.Bounds.Y + (vp.Bounds.Height * 0.5f);
        await host.DragAsync(new UiPoint(cx, cy + 60f), new UiPoint(cx, cy - 40f));
        _ = host.PumpAndSettle();
        Assert.True(scene.OuterScrollY() > 1f);
        Assert.Equal(1f, viewer.Transform.Scale, 3);
        scene.ScrollOuterTo(0f);
        _ = host.PumpAndSettle();
        vp = (await host.FindByKeyAsync("viewer"))!;
        cx = vp.Bounds.X + (vp.Bounds.Width * 0.5f);
        cy = vp.Bounds.Y + (vp.Bounds.Height * 0.5f);

        // Pinch to zoom, then a one-finger drag pans the viewer (sticky PanEager) and the parent stays put.
        await host.PinchAsync(new UiPoint(cx, cy), 2.5f);
        _ = host.PumpAndSettle();
        Assert.True(viewer.Transform.Scale > 2f);
        Assert.True(viewer.CanPan);
        float tyBefore = viewer.Transform.TranslateY;
        float outerBefore = scene.OuterScrollY();
        await host.DragAsync(new UiPoint(cx, cy - 40f), new UiPoint(cx, cy + 40f));
        _ = host.PumpAndSettle();
        Assert.True(MathF.Abs(viewer.Transform.TranslateY - tyBefore) > 20f, $"viewer should pan (ty {tyBefore} → {viewer.Transform.TranslateY})");
        Assert.Equal(outerBefore, scene.OuterScrollY(), 1);
    }

    [Fact]
    public async Task InteractiveViewer_ChildTapNotDelayed()
    {
        var scene = new ViewerScene { Constrained = true };
        using RaviaTestHost<ViewerScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();
        InteractiveViewer viewer = scene.ViewerRef!;
        scene.Controller.ZoomTo(2f, 0f, 0f, animated: false);
        _ = host.PumpAndSettle();
        Assert.Equal(2f, viewer.Transform.Scale, 3);
        Assert.Equal(0, scene.Controller.PendingCommandCount);

        // Child box at content (100, 100) 60×44 ⇒ drawn at viewport (200, 200) 120×88 under scale 2.
        UiElementRef vp = (await host.FindByKeyAsync("viewer"))!;
        float bx = vp.Bounds.X + 200f + 60f;
        float by = vp.Bounds.Y + 200f + 44f;
        Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, bx, by);
        Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, bx, by);
        Assert.Equal(1, scene.Clicks); // Fired on the same pointer-up (no double-tap deferral).

        // A double-tap on the child button clicks twice and never zooms the viewer.
        Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, bx, by);
        Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, bx, by);
        Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, bx, by);
        Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, bx, by);
        _ = host.PumpAndSettle();
        Assert.Equal(3, scene.Clicks);
        Assert.Equal(2f, viewer.Transform.Scale, 3);

        // The background still double-taps (2 ⇒ reset to 1).
        await host.DoubleTapAsync(UiTarget.At(vp.Bounds.X + 30f, vp.Bounds.Y + 30f));
        _ = host.PumpAndSettle();
        Assert.Equal(1f, viewer.Transform.Scale, 2);
    }

    [Fact]
    public async Task InteractiveViewer_NaturalContent_FirstFrameIdentity_ThenClampedAfterSettle_AndKeys()
    {
        var scene = new ViewerScene { Constrained = false, ContentW = 0f, ContentH = 0f, NaturalChild = true };
        using RaviaTestHost<ViewerScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 600f });
        _ = host.Pump();
        InteractiveViewer viewer = scene.ViewerRef!;
        Assert.Equal(ViewerTransform.Identity, viewer.Transform);
        _ = host.PumpAndSettle();
        Assert.True(viewer.CanPan); // Measured 900×700 natural content now overflows the 400×300 viewport.
        Assert.Equal(ViewerTransform.Identity, viewer.Transform);

        // Keyboard: focus, '=' zooms ×1.25, arrows pan 40, '0' resets.
        UiElementRef vp = (await host.FindByKeyAsync("viewer"))!;
        await host.TapAsync(UiTarget.At(vp.Bounds.X + 10f, vp.Bounds.Y + 290f));
        await host.SendKeyAsync(KeyCode.Equal);
        _ = host.PumpAndSettle();
        Assert.Equal(1.25f, viewer.Transform.Scale, 3);
        float tx = viewer.Transform.TranslateX;
        await host.SendKeyAsync(KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.Equal(tx - 40f, viewer.Transform.TranslateX, 1);
        await host.SendKeyAsync(KeyCode.Digit0);
        _ = host.PumpAndSettle();
        Assert.Equal(ViewerTransform.Identity, viewer.Transform);
        Assert.Equal(0, host.ComponentHost.Animations.ActiveCount);

        // Plain wheel pans while the content overflows (clamped at the origin bound).
        await host.SendWheelAsync(vp.Bounds.X + 100f, vp.Bounds.Y + 100f, 0f, -60f);
        _ = host.PumpAndSettle();
        Assert.Equal(-60f, viewer.Transform.TranslateY, 1);
        await host.SendWheelAsync(vp.Bounds.X + 100f, vp.Bounds.Y + 100f, 0f, 500f);
        _ = host.PumpAndSettle();
        Assert.Equal(0f, viewer.Transform.TranslateY, 1);
    }
}
