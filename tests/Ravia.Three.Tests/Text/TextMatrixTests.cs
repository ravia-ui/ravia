using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Ravia.Host;
using Ravia.Testing;
using Ravia.Three.Interop;
using Ravia.Three.SdfText;
using Ravia.Three.Tests.Components;
using Ravia.Three.Tests.Rendering;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Three.Tests.Text;

/// <summary>M10d F3b-5 must-fail matrix: order, fonts, emoji, budgets, buttons and a golden.</summary>
public sealed class TextMatrixTests(ITestOutputHelper output)
{
    private static CanvasTestRig<TextScene> Mount(TextScene page)
    {
        var rig = new CanvasTestRig<TextScene>(page, 200, 200, textService: true) { UnmountOnDispose = true };
        rig.RunUntilIdle();
        return rig;
    }

    private static int Count(CanvasTestRig<TextScene> rig, Func<byte, byte, byte, bool> match)
    {
        int count = 0;
        byte[] pixels = rig.Harness.Pixels;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            count += match(pixels[i], pixels[i + 1], pixels[i + 2]) ? 1 : 0;
        }

        return count;
    }

    private static int White(CanvasTestRig<TextScene> rig) => Count(rig, static (r, g, b) => r > 200 && g > 200 && b > 200);

    private static int Yellow(CanvasTestRig<TextScene> rig) => Count(rig, static (r, g, b) => r > 170 && g > 110 && b < 110);

    private static void Redraw(CanvasTestRig<TextScene> rig)
    {
        rig.Page.Canvas!.State!.Invalidate();
        rig.RunUntilIdle();
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 0, true)]
    [InlineData(1, -1, false)]
    [InlineData(-1, 1, true)]
    public void RenderOrderAndGroupOrderWorkAsInThreeJs(int order, int groupOrder, bool visible)
    {
        // The cover is nearer and writes no depth: only what is drawn after it can be seen.
        var page = new TextScene { Cover = true, Order = order, GroupOrder = groupOrder };
        using var rig = Mount(page);
        Assert.Equal(visible, White(rig) > 300);
    }

    [Fact]
    public void ObjectChangesReachThePageMeshes()
    {
        var page = new TextScene();
        using var rig = Mount(page);
        page.Label!.Object.Layers.Set(5);
        Redraw(rig);
        Assert.Equal(0, White(rig));
        page.Label.Object.Layers.Set(0);
        page.Label.Object.FrustumCulled = false;
        Redraw(rig);
        Assert.True(White(rig) > 300);
        Assert.False(page.Label.Object.Children[0].FrustumCulled);
    }

    [MacOsGoldenTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmojiKeepItsColoursAndNeedsOneCanvasFrame(bool never)
    {
        var page = new TextScene { Value = "😀", Tint = new Color(0, 0, 1), Loop = never ? FrameLoop.Never : FrameLoop.Demand };
        using var rig = Mount(page);
        if (never)
        {
            Assert.Equal(0, Yellow(rig));
            page.Canvas!.State!.Advance(16);
            rig.Frame();
        }

        Assert.InRange(Yellow(rig), 300, 3000);
        Assert.Equal(0, Count(rig, static (r, g, b) => b > 150 && r < 80 && g < 80));
    }

    [Fact]
    public void ManyMissingCharactersStopAfterAFewRetries()
    {
        var page = new TextScene { Value = string.Concat(Enumerable.Range(0xE100, 40).Select(static c => (char)c)) };
        using var rig = Mount(page);
        SdfTextStore store = page.Canvas!.State!.Texts!;
        Assert.True(rig.IsIdle);
        Assert.InRange(store.Runs, 1, SdfTextStore.MaxRetries + 2);
        int runs = store.Runs;
        Redraw(rig);
        Assert.Equal(runs, store.Runs);
    }

    [Fact]
    public void AGlyphLargerThanAPageKeepsThePreviousText()
    {
        string family = "Huge " + Guid.NewGuid().ToString("N");
        byte[] font = GoldenFont();

        // The font's units per em (head table, offset 18) become 64, so its letters are many times larger.
        int tables = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        int head = Enumerable.Range(0, tables).Select(static i => 12 + (i * 16)).Single(at => font.AsSpan(at, 4).SequenceEqual("head"u8));
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan((int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(head + 8)) + 18), 64);

        // Its own name too: the UI finds a registered font by the name inside the file.
        Rename(font, "Golden"u8, "Bigger"u8);
        Rename(font, Encoding.BigEndianUnicode.GetBytes("Golden"), Encoding.BigEndianUnicode.GetBytes("Bigger"));
        Assert.True(RaviaFontRegistry.RegisterBytes(family, font));

        var page = new TextScene();
        using var rig = Mount(page);
        int white = White(rig);
        page.Set(p => (p.Family, p.Value) = (family, "M"));
        rig.RunUntilIdle();
        Assert.Equal((SdfTextError.GlyphTooLarge, white), (page.Label!.Drawn.Error, White(rig)));
        Assert.True(rig.IsIdle);
        page.Set(static p => (p.Family, p.Value) = (null, "HHHH"));
        rig.RunUntilIdle();
        Assert.Equal((SdfTextError.None, white), (page.Label.Drawn.Error, White(rig)));
    }

    private static void Rename(Span<byte> font, ReadOnlySpan<byte> from, ReadOnlySpan<byte> to)
    {
        for (int at = font.IndexOf(from); at >= 0; at = font.IndexOf(from)) to.CopyTo(font[at..]);
    }

    private static byte[] GoldenFont()
    {
        using Stream font = typeof(RaviaGoldenFont).Assembly.GetManifestResourceStream(RaviaGoldenFont.BoldResourceName)!;
        byte[] bytes = new byte[font.Length];
        font.ReadExactly(bytes);
        return bytes;
    }

    [Fact]
    public void WithoutGpuMemoryNoBoxesAreDrawnAndTheTextReturns()
    {
        long saved = WebGPURenderer.MaxTextureBytes;
        try
        {
            WebGPURenderer.MaxTextureBytes = 1;
            var page = new TextScene { Value = "HH😀" };
            using var rig = Mount(page);
            Assert.Equal(SdfTextError.None, page.Label!.Drawn.Error);
            Assert.Equal(0, Count(rig, (r, g, b) => int.Abs(r - rig.Harness.Pixels[0]) > 8 || int.Abs(b - rig.Harness.Pixels[2]) > 8));
            WebGPURenderer.MaxTextureBytes = saved;
            Redraw(rig);
            Assert.True(White(rig) > 150);
            if (OperatingSystem.IsMacOS()) Assert.True(Yellow(rig) > 150);
        }
        finally
        {
            WebGPURenderer.MaxTextureBytes = saved;
        }
    }

    [Fact]
    public void TextWithoutGpuMemoryWakesWhenAnotherCanvasGoes()
    {
        long saved = WebGPURenderer.MaxTextureBytes;
        try
        {
            using var first = Mount(new TextScene());
            Assert.True(White(first) > 300);
            WebGPURenderer.MaxTextureBytes = first.Page.Canvas!.State!.Renderer.Info.Memory.TextureBytes;
            using var second = Mount(new TextScene());
            Assert.Equal(0, White(second));
            Assert.True(second.IsIdle);
            first.Harness.Scene.UnmountScene();
            second.RunUntilIdle();
            Assert.True(White(second) > 300);
        }
        finally
        {
            WebGPURenderer.MaxTextureBytes = saved;
        }
    }

    [MacOsGoldenFact]
    public void ANewFallbackFontRetriesTextsWithMissingGlyphs()
    {
        var page = new TextScene();
        using var rig = Mount(page);
        SdfTextStore store = page.Canvas!.State!.Texts!;
        page.Label!.Drawn.HasMissingGlyphs = true;
        page.Label.Drawn.Retries = SdfTextStore.MaxRetries;
        int runs = store.Runs;
        page.Set(static p => p.Second = "\uA997"); // Javanese: a system font that nothing has loaded yet
        rig.RunUntilIdle();
        Assert.True(store.Runs >= runs + 2, $"{store.Runs - runs} runs");
        Assert.Equal((false, 0), (page.Label.Drawn.HasMissingGlyphs, page.Label.Drawn.Retries));
        Assert.True(rig.IsIdle);
    }

    [MacOsGoldenFact]
    public void ANewFallbackFontNeedsNoExtraFrameForALaterText()
    {
        var page = new TextScene { Second = "x" };
        using var rig = Mount(page);
        var state = page.Canvas!.State!;
        page.Other!.Drawn.HasMissingGlyphs = true;
        int runs = state.Texts!.Runs;
        long frames = state.Renderer.SubmitCount;
        page.Set(static p => p.Value = "\uA997");
        rig.RunUntilIdle();
        Assert.False(page.Other.Drawn.HasMissingGlyphs);
        Assert.Equal((runs + 2, frames + 1), (state.Texts.Runs, state.Renderer.SubmitCount));
    }

    [Fact]
    public void AFailureIsReportedOnce()
    {
        var page = new TextScene { Size = -1 };
        using var messages = new StringWriter();
        using var listener = new TextWriterTraceListener(messages);
        Trace.Listeners.Add(listener);
        try
        {
            using var rig = Mount(page);
            page.Set(static p => p.Value = "other");
            rig.RunUntilIdle();
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        listener.Flush();
        Assert.Single(messages.ToString().Split('\n'), static line => line.Contains("THREE.Text", StringComparison.Ordinal));
    }

    [Fact]
    public void NativeRecordsHaveTheSizesOfTheEngine() =>
        Assert.Equal((12, 24, 32, 32), (Unsafe.SizeOf<RaviaThreeGlyphKey>(), Unsafe.SizeOf<RaviaThreeTextGlyph>(), Unsafe.SizeOf<RaviaThreeTextHeader>(), Unsafe.SizeOf<RaviaThreeTextTile>()));

    [Fact]
    public void AFontRegisteredLaterIsUsedByTheNextCanvasFrame()
    {
        string family = "Late " + Guid.NewGuid().ToString("N");
        var page = new TextScene { Family = family, Value = "Pump" };
        using var rig = Mount(page);
        SdfTextStore store = page.Canvas!.State!.Texts!;
        byte[] before = [.. rig.Harness.Pixels];
        int tiles = store.TilesDrawn;
        Assert.True(RaviaFontRegistry.RegisterBytes(family, GoldenFont()));
        Redraw(rig);
        Assert.Equal(tiles + 4, store.TilesDrawn);
        Assert.False(before.AsSpan().SequenceEqual(rig.Harness.Pixels));
    }

    [Fact]
    public void TwoCanvasesShareTheLimit()
    {
        long before = SdfTextStore.UsedBytes;
        using (var first = Mount(new TextScene()))
        {
            using (var second = Mount(new TextScene { Show = false }))
            {
                Assert.Equal(before + SdfTextPage.Bytes, SdfTextStore.UsedBytes);
                SdfTextStore store = second.Page.Canvas!.State!.EnsureTexts();
                store.LimitOverride = SdfTextStore.UsedBytes;
                second.Page.Set(static p => p.Show = true);
                second.RunUntilIdle();
                Assert.Equal(SdfTextError.NoRoom, second.Page.Label!.Drawn.Error);
                Assert.Equal(before + SdfTextPage.Bytes, SdfTextStore.UsedBytes);
                Assert.True(White(first) > 300);

                // Room released by the other canvas is seen by the next frame of this one.
                store.LimitOverride = SdfTextStore.UsedBytes;
                first.Harness.Scene.UnmountScene();
                Redraw(second);
                Assert.Equal(SdfTextError.None, second.Page.Label.Drawn.Error);
                Assert.True(White(second) > 300);
            }
        }

        Assert.Equal(before, SdfTextStore.UsedBytes);
    }

    [Fact]
    public void PagesOfATextWithoutLettersWakeAnotherCanvas()
    {
        long before = SdfTextStore.UsedBytes;
        using var first = Mount(new TextScene());
        first.Page.Set(static p => p.Value = " ");
        first.RunUntilIdle();
        Assert.Equal(before + SdfTextPage.Bytes, SdfTextStore.UsedBytes);
        using var second = Mount(new TextScene { Show = false });
        second.Page.Canvas!.State!.EnsureTexts().LimitOverride = SdfTextStore.UsedBytes;
        second.Page.Set(static p => p.Show = true);
        second.RunUntilIdle();
        Assert.Equal(SdfTextError.NoRoom, second.Page.Label!.Drawn.Error);
        first.Page.Set(static p => p.Show = false);
        first.RunUntilIdle();
        Assert.Equal(before, SdfTextStore.UsedBytes);
        Redraw(second);
        Assert.Equal(SdfTextError.None, second.Page.Label.Drawn.Error);
        Assert.True(White(second) > 300);
    }

    [Fact]
    public void LettersFreedByATextOfTheSameLengthAreUsedAfterAWhile()
    {
        var page = new TextScene { Value = "HHHH", Second = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz" };
        using var rig = Mount(page);
        rig.RunUntilIdle();
        SdfTextStore store = page.Canvas!.State!.Texts!;
        store.LimitOverride = SdfTextStore.UsedBytes;
        page.Set(static p => p.Value = "0123456789$&?#=+");
        rig.RunUntilIdle();
        Assert.Equal(SdfTextError.NoRoom, page.Label!.Drawn.Error);
        page.Set(static p => p.Second = new string('x', 52));
        rig.RunUntilIdle();
        Assert.Equal(SdfTextError.NoRoom, page.Label.Drawn.Error);
        for (int i = 0; i <= SdfTextStore.IdleFrames; i++) Redraw(rig);
        Assert.Equal(SdfTextError.None, page.Label.Drawn.Error);
    }

    [Fact]
    public void ACanvasBeyondTheSourceLimitShowsItsTextLater()
    {
        var sources = new List<ulong>();
        try
        {
            while (ThreeNative.CreateText(out ulong source) == ThreeNativeStatus.Ok) sources.Add(source);
            Assert.InRange(sources.Count, 1, 64);
            using var rig = Mount(new TextScene());
            Assert.Equal(SdfTextError.NoRoom, rig.Page.Label!.Drawn.Error);
            Assert.True(rig.IsIdle);
            foreach (ulong source in sources) _ = ThreeNative.ReleaseText(source);
            sources.Clear();
            using (Mount(new TextScene()))
            {
            }

            Redraw(rig);
            Assert.Equal(SdfTextError.None, rig.Page.Label.Drawn.Error);
        }
        finally
        {
            foreach (ulong source in sources) _ = ThreeNative.ReleaseText(source);
        }
    }

    [Fact]
    public void ATileThatDoesNotFitLeavesTheRowOpen()
    {
        var page = new SdfTextPage(color: false);
        for (int i = 0; i < 4; i++)
        {
            Assert.True(page.TryPlace(512, 100, out _, out _));
        }

        Assert.True(page.TryPlace(60, 80, out int x, out int row));
        Assert.False(page.TryPlace(480, 100, out _, out _));
        Assert.True(page.TryPlace(84, 80, out int next, out int same));
        Assert.Equal((x + 60, row), (next, same));
        page.Texture.Dispose();
    }

    [Fact]
    public void ALabelledTextIsAButtonThatFitsItsText()
    {
        var page = new TextScene();
        using var rig = Mount(page);
        var node = Assert.Single(rig.Controller.BuildAccessibilityTree().Nodes.ToArray(), static n => n.Label == "Label");
        Assert.InRange(node.Bounds.X, 10, 24);
        Assert.InRange(node.Bounds.Width, 100, 160);
        Assert.True(rig.Controller.PerformAccessibilityPress(node.ComponentId, node.StableKey, node.EventSlotId));
        Assert.Equal(1, page.Clicks);
        float wide = node.Bounds.Width;
        page.Set(static p => p.Value = "H");
        rig.RunUntilIdle();
        node = Assert.Single(rig.Controller.BuildAccessibilityTree().Nodes.ToArray(), static n => n.Label == "Label");
        Assert.InRange(node.Bounds.Width, wide * 0.15f, wide * 0.5f);

        // Between the letters' boxes nothing else is hit; on a letter the pointer finds the text.
        rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 30, 105, PointerButton.Primary));
        rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 30, 105, PointerButton.Primary));
        Assert.Equal(2, page.Clicks);
    }

    [Fact]
    public void AChangingCounterLeavesTheUiTextAloneAndIsCheap()
    {
        var page = new TextScene { Rich = "Rich text", Value = "0" };
        using var rig = Mount(page);
        byte[] ui = Line(rig);
        Assert.Contains(ui, static v => v > 150);
        SdfTextObject text = page.Label!.Drawn;
        long time = 0;
        const int Changes = 600;
        for (int i = 0; i < Changes; i++)
        {
            text.Set("n" + i, null, 1);
            long start = Stopwatch.GetTimestamp();
            _ = page.Canvas!.State!.Texts!.Update();
            time += Stopwatch.GetElapsedTime(start).Ticks;
        }

        output.WriteLine($"changed counter: {TimeSpan.FromTicks(time).TotalMicroseconds / Changes:F1} µs each (shaping, tiles, geometry)");
        page.Set(static p => p.Order = 1);
        rig.RunUntilIdle();
        Assert.Equal(ui, Line(rig));

        static byte[] Line(CanvasTestRig<TextScene> rig) => rig.Harness.Pixels[..(200 * 4 * 16)];
    }

    [MacOsGoldenFact]
    public void MatchesTheGolden()
    {
        _ = RaviaGoldenFont.EnsureRegistered();
        var page = new TextScene { Family = RaviaGoldenFont.FamilyName, Value = "Ravia 3D\nPump 42", Size = 1.8f, At = new(-4, 1, 0) };
        using var rig = Mount(page);
        string path = Path.Combine(AppContext.BaseDirectory, "Goldens", "text", "two_lines.png");
        if (Environment.GetEnvironmentVariable("RAVIA_WRITE_TEXT_GOLDEN") is { Length: > 0 } target)
        {
            byte[] opaque = [.. rig.Harness.Pixels];
            for (int i = 3; i < opaque.Length; i += 4) opaque[i] = 255;
            new RgbaImage(200, 200, opaque).SavePng(target);
            path = target;
        }

        DiffResult diff = PerceptualDiff.Compare(RgbaImage.LoadPng(path), rig.Harness.Pixels, (rig.Harness.Pixels[0], rig.Harness.Pixels[1], rig.Harness.Pixels[2]), 2);
        output.WriteLine(diff.ToString());
        Assert.True(diff.FailingRatio <= 0.005, diff.ToString());
    }
}
