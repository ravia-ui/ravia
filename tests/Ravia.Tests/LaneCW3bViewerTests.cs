using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>Lane C3b (M8a.2b) Pass 2: MF4 <see cref="InteractiveViewer"/> (GPU-only pan/zoom, clamped inertia, arbitration, tap latency) + math.</summary>
public sealed class LaneCW3bViewerTests
{
    private const float VpW = 400f;
    private const float VpH = 300f;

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
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, sx, sy);
        for (int i = 1; i <= 4; i++)
        {
            LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, sx - (i * 40f), sy - (i * 10f));
        }

        Assert.True(viewer.IsInteracting);
        solvesBefore = host.GetFrameMetrics().LayoutSolveCount;
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, sx - 160f, sy - 40f);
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
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, bx, by);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, bx, by);
        Assert.Equal(1, scene.Clicks); // Fired on the same pointer-up (no double-tap deferral).

        // A double-tap on the child button clicks twice and never zooms the viewer.
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, bx, by);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, bx, by);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, bx, by);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, bx, by);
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

    /// <summary>Viewer scene: a 400×300 viewer (optionally inside a vertical ScrollView) with a clickable child box.</summary>
    internal sealed class ViewerScene : RaviaComponent
    {
        public const uint OuterScrollKey = 0x5653_4F53u;
        private const uint ButtonKey = 0x5653_4254u;

        private static readonly RenderFragmentDelegate s_content = static (o, ref b, id, _) => ((ViewerScene)o).RenderContent(ref b, id);
        private static readonly RaviaCallbackDelegate<ViewerTransform> s_onEnd = static (o, _) => ((ViewerScene)o).InteractionEnds++;

        public InteractiveViewerController Controller { get; } = new();
        public bool Constrained { get; set; } = true;
        public float ContentW { get; set; }
        public float ContentH { get; set; }
        public bool NaturalChild { get; set; }
        public bool InScroll { get; set; }
        public float ViewerWidth { get; set; } = VpW;
        public int Clicks { get; private set; }
        public int InteractionEnds { get; private set; }
        public InteractiveViewer? ViewerRef { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public float OuterScrollY() =>
            TryGetScrollMetrics(OuterScrollKey, out _, out float oy, out _, out _, out _, out _) ? oy : 0f;

        public void ScrollOuterTo(float y) => SetScrollOffset(OuterScrollKey, 0f, y);

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                Clicks++;
            }
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            if (InScroll)
            {
                _ = b.OpenScrollView(in root, ScrollDirection.Vertical, showScrollbar: false, selfId.Value, OuterScrollKey, InteractionFlags.Scrollable);
                _ = b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(120f), FlexShrink = 0f });
            }
            else
            {
                _ = b.OpenBox(in root);
            }

            if (!b.TryGetChild(selfId, 1u, 1u, out InteractiveViewer? viewer, out ComponentId id))
            {
                viewer = new InteractiveViewer();
                id = b.MountChild(selfId, 1u, 1u, viewer);
            }

            ViewerRef = viewer;
            viewer.Constrained = Constrained;
            viewer.ContentWidth = ContentW;
            viewer.ContentHeight = ContentH;
            viewer.Controller = Controller;
            viewer.OnInteractionEnd = new RaviaCallback<ViewerTransform>(this, s_onEnd);
            viewer.TestId = "viewer";
            viewer.AriaLabel = "Floor plan";
            Style size = Style.Default with
            {
                Width = Dimension.Px(ViewerWidth),
                Height = Dimension.Px(VpH),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            viewer.Style = new StyleOverride(in size, StyleOverrideMask.Width | StyleOverrideMask.Height | StyleOverrideMask.Background);
            viewer.ChildContent = new RenderFragment(this, selfId, s_content);
            b.RenderChild(viewer, id, paramsChanged: true);

            if (InScroll)
            {
                _ = b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(900f), FlexShrink = 0f });
                b.CloseScrollView();
            }
            else
            {
                b.CloseBox();
            }
        }

        private void RenderContent(scoped ref FrameBuilder b, ComponentId ownerId)
        {
            Style plan = Style.Default with
            {
                Width = NaturalChild ? Dimension.Px(900f) : Dimension.Percent(100f),
                Height = NaturalChild ? Dimension.Px(700f) : Dimension.Percent(100f),
                Position = PositionMode.Relative,
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            };
            _ = b.OpenBox(in plan);
            Style button = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(100f, float.NaN, float.NaN, 100f),
                Width = Dimension.Px(60f),
                Height = Dimension.Px(44f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
                Flags = StyleFlags.RoleButton,
            };
            _ = b.Box(in button, ownerId.Value, ButtonKey, InteractionFlags.Clickable | InteractionFlags.Focusable, 1);
            b.CloseBox();
        }
    }
}
