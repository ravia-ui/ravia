using Ravia.Samples.M10.Shared;
using Ravia.Testing;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Samples.M10.Tests.Samples;

/// <summary>Route 33 (plan m10c §8 / F3a-3 §11): the scripted SciFiHelmet memory run, shortened, on the host.</summary>
public sealed class HelmetBenchRouteTests
{
    [Fact]
    public async Task WithoutTheOptInTheRouteSwitcherStartsOnSeams()
    {
        using var host = RaviaTestHost.Create(new M10Routes(), new RaviaTestHostOptions { LogicalWidth = 480, LogicalHeight = 320 });
        Assert.Null(await host.FindByKeyAsync("bench-status"));
        Assert.NotNull(await host.FindByKeyAsync("m10-page"));
    }

    [Theory]
    [InlineData("plain", "plain-2d")]
    [InlineData("helmet", "bench-status")]
    [InlineData("labels", "labels-status")]
    [InlineData("gltf", "loader-result")]
    [InlineData("gallery", "gallery-status")]
    public async Task TheOptInStartsOnItsPage(string bench, string key)
    {
        Environment.SetEnvironmentVariable("RAVIA_M10_BENCH", bench);
        try
        {
            using var host = RaviaTestHost.Create(new M10Routes(), new RaviaTestHostOptions { LogicalWidth = 480, LogicalHeight = 320 });
            Assert.NotNull(await host.FindByKeyAsync(key));
            Assert.Equal(bench is "labels" or "gltf" or "gallery", await host.FindByKeyAsync("m10-page") is not null);
        }
        finally
        {
            Environment.SetEnvironmentVariable("RAVIA_M10_BENCH", null);
        }
    }

    [Theory]
    [InlineData(5, 7, null)]
    [InlineData(5, 5, null)]
    [InlineData(0, 0, "footprint is 0")]
    [InlineData(0, 7, "footprint is 0")]
    [InlineData(7, 5, "lifetime peak is below the footprint")]
    public void ImplausibleReadingsDoNotCount(ulong footprint, ulong peak, string? problem) =>
        Assert.Equal(problem, new MemorySample { Footprint = footprint, Peak = peak }.Problem);

    /// <summary>A probe that fails once, reads zero, or is missing must never end as a passing run.</summary>
    [Ravia.Three.Tests.Rendering.MacOsGoldenFact]
    public async Task RunsWithoutUsableReadingsEndAsInvalid()
    {
        int reads = 0;
        (string status, string[] lines) = await RunAsync((ref MemorySample sample) =>
        {
            sample.Footprint = 1 << 20;
            sample.Peak = 2 << 20;
            return Interlocked.Increment(ref reads) != 20;
        });
        Assert.StartsWith("invalid · memory could not be read at ", status, StringComparison.Ordinal);
        Assert.StartsWith("# result=invalid: memory could not be read at ", lines[0], StringComparison.Ordinal);

        (status, _) = await RunAsync(static (ref MemorySample _) => true);
        Assert.StartsWith("invalid · footprint is 0 at ", status, StringComparison.Ordinal);

        (status, _) = await RunAsync(null);
        Assert.StartsWith("invalid · no memory probe", status, StringComparison.Ordinal);
    }

