using Ravia.Gpu;
using Ravia.Testing;

namespace Ravia.Learn.Snippets;

public static class LaneEW7aSnippets
{
    public sealed class CpuFallbackDemoCard : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                GapRow = 8f,
                Padding = Edges.All(16f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in rootStyle, selfId.Value, stableKey: 1u);

            Style cardStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(96f),
                Padding = Edges.All(12f),
                BorderRadius = Corners.All(12f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in cardStyle, selfId.Value, stableKey: 2u);
            Style titleStyle = Style.Default with
            {
                FontSize = 15f,
                FontWeight = 700,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.Text(in titleStyle, "Ravia CPU Fallback Demo"u8, selfId.Value, stableKey: 3u);
            b.CloseBox();

            b.CloseBox();
        }
    }

    #region CpuCaptureHarnessExample
    public static CpuPngCaptureResult CaptureDeterministicCpuPng()
    {
        using CpuCaptureHarness harness = CpuCaptureHarness.CreateSynthetic(
            nativePixelFormat: RaviaCpuPixelFormat.Rgba8Premul);
        using var arena = new FrameArena();
        FrameBuilder builder = arena.BeginFrame(960f, 620f, 1f);
        Style rootStyle = Style.Default with
        {
            Width = Dimension.Px(960f),
            Height = Dimension.Px(620f),
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = builder.OpenBox(in rootStyle, componentId: 1u, stableKey: 1u);
        builder.CloseBox();

        ThemePalette dark = ThemePalettes.Dark;
        return harness.CaptureFramePng(
            arena,
            in dark,
            physicalWidth: 960u,
            physicalHeight: 620u);
    }
    #endregion

    #region CpuGpuParityExample
    public static (PixelParityReport PixelReport, LayoutParityReport LayoutReport) EvaluateParity(
        RgbaImage gpuReference,
        RgbaImage cpuCapture,
        UiTreeSnapshot gpuTree,
        UiTreeSnapshot cpuTree)
    {
        PixelParityBudget budget = PixelParityBudget.Sw3Default with
        {
            FlatFillRegions =
            [
                new ParityFlatFillRegion("CardInterior", new UiRect(24f, 24f, 120f, 32f)),
            ],
            ExclusionRegions =
            [
                new ParityExclusionRegion("GlassBadge", new UiRect(720f, 24f, 180f, 44f), "LiquidGlass flat CPU substitute"),
            ],
        };

        PixelParityReport pixelReport = CpuGpuParityComparer.Compare(
            gpuReference,
            cpuCapture,
            budget,
            dpiScale: 1f);
        LayoutParityReport layoutReport = LayoutParityComparer.Compare(
            gpuTree,
            cpuTree,
            maxRectDriftPx: 0f);
        return (pixelReport, layoutReport);
    }
    #endregion

    #region ForcedModeAndStartupSimulationExample
    public static async Task<(RgbaImage Frame, RendererStartupSimulationResult Simulation)> RunSoftwareHostAndSimulationAsync(
        CancellationToken ct = default)
    {
        using RaviaTestHost<CpuFallbackDemoCard> host = RaviaTestHost.CreateSoftwareOnly(
            new CpuFallbackDemoCard(),
            logicalWidth: 640f,
            logicalHeight: 360f,
            cpuPixelProducerFactory: static (w, h) => new SyntheticCpuPixelProducer(w, h));

        host.AssertNoWgpuInitialized();
        RgbaImage frame = await host.CaptureScreenshotAsync(ct).ConfigureAwait(false);

        DeterministicRendererProbe probe = DeterministicRendererProbe.FailedSurfaceFallbackToCpu();
        RendererStartupSimulationResult simulation = RaviaSoftwareTestSession.SimulateStartup(
            RaviaRendererMode.Auto,
            probe,
            physicalWidth: 960u,
            physicalHeight: 620u,
            dpiScale: 1f);

        return (frame, simulation);
    }
    #endregion

    #region Sw3BenchmarkRunnerExample
    public static async Task<(string Markdown, string Json)> RunCpuBenchmarkAsync(
        CancellationToken ct = default)
    {
        var options = new M14BenchmarkOptions
        {
            SuiteLabel = "CPU Fallback Demo Baseline",
            RendererMode = RaviaRendererMode.SoftwareOnly,
            WarmupFrames = 2,
            MeasuredFrames = 10,
            ColdStartIterations = 1,
            IdleChecks = 3,
            CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h),
            Resolutions = [new M14BenchmarkResolution("640x360@1x", 640f, 360f, 1f, EnforceInteractiveFpsGoal: true)],
            Workloads = [M14BenchmarkWorkloadKind.StaticForm],
        };

        M14BenchmarkReport report = await M14BenchmarkHarness.RunAsync(
            static () => new CpuFallbackDemoCard(),
            options,
            ct).ConfigureAwait(false);

        string markdown = M14BenchmarkReportFormatter.ToMarkdown(report);
        string json = M14BenchmarkReportFormatter.ToJson(report, indented: true);
        return (markdown, json);
    }
    #endregion
}
