using Ravia.Three.Components;
using Ravia.Three.Loaders;
using Ravia.Three.SdfText;
using Ravia.Three.Tests.Components;
using Xunit;

namespace Ravia.Three.Tests.Text;

/// <summary>M10d F3b-5: 3D text in a declarative canvas, drawn with the fonts of the UI.</summary>
public sealed class TextSceneTests
{
    private static CanvasTestRig<TextScene> Mount(TextScene page, bool service = true) =>
        new(page, 200, 200, service) { UnmountOnDispose = true };

    /// <summary>Pixels whose red, green and blue match.</summary>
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

    /// <summary>The canvas's tone mapping adds some red and blue to pure green.</summary>
    private static int Green(CanvasTestRig<TextScene> rig) => Count(rig, static (r, g, b) => g > 150 && g > r + 50 && g > b + 50);

    [Fact]
    public void TextIsDrawnOnTheBaselineAndHiddenBehindObjects()
    {
        var page = new TextScene();
        using var rig = Mount(page);
        rig.RunUntilIdle();
        Assert.Equal(SdfTextError.None, page.Label!.Drawn.Error);
        int white = White(rig);
        Assert.InRange(white, 300, 4000);
        int top = 200, bottom = 0, left = 200;
        for (int y = 0; y < 200; y++)
        {
            for (int x = 0; x < 200; x++)
            {
                if (rig.Harness.Pixel(x, y)[0] > 128)
                {
                    (top, bottom, left) = (int.Min(top, y), int.Max(bottom, y), int.Min(left, x));
                }
            }
        }

        // The origin (-4, -1) is pixel (20, 120); a capital is about 0.7 em (40 px) high.
        Assert.InRange(bottom, 118, 121);
        Assert.InRange(top, 86, 96);
        Assert.InRange(left, 20, 26);

        page.Set(static p => p.Wall = true);
        rig.RunUntilIdle();
        Assert.Equal(0, White(rig));
        Assert.True(rig.IsIdle);
    }

    [Fact]
    public void ALabelFromItsOwnFileIsDrawnInTheCanvasThatUsesIt()
    {
        var page = new PlanExample();
        using var rig = new CanvasTestRig<PlanExample>(page, 200, 200, true) { UnmountOnDispose = true };
        rig.RunUntilIdle();
        SdfTextObject drawn = page.Label!.Drawn!.Drawn;
        Assert.Equal((SdfTextError.None, 1), (drawn.Error, drawn.PagesUsed));
        Assert.Contains(rig.Harness.Pixels.Chunk(4), static p => p[1] > 150 && p[1] > p[0] + 50 && p[1] > p[2] + 50); // nothing else on the page is green
        Assert.True(rig.IsIdle);
    }

    [Fact]
    public void ColourAppliesToLettersAndTheBackSideShows()
    {
        var page = new TextScene { Tint = new Color(0, 1, 0) };
        using var rig = Mount(page);
        rig.RunUntilIdle();
        int green = Green(rig);
        Assert.InRange(green, 300, 4000);
        page.Label!.Object.Rotation.Y = MathF.PI;
        page.Set(static p => p.At = new(4, -1, 0));
        rig.RunUntilIdle();
        Assert.InRange(Green(rig), green / 2, green * 2);
    }

    [Fact]
    public void WithoutATextServiceNothingLoopsAndALateServiceIsUsed()
    {
        var page = new TextScene();
        using var rig = Mount(page, service: false);
        rig.RunUntilIdle();
        Assert.True(rig.IsIdle);
        Assert.Equal(SdfTextError.NoTextService, page.Label!.Drawn.Error);
        Assert.Equal(0, White(rig));
        rig.Harness.Scene.AttachPlatformServices(rig.Harness.Gpu, clipboard: null);
        page.Canvas!.State!.Invalidate();
        rig.RunUntilIdle();
        Assert.Equal(SdfTextError.None, page.Label.Drawn.Error);
        Assert.InRange(White(rig), 300, 4000);
    }

    [Fact]
    public void ChangedTextShrinksItsBoundsAndEmptyTextIsNoError()
    {
        var page = new TextScene();
        using var rig = Mount(page);
        rig.RunUntilIdle();
        float wide = Bounds(page);
        page.Set(static p => p.Value = "H");
        rig.RunUntilIdle();
        Assert.InRange(Bounds(page), wide * 0.15f, wide * 0.5f);
        foreach (string? empty in (string?[])["", "  \n ", null])
        {
            page.Set(p => p.Value = empty);
            rig.RunUntilIdle();
            Assert.Equal(SdfTextError.None, page.Label!.Drawn.Error);
            Assert.Equal(0, White(rig));
            Assert.Equal(0, page.Label.Drawn.PagesUsed);
            Assert.True(new Box3().SetFromObject(page.Label.Object).IsEmpty());
        }

        page.Set(static p => p.Value = "HHHH");
        rig.RunUntilIdle();
        Assert.Equal(wide, Bounds(page), 1e-3f);

        static float Bounds(TextScene page)
        {
            Box3 box = new Box3().SetFromObject(page.Label!.Object);
            return box.Max.X - box.Min.X;
        }
    }

