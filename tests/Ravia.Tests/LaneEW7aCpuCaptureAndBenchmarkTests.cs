using System.Text.Json;
using Ravia.Gpu;
using Ravia.Samples.M14;
using Ravia.Samples.M14.E;
using Ravia.Samples.M14.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
public sealed class LaneEW7aCpuCaptureAndBenchmarkTests
{
    private static FrameArena CreateSimpleSceneArena(float width, float height, uint stableKey = 1u)
    {
        var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(width, height, 1f);
        Style root = Style.Default with
        {
            Width = Dimension.Px(width),
            Height = Dimension.Px(height),
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = b.OpenBox(in root, componentId: 1u, stableKey: stableKey);
        b.CloseBox();
        return arena;
    }

    private static RgbaImage CreateSolidImage(int width, int height, byte r, byte g, byte b, byte a = 255)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = r;
            pixels[i + 1] = g;
            pixels[i + 2] = b;
            pixels[i + 3] = a;
        }

        return new RgbaImage(width, height, pixels);
    }

    internal sealed class GpuFxExclusionFixtureScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
                Direction = FlexDirection.Row,
                GapColumn = 8f,
                Padding = Edges.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, stableKey: 1u);

            // 1. BackdropActive (LiquidGlass)
            Style glassStyle = Style.Default with
            {
                Width = Dimension.Px(50f),
                Height = Dimension.Px(50f),
                Background = ColorToken.FromHexRgba(0xFFFFFF22u),
            };
            uint glassIdx = b.OpenBox(in glassStyle, selfId.Value, stableKey: 2u);
            b.SetTestId(glassIdx, selfId.Value, stableKey: 2u, "fx-glass");
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(bevelWidthPx: 8f, refractionStrength: 0.25f, dispersion: 0.1f);
            b.AttachFxDescriptor(glassIdx, in glass);
            b.CloseBox();

            // 2. ForegroundBlurPx
            Style blurStyle = Style.Default with
            {
                Width = Dimension.Px(50f),
                Height = Dimension.Px(50f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint blurIdx = b.OpenBox(in blurStyle, selfId.Value, stableKey: 3u);
            b.SetTestId(blurIdx, selfId.Value, stableKey: 3u, "fx-fg-blur");
            NodeEffectExt blurExt = NodeEffectExt.Default with { ForegroundBlurPx = 6f };
            b.AttachNodeEffect(blurIdx, in blurExt);
            b.CloseBox();

            // 3. GPU-only Fill FX (MeshGradient)
            Style meshStyle = Style.Default with
            {
                Width = Dimension.Px(50f),
                Height = Dimension.Px(50f),
            };
            uint meshIdx = b.OpenBox(in meshStyle, selfId.Value, stableKey: 4u);
            b.SetTestId(meshIdx, selfId.Value, stableKey: 4u, "fx-mesh");
            GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
                ColorToken.FromHexRgba(0x0F172AFFu),
                ColorToken.FromHexRgba(0x312E81FFu),
                ColorToken.FromHexRgba(0x0C4A6EFFu),
                ColorToken.FromHexRgba(0x1E1B4BFFu));
            b.AttachFxDescriptor(meshIdx, in mesh);
            b.CloseBox();

            // 4. LightScene
            Style lightStyle = Style.Default with
            {
                Width = Dimension.Px(50f),
                Height = Dimension.Px(50f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint lightIdx = b.OpenBox(in lightStyle, selfId.Value, stableKey: 5u);
            b.SetTestId(lightIdx, selfId.Value, stableKey: 5u, "fx-light");
            LightSceneDesc sceneDesc = LightSceneDesc.Default;
            ReadOnlySpan<LightSource> lights =
            [
                LightSource.Point(25f, 25f, ColorToken.FromHexRgba(0x38BDF8FFu), z: 40f, radius: 120f, intensity: 0.8f),
            ];
            b.AttachLightScene(lightIdx, in sceneDesc, lights);
            b.CloseBox();

            // 5. Video (paused, 0% idle CPU)
            Style videoStyle = Style.Default with
            {
                Width = Dimension.Px(50f),
                Height = Dimension.Px(50f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            VideoProps videoProps = default;
            uint videoIdx = b.OpenVideo(in videoStyle, in videoProps, selfId.Value, stableKey: 6u);
            b.SetTestId(videoIdx, selfId.Value, stableKey: 6u, "fx-video");
            b.CloseVideo();

            b.CloseBox();
        }
    }

    // Must-Fail #1: Deterministic PNG, single-buffer resize, Span.Empty/undersized rejection, disposed handle & structured errors.
    [Fact]
    public void LaneEW7a_CpuCaptureHarness_DeterministicPng_Resize_And_StructuredErrors()
    {
        using FrameArena arena = CreateSimpleSceneArena(64f, 48f);
        using CpuCaptureHarness harness = CpuCaptureHarness.CreateSynthetic(RaviaCpuPixelFormat.Rgba8Premul);
        ThemePalette dark = ThemePalettes.Dark;

        Assert.Equal(0, harness.ActivePixelBufferCount);
        Assert.Equal(0UL, harness.LastEstimatedBufferBytes);
        Assert.False(harness.TryGetImageCacheStats(out _));
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, harness.RendererInfo.ActiveBackend);
        Assert.False(harness.RendererInfo.WgpuInitialized);

        CpuPngCaptureResult first = harness.CaptureFramePng(arena, in dark, 64u, 48u);
        CpuPngCaptureResult second = harness.CaptureFramePng(arena, in dark, 64u, 48u);

        Assert.Equal(RaviaStatus.Ok, first.Result.Status);
        Assert.Equal(RaviaStatus.Ok, second.Result.Status);
        Assert.NotNull(first.Result.Image);
        Assert.NotNull(second.Result.Image);
        Assert.NotNull(first.PngBytes);
        Assert.NotNull(second.PngBytes);
        Assert.Equal(64, first.Result.Image!.Width);
        Assert.Equal(48, first.Result.Image.Height);
        Assert.Equal(first.Result.Image.Pixels, second.Result.Image!.Pixels);
        Assert.Equal(first.PngBytes, second.PngBytes);
        Assert.Equal(1, harness.ActivePixelBufferCount);
        Assert.Equal(64UL * 48UL * 4UL, harness.LastEstimatedBufferBytes);
        Assert.Equal(2, harness.CapturedFrameCount);
        Assert.True(harness.TryGetImageCacheStats(out _));
        Assert.False(first.Result.RendererInfo.WgpuInitialized);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, first.Result.RendererInfo.ActiveBackend);

        // BGRA8 premul produces identical straight-sRGB output.
        using CpuCaptureHarness bgraHarness = CpuCaptureHarness.CreateSynthetic(RaviaCpuPixelFormat.Bgra8Premul);
        CpuPngCaptureResult bgraCapture = bgraHarness.CaptureFramePng(arena, in dark, 64u, 48u);
        Assert.Equal(RaviaStatus.Ok, bgraCapture.Result.Status);
        Assert.Equal(first.Result.Image.Pixels, bgraCapture.Result.Image!.Pixels);

        // In-place resize updates dimensions and buffer estimate without adding a second buffer.
        using FrameArena resizedArena = CreateSimpleSceneArena(96f, 64f);
        CpuCaptureResult resized = harness.CaptureFrame(resizedArena, in dark, 96u, 64u);
        Assert.Equal(RaviaStatus.Ok, resized.Status);
        Assert.Equal(96, resized.Image!.Width);
        Assert.Equal(64, resized.Image.Height);
        Assert.Equal(1, harness.ActivePixelBufferCount);
        Assert.Equal(96UL * 64UL * 4UL, harness.LastEstimatedBufferBytes);

        // CaptureFrameInto rejects Span.Empty and undersized buffers cleanly with OutOfMemory.
        Assert.Equal(
            RaviaStatus.OutOfMemory,
            harness.CaptureFrameInto(resizedArena, in dark, 96u, 64u, Span<byte>.Empty, out _, out _));
        byte[] tooSmall = new byte[(96 * 64 * 4) - 1];
        Assert.Equal(
            RaviaStatus.OutOfMemory,
            harness.CaptureFrameInto(resizedArena, in dark, 96u, 64u, tooSmall, out _, out _));

        // Structured bounds errors: 0 dimension -> InvalidArgument; >128 MiB -> BudgetExceeded.
        Assert.Equal(RaviaStatus.InvalidArgument, harness.CaptureFrame(arena, in dark, 0u, 48u).Status);
        Assert.Equal(RaviaStatus.BudgetExceeded, harness.CaptureFrame(arena, in dark, 16_384u, 4_096u).Status);

        // Disposed FrameArena -> InvalidHandle without throwing.
        var disposedArena = new FrameArena();
        disposedArena.Dispose();
        CpuCaptureResult disposedArenaRes = harness.CaptureFrame(disposedArena, in dark, 64u, 48u);
        Assert.Equal(RaviaStatus.InvalidHandle, disposedArenaRes.Status);
        Assert.Null(disposedArenaRes.Image);

        // Disposed caller-owned sharedContext -> InvalidHandle without throwing.
        var disposedContext = new RaviaGpuContext();
        disposedContext.Dispose();
        using CpuCaptureHarness sharedCtxHarness = CpuCaptureHarness.CreateSynthetic(sharedContext: disposedContext);
        Assert.Equal(RaviaStatus.InvalidHandle, sharedCtxHarness.CaptureFrame(arena, in dark, 64u, 48u).Status);
        Assert.Equal(RaviaStatus.InvalidHandle, sharedCtxHarness.RenderFrameTimed(arena, in dark, 64u, 48u, out _, out _));

        // Null factory return -> RenderFailed without throwing.
        using var nullFactoryHarness = new CpuCaptureHarness(static (_, _) => null!);
        CpuCaptureResult nullRes = nullFactoryHarness.CaptureFrame(arena, in dark, 64u, 48u);
        Assert.Equal(RaviaStatus.RenderFailed, nullRes.Status);
        Assert.Equal(RaviaRendererFailureStage.SoftwareInit, nullRes.RendererInfo.LastFailureStage);

        // Injected producer render failure -> exact structured status.
        using var failingHarness = new CpuCaptureHarness(
            static (w, h) => new SyntheticCpuPixelProducer(w, h) { InjectedRenderStatus = RaviaStatus.RenderFailed });
        Assert.Equal(RaviaStatus.RenderFailed, failingHarness.CaptureFrame(arena, in dark, 32u, 32u).Status);

        // Native Unsupported status maps to UnsupportedMode cleanly (pre-A7a or simulated).
        using var unsupportedHarness = new CpuCaptureHarness(
            static (_, _) => throw new RaviaNativeException("ravia_software_create", RaviaStatus.Unsupported));
        CpuCaptureResult unsupRes = unsupportedHarness.CaptureFrame(arena, in dark, 64u, 48u);
        Assert.Equal(RaviaStatus.Unsupported, unsupRes.Status);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, unsupRes.RendererInfo.LastFailureStage);

        if (!RaviaSoftwareRenderer.QueryNativeCapabilities().IsSoftwareCompiled)
        {
            using CpuCaptureHarness nativeHarness = CpuCaptureHarness.CreateNativeSoftware();
            CpuCaptureResult nativeRes = nativeHarness.CaptureFrame(arena, in dark, 64u, 48u);
            Assert.Equal(RaviaStatus.Unsupported, nativeRes.Status);
            Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, nativeRes.RendererInfo.LastFailureStage);
        }

        // Disposed harness -> InvalidHandle.
        harness.Dispose();
        Assert.Equal(0, harness.ActivePixelBufferCount);
        Assert.Equal(0UL, harness.LastEstimatedBufferBytes);
        Assert.Equal(RaviaStatus.InvalidHandle, harness.CaptureFrame(arena, in dark, 64u, 48u).Status);
        Assert.Equal(RaviaStatus.InvalidHandle, harness.CaptureFrameInto(arena, in dark, 64u, 48u, new byte[64 * 48 * 4], out _, out _));
    }

    // Must-Fail #2: 0 B steady-state managed GC on CaptureFrameInto, RenderFrameTimed, and eager SoftwareOnly host.
    [Fact]
    public void LaneEW7a_CpuCaptureHarness_HotLoop_AllocatesZeroManagedBytes()
    {
        using FrameArena arena = CreateSimpleSceneArena(320f, 200f);
        using CpuCaptureHarness harness = CpuCaptureHarness.CreateSynthetic(RaviaCpuPixelFormat.Rgba8Premul);
        byte[] reusableRgba = new byte[320 * 200 * 4];
        ThemePalette dark = ThemePalettes.Dark;

        // Prime producer before measuring steady state.
        Assert.Equal(
            RaviaStatus.Ok,
            harness.CaptureFrameInto(arena, in dark, 320u, 200u, reusableRgba, out _, out _));

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            RaviaStatus status = harness.CaptureFrameInto(arena, in dark, 320u, 200u, reusableRgba, out _, out _);
            if (status != RaviaStatus.Ok)
            {
                throw new InvalidOperationException($"Unexpected status {status}");
            }
        }, warmupIterations: 3, measuredIterations: 30, label: "CpuCaptureHarness.CaptureFrameInto");

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            RaviaStatus status = harness.RenderFrameTimed(arena, in dark, 320u, 200u, out _, out _);
            if (status != RaviaStatus.Ok)
            {
                throw new InvalidOperationException($"Unexpected status {status}");
            }
        }, warmupIterations: 3, measuredIterations: 30, label: "CpuCaptureHarness.RenderFrameTimed");

        using RaviaTestHost<M14SharedFormScene> host = RaviaTestHost.CreateSoftwareOnly(
            new M14SharedFormScene(),
            logicalWidth: 960f,
            logicalHeight: 620f,
            cpuPixelProducerFactory: static (w, h) => new SyntheticCpuPixelProducer(w, h));
        host.PumpAndSettle();
        host.AssertNoWgpuInitialized();
        Assert.True(host.ActivePixelBufferCount >= 1);
        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 30, label: "M14SharedFormScene SoftwareOnly");
        host.AssertIdleZeroRenders();
    }

    // Must-Fail #3: SW3 pixel parity budgets, flat-fill mask, exclusions, cyan tinting, non-vacuous guards, & +Infinity JSON safety.
    [Fact]
    public void LaneEW7a_PixelParityComparer_Sw3Budgets_FlatFill_Exclusions_And_Heatmap()
    {
        // 1. Identical images: Psnr == +Infinity -> PsnrDb == null in JSON, SaveArtifacts succeeds cleanly.
        RgbaImage baseImg = CreateSolidImage(100, 100, 40, 80, 120);
        RgbaImage sameImg = CreateSolidImage(100, 100, 40, 80, 120);
        PixelParityReport identical = CpuGpuParityComparer.Compare(baseImg, sameImg, PixelParityBudget.Sw3Default);
        Assert.True(identical.Passed);
        Assert.True(double.IsPositiveInfinity(identical.GeneralReport.Psnr));
        Assert.Null(identical.ToSummaryJson().PsnrDb);

        PixelParityReport pngCompare = CpuGpuParityComparer.ComparePngBytes(baseImg.ToPngBytes(), sameImg.ToPngBytes());
        Assert.True(pngCompare.Passed);

        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-e7a-parity-" + Guid.NewGuid().ToString("N"));
        try
        {
            IReadOnlyList<string> saved = identical.SaveArtifacts(tempDir, "identical-case");
            Assert.Equal(5, saved.Count);
            foreach (string path in saved)
            {
                Assert.True(File.Exists(path), $"Expected artifact at {path}");
            }

            // Verify source-generated JSON round-trip on identical-image parity.json (PsnrDb == null) + compact context.
            string parityJson = File.ReadAllText(saved[4]);
            PixelParitySummaryJson? parsedSummary = JsonSerializer.Deserialize(
                parityJson,
                RaviaTestingJsonContext.Default.PixelParitySummaryJson);
            Assert.NotNull(parsedSummary);
            Assert.True(parsedSummary!.Passed);
            Assert.Null(parsedSummary.PsnrDb);

            string compactSummaryJson = JsonSerializer.Serialize(
                parsedSummary,
                RaviaTestingCompactJsonContext.Default.PixelParitySummaryJson);
            Assert.DoesNotContain("\n", compactSummaryJson, StringComparison.Ordinal);
            PixelParitySummaryJson? compactRoundTrip = JsonSerializer.Deserialize(
                compactSummaryJson,
                RaviaTestingCompactJsonContext.Default.PixelParitySummaryJson);
            Assert.NotNull(compactRoundTrip);
            Assert.True(compactRoundTrip!.Passed);
            Assert.Null(compactRoundTrip.PsnrDb);

            // 2. General budget: 200/10,000 pixels (2.0%) with delta 10 passes; 201/10,000 (2.01%) fails.
            RgbaImage withinBudget = CreateSolidImage(100, 100, 40, 80, 120);
            for (int i = 0; i < 200; i++)
            {
                withinBudget.Pixels[i * 4] = 50; // delta = 10 > 4
            }

            PixelParityReport passReport = CpuGpuParityComparer.Compare(baseImg, withinBudget, PixelParityBudget.Sw3Default);
            Assert.True(passReport.Passed);
            Assert.Equal(200, passReport.GeneralReport.DiffPixelCount);

            RgbaImage overBudget = CreateSolidImage(100, 100, 40, 80, 120);
            for (int i = 0; i < 201; i++)
            {
                overBudget.Pixels[i * 4] = 50;
            }

            PixelParityReport failReport = CpuGpuParityComparer.Compare(baseImg, overBudget, PixelParityBudget.Sw3Default);
            Assert.False(failReport.Passed);
            Assert.False(failReport.GeneralBudgetPassed);
            RaviaAssertionException ex = Assert.Throws<RaviaAssertionException>(
                () => failReport.ThrowIfFailed("OverBudget", tempDir, "over-budget"));
            Assert.Equal(5, ex.ArtifactPaths.Count);

            // 3. Non-vacuous global guard: 100%-excluded image fails loudly!
            PixelParityBudget allExcludedBudget = PixelParityBudget.Sw3Default with
            {
                ExclusionRegions = [new ParityExclusionRegion("FullScreen", new UiRect(0f, 0f, 100f, 100f), "Test full exclude")],
            };
            PixelParityReport vacuous = CpuGpuParityComparer.Compare(baseImg, sameImg, allExcludedBudget);
            Assert.False(vacuous.Passed);
            Assert.False(vacuous.GeneralBudgetPassed);
            Assert.Equal(0, vacuous.GeneralReport.EvaluatedPixelCount);
            Assert.Contains("0 pixels", vacuous.FailureSummary, StringComparison.Ordinal);

            // 4. Flat-fill interior tolerance (<= 2/255 passes, 3/255 fails and tints cyan in-place on DiffHeatmap & SideBySide).
            RgbaImage flatDelta2 = CreateSolidImage(100, 100, 40, 80, 120);
            flatDelta2.Pixels[((20 * 100) + 20) * 4] = 42; // delta = 2
            PixelParityBudget flatBudget = PixelParityBudget.Sw3Default with
            {
                FlatFillRegions = [new ParityFlatFillRegion("Interior", new UiRect(10f, 10f, 30f, 30f))],
            };
            Assert.True(CpuGpuParityComparer.Compare(baseImg, flatDelta2, flatBudget).Passed);

            RgbaImage flatDelta3 = CreateSolidImage(100, 100, 40, 80, 120);
            flatDelta3.Pixels[((20 * 100) + 20) * 4] = 43; // delta = 3 > 2 (still <= 4 general!)
            PixelParityReport flatFail = CpuGpuParityComparer.Compare(baseImg, flatDelta3, flatBudget);
            Assert.False(flatFail.Passed);
            Assert.True(flatFail.GeneralBudgetPassed);
            Assert.False(flatFail.FlatFillBudgetsPassed);
            Assert.Single(flatFail.FlatFillResults);
            Assert.Equal(3, flatFail.FlatFillResults[0].MaxObservedChannelDelta);
            Assert.Equal(((byte)0, (byte)230, (byte)255, (byte)255), flatFail.DiffHeatmap.ReadPixel(20, 20));
            // Verify in-place cyan tint on SideBySide right-hand heatmap panel at offsetX = (100 * 2) + 4 = 204.
            Assert.Equal(((byte)0, (byte)230, (byte)255, (byte)255), flatFail.SideBySide.ReadPixel(204 + 20, 20));

            // 5. Non-vacuous flat-fill guard: out-of-bounds mask evaluates 0 pixels and fails.
            PixelParityBudget oobFlatBudget = PixelParityBudget.Sw3Default with
            {
                FlatFillRegions = [new ParityFlatFillRegion("OutOfBounds", new UiRect(500f, 500f, 20f, 20f))],
            };
            PixelParityReport oobFlat = CpuGpuParityComparer.Compare(baseImg, sameImg, oobFlatBudget);
            Assert.False(oobFlat.Passed);
            Assert.False(oobFlat.FlatFillBudgetsPassed);
            Assert.Equal(0, oobFlat.FlatFillResults[0].EvaluatedPixelCount);

            // 6. Exclusion region with dpiScale=2 skips huge delta in logical (10..20, 10..20) -> physical (20..40, 20..40).
            RgbaImage excludedDelta = CreateSolidImage(100, 100, 40, 80, 120);
            for (int y = 20; y < 40; y++)
            {
                for (int x = 20; x < 40; x++)
                {
                    int idx = ((y * 100) + x) * 4;
                    excludedDelta.Pixels[idx] = 250;
                }
            }

            PixelParityBudget logicalExclBudget = PixelParityBudget.Sw3Default with
            {
                ExclusionRegions = [new ParityExclusionRegion("GlassPanel", new UiRect(10f, 10f, 10f, 10f), "LiquidGlass", IsPhysicalPixels: false)],
            };
            PixelParityReport exclPass = CpuGpuParityComparer.Compare(baseImg, excludedDelta, logicalExclBudget, dpiScale: 2f);
            Assert.True(exclPass.Passed);
            Assert.Single(exclPass.AppliedExclusionRegions);
            Assert.Equal(20f, exclPass.AppliedExclusionRegions[0].Bounds.X);

            // 7. Dimension mismatch fails cleanly.
            RgbaImage smaller = CreateSolidImage(50, 50, 40, 80, 120);
            PixelParityReport dimMismatch = CpuGpuParityComparer.Compare(baseImg, smaller, flatBudget);
            Assert.False(dimMismatch.Passed);
            Assert.False(dimMismatch.DimensionsMatch);
            Assert.False(dimMismatch.FlatFillBudgetsPassed);

            // 8. Invalid dpiScale and non-finite budget ratios throw ArgumentOutOfRangeException.
            Assert.Throws<ArgumentOutOfRangeException>(() => CpuGpuParityComparer.Compare(baseImg, sameImg, dpiScale: 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => CpuGpuParityComparer.Compare(baseImg, sameImg, dpiScale: float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => CpuGpuParityComparer.Compare(
                baseImg,
                sameImg,
                PixelParityBudget.Sw3Default with { GeneralMaxDiffPixelRatio = double.NaN }));
            Assert.Throws<ArgumentOutOfRangeException>(() => CpuGpuParityComparer.Compare(
                baseImg,
                sameImg,
                PixelParityBudget.Sw3Default with { FlatFillMaxDiffPixelRatio = double.PositiveInfinity }));

            // 9. CollectGpuOnlyFxExclusions detects BackdropActive, ForegroundBlurPx, MeshGradient fill, LightScene, and Video.
            using RaviaTestHost<GpuFxExclusionFixtureScene> fxHost = RaviaTestHost.CreateSoftwareOnly(
                new GpuFxExclusionFixtureScene(),
                logicalWidth: 320f,
                logicalHeight: 200f,
                cpuPixelProducerFactory: static (w, h) => new SyntheticCpuPixelProducer(w, h));
            IReadOnlyList<ParityExclusionRegion> fxExclusions =
                CpuGpuParityComparer.CollectGpuOnlyFxExclusions(fxHost.Arena, fxHost.GetTree());
            Assert.Contains(fxExclusions, r => r.Label == "fx-glass");
            Assert.Contains(fxExclusions, r => r.Label == "fx-fg-blur");
            Assert.Contains(fxExclusions, r => r.Label == "fx-mesh");
            Assert.Contains(fxExclusions, r => r.Label == "fx-light");
            Assert.Contains(fxExclusions, r => r.Label == "fx-video");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    // Must-Fail #4: 0-drift layout parity and drift detection.
    [Fact]
    public async Task LaneEW7a_LayoutParityComparer_ZeroDrift_And_DriftDetection()
    {
        using RaviaTestHost<M14SharedFormScene> hostA = RaviaTestHost.CreateSoftwareOnly(
            new M14SharedFormScene(),
            logicalWidth: 960f,
            logicalHeight: 620f,
            cpuPixelProducerFactory: static (w, h) => new SyntheticCpuPixelProducer(w, h));
        using RaviaTestHost<M14SharedFormScene> hostB = RaviaTestHost.CreateSoftwareOnly(
            new M14SharedFormScene(),
            logicalWidth: 960f,
            logicalHeight: 620f,
            cpuPixelProducerFactory: static (w, h) => new SyntheticCpuPixelProducer(w, h));

        hostA.PumpAndSettle();
        hostB.PumpAndSettle();

        LayoutParityReport clean = hostA.AssertLayoutMatches(hostB, maxRectDriftPx: 0f);
        Assert.True(clean.Passed);
        Assert.True(clean.ViewportMatched);
        Assert.Equal(0f, clean.MaxObservedDriftPx);
        Assert.Empty(clean.Drifts);
        Assert.True(clean.ComparedNodeCount > 10);

        // Verify LayoutParityReport serializes cleanly through both indented and compact NativeAOT JSON contexts.
        string compactLayoutJson = JsonSerializer.Serialize(
            clean,
            RaviaTestingCompactJsonContext.Default.LayoutParityReport);
        Assert.DoesNotContain("\n", compactLayoutJson, StringComparison.Ordinal);
        LayoutParityReport? parsedLayout = JsonSerializer.Deserialize(
            compactLayoutJson,
            RaviaTestingJsonContext.Default.LayoutParityReport);
        Assert.NotNull(parsedLayout);
        Assert.True(parsedLayout!.Passed);
        Assert.Equal(clean.ComparedNodeCount, parsedLayout.ComparedNodeCount);

        // Perturb state on hostB -> detects exact Text drift.
        await hostB.TapAsync(UiTarget.ByKey("m14-submit-btn"));
        LayoutParityReport textDrift = LayoutParityComparer.Compare(hostA.GetTree(), hostB.GetTree(), maxRectDriftPx: 0f);
        Assert.False(textDrift.Passed);
        Assert.Contains(textDrift.Drifts, d => d.Field == "Text");
        Assert.Throws<RaviaAssertionException>(() => hostA.AssertLayoutMatches(hostB));

        // Perturb viewport size -> detects Viewport drift.
        await hostB.SetViewportAsync(800f, 600f);
        LayoutParityReport vpDrift = LayoutParityComparer.Compare(hostA.GetTree(), hostB.GetTree(), maxRectDriftPx: 0f);
        Assert.False(vpDrift.Passed);
        Assert.False(vpDrift.ViewportMatched);
        Assert.Contains(vpDrift.Drifts, d => d.Field == "Viewport");

        Assert.Throws<ArgumentOutOfRangeException>(() => LayoutParityComparer.Compare(hostA.GetTree(), hostB.GetTree(), -1f));
    }

    // Must-Fail #5: All 7 DeterministicRendererProbe scenarios, forced-mode host, attempt recording, & resize isolation.
    [Fact]
    public async Task LaneEW7a_ForcedMode_TestHost_AutoFallback_And_AllSevenStartupScenarios()
    {
        // Scenario 1: Primary hardware GPU succeeds.
        DeterministicRendererProbe p1 = DeterministicRendererProbe.HardwareSuccess();
        RendererStartupSimulationResult s1 = RaviaSoftwareTestSession.SimulateStartup(RaviaRendererMode.Auto, p1);
        Assert.True(s1.Succeeded);
        Assert.True(s1.WgpuProbeInvoked);
        Assert.Equal(RaviaRendererBackendKind.HardwareGpu, s1.RendererInfo.ActiveBackend);
        Assert.Single(s1.Attempts);

        // Scenario 2: First hardware device fails; second succeeds.
        DeterministicRendererProbe p2 = DeterministicRendererProbe.FailedFirstDeviceThenHardwareSuccess();
        RendererStartupSimulationResult s2 = RaviaSoftwareTestSession.SimulateStartup(RaviaRendererMode.Auto, p2);
        Assert.True(s2.Succeeded);
        Assert.Equal(RaviaRendererBackendKind.HardwareGpu, s2.RendererInfo.ActiveBackend);
        Assert.Equal(2, s2.Attempts.Count);
        Assert.Equal(RaviaRendererFailureStage.DeviceCreation, s2.RendererInfo.LastFailureStage);

        // Scenario 3: Hardware fails; system software GPU adapter succeeds.
        DeterministicRendererProbe p3 = DeterministicRendererProbe.SystemSoftwareAdapterSuccess();
        RendererStartupSimulationResult s3 = RaviaSoftwareTestSession.SimulateStartup(RaviaRendererMode.Auto, p3);
        Assert.True(s3.Succeeded);
        Assert.Equal(RaviaRendererBackendKind.SystemSoftwareGpu, s3.RendererInfo.ActiveBackend);
        Assert.Equal(2, s3.Attempts.Count);
        Assert.True(s3.Attempts[1].IsFallbackAdapter);

        // Scenario 4: Missing hardware + system software -> BuiltInCpu + presenter.
        DeterministicRendererProbe p4 = DeterministicRendererProbe.MissingAdapterAndApiFallbackToCpu();
        RendererStartupSimulationResult s4 = RaviaSoftwareTestSession.SimulateStartup(RaviaRendererMode.Auto, p4);
        Assert.True(s4.Succeeded);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, s4.RendererInfo.ActiveBackend);
        Assert.False(s4.RendererInfo.WgpuInitialized);
        Assert.Equal(4, s4.Attempts.Count);

        // Scenario 5: Surface creation failure -> BuiltInCpu + presenter.
        DeterministicRendererProbe p5 = DeterministicRendererProbe.FailedSurfaceFallbackToCpu();
        RendererStartupSimulationResult s5 = RaviaSoftwareTestSession.SimulateStartup(RaviaRendererMode.Auto, p5);
        Assert.True(s5.Succeeded);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, s5.RendererInfo.ActiveBackend);
        Assert.Equal(RaviaRendererFailureStage.SurfaceCreation, s5.RendererInfo.LastFailureStage);
        Assert.Equal(4, s5.Attempts.Count);

        // Scenario 6a: Forced SoftwareOnly never touches wgpu.
        DeterministicRendererProbe p6a = DeterministicRendererProbe.ForcedModeFixture(isSoftwareCompiled: true);
        RendererStartupSimulationResult s6a = RaviaSoftwareTestSession.SimulateStartup(RaviaRendererMode.SoftwareOnly, p6a);
        Assert.True(s6a.Succeeded);
        Assert.False(s6a.WgpuProbeInvoked);
        Assert.False(p6a.WgpuProbeInvoked);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, s6a.RendererInfo.ActiveBackend);

        // Scenario 6b: Forced SoftwareOnly when !IsSoftwareCompiled fails UnsupportedMode without calling TryCreateBuiltInCpu or wgpu.
        DeterministicRendererProbe p6b = DeterministicRendererProbe.ForcedModeFixture(isSoftwareCompiled: false);
        RendererStartupSimulationResult s6b = RaviaSoftwareTestSession.SimulateStartup(RaviaRendererMode.SoftwareOnly, p6b);
        Assert.False(s6b.Succeeded);
        Assert.False(s6b.WgpuProbeInvoked);
        Assert.Equal(0, p6b.BuiltInCpuAttemptCount);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, s6b.Failure!.Value.FailureStage);

        // Scenario 6c: Auto + PreferSystemSoftwareAdapter failing system software falls straight to BuiltInCpu without retrying HardwareGpu!
        DeterministicRendererProbe p6c = DeterministicRendererProbe.MissingAdapterAndApiFallbackToCpu();
        RendererStartupSimulationResult s6c = RaviaSoftwareTestSession.SimulateStartup(
            RaviaRendererMode.Auto,
            p6c,
            environmentOverride: "system-software");
        Assert.True(s6c.Succeeded);
        Assert.Equal(0, p6c.HardwareAttemptCount);
        Assert.Equal(1, p6c.SystemSoftwareAttemptCount);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, s6c.RendererInfo.ActiveBackend);

        // Scenario 6d: HardwareOnly ignores RAVIA_RENDERER=software and fails without calling system software or CPU.
        DeterministicRendererProbe p6d = DeterministicRendererProbe.MissingAdapterAndApiFallbackToCpu();
        RendererStartupSimulationResult s6d = RaviaSoftwareTestSession.SimulateStartup(
            RaviaRendererMode.HardwareOnly,
            p6d,
            environmentOverride: "software");
        Assert.False(s6d.Succeeded);
        Assert.True(s6d.Resolution.IgnoredEnvironmentOverride);
        Assert.Equal(0, p6d.SystemSoftwareAttemptCount);
        Assert.Equal(0, p6d.BuiltInCpuAttemptCount);

        // Scenario 7: All backends fail terminally (both CPU init failure and presenter init failure).
        DeterministicRendererProbe p7 = DeterministicRendererProbe.TerminalAllBackendsFailed(failAtPresenter: false);
        RendererStartupSimulationResult s7 = RaviaSoftwareTestSession.SimulateStartup(RaviaRendererMode.Auto, p7);
        Assert.False(s7.Succeeded);
        Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, s7.Failure!.Value.FailureStage);

        DeterministicRendererProbe p7b = DeterministicRendererProbe.TerminalAllBackendsFailed(failAtPresenter: true);
        RendererStartupSimulationResult s7b = RaviaSoftwareTestSession.SimulateStartup(RaviaRendererMode.Auto, p7b);
        Assert.False(s7b.Succeeded);
        Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, s7b.Failure!.Value.FailureStage);

        // RaviaTestHost forced SoftwareOnly: policy metadata, startup attempt recording, and resize isolation.
        using RaviaTestHost<M14SharedFormScene> swHost = RaviaTestHost.Create(
            new M14SharedFormScene(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 960f,
                LogicalHeight = 620f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                RendererEnvironmentOverride = "hardware",
                EnableGpuRendering = true,
                CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h),
            });

        swHost.AssertNoWgpuInitialized();
        Assert.True(swHost.RendererResolution.IgnoredEnvironmentOverride);
        Assert.True(swHost.RendererInfo.IgnoredEnvironmentOverride);
        Assert.Equal(RenderCapabilities.None, swHost.ActiveCapabilities);
        Assert.Single(swHost.RendererStartupAttempts);
        Assert.True(swHost.RendererStartupAttempts[0].Succeeded);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, swHost.RendererStartupAttempts[0].BackendKind);

        // Resizing must NOT pollute RendererStartupAttempts.
        await swHost.SetViewportAsync(640f, 480f);
        RgbaImage resizedShot = await swHost.CaptureScreenshotAsync();
        Assert.Equal(640, resizedShot.Width);
        Assert.Equal(480, resizedShot.Height);
        Assert.Single(swHost.RendererStartupAttempts);

        // Auto + RAVIA_RENDERER=software resolves to SoftwareOnly and sets RenderCapabilities.None without touching wgpu.
        using RaviaTestHost<M14SharedFormScene> envSwHost = RaviaTestHost.Create(
            new M14SharedFormScene(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 640f,
                LogicalHeight = 400f,
                RendererMode = RaviaRendererMode.Auto,
                RendererEnvironmentOverride = "software",
                EnableGpuRendering = true,
                CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h),
            });
        envSwHost.AssertNoWgpuInitialized();
        Assert.Equal(RenderCapabilities.None, envSwHost.ActiveCapabilities);
        Assert.Equal(RaviaRendererPreferenceSource.EnvironmentOverride, envSwHost.RendererResolution.Source);

        // Fail-fast null factory throws RaviaRendererSelectionException cleanly (and disposes resources via ctor catch).
        Assert.Throws<RaviaRendererSelectionException>(() =>
            RaviaTestHost.CreateSoftwareOnly(
                new M14SharedFormScene(),
                cpuPixelProducerFactory: static (_, _) => null!,
                eagerActivate: true));
    }

    // Must-Fail #6: Full 3x3 SW3 benchmark matrix, budgets, 0 B render GC, 0 idle, & indented/compact AOT JSON round-trip.
    [Fact]
    public async Task LaneEW7a_BenchmarkHarness_Sw3Matrix_Metrics_And_AotSafeReports()
    {
        var options = new M14BenchmarkOptions
        {
            SuiteLabel = "Wave 7A E7a Synthetic CPU Matrix",
            MachineLabel = "TestRunner-CPU",
            RendererMode = RaviaRendererMode.SoftwareOnly,
            WarmupFrames = 2,
            MeasuredFrames = 5,
            ColdStartIterations = 1,
            IdleChecks = 3,
            CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h),
            Resolutions = M14BenchmarkResolution.Sw3DefaultMatrix,
            Workloads = M14BenchmarkWorkload.Sw3DefaultWorkloads,
        };

        M14BenchmarkReport report = await M14BenchmarkHarness.RunAsync(
            static () => new M14SharedFormScene(),
            options);

        Assert.Equal(9, report.Entries.Count);
        Assert.True(report.IncludesHeadlessReadbackCopy);
        Assert.True(report.AllZeroGcPassed);
        Assert.True(report.AllIdleZeroPassed);
        Assert.True(report.AllMemoryBudgetsPassed);

        const ulong sixtyFourMiB = 64UL * 1024UL * 1024UL;
        foreach (M14BenchmarkEntry entry in report.Entries)
        {
            Assert.False(entry.WgpuInitialized);
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, entry.ActiveBackend);
            Assert.InRange(entry.ActivePixelBufferCount, 1, 2);
            Assert.True(entry.EstimatedPixelBuffersBytes <= sixtyFourMiB, $"{entry.Resolution.Name} exceeded 64 MiB");
            Assert.Equal(0, entry.IdleFrameSubmissions);
            Assert.Equal(0L, entry.SteadyStateRenderAllocBytes);
            Assert.True(entry.FrameTimeP50Ms <= entry.FrameTimeP95Ms + 1e-6);
            Assert.True(entry.FrameTimeP95Ms <= entry.FrameTimeMaxMs + 1e-6);
            Assert.Equal(entry.Resolution.Name == "960x620@1x", entry.EnforceInteractiveFpsGoal);
        }

        string md = M14BenchmarkReportFormatter.ToMarkdown(report);
        Assert.Contains("Wave 7A E7a Synthetic CPU Matrix", md, StringComparison.Ordinal);
        Assert.Contains("Includes Headless Readback Copy", md, StringComparison.Ordinal);
        Assert.Contains("3840x2160@1x", md, StringComparison.Ordinal);
        Assert.Contains("SW3 Budget Summary", md, StringComparison.Ordinal);

        // Verify BOTH indented:true and indented:false NativeAOT JSON contexts serialize and round-trip losslessly.
        string jsonIndented = M14BenchmarkReportFormatter.ToJson(report, indented: true);
        string jsonCompact = M14BenchmarkReportFormatter.ToJson(report, indented: false);
        Assert.Contains("\n", jsonIndented, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", jsonCompact, StringComparison.Ordinal);

        M14BenchmarkReport roundTrippedA = M14BenchmarkReportFormatter.FromJson(jsonIndented);
        M14BenchmarkReport roundTrippedB = M14BenchmarkReportFormatter.FromJson(jsonCompact);
        Assert.Equal(report.SuiteLabel, roundTrippedA.SuiteLabel);
        Assert.Equal(report.Entries.Count, roundTrippedA.Entries.Count);
        Assert.Equal(report.Entries.Count, roundTrippedB.Entries.Count);
        Assert.Equal(report.Entries[0].Resolution.PhysicalWidth, roundTrippedB.Entries[0].Resolution.PhysicalWidth);
        Assert.Equal(report.Entries[8].Resolution.PhysicalWidth, roundTrippedB.Entries[8].Resolution.PhysicalWidth);

        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-e7a-bench-" + Guid.NewGuid().ToString("N"));
        try
        {
            (string mdPath, string jsonPath) = M14BenchmarkReportFormatter.SaveReportFiles(report, tempDir, "sw3-baseline");
            Assert.True(File.Exists(mdPath));
            Assert.True(File.Exists(jsonPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    // Must-Fail #8: Interactive LaneEShowcasePage & M14ShowcaseShell tab 4 (0 VisualLinter issues, 0 B GC, 0 idle).
    [Fact]
    public async Task LaneEW7a_ShowcasePage_And_LearnSnippets_InteractiveAndZeroGc()
    {
        using RaviaTestHost<M14ShowcaseShell> shellHost = RaviaTestHost.CreateSoftwareOnly(
            new M14ShowcaseShell(initialTab: 4, requestedMode: RaviaRendererMode.SoftwareOnly),
            logicalWidth: 960f,
            logicalHeight: 620f,
            cpuPixelProducerFactory: static (w, h) => new SyntheticCpuPixelProducer(w, h));

        shellHost.AssertNoWgpuInitialized();
        shellHost.PumpAndSettle();

        UiElementRef? statusNode = await shellHost.FindByKeyAsync("lane-e-status");
        Assert.NotNull(statusNode);
        Assert.Contains("E7b Live", statusNode!.Text, StringComparison.Ordinal);
        Assert.NotNull(await shellHost.FindByKeyAsync("lane-e-caps-summary"));
        Assert.NotNull(await shellHost.FindByKeyAsync("lane-e-parity-swatch"));
        shellHost.AssertNoVisualIssues();
        shellHost.AssertIdleZeroRenders();

        // Tap policy buttons and verify live SW1 policy resolution updates.
        await shellHost.TapAsync(UiTarget.ByKey("lane-e-mode-hw"));
        await shellHost.TapAsync(UiTarget.ByKey("lane-e-env-sw"));
        Assert.Contains("HardwareOnly", (await shellHost.FindByKeyAsync("lane-e-policy-effective"))!.Text, StringComparison.Ordinal);
        Assert.Contains("IgnoredEnv: True", (await shellHost.FindByKeyAsync("lane-e-policy-ignored"))!.Text, StringComparison.Ordinal);

        await shellHost.TapAsync(UiTarget.ByKey("lane-e-mode-auto"));
        Assert.Contains("SoftwareOnly", (await shellHost.FindByKeyAsync("lane-e-policy-effective"))!.Text, StringComparison.Ordinal);
        Assert.Contains("EnvironmentOverride", (await shellHost.FindByKeyAsync("lane-e-policy-source"))!.Text, StringComparison.Ordinal);

        await shellHost.TapAsync(UiTarget.ByKey("lane-e-force-sys-toggle"));
        Assert.Contains("PreferSysSw=True", (await shellHost.FindByKeyAsync("lane-e-policy-effective"))!.Text, StringComparison.Ordinal);

        await shellHost.TapAsync(UiTarget.ByKey("lane-e-env-invalid"));
        Assert.Contains("EnvValid: False", (await shellHost.FindByKeyAsync("lane-e-policy-ignored"))!.Text, StringComparison.Ordinal);

        shellHost.AssertNoVisualIssues();
        shellHost.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "LaneEShowcasePage inside M14ShowcaseShell");
        shellHost.AssertIdleZeroRenders();

        // Also mount LaneEShowcasePage standalone.
        using RaviaTestHost<LaneEShowcasePage> pageHost = RaviaTestHost.CreateSoftwareOnly(
            new LaneEShowcasePage(),
            logicalWidth: 960f,
            logicalHeight: 620f,
            cpuPixelProducerFactory: static (w, h) => new SyntheticCpuPixelProducer(w, h));
        pageHost.PumpAndSettle();
        Assert.NotNull(await pageHost.FindByKeyAsync("lane-e-status"));
        pageHost.AssertNoVisualIssues();
        pageHost.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "LaneEShowcasePage standalone");
        pageHost.AssertIdleZeroRenders();

        // Verify LaneEW7aSnippets.cs structure, self-contained demo card, 4 regions, and zero samples/ dependency.
        string repoRoot = LocateRepoRoot();
        string snippetPath = Path.Combine(repoRoot, "learn", "snippets", "Ravia.Learn.Snippets", "LaneEW7aSnippets.cs");
        Assert.True(File.Exists(snippetPath), $"Expected snippet file at '{snippetPath}'.");
        string snippetSource = File.ReadAllText(snippetPath);
        Assert.Contains("namespace Ravia.Learn.Snippets;", snippetSource, StringComparison.Ordinal);
        Assert.Contains("class CpuFallbackDemoCard", snippetSource, StringComparison.Ordinal);
        Assert.Contains("#region CpuCaptureHarnessExample", snippetSource, StringComparison.Ordinal);
        Assert.Contains("#region CpuGpuParityExample", snippetSource, StringComparison.Ordinal);
        Assert.Contains("#region ForcedModeAndStartupSimulationExample", snippetSource, StringComparison.Ordinal);
        Assert.Contains("#region Sw3BenchmarkRunnerExample", snippetSource, StringComparison.Ordinal);
        Assert.DoesNotContain("Ravia.Samples.M14", snippetSource, StringComparison.Ordinal);
    }

    private static string LocateRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate RaviaUi.slnx ancestor directory.");
    }
}

[Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.GpuRequired)]
[Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuGpuParity)]
public sealed class LaneEW7aGpuParityAndHeadlessTests
{
    // Must-Fail #7: Trait-separated GPU suite verifying TryCreateWithReport recording, resize isolation, 0 layout drift, & non-throwing parity session.
    [Fact]
    public async Task LaneEW7a_GpuSeparatedSuite_LayoutParity_And_HeadlessReportRecording()
    {
        using RaviaTestHost<M14SharedFormScene> gpuHost = RaviaTestHost.CreateHardwareOnly(
            new M14SharedFormScene(),
            logicalWidth: 960f,
            logicalHeight: 620f,
            eagerActivate: true);
        using RaviaTestHost<M14SharedFormScene> cpuHost = RaviaTestHost.CreateSoftwareOnly(
            new M14SharedFormScene(),
            logicalWidth: 960f,
            logicalHeight: 620f,
            cpuPixelProducerFactory: static (w, h) => new SyntheticCpuPixelProducer(w, h),
            eagerActivate: true);

        gpuHost.PumpAndSettle();
        cpuHost.PumpAndSettle();

        Assert.True(gpuHost.RendererInfo.WgpuInitialized);
        Assert.Throws<RaviaAssertionException>(() => gpuHost.AssertNoWgpuInitialized());
        Assert.NotEmpty(gpuHost.RendererStartupAttempts);
        int initialAttemptCount = gpuHost.RendererStartupAttempts.Count;

        // 0 layout-rect drift between live GPU host and SoftwareOnly host.
        LayoutParityReport layoutMatch = gpuHost.AssertLayoutMatches(cpuHost, maxRectDriftPx: 0f);
        Assert.True(layoutMatch.Passed);
        Assert.Equal(0f, layoutMatch.MaxObservedDriftPx);

        // Post-startup resize must NOT pollute RendererStartupAttempts.
        await gpuHost.SetViewportAsync(640f, 400f);
        RgbaImage resizedGpu = await gpuHost.CaptureScreenshotAsync();
        Assert.Equal(640, resizedGpu.Width);
        Assert.Equal(400, resizedGpu.Height);
        Assert.Equal(initialAttemptCount, gpuHost.RendererStartupAttempts.Count);

        // Non-throwing RunCpuGpuParityAsync returns valid LayoutReport (Passed=true) + PixelReport metrics.
        CpuGpuComparisonSessionResult parity = await RaviaSoftwareTestSession.RunCpuGpuParityAsync(
            static () => new M14SharedFormScene(),
            logicalWidth: 960f,
            logicalHeight: 620f,
            dpiScale: 1f,
            cpuPixelProducerFactory: static (w, h) => new SyntheticCpuPixelProducer(w, h));

        Assert.True(parity.GpuInfo.WgpuInitialized);
        Assert.False(parity.CpuInfo.WgpuInitialized);
        Assert.NotEmpty(parity.GpuAttempts);
        Assert.NotEmpty(parity.CpuAttempts);
        Assert.True(parity.LayoutReport.Passed);
        Assert.Equal(0f, parity.LayoutReport.MaxObservedDriftPx);
        Assert.True(parity.PixelReport.DimensionsMatch);
        Assert.Equal(960, parity.PixelReport.ExpectedImage.Width);
        Assert.Equal(620, parity.PixelReport.ExpectedImage.Height);
        Assert.True(parity.PixelReport.GeneralReport.EvaluatedPixelCount > 0);

        // Verify RunCpuGpuParityAsync auto-collects GPU-only FX exclusions from gpuHost.Arena.
        CpuGpuComparisonSessionResult fxParity = await RaviaSoftwareTestSession.RunCpuGpuParityAsync(
            static () => new LaneEW7aCpuCaptureAndBenchmarkTests.GpuFxExclusionFixtureScene(),
            logicalWidth: 320f,
            logicalHeight: 200f,
            dpiScale: 1f,
            cpuPixelProducerFactory: static (w, h) => new SyntheticCpuPixelProducer(w, h),
            autoCollectGpuFxExclusions: true);
        Assert.True(fxParity.LayoutReport.Passed);
        Assert.Contains(fxParity.PixelReport.AppliedExclusionRegions, r => r.Label == "fx-glass");
        Assert.Contains(fxParity.PixelReport.AppliedExclusionRegions, r => r.Label == "fx-fg-blur");
        Assert.Contains(fxParity.PixelReport.AppliedExclusionRegions, r => r.Label == "fx-mesh");
        Assert.Contains(fxParity.PixelReport.AppliedExclusionRegions, r => r.Label == "fx-light");
        Assert.Contains(fxParity.PixelReport.AppliedExclusionRegions, r => r.Label == "fx-video");
    }

