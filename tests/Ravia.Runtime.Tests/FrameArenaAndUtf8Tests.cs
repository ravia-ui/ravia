using System.Globalization;
using System.Text;
using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class FrameArenaAndUtf8Tests
{
    [Fact]
    public void PingPongUtf8AndSiblingLinks_HandleNestingAndOverflowSafely()
    {
        using var arena = new FrameArena();

        // Frame 1 uses half 0, Frame 2 uses half 1, Frame 3 flips back to half 0.
        _ = arena.BeginFrame(800f, 600f, 2f);
        Assert.Equal(0, arena.ActiveHalfIndex);
        _ = arena.BeginFrame(800f, 600f, 2f);
        Assert.Equal(1, arena.ActiveHalfIndex);

        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        try
        {
            // Force comma decimal culture to prove ArenaInterpolatedStringHandler always uses InvariantCulture.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

            FrameBuilder b = arena.BeginFrame(960f, 620f, 1.5f);
            Assert.Equal(0, arena.ActiveHalfIndex);

            uint root = b.OpenCol(Style.Default with { Direction = FlexDirection.Row });
            uint header = b.OpenRow(Style.Default with { Direction = FlexDirection.Column });
            uint t1 = b.Text(Style.Default, "Literal"u8);
            string? nullableStr = "Str";
            ReadOnlySpan<char> charSpan = "Span".AsSpan();
            ReadOnlySpan<byte> utf8Span = "Utf8"u8;
            uint t2 = b.Text(Style.Default, $"{nullableStr}|{charSpan}|{utf8Span}|{1.25f:F2}|{42}");
            b.CloseRow();

            uint body = b.Box(Style.Default);
            b.CloseCol();

            Assert.Equal(0, b.Depth);
            Assert.False(b.Truncated);
            Assert.Equal(5u, arena.NodeCount);
            Assert.Equal(root, arena.RootNodeIndex);

            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            // OpenCol / OpenRow force Flexbox direction regardless of passed style.
            Assert.Equal(FlexDirection.Column, nodes[(int)root].Style.Direction);
            Assert.Equal(FlexDirection.Row, nodes[(int)header].Style.Direction);

            // O(1) sibling linking verification.
            Assert.Equal(header, nodes[(int)root].FirstChildIndex);
            Assert.Equal(2u, nodes[(int)root].ChildCount);
            Assert.Equal(body, nodes[(int)header].NextSiblingIndex);
            Assert.Equal(ElementNode.NoneIndex, nodes[(int)body].NextSiblingIndex);

            Assert.Equal(t1, nodes[(int)header].FirstChildIndex);
            Assert.Equal(t2, nodes[(int)t1].NextSiblingIndex);
            Assert.Equal(ElementNode.NoneIndex, nodes[(int)t2].NextSiblingIndex);

            string decoded1 = Encoding.UTF8.GetString(arena.GetNodeUtf8Text(in nodes[(int)t1]));
            string decoded2 = Encoding.UTF8.GetString(arena.GetNodeUtf8Text(in nodes[(int)t2]));
            Assert.Equal("Literal", decoded1);
            Assert.Equal("Str|Span|Utf8|1.25|42", decoded2);
            Assert.True(arena.ActiveUtf8Bytes.Length >= decoded1.Length + decoded2.Length);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }

        // UTF-8 slab overflow rollback test: partial writes must never remain committed.
        {
            FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
            _ = b.OpenCol(Style.Default);
            byte[] largeChunk = new byte[(FrameArena.Utf8CapacityBytes - 10_000) / 2];
            Array.Fill(largeChunk, (byte)'A');
            uint ok1 = b.Text(Style.Default, largeChunk);
            uint ok2 = b.Text(Style.Default, largeChunk);
            Assert.NotEqual(ElementNode.NoneIndex, ok1);
            Assert.NotEqual(ElementNode.NoneIndex, ok2);

            uint cursorBeforeOverflow = b.Utf8ByteCount;
            // Remaining ~10,000 bytes; appending 20,000 bytes exceeds Utf8CapacityBytes and must roll back cleanly.
            string overflowPayload = new('B', 20_000);
            uint overflowNode = b.Text(Style.Default, $"prefix-{overflowPayload}-suffix");
            Assert.Equal(ElementNode.NoneIndex, overflowNode);
            Assert.True(b.Truncated);
            Assert.Equal(cursorBeforeOverflow, b.Utf8ByteCount);
            Assert.Equal(cursorBeforeOverflow, arena.Utf8ByteCount);

            // Direct byte span overflow also rolls back cleanly.
            uint spanOverflow = b.Text(Style.Default, largeChunk);
            Assert.Equal(ElementNode.NoneIndex, spanOverflow);
            Assert.Equal(cursorBeforeOverflow, b.Utf8ByteCount);
            b.CloseCol();
        }

        // Secondary root rejection: only 1 root container/node is permitted at depth 0.
        {
            FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
            uint firstRoot = b.OpenCol(Style.Default);
            b.CloseCol();
            Assert.Equal(0u, firstRoot);

            Assert.Equal(ElementNode.NoneIndex, b.Box(Style.Default));
            Assert.Equal(ElementNode.NoneIndex, b.Text(Style.Default, "orphan"u8));
            Assert.Equal(ElementNode.NoneIndex, b.Text(Style.Default, $"orphan {1}"));
            Assert.Equal(ElementNode.NoneIndex, b.OpenRow(Style.Default));
            Assert.Equal(ElementNode.NoneIndex, b.Box(Style.Default));
            b.CloseRow(); // Balanced close on skipped secondary root must not throw.
            Assert.True(b.Truncated);
            Assert.Equal(1u, arena.NodeCount);
            Assert.Equal(0u, arena.Utf8ByteCount);
        }

        // Balanced > MaxNodes container overflow test (root + 4095 children = 4096, plus overflowed subtree).
        {
            FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
            Assert.NotEqual(ElementNode.NoneIndex, b.OpenCol(Style.Default));
            for (int i = 1; i < FrameArena.MaxNodes; i++)
            {
                Assert.NotEqual(ElementNode.NoneIndex, b.Box(Style.Default));
            }

            Assert.Equal(ElementNode.NoneIndex, b.Box(Style.Default));
            Assert.Equal(ElementNode.NoneIndex, b.Text(Style.Default, "ignored"u8));
            Assert.Equal(ElementNode.NoneIndex, b.Text(Style.Default, $"ignored {1}"));
            // Overflowed container open/child/close stays balanced and leaves parent open.
            Assert.Equal(ElementNode.NoneIndex, b.OpenRow(Style.Default));
            Assert.Equal(ElementNode.NoneIndex, b.Box(Style.Default));
            Assert.Equal(ElementNode.NoneIndex, b.Text(Style.Default, "skipped-child"u8));
            b.CloseRow();
            Assert.Equal(1, b.Depth);
            b.CloseCol();
            Assert.Equal(0, b.Depth);
            Assert.True(b.Truncated);
            Assert.Equal((uint)FrameArena.MaxNodes, arena.NodeCount);
            Assert.Equal(0u, arena.Utf8ByteCount);
        }

        // Balanced 70-deep OpenCol + 70 CloseCol overflow test (MaxDepth = 64).
        {
            FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
            for (int i = 0; i < 70; i++)
            {
                uint id = b.OpenCol(Style.Default);
                if (i < FrameBuilder.MaxDepth)
                {
                    Assert.NotEqual(ElementNode.NoneIndex, id);
                }
                else
                {
                    Assert.Equal(ElementNode.NoneIndex, id);
                }
            }

            // Emissions inside skipped overflow depth are ignored cleanly without allocating UTF-8.
            Assert.Equal(ElementNode.NoneIndex, b.Box(Style.Default));
            Assert.Equal(ElementNode.NoneIndex, b.Text(Style.Default, "deep-skipped"u8));
            Assert.Equal(ElementNode.NoneIndex, b.Text(Style.Default, $"deep-skipped {70}"));
            Assert.True(b.Truncated);
            Assert.Equal(FrameBuilder.MaxDepth, b.Depth);

            for (int i = 0; i < 70; i++)
            {
                b.CloseCol();
            }

            Assert.Equal(0, b.Depth);
            Assert.Equal((uint)FrameBuilder.MaxDepth, arena.NodeCount);
            Assert.Equal(0u, arena.Utf8ByteCount);

            Assert.Throws<InvalidOperationException>(() =>
            {
                FrameBuilder empty = arena.BeginFrame(100f, 100f, 1f);
                empty.CloseRow();
            });
        }
    }

    [Fact]
    public void FrameArena_ValidatesArgumentsAndDisposal()
    {
        var arena = new FrameArena();
        Assert.Throws<ArgumentOutOfRangeException>(() => arena.BeginFrame(-1f, 100f, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => arena.BeginFrame(100f, float.NaN, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => arena.BeginFrame(100f, 100f, 0f));

        FrameBuilder b = arena.BeginFrame(100f, 100f, 1f);
        uint n = b.Box(Style.Default);
        Assert.Empty(arena.GetNodeUtf8Text(in arena.ActiveNodes[(int)n]).ToArray());
        Assert.Equal(1, arena.ActiveLayoutBoxes.Length);

        // Starting a new frame invalidates any previous FrameBuilder generation cleanly.
        FrameBuilder bNext = arena.BeginFrame(100f, 100f, 1f);
        InvalidOperationException? staleEx = null;
        try
        {
            _ = b.Box(Style.Default);
        }
        catch (InvalidOperationException ex)
        {
            staleEx = ex;
        }

        Assert.NotNull(staleEx);

        // Uninitialized default(FrameBuilder) also rejects writes safely without NullReferenceException.
        FrameBuilder uninit = default;
        InvalidOperationException? uninitEx = null;
        try
        {
            _ = uninit.Text(Style.Default, $"val={42}");
        }
        catch (InvalidOperationException ex)
        {
            uninitEx = ex;
        }

        Assert.NotNull(uninitEx);

        // Passing default(ArenaInterpolatedStringHandler) must throw rather than rewinding _utf8ByteCount to 0.
        bNext.OpenCol(Style.Default);
        _ = bNext.Text(Style.Default, "first"u8);
        Assert.Equal(5u, bNext.Utf8ByteCount);
        InvalidOperationException? defaultHandlerEx = null;
        try
        {
            _ = bNext.Text(Style.Default, default(ArenaInterpolatedStringHandler));
        }
        catch (InvalidOperationException ex)
        {
            defaultHandlerEx = ex;
        }

        Assert.NotNull(defaultHandlerEx);
        Assert.Equal(5u, bNext.Utf8ByteCount);

        // Re-entrant text emission inside an interpolated hole must NOT clobber the inner node's UTF-8 bytes
        // on subsequent outer Append* calls, and must throw InvalidOperationException.
        static int EmitReentrantInner(ref FrameBuilder innerBuilder)
        {
            _ = innerBuilder.Text(Style.Default, "INNER_INTACT"u8);
            return 1;
        }

        InvalidOperationException? reentrantEx = null;
        try
        {
            _ = bNext.Text(Style.Default, $"prefix-{EmitReentrantInner(ref bNext)}-suffix");
        }
        catch (InvalidOperationException ex)
        {
            reentrantEx = ex;
        }

        Assert.NotNull(reentrantEx);
        Assert.Equal("INNER_INTACT"u8.ToArray(), arena.GetNodeUtf8Text(in arena.ActiveNodes[2]).ToArray());

        // Mid-interpolation arena disposal must abort remaining Append* writes without UAF and throw ObjectDisposedException.
        int DisposeMidInterpolation()
        {
            arena.Dispose();
            return 7;
        }

        ObjectDisposedException? midDisposeEx = null;
        try
        {
            _ = bNext.Text(Style.Default, $"head-{DisposeMidInterpolation()}-tail");
        }
        catch (ObjectDisposedException ex)
        {
            midDisposeEx = ex;
        }

        Assert.NotNull(midDisposeEx);

        arena.Dispose(); // Idempotent

        // Disposing FrameArena invalidates any live FrameBuilder/interpolated handler (zero UAF).
        ObjectDisposedException? uafEx = null;
        try
        {
            _ = bNext.Text(Style.Default, $"disposed={99}");
        }
        catch (ObjectDisposedException ex)
        {
            uafEx = ex;
        }

        Assert.NotNull(uafEx);
        Assert.Throws<ObjectDisposedException>(() => arena.BeginFrame(100f, 100f, 1f));
        Assert.Throws<ObjectDisposedException>(() => arena.BuildPacket());
    }

    [Fact]
    public void FrameArena_RippleCapacityCapAndPingPongReset()
    {
        Assert.Equal(318_464, FrameArena.Utf8CapacityBytes);
        using var arena = new FrameArena();

        FrameBuilder b1 = arena.BeginFrame(200f, 100f, 1f);
        uint root = b1.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f) });
        Assert.Equal(0u, root);

        // Out-of-bounds target node is rejected cleanly.
        Assert.False(b1.EmitRipple(new RippleEffect(99u, 0.5f, 0.5f, 20f, 0.2f, 0f, ColorToken.FromTheme(ThemeColorId.Accent))));

        for (int i = 0; i < FrameArena.MaxRipples; i++)
        {
            Assert.True(b1.EmitRipple(new RippleEffect(root, 0.5f, 0.5f, 10f + i, 0.2f, 0f, ColorToken.FromTheme(ThemeColorId.Accent))));
        }

        // 65th ripple is rejected cleanly (never overflows slab).
        Assert.False(b1.EmitRipple(new RippleEffect(root, 0.5f, 0.5f, 99f, 0.2f, 0f, ColorToken.FromTheme(ThemeColorId.Accent))));
        Assert.Equal((uint)FrameArena.MaxRipples, arena.RippleCount);
        Assert.Equal(FrameArena.MaxRipples, arena.ActiveRipples.Length);

        // Next frame flips ping-pong half and resets RippleCount to 0.
        int half1 = arena.ActiveHalfIndex;
        _ = arena.BeginFrame(200f, 100f, 1f);
        Assert.NotEqual(half1, arena.ActiveHalfIndex);
        Assert.Equal(0u, arena.RippleCount);
        Assert.Equal(0, arena.ActiveRipples.Length);
    }
}