    [Theory]
    [InlineData(4097, 'a', SdfTextError.TooLong)]
    [InlineData(1025, 'a', SdfTextError.TooLong)]
    [InlineData(1, '\ud800', SdfTextError.InvalidUtf16)]
    public void InvalidTextKeepsThePreviousOne(int length, char letter, object expected)
    {
        var page = new TextScene();
        using var rig = Mount(page);
        rig.RunUntilIdle();
        int white = White(rig);
        SdfTextStore store = page.Canvas!.State!.Texts!;
        int tiles = store.TilesDrawn;
        page.Set(p => p.Value = new string(letter, length));
        rig.RunUntilIdle();
        Assert.Equal(expected, page.Label!.Drawn.Error);
        Assert.Equal((white, tiles), (White(rig), store.TilesDrawn));
        Assert.True(rig.IsIdle);

        page.Set(static p => (p.Value, p.Size) = ("HHHH", float.NaN));
        rig.RunUntilIdle();
        Assert.Equal((SdfTextError.InvalidFontSize, white), (page.Label.Drawn.Error, White(rig)));
        page.Set(static p => p.Size = 2);
        rig.RunUntilIdle();
        Assert.Equal((SdfTextError.None, white), (page.Label.Drawn.Error, White(rig)));
    }

    [Fact]
    public void AFullStoreWaitsWithoutShaping()
    {
        var page = new TextScene { Value = "Ravia", Second = "x" };
        using var rig = Mount(page);
        rig.RunUntilIdle();
        SdfTextStore store = page.Canvas!.State!.Texts!;
        Assert.Equal(1, store.PageCount);
        store.LimitOverride = SdfTextStore.UsedBytes;

        // 95 letters at 64 px need more than one 512 px page while the first text holds its own.
        int uses = Uses(store);
        long bytes = SdfTextStore.UsedBytes;
        page.Set(static p => p.Second = string.Concat(Enumerable.Range('!', 94).Select(static c => (char)c)));
        rig.RunUntilIdle();
        Assert.Equal(SdfTextError.NoRoom, page.Other!.Drawn.Error);
        Assert.Equal(1, page.Other.Drawn.PagesUsed);
        Assert.Equal((uses, bytes), (Uses(store), SdfTextStore.UsedBytes));
        int runs = store.Runs;
        for (int i = 0; i < 5; i++)
        {
            page.Canvas.State.Invalidate();
            rig.RunUntilIdle();
        }

        Assert.Equal(runs, store.Runs);
    }

    [Fact]
    public void WaitingTextsDoNotWakeEachOther()
    {
        var page = new TextScene { Value = "HHHH", Second = "x" };
        using var rig = Mount(page);
        rig.RunUntilIdle();
        SdfTextStore store = page.Canvas!.State!.Texts!;
        store.LimitOverride = SdfTextStore.UsedBytes;
        string all = string.Concat(Enumerable.Range('!', 94).Select(static c => (char)c));
        page.Set(p => (p.Value, p.Second) = (all, all));
        rig.RunUntilIdle();
        Assert.Equal((SdfTextError.NoRoom, SdfTextError.NoRoom), (page.Label!.Drawn.Error, page.Other!.Drawn.Error));
        int runs = store.Runs;
        for (int i = 0; i < SdfTextStore.IdleFrames * 3; i++)
        {
            page.Canvas.State.Invalidate();
            rig.RunUntilIdle();
        }

        Assert.Equal(runs, store.Runs);
    }