    // Verify Auto + ForceSystemSoftwareAdapter -> BuiltInCpu fallback lifecycle (capability downgrade + no wgpu re-probe).
    [Fact]
    public async Task LaneEW7a_GpuSeparatedSuite_AutoFallback_DowngradesCapabilities_And_ShortCircuitsCpu()
    {
        int cpuFactoryCalls = 0;
        using RaviaTestHost<M14SharedFormScene> host = RaviaTestHost.Create(
            new M14SharedFormScene(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 640f,
                LogicalHeight = 400f,
                RendererMode = RaviaRendererMode.Auto,
                ForceSystemSoftwareAdapter = true,
                EnableGpuRendering = true,
                CpuPixelProducerFactory = (w, h) =>
                {
                    cpuFactoryCalls++;
                    return new SyntheticCpuPixelProducer(w, h);
                },
            });

        host.PumpAndSettle();
        int initialAttempts = host.RendererStartupAttempts.Count;
        Assert.True(initialAttempts >= 1);

        // On macOS (no WARP/Lavapipe system software adapter), Auto falls back cleanly to BuiltInCpu.
        // On platforms with a real system software adapter (WARP/Lavapipe), SystemSoftwareGpu activates cleanly.
        if (host.RendererInfo.ActiveBackend == RaviaRendererBackendKind.BuiltInCpu)
        {
            Assert.False(host.RendererInfo.WgpuInitialized);
            Assert.Equal(RenderCapabilities.None, host.ActiveCapabilities);
            Assert.Equal(1, cpuFactoryCalls);

            // Subsequent captures short-circuit to _cpuProducer without re-probing wgpu or recreating producer.
            RgbaImage cap1 = await host.CaptureScreenshotAsync();
            RgbaImage cap2 = await host.CaptureScreenshotAsync();
            Assert.Equal(640, cap1.Width);
            Assert.Equal(cap1.Pixels, cap2.Pixels);
            Assert.Equal(1, cpuFactoryCalls);
            Assert.Equal(initialAttempts, host.RendererStartupAttempts.Count);
        }
        else
        {
            Assert.Equal(RaviaRendererBackendKind.SystemSoftwareGpu, host.RendererInfo.ActiveBackend);
            Assert.True(host.RendererInfo.WgpuInitialized);
        }
    }
}
