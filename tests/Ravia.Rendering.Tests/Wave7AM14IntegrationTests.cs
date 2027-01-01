using Ravia.Gpu;
using Ravia.Host;
using Ravia.Samples.M14.Shared;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.Wave7AM14IntegrationTestsSupport;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Post-merge Wave 7A end-to-end integration tests wiring real <c>A7a</c> (<see cref="RaviaSoftwareRenderer"/>),
/// <c>D7a</c> (<see cref="CpuFrameRenderer"/> + <c>MacOsCpuBitmapPresenter</c>), and
/// <c>E7a</c> (<see cref="RaviaSoftwareTestSession"/> + <see cref="M14BenchmarkHarness"/>).
/// </summary>
public sealed class Wave7AM14IntegrationTests
{
    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuGpuParity)]
    public async Task Wave7A_LiveTinySkia_Vs_MetalGpu_Parity_M14SharedFormScene()
    {
        CpuGpuComparisonSessionResult result = await RaviaSoftwareTestSession.RunCpuGpuParityAsync(
            static () => new RootViewportWrapper(new M14SharedFormScene()),
            logicalWidth: 960f,
            logicalHeight: 620f,
            dpiScale: 1f,
            cpuPixelProducerFactory: null);

        Assert.Equal(RaviaRendererBackendKind.HardwareGpu, result.GpuInfo.ActiveBackend);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, result.CpuInfo.ActiveBackend);
        Assert.False(result.CpuInfo.WgpuInitialized);
        Assert.Equal(RenderCapabilities.None, result.CpuInfo.ActiveCapabilities);

        Assert.True(result.LayoutReport.Passed, result.LayoutReport.Summary);
        Assert.Equal(0f, result.LayoutReport.MaxObservedDriftPx);
        result.PixelReport.ThrowIfFailed();
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public async Task Wave7A_LiveTinySkia_M14BenchmarkHarness_Sw3_960x620_ZeroGc_And_Budgets()
    {
        var benchOptions = new M14BenchmarkOptions
        {
            RendererMode = RaviaRendererMode.SoftwareOnly,
            CpuPixelProducerFactory = null, // live A7a RaviaSoftwareRenderer (tiny-skia)
            Resolutions = [M14BenchmarkResolution.Sw3DefaultMatrix[0]],
            Workloads = M14BenchmarkWorkload.Sw3DefaultWorkloads,
            WarmupFrames = 1,
            MeasuredFrames = 3,
            ColdStartIterations = 1,
            IdleChecks = 3,
        };

        M14BenchmarkReport report = await M14BenchmarkHarness.RunAsync(
            static () => new M14SharedFormScene(),
            benchOptions);

        Assert.Equal(3, report.Entries.Count);
        Assert.True(report.SoftwareCompiled);
        foreach (M14BenchmarkEntry entry in report.Entries)
        {
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, entry.ActiveBackend);
            Assert.False(entry.WgpuInitialized);
            Assert.True(entry.MeetsZeroGcBudget, $"{entry.Workload}: alloc={entry.SteadyStateRenderAllocBytes} B");
            Assert.True(entry.MeetsIdleBudget, $"{entry.Workload}: idle={entry.IdleFrameSubmissions}");
            Assert.True(entry.MeetsMemoryBudget, $"{entry.Workload}: buffers={entry.ActivePixelBufferCount}, bytes={entry.EstimatedPixelBuffersBytes}");
            Assert.InRange(entry.ActivePixelBufferCount, 1, 2);
            Assert.True(entry.FrameTimeP50Ms > 0.0);
        }

        string json = M14BenchmarkReportFormatter.ToJson(report);
        M14BenchmarkReport? roundTrip = M14BenchmarkReportFormatter.FromJson(json);
        Assert.NotNull(roundTrip);
        Assert.Equal(report.Entries.Count, roundTrip.Entries.Count);

        string markdown = M14BenchmarkReportFormatter.ToMarkdown(report);
        Assert.Contains("960x620@1x", markdown, StringComparison.Ordinal);
        Assert.Contains("BuiltInCpu", markdown, StringComparison.Ordinal);
    }
}