    [Fact]
    public void RoomMadeByALaterTextInTheSameFrameIsUsed()
    {
        var page = new TextScene { Value = "HHHH", Second = "x" };
        using var rig = Mount(page);
        rig.RunUntilIdle();
        SdfTextStore store = page.Canvas!.State!.Texts!;
        page.Set(static p => p.Second = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz");
        rig.RunUntilIdle();
        Assert.Equal((SdfTextError.None, 1), (page.Other!.Drawn.Error, store.PageCount));
        store.LimitOverride = SdfTextStore.UsedBytes;
        page.Set(static p => p.Value = "0123456789$&?#=+");
        rig.RunUntilIdle();
        Assert.Equal(SdfTextError.NoRoom, page.Label!.Drawn.Error);

        // Another text that changes without getting shorter does not make the waiting one shape every time.
        int runs = store.Runs;
        for (int i = 0; i < 60; i++)
        {
            page.Set(p => p.Second = i % 2 == 0 ? "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyA" : "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyB");
            rig.RunUntilIdle();
        }

        Assert.InRange(store.Runs, runs + 60, runs + 61);
        Assert.Equal(SdfTextError.NoRoom, page.Label.Drawn.Error);

        page.Set(static p => p.Second = "x");
        rig.RunUntilIdle();
        Assert.Equal(SdfTextError.None, page.Label.Drawn.Error);
        Assert.True(rig.IsIdle);
    }

    [Fact]
    public void AFullPageThatNobodyUsesStartsAgain()
    {
        var page = new TextScene { Value = "Ravia" };
        using var rig = Mount(page);
        rig.RunUntilIdle();
        SdfTextStore store = page.Canvas!.State!.Texts!;
        store.LimitOverride = SdfTextStore.UsedBytes;

        // An emoji needs a page of the other kind; the only page holds letters that are no longer shown.
        page.Set(static p => p.Value = " ");
        rig.RunUntilIdle();
        page.Set(static p => p.Second = "😀");
        rig.RunUntilIdle();
        Assert.Equal((SdfTextError.None, 1), (page.Other!.Drawn.Error, store.PageCount));
        int slots = store.SlotCount;
        page.Set(static p => (p.Second, p.Value) = (null, "Ravia"));
        rig.RunUntilIdle();
        Assert.Equal((SdfTextError.None, slots), (page.Label!.Drawn.Error, store.SlotCount));
        Assert.True(White(rig) > 300);
    }

    private static int Uses(SdfTextStore store)
    {
        int uses = 0;
        for (int i = 0; i < store.SlotCount; i++) uses += store[i].Uses;
        return uses;
    }

    [Fact]
    public void MountingAndUnmountingReturnsEveryByte()
    {
        long bytes = SdfTextStore.UsedBytes;
        long interaction = F3Admission.Interaction.Used;
        var page = new TextScene();
        using (var rig = Mount(page))
        {
            for (int i = 0; i < 200; i++)
            {
                page.Set(p => (p.Show, p.Value) = (i % 2 == 0, "Pump " + i));
                rig.RunUntilIdle();
            }

            Assert.Equal(bytes, SdfTextStore.UsedBytes);
            page.Set(static p => p.Show = true);
            rig.RunUntilIdle();
            Assert.Equal(bytes + SdfTextPage.Bytes, SdfTextStore.UsedBytes);
        }

        Assert.Equal(bytes, SdfTextStore.UsedBytes);
        Assert.True(SpinWait.SpinUntil(() => F3Admission.Interaction.Used == interaction, TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData("idle")]
    [InlineData("colour")]
    [InlineData("counter")]
    [InlineData("transform")]
    public void WarmFramesAllocateNothing(string what)
    {
        var page = new TextScene { Value = "0123456789" };
        using var rig = Mount(page);
        rig.RunUntilIdle();
        SdfTextObject text = page.Label!.Drawn;
        ThreeState state = page.Canvas!.State!;
        string[] values = [.. Enumerable.Range(0, 10_000).Select(static i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))];
        int next = 0;
        void Cycle()
        {
            next++;
            if (what == "colour") text.SetColor(new Color(next % 2, 1, 1));
            else if (what == "counter") text.Set(values[next % values.Length], null, 2);
            else if (what == "transform") page.Label.Object.Rotation.Y = next * 0.01f;
            state.Invalidate();
            rig.Frame();
        }

        // The measured counter values are new; only their digits are known.
        for (int i = 0; i < 1_000; i++) Cycle();
        int tiles = state.Texts!.TilesDrawn;
        long submitted = state.Renderer.SubmitCount;
        int uploaded = state.Texts.Page(0).Texture.Version;
        int built = Version(page);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++) Cycle();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal((tiles, submitted + 300), (state.Texts.TilesDrawn, state.Renderer.SubmitCount));
        Assert.Equal((uploaded, what == "counter" ? built + 300 : built), (state.Texts.Page(0).Texture.Version, Version(page)));
        rig.RunUntilIdle();
        Assert.True(rig.IsIdle);

        static int Version(TextScene page) => ((Mesh)page.Label!.Object.Children[0]).Geometry.GetAttribute("position")!.Version;
    }

    [Fact]
    public void AfterDeviceLossTheTextIsDrawnAgain()
    {
        var page = new TextScene();
        using var rig = Mount(page);
        rig.RunUntilIdle();
        int white = White(rig);
        ((global::Ravia.IGpuViewport)page.Canvas!.State!.View!).OnGpuDeviceLost();
        rig.Harness.Pixels.AsSpan().Clear();
        page.Canvas.State.Invalidate();
        rig.RunUntilIdle();
        Assert.Equal(white, White(rig));
    }
}