    /// <summary>Every phase runs, the paused phase draws nothing, the CSV is written and the asset memory returns.</summary>
    [Ravia.Three.Tests.Rendering.MacOsGoldenFact]
    public async Task TheScriptedRunCompletesAndReleases()
    {
        long retained = AssetWorker.Retained.Used;
        (string status, string[] lines) = await RunAsync(static (ref MemorySample sample) =>
        {
            sample.Footprint = 1 << 20;
            sample.Peak = 2 << 20;
            return true;
        });
        Assert.StartsWith("done · lifetime peak 2.0 MiB · max sampled 1.0 MiB · commit UNKNOWN", status, StringComparison.Ordinal);
        Assert.Contains("paused frames 0", status, StringComparison.Ordinal);
        Assert.StartsWith("# result=valid;commit=UNKNOWN", lines[0], StringComparison.Ordinal);
        Assert.Contains(";sha256=", lines[0], StringComparison.Ordinal);
        Assert.Contains("msaa=", lines[0], StringComparison.Ordinal);
        foreach (string phase in new[] { "baseline", "load", "warm", "orbit", "pause", "purge", "unmount", "remount", "unmount2", "done" })
        {
            Assert.Contains(lines, l => l.Contains($",{phase},", StringComparison.Ordinal));
        }

        Assert.Contains(lines, l => l.Contains(",orbit,,1048576,2097152,", StringComparison.Ordinal));
        foreach (string marker in new[] { "created", "first-frame", "hdr-decoded", "gltf-loaded", "load-settled", "purge-start", "unmounted", "gc", "remount-first-frame", "gc2" })
        {
            Assert.Contains(lines, l => l.Contains($",{marker},", StringComparison.Ordinal));
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    /// <summary>A load that fails ends the run: the sampler stops instead of writing rows until the page goes.</summary>
    [Ravia.Three.Tests.Rendering.MacOsGoldenFact]
    public async Task AFailedLoadStopsTheSampler()
    {
        double scale = HelmetBench.TimeScale;
        int reads = 0;
        // A decode of an earlier test may still fill the partition; then this test would hold nothing.
        Assert.True(SpinWait.SpinUntil(static () => AssetWorker.Transient.Used < AssetWorker.Transient.Limit, 5000));
        long held = AssetWorker.Transient.Limit - AssetWorker.Transient.Used;
        Assert.True(AssetWorker.Transient.TryReserve(held));
        HelmetBench.TimeScale = 0.01;
        HelmetBench.Probe = (ref MemorySample _) => Interlocked.Increment(ref reads) > 0;
        try
        {
            var routes = new M10Routes();
            using var host = RaviaTestHost.Create(routes, new RaviaTestHostOptions
            {
                LogicalWidth = 480,
                LogicalHeight = 800,
                EnableGpuRendering = true
            });
            routes.ShowHelmetBench();
            string? status = null;
            for (long until = Environment.TickCount64 + 10000; Environment.TickCount64 < until; Thread.Sleep(2))
            {
                _ = host.AdvanceTime(1f / 60);
                status = (await host.FindByKeyAsync("bench-status"))?.Text;
                if (status?.StartsWith("Load failed", StringComparison.Ordinal) == true) break;
            }

            Assert.StartsWith("Load failed · Limit", status, StringComparison.Ordinal);
            Thread.Sleep(50);
            int stopped = Volatile.Read(ref reads);
            Assert.True(stopped > 0);
            Thread.Sleep(200);
            Assert.Equal(stopped, Volatile.Read(ref reads));
        }
        finally
        {
            AssetWorker.Transient.Release(held);
            HelmetBench.TimeScale = scale;
            HelmetBench.Probe = null;
        }
    }

    /// <summary>Runs the shortened script and returns the final status line and the CSV.</summary>
    private static async Task<(string Status, string[] Lines)> RunAsync(MemoryProbe? probe)
    {
        double scale = HelmetBench.TimeScale;
        HelmetBench.TimeScale = 0.01;
        Environment.SetEnvironmentVariable("RAVIA_BENCH_RUN", $"test-{Environment.ProcessId}");
        HelmetBench.ResultFolder = Path.GetTempPath();
        HelmetBench.Probe = probe;
        try
        {
            var routes = new M10Routes();
            using var host = RaviaTestHost.Create(routes, new RaviaTestHostOptions
            {
                LogicalWidth = 480,
                LogicalHeight = 800,
                EnableGpuRendering = true
            });
            routes.ShowHelmetBench();
            string? status = null;
            long until = Environment.TickCount64 + 30000;
            while (Environment.TickCount64 < until)
            {
                _ = host.AdvanceTime(1f / 60);
                status = (await host.FindByKeyAsync("bench-status"))?.Text;
                if (status?.Contains(".csv", StringComparison.Ordinal) == true) break;
                Thread.Sleep(2);
            }

            Assert.NotNull(status);
            Assert.EndsWith(".csv", status, StringComparison.Ordinal);
            Assert.Null(await host.FindByKeyAsync("m10-page"));
            string path = status[(status.LastIndexOf(" · ", StringComparison.Ordinal) + 3)..];
            string[] lines = File.ReadAllLines(path);
            File.Delete(path);
            return (status, lines);
        }
        finally
        {
            HelmetBench.TimeScale = scale;
            HelmetBench.Probe = null;
            HelmetBench.ResultFolder = null;
            Environment.SetEnvironmentVariable("RAVIA_BENCH_RUN", null);
        }
    }
}
