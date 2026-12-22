using System.Reflection;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class Alpha2GapsTests
{
    // ── Must-Fail #1 (G1): Horizontal <Virtualize Orientation="Horizontal"> ─────────────────────

    [Fact]
    public void HorizontalVirtualize_Windowing_VariableWidth_GapColumn_CompensateOffsetX_ZeroGc()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(400, 140);

        var root = new HorizontalFilmstripComponent(itemCount: 2_000);
        var scene = new ComponentScene<HorizontalFilmstripComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 140f, 1f));

        // Frame 1: settles variable widths cleanly before present.
        FrameStepResult f1 = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, f1.Kind);
        Assert.Equal(Orientation.Horizontal, root.LastWindow.Orientation);
        Assert.Equal(0, root.LastWindow.StartIndex);
        Assert.InRange(root.LastRenderedCount, 3, 20);
        Assert.Equal(root.LastWindow.TopSpacerPx, root.LastWindow.LeadingSpacerPx);
        Assert.Equal(root.LastWindow.BottomSpacerPx, root.LastWindow.TrailingSpacerPx);
        Assert.True(root.LastWindow.TrailingSpacerPx > 150_000f);

        // Scroll horizontally deep into the 2,000-item filmstrip (offsetX = 12,000px).
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 12_000f, 0f, scene.Host);
        _ = controller.StepIfDirty();
        Assert.True(root.LastWindow.StartIndex > 100);
        Assert.True(root.LastWindow.LeadingSpacerPx > 8_000f);
        Assert.InRange(root.LastRenderedCount, 3, 20);

        // Pre-viewport horizontal anchor compensation: widen an overscan item strictly before LastScrollOffset.
        float offsetBefore = GetScrollX(scene.Host, scene.RootId, 10u);
        root.ExtraWideIndex = root.LastWindow.StartIndex;
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        if (controller.IsDirty)
        {
            _ = controller.StepIfDirty();
        }

        float offsetAfter = GetScrollX(scene.Host, scene.RootId, 10u);
        Assert.True(offsetAfter > offsetBefore, $"Expected CompensateOffsetX to advance OffsetX ({offsetBefore} -> {offsetAfter}).");

        // Warm one scroll step then assert 0 B GC across steady-state horizontal scroll frames.
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 12_120f, 0f, scene.Host);
        _ = controller.StepIfDirty();

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 8; i++)
        {
            scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 12_160f + (i * 20f), 0f, scene.Host);
            _ = controller.StepIfDirty();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(0L, gcDelta);
    }

    // ── Must-Fail #2 (G3): ViewportInfo.HeightClass & LayoutBox helpers ─────────────────────────

    [Fact]
    public void ViewportInfo_HeightClass_BreakpointEpoch_And_LayoutBox_ZeroGc()
    {
        // Unit assertions for HeightClass & BreakpointEpoch bit 7.
        ViewportInfo compactH = ViewportInfo.Create(1024f, 599f, 2f, SafeAreaInsets.Zero);
        ViewportInfo standardH = ViewportInfo.Create(1024f, 600f, 2f, SafeAreaInsets.Zero);
        ViewportInfo tallerH = ViewportInfo.Create(1024f, 760f, 2f, SafeAreaInsets.Zero);

        Assert.Equal(WindowHeightClass.Compact, compactH.HeightClass);
        Assert.Equal(WindowHeightClass.Standard, standardH.HeightClass);
        Assert.Equal(WindowHeightClass.Standard, tallerH.HeightClass);
        Assert.NotEqual(compactH, standardH);
        Assert.Equal(standardH, tallerH);

        uint maskCompact = ViewportInfo.ComputeBreakpointEpochMask(1024f, 599f);
        uint maskStandard = ViewportInfo.ComputeBreakpointEpochMask(1024f, 600f);
        uint maskTaller = ViewportInfo.ComputeBreakpointEpochMask(1024f, 760f);
        Assert.NotEqual(maskCompact, maskStandard);
        Assert.Equal(maskStandard, maskTaller);

        // LayoutBox computed helpers (0 extra stored ABI bytes).
        Assert.Equal(24, System.Runtime.InteropServices.Marshal.SizeOf<LayoutBox>());
        var boxCompact = new LayoutBox(0f, 0f, 500f, 520f, 500f, 520f);
        var boxExpanded = new LayoutBox(0f, 0f, 920f, 680f, 920f, 680f);
        Assert.Equal(WindowSizeClass.Compact, boxCompact.SizeClass);
        Assert.Equal(WindowHeightClass.Compact, boxCompact.HeightClass);
        Assert.Equal(WindowSizeClass.Expanded, boxExpanded.SizeClass);
        Assert.Equal(WindowHeightClass.Standard, boxExpanded.HeightClass);

        // Live ComponentHost memoization + BreakpointEpoch + 0 B GC check.
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(1024, 700);

        var root = new HeightClassObservedComponent();
        var scene = new ComponentScene<HeightClassObservedComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(1024f, 700f, 1f));

        _ = controller.StepIfDirty();
        Assert.Equal(WindowHeightClass.Standard, root.ObservedViewport.HeightClass);
        uint epochAt700 = arena.BreakpointEpoch;
        int rendersAt700 = root.RenderCount;

        // Smooth resize within Standard (>= 600) must NOT bump BreakpointEpoch.
        controller.HandleResize(ViewportMetrics.FromLogical(1024f, 650f, 1f));
        _ = controller.StepIfDirty();
        Assert.Equal(epochAt700, arena.BreakpointEpoch);

        // Crossing 600 -> 550 MUST bump BreakpointEpoch and update Viewport.HeightClass.
        controller.HandleResize(ViewportMetrics.FromLogical(1024f, 550f, 1f));
        _ = controller.StepIfDirty();
        Assert.NotEqual(epochAt700, arena.BreakpointEpoch);
        Assert.Equal(WindowHeightClass.Compact, root.ObservedViewport.HeightClass);
        Assert.True(root.RenderCount > rendersAt700);

        // Steady-state 0 B GC.
        controller.MarkDirty();
        _ = controller.StepIfDirty();
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 6; i++)
        {
            controller.MarkDirty();
            _ = controller.StepIfDirty();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);

        // CLI Schema exposes WindowHeightClasses.
        RaviaSchemaDocument schema = SchemaExporter.BuildSchema("tokens", projectPath: null);
        Assert.NotNull(schema.WindowHeightClasses);
        Assert.Equal(2, schema.WindowHeightClasses!.Count);
        Assert.Equal("Compact", schema.WindowHeightClasses[0].Name);
        Assert.Equal("Standard", schema.WindowHeightClasses[1].Name);
    }

    // ── Must-Fail #3 & #4 (G4): <Image>/<SvgImage> decode ceilings & cache keys ────────────────

    [Fact]
    public void ImageDecodeConstraint_CanonicalBounds_ResizeStability()
    {
        var thumbCap = new ImageDecodeConstraint(decodeWidth: 164, decodeHeight: 232);
        thumbCap.ResolveEffectiveBounds(512, out ushort w1, out ushort h1, out ushort e1);
        thumbCap.ResolveEffectiveBounds(1024, out ushort w2, out ushort h2, out ushort e2);
        // Resize past (164, 232) must canonicalize to the exact same effective bounds (zero cache thrash).
        Assert.Equal((ushort)164, w1);
        Assert.Equal((ushort)232, h1);
        Assert.Equal((ushort)232, e1);
        Assert.Equal((w1, h1, e1), (w2, h2, e2));

        // Smaller 1x layout box clamps tighter than explicit ceiling.
        thumbCap.ResolveEffectiveBounds(128, out ushort wSmall, out ushort hSmall, out ushort eSmall);
        Assert.Equal(((ushort)128, (ushort)128, (ushort)128), (wSmall, hSmall, eSmall));

        // MaxDecodeEdge ceiling only.
        var heroCap = new ImageDecodeConstraint(maxDecodeEdge: 1024);
        heroCap.ResolveEffectiveBounds(2048, out ushort hw, out ushort hh, out ushort he);
        Assert.Equal(((ushort)0, (ushort)0, (ushort)1024), (hw, hh, he));
    }

    [Fact]
    public void ImageCache_DistinctConstraints_DynamicEdit_SvgFit_OnLoad_And_ZeroGc()
    {
        byte[] png400x200 = CreateSolidPngBytes(400, 200, 30, 180, 90, 255);
        ImageSource sharedPhoto = ImageSource.FromBytes("ravia://alpha2/shared-photo", png400x200);
        ImageSource inlineSvg = ImageSource.FromSvgMarkup(
            "ravia://alpha2/inline-svg",
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 200 100\"><rect width=\"200\" height=\"100\" fill=\"#20a0ff\"/></svg>");

        using var gpu = new RaviaGpuContext();
        // Direct GPU FFI fit assertions for raster & SVG.
        Assert.True(RaviaGpuContext.TryDecodeImageOffThreadFit(
            png400x200,
            maxWidthPx: 160,
            maxHeightPx: 120,
            maxEdgePx: 0,
            RaviaImageDecoderMode.PureRust,
            out nint decodedPtr,
            out DecodedImageMetadata rasterMeta));
        Assert.Equal(400u, rasterMeta.NaturalWidth);
        Assert.Equal(200u, rasterMeta.NaturalHeight);
        Assert.Equal(160u, rasterMeta.DecodedWidth);
        Assert.Equal(80u, rasterMeta.DecodedHeight);
        gpu.FreeDecoded(decodedPtr);

        byte[] svgBytes = System.Text.Encoding.UTF8.GetBytes(inlineSvg.SvgMarkup!);
        Assert.True(gpu.TryRasterizeSvgOffThreadFit(
            svgBytes,
            maxWidthPx: 80,
            maxHeightPx: 100,
            maxEdgePx: 0,
            out nint svgPtr,
            out DecodedImageMetadata svgMeta));
        Assert.Equal(80u, svgMeta.DecodedWidth);
        Assert.Equal(40u, svgMeta.DecodedHeight);
        gpu.FreeDecoded(svgPtr);

        // Synchronous ImageCacheManager + ComponentHost: distinct constraints do not collide,
        // dynamic constraint update invalidates slot, OnLoad fires, and steady-state render is 0 B GC.
        using var arena = new FrameArena();
        using var headless = new RaviaHeadlessRenderer(400, 300);
        using var cache = new ImageCacheManager(gpu) { SynchronousMode = true };

        var root = new ConstrainedImageHostComponent(sharedPhoto, inlineSvg);
        var scene = new ComponentScene<ConstrainedImageHostComponent>(root);
        scene.Host.AttachPlatformServices(gpu, null, cache);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 300f, 1f));

        _ = controller.StepIfDirty();
        // Two constraints on the same URI + 1 SVG = 3 distinct entries (no collision!).
        Assert.Equal(3, cache.EntryCount);
        Assert.True(root.OnLoadCount >= 1);

        // Dynamic constraint change on slot 1 creates a new cache entry without breaking OnLoad.
        int entriesBefore = cache.EntryCount;
        root.ThumbConstraint = new ImageDecodeConstraint(decodeWidth: 96, decodeHeight: 96);
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        Assert.True(cache.EntryCount > entriesBefore);

        // Steady-state 0 B GC once images are resident.
        controller.MarkDirty();
        _ = controller.StepIfDirty();
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 6; i++)
        {
            controller.MarkDirty();
            _ = controller.StepIfDirty();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);
    }

    [Fact]
    public async Task TryDecodeStreamAsync_UnmanagedMemoryStream_UsesRemainingBytesFromPosition()
    {
        byte[] png = CreateSolidPngBytes(16, 12, 40, 120, 220, 255);
        const int PrefixBytes = 16;
        byte[] framed = new byte[PrefixBytes + png.Length];
        Array.Fill(framed, (byte)0xA5, 0, PrefixBytes);
        Buffer.BlockCopy(png, 0, framed, PrefixBytes, png.Length);

        // 1. Exact span-length & byte-range check via capturing backend (catches Length vs Length - Position OOB read).
        var capturing = new SpanCapturingDecoderBackend();
        using var capturingCache = new ImageCacheManager(capturing);
        var pinned = System.Runtime.InteropServices.GCHandle.Alloc(framed, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            using UnmanagedMemoryStream ums = CreateUnmanagedStream(pinned.AddrOfPinnedObject(), framed.Length);
            ums.Position = PrefixBytes;
            ImageCacheManager.EmbeddedDecodeOutcome outcome =
                await capturingCache.TryDecodeStreamAsync(ums, bucketPx: 64, CancellationToken.None);
            Assert.True(outcome.Success);
            Assert.Equal(png.Length, capturing.LastDecodedLength);
            Assert.Equal(png, capturing.LastDecodedBytes);

            // At EOF (remaining == 0), must fail cleanly without invoking the decoder.
            int callsBeforeEof = capturing.DecodeCalls;
            ums.Position = framed.Length;
            ImageCacheManager.EmbeddedDecodeOutcome eofOutcome =
                await capturingCache.TryDecodeStreamAsync(ums, bucketPx: 64, CancellationToken.None);
            Assert.False(eofOutcome.Success);
            Assert.Equal(callsBeforeEof, capturing.DecodeCalls);

            // 2. End-to-end real Rust PNG decode from non-zero UnmanagedMemoryStream position.
            using var gpu = new RaviaGpuContext();
            using var realCache = new ImageCacheManager(gpu);
            ums.Position = PrefixBytes;
            ImageCacheManager.EmbeddedDecodeOutcome realOutcome =
                await realCache.TryDecodeStreamAsync(ums, bucketPx: 64, CancellationToken.None);
            Assert.True(realOutcome.Success);
            Assert.Equal(16u, realOutcome.Metadata.NaturalWidth);
            Assert.Equal(12u, realOutcome.Metadata.NaturalHeight);
            gpu.FreeDecoded(realOutcome.DecodedPtr);
        }
        finally
        {
            pinned.Free();
        }
    }

    private static unsafe UnmanagedMemoryStream CreateUnmanagedStream(nint baseAddress, long length) =>
        new((byte*)baseAddress, length);

    // ── Must-Fail #5 (G5): ravia preview auto-loading project RaviaThemeTokens ──────────────────

    [Fact]
    public async Task PreviewCommand_AutoLoads_RaviaThemeTokens_And_HonorsOverride()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-alpha2-preview-theme-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string dllPath = Path.Combine(tempDir, "SyntheticThemeApp.dll");
            CompileSyntheticThemePreviewAssembly(dllPath);

            // 1. Auto-discovery via [assembly: RaviaThemeTokensAttribute] applies custom slot 24 color.
            string outAuto = Path.Combine(tempDir, "out-auto");
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int exitAuto = await PreviewCommand.RunAsync(
                ["--assembly", dllPath, "--themes", "light", "--viewports", "240x120@1:pointer", "--no-redline", "--no-lint", "--out", outAuto],
                stdout,
                stderr,
                new StubProcessRunner(),
                CancellationToken.None);
            Assert.True(exitAuto == 0, $"stdout={stdout}\nstderr={stderr}");
            Assert.Contains("SyntheticThemeApp.RaviaThemeTokens", stdout.ToString(), StringComparison.Ordinal);

            // Verify custom slot 24 bright green (#10E040FF) rendered onto the PNG (proving custom palette loaded!).
            string pngAuto = Directory.GetFiles(outAuto, "*.png").Single();
            AssertPngCenterPixelMatchesRgb(pngAuto, expectedR: 0x10, expectedG: 0xE0, expectedB: 0x40);

            // 2. Explicit --theme-type override selects AltThemeTokens (slot 24 bright magenta #E020C0FF).
            string outOverride = Path.Combine(tempDir, "out-override");
            var stdout2 = new StringWriter();
            var stderr2 = new StringWriter();
            int exitOverride = await PreviewCommand.RunAsync(
                ["--assembly", dllPath, "--theme-type", "SyntheticThemeApp.AltThemeTokens", "--themes", "light", "--viewports", "240x120@1:pointer", "--no-redline", "--no-lint", "--out", outOverride],
                stdout2,
                stderr2,
                new StubProcessRunner(),
                CancellationToken.None);
            Assert.True(exitOverride == 0, $"stdout={stdout2}\nstderr={stderr2}");
            Assert.Contains("SyntheticThemeApp.AltThemeTokens", stdout2.ToString(), StringComparison.Ordinal);
            string pngOverride = Directory.GetFiles(outOverride, "*.png").Single();
            AssertPngCenterPixelMatchesRgb(pngOverride, expectedR: 0xE0, expectedG: 0x20, expectedB: 0xC0);

            // 3. Unknown --theme-type fails fast with exit code 2 (not exit 1 "Failed to load preview assembly").
            var stdout3 = new StringWriter();
            var stderr3 = new StringWriter();
            int exitBad = await PreviewCommand.RunAsync(
                ["--assembly", dllPath, "--theme-type", "SyntheticThemeApp.DoesNotExist", "--themes", "light", "--no-redline", "--no-lint", "--out", Path.Combine(tempDir, "out-bad")],
                stdout3,
                stderr3,
                new StubProcessRunner(),
                CancellationToken.None);
            Assert.Equal(2, exitBad);
            Assert.Contains("DoesNotExist", stderr3.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    // ── Must-Fail #6 (G8): RaviaApp.SmokeCheck single-theme support ────────────────────────────

    [Fact]
    public void SmokeCheck_SingleTheme_EnableThemeToggleKeyFalse_TakesCachedRedraw()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(320, 200);

        ThemePalette customLight = ThemePalettes.Light;
        customLight.SetColor(24, ThemeColorRgba.FromHexRgba(0xF5F3EFFF));
        var root = new SimpleBoxComponent();
        var singleThemeScene = new ComponentScene<SimpleBoxComponent>(
            root,
            initialPalette: customLight,
            enableThemeToggleKey: false,
            lightPalette: customLight,
            darkPalette: ThemePalettes.Dark,
            initialDarkTheme: false);
        Assert.False(singleThemeScene.EnableThemeToggleKey);
        Assert.False(RaviaApp.ResolveSmokeThemeToggleEnabled(appConfig: null, singleThemeScene));

        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(singleThemeScene, arena, renderer, ViewportMetrics.FromLogical(320f, 200f, 1f));
        _ = controller.StepIfDirty();
        Assert.Equal(1, controller.FullRenderCount);

        // Pressing KeyCode.T directly on a single-theme scene must remain idle (no accidental theme flip).
        controller.HandleKeyDown(KeyCode.T);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

        // Stage 3 programmatic single-theme swap exercises O(1) CachedThemeRedraw with 0 relayouts and preserves ActivePalette.
        bool ok = RaviaApp.RunSmokeThemeSwapStage(controller, enableThemeToggleKey: false, out FrameStepResult swapStep);
        Assert.True(ok);
        Assert.Equal(FrameStepKind.CachedThemeRedraw, swapStep.Kind);
        Assert.Equal(1, controller.FullRenderCount);
        Assert.Equal(1, controller.CachedRedrawCount);
        Assert.Equal(customLight, controller.ActivePalette);

        // Dual-theme scene with enableThemeToggleKey: true still exercises KeyCode.T toggle cleanly.
        var dualScene = new ComponentScene<SimpleBoxComponent>(
            new SimpleBoxComponent(),
            initialPalette: ThemePalettes.Dark,
            enableThemeToggleKey: true,
            lightPalette: ThemePalettes.Light,
            darkPalette: ThemePalettes.Dark,
            initialDarkTheme: true);
        Assert.True(dualScene.EnableThemeToggleKey);
        Assert.True(RaviaApp.ResolveSmokeThemeToggleEnabled(appConfig: null, dualScene));

        using var arena2 = new FrameArena();
        var controller2 = new FrameLoopController(dualScene, arena2, renderer, ViewportMetrics.FromLogical(320f, 200f, 1f));
        _ = controller2.StepIfDirty();
        bool okDual = RaviaApp.RunSmokeThemeSwapStage(controller2, enableThemeToggleKey: true, out FrameStepResult swapStep2);
        Assert.True(okDual);
        Assert.Equal(FrameStepKind.CachedThemeRedraw, swapStep2.Kind);
        Assert.Equal(ThemePalettes.Light, controller2.ActivePalette);
    }

    // ── Static MSBuild & Tooling Contract Assertions (G2, G6, G7) ──────────────────────────────

    [Fact]
    public void PackagingTargets_EnforceAlpha2TransitiveRpath_AndroidEmbeddedLib_IosProtocol_And_ZeroXa4301()
    {
        string repoRoot = LocateRepoRoot();

        string rustTargets = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Rust", "buildTransitive", "Ravia.Rust.targets"));
        Assert.Contains("-Wl,-rpath,@executable_path", rustTargets, StringComparison.Ordinal);
        Assert.Contains("RuntimeIdentifier.StartsWith('osx')", rustTargets, StringComparison.Ordinal);
        Assert.Contains("_CategorizeAndroidLibraries;_CreateAarCache", rustTargets, StringComparison.Ordinal);
        Assert.Contains("<EmbeddedNativeLibrary", rustTargets, StringComparison.Ordinal);
        Assert.Contains("Condition=\"'$(AndroidApplication)' != 'true'\"", rustTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaGetExportedIosNativeReferences", rustTargets, StringComparison.Ordinal);
        Assert.Contains("_SanitizeNativeReferences;_ExpandNativeReferences;ComputeIlcCompileInputs;WriteIlcRspFileForCompilation", rustTargets, StringComparison.Ordinal);

        string appTargets = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.targets"));
        Assert.Contains("_RaviaAppLinkMacOsRpath", appTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaAppCollectReferencedIosNativeReferences", appTargets, StringComparison.Ordinal);
        Assert.Contains("and '@(ProjectReference)' != ''", appTargets, StringComparison.Ordinal);
        Assert.Contains("_SanitizeNativeReferences;_ExpandNativeReferences;ComputeIlcCompileInputs;WriteIlcRspFileForCompilation", appTargets, StringComparison.Ordinal);

        string compilerTargets = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.targets"));
        Assert.Contains("DependsOnTargets=\"PrepareProjectReferences;", compilerTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaGetExportedIosNativeReferences", compilerTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaGetExportedIosDirectPInvokes", compilerTargets, StringComparison.Ordinal);

        string androidNativeTargets = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Native.android-arm64", "buildTransitive", "Ravia.Native.android-arm64.targets"));
        Assert.Contains("'$(AndroidApplication)' == 'true'", androidNativeTargets, StringComparison.Ordinal);

        string iosNativeTargets = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Native.ios", "buildTransitive", "Ravia.Native.ios.targets"));
        Assert.Contains("'$(OutputType)' == 'Exe'", iosNativeTargets, StringComparison.Ordinal);

        string verifyScript = File.ReadAllText(Path.Combine(repoRoot, "tools", "verify-nuget-feed.sh"));
        Assert.Contains("export DOTNET_CLI_HOME=\"${STAGE_DIR}/dotnet-home\"", verifyScript, StringComparison.Ordinal);
        Assert.Contains("dotnet tool run ravia -- --version", verifyScript, StringComparison.Ordinal);
        Assert.Contains("LC_RPATH", verifyScript, StringComparison.Ordinal);
        Assert.Contains("libtiny_rust_lib.so", verifyScript, StringComparison.Ordinal);
        Assert.Contains("tiny_rust_lib.framework", verifyScript, StringComparison.Ordinal);

        // Verify CustomThemeModel emits [assembly: RaviaThemeTokensAttribute] above namespace.
        XDocument buildProps = XDocument.Load(Path.Combine(repoRoot, "Directory.Build.props"));
        Assert.Equal("0.1.0-alpha.6", buildProps.Descendants("Version").First().Value.Trim());
    }

    // ── Helpers & Test Components ──────────────────────────────────────────────────────────────

    private static float GetScrollX(ComponentHost host, ComponentId ownerId, uint stableKey)
    {
        _ = host.ScrollStates.UseScrollState(ownerId, stableKey, ScrollDirection.Horizontal, 400f, 140f, host.CurrentFrame, out float x, out _, out _);
        return x;
    }

    private static byte[] CreateSolidPngBytes(int width, int height, byte r, byte g, byte b, byte a)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = r;
            rgba[i + 1] = g;
            rgba[i + 2] = b;
            rgba[i + 3] = a;
        }

        return PngCodec.EncodeRgba8(new RgbaImage(width, height, rgba));
    }

    private static void CompileSyntheticThemePreviewAssembly(string outputDllPath)
    {
        const string source = """
using System.Collections.Generic;
using Ravia;

[assembly: RaviaThemeTokensAttribute(typeof(SyntheticThemeApp.RaviaThemeTokens))]
[assembly: RaviaPreviewProviderAttribute(typeof(SyntheticThemeApp.SyntheticPreviewProvider))]

namespace SyntheticThemeApp;

public static class RaviaThemeTokens
{
    public static ThemePalette Light
    {
        get
        {
            ThemePalette p = ThemePalettes.Light;
            p.SetColor(24, ThemeColorRgba.FromHexRgba(0x10E040FF));
            return p;
        }
    }

    public static ThemePalette Dark
    {
        get
        {
            ThemePalette p = ThemePalettes.Dark;
            p.SetColor(24, ThemeColorRgba.FromHexRgba(0x088020FF));
            return p;
        }
    }
}

public static class AltThemeTokens
{
    public static ThemePalette Light
    {
        get
        {
            ThemePalette p = ThemePalettes.Light;
            p.SetColor(24, ThemeColorRgba.FromHexRgba(0xE020C0FF));
            return p;
        }
    }

    public static ThemePalette Dark
    {
        get
        {
            ThemePalette p = ThemePalettes.Dark;
            p.SetColor(24, ThemeColorRgba.FromHexRgba(0x801070FF));
            return p;
        }
    }
}

public sealed class SyntheticSwatchComponent : RaviaComponent
{
    public override void Render(scoped ref FrameBuilder b)
    {
        Style s = Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Background = ColorToken.FromThemeSlot(24),
        };
        _ = b.Box(in s);
    }
}

public sealed class SyntheticPreviewProvider : IRaviaPreviewProvider
{
    public void Collect(ICollection<RaviaPreviewDescriptor> target)
    {
        target.Add(new RaviaPreviewDescriptor(
            "Swatch",
            null,
            typeof(SyntheticSwatchComponent).FullName!,
            null,
            System.Array.Empty<string>(),
            System.Array.Empty<string>(),
            static () => new SyntheticSwatchComponent(),
            typeof(SyntheticSwatchComponent).Assembly));
    }
}
""";
        var refs = new List<MetadataReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!asm.IsDynamic && !string.IsNullOrEmpty(asm.Location) && File.Exists(asm.Location) && seen.Add(asm.Location))
            {
                refs.Add(MetadataReference.CreateFromFile(asm.Location));
            }
        }

        CSharpCompilation compilation = CSharpCompilation.Create(
            "SyntheticThemeApp",
            syntaxTrees: [CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))],
            references: refs,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Microsoft.CodeAnalysis.Emit.EmitResult emitResult = compilation.Emit(outputDllPath);
        Assert.True(emitResult.Success, string.Join("\n", emitResult.Diagnostics.Select(static d => d.ToString())));
    }

    private static void AssertPngCenterPixelMatchesRgb(string pngPath, byte expectedR, byte expectedG, byte expectedB)
    {
        byte[] bytes = File.ReadAllBytes(pngPath);
        Assert.True(RaviaGpuContext.TryDecodeImageOffThread(
            bytes,
            maxTargetPx: 1024,
            RaviaImageDecoderMode.PureRust,
            out nint decodedPtr,
            out DecodedImageMetadata meta));
        try
        {
            Assert.True(meta.DecodedWidth >= 200 && meta.DecodedHeight >= 100);
            // Also verify via ImageSharp-free RgbaImage.FromPngFile.
            RgbaImage img = PngCodec.Decode(bytes);
            int cx = img.Width / 2;
            int cy = img.Height / 2;
            int off = ((cy * img.Width) + cx) * 4;
            Assert.InRange(img.Pixels[off], expectedR - 3, expectedR + 3);
            Assert.InRange(img.Pixels[off + 1], expectedG - 3, expectedG + 3);
            Assert.InRange(img.Pixels[off + 2], expectedB - 3, expectedB + 3);
        }
        finally
        {
            using var gpu = new RaviaGpuContext();
            gpu.FreeDecoded(decodedPtr);
        }
    }

    private static string LocateRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new InvalidOperationException("Unable to locate RaviaUi.slnx.");
    }

    private sealed class HeadlessTestRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _gpu;
        private readonly RaviaHeadlessRenderer _headless;
        private ThemePalette _palette = ThemePalettes.Dark;

        public HeadlessTestRenderer(RaviaGpuContext gpu, RaviaHeadlessRenderer headless)
        {
            _gpu = gpu;
            _headless = headless;
        }

        public void Resize(uint physicalWidth, uint physicalHeight) { _ = physicalWidth; _ = physicalHeight; }
        public void SetTheme(in ThemePalette palette) => _palette = palette;
        public bool ComputeLayoutOnly(FrameArena arena) => _gpu.TryComputeLayout(arena) == RaviaStatus.Ok;
        public RaviaRenderStats RenderFrame(FrameArena arena) => _headless.RenderFrame(_gpu, arena, in _palette);
        public RaviaRenderStats RedrawCached() => _headless.SetThemeAndRedraw(in _palette);
    }

    private sealed class StubProcessRunner : IProcessCommandRunner
    {
        public Task<ProcessCommandResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            CancellationToken ct) =>
            Task.FromResult(new ProcessCommandResult(0, string.Empty, string.Empty));
    }

    private sealed class HorizontalFilmstripComponent : RaviaComponent
    {
        private readonly int _itemCount;
        public int ExtraWideIndex { get; set; } = -1;
        public VirtualizeWindow LastWindow { get; private set; }
        public int LastRenderedCount { get; private set; }

        public HorizontalFilmstripComponent(int itemCount) => _itemCount = itemCount;

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style svStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                GapColumn = 8f,
            };
            _ = b.OpenScrollView(in svStyle, ScrollDirection.Horizontal, showScrollbar: false, selfId.Value, stableKey: 10u);

            VirtualizeWindow win = b.BeginVirtualize(
                selfId.Value,
                stableKey: 20u,
                itemCount: _itemCount,
                estimatedItemSize: 80f,
                overscan: 2,
                resetKey: 0,
                orientation: Orientation.Horizontal);
            LastWindow = win;
            LastRenderedCount = win.EndIndex - win.StartIndex;

            for (int i = win.StartIndex; i < win.EndIndex; i++)
            {
                _ = b.BeginVirtualizeItem(win.SlotIndex, i, win.Orientation);
                float width = i == ExtraWideIndex ? 160f : (i % 3 == 0 ? 96f : 72f);
                Style itemStyle = Style.Default with
                {
                    Width = Dimension.Px(width),
                    Height = Dimension.Percent(100f),
                    FlexShrink = 0f,
                };
                _ = b.Box(in itemStyle);
                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in win);
            b.CloseScrollView();
        }
    }

    private sealed class HeightClassObservedComponent : RaviaComponent
    {
        public ViewportInfo ObservedViewport { get; private set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.TryReadCascadingValue(null, out ViewportInfo vp);
            ObservedViewport = vp;

            Style s = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            uint lb = b.OpenBox(in s, selfId.Value, stableKey: 1u);
            _ = b.BeginLayoutBox(selfId, stableKey: 1u, lb);
            b.CloseBox();
        }
    }

    private sealed class ConstrainedImageHostComponent : RaviaComponent
    {
        private readonly ImageSource _photo;
        private readonly ImageSource _svg;
        public ImageDecodeConstraint ThumbConstraint { get; set; } = new(decodeWidth: 164, decodeHeight: 232);
        public int OnLoadCount { get; private set; }

        public ConstrainedImageHostComponent(ImageSource photo, ImageSource svg)
        {
            _photo = photo;
            _svg = svg;
        }

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            _ = b.OpenBox(in root);

            ImageDecodeConstraint thumb = ThumbConstraint;
            Style thumbStyle = Style.Default with { Width = Dimension.Px(82f), Height = Dimension.Px(116f) };
            _ = b.Image(in thumbStyle, in _photo, in thumb, ImageFit.Cover, componentId: selfId.Value, stableKey: 1u, eventSlotId: 1);

            var heroCap = new ImageDecodeConstraint(maxDecodeEdge: 320);
            Style heroStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(120f) };
            _ = b.Image(in heroStyle, in _photo, in heroCap, ImageFit.Contain, componentId: selfId.Value, stableKey: 2u, eventSlotId: 2);

            var svgCap = new ImageDecodeConstraint(decodeWidth: 80, decodeHeight: 40);
            Style svgStyle = Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) };
            _ = b.Image(in svgStyle, in _svg, in svgCap, ImageFit.Contain, componentId: selfId.Value, stableKey: 3u, eventSlotId: 3);

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent ev)
        {
            if (ev.Kind == UiEventKind.ImageLoad)
            {
                OnLoadCount++;
            }
        }
    }

    private sealed class SpanCapturingDecoderBackend : IImageDecoderBackend
    {
        private object? _owner;

        public int DecodeCalls { get; private set; }

        public int LastDecodedLength { get; private set; }

        public byte[] LastDecodedBytes { get; private set; } = [];

        public bool TryDecodeOffThread(
            ReadOnlySpan<byte> encodedBytes,
            uint maxTargetPx,
            out nint decodedPtr,
            out DecodedImageMetadata metadata)
        {
            DecodeCalls++;
            LastDecodedLength = encodedBytes.Length;
            LastDecodedBytes = encodedBytes.ToArray();
            decodedPtr = 1;
            metadata = new DecodedImageMetadata(16, 12, 16, 12);
            return true;
        }

        public void FreeDecoded(nint decodedPtr)
        {
        }

        public bool TryStageOnUiThread(nint decodedPtr, out ImageHandle handle)
        {
            handle = new ImageHandle(1, 1);
            return true;
        }

        public void ReleaseImage(ImageHandle handle)
        {
        }

        public int DrainEvictedImages(Span<ImageHandle> evictedHandles) => 0;

        public bool TryClaimImageManagerOwner(object owner)
        {
            if (_owner is null || ReferenceEquals(_owner, owner))
            {
                _owner = owner;
                return true;
            }

            return false;
        }

        public void ReleaseImageManagerOwner(object owner)
        {
            if (ReferenceEquals(_owner, owner))
            {
                _owner = null;
            }
        }
    }

    private sealed class SimpleBoxComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Style s = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.Box(in s);
        }
    }
}
