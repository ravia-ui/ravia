using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class M5b1CanvasTests
{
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
}
