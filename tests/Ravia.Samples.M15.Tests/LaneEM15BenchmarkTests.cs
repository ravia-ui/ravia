using System.Diagnostics;
using System.Globalization;
using Ravia.Host;
using Ravia.Samples.M15.LaneE;
using Ravia.Testing;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Samples.M15.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneEM15BenchmarkTests
{
    private readonly ITestOutputHelper _output;

    public LaneEM15BenchmarkTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private sealed class BenchmarkAuthoringComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Padding = Edges.All(8f),
                GapRow = 6f,
            };
            _ = b.OpenCol(in root, selfId.Value, 100u);
            try
            {
                for (uint i = 1u; i <= 16u; i++)
                {
                    _ = b.Button($"Btn {i}", key: i);
                }

                Style canvasStyle = Style.Default with
                {
                    Width = Dimension.Px(200f),
                    Height = Dimension.Px(60f),
                };
                var c = b.Canvas(in canvasStyle, InteractionMode.Click, key: 50u);
                try
                {
                    if (c.IsOpen && c.RemainingBudget.CanFit(commands: 3u, utf8Bytes: 24u))
                    {
                        c.FillRect(0f, 0f, 200f, 60f, ColorToken.FromTheme(ThemeColorId.Surface), radius: 6f);
                        c.DrawCircle(40f, 30f, 10f, ColorToken.FromTheme(ThemeColorId.Accent));
                        c.DrawText(60f, 22f, 120f, 12f, ColorToken.FromTheme(ThemeColorId.TextPrimary), "Bench"u8);
                    }
                }
                finally
                {
                    c.Dispose();
                }
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    [Fact]
    public void E8a_MF7_M15AuthoringWorkloads_ZeroGcAlwaysAndCeilingsWhenEnforced()
    {
        const int warmup = 20;
        const int samples = 100;

        using var arena = new FrameArena();
        var host = new ComponentHost();
        var comp = new BenchmarkAuthoringComponent();
        ComponentId compId = host.MountRoot(comp);
        var snap = new InteractionSnapshot(
            hoveredComponentId: compId.Value,
            hoveredStableKey: 1u,
            pressedComponentId: 0u,
            pressedStableKey: 0u,
            focusedComponentId: compId.Value,
            focusedStableKey: 2u,
            isKeyboardFocus: true);

        // 1. 10,000 owned FrameBuilder.GetInteraction queries
        (double getInterMed, double getInterP95, double getInterMax, long getInterGc) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in snap, host);
                using RenderOwnerScope scope = b.EnterOwnerScope(compId, keyScope: 0u);
                int hits = 0;
                for (uint i = 1u; i <= 10_000u; i++)
                {
                    InteractionState st = b.GetInteraction((i & 3u) + 1u);
                    if (st.IsHovered || st.ShowFocusRing)
                    {
                        hits++;
                    }
                }

                _ = hits;
            });
        Assert.Equal(0L, getInterGc);

        // 2. Owned Button x16 + CanvasScope frame build
        (double btnCanvasMed, double btnCanvasP95, double btnCanvasMax, long btnCanvasGc) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in snap, host);
                b.RenderOwned(comp, compId);
            });
        Assert.Equal(0L, btnCanvasGc);

        // 3. DuplicateTargetDiagnostics.TryFind over emitted arena nodes
        FrameBuilder seed = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        seed.RenderOwned(comp, compId);
        (double dupScanMed, double dupScanP95, double dupScanMax, long dupScanGc) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                bool found = DuplicateTargetDiagnostics.TryFind(arena.ActiveNodes, out _);
                Assert.False(found);
            });
        Assert.Equal(0L, dupScanGc);

        // 4. LaneEShowcasePage full settled frame + 0 idle wakeups
        using RaviaTestHost<LaneEShowcasePage> showcaseHost = RaviaTestHost.Create(
            new LaneEShowcasePage(),
            new RaviaTestHostOptions { LogicalWidth = 960f, LogicalHeight = 620f, DpiScale = 1f });
        showcaseHost.PumpAndSettle();

        FrameMetricsSnapshot settled = showcaseHost.GetFrameMetrics();
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(FrameStepKind.Idle, showcaseHost.Pump().Kind);
        }

        FrameMetricsSnapshot afterIdle = showcaseHost.GetFrameMetrics();
        Assert.Equal(settled.FullRenderCount, afterIdle.FullRenderCount);
        Assert.Equal(settled.CachedRedrawCount, afterIdle.CachedRedrawCount);

        (double showcaseMed, double showcaseP95, double showcaseMax, long showcaseGc) = MeasureWorkload(
            warmup,
            samples,
            () => _ = showcaseHost.StepFrame());
        Assert.Equal(0L, showcaseGc);

        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"M15_E8A_BENCH GetInteraction10000: med={getInterMed:F4}ms p95={getInterP95:F4}ms max={getInterMax:F4}ms gc={getInterGc}B"));
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"M15_E8A_BENCH Button16Canvas:      med={btnCanvasMed:F4}ms p95={btnCanvasP95:F4}ms max={btnCanvasMax:F4}ms gc={btnCanvasGc}B"));
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"M15_E8A_BENCH DuplicateScan:       med={dupScanMed:F4}ms p95={dupScanP95:F4}ms max={dupScanMax:F4}ms gc={dupScanGc}B"));
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"M15_E8A_BENCH LaneEShowcaseFrame:  med={showcaseMed:F4}ms p95={showcaseP95:F4}ms max={showcaseMax:F4}ms gc={showcaseGc}B"));

        if (string.Equals(Environment.GetEnvironmentVariable("RAVIA_ENFORCE_BENCH_CEILINGS"), "1", StringComparison.Ordinal))
        {
            Assert.True(getInterP95 <= 0.50, $"GetInteraction10000 p95={getInterP95:F4}ms exceeded 0.50 ms ceiling.");
            Assert.True(btnCanvasP95 <= 0.50, $"Button16Canvas p95={btnCanvasP95:F4}ms exceeded 0.50 ms ceiling.");
            Assert.True(dupScanP95 <= 0.15, $"DuplicateScan p95={dupScanP95:F4}ms exceeded 0.15 ms ceiling.");
            Assert.True(showcaseP95 <= 1.00, $"LaneEShowcaseFrame p95={showcaseP95:F4}ms exceeded 1.00 ms ceiling.");
        }
    }

    private static (double MedianMs, double P95Ms, double MaxMs, long AllocatedBytes) MeasureWorkload(
        int warmup,
        int samples,
        Action workload)
    {
        for (int i = 0; i < warmup; i++)
        {
            workload();
        }

        double[] timings = new double[samples];
        double tickToMs = 1000.0 / Stopwatch.Frequency;
        long beforeGc = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < samples; i++)
        {
            long start = Stopwatch.GetTimestamp();
            workload();
            long elapsed = Stopwatch.GetTimestamp() - start;
            timings[i] = elapsed * tickToMs;
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - beforeGc;
        Array.Sort(timings);
        double median = timings[samples / 2];
        double p95 = timings[(int)Math.Ceiling(samples * 0.95) - 1];
        double max = timings[samples - 1];
        return (median, p95, max, gcDelta);
    }
}
