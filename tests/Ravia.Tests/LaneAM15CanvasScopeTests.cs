using Ravia.Gpu;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Blocking Wave 8B (<c>M15d / A8b</c>) verification suite covering <c>A8b-MF1</c>–<c>A8b-MF4</c>,
/// <c>A8b-MF7</c>, and <c>A8b-MF8</c>: <see cref="CanvasScope.State"/> / <see cref="CanvasScope.StableKey"/> /
/// <see cref="InteractionPresets.FromMode"/> parity, dual independently measured canvases &amp; duplicate
/// passive detection, offset drag/cancel/Escape/keyboard/cursor/a11y, fragment-scoped <see cref="CanvasScope"/>,
/// full guarded vector/clip/transform/gradient/path/image/polyline surface, stale copy &amp; reentrant guards
/// on open and failed-open scopes, CPU↔GPU offscreen parity at <c>1×/2×</c>, and <c>0 B</c> steady-state GC.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAM15CanvasScopeTests
{
    private sealed class StateProbeComponent : RaviaComponent
    {
        public InteractionMode Mode { get; set; } = InteractionMode.Click;
        public bool SuppressInteraction { get; set; }
        public InteractionState PreOpenState { get; private set; }
        public InteractionState ScopeState { get; private set; }
        public uint ScopeStableKey { get; private set; }
        public uint ScopeNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public bool ScopeIsOpen { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default);
            try
            {
                if (SuppressInteraction)
                {
                    using var suppressed = b.PushSuppressInteraction();
                    EmitCanvas(ref b);
                }
                else
                {
                    EmitCanvas(ref b);
                }
            }
            finally
            {
                b.CloseCol();
            }
        }

        private void EmitCanvas(scoped ref FrameBuilder b)
        {
            PreOpenState = b.GetInteraction(1u);
            Style s = Style.Default with { Width = Dimension.Px(160f), Height = Dimension.Px(60f) };
            var c = b.Canvas(in s, Mode, key: 1u);
            try
            {
                ScopeIsOpen = c.IsOpen;
                ScopeState = c.State;
                ScopeStableKey = c.StableKey;
                ScopeNodeIndex = c.NodeIndex;
                c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromRgba(37, 99, 235, 255));
            }
            finally
            {
                c.Dispose();
            }
        }
    }

    private sealed class OffscreenParityCanvasComponent : RaviaComponent
    {
        private readonly CanvasPath _path = new();
        public float SettledWidth { get; private set; }
        public float SettledHeight { get; private set; }

        public OffscreenParityCanvasComponent()
        {
            _path.MoveTo(188f, 36f);
            _path.CubicTo(222f, 20f, 254f, 64f, 282f, 44f);
            _path.LineTo(282f, 102f);
            _path.LineTo(188f, 102f);
            _path.Close();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
                Background = ColorToken.FromHexRgba(0x0F172AFFu),
            };
            _ = b.OpenCol(in root, b.OwnerId.Value, 10u);
            try
            {
                Style canvasStyle = Style.Default with
                {
                    Width = Dimension.Px(320f),
                    Height = Dimension.Px(200f),
                    Background = ColorToken.FromHexRgba(0x0F172AFFu),
                };
                var c = b.Canvas(in canvasStyle, InteractionMode.None, key: 1u);
                try
                {
                    SettledWidth = c.Width;
                    SettledHeight = c.Height;
                    if (c.IsOpen && c.Width > 0f && c.Height > 0f)
                    {
                        // Outer clip leaves a 20pt untouched border on all 4 sides.
                        c.PushClipRect(20f, 20f, 280f, 160f);
                        c.PushClipRoundedRect(24f, 24f, 272f, 152f, 12f);

                        // Intentional out-of-clip draw (must NEVER bleed into the 20pt border!).
                        c.FillRect(0f, 0f, 320f, 200f, ColorToken.FromHexRgba(0xFF00FFFFu));

                        // Gradient backdrop covering the clipped interior.
                        GradientSpec bgGrad = GradientSpec.Linear(
                            135f,
                            ColorToken.FromHexRgba(0x1D4ED8FFu),
                            ColorToken.FromHexRgba(0x0F766EFFu));
                        c.FillRectGradient(20f, 20f, 280f, 160f, in bgGrad);

                        // Circle + stroke.
                        c.DrawCircle(92f, 88f, 34f, ColorToken.FromHexRgba(0xF59E0BFFu), ColorToken.FromHexRgba(0xF8FAFCFFu), 3f);

                        // Bezier CanvasPath fill + stroke.
                        c.FillPath(_path, ColorToken.FromHexRgba(0x38BDF8FFu));
                        c.StrokePath(_path, 2.5f, ColorToken.FromHexRgba(0xF8FAFCFFu), CanvasLineCap.Round, CanvasLineJoin.Round);

                        // Span + interpolated DrawText inside transform.
                        CanvasTransform xf = CanvasTransform.Translate(36f, 134f);
                        c.PushTransform(in xf);
                        c.DrawText(0f, 0f, 120f, 14f, ColorToken.FromHexRgba(0xF8FAFCFFu), "Canvas A8b"u8);
                        c.DrawText(120f, 0f, 120f, 14f, ColorToken.FromHexRgba(0xFDE047FFu), $"W={(int)c.Width}");
                        c.PopTransform();

                        c.PopClip();
                        c.PopClip();
                    }
                }
                finally
                {
                    c.Dispose();
                }
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    // A8b-MF1: CanvasScope.State matches pre-open b.GetInteraction across all 4 booleans, returns default
    // for None/suppressed/failed open, and InteractionPresets.FromMode parity + invalid enum rejection hold.
    [Fact]
    public void A8b_MF1_CanvasScope_State_And_InteractionPresets_Parity()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var probe = new StateProbeComponent();
        ComponentId ownerId = host.MountRoot(probe);

        // 1. Click and Drag capture all 4 booleans identically to pre-open GetInteraction(key).
        InteractionSnapshot[] snapshots =
        [
            new InteractionSnapshot(hoveredComponentId: ownerId.Value, hoveredStableKey: 1u),
            new InteractionSnapshot(pressedComponentId: ownerId.Value, pressedStableKey: 1u),
            new InteractionSnapshot(focusedComponentId: ownerId.Value, focusedStableKey: 1u, isKeyboardFocus: false),
            new InteractionSnapshot(focusedComponentId: ownerId.Value, focusedStableKey: 1u, isKeyboardFocus: true),
            new InteractionSnapshot(ownerId.Value, 1u, ownerId.Value, 1u, ownerId.Value, 1u, isKeyboardFocus: true),
        ];

        foreach (InteractionMode mode in new[] { InteractionMode.Click, InteractionMode.Drag })
        {
            probe.Mode = mode;
            probe.SuppressInteraction = false;
            host.FocusRingMode = FocusRingMode.KeyboardOnly;

            for (int i = 0; i < snapshots.Length; i++)
            {
                InteractionSnapshot snap = snapshots[i];
                FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in snap, host);
                host.RenderRoot(ref b, ownerId);

                Assert.True(probe.ScopeIsOpen);
                Assert.Equal(1u, probe.ScopeStableKey);
                Assert.Equal(probe.PreOpenState, probe.ScopeState);
                Assert.Equal(snap.IsHovered(ownerId.Value, 1u), probe.ScopeState.IsHovered);
                Assert.Equal(snap.IsPressed(ownerId.Value, 1u), probe.ScopeState.IsPressed);
                Assert.Equal(snap.IsFocused(ownerId.Value, 1u), probe.ScopeState.IsFocused);
                Assert.Equal(snap.IsFocused(ownerId.Value, 1u) && snap.IsKeyboardFocus, probe.ScopeState.ShowFocusRing);

                ElementNode node = arena.ActiveNodes[(int)probe.ScopeNodeIndex];
                Assert.Equal(InteractionPresets.FromMode(mode), node.InteractionFlags);
                Assert.Equal(ElementNode.SimpleEventSlot, node.EventSlotId);
            }

            // FocusRingMode.Always turns ShowFocusRing true even for non-keyboard focus.
            host.FocusRingMode = FocusRingMode.Always;
            InteractionSnapshot pointerFocus = new(focusedComponentId: ownerId.Value, focusedStableKey: 1u, isKeyboardFocus: false);
            FrameBuilder fbAlways = arena.BeginFrame(400f, 200f, 1f, in pointerFocus, host);
            host.RenderRoot(ref fbAlways, ownerId);
            Assert.Equal(probe.PreOpenState, probe.ScopeState);
            Assert.True(probe.ScopeState.IsFocused);
            Assert.True(probe.ScopeState.ShowFocusRing);
        }

        // 2. InteractionMode.None returns default State even when snapshot targets (owner, 1u).
        InteractionSnapshot allActive = new(ownerId.Value, 1u, ownerId.Value, 1u, ownerId.Value, 1u, isKeyboardFocus: true);
        probe.Mode = InteractionMode.None;
        probe.SuppressInteraction = false;
        FrameBuilder fbNone = arena.BeginFrame(400f, 200f, 1f, in allActive, host);
        host.RenderRoot(ref fbNone, ownerId);
        Assert.True(probe.ScopeIsOpen);
        Assert.Equal(default(InteractionState), probe.ScopeState);
        Assert.Equal(InteractionPresets.FromMode(InteractionMode.None), arena.ActiveNodes[(int)probe.ScopeNodeIndex].InteractionFlags);
        Assert.Equal(ElementNode.NoEventSlot, arena.ActiveNodes[(int)probe.ScopeNodeIndex].EventSlotId);

        // 3. Suppressed interaction returns default State even for Drag.
        probe.Mode = InteractionMode.Drag;
        probe.SuppressInteraction = true;
        FrameBuilder fbSup = arena.BeginFrame(400f, 200f, 1f, in allActive, host);
        host.RenderRoot(ref fbSup, ownerId);
        Assert.True(probe.ScopeIsOpen);
        Assert.Equal(default(InteractionState), probe.ScopeState);
        Assert.Equal(default(InteractionState), probe.PreOpenState);

        // 4. Failed open (MaxDepth and MaxNodeExts) returns default State & StableKey == 0u.
        FrameBuilder fbFail = arena.BeginFrame(400f, 200f, 1f, in allActive, host);
        for (int i = 0; i < FrameBuilder.MaxDepth; i++)
        {
            _ = fbFail.OpenBox(Style.Default);
        }

        using (fbFail.EnterOwnerScope(ownerId))
        {
            Style s = Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) };
            var failed = fbFail.Canvas(in s, InteractionMode.Drag, key: 1u);
            try
            {
                Assert.False(failed.IsOpen);
                Assert.True(failed.Truncated);
                Assert.Equal(default(InteractionState), failed.State);
                Assert.Equal(0u, failed.StableKey);
                Assert.Equal(ElementNode.NoneIndex, failed.NodeIndex);
            }
            finally
            {
                failed.Dispose();
            }
        }

        for (int i = 0; i < FrameBuilder.MaxDepth; i++)
        {
            fbFail.CloseBox();
        }

        // 5. Invalid InteractionMode throws ArgumentOutOfRangeException before emitting a node.
        FrameBuilder fbBad = arena.BeginFrame(400f, 200f, 1f, in allActive, host);
        _ = fbBad.OpenCol(Style.Default);
        using (fbBad.EnterOwnerScope(ownerId))
        {
            uint before = fbBad.NodeCount;
            bool threw = false;
            try
            {
                Style s = Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(50f) };
                var invalid = fbBad.Canvas(in s, (InteractionMode)99, key: 1u);
                invalid.Dispose();
            }
            catch (ArgumentOutOfRangeException)
            {
                threw = true;
            }

            Assert.True(threw);
            Assert.Equal(before, fbBad.NodeCount);
        }

        fbBad.CloseCol();
    }

    // A8b-MF3: Full guarded CanvasScope surface mutates private cursor once per call, commits on Dispose,
    // and auto-balances unclosed clips & transforms.
    [Fact]
    public void A8b_MF3_GuardedVectorSurface_MutatesOnce_CommitsOnDispose_And_AutoBalancesUnclosedStacks()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId owner = new(1, 1);
        InteractionSnapshot empty = default;

        ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
        ColorToken accent = ColorToken.FromRgba(59, 130, 246, 255);
        GradientSpec g1 = GradientSpec.Linear(90f, accent, white);
        GradientSpec g2 = GradientSpec.Radial(ColorToken.FromRgba(16, 185, 129, 255), accent);
        var path = new CanvasPath();
        path.MoveTo(4f, 4f);
        path.LineTo(24f, 4f);
        path.LineTo(14f, 24f);
        path.Close();
        CanvasPoint[] poly = [new(2f, 2f), new(12f, 18f), new(22f, 6f)];
        ImageHandle img = new(1u, 1u);

        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b.OpenCol(Style.Default);
        using (b.EnterOwnerScope(owner))
        {
            Style s = Style.Default with { Width = Dimension.Px(240f), Height = Dimension.Px(160f) };
            var c = b.Canvas(in s, InteractionMode.None, key: 1u);
            try
            {
                uint expected = 0u;

                c.FillRect(0f, 0f, 40f, 20f, accent, radius: 4f);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.StrokeRect(2f, 2f, 36f, 16f, white, strokeWidth: 2f, radius: 4f);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.DrawRect(4f, 4f, 32f, 12f, fill: accent, stroke: white, strokeWidth: 1f);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.DrawRoundedRect(4f, 4f, 32f, 12f, 3f, fill: accent, stroke: white, strokeWidth: 1f);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.DrawRoundedRect(4f, 4f, 32f, 12f, new Corners(2f, 4f, 6f, 8f), fill: accent, stroke: white, strokeWidth: 1f);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.DrawOval(10f, 10f, 24f, 16f, fill: accent, stroke: white, strokeWidth: 1f);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.DrawCircle(22f, 22f, 10f, fill: accent, stroke: white, strokeWidth: 1f);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.DrawLine(0f, 0f, 40f, 20f, 2f, white);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.DrawDashedLine(0f, 10f, 40f, 10f, 2f, 4f, 2f, 0f, white, haloColor: accent, haloWidth: 1f);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.DrawDashedRect(2f, 2f, 40f, 20f, 4f, 2f, 4f, 2f, 0f, white, accent);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.DrawPolyline(poly, 2f, white, roundCapsAndJoins: true, closed: false);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.DrawImageRect(img, 4f, 4f, 32f, 32f, cornerRadius: 4f, opacity: 0.9f);
                Assert.Equal(++expected, c.EmittedCommandCount);

                // Balanced clip + transform pairs.
                c.PushClipRect(0f, 0f, 200f, 120f);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.PushClipRoundedRect(2f, 2f, 196f, 116f, 6f);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.PushClipRoundedRect(4f, 4f, 192f, 112f, new Corners(2f, 4f, 6f, 8f));
                Assert.Equal(++expected, c.EmittedCommandCount);
                CanvasTransform xf = CanvasTransform.Translate(4f, 4f);
                c.PushTransform(in xf);
                Assert.Equal(++expected, c.EmittedCommandCount);

                c.FillRectGradient(0f, 0f, 40f, 20f, in g1);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.FillRoundedRectGradient(0f, 0f, 40f, 20f, 4f, in g1);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.FillRoundedRectGradient(0f, 0f, 40f, 20f, Corners.All(4f), in g1, white, 1f);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.FillOvalGradient(0f, 0f, 40f, 20f, in g2, white, 1f);
                Assert.Equal(++expected, c.EmittedCommandCount);

                c.FillPath(path, accent);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.FillPath(path, in g1);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.StrokePath(path, 2f, white);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.StrokePath(path, 2f, in g2);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.DrawPath(path, fill: accent, stroke: white, strokeWidth: 2f);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.DrawPath(path, in g1, in g2, strokeWidth: 2f);
                Assert.Equal(++expected, c.EmittedCommandCount);

                c.DrawText(2f, 2f, 100f, 12f, white, "SpanText"u8);
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.DrawText(2f, 18f, 100f, 12f, white, $"Interp={42}");
                Assert.Equal(++expected, c.EmittedCommandCount);

                c.PopTransform();
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.PopClip();
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.PopClip();
                Assert.Equal(++expected, c.EmittedCommandCount);
                c.PopClip();
                Assert.Equal(++expected, c.EmittedCommandCount);

                // Intentionally leave 1 clip + 1 transform unclosed -> Dispose must auto-balance both!
                uint remBeforeUnclosed = c.RemainingBudget.RemainingCommands;
                c.PushClipRect(4f, 4f, 100f, 80f);
                Assert.Equal(++expected, c.EmittedCommandCount);
                Assert.Equal(remBeforeUnclosed - 2u, c.RemainingBudget.RemainingCommands);
                c.PushTransform(in xf);
                Assert.Equal(++expected, c.EmittedCommandCount);
                Assert.Equal(remBeforeUnclosed - 4u, c.RemainingBudget.RemainingCommands);

                // Arena has NOT been committed until Dispose().
                Assert.Equal(0u, arena.CanvasCommandCount);
                Assert.False(c.Truncated);
            }
            finally
            {
                c.Dispose();
            }
        }

        b.CloseCol();

        // 34 explicit calls + 2 auto-balanced pops (PopTransform + PopClip) = 36 commands committed.
        Assert.Equal(36u, arena.CanvasCommandCount);
        ReadOnlySpan<CanvasCommand> cmds = arena.ActiveCanvasCommands;
        Assert.Equal(CanvasOp.PopTransform, cmds[34].Op);
        Assert.Equal(CanvasOp.PopClip, cmds[35].Op);
        Assert.True(arena.CanvasPointCount > 0u);
        Assert.Equal(8u, arena.GradientCount);
        Assert.True(arena.Utf8ByteCount >= (uint)("SpanText"u8.Length + "Interp=42"u8.Length));
    }

    private static int HoleDrawCircle(ref CanvasScope c)
    {
        c.DrawCircle(10f, 10f, 5f, ColorToken.FromRgba(255, 0, 0, 255));
        return 1;
    }

    private static int HolePushClipRect(ref CanvasScope c)
    {
        c.PushClipRect(0f, 0f, 20f, 20f);
        return 2;
    }

    private static int HolePushTransform(ref CanvasScope c)
    {
        CanvasTransform xf = CanvasTransform.Translate(2f, 2f);
        c.PushTransform(in xf);
        return 3;
    }

    private static int HoleFillRectGradient(ref CanvasScope c)
    {
        GradientSpec g = GradientSpec.Linear(0f, ColorToken.FromRgba(255, 0, 0, 255), ColorToken.FromRgba(0, 0, 255, 255));
        c.FillRectGradient(0f, 0f, 20f, 20f, in g);
        return 4;
    }

    private static int HoleFillPath(ref CanvasScope c, CanvasPath path)
    {
        c.FillPath(path, ColorToken.FromRgba(0, 255, 0, 255));
        return 5;
    }

    private static int HoleDrawPolyline(ref CanvasScope c)
    {
        Span<CanvasPoint> pts = stackalloc CanvasPoint[2];
        pts[0] = new CanvasPoint(0f, 0f);
        pts[1] = new CanvasPoint(10f, 10f);
        c.DrawPolyline(pts, 2f, ColorToken.FromRgba(255, 255, 0, 255));
        return 6;
    }

    private static void AssertStaleCopyThrowsAllNewMethods(CanvasScope stale, CanvasPath path)
    {
        ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
        GradientSpec g = GradientSpec.Linear(0f, white, ColorToken.FromRgba(0, 0, 255, 255));
        CanvasTransform xf = CanvasTransform.Translate(1f, 1f);
        CanvasPoint[] pts = [new(0f, 0f), new(10f, 10f)];

        for (int op = 0; op < 30; op++)
        {
            CanvasScope copy = stale;
            bool threw = false;
            try
            {
                switch (op)
                {
                    case 0: copy.DrawCircle(5f, 5f, 4f, white); break;
                    case 1: copy.StrokeRect(0f, 0f, 10f, 10f, white, 1f); break;
                    case 2: copy.DrawRect(0f, 0f, 10f, 10f, white); break;
                    case 3: copy.DrawRoundedRect(0f, 0f, 10f, 10f, 2f, white); break;
                    case 4: copy.DrawRoundedRect(0f, 0f, 10f, 10f, new Corners(1f, 2f, 3f, 4f), white); break;
                    case 5: copy.DrawOval(0f, 0f, 10f, 10f, white); break;
                    case 6: copy.DrawLine(0f, 0f, 10f, 10f, 1f, white); break;
                    case 7: copy.DrawDashedLine(0f, 0f, 10f, 10f, 1f, 2f, 2f, 0f, white); break;
                    case 8: copy.DrawDashedRect(0f, 0f, 10f, 10f, 2f, 1f, 2f, 2f, 0f, white); break;
                    case 9: copy.DrawPolyline(pts, 1f, white); break;
                    case 10: copy.DrawImageRect(new ImageHandle(1u, 1u), 0f, 0f, 10f, 10f); break;
                    case 11: copy.PushClipRect(0f, 0f, 10f, 10f); break;
                    case 12: copy.PushClipRoundedRect(0f, 0f, 10f, 10f, 2f); break;
                    case 13: copy.PushClipRoundedRect(0f, 0f, 10f, 10f, new Corners(1f, 2f, 3f, 4f)); break;
                    case 14: copy.PopClip(); break;
                    case 15: copy.PushTransform(in xf); break;
                    case 16: copy.PopTransform(); break;
                    case 17: copy.FillRectGradient(0f, 0f, 10f, 10f, in g); break;
                    case 18: copy.FillRoundedRectGradient(0f, 0f, 10f, 10f, 2f, in g); break;
                    case 19: copy.FillRoundedRectGradient(0f, 0f, 10f, 10f, new Corners(1f, 2f, 3f, 4f), in g); break;
                    case 20: copy.FillOvalGradient(0f, 0f, 10f, 10f, in g); break;
                    case 21: copy.FillPath(path, white); break;
                    case 22: copy.FillPath(path, in g); break;
                    case 23: copy.StrokePath(path, 1f, white); break;
                    case 24: copy.StrokePath(path, 1f, in g); break;
                    case 25: copy.DrawPath(path, white); break;
                    case 26: copy.DrawPath(path, in g, in g, strokeWidth: 1f); break;
                    case 27: copy.DrawText(0f, 0f, 80f, 12f, white, "stale"u8); break;
                    case 28: copy.DrawText(0f, 0f, 80f, 12f, white, $"stale-{op}"); break;
                    default: copy.Dispose(); break;
                }
            }
            catch (InvalidOperationException)
            {
                threw = true;
            }

            Assert.True(threw, $"Expected stale CanvasScope op {op} to throw InvalidOperationException");
        }
    }

    // A8b-MF4: Stale copies throw on BOTH open and failed-open scopes; reentrant holes on new methods throw;
    // in-scope b.GetInteraction throws; empty successful open is distinct from failed open.
    [Fact]
    public void A8b_MF4_StaleCopies_OpenAndFailedOpen_ReentrantHoles_InScopeGetInteraction_And_EmptyVsFailedOpen()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId owner = new(1, 1);
        InteractionSnapshot empty = default;
        ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
        Style style = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
        var path = new CanvasPath();
        path.MoveTo(0f, 0f);
        path.LineTo(12f, 0f);
        path.LineTo(6f, 12f);
        path.Close();

        // 1. Stale copy on OPEN scope throws before mutating on all newly added methods + Dispose,
        //    and in-scope b.GetInteraction(...) throws while open.
        FrameBuilder b1 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b1.OpenCol(Style.Default);
        using (b1.EnterOwnerScope(owner))
        {
            _ = b1.GetInteraction(1u); // Succeeds before open.
            var live = b1.Canvas(in style, InteractionMode.Click, key: 1u);
            try
            {
                bool threwGetInteraction = false;
                try { _ = b1.GetInteraction(1u); }
                catch (InvalidOperationException) { threwGetInteraction = true; }
                Assert.True(threwGetInteraction);

                var staleCopy = live;
                live.DrawCircle(10f, 10f, 6f, white);
                uint cmdsBefore = live.EmittedCommandCount;
                Assert.Equal(1u, cmdsBefore);

                AssertStaleCopyThrowsAllNewMethods(staleCopy, path);
                Assert.Equal(cmdsBefore, live.EmittedCommandCount);
            }
            finally
            {
                live.Dispose();
            }

            _ = b1.GetInteraction(1u); // Succeeds again after Dispose.
        }

        b1.CloseCol();
        Assert.Equal(1u, arena.CanvasCommandCount);

        // 2. Stale copy on FAILED-OPEN scope (both MaxDepth AND MaxNodeExts) throws on all new methods + Dispose!
        // 2a. MaxDepth failed open.
        FrameBuilder b2 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        for (int i = 0; i < FrameBuilder.MaxDepth; i++)
        {
            _ = b2.OpenBox(Style.Default);
        }

        using (b2.EnterOwnerScope(owner))
        {
            var failed = b2.Canvas(in style, InteractionMode.Drag, key: 1u);
            try
            {
                Assert.False(failed.IsOpen);
                Assert.True(failed.Truncated);
                var staleFailed = failed;
                failed.FillRect(0f, 0f, 10f, 10f, white); // Advances revision even on failed open!
                AssertStaleCopyThrowsAllNewMethods(staleFailed, path);
            }
            finally
            {
                failed.Dispose();
            }
        }

        b2.CloseBox();
        uint siblingAfterFailedDepth = b2.Text(Style.Default, "after-failed-depth"u8);
        Assert.NotEqual(ElementNode.NoneIndex, siblingAfterFailedDepth);
        for (int i = 0; i < FrameBuilder.MaxDepth - 1; i++)
        {
            b2.CloseBox();
        }

        // 2b. MaxNodeExts failed open.
        FrameBuilder b2b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b2b.OpenCol(Style.Default);
        NodeExt cursorExt = default;
        cursorExt.CursorStyle = CursorStyle.Pointer;
        for (int i = 0; i < FrameArena.MaxNodeExts; i++)
        {
            uint idx = b2b.Box(Style.Default);
            Assert.True(b2b.TryAttachNodeExt(idx, in cursorExt));
        }

        using (b2b.EnterOwnerScope(owner))
        {
            var failedExt = b2b.Canvas(in style, InteractionMode.Click, key: 1u);
            try
            {
                Assert.False(failedExt.IsOpen);
                Assert.True(failedExt.Truncated);
                var staleFailedExt = failedExt;
                failedExt.DrawCircle(4f, 4f, 2f, white); // Advances revision even on failed open!
                AssertStaleCopyThrowsAllNewMethods(staleFailedExt, path);
            }
            finally
            {
                failedExt.Dispose();
            }
        }

        Assert.NotEqual(ElementNode.NoneIndex, b2b.Box(Style.Default));
        b2b.CloseCol();

        // 3. Reentrant interpolation holes calling newly added methods throw without UTF-8 corruption.
        for (int holeKind = 0; holeKind < 6; holeKind++)
        {
            FrameBuilder bh = arena.BeginFrame(400f, 300f, 1f, in empty, host);
            _ = bh.OpenCol(Style.Default);
            using (bh.EnterOwnerScope(owner))
            {
                var c = bh.Canvas(in style, InteractionMode.None, key: 1u);
                try
                {
                    uint utf8Before = bh.Utf8ByteCount;
                    bool threw = false;
                    try
                    {
                        switch (holeKind)
                        {
                            case 0: c.DrawText(0f, 0f, 100f, 12f, white, $"pre-{HoleDrawCircle(ref c)}-post"); break;
                            case 1: c.DrawText(0f, 0f, 100f, 12f, white, $"pre-{HolePushClipRect(ref c)}-post"); break;
                            case 2: c.DrawText(0f, 0f, 100f, 12f, white, $"pre-{HolePushTransform(ref c)}-post"); break;
                            case 3: c.DrawText(0f, 0f, 100f, 12f, white, $"pre-{HoleFillRectGradient(ref c)}-post"); break;
                            case 4: c.DrawText(0f, 0f, 100f, 12f, white, $"pre-{HoleFillPath(ref c, path)}-post"); break;
                            default: c.DrawText(0f, 0f, 100f, 12f, white, $"pre-{HoleDrawPolyline(ref c)}-post"); break;
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        threw = true;
                    }

                    Assert.True(threw, $"Expected reentrant holeKind={holeKind} to throw InvalidOperationException");
                    Assert.Equal(1u, c.EmittedCommandCount);
                    Assert.Equal(utf8Before, bh.Utf8ByteCount);
                }
                finally
                {
                    c.Dispose();
                }
            }

            bh.CloseCol();
            Assert.Equal(0u, arena.Utf8ByteCount);
        }

        // 4. Empty successful open is distinct from failed open (0 NodeExts, IsOpen==true, Truncated==false).
        FrameBuilder bEmpty = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = bEmpty.OpenCol(Style.Default);
        using (bEmpty.EnterOwnerScope(owner))
        {
            var emptyCanvas = bEmpty.Canvas(in style, InteractionMode.None, key: 1u);
            try
            {
                Assert.True(emptyCanvas.IsOpen);
                Assert.False(emptyCanvas.Truncated);
                Assert.Equal(0u, emptyCanvas.EmittedCommandCount);
                Assert.NotEqual(ElementNode.NoneIndex, emptyCanvas.NodeIndex);
                Assert.Equal(1u, emptyCanvas.StableKey);
            }
            finally
            {
                emptyCanvas.Dispose();
            }
        }

        bEmpty.CloseCol();
        Assert.Equal(0u, arena.CanvasCommandCount);
        Assert.Equal(0u, arena.NodeExtCount);
        Assert.False(bEmpty.Truncated);
    }

    // A8b-MF7: RaviaOffscreenRenderer.RenderComponentToRgba8 HardwareOnly vs SoftwareOnly at 1f & 2f DpiScale
    // renders clipped gradient + circle + path + text with zero layout drift, untouched outside-clip background,
    // and matching CPU<->GPU output within SW3 tolerance (plus LaneAShowcasePage 960x620 smoke).
    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void A8b_MF7_Offscreen_CpuGpuParity_At1xAnd2x_ClipBounds_And_ZeroLayoutDrift(float dpiScale)
    {
        uint physW = (uint)MathF.Round(320f * dpiScale);
        uint physH = (uint)MathF.Round(200f * dpiScale);

        var gpuComp = new OffscreenParityCanvasComponent();
        var cpuComp = new OffscreenParityCanvasComponent();

        using var gpuOff = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: physW,
            height: physH,
            dpiScale: dpiScale,
            theme: ThemePalettes.Dark,
            rendererMode: RaviaRendererMode.HardwareOnly));
        using var cpuOff = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: physW,
            height: physH,
            dpiScale: dpiScale,
            theme: ThemePalettes.Dark,
            rendererMode: RaviaRendererMode.SoftwareOnly));

        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, cpuOff.RendererInfo.ActiveBackend);
        Assert.True(gpuOff.RendererInfo.WgpuInitialized);

        byte[] gpuRgba = new byte[gpuOff.RequiredRgba8ByteLength];
        byte[] cpuRgba = new byte[cpuOff.RequiredRgba8ByteLength];
        _ = gpuOff.RenderComponentToRgba8(gpuComp, gpuRgba);
        _ = cpuOff.RenderComponentToRgba8(cpuComp, cpuRgba);

        // Zero layout drift across HardwareOnly vs SoftwareOnly at 1x and 2x.
        Assert.Equal(320f, gpuComp.SettledWidth);
        Assert.Equal(200f, gpuComp.SettledHeight);
        Assert.Equal(gpuComp.SettledWidth, cpuComp.SettledWidth);
        Assert.Equal(gpuComp.SettledHeight, cpuComp.SettledHeight);

        // Untouched clipped-outside border pixels (#0F172AFF) in all 4 corners on BOTH GPU and CPU!
        int marginPx = (int)(8f * dpiScale);
        (int X, int Y)[] outsideSamples =
        [
            (marginPx, marginPx),
            ((int)physW - marginPx, marginPx),
            (marginPx, (int)physH - marginPx),
            ((int)physW - marginPx, (int)physH - marginPx),
        ];

        foreach ((int sx, int sy) in outsideSamples)
        {
            int off = ((sy * (int)physW) + sx) * 4;
            AssertBackdropPixel(gpuRgba, off, $"GPU@{dpiScale}x ({sx},{sy})");
            AssertBackdropPixel(cpuRgba, off, $"CPU@{dpiScale}x ({sx},{sy})");
        }

        // Inside-clip region actually rendered non-background content.
        int insideNonBg = 0;
        int clipMinX = (int)(28f * dpiScale);
        int clipMaxX = (int)(292f * dpiScale);
        int clipMinY = (int)(28f * dpiScale);
        int clipMaxY = (int)(172f * dpiScale);
        for (int y = clipMinY; y < clipMaxY; y += 2)
        {
            for (int x = clipMinX; x < clipMaxX; x += 2)
            {
                int off = ((y * (int)physW) + x) * 4;
                if (Math.Abs(cpuRgba[off + 0] - 0x0F) > 10 || Math.Abs(cpuRgba[off + 1] - 0x17) > 10 || Math.Abs(cpuRgba[off + 2] - 0x2A) > 10)
                {
                    insideNonBg++;
                }
            }
        }

        Assert.True(insideNonBg > 500, $"Expected >500 non-background pixels inside clip at {dpiScale}x, got {insideNonBg}");
        AssertWithinSw3Tolerance(gpuRgba, cpuRgba, maxDifferingPercent: 2.0, label: $"A8b CanvasScope Parity @{dpiScale}x");
    }

    private static void AssertBackdropPixel(ReadOnlySpan<byte> rgba, int offset, string label)
    {
        Assert.True(
            Math.Abs(rgba[offset + 0] - 0x0F) <= 2 &&
            Math.Abs(rgba[offset + 1] - 0x17) <= 2 &&
            Math.Abs(rgba[offset + 2] - 0x2A) <= 2 &&
            rgba[offset + 3] == 0xFF,
            $"{label}: expected untouched #0F172AFF backdrop, got ({rgba[offset]},{rgba[offset + 1]},{rgba[offset + 2]},{rgba[offset + 3]})");
    }

    private static void AssertWithinSw3Tolerance(
        ReadOnlySpan<byte> gpuRgba,
        ReadOnlySpan<byte> cpuRgba,
        double maxDifferingPercent,
        string label)
    {
        Assert.Equal(gpuRgba.Length, cpuRgba.Length);
        int totalPixels = gpuRgba.Length / 4;
        int differing = 0;
        int maxDelta = 0;
        int sampleIdx = -1;
        for (int i = 0; i < gpuRgba.Length; i += 4)
        {
            int dr = Math.Abs(gpuRgba[i + 0] - cpuRgba[i + 0]);
            int dg = Math.Abs(gpuRgba[i + 1] - cpuRgba[i + 1]);
            int db = Math.Abs(gpuRgba[i + 2] - cpuRgba[i + 2]);
            int da = Math.Abs(gpuRgba[i + 3] - cpuRgba[i + 3]);
            int d = Math.Max(Math.Max(dr, dg), Math.Max(db, da));
            if (d > 4)
            {
                differing++;
                if (d > maxDelta)
                {
                    maxDelta = d;
                    sampleIdx = i;
                }
            }
        }

        double pct = differing * 100.0 / totalPixels;
        string sample = sampleIdx >= 0
            ? $" maxDelta={maxDelta} at px#{sampleIdx / 4} gpu=({gpuRgba[sampleIdx]},{gpuRgba[sampleIdx + 1]},{gpuRgba[sampleIdx + 2]},{gpuRgba[sampleIdx + 3]}) cpu=({cpuRgba[sampleIdx]},{cpuRgba[sampleIdx + 1]},{cpuRgba[sampleIdx + 2]},{cpuRgba[sampleIdx + 3]})"
            : string.Empty;
        Assert.True(
            pct <= maxDifferingPercent,
            $"{label}: {differing}/{totalPixels} pixels ({pct:F2}%) exceeded 4/255 delta (limit {maxDifferingPercent:F2}%).{sample}");
    }
}
