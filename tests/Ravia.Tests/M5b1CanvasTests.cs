using Ravia.Gpu;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class M5b1CanvasTests
{
    private sealed class VectorStudioCanvasComponent : RaviaComponent
    {
        private static readonly CanvasPoint[] Poly =
        [
            new(16f, 150f),
            new(80f, 100f),
            new(150f, 145f),
            new(220f, 95f),
        ];

        public float LastPaintWidth { get; private set; }
        public float LastPaintHeight { get; private set; }
        public bool LeaveClipUnbalanced { get; set; }
        public bool RotateCanvas { get; set; }
        public ImageHandle SpriteHandle { get; set; }
        public int OverlayClicks { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromHexRgba(0x111827FFu),
            };
            _ = b.OpenCol(in rootStyle, selfId.Value, 1u);

            Style canvasStyle = Style.Default with
            {
                FlexGrow = 1f,
                Width = Dimension.Percent(100f),
                Background = ColorToken.FromHexRgba(0x0F172AFFu),
            };
            if (RotateCanvas)
            {
                b.AttachVisualEffect(ref canvasStyle, VisualEffect.Identity with { RotationRadians = 0.2f });
            }

            CanvasDrawContext ctx = b.BeginCanvas(in canvasStyle, out uint nodeIdx, out float w, out float h, selfId.Value, 2u);
            if (nodeIdx != ElementNode.NoneIndex)
            {
                LastPaintWidth = w;
                LastPaintHeight = h;

                if (w > 0f && h > 0f)
                {
                    ctx.PushClipRect(4f, 4f, w - 8f, h - 8f);
                    ctx.PushClipRoundedRect(8f, 8f, w - 16f, h - 16f, 12f);
                    ctx.DrawRoundedRect(16f, 16f, 80f, 40f, Corners.All(8f), fill: ColorToken.FromHexRgba(0xEF4444FFu), stroke: ColorToken.FromHexRgba(0xFFFFFFFFu), strokeWidth: 2f);
                    ctx.DrawOval(110f, 16f, 50f, 36f, fill: ColorToken.FromHexRgba(0x22C55EFFu), stroke: ColorToken.FromHexRgba(0xFFFFFFFFu), strokeWidth: 1.5f);
                    ctx.DrawCircle(195f, 34f, 14f, fill: ColorToken.FromHexRgba(0x3B82F6FFu));
                    ctx.DrawLine(16f, 70f, 220f, 70f, strokeWidth: 3f, color: ColorToken.FromHexRgba(0xFACC15FFu), roundCaps: true);
                    ctx.DrawDashedLine(16f, 82f, 220f, 82f, strokeWidth: 2f, dashLength: 8f, gapLength: 4f, phase: 2f, color: ColorToken.FromHexRgba(0xF97316FFu), roundCaps: false, haloColor: ColorToken.FromHexRgba(0x000000CCu), haloWidth: 2f);
                    ctx.DrawDashedRect(16f, 94f, 200f, 64f, radius: 10f, strokeWidth: 2f, dashLength: 6f, gapLength: 4f, phase: 0f, color: ColorToken.FromHexRgba(0xA855F7FFu), haloColor: ColorToken.FromHexRgba(0x00000088u));
                    ctx.DrawPolyline(Poly, strokeWidth: 4f, color: ColorToken.FromHexRgba(0x38BDF880u), roundCapsAndJoins: true);

                    if (SpriteHandle.IsValid)
                    {
                        ctx.DrawImageRect(SpriteHandle, 180f, 16f, 28f, 28f, 0f, 0f, 0.5f, 0.5f, cornerRadius: 4f, opacity: 1f);
                    }

                    if (!LeaveClipUnbalanced)
                    {
                        ctx.PopClip();
                        ctx.PopClip();
                    }
                }

                b.CommitCanvasCommands(nodeIdx, ctx);
            }

            // Optional .ravia overlay child inside <Canvas>.
            Style badgeStyle = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(10f, float.NaN, float.NaN, 10f),
                Width = Dimension.Px(60f),
                Height = Dimension.Px(24f),
                Background = ColorToken.FromHexRgba(0x1E293BFFu),
            };
            _ = b.OpenBox(in badgeStyle, selfId.Value, 3u, InteractionFlags.Clickable, eventSlotId: 1);
            b.CloseBox();

            b.EndCanvas();
            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                OverlayClicks++;
                StateHasChanged();
            }
        }
    }

    private sealed class MemoizedCanvasParent : RaviaComponent
    {
        public int SiblingCounter;
        public VectorStudioCanvasComponent? ChildInstance { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(240f), Direction = FlexDirection.Column };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            // Dynamic sibling nodes shifting child node & canvas offsets across frames.
            for (int i = 0; i <= (SiblingCounter % 2); i++)
            {
                Style s = Style.Default with { Height = Dimension.Px(12f), Background = ColorToken.FromHexRgba(0x334155FFu) };
                _ = b.Box(in s, selfId.Value, (uint)(10 + i));
            }

            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 99u, out VectorStudioCanvasComponent? child, out ComponentId childId))
            {
                child = new VectorStudioCanvasComponent();
                childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 99u, child);
            }

            ChildInstance = child;
            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseCol();
        }
    }

    [Fact]
    public async Task Canvas_LiveAndOffscreenRender_SettleFlexDimensionsAndProduceNonEmptyVectorPixels_ZeroGc()
    {
        var comp = new VectorStudioCanvasComponent();
        using RaviaTestHost<VectorStudioCanvasComponent> host = RaviaTestHost.Create(
            comp,
            new RaviaTestHostOptions { LogicalWidth = 256f, LogicalHeight = 200f, EnableGpuRendering = true });

        Assert.Equal(256f, comp.LastPaintWidth, precision: 2);
        Assert.Equal(200f, comp.LastPaintHeight, precision: 2);
        Assert.True(host.Arena.CanvasCommandCount >= 7u);
        Assert.True(host.Arena.CanvasPointCount >= 4u);

        // Clicking overlay child inside <Canvas> dispatches normally.
        await host.TapAsync(UiTarget.At(25f, 20f));
        Assert.Equal(1, comp.OverlayClicks);

        // Live headless GPU capture renders red rect pixel around (80, 44) (outside the [10..70, 10..34] overlay badge)
        // and renders the .ravia overlay badge on top at (25, 20).
        RgbaImage liveShot = await host.CaptureScreenshotAsync();
        (byte r, byte g, byte b, byte a) = ReadPixel(liveShot, 80, 44);
        Assert.True(r > 180 && g < 100 && b < 100 && a == 255, $"Expected red canvas rect pixel, got ({r},{g},{b},{a})");
        (byte br, byte bg, byte bb, byte ba) = ReadPixel(liveShot, 25, 20);
        Assert.Equal((30, 41, 59, 255), (br, bg, bb, ba));

        // RaviaOffscreenRenderer multi-pass settle renders identical flex-sized canvas.
        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(256, 200, 1f, ThemePalettes.Dark));
        var offComp = new VectorStudioCanvasComponent();
        byte[] offRgba = new byte[256 * 200 * 4];
        offscreen.RenderComponentToRgba8(offComp, offRgba);
        Assert.Equal(256f, offComp.LastPaintWidth, precision: 2);
        Assert.Equal(200f, offComp.LastPaintHeight, precision: 2);
        int idx = ((44 * 256) + 80) * 4;
        Assert.True(offRgba[idx] > 180 && offRgba[idx + 1] < 100 && offRgba[idx + 2] < 100 && offRgba[idx + 3] == 255);

        // Zero-GC steady-state frame rendering assertion.
        ZeroGcAssert.AssertZeroAllocations(() => _ = host.StepFrame(), warmupIterations: 3, measuredIterations: 10);
    }

    [Fact]
    public async Task Canvas_AutoBalancesUnclosedClips_AndSupportsRotatedCanvasAndMemoizedRebase()
    {
        var comp = new VectorStudioCanvasComponent { LeaveClipUnbalanced = true, RotateCanvas = true };
        using RaviaTestHost<VectorStudioCanvasComponent> host = RaviaTestHost.Create(
            comp,
            new RaviaTestHostOptions { LogicalWidth = 256f, LogicalHeight = 200f, EnableGpuRendering = true });

        // Must render without validation error because CommitCanvasCommands auto-balances unclosed clips.
        RgbaImage shot = await host.CaptureScreenshotAsync();
        Assert.Equal(256, shot.Width);
        Assert.Equal(200, shot.Height);

        // Memoized child component rebases CanvasCommands and CanvasPoints cleanly when parent shifts node indices.
        var parent = new MemoizedCanvasParent();
        using RaviaTestHost<MemoizedCanvasParent> memoHost = RaviaTestHost.Create(
            parent,
            new RaviaTestHostOptions { LogicalWidth = 300f, LogicalHeight = 240f, EnableGpuRendering = true });
        uint initialCmds = memoHost.Arena.CanvasCommandCount;
        uint initialPts = memoHost.Arena.CanvasPointCount;
        Assert.True(initialCmds >= 7u);
        Assert.True(initialPts >= 4u);

        parent.SiblingCounter++;
        memoHost.ComponentHost.MarkComponentDirty(memoHost.ComponentHost.RootId);
        _ = memoHost.Pump();
        Assert.Equal(initialCmds, memoHost.Arena.CanvasCommandCount);
        Assert.Equal(initialPts, memoHost.Arena.CanvasPointCount);
        Assert.True(memoHost.ComponentHost.MemoizedSubtreeHitCount > 0);
    }

    [Fact]
    public void CanvasTypes_AndDrawContextEdgeGuards_HandleValueEqualityInvalidInputsAndClipOverflow()
    {
        // CanvasPoint value equality & hashing.
        var p1 = new CanvasPoint(10f, 20f);
        var p2 = new CanvasPoint(10f, 20f);
        var p3 = new CanvasPoint(10f, 21f);
        Assert.True(p1 == p2);
        Assert.True(p1 != p3);
        Assert.True(p1.Equals((object)p2));
        Assert.False(p1.Equals("other"));
        Assert.Equal(p1.GetHashCode(), p2.GetHashCode());

        // CanvasCommand value equality, hashing & inverted opacity encoding.
        var c1 = new CanvasCommand
        {
            Op = CanvasOp.Rect,
            Flags = CanvasFlags.FillActive,
            Color = ColorToken.FromHexRgba(0xFF0000FFu),
            P0 = 1f,
            P1 = 2f,
            P2 = 30f,
            P3 = 40f,
            Aux = CanvasCommand.EncodeInvertedOpacity(0.5f),
        };
        CanvasCommand c2 = c1;
        CanvasCommand c3 = c1 with { P3 = 41f };
        Assert.True(c1 == c2);
        Assert.True(c1 != c3);
        Assert.True(c1.Equals((object)c2));
        Assert.False(c1.Equals(null));
        Assert.Equal(c1.GetHashCode(), c2.GetHashCode());
        Assert.Equal(0, CanvasCommand.EncodeInvertedOpacity(1f));
        Assert.Equal(65535, CanvasCommand.EncodeInvertedOpacity(0f));
        Assert.Equal(0, CanvasCommand.EncodeInvertedOpacity(float.NaN));

        // Must-Fail #2: NodeExt.IsDefault == false whenever CanvasCmdCount > 0 or CursorStyle != Auto.
        Assert.True(NodeExt.Default.IsDefault);
        NodeExt withCanvas = NodeExt.Default with { CanvasCmdCount = 1u };
        Assert.False(withCanvas.IsDefault);
        NodeExt withCursor = NodeExt.Default;
        withCursor.CursorStyle = CursorStyle.Crosshair;
        Assert.False(withCursor.IsDefault);

        // CanvasDrawContext guards: invalid inputs, DrawRect, closed dashed polyline, DrawImageRect, clip depth overflow & pop underflow.
        using var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(120f, 120f, 1f);
        Style rootStyle = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(120f) };
        CanvasDrawContext ctx = b.BeginCanvas(in rootStyle, out uint nodeIdx, out _, out _, componentId: 1u, stableKey: 1u);
        ColorToken white = ColorToken.FromHexRgba(0xFFFFFFFFu);

        // No-op guards (non-finite, zero size, invisible colors) + FillRect/StrokeRect/DrawRect.
        ctx.DrawRect(float.NaN, 0f, 10f, 10f, fill: white);
        ctx.DrawRect(0f, 0f, 0f, 10f, fill: white);
        ctx.DrawRect(0f, 0f, 10f, 10f, fill: default, stroke: default, strokeWidth: 0f);
        ctx.DrawRect(2f, 2f, 20f, 10f, fill: white, stroke: white, strokeWidth: 1f);
        ctx.FillRect(4f, 4f, 16f, 8f, white, radius: 2f);
        ctx.StrokeRect(4f, 4f, 16f, 8f, white, strokeWidth: 1.5f, radius: 2f);
        ctx.DrawOval(float.NaN, 0f, 10f, 10f, fill: white);
        ctx.DrawOval(0f, 0f, 10f, 10f, fill: default, stroke: default);
        ctx.DrawCircle(10f, 10f, -1f, fill: white);
        ctx.DrawLine(float.NaN, 0f, 10f, 10f, 2f, white);
        ctx.DrawDashedLine(0f, 0f, 10f, 10f, 0f, 4f, 2f, 0f, white);
        ctx.DrawDashedRect(0f, 0f, -5f, 10f, 2f, 1f, 4f, 2f, 0f, white);
        ctx.DrawPolyline([new CanvasPoint(0f, 0f)], 2f, white);
        ctx.DrawPolyline([new CanvasPoint(float.NaN, 0f), new CanvasPoint(1f, float.NaN)], 2f, white);
        ctx.DrawPolyline(
            [new CanvasPoint(1f, 1f), new CanvasPoint(20f, 1f), new CanvasPoint(20f, 20f)],
            strokeWidth: 2f,
            color: white,
            roundCapsAndJoins: false,
            closed: true,
            dashLength: 4f,
            gapLength: 2f,
            phase: 1f);

        // DrawImageRect valid + invalid guards.
        ctx.DrawImageRect(default, 0f, 0f, 10f, 10f);
        var validHandle = new ImageHandle(1u, 1u);
        ctx.DrawImageRect(validHandle, 0f, 0f, 10f, 10f, srcX: float.NaN);
        ctx.DrawImageRect(validHandle, 0f, 0f, 10f, 10f, srcX: 0.9f, srcWidth: 0f);
        ctx.DrawImageRect(validHandle, 4f, 4f, 32f, 32f, srcX: 0f, srcY: 0f, srcWidth: 0.5f, srcHeight: 0.5f, cornerRadius: 4f, opacity: 0.75f);

        // Push clips beyond MaxCanvasClipDepth (4) => truncates cleanly, then pop underflow is safe.
        ctx.PushClipRect(float.NaN, 0f, 10f, 10f);
        for (int i = 0; i < FrameArena.MaxCanvasClipDepth + 2; i++)
        {
            ctx.PushClipRect(i, i, 80f, 80f);
        }

        Assert.True(ctx.Truncated);
        for (int i = 0; i < FrameArena.MaxCanvasClipDepth + 2; i++)
        {
            ctx.PopClip();
        }

        ctx.PushClipRoundedRect(float.NaN, 0f, 10f, 10f, Corners.All(4f));
        ctx.PushClipRoundedRect(2f, 2f, 60f, 60f, Corners.All(6f));
        Assert.True(ctx.EmittedCommandCount >= 6u);

        b.CommitCanvasCommands(nodeIdx, ctx);
        b.EndCanvas();
        Assert.True(arena.CanvasCommandCount >= 4u);
        Assert.True(arena.CanvasPointCount >= 3u);
        Assert.Equal((int)arena.CanvasCommandCount, arena.ActiveCanvasCommands.Length);
        Assert.Equal((int)arena.CanvasPointCount, arena.ActiveCanvasPoints.Length);
        Assert.True(b.CanvasCommandCount >= 4u);
        Assert.True(b.CanvasPointCount >= 3u);
        Assert.False(b.TryAttachCursorStyle(ElementNode.NoneIndex, CursorStyle.Pointer));
        Assert.False(b.TryAttachCursorStyle(99999u, CursorStyle.Pointer));
        // Exercise HitTester.HitTestNodeChain out-of-bounds, empty-span, and invalid-root paths.
        Span<uint> chain = stackalloc uint[16];
        Assert.Equal(0, HitTester.HitTestNodeChain(arena, float.NaN, 0f, chain));
        Assert.Equal(0, HitTester.HitTestNodeChain(arena, 0f, 0f, Span<uint>.Empty));
        Assert.Equal(0, HitTester.HitTestNodeChain(arena, -10f, -10f, chain));
        Assert.Equal(0, HitTester.HitTestNodeChain(arena, 10f, 10f, chain, startNodeIndex: 99999u));
    }

    private static (byte R, byte G, byte B, byte A) ReadPixel(RgbaImage img, int x, int y)
    {
        int offset = ((y * img.Width) + x) * 4;
        byte[] p = img.Pixels;
        return (p[offset], p[offset + 1], p[offset + 2], p[offset + 3]);
    }
}
