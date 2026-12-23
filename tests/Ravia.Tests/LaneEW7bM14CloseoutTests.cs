using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Ravia.Samples.M14.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Serial M14 <c>E7b</c> (<c>M14e.2</c>) close-out verification tests covering <c>MF1</c>–<c>MF5</c>:
/// live <c>Ravia.Diagnostics</c> CPU telemetry + <c>0 B</c> GC Perf Pill/Dev Menu, live <c>tiny-skia</c>
/// headless capture/offscreen PNG export &amp; <c>SW3</c> parity vs. Metal GPU, live macOS CPU interactive
/// lifecycle (type/tab/scroll/menu/theme/resize/DPI/secondary window/teardown), all 7 startup scenarios &amp;
/// terminal failure reporting, and <c>ravia</c> CLI <c>--renderer</c> (<c>run</c>, themed <c>preview</c>, <c>doctor</c>).
/// </summary>
public sealed class LaneEW7bM14CloseoutTests
{
    // ── MF1: Live Diagnostics CPU Telemetry, All 4 Collector Paths & Full 0 B GC Loop ─────────────

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public async Task MF1_Diagnostics_LiveBuiltInCpu_Telemetry_And_FullZeroGcOverlayLoop()
    {
        using RaviaTestHost<M14SharedFormScene> host = RaviaTestHost.CreateSoftwareOnly(
            new M14SharedFormScene(),
            logicalWidth: 960f,
            logicalHeight: 620f);

        host.AssertNoWgpuInitialized();
        host.PumpAndSettle();

        var startupSummary = new RaviaDiagnosticsRendererStartupSummary(
            TotalAttempts: host.RendererStartupAttempts.Count,
            WgpuProbed: false,
            Attempts: host.RendererStartupAttempts.ToArray());

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineUiDispatcher(),
            new RaviaDiagnosticsHostOptions(
                ApplicationTitle: "M14 E7b CPU Diagnostics",
                Port: 0,
                RendererStartup: startupSummary));

