using System.Runtime.CompilerServices;
using System.Text;
using Ravia.Gpu;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.M5a1TypographyRichTextSelectionTestsSupport;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M5a1TypographyRichTextSelectionTests
{
    [Fact]
    public void GpuContext_FontSyncFastPath_IsZeroGc_AndTestHostExposesOsTextScaleAndSelectedText()
    {
        using var ctx = new RaviaGpuContext();
        ctx.SyncRegisteredFontsIfNeeded(); // warmup initial epoch

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            ctx.SyncRegisteredFontsIfNeeded();
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);

        using RaviaTestHost<RichTextAndSelectionScene> testHost = RaviaTestHost.Create(new RichTextAndSelectionScene());
        testHost.OsTextScale = 1.5f;
        Assert.Equal(1.5f, testHost.OsTextScale);
        Assert.Equal(string.Empty, testHost.GetSelectedText());
    }

    [Fact]
    public void RaviaFontRegistry_FileEmbeddedPackageAndLookupEdgeCases_WorkCleanly()
    {
        Assert.Equal(RaviaFontRegistry.InheritFamilyId, RaviaFontRegistry.GetOrRegisterId(string.Empty));
        Assert.Equal(RaviaFontRegistry.DefaultSansFamilyId, RaviaFontRegistry.GetOrRegisterId("sans"));
        Assert.False(RaviaFontRegistry.RegisterBytes("", [1, 2, 3]));
        Assert.False(RaviaFontRegistry.RegisterBytes("BadEmpty", ReadOnlySpan<byte>.Empty));
        Assert.False(RaviaFontRegistry.RegisterFile("", "/nonexistent.ttf"));
        Assert.False(RaviaFontRegistry.RegisterFile("sans", "/nonexistent.ttf"));
        Assert.False(RaviaFontRegistry.RegisterEmbedded("", typeof(RaviaFontRegistry).Assembly, "x"));
        Assert.False(RaviaFontRegistry.RegisterFromAsset("MissingFam", typeof(RaviaFontRegistry).Assembly, "missing.ttf"));
        Assert.Equal(0, RaviaFontRegistry.RegisterPackage(typeof(RaviaFontRegistry).Assembly, ["", "bad-entry", "Fam|missing.ttf"]));

        string fallbackFontPath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "native", "ravia_text", "assets", "RaviaFallback-Regular.ttf"));
        Assert.True(File.Exists(fallbackFontPath), $"Expected fallback font at {fallbackFontPath}");

        string familyName = "FileMappedFallback_" + Guid.NewGuid().ToString("N");
        Assert.True(RaviaFontRegistry.RegisterFile(familyName, fallbackFontPath));
        Assert.True(RaviaFontRegistry.RegisterFile(familyName, fallbackFontPath)); // deduplicated no-op
        ushort fid = RaviaFontRegistry.TryGetId(familyName);
        Assert.NotEqual(0, fid);
        Assert.Equal(RaviaFontRegistry.InheritFamilyId, RaviaFontRegistry.TryGetId(string.Empty));
        Assert.Equal(RaviaFontRegistry.DefaultSansFamilyId, RaviaFontRegistry.TryGetId("sans-serif"));

        using var gpu = new RaviaGpuContext();
        gpu.SyncRegisteredFontsIfNeeded();

        // Exercise native HitTestTextExt and MeasureSelectionExt end-to-end
        ReadOnlySpan<byte> utf8 = "Hello Rich World"u8;
        NodeExt ext = new() { FontFamilyId = fid, LetterSpacingPx = 0.5f, IsTabularNums = true };
        RichTextSpan[] spans =
        [
            new RichTextSpan { ByteStart = 0, ByteLength = 6, LetterSpacingPx = float.NaN },
            new RichTextSpan { ByteStart = 6, ByteLength = 4, FontWeight = 700, LinkId = 7, LetterSpacingPx = float.NaN },
            new RichTextSpan { ByteStart = 10, ByteLength = 6, LetterSpacingPx = float.NaN },
        ];
        TextHitTestExtResult hit = gpu.HitTestTextExt(utf8, in ext, hasExt: true, spans, 50f, 8f, 300f, 16f, 0f, 400, noWrap: false, dpiScale: 1f, osTextScale: 1f);
        Assert.InRange(hit.ByteIndex, 0, utf8.Length);

        Span<SelectionRect> rects = stackalloc SelectionRect[8];
        int rectCount = gpu.MeasureSelectionExt(utf8, in ext, hasExt: true, spans, 0, 10, 300f, 16f, 0f, 400, noWrap: false, dpiScale: 1f, osTextScale: 1f, rects);
        Assert.True(rectCount >= 1);
        Assert.True(rects[0].Width > 0f);
    }

    [Fact]
    public void ExternalReviewRegressions_FontSyncFailureObservability_CollectibleAlcNativePurge_AndUnicodeWordRange()
    {
        // 1. RegisterFile rejects missing files immediately without poisoning RaviaFontRegistry,
        //    so callers can retry once a valid font file is present.
        string missingPath = Path.Combine(Path.GetTempPath(), $"ravia_missing_retry_{Guid.NewGuid():N}.ttf");
        string retryFam = "RetryFileFont_" + Guid.NewGuid().ToString("N");
        Assert.False(RaviaFontRegistry.RegisterFile(retryFam, missingPath));

        string fallbackSrc = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "native", "ravia_text", "assets", "RaviaFallback-Regular.ttf"));
        Assert.True(File.Exists(fallbackSrc), $"Expected fallback font at {fallbackSrc}");
        Assert.True(RaviaFontRegistry.RegisterFile(retryFam, fallbackSrc));

        // 2. Native font sync surfaces invalid-font failures without crashing or spinning at 120 Hz,
        //    and collectible-ALC unload triggers native `ravia_font_clear_custom` + replay of surviving fonts.
        using var gpuCtx = new RaviaGpuContext();
        gpuCtx.SyncRegisteredFontsIfNeeded();

        long removalBefore = RaviaFontRegistry.RemovalEpoch;
        byte[] validFallbackBytes = File.ReadAllBytes(fallbackSrc);
        WeakReference badAlcWeak = RegisterCollectibleFontForTest(
            "BadFont_" + Guid.NewGuid().ToString("N"),
            [0xDE, 0xAD, 0xBE, 0xEF, 0x00, 0x01],
            gpuCtx,
            out RaviaStatus statusDuringBad,
            out int failedDuringBad,
            out long steadyGcBytesDuringBad);

        Assert.Equal(RaviaStatus.InvalidArgument, statusDuringBad);
        Assert.True(failedDuringBad >= 1);
        Assert.Equal(0L, steadyGcBytesDuringBad);

        for (int i = 0; i < 8 && badAlcWeak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.False(badAlcWeak.IsAlive);
        Assert.True(RaviaFontRegistry.RemovalEpoch > removalBefore);

        // Syncing after collectible-ALC unload purges native custom fonts and replays only surviving valid entries!
        gpuCtx.SyncRegisteredFontsIfNeeded();
        Assert.Equal(RaviaStatus.Ok, gpuCtx.LastFontSyncStatus);
        Assert.Equal(0, gpuCtx.FailedFontSyncCount);

        // Also verify valid collectible-ALC font registers cleanly and then purges on unload.
        long removalBeforeValid = RaviaFontRegistry.RemovalEpoch;
        WeakReference validAlcWeak = RegisterCollectibleFontForTest(
            "ValidCollectible_" + Guid.NewGuid().ToString("N"),
            validFallbackBytes,
            gpuCtx,
            out RaviaStatus statusDuringValid,
            out int failedDuringValid,
            out long steadyGcBytesDuringValid);
        Assert.Equal(RaviaStatus.Ok, statusDuringValid);
        Assert.Equal(0, failedDuringValid);
        Assert.Equal(0L, steadyGcBytesDuringValid);

        for (int i = 0; i < 8 && validAlcWeak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.False(validAlcWeak.IsAlive);
        Assert.True(RaviaFontRegistry.RemovalEpoch > removalBeforeValid);
        gpuCtx.SyncRegisteredFontsIfNeeded();
        Assert.Equal(RaviaStatus.Ok, gpuCtx.LastFontSyncStatus);
        Assert.Equal(0, gpuCtx.FailedFontSyncCount);

        long gcBeforeSteady = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            gpuCtx.SyncRegisteredFontsIfNeeded();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBeforeSteady);

        // 3. Unicode-aware double-click FindWordRange: accented Latin, em-dash, NBSP, emoji, CJK + fullwidth comma (0 B GC).
        ReadOnlySpan<byte> dashUtf8 = "héllo—wörld"u8;
        SelectionAreaStateTable.FindWordRange(dashUtf8, 0, out int s, out int e);
        Assert.Equal("héllo", Encoding.UTF8.GetString(dashUtf8[s..e]));
        int emDashOffset = Encoding.UTF8.GetByteCount("héllo");
        SelectionAreaStateTable.FindWordRange(dashUtf8, emDashOffset, out s, out e);
        Assert.Equal("—", Encoding.UTF8.GetString(dashUtf8[s..e]));
        int worldOffset = emDashOffset + Encoding.UTF8.GetByteCount("—");
        SelectionAreaStateTable.FindWordRange(dashUtf8, worldOffset, out s, out e);
        Assert.Equal("wörld", Encoding.UTF8.GetString(dashUtf8[s..e]));

        ReadOnlySpan<byte> nbspUtf8 = "foo\u00A0bar"u8;
        SelectionAreaStateTable.FindWordRange(nbspUtf8, 1, out s, out e);
        Assert.Equal("foo", Encoding.UTF8.GetString(nbspUtf8[s..e]));
        SelectionAreaStateTable.FindWordRange(nbspUtf8, 3, out s, out e);
        Assert.Equal("\u00A0", Encoding.UTF8.GetString(nbspUtf8[s..e]));

        ReadOnlySpan<byte> emojiUtf8 = "photos📸"u8;
        SelectionAreaStateTable.FindWordRange(emojiUtf8, 2, out s, out e);
        Assert.Equal("photos", Encoding.UTF8.GetString(emojiUtf8[s..e]));
        SelectionAreaStateTable.FindWordRange(emojiUtf8, 6, out s, out e);
        Assert.Equal("📸", Encoding.UTF8.GetString(emojiUtf8[s..e]));

        ReadOnlySpan<byte> cjkUtf8 = "hello你好，世界"u8;
        SelectionAreaStateTable.FindWordRange(cjkUtf8, 0, out s, out e);
        Assert.Equal("hello", Encoding.UTF8.GetString(cjkUtf8[s..e]));
        int cjkStart = Encoding.UTF8.GetByteCount("hello");
        SelectionAreaStateTable.FindWordRange(cjkUtf8, cjkStart, out s, out e);
        Assert.Equal("你好", Encoding.UTF8.GetString(cjkUtf8[s..e]));
        int commaStart = cjkStart + Encoding.UTF8.GetByteCount("你好");
        SelectionAreaStateTable.FindWordRange(cjkUtf8, commaStart, out s, out e);
        Assert.Equal("，", Encoding.UTF8.GetString(cjkUtf8[s..e]));
        int worldCjkStart = commaStart + Encoding.UTF8.GetByteCount("，");
        SelectionAreaStateTable.FindWordRange(cjkUtf8, worldCjkStart, out s, out e);
        Assert.Equal("世界", Encoding.UTF8.GetString(cjkUtf8[s..e]));

        // Zero-GC steady-state guarantee for Unicode FindWordRange
        long gcBeforeWord = GC.GetAllocatedBytesForCurrentThread();
        int acc = 0;
        for (int i = 0; i < 64; i++)
        {
            SelectionAreaStateTable.FindWordRange(cjkUtf8, cjkStart, out int ws, out int we);
            SelectionAreaStateTable.FindWordRange(dashUtf8, emDashOffset, out int ds, out int de);
            acc += (we - ws) + (de - ds);
        }

        long gcDeltaWord = GC.GetAllocatedBytesForCurrentThread() - gcBeforeWord;
        Assert.True(acc > 0);
        Assert.Equal(0L, gcDeltaWord);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RegisterCollectibleFontForTest(
        string familyName,
        byte[] fontBytes,
        RaviaGpuContext gpuCtx,
        out RaviaStatus statusAfterSync,
        out int failedCountAfterSync,
        out long steadyGcDelta)
    {
        var alc = new CollectibleDummyAlc();
        var weak = new WeakReference(alc, trackResurrection: true);
        Assert.True(RaviaFontRegistry.RegisterBytes(familyName, fontBytes, alc));
        gpuCtx.SyncRegisteredFontsIfNeeded();
        statusAfterSync = gpuCtx.LastFontSyncStatus;
        failedCountAfterSync = gpuCtx.FailedFontSyncCount;

        // Second sync without epoch change must allocate 0 B (no 120 Hz retry storm even on invalid bytes)
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 16; i++)
        {
            gpuCtx.SyncRegisteredFontsIfNeeded();
        }

        steadyGcDelta = GC.GetAllocatedBytesForCurrentThread() - before;
        alc.Unload();
        return weak;
    }
}
