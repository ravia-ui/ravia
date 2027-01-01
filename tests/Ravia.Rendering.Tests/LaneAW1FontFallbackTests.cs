using System.Runtime.InteropServices;
using System.Text;
using Ravia.Gpu;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAW1FontFallbackTests
{
    private sealed class AsciiOnlyComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                GapRow = 6f,
                Padding = Edges.All(12f),
                Width = Dimension.Px(400f),
                Height = Dimension.Px(200f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            Style textStyle = Style.Default with
            {
                FontSize = 16f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.Text(in textStyle, "Hello Ravia UI ASCII 0123456789"u8, selfId.Value, 2u);
            b.CloseCol();
        }
    }

    private sealed class GlobalScriptsComponent : RaviaComponent
    {
        public bool Italic { get; set; }
        public ushort Weight { get; set; } = 400;
        public bool IncludeUnmappedPua { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                GapRow = 6f,
                Padding = Edges.All(12f),
                Width = Dimension.Px(480f),
                Height = Dimension.Px(340f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in root, selfId.Value, 10u);

            Style s = Style.Default with
            {
                FontSize = 16f,
                FontWeight = Weight,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            NodeExt ext = new() { IsItalic = Italic };

            _ = b.Text(in s, in ext, "日本語 · こんにちは世界"u8, selfId.Value, 11u);
            _ = b.Text(in s, in ext, "中文 · 你好世界 / 繁體中文"u8, selfId.Value, 12u);
            _ = b.Text(in s, in ext, "한국어 · 안녕하세요 세계"u8, selfId.Value, 13u);
            _ = b.Text(in s, in ext, "العربية · مرحبا بالعالم"u8, selfId.Value, 14u);
            _ = b.Text(in s, in ext, "עברית · שלום עולם"u8, selfId.Value, 15u);
            _ = b.Text(in s, in ext, "Кириллица · Привет, мир"u8, selfId.Value, 16u);
            _ = b.Text(in s, in ext, "हिन्दी · नमस्ते दुनिया"u8, selfId.Value, 17u);
            _ = b.Text(in s, in ext, "ไทย · สวัสดีชาวโลก"u8, selfId.Value, 18u);

            if (IncludeUnmappedPua)
            {
                _ = b.Text(in s, in ext, "PUA \uE000 \u0378"u8, selfId.Value, 19u);
            }

            b.CloseCol();
        }
    }

    private static int CountNonBackgroundPixels(ReadOnlySpan<byte> rgba, byte bgR, byte bgG, byte bgB)
    {
        int count = 0;
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            if (Math.Abs(rgba[i] - bgR) > 10 ||
                Math.Abs(rgba[i + 1] - bgG) > 10 ||
                Math.Abs(rgba[i + 2] - bgB) > 10)
            {
                count++;
            }
        }

        return count;
    }

    private static byte[] RenderSingleScriptRgba8(
        RaviaGpuContext ctx,
        RaviaHeadlessRenderer renderer,
        FrameArena arena,
        ReadOnlySpan<byte> utf8Text,
        ushort fontWeight = 400,
        bool italic = false,
        ushort fontFamilyId = 0)
    {
        FrameBuilder b = arena.BeginFrame(320f, 80f, 1f);
        Style root = Style.Default with
        {
            Direction = FlexDirection.Column,
            Padding = Edges.All(12f),
            Width = Dimension.Px(320f),
            Height = Dimension.Px(80f),
            Background = ColorToken.FromRgba(10, 14, 20, 255),
        };
        _ = b.OpenCol(in root, 1u, 1u);

        Style textStyle = Style.Default with
        {
            FontSize = 20f,
            FontWeight = fontWeight,
            TextColor = ColorToken.FromRgba(245, 248, 255, 255),
        };
        if (italic || fontFamilyId != 0)
        {
            NodeExt ext = new() { IsItalic = italic, FontFamilyId = fontFamilyId };
            _ = b.Text(in textStyle, in ext, utf8Text, 1u, 2u);
        }
        else
        {
            _ = b.Text(in textStyle, utf8Text, 1u, 2u);
        }

        b.CloseCol();

        byte[] rgba = new byte[320 * 80 * 4];
        ThemePalette palette = ThemePalettes.Dark;
        RaviaRenderStats stats = renderer.RenderFrame(ctx, arena, in palette, rgba);
        Assert.True(stats.GlyphCount > 0, "Expected at least one rendered glyph.");
        return rgba;
    }

    [Fact]
    public void FontFallbackStats_MatchesRustAbiSizeAndEquality()
    {
        Assert.Equal(20, Marshal.SizeOf<RaviaFontFallbackStats>());

        var a = new RaviaFontFallbackStats(3, 2, 1, 2, enabled: true);
        var b = new RaviaFontFallbackStats(3, 2, 1, 2, enabled: true);
        var c = new RaviaFontFallbackStats(3, 2, 1, 2, enabled: false);

        Assert.True(a.IsEnabled);
        Assert.False(c.IsEnabled);
        Assert.Equal(a, b);
        Assert.True(a == b);
        Assert.True(a != c);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a.Equals((object)b));
        Assert.False(a.Equals("not-stats"));
    }

    [Fact]
    public void Startup_AsciiOnly_PerformsZeroOsFallbackQueries()
    {
        using var ctx = new RaviaGpuContext();
        using var renderer = new RaviaHeadlessRenderer(320, 80);
        using var arena = new FrameArena();

        RaviaFontFallbackStats initial = ctx.GetFontFallbackStats();
        Assert.Equal(0u, initial.OsQueryCount);
        Assert.Equal(0u, initial.LoadedFaceCount);
        Assert.Equal(0u, initial.NegativeCacheEntries);
        Assert.Equal(0u, initial.MappedFileCount);
        Assert.True(initial.IsEnabled);

        byte[] rgba = RenderSingleScriptRgba8(ctx, renderer, arena, "Ravia UI Startup ASCII"u8);
        Assert.True(CountNonBackgroundPixels(rgba, 10, 14, 20) > 50);

        RaviaFontFallbackStats after = ctx.GetFontFallbackStats();
        Assert.Equal(0u, after.OsQueryCount);
        Assert.Equal(0u, after.LoadedFaceCount);
        Assert.Equal(0u, after.MappedFileCount);
    }

    [Fact]
    public void GlobalScripts_RenderZeroTofu_CjkArabicHebrewCyrillicDevanagariThai()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        using var ctx = new RaviaGpuContext();
        using var disabledCtx = new RaviaGpuContext();
        disabledCtx.SetOsFontFallbackEnabled(false);
        using var renderer = new RaviaHeadlessRenderer(320, 80);
        using var arena = new FrameArena();

        (string Name, byte[] Utf8, bool PrimaryCoversOnMacOs)[] scripts =
        [
            ("Japanese", "こんにちは世界"u8.ToArray(), false),
            ("SimplifiedChinese", "你好世界"u8.ToArray(), false),
            ("TraditionalChinese", "繁體中文"u8.ToArray(), false),
            ("Korean", "안녕하세요"u8.ToArray(), false),
            ("Arabic", "مرحبا بالعالم"u8.ToArray(), false),
            ("Hebrew", "שלום עולם"u8.ToArray(), false),
            ("Cyrillic", "Привет мир"u8.ToArray(), true),
            ("Devanagari", "नमस्ते दुनिया"u8.ToArray(), false),
            ("Thai", "สวัสดีชาวโลก"u8.ToArray(), false),
        ];

        foreach ((string name, byte[] utf8, bool primaryCoversOnMacOs) in scripts)
        {
            byte[] regularRgba = RenderSingleScriptRgba8(ctx, renderer, arena, utf8, 400, italic: false);
            byte[] boldRgba = RenderSingleScriptRgba8(ctx, renderer, arena, utf8, 700, italic: false);
            byte[] italicRgba = RenderSingleScriptRgba8(ctx, renderer, arena, utf8, 400, italic: true);

            Assert.True(CountNonBackgroundPixels(regularRgba, 10, 14, 20) > 25, $"{name} regular rendered insufficient ink.");
            Assert.True(CountNonBackgroundPixels(boldRgba, 10, 14, 20) > 25, $"{name} bold rendered insufficient ink.");
            Assert.True(CountNonBackgroundPixels(italicRgba, 10, 14, 20) > 25, $"{name} italic rendered insufficient ink.");

            Assert.False(boldRgba.AsSpan().SequenceEqual(regularRgba), $"{name} bold pixels matched regular pixels.");
            Assert.False(italicRgba.AsSpan().SequenceEqual(regularRgba), $"{name} italic pixels matched regular pixels.");

            if (!primaryCoversOnMacOs)
            {
                byte[] tofuRgba = RenderSingleScriptRgba8(disabledCtx, renderer, arena, utf8, 400, italic: false);
                Assert.False(
                    regularRgba.AsSpan().SequenceEqual(tofuRgba),
                    $"{name} regular pixels matched disabled-fallback .notdef tofu baseline.");
            }
        }

        RaviaFontFallbackStats stats = ctx.GetFontFallbackStats();
        Assert.True(stats.OsQueryCount > 0u);
        Assert.True(stats.LoadedFaceCount > 0u);
        Assert.True(stats.MappedFileCount > 0u);

        // RaviaOffscreenRenderer inherits lazy OS fallback automatically on its isolated context:
        // render pure non-Latin text (no ASCII separators) and assert pixels differ from tofu baseline.
        byte[] offscreenTofuRgba = RenderSingleScriptRgba8(disabledCtx, renderer, arena, "日本語مرحباไทย"u8);
        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions
        {
            Width = 320,
            Height = 80,
            DpiScale = 1f,
            Theme = ThemePalettes.Dark,
        });
        byte[] offscreenRgba = new byte[320 * 80 * 4];
        RaviaRenderStats offStats = offscreen.RenderToRgba8((ref FrameBuilder b) =>
        {
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(320f),
                Height = Dimension.Px(80f),
                Padding = Edges.All(12f),
                Background = ColorToken.FromRgba(10, 14, 20, 255),
            };
            _ = b.OpenCol(in root, 1u, 1u);
            Style ts = Style.Default with
            {
                FontSize = 20f,
                TextColor = ColorToken.FromRgba(245, 248, 255, 255),
            };
            _ = b.Text(in ts, "日本語مرحباไทย"u8, 1u, 2u);
            b.CloseCol();
        }, offscreenRgba);
        Assert.True(offStats.GlyphCount > 0);
        Assert.True(CountNonBackgroundPixels(offscreenRgba, 10, 14, 20) > 25);
        Assert.False(
            offscreenRgba.AsSpan().SequenceEqual(offscreenTofuRgba),
            "Offscreen pure non-Latin render matched disabled-fallback tofu baseline.");
    }

    [Fact]
    public void SteadyState_GlobalScriptsAndUnmappedPua_AllocatesZeroBytesGc()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        using RaviaTestHost<GlobalScriptsComponent> host = RaviaTestHost.Create(
            new GlobalScriptsComponent { IncludeUnmappedPua = true },
            new RaviaTestHostOptions
            {
                LogicalWidth = 480f,
                LogicalHeight = 340f,
                UseDeterministicTestFont = false,
                EnableGpuRendering = true,
            });

        RaviaFontFallbackStats settled = host.GpuContext.GetFontFallbackStats();
        Assert.True(settled.LoadedFaceCount > 0u);
        Assert.True(settled.NegativeCacheEntries >= 2u);
        uint queriesBefore = settled.OsQueryCount;

        host.AssertSteadyStateZeroGc();

        RaviaFontFallbackStats after = host.GpuContext.GetFontFallbackStats();
        Assert.Equal(queriesBefore, after.OsQueryCount);
    }

    [Fact]
    public void DeterministicTestFont_ZeroOsCallsForLatin_AndDisablePurgesLoadedFaces()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        // 1) RaviaTestHost with UseDeterministicTestFont = true on ASCII scene: 0 OS fallback calls.
        using (RaviaTestHost<AsciiOnlyComponent> asciiHost = RaviaTestHost.Create(
                   new AsciiOnlyComponent(),
                   new RaviaTestHostOptions
                   {
                       LogicalWidth = 400f,
                       LogicalHeight = 200f,
                       UseDeterministicTestFont = true,
                       EnableGpuRendering = true,
                   }))
        {
            RaviaFontFallbackStats asciiStats = asciiHost.GpuContext.GetFontFallbackStats();
            Assert.Equal(0u, asciiStats.OsQueryCount);
            Assert.Equal(0u, asciiStats.LoadedFaceCount);
            asciiHost.AssertSteadyStateZeroGc();
        }

        // 2) RaviaTestHost with UseDeterministicTestFont = true on Italic Global Scripts:
        //    RaviaGoldenSans has only Regular/Bold (no Italic), verifying italic fallback works cleanly.
        using (RaviaTestHost<GlobalScriptsComponent> globalHost = RaviaTestHost.Create(
                   new GlobalScriptsComponent { Italic = true },
                   new RaviaTestHostOptions
                   {
                       LogicalWidth = 480f,
                       LogicalHeight = 340f,
                       UseDeterministicTestFont = true,
                       EnableGpuRendering = true,
                   }))
        {
            RaviaFontFallbackStats loaded = globalHost.GpuContext.GetFontFallbackStats();
            Assert.True(loaded.LoadedFaceCount > 0u);
            Assert.True(loaded.OsQueryCount > 0u);

            // Disabling OS fallback purges all loaded OS fallback faces from fontdb.
            globalHost.GpuContext.SetOsFontFallbackEnabled(false);
            RaviaFontFallbackStats disabled = globalHost.GpuContext.GetFontFallbackStats();
            Assert.False(disabled.IsEnabled);
            Assert.Equal(0u, disabled.LoadedFaceCount);
            Assert.Equal(0u, disabled.MappedFileCount);

            // Re-enabling works cleanly.
            globalHost.GpuContext.SetOsFontFallbackEnabled(true);
            Assert.True(globalHost.GpuContext.GetFontFallbackStats().IsEnabled);
        }

        // 3) Pixel proof that SetOsFontFallbackEnabled(false) purges already-loaded faces in fontdb:
        //    re-rendering "こんにちは" after disabling must match a fresh disabled-context tofu baseline.
        using var renderer = new RaviaHeadlessRenderer(320, 80);
        using var arena = new FrameArena();
        using var tofuCtx = new RaviaGpuContext();
        tofuCtx.SetOsFontFallbackEnabled(false);
        byte[] tofuBaseline = RenderSingleScriptRgba8(tofuCtx, renderer, arena, "こんにちは"u8);

        using var liveCtx = new RaviaGpuContext();
        byte[] enabledRgba = RenderSingleScriptRgba8(liveCtx, renderer, arena, "こんにちは"u8);
        Assert.False(enabledRgba.AsSpan().SequenceEqual(tofuBaseline));

        liveCtx.SetOsFontFallbackEnabled(false);
        byte[] afterDisableRgba = RenderSingleScriptRgba8(liveCtx, renderer, arena, "こんにちは"u8);
        Assert.True(
            afterDisableRgba.AsSpan().SequenceEqual(tofuBaseline),
            "Re-rendering Japanese after SetOsFontFallbackEnabled(false) did not revert to tofu baseline.");
        Assert.False(afterDisableRgba.AsSpan().SequenceEqual(enabledRgba));
    }

    [Fact]
    public void CaretAndMultiline_NonLatinFallback_MonotonicAndCacheCoherent()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        using var ctx = new RaviaGpuContext();
        byte[] jpUtf8 = Encoding.UTF8.GetBytes("こんにちは世界");

        float prev = 0f;
        int offset = 0;
        foreach (Rune rune in "こんにちは世界".EnumerateRunes())
        {
            offset += rune.Utf8SequenceLength;
            float x = ctx.MeasureCaretX(jpUtf8, offset, 16f, 0f, 400, 1f);
            Assert.True(x > prev, $"Caret X not strictly increasing at UTF-8 offset {offset}: {x} <= {prev}");
            prev = x;
        }

        Assert.True(ctx.GetFontFallbackStats().LoadedFaceCount > 0u);

        byte[] multiUtf8 = Encoding.UTF8.GetBytes("नमस्ते दुनिया\nสวัสดีชาวโลก");
        MultilineCaretMetrics start = ctx.MeasureMultilineCaret(multiUtf8, 0, 200f, 16f, 0f, 400, 1f);
        MultilineCaretMetrics end = ctx.MeasureMultilineCaret(multiUtf8, multiUtf8.Length, 200f, 16f, 0f, 400, 1f);
        Assert.True(end.VisualLineIndex >= 1u);
        Assert.True(end.Y > start.Y);
        Assert.True(end.X > 0f);

        RaviaFontFallbackStats statsA = ctx.GetFontFallbackStats();
        RaviaFontFallbackStats statsB = statsA;
        Assert.True(statsA == statsB && !(statsA != statsB) && statsA.Equals((object)statsB));
        Assert.Equal(statsA.GetHashCode(), statsB.GetHashCode());

        RaviaDecodedImageInfo imgA = default;
        RaviaDecodedImageInfo imgB = default;
        Assert.True(imgA == imgB && !(imgA != imgB) && imgA.Equals((object)imgB) && imgA.GetHashCode() == imgB.GetHashCode());

        RaviaImageCacheStats cacheA = default;
        RaviaImageCacheStats cacheB = cacheA;
        Assert.True(cacheA == cacheB && !(cacheA != cacheB) && cacheA.Equals((object)cacheB) && cacheA.GetHashCode() == cacheB.GetHashCode());
    }
}
