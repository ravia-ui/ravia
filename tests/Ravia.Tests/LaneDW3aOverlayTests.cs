using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

/// <summary>Lane D Wave 3a — Must-Fail #1 (OverlayInputRouter) and #2 (frame math + occlusion).</summary>
public sealed class LaneDW3aOverlayTests
{
    private static OverlayInputSnapshot WebAt(float x, float y, float w, float h)
    {
        var snap = default(OverlayInputSnapshot);
        Assert.True(snap.TryAddOverlay(new OverlayRect(x, y, w, h), blockerMask: 0, occluded: false));
        return snap;
    }

    // ---- Must-Fail #1: OverlayInputRouter ------------------------------------------------------------------------

    [Fact]
    public void Router_A_BlockerOverWeb_RoutesRavia_OccludedNeverWeb_AndBlockerAppearanceRefocusesOnce()
    {
        var snap = default(OverlayInputSnapshot);
        Assert.True(snap.TryAddBlocker(new OverlayRect(50, 50, 40, 40)));
        Assert.True(snap.TryAddOverlay(new OverlayRect(0, 0, 200, 200), blockerMask: 1, occluded: false));
        snap.RelevantBlockerMask = 1;
        var state = default(OverlayRouterState);

        OverlayRoute inBlocker = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Down, 60, 60, 1));
        Assert.Equal(OverlayTarget.Ravia, inBlocker.Target);
        _ = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Up, 60, 60, 0));

        OverlayRoute outsideBlocker = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Down, 10, 10, 1));
        Assert.Equal(OverlayTarget.Web, outsideBlocker.Target);
        _ = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Up, 10, 10, 0));

        var occluded = default(OverlayInputSnapshot);
        Assert.True(occluded.TryAddOverlay(new OverlayRect(0, 0, 200, 200), 0, occluded: true));
        var s2 = default(OverlayRouterState);
        foreach (OverlayInputKind kind in new[] { OverlayInputKind.Move, OverlayInputKind.Down, OverlayInputKind.Scroll, OverlayInputKind.Up })
        {
            Assert.Equal(OverlayTarget.Ravia, OverlayInputRouter.Decide(ref s2, in occluded, new OverlayInputEvent(kind, 10, 10, 0)).Target);
        }

        // Web owns key focus; a relevant blocker appears → exactly one FocusRaviaView, then keys go to Ravia.
        var focusState = default(OverlayRouterState);
        OverlayInputSnapshot plain = WebAt(0, 0, 200, 200);
        _ = OverlayInputRouter.Decide(ref focusState, in plain, new OverlayInputEvent(OverlayInputKind.Down, 10, 10, 1));
        Assert.True(focusState.WebHasKeyFocus);
        Assert.Equal(OverlayFocusAction.FocusRaviaView, OverlayInputRouter.OnSnapshotChanged(ref focusState, in snap));
        Assert.Equal(OverlayFocusAction.None, OverlayInputRouter.OnSnapshotChanged(ref focusState, in snap));
        OverlayRoute key = OverlayInputRouter.Decide(ref focusState, in snap, new OverlayInputEvent(OverlayInputKind.Key, firstResponderInOverlay: true));
        Assert.Equal(OverlayKeyRoute.Ravia, key.KeyRoute);
    }

    [Fact]
    public void Router_B_RaviaDragAcrossWeb_StaysRaviaUntilAllButtonsUp()
    {
        OverlayInputSnapshot snap = WebAt(100, 0, 100, 100);
        var state = default(OverlayRouterState);
        OverlayRoute down = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Down, 10, 10, 1));
        Assert.Equal(OverlayTarget.Ravia, down.Target);
        Assert.Equal(OverlayFocusAction.FocusRaviaView, down.FocusAction);
        for (float x = 20; x < 190; x += 20)
        {
            OverlayRoute drag = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Drag, x, 10, 1));
            Assert.Equal(OverlayTarget.Ravia, drag.Target);
            Assert.False(drag.EmitRaviaLeave);
        }

        Assert.Equal(OverlayTarget.Ravia, OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Down, 150, 10, 3)).Target);
        Assert.Equal(OverlayTarget.Ravia, OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Up, 150, 10, 2)).Target);
        OverlayRoute up = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Up, 150, 10, 0));
        Assert.Equal(OverlayTarget.Ravia, up.Target);
        Assert.Equal(OverlayCapture.None, state.Capture);
        Assert.Equal(OverlayTarget.Web, OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Move, 150, 10)).Target);
    }

    [Fact]
    public void Router_C_WebDragOutside_StaysWebWithoutFocusSteal()
    {
        OverlayInputSnapshot snap = WebAt(100, 0, 100, 100);
        var state = default(OverlayRouterState);
        OverlayRoute down = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Down, 150, 50, 1));
        Assert.Equal(OverlayTarget.Web, down.Target);
        Assert.True((down.FocusAction & OverlayFocusAction.FocusWeb) != 0);
        for (float x = 140; x > 0; x -= 20)
        {
            OverlayRoute drag = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Drag, x, 50, 1));
            Assert.Equal(OverlayTarget.Web, drag.Target);
            Assert.Equal(OverlayFocusAction.None, drag.FocusAction);
        }

        OverlayRoute up = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Up, 5, 50, 0));
        Assert.Equal(OverlayTarget.Web, up.Target);
        Assert.Equal(OverlayFocusAction.None, up.FocusAction);
        Assert.Equal(OverlayTarget.Ravia, up.CursorOwner);
    }

    [Fact]
    public void Router_D_HoverEmitsSingleLeave_AndCursorOwnership()
    {
        OverlayInputSnapshot snap = WebAt(100, 0, 100, 100);
        var state = default(OverlayRouterState);
        Assert.Equal(OverlayTarget.Ravia, OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Move, 50, 50)).CursorOwner);
        OverlayRoute enter = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Move, 120, 50));
        Assert.True(enter.EmitRaviaLeave);
        Assert.Equal(OverlayTarget.Web, enter.CursorOwner);
        for (int i = 0; i < 5; i++)
        {
            OverlayRoute inside = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Move, 130 + i, 50));
            Assert.False(inside.EmitRaviaLeave);
            Assert.Equal(OverlayTarget.Web, inside.CursorOwner);
        }

        OverlayRoute exit = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Move, 50, 50));
        Assert.Equal(OverlayTarget.Ravia, exit.CursorOwner);
        Assert.False(exit.EmitRaviaLeave);
        Assert.Equal(OverlayTarget.Web, OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Scroll, 150, 50)).Target);
        Assert.Equal(OverlayCapture.None, state.Capture);
    }

    [Fact]
    public void Router_E_WebDownBlursRaviaText_EditShortcutsAndQuitRoutes()
    {
        OverlayInputSnapshot snap = WebAt(0, 0, 100, 100);
        var state = default(OverlayRouterState);
        OverlayRoute down = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Down, 10, 10, 1, raviaTextFocused: true));
        Assert.Equal(OverlayFocusAction.FocusWeb | OverlayFocusAction.BlurRaviaText, down.FocusAction);
        _ = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Up, 10, 10, 0));

        Assert.Equal(OverlayKeyRoute.WebEditAction, OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Key, firstResponderInOverlay: true, isCmdEditShortcut: true)).KeyRoute);
        Assert.Equal(OverlayKeyRoute.Quit, OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Key, firstResponderInOverlay: true, isQuit: true)).KeyRoute);
        Assert.Equal(OverlayKeyRoute.WebSendEvent, OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Key, firstResponderInOverlay: true)).KeyRoute);
        Assert.Equal(OverlayKeyRoute.WebSendEvent, OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.FlagsChanged, firstResponderInOverlay: true)).KeyRoute);
        Assert.Equal(OverlayKeyRoute.Ravia, OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Key, firstResponderInOverlay: false)).KeyRoute);

        // Overlay removed while web had focus → one refocus.
        _ = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Key, firstResponderInOverlay: true));
        var empty = default(OverlayInputSnapshot);
        Assert.Equal(OverlayFocusAction.FocusRaviaView, OverlayInputRouter.OnSnapshotChanged(ref state, in empty));
    }

    [Fact]
    public void Router_SnapshotBuffers_AreBounded()
    {
        var snap = default(OverlayInputSnapshot);
        for (int i = 0; i < 8; i++)
        {
            Assert.True(snap.TryAddOverlay(new OverlayRect(i * 10, 0, 5, 5), 0, false));
        }

        Assert.False(snap.TryAddOverlay(new OverlayRect(0, 0, 5, 5), 0, false));
        for (int i = 0; i < 16; i++)
        {
            Assert.True(snap.TryAddBlocker(new OverlayRect(i, i, 1, 1)));
        }

        Assert.False(snap.TryAddBlocker(new OverlayRect(0, 0, 1, 1)));
        snap.Clear();
        Assert.Equal(0, snap.OverlayCount);
        Assert.Equal(0, snap.BlockerCount);
        Assert.Equal(-1, OverlayInputRouter.HitWeb(in snap, 1, 1));
    }

    // ---- Must-Fail #2: frame math ---------------------------------------------------------------------------------

    [Theory]
    [InlineData(2.0f, 10.5f)]
    [InlineData(1.5f, 10.666667f)]
    [InlineData(1.0f, 10.0f)]
    public void FrameMath_SnapsToDevicePixels(float scale, float expectedX)
    {
        NativeHostPlacement p = LaneDW3aTestSupport.Placement(10.4f, 20f, 100f, 50f);
        NativeOverlayFrameMath.Compute(in p, containerHeightPt: 300f, containerFlipped: true, scale, out OverlayFrames f);
        Assert.False(f.Hidden);
        Assert.Equal(expectedX, f.ClipX, 3);
        Assert.Equal(0f, f.ChildX, 3);
        Assert.Equal(20f, f.ClipY, 3);
    }

    [Fact]
    public void FrameMath_NonFlipped_FlipsClipAndChild_AndClipOffsetsChild()
    {
        // Host 100x80 at (10,20) clipped to (30,40,50,30) inside a 300 pt tall AppKit container.
        NativeHostPlacement p = LaneDW3aTestSupport.Placement(10f, 20f, 100f, 80f, 30f, 40f, 50f, 30f);
        NativeOverlayFrameMath.Compute(in p, 300f, containerFlipped: false, 2f, out OverlayFrames f);
        Assert.False(f.Hidden);
        Assert.Equal(30f, f.ClipX);
        Assert.Equal(300f - (40f + 30f), f.ClipY);
        Assert.Equal(50f, f.ClipWidth);
        Assert.Equal(30f, f.ClipHeight);
        Assert.Equal(-20f, f.ChildX);
        Assert.Equal(30f - (-20f + 80f), f.ChildY);
        Assert.Equal(100f, f.ChildWidth);
        Assert.Equal(80f, f.ChildHeight);

        NativeOverlayFrameMath.Compute(in p, 300f, containerFlipped: true, 2f, out OverlayFrames flipped);
        Assert.Equal(40f, flipped.ClipY);
        Assert.Equal(-20f, flipped.ChildY);
        Assert.True(NativeOverlayFrameMath.IsClipped(in p));
        Assert.False(NativeOverlayFrameMath.IsClipped(LaneDW3aTestSupport.Placement(0, 0, 10, 10)));
    }

    [Fact]
    public void FrameMath_EmptyClipOrInvisible_IsHidden_AndCornerRadiiIgnored()
    {
        NativeOverlayFrameMath.Compute(LaneDW3aTestSupport.Placement(0, 0, 100, 100, 200, 200, 10, 10), 300f, true, 2f, out OverlayFrames empty);
        Assert.True(empty.Hidden);
        NativeOverlayFrameMath.Compute(LaneDW3aTestSupport.Placement(0, 0, 100, 100, visible: false), 300f, true, 2f, out OverlayFrames invisible);
        Assert.True(invisible.Hidden);
        NativeOverlayFrameMath.Compute(LaneDW3aTestSupport.Placement(0, 0, 100, 100), 300f, true, float.NaN, out OverlayFrames rounded);
        Assert.False(rounded.Hidden);
        Assert.Equal(100f, rounded.ClipWidth);
    }

    [Fact]
    public void FrameMath_AndroidIntegerPixels()
    {
        NativeOverlayFrameMath.ComputePixels(LaneDW3aTestSupport.Placement(10.4f, 20.2f, 100f, 50f, 10.4f, 30f, 100f, 40f), 2.625f, out OverlayPixelFrames f);
        Assert.False(f.Hidden);
        Assert.Equal(27, f.ClipLeft);
        Assert.Equal(79, f.ClipTop);
        Assert.Equal(-26, f.ChildTop);
        Assert.Equal(263, f.ChildWidth);
        NativeOverlayFrameMath.ComputePixels(LaneDW3aTestSupport.Placement(0, 0, 0, 10), 2f, out OverlayPixelFrames hidden);
        Assert.True(hidden.Hidden);
    }

    // ---- Must-Fail #2: occlusion through the real arena/layout pipeline ------------------------------------------

    [Theory]
    [InlineData(OcclusionMode.None, false, 0)]
    [InlineData(OcclusionMode.Intersecting, true, 1)]
    [InlineData(OcclusionMode.NonIntersecting, false, 1)]
    [InlineData(OcclusionMode.ZeroSize, false, 0)]
    [InlineData(OcclusionMode.Transparent, false, 0)]
    [InlineData(OcclusionMode.Ancestor, false, 1)]
    [InlineData(OcclusionMode.Overflow, true, 16)]
    public void Occlusion_PortalRules(OcclusionMode mode, bool expectOccluded, int expectedBlockers)
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(400, 300);
        var surface = new TestOverlaySurface();
        var backend = new RecordingOverlayBackend();
        using var hosts = new NativeHostManager(backend);
        var comp = new OcclusionComponent { Surface = surface, Mode = mode };
        var scene = new ComponentScene<OcclusionComponent>(comp);
        scene.AttachNativeHostManager(hosts);
        var renderer = new SwapchainTrackingRenderer(ctx, headless);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400, 300, 1f)) { NativeOverlaySink = backend };

        _ = loop.StepIfDirty();

        Assert.True(backend.SyncCount >= 1);
        Assert.Equal(1, backend.EntryCount);
        OverlayOcclusionEntry entry = backend.Entries[0];
        Assert.Equal(surface.LastPlacement.HostId, entry.HostId);
        Assert.Equal(expectOccluded, entry.Occluded);
        Assert.Equal(expectedBlockers, backend.BlockerCount);
        Assert.Equal(0, renderer.TransparentTrueRequests);
        scene.AttachNativeHostManager(null);
    }

    public enum OcclusionMode
    {
        None,
        Intersecting,
        NonIntersecting,
        ZeroSize,
        Transparent,
        Ancestor,
        Overflow,
    }

    internal sealed class OcclusionComponent : RaviaComponent
    {
        public INativeHostSurface? Surface { get; set; }

        public OcclusionMode Mode { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenCol(in root);
            Style header = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(20f),
                Direction = FlexDirection.Row,
                JustifyContent = JustifyContent.SpaceBetween,
            };
            _ = b.OpenRow(in header);
            Style anchor = Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(20f) };
            _ = b.OpenBox(in anchor);
            if (Mode is OcclusionMode.Intersecting or OcclusionMode.ZeroSize or OcclusionMode.Transparent)
            {
                float size = Mode == OcclusionMode.ZeroSize ? 0f : 60f;
                Style portal = Style.Default with
                {
                    Width = Dimension.Px(size * 2f),
                    Height = Dimension.Px(size),
                    Background = ColorToken.FromRgba(10, 10, 10, 255),
                };
                if (Mode == OcclusionMode.Transparent)
                {
                    b.AttachVisualEffect(ref portal, new VisualEffect(0f, 0f, 1f, 1f, 0f));
                }

                _ = b.OpenOverlay(in portal, OverlayPlacement.BottomStart, offsetPx: 6, dismissOnOutsideClick: false);
                b.CloseOverlay();
            }

            b.CloseBox();
            _ = b.OpenBox(in anchor);
            int count = Mode switch
            {
                OcclusionMode.NonIntersecting => 1,
                OcclusionMode.Overflow => 17,
                _ => 0,
            };
            Style small = Style.Default with
            {
                Width = Dimension.Px(10f),
                Height = Dimension.Px(10f),
                Background = ColorToken.FromRgba(10, 10, 10, 255),
            };
            for (int i = 0; i < count; i++)
            {
                _ = b.OpenOverlay(in small, OverlayPlacement.BottomStart, offsetPx: 4, dismissOnOutsideClick: false);
                b.CloseOverlay();
            }

            b.CloseBox();
            b.CloseRow();

            Style host = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(200f) };
            if (Mode == OcclusionMode.Ancestor)
            {
                _ = b.OpenBox(in anchor);
                Style sheet = Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(250f) };
                _ = b.OpenOverlay(in sheet, OverlayPlacement.BottomStart, offsetPx: 0, dismissOnOutsideClick: false);
                _ = b.OpenNativeHost(in host, Surface, selfId.Value, 1u, ariaLabel: "web");
                b.CloseNativeHost();
                b.CloseOverlay();
                b.CloseBox();
            }
            else
            {
                _ = b.OpenNativeHost(in host, Surface, selfId.Value, 1u, ariaLabel: "web");
                b.CloseNativeHost();
            }

            b.CloseCol();
        }
    }
}