        await using var driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        // 1. diagnostics.getServerInfo exposes full M14 renderer snapshot & startup attempts.
        DiagnosticsServerInfo info = await driver.GetServerInfoAsync();
        Assert.NotNull(info.Renderer);
        Assert.Equal(RaviaRendererMode.SoftwareOnly, info.Renderer!.RequestedMode);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, info.Renderer.ActiveBackend);
        Assert.Equal(0u, info.Renderer.ActiveCapabilitiesMask);
        Assert.True(info.Renderer.SoftwareCompiled);
        Assert.False(info.Renderer.WgpuInitialized);
        Assert.False(info.Renderer.WgpuProbed);
        Assert.Equal(RaviaRendererFailureStage.None, info.Renderer.LastFailureStage);
        Assert.True(info.Renderer.StartupAttemptCount >= 1);
        Assert.NotEmpty(info.Renderer.StartupAttempts);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, info.Renderer.StartupAttempts[0].BackendKind);
        Assert.True(info.Renderer.StartupAttempts[0].Succeeded);

        // Enable Perf Pill + Dev Menu so steady-state overlay & collector paths are both exercised.
        await driver.SetOverlayOptionsAsync(new DiagnosticsOverlayOptions
        {
            ShowPerfPill = true,
            ShowDevMenu = true,
        });

        // 2. Drive one frame BEFORE profiler.getVram so profiler.getFrames exercises BuildFallbackVramLocked().
        host.Controller.MarkDirty();
        _ = host.Controller.StepIfDirty();

        DiagnosticsProfilerFramesSnapshot framesBeforeVram = await driver.GetProfilerFramesAsync(limit: 20);
        Assert.NotEmpty(framesBeforeVram.Frames);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, framesBeforeVram.Frames[^1].ActiveBackend);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, framesBeforeVram.Vram.ActiveBackend);
        Assert.Equal(RaviaRendererMode.SoftwareOnly, framesBeforeVram.Vram.RequestedMode);
        Assert.False(framesBeforeVram.Vram.WgpuInitialized);
        Assert.Equal(0UL, framesBeforeVram.Vram.SwapchainEstimatedBytes);
        Assert.Equal(0UL, framesBeforeVram.Vram.TotalGpuEstimatedBytes);
        Assert.InRange(framesBeforeVram.Vram.CpuPixelBufferCount, 1, 2);
        Assert.True(framesBeforeVram.Vram.CpuPixelBufferBytes >= 960UL * 620UL * 4UL);

        // 3. Call profiler.getVram (CaptureVramBreakdown) and assert CPU 48 MiB cache budget & 0 GPU VRAM.
        DiagnosticsVramBreakdown vram = await driver.GetVramBreakdownAsync();
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, vram.ActiveBackend);
        Assert.Equal(RaviaRendererMode.SoftwareOnly, vram.RequestedMode);
        Assert.False(vram.WgpuInitialized);
        Assert.False(vram.ComputeShadersSupported);
        Assert.Equal(0UL, vram.SwapchainEstimatedBytes);
        Assert.Equal(0UL, vram.TotalGpuEstimatedBytes);
        Assert.InRange(vram.CpuPixelBufferCount, 1, 2);
        Assert.True(vram.CpuPixelBufferBytes >= 960UL * 620UL * 4UL);
        Assert.Equal(CpuPixelBufferBounds.DefaultImageCacheBytes, vram.ImageCacheBudgetBytes);

        // 4. Subsequent profiler.getFrames exercises RefreshCachedVramFxLocked() and must stay 0 GPU VRAM.
        host.Controller.MarkDirty();
        _ = host.Controller.StepIfDirty();
        DiagnosticsProfilerFramesSnapshot framesAfterVram = await driver.GetProfilerFramesAsync(limit: 20);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, framesAfterVram.Vram.ActiveBackend);
        Assert.Equal(0UL, framesAfterVram.Vram.TotalGpuEstimatedBytes);
        Assert.Equal(0UL, framesAfterVram.Vram.SwapchainEstimatedBytes);
        Assert.InRange(framesAfterVram.Vram.CpuPixelBufferCount, 1, 2);

        // 5. Full steady-state 0 B GC loop across RenderFrame + OnAfterFrame (RecordFrameZeroGc) + AppendOverlay.
        host.Controller.MarkDirty();
        _ = host.Controller.StepIfDirty();

        bool allFullRender = true;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 6; i++)
        {
            host.Controller.MarkDirty();
            FrameStepResult step = host.Controller.StepIfDirty();
            allFullRender &= step.Kind == FrameStepKind.FullRender;
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allFullRender);
        Assert.Equal(0L, delta);
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public async Task MF1_Diagnostics_NullRendererStartup_MobileSafe_And_PerfPillFormatting()
    {
        // Mobile / custom hosts attach without RendererStartup; must produce valid DiagnosticsRendererInfo.
        using RaviaTestHost<M14SharedFormScene> host = RaviaTestHost.CreateSoftwareOnly(
            new M14SharedFormScene(),
            logicalWidth: 640f,
            logicalHeight: 400f);

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineUiDispatcher(),
            new RaviaDiagnosticsHostOptions("Mobile-Like Host", Port: 0));

        await using var driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);
        DiagnosticsServerInfo info = await driver.GetServerInfoAsync();
        Assert.NotNull(info.Renderer);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, info.Renderer!.ActiveBackend);
        Assert.Equal(0, info.Renderer.StartupAttemptCount);
        Assert.Empty(info.Renderer.StartupAttempts);
        Assert.False(info.Renderer.WgpuProbed);

        // Zero-GC Perf Pill formatter & Dev Menu renderer strip formatter checks across all backends.
        Span<byte> pillBuf = stackalloc byte[224];
        int cpuLen = MobileDevMenuOverlay.FormatPerfPillWithFxZeroGc(
            pillBuf, 60, 1.4, 0L, 42.5, 2u, 0u, 0u, 0u, 0u, RaviaRendererBackendKind.BuiltInCpu);
        string cpuText = Encoding.UTF8.GetString(pillBuf[..cpuLen]);
        Assert.Contains("CPU", cpuText, StringComparison.Ordinal);
        Assert.DoesNotContain("SW-GPU", cpuText, StringComparison.Ordinal);

        int sysLen = MobileDevMenuOverlay.FormatPerfPillWithFxZeroGc(
            pillBuf, 45, 5.2, 0L, 50.0, 4u, 1u, 0u, 0u, 0u, RaviaRendererBackendKind.SystemSoftwareGpu);
        string sysText = Encoding.UTF8.GetString(pillBuf[..sysLen]);
        Assert.Contains("SW-GPU", sysText, StringComparison.Ordinal);
        Assert.Contains("fx 1", sysText, StringComparison.Ordinal);

        int hwLen = MobileDevMenuOverlay.FormatPerfPillWithFxZeroGc(
            pillBuf, 120, 0.8, 0L, 38.0, 1u, 0u, 0u, 0u, 0u, RaviaRendererBackendKind.HardwareGpu);
        string hwText = Encoding.UTF8.GetString(pillBuf[..hwLen]);
        Assert.DoesNotContain("CPU", hwText, StringComparison.Ordinal);
        Assert.DoesNotContain("SW-GPU", hwText, StringComparison.Ordinal);

        Span<byte> stripBuf = stackalloc byte[96];
        var cpuRendererInfo = new RaviaRendererInfo(
            RaviaRendererMode.SoftwareOnly,
            RaviaRendererBackendKind.BuiltInCpu,
            RenderCapabilities.None,
            SoftwareCompiled: true,
            WgpuInitialized: false);
        int stripLen = MobileDevMenuOverlay.FormatRendererStripZeroGc(stripBuf, in cpuRendererInfo);
        Assert.Equal("Renderer: BuiltInCpu · Caps: 0x0", Encoding.UTF8.GetString(stripBuf[..stripLen]));

        var sysRendererInfo = new RaviaRendererInfo(
            RaviaRendererMode.Auto,
            RaviaRendererBackendKind.SystemSoftwareGpu,
            RenderCapabilities.BackdropBlur | RenderCapabilities.MeshGradient,
            SoftwareCompiled: true,
            WgpuInitialized: true);
        int sysStripLen = MobileDevMenuOverlay.FormatRendererStripZeroGc(stripBuf, in sysRendererInfo);
        Assert.Contains("SystemSoftwareGpu", Encoding.UTF8.GetString(stripBuf[..sysStripLen]), StringComparison.Ordinal);
        Assert.Contains("Caps: 0x", Encoding.UTF8.GetString(stripBuf[..sysStripLen]), StringComparison.Ordinal);

        // Verify tiny destination returns 0 cleanly without throwing.
        Span<byte> tiny = stackalloc byte[4];
        Assert.Equal(0, MobileDevMenuOverlay.FormatRendererStripZeroGc(tiny, in cpuRendererInfo));
    }

    // ── MF2: Live CPU Capture, Offscreen PNG Export & SW3 Parity vs. Metal GPU ───────────────────

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void MF2_LiveNativeSoftware_CpuCaptureHarness_And_OffscreenPngExport_ZeroWgpu_ZeroGc()
    {
        _ = RaviaGoldenFont.EnsureRegistered();
        FrameArena arena = new();
        try
        {
            var root = new RootSceneWrapper(new M14SharedFormScene());
            var scene = new ComponentScene<RootSceneWrapper>(root);
            arena.SetRenderCapabilities(RenderCapabilities.None);
            ViewportMetrics vm = ViewportMetrics.FromLogical(960f, 620f, 1f);
            FrameBuilder fb = arena.BeginFrame(vm.LogicalWidth, vm.LogicalHeight, vm.DpiScale);
            scene.Render(ref fb, vm);

            ThemePalette dark = ThemePalettes.Dark;

            // 1. Live CpuCaptureHarness.CreateNativeSoftware() PNG capture without wgpu.
            using CpuCaptureHarness harness = CpuCaptureHarness.CreateNativeSoftware();
            CpuPngCaptureResult pngResult = harness.CaptureFramePng(arena, in dark, 960u, 620u);
            Assert.Equal(RaviaStatus.Ok, pngResult.Result.Status);
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, pngResult.Result.RendererInfo.ActiveBackend);
            Assert.False(pngResult.Result.RendererInfo.WgpuInitialized);
            Assert.Equal(1, harness.ActivePixelBufferCount);
            Assert.NotNull(pngResult.PngBytes);
            Assert.True(pngResult.PngBytes!.Length > 100);
            RgbaImage decoded = PngCodec.Decode(pngResult.PngBytes);
            Assert.Equal(960, decoded.Width);
            Assert.Equal(620, decoded.Height);

            // 2. Steady-state CaptureFrameInto allocates 0 B on managed heap (warm up twice before measuring).
            byte[] reusable = new byte[960 * 620 * 4];
            Assert.Equal(RaviaStatus.Ok, harness.CaptureFrameInto(arena, in dark, 960u, 620u, reusable, out _, out _));
            Assert.Equal(RaviaStatus.Ok, harness.CaptureFrameInto(arena, in dark, 960u, 620u, reusable, out _, out _));
            bool allOk = true;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 4; i++)
            {
                allOk &= harness.CaptureFrameInto(arena, in dark, 960u, 620u, reusable, out _, out _) == RaviaStatus.Ok;
            }

            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(allOk);
            Assert.Equal(0L, delta);

            // 3. Standalone RaviaOffscreenRenderer in SoftwareOnly mode exports valid PNG without GPU.
            var offscreenOpts = new OffscreenRenderOptions(
                width: 640u,
                height: 400u,
                dpiScale: 1f,
                theme: dark,
                rendererMode: RaviaRendererMode.SoftwareOnly);
            using RaviaOffscreenRenderer offscreen = RaviaOffscreenRenderer.CreateStandalone(offscreenOpts);
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, offscreen.RendererInfo.ActiveBackend);
            Assert.False(offscreen.RendererInfo.WgpuInitialized);
            using RaviaEncodedImage exportedPng = offscreen.RenderToPng(static (ref FrameBuilder b) =>
            {
                Style bg = Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                    Padding = Edges.All(24f),
                    Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
                };
                Style label = Style.Default with
                {
                    FontSize = 18f,
                    LineHeight = 24f,
                    FontWeight = 700,
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                };
                _ = b.OpenCol(in bg, 1u, stableKey: 1u);
                _ = b.Text(in label, "CPU Offscreen Export"u8, 1u, stableKey: 2u);
                b.CloseCol();
            });
            RgbaImage offscreenImg = PngCodec.Decode(exportedPng.AsSpan());
            Assert.Equal(640, offscreenImg.Width);
            Assert.Equal(400, offscreenImg.Height);
        }
        finally
        {
            arena.Dispose();
        }
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuGpuParity)]
    public async Task MF2_LiveTinySkia_Vs_MetalGpu_Parity_StaticTypingAndScroll_WithGoldenFont()
    {
        // Static + Interactive Typing + Virtualized Scroll parity on M14SharedFormScene.
        CpuGpuComparisonSessionResult staticParity = await RaviaSoftwareTestSession.RunCpuGpuParityAsync(
            static () => new RootSceneWrapper(new M14SharedFormScene()),
            logicalWidth: 960f,
            logicalHeight: 620f,
            dpiScale: 1f,
            cpuPixelProducerFactory: null);
        Assert.Equal(0f, staticParity.LayoutReport.MaxObservedDriftPx);
        staticParity.PixelReport.ThrowIfFailed();

        CpuGpuComparisonSessionResult interactiveParity = await RaviaSoftwareTestSession.RunCpuGpuParityAsync(
            static () => new RootSceneWrapper(new M14SharedFormScene()),
            logicalWidth: 960f,
            logicalHeight: 620f,
            dpiScale: 1f,
            cpuPixelProducerFactory: null,
            prepareSceneAsync: async (host, ct) =>
            {
                await host.TapAsync(UiTarget.ByKey("m14-note-input"), ct);
                await host.EnterTextAsync(UiTarget.ByKey("m14-note-input"), "M14 CPU parity", ct: ct);
                await host.ScrollUntilVisibleAsync(UiTarget.ByKey("m14-virtual-scroll"), UiTarget.ByText("Item #15"), ct: ct);
                host.PumpAndSettle();
            });
        Assert.Equal(0f, interactiveParity.LayoutReport.MaxObservedDriftPx);
        interactiveParity.PixelReport.ThrowIfFailed();
        Assert.False(interactiveParity.CpuInfo.WgpuInitialized);
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public async Task MF2_LiveTinySkia_Sw3Benchmark_BudgetsAndZeroGc()
    {
        string? reportDir = Environment.GetEnvironmentVariable("RAVIA_M14_SW3_REPORT_DIR");
        bool fullCapture = !string.IsNullOrWhiteSpace(reportDir);

        var cpuOptions = new M14BenchmarkOptions
        {
            SuiteLabel = fullCapture
                ? "M14 SW3 Release Benchmark — Built-In CPU (tiny-skia)"
                : "M14 E7b Live CPU SW3 Verification",
            RendererMode = RaviaRendererMode.SoftwareOnly,
            CpuPixelProducerFactory = null, // live native tiny-skia
            WarmupFrames = fullCapture ? 5 : 2,
            MeasuredFrames = fullCapture ? 30 : 5,
            ColdStartIterations = fullCapture ? 3 : 1,
            IdleChecks = fullCapture ? 5 : 3,
            Resolutions = M14BenchmarkResolution.Sw3DefaultMatrix,
            Workloads = M14BenchmarkWorkload.Sw3DefaultWorkloads,
        };

        M14BenchmarkReport cpuReport = await M14BenchmarkHarness.RunAsync(
            static () => new M14SharedFormScene(),
            cpuOptions);

        Assert.Equal(9, cpuReport.Entries.Count);
        Assert.True(cpuReport.SoftwareCompiled);
        Assert.True(cpuReport.AllZeroGcPassed);
        Assert.True(cpuReport.AllIdleZeroPassed);
        Assert.True(cpuReport.AllMemoryBudgetsPassed);
        Assert.All(cpuReport.Entries, e =>
        {
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, e.ActiveBackend);
            Assert.False(e.WgpuInitialized);
            Assert.Equal(0L, e.SteadyStateRenderAllocBytes);
            Assert.Equal(0, e.IdleFrameSubmissions);
        });

        if (fullCapture)
        {
            Assert.True(cpuReport.AllInteractive1xP95Passed);
            _ = M14BenchmarkReportFormatter.SaveReportFiles(cpuReport, reportDir!, "sw3-cpu");

            var gpuOptions = new M14BenchmarkOptions
            {
                SuiteLabel = "M14 SW3 Release Benchmark — Hardware GPU (wgpu)",
                RendererMode = RaviaRendererMode.HardwareOnly,
                WarmupFrames = 5,
                MeasuredFrames = 30,
                ColdStartIterations = 3,
                IdleChecks = 5,
                Resolutions = M14BenchmarkResolution.Sw3DefaultMatrix,
                Workloads = M14BenchmarkWorkload.Sw3DefaultWorkloads,
            };

            M14BenchmarkReport gpuReport = await M14BenchmarkHarness.RunAsync(
                static () => new M14SharedFormScene(),
                gpuOptions);
            Assert.Equal(9, gpuReport.Entries.Count);
            Assert.True(gpuReport.AllZeroGcPassed);
            Assert.True(gpuReport.AllIdleZeroPassed);
            Assert.True(gpuReport.AllInteractive1xP95Passed);
            _ = M14BenchmarkReportFormatter.SaveReportFiles(gpuReport, reportDir!, "sw3-gpu");
        }
    }

    // ── MF3: Live macOS CPU Interactive Lifecycle (Type, Tab, Scroll, Menu, Theme, Resize, DPI, 2nd Window, Teardown)

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void MF3_LiveMacOsCpu_InteractiveLifecycle_Resize_Dpi_SecondaryWindow_And_Teardown()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        _ = RaviaGoldenFont.EnsureRegistered();
        using var context = new RaviaGpuContext();
        var swOpts = new RaviaSoftwareRendererOptions
        {
            Width = 640u,
            Height = 420u,
            PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul,
            MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
        };
        using var software = new RaviaSoftwareRenderer(in swOpts);
        using MacOsCpuBitmapPresenter presenter = MacOsCpuBitmapPresenter.CreateDetached(640u, 420u, dpiScale: 1f);
        using var frameRenderer = new CpuFrameRenderer(
            context,
            software,
            presenter,
            RaviaRendererMode.SoftwareOnly,
            initialDpiScale: 1f);
        Assert.Equal(2, frameRenderer.ActiveCpuPixelBufferCount);
        Assert.Equal(640UL * 420UL * 4UL * 2UL, frameRenderer.EstimatedPixelBufferBytes);

        ThemePalette dark = ThemePalettes.Dark;
        frameRenderer.SetTheme(in dark);

        using var arena = new FrameArena();
        var sceneRoot = new InteractiveLifecycleScene();
        var scene = new ComponentScene<InteractiveLifecycleScene>(sceneRoot);
        var controller = new FrameLoopController(
            scene,
            arena,
            frameRenderer,
            ViewportMetrics.FromLogical(640f, 420f, 1f));
        controller.SetRenderCapabilities(RenderCapabilities.None);

        // Initial render + settle.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(2, controller.ActiveCpuPixelBufferCount);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

        // Type + Focus traversal (Tab moves across focusable buttons) + Scroll + Menu toggle.
        sceneRoot.TypeText("Hello CPU");
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        Assert.True(controller.HandleKeyDown(KeyCode.Tab));
        _ = controller.StepIfDirty();
        controller.GetFocusedTarget(out _, out uint focus1);
        Assert.Equal(3u, focus1);

        Assert.True(controller.HandleKeyDown(KeyCode.Tab));
        _ = controller.StepIfDirty();
        controller.GetFocusedTarget(out _, out uint focus2);
        Assert.Equal(4u, focus2);

        // Scroll inside live <ScrollView> and verify real visual scroll movement + FullRender on CPU.
        LayoutBox scrollBox = arena.ActiveLayoutBoxes[(int)sceneRoot.ScrollNodeIndex];
        LayoutBox rowBefore = arena.ActiveLayoutBoxes[(int)sceneRoot.FirstRowNodeIndex];
        var wheelEv = new PointerInputEvent(
            PointerEventKind.Scroll,
            scrollBox.X + (scrollBox.Width * 0.5f),
            scrollBox.Y + (scrollBox.Height * 0.5f),
            scrollDeltaX: 0f,
            scrollDeltaY: -80f,
            scrollPhase: ScrollPhase.None,
            precise: true,
            modality: InputModality.Pointer);
        Assert.True(controller.HandlePointerEvent(in wheelEv));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        LayoutBox rowAfter = arena.ActiveLayoutBoxes[(int)sceneRoot.FirstRowNodeIndex];
        Assert.True(rowAfter.Y < rowBefore.Y, $"Expected scrolled row Y ({rowAfter.Y}) < initial Y ({rowBefore.Y}).");

        sceneRoot.ToggleMenu();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // SW2 theme swap triggers clean FullRender on BuiltInCpu (TryRedrawCached -> false).
        ThemePalette light = ThemePalettes.Light;
        controller.SwapThemePalette(in light);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // Resize + DPI 1x -> 2x scale change updates presenter & EstimatedPixelBufferBytes.
        Assert.Equal(FrameStepKind.FullRender, controller.HandleResize(ViewportMetrics.FromLogical(800f, 500f, 2f)).Kind);
        Assert.Equal(1600u, presenter.PresentedWidth);
        Assert.Equal(1000u, presenter.PresentedHeight);
        Assert.Equal(2f, presenter.DpiScale);
        Assert.Equal(1600UL * 1000UL * 4UL * 2UL, frameRenderer.EstimatedPixelBufferBytes);

        // Steady-state 0 B GC + 0 idle renders at Retina 2x.
        sceneRoot.MarkDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

        bool allFullRender = true;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4; i++)
        {
            sceneRoot.MarkDirty();
            allFullRender &= controller.StepIfDirty().Kind == FrameStepKind.FullRender;
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allFullRender);
        Assert.Equal(0L, delta);

        // Secondary window backend inheritance through MacOsWindowManager:
        // verifies RecordPrimaryRendererSelection -> PrimaryRendererStartupSummary & RunSecondaryStartupSequence
        // creates secondary backend with createMetalLayer == false and zero wgpu/GPU probes.
        using var windowManager = new MacOsWindowManager(
            new WindowOptions(Title: "M14 Primary CPU", RendererMode: RaviaRendererMode.SoftwareOnly),
            appConfig: null);
        var primarySelection = new RaviaRendererSelectionResult(
            Succeeded: true,
            PolicyResolution: RaviaRendererPolicyResolver.Resolve(RaviaRendererMode.SoftwareOnly, null, false),
            RendererInfo: frameRenderer.RendererInfo,
            Failure: null,
            TotalAttempts: 1,
            WgpuProbed: false);
        RaviaRendererAttemptRecord[] primaryAttempts =
        [
            new RaviaRendererAttemptRecord(
                AttemptIndex: 0,
                BackendKind: RaviaRendererBackendKind.BuiltInCpu,
                FailureStage: RaviaRendererFailureStage.None,
                StatusCode: (uint)RaviaStatus.Ok,
                Succeeded: true,
                IsFallbackAdapter: false),
        ];
        windowManager.RecordPrimaryRendererSelection(in primarySelection, primaryAttempts);
        Assert.NotNull(windowManager.PrimaryRendererStartupSummary);
        Assert.Equal(1, windowManager.PrimaryRendererStartupSummary!.Value.TotalAttempts);
        Assert.False(windowManager.PrimaryRendererStartupSummary.Value.WgpuProbed);
        Assert.Single(windowManager.PrimaryRendererStartupSummary.Value.Attempts!);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, windowManager.PrimaryRendererStartupSummary.Value.Attempts![0].BackendKind);

        bool observedCreateMetalLayer = true;
        var secondaryProbe = DeterministicRendererProbe.ForcedModeFixture(isSoftwareCompiled: true);
        object secondaryBackend = windowManager.RunSecondaryStartupSequence(
            new WindowOptions(Title: "M14 Secondary CPU", RendererMode: RaviaRendererMode.Auto),
            createBackend: createMetalLayer =>
            {
                observedCreateMetalLayer = createMetalLayer;
                return new object();
            },
            disposeUnattachedBackend: _ => { },
            getMetrics: _ => ViewportMetrics.FromLogical(640f, 420f, 2f),
            createProbe: (_, _) => secondaryProbe,
            takeSession: (_, sel, _) => sel.RendererInfo,
            out RaviaRendererInfo secSessionInfo,
            out RaviaRendererSelectionResult secResult);
        Assert.NotNull(secondaryBackend);
        Assert.False(observedCreateMetalLayer);
        Assert.True(secResult.Succeeded);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, secResult.RendererInfo.ActiveBackend);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, secSessionInfo.ActiveBackend);
        Assert.False(secResult.WgpuProbed);
        Assert.Equal(0, secondaryProbe.HardwareAttemptCount);
        Assert.Equal(0, secondaryProbe.SystemSoftwareAttemptCount);
        Assert.False(secondaryProbe.WgpuProbeInvoked);

        // Clean teardown: ActiveCpuPixelBufferCount drops 2 -> 0 and RefreshCachedVramFxLocked tracks the drop (never pins high-water).
        var collector = new DiagnosticsProfilerCollector();
        RaviaRenderStats liveStats = default;
        collector.RecordFrameZeroGc(controller, in liveStats, 0L);
        DiagnosticsVramBreakdown beforeDisposeVram = collector.CaptureVramBreakdown(controller);
        Assert.Equal(2, beforeDisposeVram.CpuPixelBufferCount);
        Assert.Equal(1600UL * 1000UL * 4UL * 2UL, beforeDisposeVram.CpuPixelBufferBytes);

        frameRenderer.Dispose();
        Assert.Equal(0, frameRenderer.ActiveCpuPixelBufferCount);
        Assert.Equal(0UL, frameRenderer.EstimatedPixelBufferBytes);

        collector.RecordFrameZeroGc(controller, in liveStats, 0L);
        DiagnosticsProfilerFramesSnapshot afterDisposeSnap = collector.GetFramesSnapshot(limit: 5, sinceSequence: 0L);
        Assert.Equal(0, afterDisposeSnap.Vram.CpuPixelBufferCount);
        Assert.Equal(0UL, afterDisposeSnap.Vram.CpuPixelBufferBytes);
        Assert.Equal(0UL, afterDisposeSnap.Vram.TotalGpuEstimatedBytes);
    }

    // ── MF4: All 7 Startup Scenarios & Terminal Failure Reporting ────────────────────────────────

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void MF4_AllSevenStartupScenarios_And_TerminalFailureReporting_NonBlocking()
    {
        // 1. Hardware success
        VerifyScenario(RaviaRendererMode.Auto, DeterministicRendererProbe.HardwareSuccess(), expectedSuccess: true, RaviaRendererBackendKind.HardwareGpu, expectedWgpuInit: true);
        // 2. Failed first hardware device -> succeeds on 2nd hardware attempt
        VerifyScenario(RaviaRendererMode.Auto, DeterministicRendererProbe.FailedFirstDeviceThenHardwareSuccess(), expectedSuccess: true, RaviaRendererBackendKind.HardwareGpu, expectedWgpuInit: true);
        // 3. System CPU adapter success
        VerifyScenario(RaviaRendererMode.Auto, DeterministicRendererProbe.SystemSoftwareAdapterSuccess(), expectedSuccess: true, RaviaRendererBackendKind.SystemSoftwareGpu, expectedWgpuInit: true);
        // 4. Missing adapter/API -> BuiltInCpu fallback
        VerifyScenario(RaviaRendererMode.Auto, DeterministicRendererProbe.MissingAdapterAndApiFallbackToCpu(), expectedSuccess: true, RaviaRendererBackendKind.BuiltInCpu, expectedWgpuInit: false);
        // 5. Failed surface -> BuiltInCpu fallback
        VerifyScenario(RaviaRendererMode.Auto, DeterministicRendererProbe.FailedSurfaceFallbackToCpu(), expectedSuccess: true, RaviaRendererBackendKind.BuiltInCpu, expectedWgpuInit: false);
        // 6a. Forced SoftwareOnly -> never probes wgpu
        DeterministicRendererProbe forcedSwProbe = DeterministicRendererProbe.HardwareSuccess();
        VerifyScenario(RaviaRendererMode.SoftwareOnly, forcedSwProbe, expectedSuccess: true, RaviaRendererBackendKind.BuiltInCpu, expectedWgpuInit: false);
        Assert.Equal(0, forcedSwProbe.HardwareAttemptCount);
        Assert.Equal(0, forcedSwProbe.SystemSoftwareAttemptCount);
        Assert.False(forcedSwProbe.WgpuProbeInvoked);
        // 6b. Forced HardwareOnly respects SW1 over RAVIA_RENDERER=software and never falls back to CPU
        RaviaRendererResolution hwRes = RaviaRendererPolicyResolver.Resolve(RaviaRendererMode.HardwareOnly, "software", forceSystemSoftwareAdapter: false);
        Assert.Equal(RaviaRendererMode.HardwareOnly, hwRes.EffectiveMode);
        Assert.True(hwRes.IgnoredEnvironmentOverride);
        VerifyScenario(RaviaRendererMode.HardwareOnly, DeterministicRendererProbe.MissingAdapterAndApiFallbackToCpu(), expectedSuccess: false, RaviaRendererBackendKind.Unknown, expectedWgpuInit: false);

        // 7. Terminal failure reporting through MacOsWindowManager.TryRunPrimaryStartupSequence (zero modal block).
        var recorder = new RecordingFailureReporter();
        RaviaRendererResolution swRes = RaviaRendererPolicyResolver.Resolve(RaviaRendererMode.SoftwareOnly, null, false);
        bool started = MacOsWindowManager.TryRunPrimaryStartupSequence(
            in swRes,
            isSoftwareCompiled: false,
            recorder,
            createBackend: _ => new object(),
            disposeUnattachedBackend: _ => { },
            createProbe: _ => DeterministicRendererProbe.TerminalAllBackendsFailed(),
            getMetrics: _ => ViewportMetrics.FromLogical(640f, 400f, 1f),
            maxImageCacheBytes: CpuPixelBufferBounds.DefaultImageCacheBytes,
            out object? backend,
            out _);
        Assert.False(started);
        Assert.Null(backend);
        Assert.Equal(1, recorder.CallCount);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, recorder.LastFailure.FailureStage);
        Assert.Single(recorder.LastAttempts);
    }

    // ── MF5: CLI --renderer (preview incl. themed RaviaThemeTokens, run, doctor desktop.software-renderer)

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public async Task MF5_PreviewRunner_And_PreviewCommand_SoftwareMode_PreservesAcrossThemeTokens()
    {
        string outDir = Path.Combine(Path.GetTempPath(), "ravia-e7b-preview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outDir);
        try
        {
            // 1. Direct RaviaPreviewRunner in SoftwareOnly mode (zero wgpu, records ActiveBackend in index.json).
            var desc = new RaviaPreviewDescriptor(
                name: "M14CpuPreview",
                group: "E7b",
                sourceTypeName: typeof(M14SharedFormScene).FullName!,
                sourceMemberName: null,
                viewports: ["desktop"],
                themes: ["dark", "light"],
                factory: static () => new RootSceneWrapper(new M14SharedFormScene()));

            PreviewRunManifest manifest = await RaviaPreviewRunner.RenderAllAsync(
                [desc],
                new PreviewRunOptions
                {
                    OutputDirectory = outDir,
                    RendererMode = RaviaRendererMode.SoftwareOnly,
                    EmitRedlines = false,
                    RunVisualLinter = true,
                });

            Assert.Equal(2, manifest.TotalArtifacts);
            Assert.Equal(0, manifest.TotalErrors);
            Assert.Equal(RaviaRendererMode.SoftwareOnly, manifest.RequestedRendererMode);
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, manifest.ActiveBackend);
            Assert.False(manifest.WgpuInitialized);
            Assert.All(manifest.Artifacts, a =>
            {
                Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, a.ActiveBackend);
                Assert.False(a.WgpuInitialized);
                Assert.True(File.Exists(Path.Combine(outDir, a.PngFile)));
            });

            string indexJson = File.ReadAllText(Path.Combine(outDir, "index.json"));
            Assert.Contains("\"activeBackend\": \"BuiltInCpu\"", indexJson, StringComparison.Ordinal);
            Assert.Contains("\"wgpuInitialized\": false", indexJson, StringComparison.Ordinal);

            // 2. PreviewCommand --renderer=software + --renderer software parsing & invalid value rejection.
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int badRc = await PreviewCommand.RunAsync(
                ["--renderer", "bogus"],
                stdout,
                stderr,
                new StubProcessRunner(),
                CancellationToken.None);
            Assert.Equal(2, badRc);
            Assert.Contains("Unsupported --renderer 'bogus'", stderr.ToString(), StringComparison.Ordinal);

            stderr.GetStringBuilder().Clear();
            int badInlineRc = await PreviewCommand.RunAsync(
                ["--renderer=invalid"],
                stdout,
                stderr,
                new StubProcessRunner(),
                CancellationToken.None);
            Assert.Equal(2, badInlineRc);
            Assert.Contains("Unsupported --renderer 'invalid'", stderr.ToString(), StringComparison.Ordinal);

            // 3. Synthetic assembly exposing [assembly: RaviaThemeTokensAttribute] proves ExecuteInCollectibleAlcAsync
            //    preserves --renderer=software across its PreviewRunOptions palette-cloning path!
            string dllPath = Path.Combine(outDir, "E7bThemedPreview.dll");
            CompileThemedPreviewAssembly(dllPath);
            string themedOut = Path.Combine(outDir, "themed-out");
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int cliRc = await PreviewCommand.RunAsync(
                ["--assembly", dllPath, "--renderer=software", "--themes", "light", "--viewports", "240x120@1:pointer", "--no-redline", "--no-lint", "--out", themedOut],
                stdout,
                stderr,
                new StubProcessRunner(),
                CancellationToken.None);
            Assert.True(cliRc == 0, $"stdout={stdout}\nstderr={stderr}");
            Assert.Contains("E7bThemedPreview.RaviaThemeTokens", stdout.ToString(), StringComparison.Ordinal);
            string themedIndexJson = File.ReadAllText(Path.Combine(themedOut, "index.json"));
            Assert.Contains("\"activeBackend\": \"BuiltInCpu\"", themedIndexJson, StringComparison.Ordinal);
            Assert.Contains("\"wgpuInitialized\": false", themedIndexJson, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, recursive: true);
            }
        }
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public async Task MF5_RunCommand_RendererOption_DesktopForwarding_And_NonDesktopRejection()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "ravia-e7b-run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            string desktopProj = Path.Combine(tmpDir, "DeskApp.csproj");
            File.WriteAllText(
                desktopProj,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);

            string webProj = Path.Combine(tmpDir, "WebApp.csproj");
            File.WriteAllText(
                webProj,
                """
                <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
                  </PropertyGroup>
                </Project>
                """);

            var env = new StubDoctorEnvironment(isMacOs: true);
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            // 1. Valid desktop --renderer software prepends --renderer=software before AppArgs & sets RAVIA_RENDERER.
            int rc = await RunCommand.RunAsync(
                ["-t", "macos", "--renderer", "software", "--dry-run", "--json", "--no-tunnel", desktopProj, "--", "--tab=e"],
                stdout,
                stderr,
                new StubProcessRunner(),
                env,
                new RunCommandDependencies(WorkingDirectory: tmpDir));
            Assert.Equal(0, rc);
            using (JsonDocument doc = JsonDocument.Parse(stdout.ToString()))
            {
                JsonElement root = doc.RootElement;
                Assert.Equal("software", root.GetProperty("renderer").GetString());
                JsonElement cmd = root.GetProperty("commands")[0];
                string[] cmdArgs = cmd.GetProperty("arguments").EnumerateArray().Select(e => e.GetString()!).ToArray();
                int sep = Array.IndexOf(cmdArgs, "--");
                Assert.True(sep >= 0);
                Assert.Equal("--renderer=software", cmdArgs[sep + 1]);
                Assert.Equal("--tab=e", cmdArgs[sep + 2]);
                Assert.Equal("software", cmd.GetProperty("environment").GetProperty("RAVIA_RENDERER").GetString());
            }

            // 2. Inline --renderer=system-software form works cleanly.
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int rcSys = await RunCommand.RunAsync(
                ["--renderer=system-software", "--dry-run", "--json", "--no-tunnel", desktopProj],
                stdout,
                stderr,
                new StubProcessRunner(),
                env,
                new RunCommandDependencies(WorkingDirectory: tmpDir));
            Assert.Equal(0, rcSys);
            using (JsonDocument sysDoc = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.Equal("system-software", sysDoc.RootElement.GetProperty("renderer").GetString());
            }

            // 3. Invalid --renderer value exits with code 2.
            stderr.GetStringBuilder().Clear();
            int rcInvalid = await RunCommand.RunAsync(
                ["--renderer", "vulkan-only", desktopProj],
                stdout,
                stderr,
                new StubProcessRunner(),
                env,
                new RunCommandDependencies(WorkingDirectory: tmpDir));
            Assert.Equal(2, rcInvalid);
            Assert.Contains("Unsupported --renderer", stderr.ToString(), StringComparison.Ordinal);

            // 4. Rejects --renderer on Web target (even under default -t auto!) with --web-renderer guidance.
            stderr.GetStringBuilder().Clear();
            int rcWeb = await RunCommand.RunAsync(
                ["--renderer", "software", "--dry-run", webProj],
                stdout,
                stderr,
                new StubProcessRunner(),
                env,
                new RunCommandDependencies(WorkingDirectory: tmpDir));
            Assert.Equal(2, rcWeb);
            Assert.Contains("--web-renderer", stderr.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tmpDir))
            {
                Directory.Delete(tmpDir, recursive: true);
            }
        }
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void MF5_DoctorProbes_SoftwareRenderer_AllBranches_Pass_Warn_And_Skipped()
    {
        RaviaNativeRendererCapabilities liveCaps = RaviaSoftwareRenderer.QueryNativeCapabilities();
        Assert.True(liveCaps.IsSoftwareCompiled);

        // 1. Skipped on mobile & rust targets.
        var compiledEnv = new StubDoctorEnvironment(isMacOs: true, capsResult: (true, liveCaps, null));
        DoctorCheckResult iosSkipped = DoctorProbes.ProbeSoftwareRenderer(compiledEnv, "ios");
        Assert.Equal("desktop.software-renderer", iosSkipped.Id);
        Assert.Equal(DoctorCheckStatus.Skipped, iosSkipped.Status);
        Assert.False(iosSkipped.Required);

        // 2. Pass on desktop/all when SoftwareCompiled == true.
        DoctorCheckResult desktopPass = DoctorProbes.ProbeSoftwareRenderer(compiledEnv, "macos");
        Assert.Equal(DoctorCheckStatus.Pass, desktopPass.Status);
        Assert.Contains("tiny-skia", desktopPass.Summary, StringComparison.Ordinal);
        Assert.Contains("48 MiB", desktopPass.Summary, StringComparison.Ordinal);

        // 3. Warn when native build omitted software-renderer (IsSoftwareCompiled == false).
        var uncompiledEnv = new StubDoctorEnvironment(isMacOs: true, capsResult: (true, default, null));
        DoctorCheckResult uncompiledWarn = DoctorProbes.ProbeSoftwareRenderer(uncompiledEnv, "all");
        Assert.Equal(DoctorCheckStatus.Warn, uncompiledWarn.Status);
        Assert.Contains("RaviaEnableSoftwareRenderer=false", uncompiledWarn.FixCommand, StringComparison.Ordinal);

        // 4. Warn when native library probe fails / unavailable.
        var missingEnv = new StubDoctorEnvironment(isMacOs: true, capsResult: (false, default, "libravia_native.dylib not found"));
        DoctorCheckResult missingWarn = DoctorProbes.ProbeSoftwareRenderer(missingEnv, "desktop");
        Assert.Equal(DoctorCheckStatus.Warn, missingWarn.Status);
        Assert.Contains("libravia_native.dylib not found", missingWarn.Summary, StringComparison.Ordinal);

        // 5. Default interface implementation on IDoctorEnvironment invokes native query cleanly.
        IDoctorEnvironment defaultImplEnv = new DefaultCapsDoctorEnvironment();
        DoctorCheckResult liveResult = DoctorProbes.ProbeSoftwareRenderer(defaultImplEnv, "desktop");
        Assert.Equal(DoctorCheckStatus.Pass, liveResult.Status);
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void MF5_NativeFlavorTargets_WindowsGuardsThreeFlavor_AndMatchesDirectoryBuildTargets()
    {
        string repoRoot = FindRepoRoot();
        XDocument rootTargets = XDocument.Load(Path.Combine(repoRoot, "Directory.Build.targets"));
        XDocument appTargets = XDocument.Load(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.targets"));
        XDocument nativeTargets = XDocument.Load(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Native.targets"));

        // Both Directory.Build.targets and Ravia.App.targets delegate to the single unified Ravia.App.Native.targets.
        Assert.Contains(
            rootTargets.Descendants("Import"),
            e => (e.Attribute("Project")?.Value ?? string.Empty).EndsWith("Ravia.App.Native.targets", StringComparison.Ordinal));
        Assert.Contains(
            appTargets.Descendants("Import"),
            e => (e.Attribute("Project")?.Value ?? string.Empty).EndsWith("Ravia.App.Native.targets", StringComparison.Ordinal));

        XElement threeLinkDir = Assert.Single(
            nativeTargets.Descendants("RaviaNativeLinkDir"),
            e => e.Value.Contains("native/target/three/", StringComparison.Ordinal));
        string threeCondition = threeLinkDir.Attribute("Condition")?.Value ?? string.Empty;
        Assert.Contains("'$(_RaviaNormalizedNativeFlavor)' == 'three'", threeCondition, StringComparison.Ordinal);
        Assert.Contains("!$([MSBuild]::IsOSPlatform('Windows'))", threeCondition, StringComparison.Ordinal);

        XElement noSoftwareLinkDir = Assert.Single(
            nativeTargets.Descendants("RaviaNativeLinkDir"),
            e => e.Value.Contains("native/target/no-software/", StringComparison.Ordinal));
        string noSwCondition = noSoftwareLinkDir.Attribute("Condition")?.Value ?? string.Empty;
        Assert.Contains("'$(_RaviaCanonSw)' == 'false'", noSwCondition, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Directory.Build.targets"))
                && Directory.Exists(Path.Combine(dir.FullName, "src", "Ravia.App")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate RaviaUi repository root from AppContext.BaseDirectory.");
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public async Task MF5_AdditionalBranches_LanDiagnostics_HeadlessCpu_And_CliEdgeCases()
    {
        // 1. Headless CpuFrameRenderer (non-MacOsCpuBitmapPresenter) reports 1 active pixel buffer.
        using (var context = new RaviaGpuContext())
        {
            var swOpts = new RaviaSoftwareRendererOptions
            {
                Width = 320u,
                Height = 200u,
                PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
                MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
            };
            using var software = new RaviaSoftwareRenderer(in swOpts);
            using var presenter = new NullCpuFramePresenter();
            using var frameRenderer = new CpuFrameRenderer(context, software, presenter, RaviaRendererMode.SoftwareOnly);
            Assert.Equal(1, frameRenderer.ActiveCpuPixelBufferCount);
            Assert.Equal(320UL * 200UL * 4UL, frameRenderer.EstimatedPixelBufferBytes);
        }

        // 2. RaviaDiagnosticsAgent.AttachLan forwards RendererStartup cleanly.
        using (RaviaTestHost<M14SharedFormScene> host = RaviaTestHost.CreateSoftwareOnly(new M14SharedFormScene(), 480f, 320f))
        {
            host.PumpAndSettle();
            var startup = new RaviaDiagnosticsRendererStartupSummary(
                TotalAttempts: 1,
                WgpuProbed: false,
                Attempts: host.RendererStartupAttempts.ToArray());
            string lanToken = RaviaDiagnosticsAgent.GenerateSecureLanToken();
            using RaviaDiagnosticsAgent lanAgent = RaviaDiagnosticsAgent.AttachLan(
                host.Controller,
                new InlineUiDispatcher(),
                new RaviaDiagnosticsHostOptions(
                    ApplicationTitle: "M14 LAN CPU",
                    Port: 0,
                    AuthToken: lanToken,
                    RendererStartup: startup),
                allowLan: true);
            await using var driver = await RaviaRemoteDriver.ConnectAsync(
                new Uri($"ws://127.0.0.1:{lanAgent.BoundPort}/"),
                lanToken);
            DiagnosticsServerInfo lanInfo = await driver.GetServerInfoAsync();
            Assert.NotNull(lanInfo.Renderer);
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, lanInfo.Renderer!.ActiveBackend);
            Assert.Equal(1, lanInfo.Renderer.StartupAttemptCount);
        }

        // 3. PreviewCommand --renderer=auto / hardware / system-software / missing value (discriminate stderr!).
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        string missingAsm = Path.Combine(Path.GetTempPath(), "nonexistent-e7b-" + Guid.NewGuid().ToString("N") + ".dll");

        stderr.GetStringBuilder().Clear();
        Assert.Equal(2, await PreviewCommand.RunAsync(["--renderer"], stdout, stderr, new StubProcessRunner(), CancellationToken.None));
        Assert.Contains("--renderer", stderr.ToString(), StringComparison.Ordinal);

        foreach (string validToken in new[] { "auto", "hardware", "system-software" })
        {
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await PreviewCommand.RunAsync(["--renderer", validToken, "--assembly", missingAsm], stdout, stderr, new StubProcessRunner(), CancellationToken.None));
            string err = stderr.ToString();
            Assert.DoesNotContain("Unsupported --renderer", err, StringComparison.Ordinal);
            Assert.Contains(missingAsm, err, StringComparison.Ordinal);
        }

        // 3b. End-to-end DoctorCommand --json emits desktop.software-renderer check.
        stdout.GetStringBuilder().Clear();
        stderr.GetStringBuilder().Clear();
        _ = await DoctorCommand.RunAsync(
            ["--json", "--target", "desktop"],
            stdout,
            stderr,
            new StubProcessRunner(),
            new StubDoctorEnvironment(isMacOs: true, capsResult: (true, RaviaSoftwareRenderer.QueryNativeCapabilities(), null)),
            CancellationToken.None);
        using (JsonDocument docJson = JsonDocument.Parse(stdout.ToString()))
        {
            JsonElement checks = docJson.RootElement.GetProperty("checks");
            bool foundSoftwareCheck = false;
            foreach (JsonElement chk in checks.EnumerateArray())
            {
                if (chk.GetProperty("id").GetString() == "desktop.software-renderer")
                {
                    foundSoftwareCheck = true;
                    Assert.Equal("pass", chk.GetProperty("status").GetString(), ignoreCase: true);
                    Assert.False(chk.GetProperty("required").GetBoolean());
                }
            }

            Assert.True(foundSoftwareCheck, "Expected desktop.software-renderer in ravia doctor --json output.");
        }

        // 4. RunCommand --renderer rejected on ios and android, and missing value fails cleanly.
        string tmpDir = Path.Combine(Path.GetTempPath(), "ravia-e7b-mob-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            string iosProj = Path.Combine(tmpDir, "IosApp.csproj");
            File.WriteAllText(
                iosProj,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFrameworks>net11.0-ios;net11.0-android</TargetFrameworks>
                  </PropertyGroup>
                </Project>
                """);
            var env = new StubDoctorEnvironment(isMacOs: true);
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await RunCommand.RunAsync(["--renderer"], stdout, stderr, new StubProcessRunner(), env, new RunCommandDependencies(WorkingDirectory: tmpDir)));

            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await RunCommand.RunAsync(["-t", "ios", "--renderer", "software", "--dry-run", iosProj], stdout, stderr, new StubProcessRunner(), env, new RunCommandDependencies(WorkingDirectory: tmpDir)));
            Assert.Contains("not supported for", stderr.ToString(), StringComparison.Ordinal);

            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await RunCommand.RunAsync(["-t", "android", "--renderer", "hardware", "--dry-run", iosProj], stdout, stderr, new StubProcessRunner(), env, new RunCommandDependencies(WorkingDirectory: tmpDir)));
            Assert.Contains("not supported for", stderr.ToString(), StringComparison.Ordinal);

            // Also verify auto & hardware parse cleanly on desktop dry-run.
            string deskProj = Path.Combine(tmpDir, "DeskApp.csproj");
            File.WriteAllText(
                deskProj,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);
            Assert.Equal(0, await RunCommand.RunAsync(["-t", "macos", "--renderer", "auto", "--dry-run", "--json", "--no-tunnel", deskProj], stdout, stderr, new StubProcessRunner(), env, new RunCommandDependencies(WorkingDirectory: tmpDir)));
            Assert.Equal(0, await RunCommand.RunAsync(["-t", "macos", "--renderer", "hardware", "--dry-run", "--json", "--no-tunnel", deskProj], stdout, stderr, new StubProcessRunner(), env, new RunCommandDependencies(WorkingDirectory: tmpDir)));
        }
        finally
        {
            if (Directory.Exists(tmpDir))
            {
                Directory.Delete(tmpDir, recursive: true);
            }
        }
    }

    private static void VerifyScenario(
        RaviaRendererMode mode,
        DeterministicRendererProbe probe,
        bool expectedSuccess,
        RaviaRendererBackendKind expectedBackend,
        bool expectedWgpuInit)
    {
        RendererStartupSimulationResult sim = RaviaSoftwareTestSession.SimulateStartup(
            mode,
            probe,
            physicalWidth: 960u,
            physicalHeight: 620u,
            dpiScale: 1f);
        Assert.Equal(expectedSuccess, sim.Succeeded);
        Assert.Equal(expectedBackend, sim.RendererInfo.ActiveBackend);
        Assert.Equal(expectedWgpuInit, sim.RendererInfo.WgpuInitialized);
        Assert.NotEmpty(sim.Attempts);
    }

    private static void CompileThemedPreviewAssembly(string outputDllPath)
    {
        const string source = """
            using System.Collections.Generic;
            using Ravia;

            [assembly: RaviaThemeTokensAttribute(typeof(E7bThemedPreview.RaviaThemeTokens))]
            [assembly: RaviaPreviewProviderAttribute(typeof(E7bThemedPreview.PreviewProvider))]

            namespace E7bThemedPreview
            {
                public static class RaviaThemeTokens
                {
                    public static ThemePalette Light => ThemePalettes.Light;
                    public static ThemePalette Dark => ThemePalettes.Dark;
                }

                public sealed class SwatchView : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b)
                    {
                        ComponentId selfId = b.OwnerId;
                        Style s = Style.Default with
                        {
                            Width = Dimension.Percent(100f),
                            Height = Dimension.Percent(100f),
                            Background = ColorToken.FromTheme((ThemeColorId)24),
                        };
                        _ = b.Box(in s, selfId.Value, stableKey: 1u);
                    }
                }

                public sealed class PreviewProvider : IRaviaPreviewProvider
                {
                    public void Collect(ICollection<RaviaPreviewDescriptor> target)
                    {
                        target.Add(new RaviaPreviewDescriptor(
                            name: "ThemedSwatch",
                            group: "E7b",
                            sourceTypeName: typeof(SwatchView).FullName!,
                            sourceMemberName: null,
                            viewports: ["240x120@1:pointer"],
                            themes: ["light"],
                            factory: static () => new SwatchView()));
                    }
                }
            }
            """;

        SyntaxTree tree = CSharpSyntaxTree.ParseText(source);
        string coreLibDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        MetadataReference[] refs =
        [
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(Path.Combine(coreLibDir, "System.Runtime.dll")),
            MetadataReference.CreateFromFile(Path.Combine(coreLibDir, "System.Collections.dll")),
            MetadataReference.CreateFromFile(typeof(RaviaComponent).Assembly.Location),
        ];

        var compilation = CSharpCompilation.Create(
            "E7bThemedPreview",
            [tree],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Microsoft.CodeAnalysis.Emit.EmitResult emit = compilation.Emit(outputDllPath);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
    }

    private sealed class InlineUiDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;
        public bool IsUiThread => true;

        public bool TryPost(Action callback)
        {
            callback();
            return true;
        }
    }

    private sealed class RecordingFailureReporter : IRendererFailureReporter
    {
        public int CallCount { get; private set; }
        public RaviaRendererFailureInfo LastFailure { get; private set; }
        public RaviaRendererAttemptRecord[] LastAttempts { get; private set; } = Array.Empty<RaviaRendererAttemptRecord>();

        public void ReportTerminalFailure(
            in RaviaRendererFailureInfo failure,
            ReadOnlySpan<RaviaRendererAttemptRecord> attempts,
            bool isInteractiveSession)
        {
            CallCount++;
            LastFailure = failure;
            LastAttempts = attempts.ToArray();
        }
    }

    private sealed class StubProcessRunner : IProcessCommandRunner
    {
        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct) =>
            Task.FromResult(new ProcessCommandResult(0, string.Empty, string.Empty));
    }

    private sealed class StubDoctorEnvironment(
        bool isMacOs,
        (bool Ok, RaviaNativeRendererCapabilities Caps, string? Error)? capsResult = null) : IDoctorEnvironment
    {
        public bool IsMacOS => isMacOs;
        public bool IsLinux => false;
        public bool IsWindows => false;
        public string OsDisplayName => isMacOs ? "macOS" : "Other";
        public Architecture ProcessArchitecture => Architecture.Arm64;
        public string HomeDirectory => Path.GetTempPath();
        public string? GetEnvironmentVariable(string name) => null;
        public bool FileExists(string path) => File.Exists(path);
        public bool DirectoryExists(string path) => Directory.Exists(path);
        public IReadOnlyList<string> EnumerateDirectories(string path) => Array.Empty<string>();
        public string? TryReadAllText(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
        public string? FindExecutableOnPath(string toolName) => null;

        public bool TryQueryNativeRendererCapabilities(out RaviaNativeRendererCapabilities capabilities, out string? error)
        {
            if (capsResult is { } r)
            {
                capabilities = r.Caps;
                error = r.Error;
                return r.Ok;
            }

            capabilities = RaviaSoftwareRenderer.QueryNativeCapabilities();
            error = null;
            return true;
        }
    }

    private sealed class DefaultCapsDoctorEnvironment : IDoctorEnvironment
    {
        public bool IsMacOS => OperatingSystem.IsMacOS();
        public bool IsLinux => OperatingSystem.IsLinux();
        public bool IsWindows => OperatingSystem.IsWindows();
        public string OsDisplayName => "macOS";
        public Architecture ProcessArchitecture => RuntimeInformation.ProcessArchitecture;
        public string HomeDirectory => Path.GetTempPath();
        public string? GetEnvironmentVariable(string name) => null;
        public bool FileExists(string path) => File.Exists(path);
        public bool DirectoryExists(string path) => Directory.Exists(path);
        public IReadOnlyList<string> EnumerateDirectories(string path) => Array.Empty<string>();
        public string? TryReadAllText(string path) => null;
        public string? FindExecutableOnPath(string toolName) => null;
    }

    private sealed class NullCpuFramePresenter : ICpuBitmapPresenter
    {
        public uint PresentedWidth { get; private set; }
        public uint PresentedHeight { get; private set; }
        public float DpiScale { get; private set; } = 1f;
        public RaviaCpuPixelFormat PreferredPixelFormat => RaviaCpuPixelFormat.Rgba8Premul;

        public RaviaStatus Present(in RaviaCpuPixelBufferView pixels, float dpiScale)
        {
            PresentedWidth = pixels.Width;
            PresentedHeight = pixels.Height;
            DpiScale = dpiScale;
            return RaviaStatus.Ok;
        }

        public void Resize(uint physicalWidth, uint physicalHeight, float dpiScale)
        {
            PresentedWidth = physicalWidth;
            PresentedHeight = physicalHeight;
            DpiScale = dpiScale;
        }

        public void Invalidate() { }
        public void Clear() { }
        public void Dispose() { }
    }

    private sealed class RootSceneWrapper(RaviaComponent child) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in rootStyle, selfId.Value, stableKey: 1u);
            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 2u, out RaviaComponent? mounted, out ComponentId childId))
            {
                mounted = child;
                childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 2u, mounted);
            }

            b.RenderChild(mounted, childId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class InteractiveLifecycleScene : RaviaComponent
    {
        private string _note = "Initial";
        private bool _menuOpen;

        public uint ScrollNodeIndex { get; private set; }
        public uint FirstRowNodeIndex { get; private set; }

        public void TypeText(string value)
        {
            _note = value;
            StateHasChanged();
        }

        public void ToggleMenu()
        {
            _menuOpen = !_menuOpen;
            StateHasChanged();
        }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            Style labelStyle = Style.Default with
            {
                FontSize = 14f,
                LineHeight = 20f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            Style btnStyle = Style.Default with
            {
                Width = Dimension.Px(140f),
                Height = Dimension.Px(34f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                BorderRadius = Corners.All(6f),
            };
            Style scrollStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(120f),
                Direction = FlexDirection.Column,
                GapRow = 4f,
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                BorderRadius = Corners.All(6f),
            };
            Style rowStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(28f),
                FlexShrink = 0f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };

            _ = b.OpenCol(in root, selfId.Value, stableKey: 1u);
            _ = b.Text(in labelStyle, $"{_note}", selfId.Value, stableKey: 2u);
            _ = b.OpenButton(in btnStyle, selfId.Value, stableKey: 3u);
            _ = b.Text(in labelStyle, "Focus A"u8, selfId.Value, stableKey: 30u);
            b.CloseButton();
            _ = b.OpenButton(in btnStyle, selfId.Value, stableKey: 4u);
            _ = b.Text(in labelStyle, "Focus B"u8, selfId.Value, stableKey: 40u);
            b.CloseButton();

            ScrollNodeIndex = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, stableKey: 10u);
            for (int r = 0; r < 12; r++)
            {
                uint rowIdx = b.Box(in rowStyle, selfId.Value, stableKey: (uint)(100 + r));
                if (r == 0)
                {
                    FirstRowNodeIndex = rowIdx;
                }
            }

            b.CloseScrollView();

            if (_menuOpen)
            {
                Style menuOverlay = Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(48f, float.NaN, float.NaN, 24f),
                    Width = Dimension.Px(180f),
                    Height = Dimension.Px(72f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    BorderRadius = Corners.All(8f),
                    Flags = StyleFlags.OverlayPortal,
                };
                _ = b.OpenCol(in menuOverlay, selfId.Value, stableKey: 5u);
                _ = b.Text(in labelStyle, "Menu Action"u8, selfId.Value, stableKey: 6u);
                b.CloseCol();
            }

            b.CloseCol();
        }
    }
}
